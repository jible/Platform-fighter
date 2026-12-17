using Godot;
using System;
using System.Collections.Generic;

// Holds an online match until every machine has loaded it, then starts them all at about the same moment.
// Each machine loads the scene at its own speed, so without this whoever loaded first would start ticking first and stay ahead.
//   Client: once loaded, sends MatchLoaded, repeating it until StartMatch comes back. Repeated because the host
//           may still be loading, with nothing listening yet, and because MatchLoaded is sent unreliably
//   Host:   once loaded and every peer has sent MatchLoaded, sends StartMatch, then waits about as long as that
//           takes to arrive (half the round trip) before starting itself, so both start ticking together
// Offline it has started from the beginning. Listens to Net, so Dispose it when the match ends
public class MatchStart : IDisposable
{
    // Frames to run before counting as loaded. The first frames after a scene change can hitch while shaders
    // compile, and a hitch just after starting would leave that machine behind
    private const int FramesBeforeLoaded = 3;
    private const double ResendInterval = 0.25;
    // Wait used for a peer Steam doesn't have a ping for yet
    private const double FallbackDelay = 2.0 / TickManager.TicksPerSecond;

    public bool Started { get; private set; }

    // Host only: peers that haven't sent MatchLoaded yet
    private readonly HashSet<NetPeerId> waitingFor = new();
    private int framesRun;
    private double resendTimer;
    // Host only: real time left to wait after sending StartMatch. Null until it's sent
    private double? hostDelayLeft;

    public MatchStart()
    {
        if (!Net.IsOnline)
        {
            Started = true;
            return;
        }
        // Everyone in the lobby got EnterMatch, so everyone has to load in
        if (Net.IsHost) waitingFor.UnionWith(Net.Session.ConnectedPeers);
        Net.MessageReceived += OnMessage;
        Net.PeerDisconnected += OnPeerDisconnected;
        GD.Print("Waiting for every player to load the match");
    }

    public void Dispose()
    {
        Net.MessageReceived -= OnMessage;
        Net.PeerDisconnected -= OnPeerDisconnected;
    }

    // Call every frame with the frame's real time. Returns how much of it the match should advance by:
    // none while waiting, only the time since starting on the frame it starts, then all of it
    public double Update(double delta)
    {
        if (Started) return delta;
        framesRun++;
        if (framesRun < FramesBeforeLoaded) return 0;
        return Net.IsHost ? UpdateHost(delta) : UpdateClient(delta);
    }

    private double UpdateClient(double delta)
    {
        resendTimer -= delta;
        if (resendTimer <= 0)
        {
            Net.Session.SendToHost(NetMessageType.MatchLoaded);
            resendTimer = ResendInterval;
        }
        return 0;
    }

    private double UpdateHost(double delta)
    {
        if (hostDelayLeft == null)
        {
            if (waitingFor.Count > 0) return 0;
            Net.Session.SendToAll(NetMessageType.StartMatch);
            hostDelayLeft = StartDelay();
            GD.Print($"Everyone loaded. Starting in {hostDelayLeft.Value * 1000:0} ms, as StartMatch reaches them");
            return 0;
        }

        hostDelayLeft -= delta;
        if (hostDelayLeft > 0) return 0;
        Start();
        // The wait ended partway through this frame, so only the rest of the frame counts
        return -hostDelayLeft.Value;
    }

    // How long StartMatch takes to reach the furthest peer: half its round trip.
    // With more than one client, nearer ones start a little early. Sending StartMatch to the furthest first and
    // the others later would even that out, if it ever matters
    private static double StartDelay()
    {
        double delay = 0;
        foreach (NetPeerId peer in Net.Session.ConnectedPeers)
        {
            double oneWay = Net.Session.GetPingMs(peer) is int ping ? ping / 2000.0 : FallbackDelay;
            delay = Math.Max(delay, oneWay);
        }
        return delay;
    }

    private void Start()
    {
        Started = true;
        GD.Print("Match started");
    }

    private void OnMessage(NetMessageType type, NetPeerId sender, ReadOnlySpan<byte> payload)
    {
        if (type == NetMessageType.MatchLoaded && Net.IsHost)
        {
            waitingFor.Remove(sender);
        }
        else if (type == NetMessageType.StartMatch && Net.IsClient && sender == Net.Session.HostPeer && !Started)
        {
            Start();
        }
    }

    // Don't wait forever for someone who left
    private void OnPeerDisconnected(NetPeerId peer) => waitingFor.Remove(peer);
}
