using Godot;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// Lobbies through ISteamMatchmaking. A Steam lobby is only a member list on Steam's servers;
// the packets go through SteamTransport, which this keeps told who the members are.
// The lobby owner is the host. If the host leaves, the lobby is over for everyone.
public class SteamLobbyService : ILobbyService
{
    // How long to wait for Steam to answer a host or join before giving up
    private const int TimeoutMs = 15000;

    private readonly SteamTransport transport = new();
    private readonly List<NetPeerId> members = new();
    private CSteamID lobby = CSteamID.Nil;
    // The host or join waiting on Steam's answer. Only one at a time
    private TaskCompletionSource<LobbyResult> pending;

    // Kept in fields so they aren't garbage collected while Steam still calls them
    private readonly CallResult<LobbyCreated_t> createResult;
    private readonly CallResult<LobbyEnter_t> enterResult;
    private readonly Callback<LobbyChatUpdate_t> memberChanged;
    private readonly Callback<GameLobbyJoinRequested_t> joinRequested;

    public ITransport Transport => transport;
    public bool InLobby => lobby != CSteamID.Nil;
    public bool IsHost => InLobby && HostPeer == transport.LocalPeer;
    public NetPeerId HostPeer { get; private set; } = NetPeerId.None;
    public IReadOnlyList<NetPeerId> Members => members;
    public LobbyAddress CurrentAddress => InLobby ? new LobbyAddress(lobby.m_SteamID.ToString()) : default;

    public event Action<NetPeerId> MemberJoined;
    public event Action<NetPeerId> MemberLeft;
    public event Action LobbyClosed;
    public event Action<LobbyAddress> JoinRequested;

    public SteamLobbyService()
    {
        createResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
        enterResult = CallResult<LobbyEnter_t>.Create(OnLobbyEntered);
        memberChanged = Callback<LobbyChatUpdate_t>.Create(OnMemberChanged);
        joinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnJoinRequested);
    }

    // Hosting and joining -------------------------------------------------------------------------

    public Task<LobbyResult> HostAsync(LobbySettings settings)
    {
        if (InLobby || pending != null) return Task.FromResult(new LobbyResult(LobbyError.AlreadyInLobby));

        pending = new TaskCompletionSource<LobbyResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        createResult.Set(SteamMatchmaking.CreateLobby(LobbyTypeFor(settings.Visibility), settings.MaxMembers));
        return WithTimeout(pending.Task);
    }

    public Task<LobbyResult> JoinAsync(LobbyAddress address)
    {
        if (InLobby || pending != null) return Task.FromResult(new LobbyResult(LobbyError.AlreadyInLobby));
        if (!ulong.TryParse(address.Value, out ulong lobbyId)) return Task.FromResult(new LobbyResult(LobbyError.NotFound));

        pending = new TaskCompletionSource<LobbyResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        enterResult.Set(SteamMatchmaking.JoinLobby(new CSteamID(lobbyId)));
        return WithTimeout(pending.Task);
    }

    private void OnLobbyCreated(LobbyCreated_t result, bool ioFailure)
    {
        if (ioFailure || result.m_eResult != EResult.k_EResultOK)
        {
            GD.Print($"Steam couldn't create a lobby: {(ioFailure ? "IO failure" : result.m_eResult.ToString())}");
            Finish(new LobbyResult(LobbyError.BackendFailure));
            return;
        }
        var created = new CSteamID(result.m_ulSteamIDLobby);
        // Gave up waiting already, so don't sit in a lobby nobody asked for anymore
        if (pending == null) { SteamMatchmaking.LeaveLobby(created); return; }

        EnterLobby(created);
        Finish(new LobbyResult(LobbyError.None, CurrentAddress));
    }

    private void OnLobbyEntered(LobbyEnter_t result, bool ioFailure)
    {
        var entered = new CSteamID(result.m_ulSteamIDLobby);
        var response = (EChatRoomEnterResponse)result.m_EChatRoomEnterResponse;
        if (ioFailure || response != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
        {
            GD.Print($"Steam couldn't join lobby {entered}: {(ioFailure ? "IO failure" : response.ToString())}");
            Finish(new LobbyResult(response switch
            {
                EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist => LobbyError.NotFound,
                EChatRoomEnterResponse.k_EChatRoomEnterResponseFull => LobbyError.Full,
                _ => LobbyError.BackendFailure,
            }));
            return;
        }
        if (pending == null) { SteamMatchmaking.LeaveLobby(entered); return; }

        EnterLobby(entered);
        Finish(new LobbyResult(LobbyError.None, CurrentAddress));
    }

    private void EnterLobby(CSteamID id)
    {
        lobby = id;
        transport.Start();
        HostPeer = new NetPeerId(SteamMatchmaking.GetLobbyOwner(id).m_SteamID);

        members.Clear();
        int count = SteamMatchmaking.GetNumLobbyMembers(id);
        for (int i = 0; i < count; i++)
        {
            var member = new NetPeerId(SteamMatchmaking.GetLobbyMemberByIndex(id, i).m_SteamID);
            members.Add(member);
            transport.AllowPeer(member);
        }
        GD.Print($"In Steam lobby {id}, {members.Count} member(s), {(IsHost ? "hosting" : $"host is {GetMemberName(HostPeer)}")}");
    }

    private async Task<LobbyResult> WithTimeout(Task<LobbyResult> task)
    {
        if (await Task.WhenAny(task, Task.Delay(TimeoutMs)) == task) return task.Result;
        // Late answers see pending is null and leave the lobby they got
        pending = null;
        return new LobbyResult(LobbyError.Timeout);
    }

    private void Finish(LobbyResult result)
    {
        TaskCompletionSource<LobbyResult> waiting = pending;
        pending = null;
        waiting?.TrySetResult(result);
    }

    // While in a lobby ----------------------------------------------------------------------------

    private void OnMemberChanged(LobbyChatUpdate_t update)
    {
        if (!InLobby || update.m_ulSteamIDLobby != lobby.m_SteamID) return;

        var who = new NetPeerId(update.m_ulSteamIDUserChanged);
        var change = (EChatMemberStateChange)update.m_rgfChatMemberStateChange;

        if ((change & EChatMemberStateChange.k_EChatMemberStateChangeEntered) != 0)
        {
            if (members.Contains(who)) return;
            members.Add(who);
            transport.AllowPeer(who);
            MemberJoined?.Invoke(who);
            return;
        }

        // Left, disconnected, kicked or banned
        if (!members.Remove(who)) return;
        transport.RemovePeer(who);
        MemberLeft?.Invoke(who);
        if (who == HostPeer)
        {
            GD.Print("The host left the lobby");
            Leave();
        }
    }

    // Accepting a friend's invite in the Steam overlay, or "Join game" on their profile, while the game is running.
    // TODO: launching the game from an invite passes +connect_lobby <id> on the command line instead
    private void OnJoinRequested(GameLobbyJoinRequested_t request)
    {
        JoinRequested?.Invoke(new LobbyAddress(request.m_steamIDLobby.m_SteamID.ToString()));
    }

    public void Leave()
    {
        if (!InLobby) return;
        SteamMatchmaking.LeaveLobby(lobby);
        lobby = CSteamID.Nil;
        members.Clear();
        HostPeer = NetPeerId.None;
        transport.Shutdown();
        LobbyClosed?.Invoke();
    }

    public string GetMemberName(NetPeerId peer) => SteamFriends.GetFriendPersonaName(new CSteamID(peer.Value));

    private static ELobbyType LobbyTypeFor(LobbyVisibility visibility) => visibility switch
    {
        LobbyVisibility.Public => ELobbyType.k_ELobbyTypePublic,
        LobbyVisibility.FriendsOnly => ELobbyType.k_ELobbyTypeFriendsOnly,
        _ => ELobbyType.k_ELobbyTypePrivate,
    };
}
