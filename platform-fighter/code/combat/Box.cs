// An active hit or hurt box on the current tick: where it is, and who it belongs to.
// Built fresh by the HitboxManager from the owner's frame data every tick, so it holds nothing between ticks
public readonly struct Box
{
    public readonly BoxType Type;
    // What the box is part of: the character, or one of their projectiles. What a hit on a hurtbox lands on
    public readonly IHittable Source;
    public readonly DMVector Center;
    public readonly DMVector Size;
    // Hitboxes only, null on hurtboxes.
    // The source's runtime memory for this box's group, shared by every box in the group
    public readonly HitGroup Group;
    // What a hit from this box deals
    public readonly HitDefinition Hit;
    // The way the source faces, which mirrors the hit's knockback
    public readonly Character.Direction Facing;

    private Box(BoxType type, IHittable source, DMVector center, DMVector size, HitGroup group, HitDefinition hit, Character.Direction facing)
    {
        Type = type;
        Source = source;
        Center = center;
        Size = size;
        Group = group;
        Hit = hit;
        Facing = facing;
    }

    // The character whose side the box is on
    public Character Player => Source.Player;

    public static Box Hitbox(IHittable source, DMVector center, DMVector size, HitGroup group, HitDefinition hit, Character.Direction facing)
        => new(BoxType.Hitbox, source, center, size, group, hit, facing);

    public static Box Hurtbox(IHittable source, DMVector center, DMVector size)
        => new(BoxType.Hurtbox, source, center, size, null, null, default);

    public bool Overlaps(Box other) => Overlap.Boxes(Center, Size, other.Center, other.Size);
}
