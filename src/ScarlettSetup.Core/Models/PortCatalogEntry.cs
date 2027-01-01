using System.Text.Json.Serialization;
using ScarlettSetup.Core.Services.Ports;

namespace ScarlettSetup.Core.Models;

/// <summary>
/// A port as the launcher publishes it in <c>catalog/ports.json</c>. That file leaves out what is at its usual
/// value, so the values here must be the ones the launcher starts from.
/// </summary>
public sealed class PortCatalogEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string GpuTag { get; set; } = "NVIDIA / AMD";

    /// <summary>The repository of its developer, in any form <see cref="RepoSource"/> reads.</summary>
    public string Source { get; set; } = "";

    /// <summary>Other places of the same developer, asked when the first does not answer.</summary>
    public List<string> Mirrors { get; set; } = new();
    public string TagFilter { get; set; } = "";
    public bool IncludePrereleases { get; set; }

    /// <summary>A regular expression for the file to download.</summary>
    public string AssetRegex { get; set; } = "";
    public string Subfolder { get; set; } = "";
    public string ExeRelativePath { get; set; } = "";
    public string LauncherRelativePath { get; set; } = "";
    public string LaunchKind { get; set; } = "generic";
    public List<string> PreserveDirs { get; set; } = ["data", "data-online", "mods", "cache"];

    /// <summary>Libraries its package leaves out, by their name in <see cref="PortRuntimes"/>.</summary>
    public List<string> Runtimes { get; set; } = new();

    /// <summary>Set when it cannot be downloaded from here.</summary>
    public string ManualReason { get; set; } = "";

    /// <summary>Its repository is gone. It is only known so that who has it can import it.</summary>
    public bool Retired { get; set; }

    [JsonIgnore]
    public bool CanInstall => !Retired && ManualReason.Length == 0 && AssetRegex.Length > 0 && RepoSource.Parse(Source) is not null;

    [JsonIgnore]
    public bool IsLarpCompatible => LaunchKind.Equals("larp", StringComparison.OrdinalIgnoreCase);

    /// <summary>The program that opens it, inside its folder: the engine or, without one, its own launcher.</summary>
    [JsonIgnore]
    public string Program => ExeRelativePath.Length > 0 ? ExeRelativePath : LauncherRelativePath;

    [JsonIgnore]
    public string FolderName => Subfolder.Length == 0 ? "Larp" : Subfolder;

    /// <summary>With a card that could not be recognized, nothing is ruled out.</summary>
    public bool RunsOn(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => GpuTag.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase),
        GpuVendor.Amd => GpuTag.Contains("AMD", StringComparison.OrdinalIgnoreCase),
        GpuVendor.Intel => GpuTag.Contains("Intel", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };
}
