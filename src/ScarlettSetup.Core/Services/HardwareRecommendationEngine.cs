using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public static class HardwareRecommendationEngine
{
    public static VramPresetRecommendation RecommendVramPreset(HardwareProfile hw)
    {
        string consoleMode;
        string streamBudget;
        int fps;

        if (hw.VramGb > 0 && hw.VramGb < 10)
        {
            consoleMode = "series-s";
            streamBudget = "2000";
            fps = 30;
        }
        else if (hw.VramGb >= 10 && hw.VramGb < 14)
        {
            consoleMode = "series-x";
            streamBudget = "3500";
            fps = 60;
        }
        else if (hw.VramGb == 0)
        {
            consoleMode = "series-s";
            streamBudget = "2000";
            fps = 30;
        }
        else
        {
            consoleMode = "series-x";
            streamBudget = "default";
            fps = 60;
        }

        string cpuProfile = hw.CpuThreads switch
        {
            >= 12 => "max",
            >= 8 => "high",
            >= 4 => "medium",
            _ => "auto",
        };

        string channel = hw.GpuVendor == GpuVendor.Amd ? "amd" : "nvidia";
        return new VramPresetRecommendation(consoleMode, streamBudget, fps, cpuProfile, channel);
    }

    /// <summary>
    /// The ports for this card, best first. VODKA Continued goes first on NVIDIA and AMD: it is where the launcher
    /// starts too, and players of both makers report that it runs. Intel has no reports yet, so it gets the one that
    /// names Intel among its cards and brings every library with it.
    /// </summary>
    public static HardwarePortRecommendation RecommendPort(
        HardwareProfile hw,
        IReadOnlyList<PortCatalogEntry> catalog)
    {
        IReadOnlyList<PortCatalogEntry> installable = PortCatalogService.Installable(catalog);
        if (installable.Count == 0)
            throw new ArgumentException("Port catalog cannot be empty.", nameof(catalog));

        List<PortCatalogEntry> fitting = [.. installable.Where(p => p.RunsOn(hw.GpuVendor))];
        string[] first = hw.GpuVendor switch
        {
            GpuVendor.Nvidia => ["vodka-continued", "suspect", "darner", "mandy"],
            GpuVendor.Amd => ["vodka-continued", "clancy", "suspect"],
            _ => ["suspect", "mandy", "clancy"],
        };
        List<PortCatalogEntry> ranked = [.. (fitting.Count > 0 ? fitting : installable)
            .OrderBy(p => Array.IndexOf(first, p.Id) is >= 0 and var place ? place : first.Length)];

        VramPresetRecommendation preset = RecommendVramPreset(hw);
        return new HardwarePortRecommendation(ranked[0], ranked, preset, hw);
    }
}
