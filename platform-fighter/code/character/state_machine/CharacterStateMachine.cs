using System;

// Every character state. Values must stay contiguous starting at 0, since they index the state table
public enum CharacterStateId : byte
{
    Idle,
    Walk,
    // The first step from standing or out of a turn. Moves at DashVelocity until it ends, then walks
    Dash,
    // Let go of the stick while walking. Slides to a stop under StopFriction, and can turn from here like Walk
    Stop,
    // Holding down from Idle or Walk. Slides under SlideFriction
    Crouch,
    // Crouch before leaving the ground. The jump itself happens when it ends
    JumpSquat,
    Jump,
    // A ground jump with jump released before the squat ended
    ShortHop,
    Fall,
    // Touching down from the air. Lasts the character's LandingLag, and can be left with any ground action
    Land,
    // Touching down out of an attack that cancels on land. Lasts the landing lag of the sprite it landed on, and can't be left
    LandingLag,
    Turn,
    // Plays whichever attack the AttackHandler started. Its data is the attack's, not its own
    Attack,
    // Just got hit. The knockback lands when its first phase ends, then it flies until landing or its hitstun runs out
    Hurt,
    // Health ran out. Plays out, then goes Off
    Dying,
    // Out of play: hidden, with no boxes or physics. Respawns when it ends if there's a life left, otherwise stays here
    Off,
}

// Everything the state machine needs to roll back. Kept unmanaged so it fits in a SerializableProperty
public struct CharacterStateData
{
    public CharacterStateId Id;
    public uint TicksInState;
    // Index into the current definition's phases, and ticks since it started. Unused by states with no data
    public byte Phase;
    public uint TicksInPhase;
    // Ticks the current phase plays for in place of its authored length, stretching its sprites to fit. 0 plays it as authored.
    // Cleared when the phase or state changes. See CharacterStateMachine.SetPhaseLength
    public ushort PhaseLengthOverride;
}

// Runs a character's states. Plain C#, made and owned by the character.
// The states are handed in by the character, one per CharacterStateId. They must not hold data:
// per character data belongs on the Character, so the only rollback state is the current id, phase and tick counts
public class CharacterStateMachine
{
    public readonly Character Character;
    // Indexed by CharacterStateId
    private readonly CharacterState[] states;
    private readonly SerializableProperty<CharacterStateData> data = new();
    // Only lives for the duration of a tick, so it doesn't need to be rolled back
    private bool changedThisTick;
    public Action<CharacterStateId> StateChanged;
    public CharacterStateId CurrentStateId => data.Value.Id;
    public uint TicksInState => data.Value.TicksInState;
    public int CurrentPhase => data.Value.Phase;
    public uint TicksInPhase => data.Value.TicksInPhase;
    public CharacterState CurrentState => states[(int)data.Value.Id];
    // The data the current state plays: its phases, boxes and animation. Null when it has no authored data
    public StateDefinition CurrentDefinition => CurrentState.GetDefinition(Character);
    // Sprite of the current definition showing this tick
    public int CurrentSprite => CurrentDefinition?.SpriteAt(data.Value.Phase, data.Value.TicksInPhase, data.Value.PhaseLengthOverride) ?? 0;
    // Whether this tick's sprite wasn't showing on the last one, which is when its projectiles spawn. Always false with no data
    public bool EnteredSprite => CurrentDefinition?.EntersSprite(data.Value.Phase, data.Value.TicksInPhase, data.Value.PhaseLengthOverride) ?? false;

    public CharacterStateMachine(Character character, CharacterState[] stateList, CharacterStateId startingState)
    {
        Character = character;
        states = BuildStateTable(stateList);
        data.Value = new CharacterStateData { Id = startingState, TicksInState = 0 };
        CurrentState.EnterState(this);
    }

    // Every CharacterStateId must have exactly one state, so a missing one fails when the character is made, not mid match
    private static CharacterState[] BuildStateTable(CharacterState[] stateList)
    {
        var table = new CharacterState[Enum.GetValues<CharacterStateId>().Length];
        foreach (var state in stateList)
        {
            if (table[(int)state.Id] != null)
            {
                throw new InvalidOperationException($"Two states registered for {state.Id}");
            }
            table[(int)state.Id] = state;
        }
        for (int i = 0; i < table.Length; i++)
        {
            if (table[i] == null)
            {
                throw new InvalidOperationException($"No state registered for {(CharacterStateId)i}");
            }
        }
        return table;
    }

    public bool IsInState(CharacterStateId id) { return data.Value.Id == id; }

    // Changing to the current state does nothing, unless reenter is set, which exits and enters it again from its first tick.
    // duration plays the new state's first phase over that many ticks instead of its authored length, spreading its
    // sprites over them, so a one phase state lasts exactly that long. Changes nothing saved
    public void ChangeState(CharacterStateId id, bool reenter = false, int? duration = null)
    {
        if (IsInState(id) && !reenter) return;

        CurrentState.ExitState(this);
        data.Value = new CharacterStateData { Id = id, TicksInState = 0 };
        // Before entering, so EnterState sees it and can set its own instead
        if (duration is int ticks) SetPhaseLength(ticks);
        changedThisTick = true;
        CurrentState.EnterState(this);
        StateChanged?.Invoke(id);
    }

    // Plays the current phase over this many ticks instead of its authored length, spreading its sprites over them.
    // Changes nothing saved. Usually passed as ChangeState's duration, so the phase is stretched from its first tick
    public void SetPhaseLength(int ticks)
    {
        data.Value.PhaseLengthOverride = (ushort)Math.Clamp(ticks, 1, ushort.MaxValue);
    }

    private int CurrentPhaseLength(int authored) => data.Value.PhaseLengthOverride != 0 ? data.Value.PhaseLengthOverride : authored;

    public void Tick()
    {
        changedThisTick = false;
        // First, so nothing in a state that's been left off the ground runs. Grounded is from the last physics step
        if (CurrentDefinition?.CancelInAir == true && !Character.Movement.IsGrounded)
        {
            ChangeState(CharacterStateId.Fall);
        }
        // Before the state runs, so an attack started here plays its first frame this tick and still sees
        // TicksInState == 0, which is what clears its hit memory
        if (CurrentState.Cancellable) Character.Attacks.TryStartAttack();
        CurrentState.Tick(this);

        // A state entered this tick sees TicksInState == 0 on its first tick
        if (!changedThisTick)
        {
            data.Value.TicksInState++;
            AdvancePhase();
        }
    }

    // Timing comes from the state's data, never the art, so it is the same on every machine.
    // OnPhaseFinished fires on every tick a phase runs out, then OnAnimFinished once, if it was the last phase.
    // A phase that loops or goes back never gets there. If the state doesn't leave then, its ticks keep counting
    // and the last sprite holds. A state with no data plays as one phase, DefaultStateLength long
    private void AdvancePhase()
    {
        data.Value.TicksInPhase++;
        StateDefinition state = CurrentDefinition;
        if (state == null)
        {
            if (data.Value.TicksInPhase != CurrentPhaseLength(Character.Data.DefaultStateLength)) return;
            CurrentState.OnPhaseFinished(this, 0);
            if (!changedThisTick) CurrentState.OnAnimFinished(this);
            return;
        }

        PhaseDefinition phase = state.Phases[Math.Min(data.Value.Phase, state.Phases.Length - 1)];
        if (data.Value.TicksInPhase != CurrentPhaseLength(phase.Length)) return;
        CurrentState.OnPhaseFinished(this, data.Value.Phase);
        // The state may have left, which already reset the phase
        if (changedThisTick) return;
        if (phase.Next == PhaseDefinition.EndsState)
        {
            CurrentState.OnAnimFinished(this);
            return;
        }
        data.Value.Phase = (byte)phase.Next;
        data.Value.TicksInPhase = 0;
        data.Value.PhaseLengthOverride = 0;
    }
}

public abstract class CharacterState
{
    public abstract CharacterStateId Id { get; }
    public virtual void EnterState(CharacterStateMachine machine) { }
    public virtual void ExitState(CharacterStateMachine machine) { }
    public virtual void Tick(CharacterStateMachine machine) { }
    public virtual void OnAnimFinished(CharacterStateMachine machine) { }
    // phase is the index of the phase that just ran out, before the machine moves on from it
    public virtual void OnPhaseFinished(CharacterStateMachine machine, int phase) { }
    public abstract bool ApplyGravity {get;}
    // An attack input can start an attack from this state. Whole state for now
    public abstract bool Cancellable { get; }
    // Holding down in this state falls through platforms
    public virtual bool CanDropThroughPlatforms => true;
    // The data this state plays. Most states play their own, the Attack state plays the current attack's
    public virtual StateDefinition GetDefinition(Character character) => character.Definition.GetState(Id);
    /*
    Paste this into a class to get the defaults:

    public override CharacterStateId Id => CharacterStateId.;
    public override bool ApplyGravity => ;
    public override bool Cancellable => ;
    public override void EnterState(CharacterStateMachine machine) { }
    public override void ExitState(CharacterStateMachine machine) { }
    public override void Tick(CharacterStateMachine machine) { }
     */
}
