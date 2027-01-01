# Scarlett Setup

Portable guided installer and zero-config setup wizard for the **Scarlett** ecosystem (**Scarlett Launcher**, **Scarlett Server**, and compatibility ports).

Designed for non-technical users: download a single portable executable (`ScarlettSetup.exe`), choose what you want to install, and let the wizard download, verify, and configure everything automatically.

## Features

- **English, Spanish and Brazilian Portuguese**: it starts in the language of Windows, and the launcher and the server that it installs use the same one.
- **Single portable executable** (`win-x64` self-contained — no pre-installed .NET runtime or Administrator permissions required by default).
- **Modular installation**: install **Scarlett Launcher only**, **Scarlett Server only**, or **both**.
- **The ports people use today**: offers the same reviewed list as Scarlett Launcher (`catalog/ports.json` of the launcher, read live, with a copy inside) and downloads each port from wherever its author publishes it: GitHub, Forgejo, GitLab or Radicle. Interrupted downloads go on from where they were, SHA-256 is checked when the author publishes it, and the libraries a port needs are added.
- **Smart discovery & import of existing ports**: detects previous installations and lets you **copy or move** your **compiled shaders, saves and mods**. Old ports that can no longer be downloaded (VODKA, LarpCity and others) are still recognised. If the folder has no program we can use, your saves and mods go to a port that can be installed.
- **Hardware advisor (GPU / VRAM / CPU)**: inspects your GPU and VRAM and automatically recommends the best compatibility port (e.g., `VODKA Continued` on NVIDIA and AMD, or `Suspect` on Intel Arc) along with the optimal VRAM preset.
- **Non-destructive config merge**: merges `config.json` and `server-config.json` safely, preserving existing favorites, identity keys, or settings if you re-run the wizard.
- **Shortcuts & interactive guide**: optionally creates Desktop / Start Menu shortcuts and launches Scarlett Launcher / Scarlett Server straight into their skippable interactive tour.

## Architecture Ready for Linux & macOS

The solution separates cross-platform business logic from native UI frontends:

- `src/ScarlettSetup.Core` (`net8.0`): port catalog and installer, hardware recommendation engine, existing port scanner/importer, SHA-256 verified GitHub Release client, and setup orchestrator. Zero Win32 or WPF dependencies.
- `src/ScarlettSetup.Windows` (`net8.0-windows`): portable WPF setup wizard + `WindowsPlatformProbe` (DXGI GPU inspection, RAM/CPU detection, `.lnk` shortcut creation).
- **Future targets**: add `src/ScarlettSetup.Linux` / `src/ScarlettSetup.MacOs` (Avalonia or terminal TUI) implementing `IPlatformProbe`, and enable the `linux-x64` / `osx-arm64` jobs in `.github/workflows/release.yml`.

## Local Build & Portable Publish

```powershell
dotnet test tests/ScarlettSetup.Tests/ScarlettSetup.Tests.csproj -c Release
dotnet publish src/ScarlettSetup.Windows/ScarlettSetup.Windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist/win-x64
```

See [CONTRIBUTING.md](CONTRIBUTING.md) before you send a change, and [SECURITY.md](SECURITY.md) to report a security problem.

## Releasing on GitHub

```powershell
git tag v1.2.0
git push origin v1.2.0
```

The first line of `RELEASE_NOTES.md` must end with the tag for those notes to be used.

`src/ScarlettSetup.Core/catalog/ports.json` is a copy of the launcher's file. Refresh it before each release; it is only used when the live one cannot be read. `retired.json` lists the old ports, which are recognised for importing and never offered.
