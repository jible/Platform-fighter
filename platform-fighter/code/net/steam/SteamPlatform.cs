using Godot;
using Steamworks;
using System;

// Starts and stops the Steam API. If Steam can't start (not installed, not running, not logged in,
// native library missing), the game carries on offline only.
public static class SteamPlatform
{
    // Dev builds read the app id from here. 480 is Valve's shared test app, Spacewar, until ours is approved.
    // Builds launched through Steam get the id from Steam itself and don't need the file
    private const string AppIdFile = "res://steam_appid.txt";

    public static bool IsRunning { get; private set; }

    public static bool TryInit()
    {
        if (IsRunning) return true;

        if (OS.IsDebugBuild()) UseDevAppId();
        SteamNativeLibrary.RegisterResolver();

        try
        {
            // Catches the wrong Steamworks.NET DLL for this OS, see the .csproj
            if (!Packsize.Test())
            {
                GD.PushError("Steamworks.NET was built for a different OS than this one. Check the Steamworks reference in the .csproj");
                return false;
            }

            ESteamAPIInitResult result = SteamAPI.InitEx(out string error);
            if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
            {
                GD.Print($"Steam didn't start ({result}: {error}). Online play is off");
                return false;
            }
        }
        catch (EntryPointNotFoundException e)
        {
            GD.PushWarning($"Steam's native library is a different SDK version than Steamworks.NET expects, online play is off. "
                + $"See thirdparty/Steamworks.NET/README.md. {e.Message}");
            return false;
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException)
        {
            GD.PushWarning($"Steam's native library couldn't load, online play is off. See native/steam/README.md. {e.Message}");
            return false;
        }

        IsRunning = true;
        GD.Print($"Steam started as {SteamFriends.GetPersonaName()} ({SteamUser.GetSteamID()})");
        return true;
    }

    // Once per frame. Delivers Steam's callbacks (lobby changes, session requests, ...) on the main thread
    public static void RunCallbacks()
    {
        if (IsRunning) SteamAPI.RunCallbacks();
    }

    public static void Shutdown()
    {
        if (!IsRunning) return;
        SteamAPI.Shutdown();
        IsRunning = false;
    }

    // Steam reads steam_appid.txt from the working directory, which isn't always the project folder
    // when the editor runs the game. The SteamAppId environment variable works wherever it runs from.
    // OS.SetEnvironment, since .NET's own one doesn't reach native code on Mac and Linux
    private static void UseDevAppId()
    {
        if (!FileAccess.FileExists(AppIdFile)) return;
        string appId = FileAccess.GetFileAsString(AppIdFile).Trim();
        if (appId.Length == 0) return;
        OS.SetEnvironment("SteamAppId", appId);
        OS.SetEnvironment("SteamGameId", appId);
    }
}
