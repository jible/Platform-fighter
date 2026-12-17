/// <summary>
/// Every message the game sends. Sent as the first byte of each packet, so keep it under 256 entries
/// and only add to the end: reordering would break play between different builds.
/// </summary>
public enum NetMessageType : byte
{
    // Lobby (reliable)
    RequestAddPlayer,
    PlayerAdded,
    SyncLobbyState,
    EnterMatch,

    // Match (unreliable, sent every tick)
    Input,
    StateHash,

    // Match start (see MatchStart)
    // Client to host: the match scene has loaded. Resent until StartMatch arrives, so unreliable
    MatchLoaded,
    // Host to clients: start ticking now
    StartMatch,
}

public static class NetMessageTypes
{
    // Rollback resends recent inputs in every packet, so a lost one doesn't matter. Everything else must arrive
    public static SendMode ModeFor(NetMessageType type) => type switch
    {
        NetMessageType.Input or NetMessageType.StateHash or NetMessageType.MatchLoaded => SendMode.Unreliable,
        _ => SendMode.Reliable,
    };
}
