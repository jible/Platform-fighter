using System;
using System.Collections.Generic;

// Runtime form of a character, built once from its files by CharacterDefinitionBuilder.
// Everything is expanded to plain arrays, so a tick only ever indexes them.
// Read only after building, so one definition can be shared by every instance of the character.

public sealed class CharacterDefinition
{
    public readonly StateDefinition[] States;
    // Sorted by name, and each one's Index is its place here, so every machine numbers them the same
    public readonly AttackDefinition[] Attacks;
    // Sorted by name, and each one's Index is its place here, like attacks. Each one is a pool of slots on every instance
    public readonly ProjectileDefinition[] Projectiles;
    // Most hit groups any one state or attack uses, counting hitboxes that hit on their own.
    // Each character holds this many HitGroups, reused by whichever state it's in
    public readonly int MaxHitGroups;
    private readonly Dictionary<string, StateDefinition> statesByName = new();
    private readonly Dictionary<AttackInput, AttackDefinition> attacksByInput = new();

    // attacks must be sorted by name with unique inputs, as the builder makes them
    public CharacterDefinition(StateDefinition[] states, AttackDefinition[] attacks, ProjectileDefinition[] projectiles)
    {
        States = states;
        Attacks = attacks;
        Projectiles = projectiles;
        foreach (var state in states)
        {
            statesByName[state.Name] = state;
            MaxHitGroups = Math.Max(MaxHitGroups, state.HitGroupCount);
        }
        foreach (var attack in attacks)
        {
            attacksByInput[attack.Input] = attack;
            MaxHitGroups = Math.Max(MaxHitGroups, attack.HitGroupCount);
        }
    }

    // Null when the state has no authored data
    public StateDefinition GetState(string name)
    {
        statesByName.TryGetValue(name, out StateDefinition state);
        return state;
    }

    // Looked up by name, matching how the file stores it. Cache the result if this gets hot
    public StateDefinition GetState(CharacterStateId id) => GetState(id.ToString());

    // A state, attack or projectile by name, for the editor, which lists them all together. Null when none has data
    public StateDefinition GetStateOrAttack(string name)
    {
        StateDefinition state = GetState(name);
        if (state != null) return state;
        foreach (var attack in Attacks)
        {
            if (attack.Name == name) return attack;
        }
        foreach (var projectile in Projectiles)
        {
            if (projectile.Name == name) return projectile;
        }
        return null;
    }

    // Null when the character has no attack for the input
    public AttackDefinition FindAttack(AttackInput input)
    {
        attacksByInput.TryGetValue(input, out AttackDefinition attack);
        return attack;
    }
}

// Not sealed, since an attack is a state with more to it
public class StateDefinition
{
    public readonly string Name;
    public readonly SpriteGrid Grid;
    // In file order. Never empty, and the first always plays first
    public readonly PhaseDefinition[] Phases;
    // Hit groups its hitboxes use, counting hitboxes that hit on their own
    public readonly int HitGroupCount;
    // Falls on any tick it's played off the ground, see StateFile.CancelInAir
    public readonly bool CancelInAir;
    // Indexed by sprite. Never empty, and an entry with no boxes is an empty array
    private readonly BoxDefinition[][] frames;
    // Indexed by sprite, like frames
    private readonly SpawnDefinition[][] spawns;

    public StateDefinition(string name, SpriteGrid grid, PhaseDefinition[] phases, BoxDefinition[][] frames, SpawnDefinition[][] spawns, int hitGroupCount, bool cancelInAir)
    {
        Name = name;
        Grid = grid;
        Phases = phases;
        this.frames = frames;
        this.spawns = spawns;
        HitGroupCount = hitGroupCount;
        CancelInAir = cancelInAir;
    }

    protected StateDefinition(StateDefinition state)
        : this(state.Name, state.Grid, state.Phases, state.frames, state.spawns, state.HitGroupCount, state.CancelInAir) { }

    // The sheet to play, found by the state's name
    public string AnimationName => CharacterFiles.AnimationName(Name);

    // Sprite showing on a tick of a phase. Past the phase's end it holds the last sprite
    // length is the phase's length in place of its authored one, or 0 for authored
    public int SpriteAt(int phase, uint ticksInPhase, int length = 0) => Phases[Math.Min(phase, Phases.Length - 1)].SpriteAt(ticksInPhase, length);

    // Ticks of landing lag when an attack that cancels on land touches down during this phase. Null for the character's default
    public int? LandingLagAt(int phase)
    {
        int lag = Phases[Math.Clamp(phase, 0, Phases.Length - 1)].LandingLag;
        return lag >= 0 ? lag : null;
    }

    public BoxDefinition[] BoxesAt(int sprite) => frames[Math.Clamp(sprite, 0, frames.Length - 1)];

    // Projectiles to spawn on the first tick the sprite shows
    public SpawnDefinition[] SpawnsAt(int sprite) => spawns[Math.Clamp(sprite, 0, spawns.Length - 1)];

    // Whether the sprite showing on this tick of the phase wasn't showing on the last one, which is when its projectiles spawn.
    // A phase's first tick always is, so a phase that restarts spawns again. Takes the same length as SpriteAt
    public bool EntersSprite(int phase, uint ticksInPhase, int length = 0)
    {
        if (ticksInPhase == 0) return true;
        return SpriteAt(phase, ticksInPhase, length) != SpriteAt(phase, ticksInPhase - 1, length);
    }
}

// A projectile, played by the pooled slots of every character that has it. See ProjectileFile for what each value does.
// Everything is already in world units
public sealed class ProjectileDefinition : StateDefinition
{
    // Place in CharacterDefinition.Projectiles
    public readonly int Index;
    public readonly int MaxActive;
    public readonly PoolFull WhenFull;
    public readonly int Lifetime;
    public readonly ProjectileMovement Movement;
    public readonly DMVector Velocity;
    public readonly DM64 Acceleration;
    public readonly DM64 MaxSpeed;
    public readonly DM64 Gravity;
    public readonly DM64 MaxFallSpeed;
    public readonly int ReturnAfter;
    public readonly DM64 ReturnSpeed;
    public readonly int Health;
    public readonly bool CanBeHit;
    public readonly ProjectileHit OnHit;
    public readonly ProjectileStage OnStage;
    public readonly DM64 Bounciness;
    public readonly DMVector BodySize;
    public readonly int RehitInterval;

    // boxUnit converts the body from box units, like the boxes already are
    public ProjectileDefinition(int index, ProjectileFile file, DM64 boxUnit, StateDefinition state)
        : base(state)
    {
        Index = index;
        MaxActive = Math.Max(0, file.MaxActive);
        WhenFull = file.WhenFull;
        Lifetime = Math.Max(0, file.Lifetime);
        Movement = file.Movement;
        Velocity = file.Velocity;
        Acceleration = file.Acceleration;
        MaxSpeed = DM64.Max(new DM64(0), file.MaxSpeed);
        Gravity = file.Gravity;
        MaxFallSpeed = DM64.Max(new DM64(0), file.MaxFallSpeed);
        ReturnAfter = Math.Max(0, file.ReturnAfter);
        ReturnSpeed = file.ReturnSpeed;
        Health = Math.Max(1, file.Health);
        CanBeHit = file.CanBeHit;
        OnHit = file.OnHit;
        OnStage = file.OnStage;
        Bounciness = file.Bounciness;
        BodySize = new DMVector(DM64.Max(MinBodySide, file.BodySize.x * boxUnit), DM64.Max(MinBodySide, file.BodySize.y * boxUnit));
        RehitInterval = Math.Max(0, file.RehitInterval);
    }

    // A body with no size would never touch the stage
    private static readonly DM64 MinBodySide = new DM64(1) / 100;
}

// A projectile one sprite spawns
public sealed class SpawnDefinition
{
    // The file's id, so the editor can follow it
    public readonly int Id;
    // Index into CharacterDefinition.Projectiles
    public readonly int Projectile;
    // Relative to the spawner's root, facing right, in world units
    public readonly DMVector Offset;

    public SpawnDefinition(int id, int projectile, DMVector offset)
    {
        Id = id;
        Projectile = projectile;
        Offset = offset;
    }
}

// A move. Played through the shared Attack state, which hands this to everything that reads the current state
public sealed class AttackDefinition : StateDefinition
{
    // Place in CharacterDefinition.Attacks, which is what rollback stores
    public readonly int Index;
    public readonly AttackInput Input;
    public readonly MovementType Movement;
    // Ends in the Land state on touching the ground
    public readonly bool CancelOnLand;

    public AttackDefinition(int index, AttackInput input, MovementType movement, bool cancelOnLand, StateDefinition state)
        : base(state)
    {
        Index = index;
        Input = input;
        Movement = movement;
        CancelOnLand = cancelOnLand;
    }
}

// A run of the state's sprites, spread evenly over its own length
public sealed class PhaseDefinition
{
    // Index of the phase to play when this one runs out, or EndsState
    public const int EndsState = -1;

    public readonly int Start;
    public readonly int SpriteCount;
    // Ticks, at least SpriteCount unless the file was edited by hand
    public readonly int Length;
    public readonly int Next;
    // Ticks of landing lag for an attack that cancels on land touching down in this phase, or -1 for the character's default
    public readonly int LandingLag;

    public PhaseDefinition(int start, int spriteCount, int length, int next, int landingLag = -1)
    {
        Start = start;
        SpriteCount = spriteCount;
        Length = length;
        Next = next;
        LandingLag = landingLag;
    }

    // length stands in for Length when it isn't 0, so the phase's sprites spread over that many ticks instead
    public int SpriteAt(uint ticksInPhase, int length = 0)
    {
        if (length <= 0) length = Length;
        int tick = ticksInPhase >= length ? length - 1 : (int)ticksInPhase;
        return Start + SpriteSequenceMath.EntryAt(tick, SpriteCount, length);
    }
}

// How a sheet is cut into sprites, for Sprite3D's Hframes and Vframes
public readonly struct SpriteGrid
{
    public readonly int Columns;
    public readonly int Rows;

    public SpriteGrid(int columns, int rows)
    {
        Columns = columns;
        Rows = rows;
    }

    public int Count => Columns * Rows;
}

// What a hitbox deals. Each hitbox has its own, so a sweet spot and a sour spot in one hit group can differ
public sealed class HitDefinition
{
    public readonly int Damage;
    public readonly DMVector Knockback;
    // See BoxFile.KnockbackScaling
    public readonly DM64 KnockbackScaling;

    public HitDefinition(int damage, DMVector knockback, DM64 knockbackScaling)
    {
        Damage = damage;
        Knockback = knockback;
        KnockbackScaling = knockbackScaling;
    }

    public DMVector KnockbackFacing(Character.Direction facing) => BoxDefinition.Mirror(Knockback, facing);
}

// One box on one sprite, in world units
public sealed class BoxDefinition
{
    // Shared with copies of the box on other sprites, so the editor can follow it
    public readonly int Id;
    public readonly BoxType Type;
    // Index of the box's hit group within its state. Boxes in a group share one hit per target. -1 on non hitboxes
    public readonly int HitGroupIndex;
    // Hitboxes only, null otherwise
    public readonly HitDefinition Hit;
    // Relative to the character root, facing right
    public readonly DMVector Center;
    public readonly DMVector Size;

    public BoxDefinition(int id, BoxType type, int hitGroupIndex, HitDefinition hit, DMVector center, DMVector size)
    {
        Id = id;
        Type = type;
        HitGroupIndex = hitGroupIndex;
        Hit = hit;
        Center = center;
        Size = size;
    }

    public DMVector CenterFacing(Character.Direction facing) => Mirror(Center, facing);

    // Data is authored facing right
    public static DMVector Mirror(DMVector v, Character.Direction facing)
    {
        return facing == Character.Direction.Right ? v : new DMVector(-v.x, v.y);
    }
}
