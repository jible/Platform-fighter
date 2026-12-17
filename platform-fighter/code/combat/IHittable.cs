// Anything the HitboxManager can hit: characters and projectiles. Hurtboxes belong to one, and so do hitboxes,
// so a hit knows both what landed it and what it landed on
public interface IHittable : IEntity
{
    // The character whose side this is on. Boxes on the same player's side never hit each other, so a character's
    // projectiles pass through them and each other. A character is its own player
    Character Player { get; }

    // Called at the end of a tick, once every hit for it has been found. Runs again when a rollback resimulates
    // the tick, so anything done here must be rollback state.
    // facing is the way whatever landed the hit faces, which the knockback is mirrored by
    void ReceiveHit(Character attacker, HitDefinition hit, Character.Direction facing);
}
