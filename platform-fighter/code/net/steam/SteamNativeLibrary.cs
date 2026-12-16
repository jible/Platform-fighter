using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// Tells .NET where Steam's native library is. Godot loads the game's assembly from memory, not from its file,
// so .NET doesn't know the folder it came from and only looks next to the .NET runtime and the Godot app.
// Steamworks.NET is compiled into the game's assembly, so this resolver catches its calls into steam_api.
public static class SteamNativeLibrary
{
    private static bool registered;
    // .NET asks again for every Steam function the first time it's called, so remember the first answer
    private static IntPtr loaded;

    public static void RegisterResolver()
    {
        if (registered) return;
        registered = true;
        NativeLibrary.SetDllImportResolver(typeof(SteamNativeLibrary).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        // Steamworks.NET asks for steam_api64 on Windows and steam_api elsewhere. Anything else loads as usual
        if (libraryName != "steam_api" && libraryName != "steam_api64") return IntPtr.Zero;
        if (loaded != IntPtr.Zero) return loaded;

        foreach (string path in Candidates())
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr handle))
            {
                GD.Print($"Loaded Steam's native library from {path}");
                loaded = handle;
                return handle;
            }
        }
        GD.PushWarning($"Couldn't find {FileName} in: {string.Join(", ", Candidates())}");
        return IntPtr.Zero;
    }

    private static string FileName =>
        OperatingSystem.IsWindows() ? "steam_api64.dll" :
        OperatingSystem.IsMacOS() ? "libsteam_api.dylib" :
        "libsteam_api.so";

    private static string SdkFolder =>
        OperatingSystem.IsWindows() ? "win64" :
        OperatingSystem.IsMacOS() ? "osx" :
        "linux64";

    private static IEnumerable<string> Candidates()
    {
        // Running from the editor: straight from the project
        if (OS.HasFeature("editor"))
        {
            yield return ProjectSettings.GlobalizePath($"res://native/steam/{SdkFolder}/{FileName}");
        }

        // Exported: the .csproj publishes it next to the game's assemblies, in Godot's data_* folder.
        // That folder is next to the executable on Windows and Linux, and in Contents/Resources on Mac
        string exeDir = Path.GetDirectoryName(OS.GetExecutablePath());
        yield return Path.Combine(exeDir, FileName);
        foreach (string dir in new[] { exeDir, Path.Combine(exeDir, "..", "Resources"), Path.Combine(exeDir, "..", "Frameworks") })
        {
            if (!Directory.Exists(dir)) continue;
            yield return Path.Combine(dir, FileName);
            foreach (string dataDir in Directory.GetDirectories(dir, "data_*"))
            {
                yield return Path.Combine(dataDir, FileName);
            }
        }
    }
}
