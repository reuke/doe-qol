# DOE-QOL

A vibe-coded mod for Dungeons of Eternity (Steam PCVR), adding quality-of-life
features: health bars, equipment and perk details, weapon ammo counters and Russian localization.

## Install or update

Version 0.8.0 targets the Frostbound update on Steam PCVR (build 27518066).
Close the game. Install the .NET 6 x64 runtime if needed. Extract the full ZIP
next to `DoE.exe`. The loader uses `winhttp.dll`. When upgrading from the
bundled 0.8.0 release, move its old MelonLoader `version.dll` and `MelonLoader`
folder outside the game first. Keep `UserData` and other mods you use.
Replace both `Mods/DOE-QOL.dll` and `Mods/DOE-QOL-Content`. Existing external
JSON files take priority over the built-in translations. The first launch
may take a few minutes while the loader downloads and prepares dependencies.
Open the DOE-QOL panel in the game settings to enable the features you want.

## Установка и обновление

Закройте игру. Для работы нужен .NET 6 x64. При обновлении с комплекта 0.8.0
сначала перенесите старые `version.dll` от MelonLoader и папку `MelonLoader`
за пределы игры. Сохраните `UserData` и другие нужные вам моды.
Распакуйте весь ZIP в папку с `DoE.exe`. Новый загрузчик использует `winhttp.dll`.
Замените и `Mods/DOE-QOL.dll`, и папку `Mods/DOE-QOL-Content`, иначе могут остаться
старые тексты. При первом запуске загрузчик скачает и подготовит библиотеки.
Это может занять несколько минут. В настройках игры откройте панель DOE-QOL
и включите **Russian language**.

## Build from source

Build requirements: a .NET SDK that can target .NET 6, the game, and
[MelonLoader 0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5)
with the .NET 6 x64 runtime. Use the Windows x64 release for Steam PCVR.
Run the game once with MelonLoader to generate `MelonLoader/Il2CppAssemblies`,
then close it. The project reads those assemblies and `MelonLoader/net6` from
your game installation.

Replace `<game-directory>` with your game installation directory and run:

```sh
dotnet build -c Release -p:GameDir="<game-directory>"
```

Output: `bin/Release/net6.0/DOE-QOL.dll`, with the JSON text catalogs embedded.
For a DLL-only install, copy it into the game's `Mods` directory and move
any older `DOE-QOL-Content` folder out of `Mods` to use the embedded catalogs.

CC0 applies only to rights held by this project's contributors; rights in Dungeons of Eternity content and other third-party materials remain with their respective owners.
