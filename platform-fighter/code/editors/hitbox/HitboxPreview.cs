using Godot;
using System;

// The hitbox editor's view of the character: the same view the game draws with, plus one sprite's boxes.
// Boxes are read from the built definition, so they're scaled exactly as in play.
// Lives in the editor's SubViewport, whose own world keeps it apart from everything else.
// Plain C#, owned by the HitboxEditor, which redraws it after every refresh and disposes it on exit
public class HitboxPreview : IDisposable
{
    // Unselected boxes are drawn fainter, so the one being edited stands out
    private const float SelectedAlpha = 0.7f;
    private const float UnselectedAlpha = 0.35f;
    // In front of the sprite, which sits at z = 0
    private const float BoxZ = 0.1f;
    private const float BoxThickness = 0.01f;

    public Color HurtboxColor = new(1f, 0.85f, 0.1f);
    public Color HitboxColor = new(1f, 0.15f, 0.15f);
    public Color PushboxColor = new(0.2f, 0.5f, 1f);
    public Color BodyColor = new(0.2f, 0.9f, 0.4f);
    // Where spawns put their projectile, drawn as the projectile's body
    public Color SpawnColor = new(0.2f, 0.9f, 0.95f);

    public const int NoSpawn = -1;

    // Stands in for the character root, so the view and boxes are placed relative to it
    private readonly Node3D root;
    private readonly DebugBoxDrawer drawer;
    private ICharacterView view;
    // Projectiles draw centered, without the character's offset, like they do in play
    private ICharacterView projectileView;
    // The view reads its visuals from this, so a reload, which loads new data, needs a new view
    private CharacterData viewFor;

    public HitboxPreview(Node3D root)
    {
        this.root = root;
        drawer = new DebugBoxDrawer(root);
    }

    // 0 when there's no view, or the animation doesn't step
    public int FrameCount(string animation) => view?.FrameCount(animation) ?? 0;

    // Only rebuilds the view when the data changes, so its loaded sheets are kept between redraws.
    // data is the editor's own copy, see HitboxEditorManager.Data
    public void SetCharacter(CharacterId characterId, CharacterData data)
    {
        if (viewFor == data) return;
        if (view is Node oldView) oldView.QueueFree();
        if (projectileView is Node oldProjectileView) oldProjectileView.QueueFree();
        view = CharacterViews.Create(characterId, data);
        if (view is Node viewNode) root.AddChild(viewNode);
        projectileView = CharacterViews.CreateProjectile(characterId, data);
        if (projectileView is Node projectileNode) root.AddChild(projectileNode);
        viewFor = data;
    }

    // stateName is any CharacterStateId name, attack or projectile. A state with no data shows the start of the sheet named
    // after it, like the game does. body is the physics body's size to draw over everything, or null to leave it out.
    // Spawns are always drawn faintly, and selectedSpawnId's brighter, so boxes can be lined up with them
    public void Show(CharacterDefinition definition, string stateName, int sprite, int selectedBoxId, DMVector? body = null, int selectedSpawnId = NoSpawn)
    {
        StateDefinition state = definition.GetStateOrAttack(stateName);
        bool isProjectile = state is ProjectileDefinition;
        if (view is Node3D viewNode) viewNode.Visible = !isProjectile;
        if (projectileView is Node3D projectileNode) projectileNode.Visible = isProjectile;
        if (state == null)
        {
            view?.Show(CharacterFiles.AnimationName(stateName), null, 0, Character.Direction.Right);
            DrawBody(body);
            drawer.Submit();
            return;
        }

        sprite = Math.Clamp(sprite, 0, state.Grid.Count - 1);
        (isProjectile ? projectileView : view)?.Show(state.AnimationName, state.Grid, sprite, Character.Direction.Right);
        // What touches the stage, under its boxes
        if (state is ProjectileDefinition projectile) DrawRect(DMVector.zero, projectile.BodySize, BodyColor, UnselectedAlpha);

        // The selected box last, so it draws over the rest
        BoxDefinition selected = null;
        foreach (BoxDefinition box in state.BoxesAt(sprite))
        {
            if (box.Id == selectedBoxId) selected = box;
            else Draw(box, UnselectedAlpha);
        }
        if (selected != null) Draw(selected, SelectedAlpha);
        DrawSpawns(definition, state.SpawnsAt(sprite), selectedSpawnId);
        DrawBody(body);
        drawer.Submit();
    }

    private void DrawSpawns(CharacterDefinition definition, SpawnDefinition[] spawns, int selectedSpawnId)
    {
        foreach (var spawn in spawns)
        {
            DMVector size = definition.Projectiles[spawn.Projectile].BodySize;
            DrawRect(spawn.Offset, size, SpawnColor, spawn.Id == selectedSpawnId ? SelectedAlpha : UnselectedAlpha);
        }
    }

    private void DrawRect(DMVector center, DMVector size, Color color, float alpha)
    {
        color.A = alpha;
        drawer.Draw(center.ToVector3(BoxZ), size.ToVector3(BoxThickness), color);
    }

    // Centered on the root, like the body is centered on the character's position
    private void DrawBody(DMVector? body)
    {
        if (!body.HasValue) return;
        Color color = BodyColor;
        color.A = SelectedAlpha;
        drawer.Draw(new Vector3(0, 0, BoxZ), body.Value.ToVector3(BoxThickness), color);
    }

    public void Dispose()
    {
        drawer.Dispose();
    }

    private void Draw(BoxDefinition box, float alpha)
    {
        Color color = box.Type switch
        {
            BoxType.Hitbox => HitboxColor,
            BoxType.Pushbox => PushboxColor,
            _ => HurtboxColor,
        };
        color.A = alpha;
        drawer.Draw(box.Center.ToVector3(BoxZ), box.Size.ToVector3(BoxThickness), color);
    }
}
