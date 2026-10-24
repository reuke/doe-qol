# DOE-QOL

A vibe-coded mod for Dungeons of Eternity (Steam PCVR), adding quality-of-life
features: health bars, equipment and perk details, weapon ammo counters and Russian localization.

Build requirements: a .NET SDK that can target .NET 6, the game, and
[MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3).
Run the game once with MelonLoader to generate `MelonLoader/Il2CppAssemblies`,
then close it. The project reads those assemblies and `MelonLoader/net6` from
your game installation.

Replace `<game-directory>` with your game installation directory and run:

```sh
dotnet build -c Release -p:GameDir="<game-directory>"
```

Output: `bin/Release/net6.0/DOE-QOL.dll`, with the JSON text catalogs embedded.
To use it, copy the DLL into the game's `Mods` directory.

CC0 applies only to rights held by this project's contributors; rights in Dungeons of Eternity content and other third-party materials remain with their respective owners.
