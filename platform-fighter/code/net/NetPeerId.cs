using System;

/// <summary>
/// Identifies one machine in an online session, independent of the backend.
/// ENet stores its int peer id here; Steam stores the 64-bit SteamID.
/// Game code should only compare and store these, never read Value's meaning.
/// </summary>
public readonly record struct NetPeerId(ulong Value)
{
    public static readonly NetPeerId None = new(0);

    public bool IsValid => Value != 0;

    public override string ToString() => IsValid ? $"Peer({Value})" : "Peer(None)";
}
