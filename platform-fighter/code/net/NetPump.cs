using Godot;

// Autoload. Starts the network backend at launch, and reads incoming packets once per frame
// before anything else processes, so the rollback tick in PlayManager sees every input that arrived this frame.
//
// The backend is picked here. Steam for now; another platform, or our own server, would be another branch
public partial class NetPump : Node
{
    public override void _Ready()
    {
        ProcessPriority = -100;
        // Keep receiving while the game is paused, so a pause menu doesn't drop the connection
        ProcessMode = ProcessModeEnum.Always;

        if (SteamPlatform.TryInit()) Net.Start(new SteamLobbyService());
    }

    public override void _Process(double delta)
    {
        // Callbacks first: lobby changes and session requests come in through them
        SteamPlatform.RunCallbacks();
        Net.Poll();
    }

    public override void _ExitTree()
    {
        Net.Stop();
        SteamPlatform.Shutdown();
    }
}
