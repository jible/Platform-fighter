Steam's native library, one per OS. Copy these from the Steamworks SDK's `sdk/redistributable_bin/`
(download it from partner.steamgames.com):

- `win64/steam_api64.dll`        from `redistributable_bin/win64/`
- `osx/libsteam_api.dylib`       from `redistributable_bin/osx/`
- `linux64/libsteam_api.so`      from `redistributable_bin/linux64/`

Use the same SDK version as Steamworks.NET in thirdparty/Steamworks.NET (currently SDK 1.65; its README says which).
The .csproj copies the right one next to the game when building or exporting.
