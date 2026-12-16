Steamworks.NET 2025.165.0, built against Steamworks SDK 1.65 (https://github.com/rlabrecque/Steamworks.NET, tag 2025.165.0, MIT licence),
the C# files from `com.rlabrecque.steamworks.net/Runtime`, unchanged.

Compiled into the game as source rather than used from NuGet, because the NuGet package's 64-bit DLLs
are marked x64-only and won't load in Godot on Apple Silicon Macs. Compiled here, it runs on any CPU.
The .csproj sets STEAMWORKS_WIN or STEAMWORKS_LIN_OSX per target OS, which picks the native library
name and how Steam's callback structs are packed.

To update: replace this folder's .cs files with the Runtime folder of a newer tag, and update the
native libraries in native/steam/ to the Steamworks SDK version that release names.
