using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// The hitbox editor's projectile controls, made in code under the scene's own rows:
// a row to add and delete projectiles, the selected projectile's settings, and the Spawns property, which places
// the projectiles a sprite spawns. A projectile is otherwise edited like any state, so its sheet, phases and boxes
// use the same controls as everything else
public partial class HitboxEditor
{
    private const int NoSpawn = HitboxPreview.NoSpawn;
    private static readonly int SpawnsIndex = CollisionIndex + 1;

    // Editing the projectiles the current sprite spawns, instead of its boxes. SelectedType is kept for switching back
    public bool EditingSpawns { get; private set; }
    // Kept while stepping to sprites without the spawn, like SelectedBoxId
    public int SelectedSpawnId { get; private set; } = NoSpawn;

    // Adding and deleting
    private LineEdit newProjectileInput;
    private Button addProjectileButton, removeProjectileButton;
    private Label projectileProblemLabel;
    private ConfirmationDialog removeProjectileDialog;
    // Settings, shown while a projectile is selected
    private VBoxContainer projectileProperties;
    private LineEdit maxActiveInput, lifetimeInput, velocityXInput, velocityYInput, accelerationInput, maxSpeedInput,
        gravityInput, maxFallSpeedInput, returnAfterInput, returnSpeedInput, healthInput, bouncinessInput,
        projectileBodyWidthInput, projectileBodyHeightInput, rehitIntervalInput;
    private OptionButton whenFullDropdown, movementDropdown, onHitDropdown, onStageDropdown;
    private CheckBox canBeHitToggle;
    // Only shown for the movement or stage setting that reads them
    private Control velocityRow, accelerationRow, maxSpeedRow, gravityRow, maxFallSpeedRow, returnAfterRow, returnSpeedRow, bouncinessRow;
    // Spawns
    private VBoxContainer spawnProperties;
    private OptionButton spawnDropdown, spawnProjectileDropdown;
    private Button addSpawnButton, removeSpawnButton;
    private LineEdit spawnXInput, spawnYInput;
    private Label spawnHint;

    // ---------- Setup ----------

    // Called from FindControls, once the scene's own controls are found
    private void BuildProjectileControls()
    {
        Container content = (Container)cancelOnLandRow.GetParent();

        // Under the state row, since adding one selects it there
        var addRow = new HBoxContainer();
        addRow.AddChild(new Label { Text = "Projectile:", CustomMinimumSize = new Vector2(110, 0) });
        newProjectileInput = new LineEdit { PlaceholderText = "New projectile name", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        addRow.AddChild(newProjectileInput);
        addProjectileButton = new Button { Text = "Add", TooltipText = "Add a projectile with this name. Its sheet is Anims/<name>.png" };
        addRow.AddChild(addProjectileButton);
        removeProjectileButton = new Button { Text = "Delete", TooltipText = "Delete the selected projectile, and every spawn of it" };
        addRow.AddChild(removeProjectileButton);
        Control stateRow = stateDropdown.GetParent<Control>();
        stateRow.AddSibling(addRow);
        projectileProblemLabel = new Label { Modulate = WarningColor, Visible = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        addRow.AddSibling(projectileProblemLabel);

        removeProjectileDialog = new ConfirmationDialog { Title = "Delete projectile" };
        AddChild(removeProjectileDialog);

        // Just before the divider under the state's settings
        projectileProperties = new VBoxContainer();
        content.AddChild(projectileProperties);
        content.MoveChild(projectileProperties, content.GetNode<Control>("StateDivider").GetIndex());
        projectileProperties.AddChild(new Label { Text = "PROJECTILE" });

        maxActiveInput = NumberField(Row(projectileProperties, "Max Out:", "How many can be out at once. Each is a slot made when the match starts"),
            text => EditProjectileInt(text, 0, (p, v) => p.MaxActive = v), 1m);
        whenFullDropdown = EnumField<PoolFull>(Row(projectileProperties, "When Full:", "What spawning does when every slot is out"),
            value => EditProjectile(p => p.WhenFull = value));
        lifetimeInput = NumberField(Row(projectileProperties, "Lifetime:", "Ticks it lasts. 0 lasts until its last phase ends"),
            text => EditProjectileInt(text, 0, (p, v) => p.Lifetime = v), 1m);

        movementDropdown = EnumField<ProjectileMovement>(Row(projectileProperties, "Movement:", "How it moves"),
            value => EditProjectile(p => p.Movement = value));
        var velocity = Row(projectileProperties, "Velocity:", "Units per second it spawns with, facing right");
        velocityRow = velocity;
        velocityXInput = NumberField(velocity, text => EditProjectileDM(text, (p, v) => p.Velocity = new DMVector(v, p.Velocity.y)), 1m, "X");
        velocityYInput = NumberField(velocity, text => EditProjectileDM(text, (p, v) => p.Velocity = new DMVector(p.Velocity.x, v)), 1m, "Y");
        accelerationInput = NumberField(Row(projectileProperties, "Acceleration:", "Speed gained per second, negative to slow down", out accelerationRow),
            text => EditProjectileDM(text, (p, v) => p.Acceleration = v), 1m);
        maxSpeedInput = NumberField(Row(projectileProperties, "Max Speed:", "The most speed acceleration builds to. 0 has no cap", out maxSpeedRow),
            text => EditProjectileDM(text, (p, v) => p.MaxSpeed = DM64.Max(v, new DM64(0))), 1m);
        gravityInput = NumberField(Row(projectileProperties, "Gravity:", "Downward speed gained per second", out gravityRow),
            text => EditProjectileDM(text, (p, v) => p.Gravity = v), 1m);
        maxFallSpeedInput = NumberField(Row(projectileProperties, "Max Fall:", "The fastest it falls. 0 has no cap", out maxFallSpeedRow),
            text => EditProjectileDM(text, (p, v) => p.MaxFallSpeed = DM64.Max(v, new DM64(0))), 1m);
        returnAfterInput = NumberField(Row(projectileProperties, "Return After:", "Ticks it flies out before coming back", out returnAfterRow),
            text => EditProjectileInt(text, 0, (p, v) => p.ReturnAfter = v), 1m);
        returnSpeedInput = NumberField(Row(projectileProperties, "Return Speed:", "Units per second it comes back at", out returnSpeedRow),
            text => EditProjectileDM(text, (p, v) => p.ReturnSpeed = v), 1m);

        healthInput = NumberField(Row(projectileProperties, "Health:", "Damage it takes from hits and clanks before breaking. Each takes at least 1"),
            text => EditProjectileInt(text, 1, (p, v) => p.Health = v), 1m);
        var canBeHitRow = Row(projectileProperties, "Can Be Hit:", "Off, attacks and other projectiles pass through it");
        canBeHitToggle = new CheckBox();
        canBeHitToggle.Toggled += on => EditProjectile(p => p.CanBeHit = on);
        canBeHitRow.AddChild(canBeHitToggle);
        onHitDropdown = EnumField<ProjectileHit>(Row(projectileProperties, "On Hit:", "What it does after its hitbox lands. Clanks don't count"),
            value => EditProjectile(p => p.OnHit = value));
        rehitIntervalInput = NumberField(Row(projectileProperties, "Rehit Every:", "Ticks between hitting the same target again. 0 hits each target once"),
            text => EditProjectileInt(text, 0, (p, v) => p.RehitInterval = v), 1m);
        onStageDropdown = EnumField<ProjectileStage>(Row(projectileProperties, "On Stage:", "What it does on touching the stage or a platform's top"),
            value => EditProjectile(p => p.OnStage = value));
        bouncinessInput = NumberField(Row(projectileProperties, "Bounciness:", "How much speed it keeps off the stage. 1 keeps it all", out bouncinessRow),
            text => EditProjectileDM(text, (p, v) => p.Bounciness = DM64.Max(v, new DM64(0))), 0.1m);
        var body = Row(projectileProperties, "Stage Body:", "What touches the stage, in the same units as its boxes. Drawn in green");
        projectileBodyWidthInput = NumberField(body, text => EditProjectileDM(text, (p, v) => p.BodySize = new DMVector(DM64.Max(v, new DM64(1)), p.BodySize.y)), 1m, "W");
        projectileBodyHeightInput = NumberField(body, text => EditProjectileDM(text, (p, v) => p.BodySize = new DMVector(p.BodySize.x, DM64.Max(v, new DM64(1)))), 1m, "H");

        // Last, under the collision properties, like the other property sections
        spawnProperties = new VBoxContainer();
        content.AddChild(spawnProperties);
        spawnProperties.AddChild(new Label { Text = "SPAWNS ON THIS SPRITE" });
        spawnHint = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.6f) };
        spawnProperties.AddChild(spawnHint);
        var spawnRow = Row(spawnProperties, "Spawn:");
        spawnDropdown = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        spawnRow.AddChild(spawnDropdown);
        removeSpawnButton = new Button { Text = "-", TooltipText = "Remove this spawn" };
        spawnRow.AddChild(removeSpawnButton);
        addSpawnButton = new Button { Text = "+", TooltipText = "Spawn a projectile on this sprite" };
        spawnRow.AddChild(addSpawnButton);
        var projectileRow = Row(spawnProperties, "Projectile:");
        spawnProjectileDropdown = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        projectileRow.AddChild(spawnProjectileDropdown);
        var offset = Row(spawnProperties, "Position:", "Where it spawns, relative to the root, facing right. Drawn in cyan");
        spawnXInput = NumberField(offset, text => OnSpawnOffsetEdited(text, true), 1m, "X");
        spawnYInput = NumberField(offset, text => OnSpawnOffsetEdited(text, false), 1m, "Y");
    }

    // Called from ConnectControls. The settings' own fields were connected as they were made
    private void ConnectProjectileControls()
    {
        addProjectileButton.Pressed += OnAddProjectileClicked;
        newProjectileInput.TextSubmitted += _ => OnAddProjectileClicked();
        removeProjectileButton.Pressed += OnRemoveProjectileClicked;
        removeProjectileDialog.Confirmed += OnRemoveProjectileConfirmed;

        spawnDropdown.ItemSelected += index => OnSpawnSelected((int)index);
        addSpawnButton.Pressed += OnAddSpawnClicked;
        removeSpawnButton.Pressed += OnRemoveSpawnClicked;
        spawnProjectileDropdown.ItemSelected += index => OnSpawnProjectileSelected((int)index);
    }

    private static HBoxContainer Row(Control parent, string label, string tooltip = "") => Row(parent, label, tooltip, out _);

    private static HBoxContainer Row(Control parent, string label, string tooltip, out Control row)
    {
        var box = new HBoxContainer { TooltipText = tooltip };
        box.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(110, 0), TooltipText = tooltip });
        parent.AddChild(box);
        row = box;
        return box;
    }

    // sublabel is a short label like X before the field. The label just before the field scrubs it
    private LineEdit NumberField(HBoxContainer row, Action<string> onEdit, decimal step, string sublabel = null)
    {
        if (sublabel != null) row.AddChild(new Label { Text = sublabel });
        var field = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, TooltipText = row.TooltipText };
        row.AddChild(field);
        OnEndEdit(field, onEdit);
        Scrub(field, step);
        return field;
    }

    // Items in the enum's order, so an item's index is the value's place in Enum.GetValues
    private static OptionButton EnumField<T>(HBoxContainer row, Action<T> onSelect) where T : struct, Enum
    {
        var dropdown = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, TooltipText = row.TooltipText };
        T[] values = Enum.GetValues<T>();
        foreach (T value in values) dropdown.AddItem(value.ToString());
        dropdown.ItemSelected += index => onSelect(values[index]);
        row.AddChild(dropdown);
        return dropdown;
    }

    // ---------- Projectiles ----------

    private ProjectileFile SelectedProjectile => manager.Loaded != null ? manager.GetProjectile(SelectedState) : null;

    // Selects the new projectile, so its grid can be set right away
    private void OnAddProjectileClicked()
    {
        string name = newProjectileInput.Text.Trim();
        string problem = manager.AddProjectile(name);
        projectileProblemLabel.Text = problem ?? "";
        projectileProblemLabel.Visible = problem != null;
        if (problem != null) return;
        newProjectileInput.Text = "";
        SelectState(name);
    }

    private void OnRemoveProjectileClicked()
    {
        if (SelectedProjectile == null) return;
        removeProjectileDialog.DialogText = $"Delete {SelectedState}, and every sprite's spawn of it? This saves right away.";
        removeProjectileDialog.PopupCentered();
    }

    private void OnRemoveProjectileConfirmed()
    {
        if (SelectedProjectile == null) return;
        manager.RemoveProjectile(SelectedState);
    }

    private void EditProjectile(Action<ProjectileFile> edit)
    {
        if (SelectedProjectile == null) return;
        manager.EditProjectile(SelectedState, edit);
    }

    // Bad text puts the old value back. Values under min are raised to it
    private void EditProjectileInt(string text, int min, Action<ProjectileFile, int> set)
    {
        if (SelectedProjectile == null || !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            Refresh();
            return;
        }
        EditProjectile(p => set(p, Math.Max(min, value)));
    }

    private void EditProjectileDM(string text, Action<ProjectileFile, DM64> set)
    {
        if (SelectedProjectile == null || !TryParse(text, out DM64 value))
        {
            Refresh();
            return;
        }
        EditProjectile(p => set(p, value));
    }

    // Called from Refresh
    private void ShowProjectileProperties()
    {
        ProjectileFile p = SelectedProjectile;
        removeProjectileButton.Disabled = p == null;
        projectileProperties.Visible = p != null;
        if (p == null) return;

        ShowText(maxActiveInput, p.MaxActive.ToString(CultureInfo.InvariantCulture), true);
        whenFullDropdown.Select((int)p.WhenFull);
        ShowText(lifetimeInput, p.Lifetime.ToString(CultureInfo.InvariantCulture), true);
        movementDropdown.Select((int)p.Movement);
        ShowText(velocityXInput, Format(p.Velocity.x), true);
        ShowText(velocityYInput, Format(p.Velocity.y), true);
        ShowText(accelerationInput, Format(p.Acceleration), true);
        ShowText(maxSpeedInput, Format(p.MaxSpeed), true);
        ShowText(gravityInput, Format(p.Gravity), true);
        ShowText(maxFallSpeedInput, Format(p.MaxFallSpeed), true);
        ShowText(returnAfterInput, p.ReturnAfter.ToString(CultureInfo.InvariantCulture), true);
        ShowText(returnSpeedInput, Format(p.ReturnSpeed), true);
        ShowText(healthInput, p.Health.ToString(CultureInfo.InvariantCulture), true);
        canBeHitToggle.SetPressedNoSignal(p.CanBeHit);
        onHitDropdown.Select((int)p.OnHit);
        ShowText(rehitIntervalInput, p.RehitInterval.ToString(CultureInfo.InvariantCulture), true);
        onStageDropdown.Select((int)p.OnStage);
        ShowText(bouncinessInput, Format(p.Bounciness), true);
        ShowText(projectileBodyWidthInput, Format(p.BodySize.x), true);
        ShowText(projectileBodyHeightInput, Format(p.BodySize.y), true);

        // Only what the chosen movement and stage setting read
        velocityRow.Visible = p.Movement != ProjectileMovement.Stationary;
        accelerationRow.Visible = p.Movement == ProjectileMovement.Straight;
        maxSpeedRow.Visible = p.Movement == ProjectileMovement.Straight;
        gravityRow.Visible = p.Movement == ProjectileMovement.Arc;
        maxFallSpeedRow.Visible = p.Movement == ProjectileMovement.Arc;
        returnAfterRow.Visible = p.Movement == ProjectileMovement.Boomerang;
        returnSpeedRow.Visible = p.Movement == ProjectileMovement.Boomerang;
        bouncinessRow.Visible = p.OnStage == ProjectileStage.Bounce;
    }

    // ---------- Spawns ----------

    private void OnSpawnSelected(int index)
    {
        List<SpawnFile> spawns = SpawnsOnSprite();
        if (index < 0 || index >= spawns.Count) return;
        SelectedSpawnId = spawns[index].Id;
        Refresh();
    }

    private void OnAddSpawnClicked()
    {
        if (!HasData) return;
        SpawnFile spawn = manager.AddSpawn(SelectedState, CurrentSprite);
        if (spawn == null) return;
        SelectedSpawnId = spawn.Id;
        Refresh();
    }

    private void OnRemoveSpawnClicked()
    {
        if (!TryGetSpawn(out _)) return;
        int spawnId = SelectedSpawnId;
        SelectedSpawnId = NoSpawn;
        manager.RemoveSpawn(SelectedState, CurrentSprite, spawnId);
    }

    private void OnSpawnProjectileSelected(int index)
    {
        string[] projectiles = manager.ProjectileNames;
        if (!TryGetSpawn(out _) || index < 0 || index >= projectiles.Length) return;
        manager.SetSpawnProjectile(SelectedState, CurrentSprite, SelectedSpawnId, projectiles[index]);
    }

    // Bad text puts the old value back
    private void OnSpawnOffsetEdited(string text, bool x)
    {
        if (!TryGetSpawn(out SpawnFile spawn) || !TryParse(text, out DM64 value))
        {
            Refresh();
            return;
        }
        DMVector offset = spawn.Offset;
        manager.SetSpawnOffset(SelectedState, CurrentSprite, SelectedSpawnId,
            x ? new DMVector(value, offset.y) : new DMVector(offset.x, value));
    }

    // Called from Refresh
    private void ShowSpawnProperties()
    {
        spawnProperties.Visible = !EditingRanges && EditingSpawns;
        if (!spawnProperties.Visible) return;

        string[] projectiles = manager.ProjectileNames;
        spawnHint.Text = projectiles.Length == 0
            ? "This character has no projectiles yet. Add one with the Projectile row above"
            : "Each spawns on the first tick this sprite shows, facing the way its spawner faces";
        List<SpawnFile> spawns = SpawnsOnSprite();
        Fill(spawnDropdown, spawns.Select((spawn, i) => $"{i}: {spawn.Projectile}"), spawns.FindIndex(spawn => spawn.Id == SelectedSpawnId));
        spawnDropdown.Disabled = spawns.Count == 0;
        addSpawnButton.Disabled = !HasData || projectiles.Length == 0;
        bool hasSpawn = TryGetSpawn(out SpawnFile selected);
        removeSpawnButton.Disabled = !hasSpawn;
        Fill(spawnProjectileDropdown, projectiles, hasSpawn ? Array.IndexOf(projectiles, selected.Projectile) : -1);
        spawnProjectileDropdown.Disabled = !hasSpawn;
        ShowText(spawnXInput, hasSpawn ? Format(selected.Offset.x) : "", hasSpawn);
        ShowText(spawnYInput, hasSpawn ? Format(selected.Offset.y) : "", hasSpawn);
    }

    private List<SpawnFile> SpawnsOnSprite() => HasData ? manager.GetSpawns(SelectedState, CurrentSprite) : new List<SpawnFile>();

    // The selected spawn on the current sprite. Only while editing spawns
    private bool TryGetSpawn(out SpawnFile spawn)
    {
        spawn = null;
        if (EditingRanges || !EditingSpawns || SelectedSpawnId == NoSpawn || !HasData) return false;
        spawn = manager.FindSpawn(SelectedState, CurrentSprite, SelectedSpawnId);
        return spawn != null;
    }

    // Called from ValidateSelection. A selected spawn missing from the sprite gives way to its first, like boxes
    private void ValidateSpawnSelection()
    {
        if (!EditingSpawns || TryGetSpawn(out _)) return;
        List<SpawnFile> spawns = SpawnsOnSprite();
        if (spawns.Count > 0) SelectedSpawnId = spawns[0].Id;
    }
}
