using System.Collections.Generic;

// Resolves hits each tick between characters and their projectiles, from the boxes in their definitions.
// Separate from the physics server: boxes are frame data, not physics objects, and only share its overlap math.
// Ticked right after physics, so it sees every character's and projectile's final position for the tick.
//
// Gathers every active hit and hurt box once, then checks each hitbox against every other owner's hurtboxes,
// and against every other owner's projectile hitboxes, which is a clank. A clank hits the projectile like a hurtbox would,
// so two projectiles clanking both take the other's damage, and an attack swatting a projectile breaks it without being hurt.
// Everything runs in player number order, then each character's own boxes before their projectiles', in slot order,
// then box order, so every machine resolves the same hits.
// All hits are found before any are applied, so two things hitting each other on the same tick both land.
// Holds no state between ticks. What each hit group has already hit lives in its owner's HitGroups, so it rolls back.
// A world system, added by the PlayManager, since the world itself knows nothing about characters
public class HitboxManager : IWorldSystem
{
    private struct PendingHit
    {
        // What landed it, and the character whose side that's on
        public IHittable Source;
        public Character Attacker;
        public IHittable Target;
        public HitDefinition Hit;
        public Character.Direction Facing;
        // Hitbox on hitbox. Doesn't count as landing, so a projectile that breaks on hit doesn't break from clanking
        public bool Clank;
    }

    private struct PendingMark
    {
        public HitGroup Group;
        public IHittable Target;
    }

    // In player number order
    private readonly Character[] characters;
    // Only live for the duration of a tick, kept to avoid allocating every tick.
    // The box lists hold the last tick's boxes until the next one, so they can be drawn between ticks
    private readonly List<Box> hitboxes = new();
    private readonly List<Box> hurtboxes = new();
    private readonly List<PendingHit> hits = new();
    private readonly List<PendingMark> marks = new();

    public IReadOnlyList<Box> Hitboxes => hitboxes;
    public IReadOnlyList<Box> Hurtboxes => hurtboxes;

    public HitboxManager(Character[] characters)
    {
        this.characters = characters;
    }

    public void Tick()
    {
        // A new state starts with nothing hit. TicksInState is only 0 here on the tick a state was entered.
        // Projectiles clear their own, when they spawn and every RehitInterval
        foreach (var character in characters)
        {
            if (character.StateMachine.TicksInState == 0)
            {
                foreach (var group in character.HitGroups)
                {
                    group.Clear();
                }
            }
        }

        hitboxes.Clear();
        hurtboxes.Clear();
        foreach (var character in characters)
        {
            GatherBoxes(character);
            foreach (var projectile in character.Projectiles.Slots)
            {
                GatherBoxes(projectile);
            }
        }

        hits.Clear();
        marks.Clear();
        foreach (var hitbox in hitboxes)
        {
            FindHits(hitbox);
            FindClanks(hitbox);
        }

        // Marked only after every box is checked, so a group's first overlapping box can't
        // shut out a better box later in the same group, like a sour spot listed before the sweet spot
        foreach (var mark in marks)
        {
            mark.Group.MarkHit(mark.Target);
        }

        foreach (var hit in hits)
        {
            hit.Target.ReceiveHit(hit.Attacker, hit.Hit, hit.Facing);
            if (!hit.Clank && hit.Source is Projectile projectile) projectile.OnLandedHit();
        }
    }

    private void GatherBoxes(Character character)
    {
        StateDefinition state = character.StateMachine.CurrentDefinition;
        if (state == null) return;
        GatherBoxes(character, state.BoxesAt(character.StateMachine.CurrentSprite), character.HitGroups,
            character.SimTransform.GlobalPosition, character.direction);
    }

    private void GatherBoxes(Projectile projectile)
    {
        if (!projectile.isActive) return;
        GatherBoxes(projectile, projectile.Definition.BoxesAt(projectile.CurrentSprite), projectile.HitGroups,
            projectile.SimTransform.GlobalPosition, projectile.Facing);
    }

    // Only the showing sprite's boxes exist, so a phase cut short takes its hitboxes with it
    private void GatherBoxes(IHittable source, BoxDefinition[] boxes, HitGroup[] groups, DMVector root, Character.Direction facing)
    {
        foreach (var box in boxes)
        {
            DMVector center = root + box.CenterFacing(facing);
            if (box.Type == BoxType.Hurtbox)
            {
                hurtboxes.Add(Box.Hurtbox(source, center, box.Size));
            }
            else if (box.Type == BoxType.Hitbox)
            {
                hitboxes.Add(Box.Hitbox(source, center, box.Size, groups[box.HitGroupIndex], box.Hit, facing));
            }
        }
    }

    private void FindHits(Box hitbox)
    {
        foreach (var hurtbox in hurtboxes)
        {
            if (hurtbox.Player == hitbox.Player) continue;
            if (!CanHit(hitbox, hurtbox.Source)) continue;
            if (!hitbox.Overlaps(hurtbox)) continue;
            Add(hitbox, hurtbox.Source, clank: false);
        }
    }

    // Only projectiles clank. A character's hitbox touching another character's does nothing yet
    private void FindClanks(Box hitbox)
    {
        foreach (var other in hitboxes)
        {
            if (other.Player == hitbox.Player || other.Source is not Projectile) continue;
            if (!CanHit(hitbox, other.Source)) continue;
            if (!hitbox.Overlaps(other)) continue;
            Add(hitbox, other.Source, clank: true);
        }
    }

    // A group hits a target once. This only sees earlier ticks, since this tick's marks are applied after
    private static bool CanHit(Box hitbox, IHittable target)
    {
        if (target is Projectile projectile && !projectile.Definition.CanBeHit) return false;
        return !hitbox.Group.HasHit(target);
    }

    // Every overlapping group is marked, even if another box's hit wins below, so one move connects once
    private void Add(Box hitbox, IHittable target, bool clank)
    {
        marks.Add(new PendingMark { Group = hitbox.Group, Target = target });
        AddHit(new PendingHit
        {
            Source = hitbox.Source,
            Attacker = hitbox.Player,
            Target = target,
            Hit = hitbox.Hit,
            Facing = hitbox.Facing,
            Clank = clank,
        });
    }

    // Each source lands at most one hit on a target per tick, from whichever overlapping hitbox deals the most damage,
    // in the same group or not, clank or not. So a sweet spot beats the sour spot around it, and a projectile touching both
    // the hitbox and hurtbox of another is only hit once. A character and their projectile are separate sources, so both can land.
    // Hitboxes are checked in box order, so on a tie the first one found stays.
    // Prototype rule, to revisit with priorities
    private void AddHit(PendingHit hit)
    {
        for (int i = 0; i < hits.Count; i++)
        {
            if (hits[i].Source != hit.Source || hits[i].Target != hit.Target) continue;

            if (hit.Hit.Damage > hits[i].Hit.Damage) hits[i] = hit;
            return;
        }
        hits.Add(hit);
    }
}
