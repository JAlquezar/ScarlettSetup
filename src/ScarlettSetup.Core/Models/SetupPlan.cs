namespace ScarlettSetup.Core.Models;

public enum PortActionMode
{
    InstallRecommended,
    ImportExisting,
    SkipForLater,
}

public sealed class SetupPlan
{
    public bool InstallLauncher { get; set; } = true;
    public bool InstallServer { get; set; }
    public string InstallRootDir { get; set; } = "";
    public string LauncherConfigDir { get; set; } = "";
    public string PortsDir { get; set; } = "";
    public string GameDir { get; set; } = "";
    public string Language { get; set; } = "es";
    public bool CreateDesktopShortcuts { get; set; } = true;
    public bool CreateStartMenuShortcuts { get; set; } = true;

    public PortActionMode PortMode { get; set; } = PortActionMode.InstallRecommended;
    public PortCatalogEntry? SelectedPort { get; set; }
    public PortImportPlan? ImportPlan { get; set; }
    public VramPresetRecommendation Preset { get; set; } = new("series-x", "default", 60, "max", "nvidia");

    // Server quick settings
    public string ServerName { get; set; } = "Mi Servidor Scarlett";
    public string ServerVisibility { get; set; } = "private";
    public int ServerMaxPlayers { get; set; } = 32;
    public int ServerInfoPort { get; set; } = 27020;
    public int ServerRelayPort { get; set; } = 27019;
}

public sealed record SetupStepProgress(
    string StepId,
    double Fraction,
    string Message);

public sealed record SetupResult(
    bool Success,
    string? LauncherExePath,
    string? ServerExePath,
    string? InstalledPortDir,
    IReadOnlyList<string> Warnings,
    string? ErrorMessage = null,
    string? PortProblem = null);
