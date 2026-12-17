using Godot;
using System;

// Everything a projectile slot needs to roll back, besides its position, velocity and whether it's out,
// which it keeps as a physics object. Unmanaged, so it fits in a SerializableProperty
public struct ProjectileData
{
    public Character.Direction Facing;
    // Ticks since it spawned
    public uint TicksAlive;
    // Index into the definition's phases, and ticks since it started
    public byte Phase;
    public uint TicksInPhase;
    public int Health;
    // Spawned since its last tick, so its next one plays its first tick instead of advancing past it
    public bool Fresh;
    // Stopped by the stage with ProjectileStage.Stop, so it never moves again
    public bool Stuck;
}

// One slot of a character's projectile pool. Made when the character is, never added or removed during a match,
// and switched on by Spawn and off when it ends, so it rolls back like anything else.
// A physics body of its own, so the physics server moves it and tells it when it touches the stage.
// Its parent isn't in the simulation, so it moves in world space, not with its owner.
// Ticked after every character, since slots sit under them in the tree, so a projectile spawned during its owner's
// tick plays its first tick on the same one
public partial class Projectile : PhysicsObject, ITickable, IHittable
{
    public int EntityId { get; set; }
    public Character Player { get; private set; }
    public ProjectileDefinition Definition { get; private set; }
    // One per hit group of the definition. Cleared when it spawns, and every RehitInterval
    public HitGroup[] HitGroups { get; private set; }

    private readonly SerializableProperty<ProjectileData> data = new();
    // Null when the owner's VisualKind isn't supported
    private ICharacterView view;

    public Character.Direction Facing => data.Value.Facing;
    public uint TicksAlive => data.Value.TicksAlive;
    public int Health => data.Value.Health;
    public int CurrentSprite => Definition.SpriteAt(data.Value.Phase, data.Value.TicksInPhase);

    private static readonly Color ShapeColor = new(1f, 0.6f, 0.1f, 0.5f);

    // Called by the owner's pool, before the world is built
    public void Configure(Character owner, ProjectileDefinition definition)
    {
        Player = owner;
        Definition = definition;
        HitGroups = HitGroup.CreateSet(definition.HitGroupCount);

        // The physics server reads these when the world is built
        shape = new Square { size = definition.BodySize };
        objectType = ObjectType.CollisionObject;
        Layer = CollisionLayers.Projectiles;
        Mask = definition.OnStage == ProjectileStage.Pass ? 0 : CollisionLayers.Stage | CollisionLayers.Platforms;
        renderColor = ShapeColor;
        isActive = false;
        Colliding += (_, _, side) => OnStageContact(side);

        view = CharacterViews.CreateProjectile(owner.CharacterId, owner.Data);
        if (view is Node viewNode) AddChild(viewNode);
    }

    // Takes the slot back first if it's already out. position is in world space
    public void Spawn(DMVector position, Character.Direction facing)
    {
        isActive = true;
        SimTransform.GlobalPosition = position;
        velocity.Value = Definition.Movement == ProjectileMovement.Stationary ? DMVector.zero : BoxDefinition.Mirror(Definition.Velocity, facing);
        data.Value = new ProjectileData { Facing = facing, Health = Definition.Health, Fresh = true };
        ClearHitGroups();
    }

    // Ends it. Its velocity is zeroed, since the physics server moves inactive bodies too
    public void Despawn()
    {
        isActive = false;
        velocity.Value = DMVector.zero;
    }

    public void Tick()
    {
        if (!isActive) return;
        if (data.Value.Fresh) data.Value.Fresh = false;
        else if (!Advance()) return;

        if (Definition.EntersSprite(data.Value.Phase, data.Value.TicksInPhase))
        {
            foreach (var spawn in Definition.SpawnsAt(CurrentSprite))
            {
                Player.Projectiles.Spawn(spawn, SimTransform.GlobalPosition, Facing);
            }
        }
        // A spawn above can take this slot back when the pool is full, which leaves it out with a fresh start
        if (isActive) Move();
    }

    // Moves its clocks on a tick. False when that ended it
    private bool Advance()
    {
        ProjectileData next = data.Value;
        next.TicksAlive++;
        if (Definition.Lifetime > 0 && next.TicksAlive >= Definition.Lifetime)
        {
            Despawn();
            return false;
        }

        next.TicksInPhase++;
        PhaseDefinition phase = Definition.Phases[Math.Min(next.Phase, Definition.Phases.Length - 1)];
        if (next.TicksInPhase >= phase.Length)
        {
            if (phase.Next == PhaseDefinition.EndsState)
            {
                Despawn();
                return false;
            }
            next.Phase = (byte)phase.Next;
            next.TicksInPhase = 0;
        }
        data.Value = next;

        if (Definition.RehitInterval > 0 && next.TicksAlive % (uint)Definition.RehitInterval == 0) ClearHitGroups();
        return true;
    }

    // Sets this tick's velocity, which the physics server then applies
    private void Move()
    {
        if (data.Value.Stuck)
        {
            velocity.Value = DMVector.zero;
            return;
        }

        DMVector v = velocity.Value;
        switch (Definition.Movement)
        {
            case ProjectileMovement.Straight:
                if (Definition.Acceleration != 0)
                {
                    // Along where it's heading, which a bounce can change. Stopped, it picks its spawn direction back up
                    DMVector direction = v.Normalized();
                    if (direction == DMVector.zero) direction = BoxDefinition.Mirror(Definition.Velocity.Normalized(), Facing);
                    DM64 speed = v.GetMagnitude() + Definition.Acceleration / TickManager.TicksPerSecond;
                    if (Definition.MaxSpeed > 0) speed = DM64.Min(speed, Definition.MaxSpeed);
                    v = direction * DM64.Max(speed, new DM64(0));
                }
                break;
            case ProjectileMovement.Arc:
                v.y -= Definition.Gravity / TickManager.TicksPerSecond;
                if (Definition.MaxFallSpeed > 0 && v.y < -Definition.MaxFallSpeed) v.y = -Definition.MaxFallSpeed;
                break;
            case ProjectileMovement.Stationary:
                v = DMVector.zero;
                break;
            case ProjectileMovement.Boomerang:
                if (data.Value.TicksAlive >= Definition.ReturnAfter)
                {
                    DMVector position = SimTransform.GlobalPosition;
                    DMVector owner = Player.SimTransform.GlobalPosition;
                    // Caught. Only on the way back, since it starts on top of them
                    if (Overlap.Boxes(position, Definition.BodySize, owner, Player.Data.Body.Size))
                    {
                        Despawn();
                        return;
                    }
                    v = (owner - position).Normalized() * Definition.ReturnSpeed;
                }
                break;
        }
        velocity.Value = v;
    }

    // Raised by the physics server after it pushed this out of the stage. side is nonzero on the axis it touched,
    // and the sign of the velocity it touched with
    private void OnStageContact(DMVector side)
    {
        if (!isActive) return;
        switch (Definition.OnStage)
        {
            case ProjectileStage.Break:
                Despawn();
                break;
            case ProjectileStage.Stop:
                data.Value.Stuck = true;
                velocity.Value = DMVector.zero;
                break;
            case ProjectileStage.Bounce:
                // Pointed away from the side it touched rather than flipped, so touching two blocks of one floor
                // on the same tick doesn't flip it back into them
                DMVector v = velocity.Value;
                if (side.x != 0) v.x = -side.x * v.x.Abs() * Definition.Bounciness;
                if (side.y != 0) v.y = -side.y * v.y.Abs() * Definition.Bounciness;
                velocity.Value = v;
                break;
        }
    }

    // Every hit or clank takes at least 1, so a hitbox with no damage still breaks it
    public void ReceiveHit(Character attacker, HitDefinition hit, Character.Direction facing)
    {
        if (!isActive) return;
        data.Value.Health -= Math.Max(1, hit.Damage);
        if (data.Value.Health <= 0) Despawn();
    }

    // Called by the HitboxManager after one of its hitboxes landed on a hurtbox. Clanks don't count
    public void OnLandedHit()
    {
        if (isActive && Definition.OnHit == ProjectileHit.Break) Despawn();
    }

    private void ClearHitGroups()
    {
        foreach (var group in HitGroups) group.Clear();
    }

    // Display only. Set every frame, since a rollback can bring a projectile back or take it away
    protected override void OnProcess(double delta)
    {
        renderShape = isActive;
        if (view is Node3D viewNode) viewNode.Visible = isActive;
        if (!isActive) return;
        view?.Show(Definition.AnimationName, Definition.Grid, CurrentSprite, Facing);
    }
}
