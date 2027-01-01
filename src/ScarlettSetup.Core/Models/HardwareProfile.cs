using ScarlettSetup.Core.Services;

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
    HardwareProfile Card)
{
    /// <summary>Why this port, in the language that the wizard has now.</summary>
    public string Reason
    {
        get
        {
            string settings = $"{Preset.ConsoleMode.ToUpperInvariant()} · {Preset.FrameRate} FPS";
            return Card.GpuVendor == GpuVendor.Unknown
                ? SetupLocalization.F("reco.unknown_fmt", RecommendedPort.Name, settings)
                : SetupLocalization.F("reco.card_fmt", Card.GpuName, Card.VramGb, RecommendedPort.Name, settings);
        }
    }
}
