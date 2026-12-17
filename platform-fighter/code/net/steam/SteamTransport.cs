using Godot;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Linq;

// Carries packets to other Steam users with ISteamNetworkingMessages: addressed by SteamID, no ports,
// Steam does the NAT punching and falls back to its relays. Nobody sees anyone else's IP.
//
// SteamLobbyService says who may talk to us (the lobby's members). Anyone else's session requests are ignored.
// A peer counts as connected once a packet from them arrives. To make sure one does, both sides send a
// small hello on the control channel when they learn about each other, and answer the first hello they get.
public unsafe class SteamTransport : ITransport
{
    private const int GameChannel = 0;
    private const int ControlChannel = 1;
    private static readonly byte[] Hello = { 1 };

    // Restarts the session by itself if it broke, instead of failing every send after
    private const int AutoRestart = Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession;
    private const int ReliableFlags = Constants.k_nSteamNetworkingSend_Reliable | AutoRestart;
    // No Nagle: sent right away instead of waiting to be grouped with later messages. Inputs can't wait
    private const int UnreliableFlags = Constants.k_nSteamNetworkingSend_UnreliableNoNagle | AutoRestart;

    // Lobby members we accept sessions from and send to
    private readonly HashSet<NetPeerId> allowed = new();
    private readonly HashSet<NetPeerId> connected = new();
    // Session requests from users we didn't know were allowed yet. Steam can deliver one before the lobby
    // update that names them, so they're accepted once AllowPeer catches up
    private readonly HashSet<NetPeerId> pendingRequests = new();
    private readonly IntPtr[] received = new IntPtr[64];

    // Kept in fields so they aren't garbage collected while Steam still calls them
    private readonly Callback<SteamNetworkingMessagesSessionRequest_t> sessionRequest;
    private readonly Callback<SteamNetworkingMessagesSessionFailed_t> sessionFailed;

    public NetPeerId LocalPeer { get; private set; } = NetPeerId.None;
    public bool IsActive { get; private set; }
    public IReadOnlyCollection<NetPeerId> ConnectedPeers => connected;

    public event Action<NetPeerId> PeerConnected;
    public event Action<NetPeerId> PeerDisconnected;
    public event PacketReceivedHandler PacketReceived;

    public SteamTransport()
    {
        sessionRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
        sessionFailed = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(OnSessionFailed);
    }

    // Called by SteamLobbyService -----------------------------------------------------------------

    public void Start()
    {
        LocalPeer = new NetPeerId(SteamUser.GetSteamID().m_SteamID);
        IsActive = true;
    }

    public void AllowPeer(NetPeerId peer)
    {
        if (!IsActive || peer == LocalPeer || !allowed.Add(peer)) return;
        if (pendingRequests.Remove(peer))
        {
            var identity = IdentityOf(peer);
            SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
        }
        SendRaw(peer, Hello, ReliableFlags, ControlChannel);
    }

    public void RemovePeer(NetPeerId peer)
    {
        pendingRequests.Remove(peer);
        if (!allowed.Remove(peer)) return;
        var identity = IdentityOf(peer);
        SteamNetworkingMessages.CloseSessionWithUser(ref identity);
        if (connected.Remove(peer)) PeerDisconnected?.Invoke(peer);
    }

    // ITransport ----------------------------------------------------------------------------------

    public void Send(NetPeerId target, ReadOnlySpan<byte> data, SendMode mode)
    {
        if (!allowed.Contains(target)) return;
        SendRaw(target, data, FlagsFor(mode), GameChannel);
    }

    public void Broadcast(ReadOnlySpan<byte> data, SendMode mode)
    {
        int flags = FlagsFor(mode);
        foreach (NetPeerId peer in connected) SendRaw(peer, data, flags, GameChannel);
    }

    public void Poll()
    {
        // Drained even when not active, so nothing stale is waiting when the next lobby starts
        Drain(ControlChannel, deliver: false);
        Drain(GameChannel, deliver: true);
    }

    // Steam measures this itself on every session, so it's only read here
    public int? GetPingMs(NetPeerId peer)
    {
        if (!connected.Contains(peer)) return null;
        var identity = IdentityOf(peer);
        var state = SteamNetworkingMessages.GetSessionConnectionInfo(ref identity, out _, out SteamNetConnectionRealTimeStatus_t status);
        if (state != ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected || status.m_nPing < 0) return null;
        return status.m_nPing;
    }

    public void Disconnect(NetPeerId peer) => RemovePeer(peer);

    public void Shutdown()
    {
        foreach (NetPeerId peer in allowed.ToArray()) RemovePeer(peer);
        pendingRequests.Clear();
        IsActive = false;
        LocalPeer = NetPeerId.None;
    }

    // Internals -----------------------------------------------------------------------------------

    private void Drain(int channel, bool deliver)
    {
        int count;
        while ((count = SteamNetworkingMessages.ReceiveMessagesOnChannel(channel, received, received.Length)) > 0)
        {
            for (int i = 0; i < count; i++)
            {
                try
                {
                    SteamNetworkingMessage_t message = SteamNetworkingMessage_t.FromIntPtr(received[i]);
                    var sender = new NetPeerId(message.m_identityPeer.GetSteamID().m_SteamID);
                    if (!IsActive || !allowed.Contains(sender)) continue;

                    MarkConnected(sender);
                    if (!deliver) continue;

                    var data = new ReadOnlySpan<byte>((void*)message.m_pData, message.m_cbSize);
                    var mode = (message.m_nFlags & Constants.k_nSteamNetworkingSend_Reliable) != 0 ? SendMode.Reliable : SendMode.Unreliable;
                    PacketReceived?.Invoke(sender, data, mode);
                }
                finally
                {
                    SteamNetworkingMessage_t.Release(received[i]);
                }
            }
        }
    }

    private void MarkConnected(NetPeerId peer)
    {
        if (!connected.Add(peer)) return;
        // They may have missed our hello if it went out before they knew about us, so send another
        SendRaw(peer, Hello, ReliableFlags, ControlChannel);
        PeerConnected?.Invoke(peer);
    }

    private void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
    {
        var peer = new NetPeerId(request.m_identityRemote.GetSteamID().m_SteamID);
        if (allowed.Contains(peer))
        {
            SteamNetworkingMessages.AcceptSessionWithUser(ref request.m_identityRemote);
        }
        else if (IsActive)
        {
            pendingRequests.Add(peer);
        }
    }

    private void OnSessionFailed(SteamNetworkingMessagesSessionFailed_t failure)
    {
        var peer = new NetPeerId(failure.m_info.m_identityRemote.GetSteamID().m_SteamID);
        GD.Print($"Steam session with {peer} failed: {failure.m_info.m_eEndReason} {failure.m_info.m_szEndDebug}");
        // Still allowed, so the next packet from them reconnects
        if (connected.Remove(peer)) PeerDisconnected?.Invoke(peer);
    }

    private static void SendRaw(NetPeerId peer, ReadOnlySpan<byte> data, int flags, int channel)
    {
        var identity = IdentityOf(peer);
        fixed (byte* bytes = data)
        {
            EResult result = SteamNetworkingMessages.SendMessageToUser(ref identity, (IntPtr)bytes, (uint)data.Length, flags, channel);
            if (result != EResult.k_EResultOK && result != EResult.k_EResultNoConnection)
            {
                GD.PushWarning($"Steam send to {peer} failed: {result}");
            }
        }
    }

    private static int FlagsFor(SendMode mode) => mode == SendMode.Reliable ? ReliableFlags : UnreliableFlags;

    private static SteamNetworkingIdentity IdentityOf(NetPeerId peer)
    {
        var identity = new SteamNetworkingIdentity();
        identity.SetSteamID(new CSteamID(peer.Value));
        return identity;
    }
}
