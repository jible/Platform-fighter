using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <param name="payload">Only valid during the callback. Copy it if you need to keep it.</param>
public delegate void NetMessageHandler(NetMessageType type, NetPeerId sender, ReadOnlySpan<byte> payload);

/// <summary>
/// The game's view of being online: who's in the lobby, who is host, and typed messages.
/// Wraps one backend (Steam, ...) through ILobbyService, so nothing else needs to know which one it is.
/// Packets are [1 byte NetMessageType][payload].
///
/// Reach it through Net.Session rather than holding your own reference.
/// </summary>
public class NetSession : IDisposable
{
    public ILobbyService Lobby { get; }
    private ITransport Transport => Lobby.Transport;

    public bool InLobby => Lobby.InLobby;
    public bool IsHost => Lobby.InLobby && Lobby.IsHost;
    public bool IsClient => Lobby.InLobby && !Lobby.IsHost;
    public NetPeerId LocalPeer => Transport.LocalPeer;
    public NetPeerId HostPeer => Lobby.HostPeer;
    /// <summary>Every other machine with an open connection.</summary>
    public IReadOnlyCollection<NetPeerId> ConnectedPeers => Transport.ConnectedPeers;
    /// <summary>Round trip time in milliseconds, or null if not known yet.</summary>
    public int? GetPingMs(NetPeerId peer) => Transport.GetPingMs(peer);

    public event NetMessageHandler MessageReceived;
    /// <summary>A peer's connection opened, so messages to it will now arrive.</summary>
    public event Action<NetPeerId> PeerConnected;
    public event Action<NetPeerId> PeerDisconnected;

    public NetSession(ILobbyService lobby)
    {
        Lobby = lobby;
        Transport.PacketReceived += OnPacket;
        Transport.PeerConnected += OnPeerConnected;
        Transport.PeerDisconnected += OnPeerDisconnected;
    }

    public void Dispose()
    {
        Transport.PacketReceived -= OnPacket;
        Transport.PeerConnected -= OnPeerConnected;
        Transport.PeerDisconnected -= OnPeerDisconnected;
        Lobby.Leave();
    }

    public Task<LobbyResult> HostAsync(LobbySettings settings) => Lobby.HostAsync(settings);
    public Task<LobbyResult> JoinAsync(LobbyAddress address) => Lobby.JoinAsync(address);
    public void Leave() => Lobby.Leave();

    public void Poll() => Transport.Poll();

    // Sending ----------------------------------------------------------------------------------------

    public void Send(NetPeerId target, NetMessageType type, ReadOnlySpan<byte> payload = default)
    {
        Transport.Send(target, Pack(type, payload), NetMessageTypes.ModeFor(type));
    }

    public void SendToHost(NetMessageType type, ReadOnlySpan<byte> payload = default)
    {
        Send(HostPeer, type, payload);
    }

    public void SendToAll(NetMessageType type, ReadOnlySpan<byte> payload = default)
    {
        Transport.Broadcast(Pack(type, payload), NetMessageTypes.ModeFor(type));
    }

    // Allocates per packet. Fine for now; swap in a pooled buffer if it ever shows up in profiling
    private static byte[] Pack(NetMessageType type, ReadOnlySpan<byte> payload)
    {
        byte[] packet = new byte[1 + payload.Length];
        packet[0] = (byte)type;
        payload.CopyTo(packet.AsSpan(1));
        return packet;
    }

    // Receiving --------------------------------------------------------------------------------------

    private void OnPacket(NetPeerId sender, ReadOnlySpan<byte> data, SendMode mode)
    {
        if (data.Length == 0) return;
        MessageReceived?.Invoke((NetMessageType)data[0], sender, data[1..]);
    }

    private void OnPeerConnected(NetPeerId peer) => PeerConnected?.Invoke(peer);
    private void OnPeerDisconnected(NetPeerId peer) => PeerDisconnected?.Invoke(peer);
}
