using Godot;
using System.Collections.Generic;

// A character's projectiles: MaxActive slots of every projectile they have, made when the character is.
// Nothing is made or freed during a match, so spawning only switches a slot on. Plain C#, owned by the character
public class ProjectilePool
{
    // Every slot, by projectile index then slot, which is the order they're ticked and their boxes gathered in
    public readonly Projectile[] Slots;
    // Indexed by projectile index
    private readonly Projectile[][] byType;

    // parent holds the slots. It must not be a DeterministicNode3D, so the slots move in world space
    public ProjectilePool(Character owner, Node parent)
    {
        ProjectileDefinition[] projectiles = owner.Definition.Projectiles;
        byType = new Projectile[projectiles.Length][];
        var slots = new List<Projectile>();
        for (int type = 0; type < projectiles.Length; type++)
        {
            ProjectileDefinition definition = projectiles[type];
            byType[type] = new Projectile[definition.MaxActive];
            for (int i = 0; i < definition.MaxActive; i++)
            {
                var slot = new Projectile { Name = $"{definition.Name} {i}" };
                slot.Configure(owner, definition);
                parent.AddChild(slot);
                byType[type][i] = slot;
                slots.Add(slot);
            }
        }
        Slots = slots.ToArray();
    }

    // Spawns into the first free slot. With every slot out, takes back the one out longest, the first on a tie,
    // or spawns nothing, as the projectile's WhenFull says. root is the spawner's position, in world space
    public void Spawn(SpawnDefinition spawn, DMVector root, Character.Direction facing)
    {
        Projectile[] slots = byType[spawn.Projectile];
        Projectile chosen = null;
        foreach (var slot in slots)
        {
            if (slot.isActive) continue;
            chosen = slot;
            break;
        }
        if (chosen == null)
        {
            if (slots.Length == 0 || slots[0].Definition.WhenFull == PoolFull.Refuse) return;
            chosen = slots[0];
            foreach (var slot in slots)
            {
                if (slot.TicksAlive > chosen.TicksAlive) chosen = slot;
            }
        }
        chosen.Spawn(root + BoxDefinition.Mirror(spawn.Offset, facing), facing);
    }
}
