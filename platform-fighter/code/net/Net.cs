using System;

/// <summary>
/// Static access to the online session, so any scene can check or use it.
///
/// Session is null until a backend is registered with Start (the Steam bootstrap will do this).
/// Until then the game runs offline and every IsX below is false.
///
/// Subscribe to the events here rather than on Session: they keep working when the session
/// is replaced, and you don't need a null check. Unsubscribe when your node leaves the tree.
/// </summary>
public static class Net
{
    public static NetSession Session { get; private set; }

    public static bool IsOnline => Session != null && Session.InLobby;
    public static bool IsHost => Session != null && Session.IsHost;
    public static bool IsClient => Session != null && Session.IsClient;

    public static event NetMessageHandler MessageReceived;
    public static event Action<NetPeerId> PeerConnected;
    public static event Action<NetPeerId> PeerDisconnected;

    // Game-side lobby logic (player slots), alive as long as the session
    private static LobbySync lobbySync;

    /// <summary>Makes a session around a backend. Replaces any session already running.</summary>
    public static void Start(ILobbyService backend)
    {
        Stop();
        Session = new NetSession(backend);
        Session.MessageReceived += ForwardMessage;
        Session.PeerConnected += ForwardConnected;
        Session.PeerDisconnected += ForwardDisconnected;
        lobbySync = new LobbySync();
    }

    /// <summary>Leaves any lobby and drops the session. Back to offline only.</summary>
    public static void Stop()
    {
        if (Session == null) return;
        lobbySync?.Dispose();
        lobbySync = null;
        Session.MessageReceived -= ForwardMessage;
        Session.PeerConnected -= ForwardConnected;
        Session.PeerDisconnected -= ForwardDisconnected;
        Session.Dispose();
        Session = null;
    }

    // Called by NetPump once per frame
    public static void Poll() => Session?.Poll();

    private static void ForwardMessage(NetMessageType type, NetPeerId sender, ReadOnlySpan<byte> payload)
        => MessageReceived?.Invoke(type, sender, payload);
    private static void ForwardConnected(NetPeerId peer) => PeerConnected?.Invoke(peer);
    private static void ForwardDisconnected(NetPeerId peer) => PeerDisconnected?.Invoke(peer);
}
