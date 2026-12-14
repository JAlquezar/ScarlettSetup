# Scarlett Setup

Portable guided installer and zero-config setup wizard for the **Scarlett** ecosystem (**Scarlett Launcher**, **Scarlett Server**, and compatibility ports).

Designed for non-technical users: download a single portable executable (`ScarlettSetup.exe`), choose what you want to install, and let the wizard download, verify, and configure everything automatically.

## Features

- **Single portable executable** (`win-x64` self-contained — no pre-installed .NET runtime or Administrator permissions required by default).
- **Modular installation**: install **Scarlett Launcher only**, **Scarlett Server only**, or **both**.
- **Smart discovery & import of existing ports**: automatically detects previous installations (VODKA Roaming/Local, LarpCity, CNF-Larp, Victory, etc.) and lets you **copy or move** your **compiled shaders, pipeline caches, saves, and mods** so you never have to recompile shaders from scratch.
- **Hardware advisor (GPU / VRAM / CPU)**: inspects your GPU and VRAM and automatically recommends the best compatibility port (e.g., `VODKA` on NVIDIA RTX or `Larp-AMD (iceboerg)` on Radeon) along with the optimal VRAM preset.
- **Non-destructive config merge**: merges `config.json` and `server-config.json` safely, preserving existing favorites, identity keys, or settings if you re-run the wizard.
- **Shortcuts & interactive guide**: optionally creates Desktop / Start Menu shortcuts and launches Scarlett Launcher / Scarlett Server straight into their skippable interactive tour.

## Architecture Ready for Linux & macOS

The solution separates cross-platform business logic from native UI frontends:

- `src/ScarlettSetup.Core` (`net8.0`): port catalog, hardware recommendation engine, existing port scanner/importer, SHA-256 verified GitHub Release client, and setup orchestrator. Zero Win32 or WPF dependencies.
- `src/ScarlettSetup.Windows` (`net8.0-windows`): portable WPF setup wizard + `WindowsPlatformProbe` (DXGI GPU inspection, RAM/CPU detection, `.lnk` shortcut creation).
- **Future targets**: add `src/ScarlettSetup.Linux` / `src/ScarlettSetup.MacOs` (Avalonia or terminal TUI) implementing `IPlatformProbe`, and enable the `linux-x64` / `osx-arm64` jobs in `.github/workflows/release.yml`.

## Local Build & Portable Publish

```powershell
dotnet test tests/ScarlettSetup.Tests/ScarlettSetup.Tests.csproj -c Release
dotnet publish src/ScarlettSetup.Windows/ScarlettSetup.Windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist/win-x64
```

## Releasing on GitHub

```powershell
git tag v1.0.0
git push origin v1.0.0
```
