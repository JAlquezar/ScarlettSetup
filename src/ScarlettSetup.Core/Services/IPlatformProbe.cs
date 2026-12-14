using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public enum ShortcutScope
{
    Desktop,
    StartMenu,
}

/// <summary>
/// OS abstraction so ScarlettSetup.Core stays 100% cross-platform (Windows now; Linux/macOS later).
/// </summary>
public interface IPlatformProbe
{
    SetupPlatformOs CurrentOs { get; }
    string DefaultInstallRoot { get; }
    string DefaultLauncherConfigDir { get; }
    string DefaultPortsDir { get; }
    string? UserRoamingAppDataDir { get; }
    string? UserLocalAppDataDir { get; }

    HardwareProfile DetectHardware();
    IReadOnlyList<string> AutoDetectGameDirectories();
    IReadOnlyList<string> CheckSystemReadinessWarnings(SetupPlan plan, HardwareProfile hardware);
    bool TryCreateShortcut(ShortcutScope scope, string name, string targetExePath, string? workingDir, string? iconPath, string? description);
}
