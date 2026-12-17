using System;
using System.Collections.Generic;

public enum SendMode
{
    /// <summary>Guaranteed and in order. Lobby and menu messages.</summary>
    Reliable,
    /// <summary>May drop or arrive out of order, sent right away. Rollback inputs and hashes.</summary>
    Unreliable,
}

/// <param name="data">Only valid during the callback. Copy it if you need to keep it.</param>
public delegate void PacketReceivedHandler(NetPeerId sender, ReadOnlySpan<byte> data, SendMode mode);

/// <summary>
/// Moves raw bytes between machines. Knows nothing about lobbies, players or message types.
/// One implementation per backend (ENet, Steam, ...). The lobby service decides who to
/// connect to; the transport just carries packets once they are connected.
/// </summary>
public interface ITransport
{
    /// <summary>This machine's id. None until the transport is started.</summary>
    NetPeerId LocalPeer { get; }

    /// <summary>True while connected to (or hosting for) at least the session itself.</summary>
    bool IsActive { get; }

    /// <summary>Peers with an open connection right now, not including LocalPeer.</summary>
    IReadOnlyCollection<NetPeerId> ConnectedPeers { get; }

    event Action<NetPeerId> PeerConnected;
    event Action<NetPeerId> PeerDisconnected;
    event PacketReceivedHandler PacketReceived;

    void Send(NetPeerId target, ReadOnlySpan<byte> data, SendMode mode);

    /// <summary>Sends to every connected peer.</summary>
    void Broadcast(ReadOnlySpan<byte> data, SendMode mode);

    /// <summary>
    /// Reads incoming packets and raises events. Call once per frame, before the
    /// rollback tick, so all inputs for the frame have arrived.
    /// </summary>
    void Poll();

    /// <summary>
    /// Round trip time to a connected peer in milliseconds, or null if the backend doesn't know it yet.
    /// </summary>
    int? GetPingMs(NetPeerId peer);

    /// <summary>Drops one peer's connection.</summary>
    void Disconnect(NetPeerId peer);

    /// <summary>Closes every connection and resets to not active.</summary>
    void Shutdown();
}
