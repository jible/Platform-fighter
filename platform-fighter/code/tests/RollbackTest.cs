using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// Checks that rolling back gives the same match as never needing to, offline on one machine.
// Each match is played with scripted inputs, first with every input on time, hashing the state at every tick.
// Then it's played again with player 2's inputs arriving some ticks late. Until they arrive the game runs on predictions, like
// online, then every tick rolls back and runs again with the real ones. Once a tick's real inputs are all in, its state must
// match the first run's. Anything that changes the match but isn't rollback state shows up as a mismatch.
//
// Run the scene from the editor, or with --headless to quit when it's done, with exit code 1 on a failure
public partial class RollbackTest : Node
{
    // A minute of play per match
    private const int Ticks = 60 * TickManager.TicksPerSecond;
    private static readonly int[] Seeds = { 1, 2, 3 };
    // Ticks late player 2's inputs arrive. 0 never rolls back, so it only checks that a match plays out the same twice
    private static readonly int[] Delays = { 0, 1, 7, 20 };
    // Enough that the match never ends early
    private const int Lives = 1000;

    private const string PlayScenePath = "uid://t16aulelxjm1";
    private const int PlayerCount = 2;
    private const int LatePlayer = 1;

    private PlayManager match;
    private StateHashes[] expected;

    // Every rollback property's hash at the start of one tick, so a mismatch can say which property it was
    private readonly record struct StateHashes(int[] Hashes);

    public override void _Ready()
    {
        bool passed = true;
        var coverage = new Coverage();
        foreach (int seed in Seeds)
        {
            ControllerState[][] script = WriteScript(new Random(seed));
            expected = new StateHashes[Ticks];
            PlayMatch(script, 0, tick => expected[tick] = Snapshot(tick), coverage);

            foreach (int delay in Delays)
            {
                string failure = null;
                PlayMatch(script, delay, tick =>
                {
                    // The inputs before this tick are all in, so its state is final
                    int finalTick = tick - Math.Max(delay - 1, 0);
                    if (failure == null && finalTick >= 0) failure = Compare(finalTick);
                });
                passed &= failure == null;
                GD.Print($"Seed {seed}, inputs {delay} ticks late: {failure ?? "passed"}");
            }
        }
        GD.Print(coverage.Report());
        GD.Print(passed ? "ROLLBACK TEST PASSED" : "ROLLBACK TEST FAILED");
        if (DisplayServer.GetName() == "headless") GetTree().Quit(passed ? 0 : 1);
    }

    // Plays a whole match tick by tick, calling onTick after each one
    private void PlayMatch(ControllerState[][] script, int delay, Action<int> onTick, Coverage coverage = null)
    {
        // Hits print, and would print again on every resimulation
        Engine.PrintToStdOut = false;
        StartMatch();
        InputManager inputs = match.InputManager;
        TickManager tickManager = match.World.TickManager;

        for (int tick = 0; tick < Ticks; tick++)
        {
            for (int player = 0; player < PlayerCount; player++)
            {
                int arrived = player == LatePlayer ? tick - delay : tick;
                if (arrived < 0) continue;
                inputs.AllControllerStates[TickManager.GetStateKey(arrived)][player] = script[arrived][player];
                inputs.LatestReceivedFrame[player] = arrived;
                // Always rolled back, even when the prediction was right, to resimulate as much as possible
                if (arrived < tick) inputs.RollbackTargetFrame = arrived;
            }
            // Offline, the tick manager only predicts while resimulating
            inputs.PredictRemoteInputs(tick);

            tickManager.Advance(1.0 / TickManager.TicksPerSecond);
            if (tickManager.CurrentTick != tick + 1) throw new InvalidOperationException($"Expected one tick to run, but went from {tick} to {tickManager.CurrentTick}");

            onTick(tick);
            coverage?.Record(match.CharacterHolder.Characters);
        }

        match.Free();
        Engine.PrintToStdOut = true;
    }

    // The real play scene, so the test always runs what a match runs. Disabled, so it doesn't tick itself
    private void StartMatch()
    {
        for (int player = 0; player < PlayerManager.MaxPlayerCount; player++)
        {
            PlayerProfile profile = null;
            if (player < PlayerCount)
            {
                // Remote players are never polled, which leaves their inputs to the script
                profile = new PlayerProfile { Character = CharacterId.Platty };
                profile.Configure(player, -1, PlayerProfile.ControllerTypes.REMOTE_PLAYER);
            }
            PlayerManager.GlobalInstance.AllPlayers[player] = profile;
        }
        match = GD.Load<PackedScene>(PlayScenePath).Instantiate<PlayManager>();
        match.ProcessMode = ProcessModeEnum.Disabled;
        match.Lives = Lives;
        AddChild(match);
    }

    // Random inputs by tick and player. Sticks and buttons are held for a while, like a person would
    private static ControllerState[][] WriteScript(Random random)
    {
        var script = new ControllerState[Ticks][];
        var sticks = new Vector2[PlayerCount];
        var stickTicks = new int[PlayerCount];
        var buttonTicks = new int[PlayerCount, (int)ControllerState.ButtonTypes.SERIALIZABLE_END];
        for (int tick = 0; tick < Ticks; tick++)
        {
            script[tick] = new ControllerState[PlayerCount];
            for (int player = 0; player < PlayerCount; player++)
            {
                if (stickTicks[player]-- <= 0)
                {
                    // Short and often neutral, so players stay near each other instead of running off the stage
                    stickTicks[player] = random.Next(2, 12);
                    sticks[player] = random.Next(2) == 0 ? Vector2.Zero : Vector2.FromAngle(random.NextSingle() * Mathf.Tau);
                }
                var state = new ControllerState();
                state.LeftStick.SetFromVector(sticks[player]);
                for (int button = 0; button < buttonTicks.GetLength(1); button++)
                {
                    if (buttonTicks[player, button] > 0) buttonTicks[player, button]--;
                    else if (random.Next(25) == 0) buttonTicks[player, button] = random.Next(1, 15);
                    state.SetButton((ControllerState.ButtonTypes)button, buttonTicks[player, button] > 0);
                }
                script[tick][player] = state;
            }
        }
        return script;
    }

    private static StateHashes Snapshot(int tick)
    {
        int key = TickManager.GetStateKey(tick);
        return new(SerializableDataManager.AllSerializableData.Select(data => data.GetHash(key)).ToArray());
    }

    // Null when the tick's state matches the first run's
    private string Compare(int tick)
    {
        int[] actual = Snapshot(tick).Hashes;
        int[] wanted = expected[tick].Hashes;
        if (actual.Length != wanted.Length) return $"FAILED, {actual.Length} rollback properties instead of {wanted.Length}";

        var wrong = Enumerable.Range(0, actual.Length).Where(i => actual[i] != wanted[i]).ToArray();
        if (wrong.Length == 0) return null;
        Dictionary<ISerializable, string> names = NameProperties();
        return $"FAILED at tick {tick}, first wrong in: "
            + string.Join(", ", wrong.Select(i => names.GetValueOrDefault(SerializableDataManager.AllSerializableData[i], $"property {i}")));
    }

    // Finds which field of which object holds each rollback property, only to make a failure readable
    private Dictionary<ISerializable, string> NameProperties()
    {
        var names = new Dictionary<ISerializable, string>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (PhysicsObject physicsObject in match.World.All<PhysicsObject>())
        {
            Visit(physicsObject, physicsObject.Name);
        }
        return names;

        void Visit(object value, string path)
        {
            if (value == null || !visited.Add(value)) return;
            if (value is ISerializable property)
            {
                names[property] = path;
                return;
            }
            if (value is Array array)
            {
                for (int i = 0; i < array.Length; i++) Visit(array.GetValue(i), $"{path}[{i}]");
                return;
            }
            for (Type type = value.GetType(); type != null && type.Assembly == typeof(RollbackTest).Assembly; type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsValueType || field.FieldType == typeof(string) || typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                    // <Life>k__BackingField is the property Life
                    Visit(field.GetValue(value), $"{path}.{field.Name.Split('>')[0].TrimStart('<')}");
                }
            }
        }
    }

    // What the scripts actually made happen, since a pass says nothing about states that never came up
    private class Coverage
    {
        private readonly HashSet<CharacterStateId> states = new();
        private readonly HashSet<string> attacks = new();
        private readonly int[] lastHealth = new int[PlayerCount];
        private int hits;
        private int deaths;
        // Each projectile slot's last recorded state, to count it coming out, taking damage and ending
        private readonly Dictionary<Projectile, (bool Active, int Health)> lastSlots = new();
        private int projectilesSpawned;
        private int projectilesDamaged;
        private int projectilesEnded;

        public void Record(Character[] characters)
        {
            for (int player = 0; player < PlayerCount; player++)
            {
                Character character = characters[player];
                states.Add(character.StateMachine.CurrentStateId);
                if (character.StateMachine.IsInState(CharacterStateId.Attack)) attacks.Add(character.Attacks.Current.Name);
                int health = character.Life.Health;
                if (health <= 0 && lastHealth[player] > 0) deaths++;
                else if (health < lastHealth[player]) hits++;
                lastHealth[player] = health;
                RecordProjectiles(character);
            }
        }

        // Taken back by a full pool on the same tick it ended reads as staying out, so this undercounts a little
        private void RecordProjectiles(Character character)
        {
            foreach (var slot in character.Projectiles.Slots)
            {
                lastSlots.TryGetValue(slot, out var last);
                if (slot.isActive && !last.Active) projectilesSpawned++;
                if (!slot.isActive && last.Active) projectilesEnded++;
                if (slot.isActive && last.Active && slot.Health < last.Health) projectilesDamaged++;
                lastSlots[slot] = (slot.isActive, slot.Health);
            }
        }

        public string Report()
        {
            var missed = Enum.GetValues<CharacterStateId>().Where(state => !states.Contains(state)).ToArray();
            return $"Covered {hits} hits, {deaths} deaths, {projectilesSpawned} projectiles spawned, {projectilesDamaged} damaged and {projectilesEnded} ended, "
                + $"attacks: {string.Join(", ", attacks.OrderBy(name => name))}. "
                + (missed.Length == 0 ? "Every state was reached" : $"States never reached: {string.Join(", ", missed)}");
        }
    }
}
