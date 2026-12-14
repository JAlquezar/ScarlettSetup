# Scarlett Setup

Asistente portátil de instalación y configuración automática para el ecosistema **Scarlett** (**Scarlett Launcher**, **Scarlett Server** y ports de compatibilidad).

Pensado para usuarios sin conocimientos técnicos: descarga un único ejecutable (`ScarlettSetup.exe`), elige qué quieres instalar y deja todo configurado automáticamente.

## Funcionalidades

- **Portable en un único ejecutable** (`win-x64` self-contained, no requiere instalar .NET previamente ni permisos de Administrador por defecto).
- **Instalación modular**: elige instalar **solo Launcher**, **solo Server** o **ambos**.
- **Detección e importación inteligente de ports existentes**: detecta instalaciones previas (VODKA Roaming/Local, LarpCity, CNF-Larp, Victory, etc.) y permite **copiar o mover** tus **shaders, blobs de pipeline, partidas y mods** sin tener que recompilar nada.
- **Asesor de hardware (GPU / VRAM / CPU)**: detecta tu tarjeta gráfica y recomienda automáticamente el port óptimo (por ejemplo `VODKA` en NVIDIA RTX o `Larp-AMD (iceboerg)` en Radeon) junto con el preset de VRAM adecuado.
- **Configuración segura sin pérdidas**: combina `config.json` y `server-config.json` preservando favoritos, identidad o ajustes existentes si re-ejecutas el asistente.
- **Accesos directos y guía interactiva**: crea accesos directos opcionales en Escritorio / Menú Inicio y abre Launcher/Server con su tour interactivo activado.

## Arquitectura preparada para Linux y macOS

La solución separa la lógica de negocio multiplataforma del frontend nativo:

- `src/ScarlettSetup.Core` (`net8.0`): detección de catálogo, motor de recomendación, escáner/importador de ports, cliente de GitHub Releases con verificación SHA-256 y orquestación. Sin dependencias de Win32 ni WPF.
- `src/ScarlettSetup.Windows` (`net8.0-windows`): wizard WPF portable + `WindowsPlatformProbe` (DXGI, memoria, accesos directos `.lnk`).
- Futuro: añadir `src/ScarlettSetup.Linux` / `src/ScarlettSetup.MacOs` (Avalonia o CLI TUI) implementando `IPlatformProbe` y añadiendo los jobs `linux-x64` y `osx-arm64` en `.github/workflows/release.yml`.

## Compilación local

```powershell
dotnet test tests/ScarlettSetup.Tests/ScarlettSetup.Tests.csproj -c Release
dotnet publish src/ScarlettSetup.Windows/ScarlettSetup.Windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist/win-x64
```

## Publicar en GitHub

```powershell
git remote add origin https://github.com/JAlquezar/ScarlettSetup.git
git push -u origin main
git tag v1.0.0
git push origin v1.0.0
```
