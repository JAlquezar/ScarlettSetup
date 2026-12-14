namespace ScarlettSetup.Core.Models;

public enum GpuVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel,
}

public enum SetupPlatformOs
{
    Windows,
    Linux,
    MacOs,
}

public sealed record HardwareProfile(
    SetupPlatformOs PlatformOs,
    string OsDescription,
    string GpuName,
    GpuVendor GpuVendor,
    long DedicatedVramBytes,
    int VramGb,
    long TotalRamBytes,
    int RamGb,
    int CpuThreads,
    bool HasHdrDisplay = false);

public sealed record VramPresetRecommendation(
    string ConsoleMode,
    string StreamBudget,
    int FrameRate,
    string PrecompileCpuProfile,
    string Channel);

public sealed record HardwarePortRecommendation(
    PortCatalogEntry RecommendedPort,
    IReadOnlyList<PortCatalogEntry> RankedPorts,
    VramPresetRecommendation Preset,
    string ReasonEs,
    string ReasonEn);
