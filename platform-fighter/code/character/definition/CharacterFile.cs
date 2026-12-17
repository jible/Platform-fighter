using System;
using System.Collections.Generic;

// The hand authored half of a character's JSON. Written by the hitbox editor, read once at load and
// built into a CharacterDefinition. Nothing reads these classes during a tick.
// Read and written with Newtonsoft through CharacterFileJson, which saves enums by name and DM64 as decimals.
// Positions are authored facing right and mirrored at runtime.
// Box offsets and sizes are in the character's box units: sprite pixels (y up, 0,0 at the sprite's center)
// for sprite characters, world units for models. The builder converts them, see VisualData.BoxUnit.
// Everything is per sprite of the state's sheet. Models have no sprites yet, so they'll need frames of their own

[Serializable]
public class CharacterFile
{
    // Bump when the layout changes, so old files can be upgraded on load.
    // 3 split states into phases and gave each sprite its own boxes
    public int Version = CurrentVersion;
    public const int CurrentVersion = 3;
    // Keyed by the CharacterStateId name, not its number, so reordering the enum does not remap data
    public Dictionary<string, StateFile> States = new();
    // Keyed by attack name, which also names the sheet, like a state.
    // Names are shared with states, so an attack can't be named after a CharacterStateId
    public Dictionary<string, AttackFile> Attacks = new();
    // Keyed by projectile name, which also names the sheet, like an attack. Shares names with states and attacks.
    // Spawned by any state's sprites, see FrameFile.Spawns
    public Dictionary<string, ProjectileFile> Projectiles = new();
    // Override the character's BodyData.Size and VisualData.Offset, so the editor can tune them.
    // Null keeps the value from code, see CharacterFiles.LoadData
    public DMVector? BodySize;
    public DMVector? VisualOffset;
    // Override the character's movement data, so the property editor can tune it. Null keeps the section from code.
    // A section replaces the code's whole section, so a field missing from it takes the class default, not the code's value.
    // The property editor always saves every field, so that only matters for hand edited files
    public GroundMovementData Ground;
    public AirMovementData Air;
    public JumpData Jump;
    public CombatData Combat;
    // Override how the character is drawn, so a character needs no code of its own. Null keeps the values from code.
    // Like the movement sections, it replaces all of them at once
    public VisualFile Visuals;
}

// The parts of VisualData a character's file can set. The offset isn't here, since VisualOffset already holds it
[Serializable]
public class VisualFile
{
    public VisualKind Kind = VisualKind.Sprite;
    public string DefaultAnimation;
    public int SpriteFrameWidth = 0;
    public DM64 PixelSize = new DM64(1) / 100;
}

// A state's sheet is found by its name, see CharacterFiles.AnimationName, so it has no path of its own
[Serializable]
public class StateFile
{
    // How the sheet is cut up. Null until the grid is set, which plays a single row sheet on its own
    public SpriteFile Sprite;
    // In play order, covering every sprite of the sheet in order with no gaps. The first always plays first
    public List<PhaseFile> Phases = new();
    // One per sprite of the sheet, holding that sprite's boxes. Boxes never carry over from one sprite to the next
    public List<FrameFile> Frames = new();
    // Shared by every frame and phase, so boxes on different frames can share one hit
    public List<HitGroupFile> HitGroups = new();
    // Handed to the next box, group or phase created in this state, so ids stay stable when others are deleted
    public int NextBoxId;
    public int NextHitGroupId;
    public int NextPhaseId;
    public int NextSpawnId;
    // Only written once a spawn exists, so files without projectiles don't change
    public bool ShouldSerializeNextSpawnId() => NextSpawnId != 0;
    // Leaves for the Fall state on any tick it's played off the ground, like a grounded attack carried off a ledge
    public bool CancelInAir;
}

// A run of the sheet's sprites, played over its own length.
// Its sprites are spread evenly over Length, so tuning how a phase feels never touches the art
[Serializable]
public class PhaseFile
{
    // Unique within its state only. What OnEnd targets point at, so renaming or moving a phase breaks nothing
    public int Id;
    // Editor display only
    public string Name = "";
    // Sprites it plays, inclusive on both ends
    public int Start;
    public int End;
    // Ticks it plays for. The editor keeps it at least the sprite count, so every sprite shows for a tick
    public int Length = 1;
    public PhaseEnd OnEnd = PhaseEnd.Next;
    // Phase id OnEnd goes to, for PhaseEnd.Phase only
    public int Target = NoPhase;
    // Ticks of landing lag when an attack that cancels on land touches down during this phase.
    // Null uses the character's AirMovementData.LandingLag. Only read for attacks with CancelOnLand
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public int? LandingLag;

    public const int NoPhase = -1;

    public int SpriteCount => End - Start + 1;
}

// What a phase does when its length runs out. Saved by name, so renaming a value breaks existing files
public enum PhaseEnd
{
    // The next phase, or the state ends after the last one
    Next,
    // Plays itself again, which is how a state loops
    Restart,
    First,
    // The phase whose id is PhaseFile.Target
    Phase,
}

// Everything on one sprite of the sheet
[Serializable]
public class FrameFile
{
    public List<BoxFile> Boxes = new();
    // Projectiles spawned on the first tick this sprite shows, each time it does
    public List<SpawnFile> Spawns = new();
    // Only written when there are some, so files without projectiles don't change
    public bool ShouldSerializeSpawns() => Spawns.Count > 0;
}

// One projectile spawned by a sprite. Spawns face the same way as whatever spawned them
[Serializable]
public class SpawnFile
{
    // Unique within its state only. For the editor
    public int Id;
    // Name of one of the character's projectiles
    public string Projectile = "";
    // Where it spawns, relative to the spawner's root, in box units, facing right
    public DMVector Offset;
}

// A projectile: a state of its own with its own sheet, phases and boxes, played by a pooled slot instead of the character.
// Its hitboxes hit like a character's. Its hurtboxes can be hit, and its hitboxes clank with any opposing hitbox.
// Each hit or clank takes the hit's damage, at least 1, from its health, and it breaks when that runs out.
// It also ends when its lifetime runs out, when its last phase ends, when it leaves the stage's perimeter,
// or as OnHit and OnStage say. Velocities are in world units per second and facing right, like the character's
[Serializable]
public class ProjectileFile : StateFile
{
    // How many can be out at once. Each is a slot made when the match starts, so this is the pool's size
    public int MaxActive = 1;
    public PoolFull WhenFull = PoolFull.Refuse;
    // Ticks it lasts. 0 lasts until its last phase ends, so a phase that restarts lasts until something breaks it
    public int Lifetime = 120;

    public ProjectileMovement Movement = ProjectileMovement.Straight;
    // Velocity it spawns with, facing right. Every kind but Stationary
    public DMVector Velocity = new DMVector(20, 0);
    // Straight only: speed gained per second along its direction, negative to slow down
    public DM64 Acceleration;
    // Straight only: the most speed Acceleration builds to. 0 has no cap
    public DM64 MaxSpeed;
    // Arc only
    public DM64 Gravity = new DM64(30);
    // Arc only: the fastest it falls. 0 has no cap
    public DM64 MaxFallSpeed;
    // Boomerang only: ticks it flies out before turning back to its owner, and its speed coming back. Caught on touching them
    public int ReturnAfter = 30;
    public DM64 ReturnSpeed = new DM64(20);

    // Damage it takes from hits and clanks before it breaks
    public int Health = 1;
    // Whether opposing hitboxes can hit or clank with it at all. Off, it passes through every attack
    public bool CanBeHit = true;
    public ProjectileHit OnHit = ProjectileHit.Break;
    public ProjectileStage OnStage = ProjectileStage.Break;
    // Bounce only: how much speed it keeps off the stage. 1 keeps it all
    public DM64 Bounciness = new DM64(1);
    // What touches the stage, in box units like its boxes, centered on its position
    public DMVector BodySize = new DMVector(16, 16);
    // Ticks between its hit groups forgetting what they hit, so it hits again. 0 hits each target once
    public int RehitInterval;
}

// What spawning does when every slot is out. Saved by name, so renaming a value breaks existing files
public enum PoolFull
{
    // Nothing spawns
    Refuse,
    // The one out longest is taken back and spawned again
    ReplaceOldest,
}

// How a projectile moves. Saved by name, so renaming a value breaks existing files
public enum ProjectileMovement
{
    // Keeps its velocity, changed only by Acceleration
    Straight,
    // Falls under Gravity
    Arc,
    // Never moves, like a trap
    Stationary,
    // Flies out, then comes back to its owner and ends when it reaches them
    Boomerang,
}

// What a projectile does after its hitbox lands on something. Clanks don't count. Saved by name
public enum ProjectileHit
{
    Break,
    // Keeps going. Its hit groups still only hit each target once, see RehitInterval
    Pierce,
}

// What a projectile does on touching the stage or a platform's top. Saved by name
public enum ProjectileStage
{
    // Passes through
    Pass,
    Break,
    // Sticks where it touched
    Stop,
    // Bounces off, keeping Bounciness of its speed
    Bounce,
}

// A move, played by the shared Attack state. Everything a state has, plus what starts it
[Serializable]
public class AttackFile : StateFile
{
    public AttackInput Input;
    // Not read by CharacterMovement yet
    public MovementType Movement = MovementType.IgnoreInput;
    // Ends the attack in the Land state on touching the ground, for aerials. Anything special on landing,
    // like a landing hitbox, is up to whatever plays after it
    public bool CancelOnLand;
}

// The input that starts an attack. Each input starts at most one of a character's attacks
[Serializable]
public struct AttackInput : IEquatable<AttackInput>
{
    public AttackButton Button;
    // Relative to facing, so the data never deals with sides
    public StickDirection Direction;
    public AttackContext Context;

    public AttackInput(AttackButton button, StickDirection direction, AttackContext context)
    {
        Button = button;
        Direction = direction;
        Context = context;
    }

    public bool Equals(AttackInput other) => Button == other.Button && Direction == other.Direction && Context == other.Context;
    public override bool Equals(object obj) => obj is AttackInput other && Equals(other);
    public override int GetHashCode() => ((int)Button * 8 + (int)Direction) * 8 + (int)Context;
    public override string ToString() => $"{Context} {Direction} {Button}";
}

// Saved by name, so renaming a value breaks existing files
public enum AttackButton
{
    // Light, see ControllerState.ButtonTypes.LIGHT
    A,
    // Special. Wins when both are pressed on the same tick
    B,
}

// Saved by name, so renaming a value breaks existing files
public enum StickDirection
{
    Neutral,
    Up,
    Down,
    Forward,
    Back,
}

// Saved by name, so renaming a value breaks existing files
public enum AttackContext
{
    Ground,
    Air,
}

// How a state moves the character. Saved by name, so renaming a value breaks existing files
public enum MovementType
{
    // Stick input, drag and gravity as normal
    Standard,
    // Velocity held at zero
    Freeze,
    // Drag and gravity, but the stick does nothing
    IgnoreInput,
    // Directional influence: the stick nudges knockback
    DI,
}

// The state's sheet as a grid of sprites, numbered left to right then top to bottom from 0
[Serializable]
public class SpriteFile
{
    public int Columns = 1;
    public int Rows = 1;
    // The sheet's size in pixels when the grid was last set, so the editor can tell when sprites were added or
    // removed and ask where, before the frame data drifts onto the wrong sprites. 0 when unknown
    public int SheetWidth;
    public int SheetHeight;

    public int Count => Math.Max(1, Columns) * Math.Max(1, Rows);
}

// Boxes in one group share a single hit, so a multi box attack only connects once per target.
// What the hit deals belongs to each box, and the best overlapping box in the group lands
[Serializable]
public class HitGroupFile
{
    public int Id;
    public string Name = "";
}

// Saved by name, so renaming a value breaks existing files
public enum BoxType
{
    // Can be hit
    Hurtbox,
    // Deals hits
    Hitbox,
    // Body collision that keeps characters apart
    Pushbox,
}

// One box on one sprite. Copying it to the next sprite keeps its id and name, so the editor can follow it
[Serializable]
public class BoxFile
{
    // Unique within its state only, shared by copies of the box on other sprites
    public int Id;
    // Editor display only
    public string Name = "";
    public BoxType Type;
    // Hit group id. Every hitbox has one, other boxes leave it at NoHitGroup
    public int HitGroup = NoHitGroup;
    // What the box deals. Only hitboxes use these
    public int Damage;
    // Facing right, mirrored with the attacker
    public DMVector Knockback;
    // How much more knockback the hit deals as the target's health runs out. 0 never grows, 1 doubles at no health.
    // Defaults to 1, so boxes saved before this existed load with it
    public DM64 KnockbackScaling = new DM64(1);
    // Center of the box, relative to the character root
    public DMVector Offset;
    // Full width and height
    public DMVector Size;

    public const int NoHitGroup = -1;
}
