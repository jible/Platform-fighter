using Godot;
using System;
using System.Buffers.Binary;

// Keeps every machine's player slots in step with the host's. The host owns the slots:
// clients ask it for one, and it tells everyone who went where.
// Made and disposed by Net along with the session.
//
// Payloads:
//   RequestAddPlayer: (empty)
//   PlayerAdded:      [1 byte player number][8 bytes peer]
//   SyncLobbyState:   MaxPlayerCount times [1 byte 1 if the slot is filled, else 0][8 bytes peer]
public class LobbySync : IDisposable
{
    private const int SlotSize = 1 + 8;

    public LobbySync()
    {
        Net.MessageReceived += OnMessage;
        Net.PeerConnected += OnPeerConnected;
        PlayerManager.GlobalInstance.PlayerAdded += OnPlayerAdded;
    }

    public void Dispose()
    {
        Net.MessageReceived -= OnMessage;
        Net.PeerConnected -= OnPeerConnected;
        PlayerManager.GlobalInstance.PlayerAdded -= OnPlayerAdded;
    }

    private void OnMessage(NetMessageType type, NetPeerId sender, ReadOnlySpan<byte> payload)
    {
        switch (type)
        {
            case NetMessageType.RequestAddPlayer:
                if (Net.IsHost) PlayerManager.GlobalInstance.AttemptAddRemotePlayer(sender);
                break;
            case NetMessageType.PlayerAdded:
                if (Net.IsClient) OnPlayerAddedMessage(payload);
                break;
            case NetMessageType.SyncLobbyState:
                if (Net.IsClient) OnLobbyStateMessage(payload);
                break;
        }
    }

    // Host: someone new can now hear us, so tell them who's already here
    private void OnPeerConnected(NetPeerId peer)
    {
        if (!Net.IsHost) return;

        var players = PlayerManager.GlobalInstance.AllPlayers;
        byte[] payload = new byte[PlayerManager.MaxPlayerCount * SlotSize];
        for (int i = 0; i < PlayerManager.MaxPlayerCount; i++)
        {
            PlayerProfile profile = players[i];
            Span<byte> slot = payload.AsSpan(i * SlotSize, SlotSize);
            slot[0] = profile == null ? (byte)0 : (byte)1;
            BinaryPrimitives.WriteUInt64LittleEndian(slot[1..], profile?.RemotePeer.Value ?? 0);
        }
        Net.Session.Send(peer, NetMessageType.SyncLobbyState, payload);
    }

    // Host: a slot was filled here, by a local player or a client's request
    private void OnPlayerAdded(int playerNumber)
    {
        if (!Net.IsHost) return;

        byte[] payload = new byte[SlotSize];
        payload[0] = (byte)playerNumber;
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(1), PlayerManager.GlobalInstance.AllPlayers[playerNumber].RemotePeer.Value);
        Net.Session.SendToAll(NetMessageType.PlayerAdded, payload);
    }

    private void OnPlayerAddedMessage(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < SlotSize) { GD.PushError("PlayerAdded message too short"); return; }

        int playerNumber = payload[0];
        var peer = new NetPeerId(BinaryPrimitives.ReadUInt64LittleEndian(payload[1..]));
        bool isLocal = peer == Net.Session.LocalPeer;
        PlayerManager.GlobalInstance.OverrideAddPlayer(playerNumber, peer, isLocal);
    }

    private void OnLobbyStateMessage(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < PlayerManager.MaxPlayerCount * SlotSize) { GD.PushError("SyncLobbyState message too short"); return; }

        for (int i = 0; i < PlayerManager.MaxPlayerCount; i++)
        {
            ReadOnlySpan<byte> slot = payload.Slice(i * SlotSize, SlotSize);
            if (slot[0] == 0) continue;
            var peer = new NetPeerId(BinaryPrimitives.ReadUInt64LittleEndian(slot[1..]));
            PlayerManager.GlobalInstance.OverrideAddPlayer(i, peer, false);
        }
    }
}
