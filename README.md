# FrontLoader

Mod loader for the game **Ground in Flames** (Godot 4, .NET 8). Unofficial, not affiliated with the game's developer.

The player guide is in [FrontLoader/README.txt](FrontLoader/README.txt), the guide for mod authors is in [FrontLoader/For modders](FrontLoader/For%20modders).

## How it works

- `FrontLoader.exe` (the launcher) makes a separate copy of the game next to the original and starts it. The original game files are not changed.
- `FrontLoader.dll` is loaded by that copy and patches the game's code in memory with HarmonyX. This may be why some antivirus engines flag it.
- The modded game does not contact the game's servers. The local game mode connects players' computers directly.

## What is in this repository

| Folder | Contents |
| --- | --- |
| `src/Launcher` | Source of `FrontLoader.exe` (C#, WinForms, .NET Framework 4) |
| `src/Loader` | Source of `FrontLoader.dll` (C#, .NET 8) |
| `src/lib` | Unmodified third-party libraries: HarmonyX, MonoMod, Iced, Mono.Cecil (all MIT, see `LICENSES.txt`) |
| `src/art` | Logo and icon |
| `FrontLoader` | Text files and the two example mods that go into the release archive |

`example-code.dll` is the compiled example mod, its source is in `FrontLoader/For modders/example-code source`.

## How to build

You need Windows, [.NET SDK 8 or newer](https://dotnet.microsoft.com/download) and the installed game (the loader is compiled against the game's `GodotSharp.dll`, which is not included here).

In PowerShell, from the root of the repository, with your own path to the game:

```powershell
powershell -ExecutionPolicy Bypass -File src\pack.ps1 -Game "C:\Program Files (x86)\Steam\steamapps\common\GroundInFlames"
```

The result is `FrontLoader-1.4.1.zip` in the root of the repository, the same set of files as in the release.
`src\build.ps1` with the same parameter only builds, without the archive.
