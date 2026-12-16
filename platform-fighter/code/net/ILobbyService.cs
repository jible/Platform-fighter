using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// Where to find a lobby, as an opaque string only the matching backend understands.
/// ENet: "192.168.1.5:8000". Steam: the lobby's SteamID.
/// Lets menus pass join targets around (invites, text boxes, recent lobbies) without knowing the backend.
/// </summary>
public readonly record struct LobbyAddress(string Value)
{
    public override string ToString() => Value;
}

public enum LobbyVisibility
{
    /// <summary>Join only with an invite or the address.</summary>
    Private,
    FriendsOnly,
    Public,
}

public record LobbySettings(int MaxMembers = 2, LobbyVisibility Visibility = LobbyVisibility.Private);

public enum LobbyError
{
    None,
    Timeout,
    NotFound,
    Full,
    /// <summary>The backend refused (no network, Steam not running, port in use, ...).</summary>
    BackendFailure,
    AlreadyInLobby,
}

public readonly record struct LobbyResult(LobbyError Error, LobbyAddress Address = default)
{
    public bool Success => Error == LobbyError.None;
}

/// <summary>
/// Creates, joins and tracks lobbies, and sets up the transport for the lobby's members.
/// One implementation per backend, each paired with its ITransport.
///
/// Game code asks this "am I in a lobby, who is in it, who is host" and sends
/// game messages through Transport.
/// </summary>
public interface ILobbyService
{
    /// <summary>Carries packets between this lobby's members.</summary>
    ITransport Transport { get; }

    bool InLobby { get; }
    bool IsHost { get; }

    /// <summary>The host's id. None when not in a lobby.</summary>
    NetPeerId HostPeer { get; }

    /// <summary>Everyone in the lobby, including this machine.</summary>
    IReadOnlyList<NetPeerId> Members { get; }

    /// <summary>The address others can use to join. default when not in a lobby.</summary>
    LobbyAddress CurrentAddress { get; }

    event Action<NetPeerId> MemberJoined;
    event Action<NetPeerId> MemberLeft;

    /// <summary>This machine left the lobby, by choice, by being kicked or because the host closed it.</summary>
    event Action LobbyClosed;

    /// <summary>
    /// The platform asked to join a lobby from outside the game,
    /// for example by accepting a Steam friend invite. Menus decide whether to JoinAsync it.
    /// </summary>
    event Action<LobbyAddress> JoinRequested;

    /// <summary>Creates a lobby and becomes its host.</summary>
    Task<LobbyResult> HostAsync(LobbySettings settings);

    Task<LobbyResult> JoinAsync(LobbyAddress address);

    /// <summary>Leaves the current lobby and shuts the transport down. Does nothing when not in a lobby.</summary>
    void Leave();

    /// <summary>Returns a display name for a member (Steam persona name, or "Player 2" style for ENet).</summary>
    string GetMemberName(NetPeerId peer);
}
