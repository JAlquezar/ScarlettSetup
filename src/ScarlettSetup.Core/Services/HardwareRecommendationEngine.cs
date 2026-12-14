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

    public static HardwarePortRecommendation RecommendPort(
        HardwareProfile hw,
        IReadOnlyList<PortCatalogEntry> catalog)
    {
        if (catalog.Count == 0)
            throw new ArgumentException("Port catalog cannot be empty.", nameof(catalog));

        VramPresetRecommendation preset = RecommendVramPreset(hw);
        string[] preferredOrder;
        string reasonEs;
        string reasonEn;

        switch (hw.GpuVendor)
        {
            case GpuVendor.Nvidia:
                preferredOrder = ["vodka-nvidia", "larpcity-nvidia", "sixmoon-nvidia", "scarlett-layer"];
                reasonEs = $"Detectada GPU NVIDIA ({hw.GpuName}, {hw.VramGb} GB VRAM). Recomendamos VODKA por su estabilidad de VRAM, soporte DLSS/Streamline y precompilación rápida ({preset.ConsoleMode.ToUpperInvariant()} · {preset.FrameRate} FPS).";
                reasonEn = $"Detected NVIDIA GPU ({hw.GpuName}, {hw.VramGb} GB VRAM). VODKA is recommended for VRAM stability, DLSS/Streamline support, and fast precompilation ({preset.ConsoleMode.ToUpperInvariant()} · {preset.FrameRate} FPS).";
                break;

            case GpuVendor.Amd:
                preferredOrder = ["larp-iceboerg", "larpcity-amd", "scarlett-layer", "xvalkyrie"];
                reasonEs = $"Detectada GPU AMD Radeon ({hw.GpuName}, {hw.VramGb} GB VRAM). Recomendamos Larp-AMD (iceboerg) con mitigaciones específicas para drivers RDNA y compilación segura ({preset.ConsoleMode.ToUpperInvariant()} · {preset.FrameRate} FPS).";
                reasonEn = $"Detected AMD Radeon GPU ({hw.GpuName}, {hw.VramGb} GB VRAM). Larp-AMD (iceboerg) is recommended for RDNA driver mitigations and stable shader compilation ({preset.ConsoleMode.ToUpperInvariant()} · {preset.FrameRate} FPS).";
                break;

            default:
                preferredOrder = ["larpcity-nvidia", "scarlett-layer", "vodka-nvidia", "xvalkyrie"];
                reasonEs = $"No se detectó GPU dedicada NVIDIA/AMD ({hw.GpuName}). Se selecciona el perfil base más compatible ({preset.ConsoleMode.ToUpperInvariant()} · {preset.FrameRate} FPS).";
                reasonEn = $"No dedicated NVIDIA/AMD GPU detected ({hw.GpuName}). Selecting the most compatible baseline port ({preset.ConsoleMode.ToUpperInvariant()} · {preset.FrameRate} FPS).";
                break;
        }

        var ranked = new List<PortCatalogEntry>(catalog.Count);
        foreach (string id in preferredOrder)
        {
            PortCatalogEntry? match = catalog.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !ranked.Contains(match))
                ranked.Add(match);
        }
        foreach (PortCatalogEntry entry in catalog)
        {
            if (!ranked.Contains(entry))
                ranked.Add(entry);
        }

        return new HardwarePortRecommendation(ranked[0], ranked, preset, reasonEs, reasonEn);
    }
}
