using Godot;
using System.Threading.Tasks;

// Debug online menu: H hosts, J joins the lobby address typed in the box.
// Works with whichever backend Net was started with; with none, online isn't available yet
public partial class OnlineMenu : Control
{
    [Export] TextEdit AddressField;
    [Export] Label StatusLabel;
    string CharSelectScenePath = "uid://cdcq8ql8pxore";

    // A host or join is in flight, so ignore more key presses until it finishes
    private bool busy;

    public override void _Ready()
    {
        if (Net.Session != null) Net.Session.Lobby.JoinRequested += OnJoinRequested;
    }

    public override void _ExitTree()
    {
        if (Net.Session != null) Net.Session.Lobby.JoinRequested -= OnJoinRequested;
    }

    // Accepted a Steam invite while on this menu
    private void OnJoinRequested(LobbyAddress address)
    {
        if (busy) return;
        AddressField.Text = address.Value;
        _ = Connect(host: false);
    }

    public override void _Input(InputEvent @event)
    {
        // Godot only moves focus when another focusable control is clicked, so clicking
        // empty space would leave the box focused: let go of it on any click outside it
        if (@event is InputEventMouseButton click && click.Pressed && AddressField.HasFocus()
            && !AddressField.GetGlobalRect().HasPoint(click.Position))
        {
            AddressField.ReleaseFocus();
            return;
        }

        if (busy || @event is not InputEventKey key || !key.Pressed || key.Echo) return;

        if (AddressField.HasFocus())
        {
            // Escape leaves the box; Enter leaves it and joins instead of adding a new line
            if (key.Keycode == Key.Escape || key.Keycode == Key.Enter || key.Keycode == Key.KpEnter)
            {
                AddressField.ReleaseFocus();
                GetViewport().SetInputAsHandled();
                if (key.Keycode != Key.Escape) _ = Connect(host: false);
            }
            // Any other key is typing in the box, so it shouldn't host or join
            return;
        }

        if (key.Keycode == Key.H) _ = Connect(host: true);
        else if (key.Keycode == Key.J) _ = Connect(host: false);
    }

    private async Task Connect(bool host)
    {
        if (Net.Session == null)
        {
            SetStatus("Online isn't available: no network backend is set up yet");
            return;
        }

        busy = true;
        SetStatus(host ? "Creating lobby..." : "Joining lobby...");
        LobbyResult result = host
            ? await Net.Session.HostAsync(new LobbySettings())
            : await Net.Session.JoinAsync(new LobbyAddress(AddressField.Text.Trim()));
        busy = false;

        if (!result.Success)
        {
            SetStatus($"Couldn't {(host ? "host" : "join")}: {result.Error}");
            return;
        }
        GD.Print($"In lobby {result.Address}");
        if (host)
        {
            // So it can be pasted to the other player until invites are in the menus
            DisplayServer.ClipboardSet(result.Address.Value);
            GD.Print("Lobby ID copied to the clipboard");
        }
        GetTree().ChangeSceneToFile(CharSelectScenePath);
    }

    private void SetStatus(string text)
    {
        GD.Print(text);
        if (StatusLabel != null) StatusLabel.Text = text;
    }
}
