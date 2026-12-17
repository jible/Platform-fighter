using Godot;

// Runtime side of a hit group: which entities it has hit since it was last cleared.
// Definitions are shared by every instance of a character, so this memory lives on the character instead,
// one per group index, and is reused by whichever state the character is in
public class HitGroup
{
    private readonly SerializableProperty<HitList> hits = new();

    // A full group counts every entity as hit, so nothing is hit twice once it runs out of room
    public bool HasHit(IEntity entity) => hits.Value.Contains(entity.EntityId) || hits.Value.IsFull;

    public void MarkHit(IEntity entity)
    {
        if (hits.Value.Contains(entity.EntityId)) return;
        if (!hits.Value.TryAdd(entity.EntityId))
        {
            GD.PushError($"A hit group hit more than {HitList.Capacity} entities before it was cleared");
        }
    }

    public void Clear() => hits.Value.Clear();

    public static HitGroup[] CreateSet(int count)
    {
        var groups = new HitGroup[count];
        for (int i = 0; i < count; i++)
        {
            groups[i] = new HitGroup();
        }
        return groups;
    }
}

// The ids a hit group has hit, in the order it hit them. Fixed size and unmanaged, so it fits in a SerializableProperty.
// Sized by how many things one group hits, not by how many entities the world has
public unsafe struct HitList
{
    // Far more than one move should ever hit. Running out is a bug, see HitGroup.MarkHit
    public const int Capacity = 16;

    private int count;
    private fixed int ids[Capacity];

    public readonly bool IsFull => count == Capacity;

    public readonly bool Contains(int id)
    {
        for (int i = 0; i < count; i++)
        {
            if (ids[i] == id) return true;
        }
        return false;
    }

    // False when full
    public bool TryAdd(int id)
    {
        if (IsFull) return false;
        ids[count++] = id;
        return true;
    }

    // Zeroes the old ids too, so the desync hash only covers live data
    public void Clear() => this = default;
}
