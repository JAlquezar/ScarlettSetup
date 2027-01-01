using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using Xunit;

namespace ScarlettSetup.Tests;

[Collection("Language")]
public sealed class HardwareRecommendationTests
{
    [Fact]
    public void RecommendPort_PicksVodkaContinued_AndThePresetForTheCard()
    {
        IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
        Assert.NotEmpty(catalog);

        var nvidia16Gb = new HardwareProfile(
            SetupPlatformOs.Windows, "Windows 11", "NVIDIA GeForce RTX 4080",
            GpuVendor.Nvidia, 16L * 1024 * 1024 * 1024, 16, 32L * 1024 * 1024 * 1024, 32, 16);

        HardwarePortRecommendation nvRec = HardwareRecommendationEngine.RecommendPort(nvidia16Gb, catalog);
        Assert.Equal("vodka-continued", nvRec.RecommendedPort.Id);
        Assert.Equal("series-x", nvRec.Preset.ConsoleMode);
        Assert.Equal(60, nvRec.Preset.FrameRate);
        Assert.Equal("default", nvRec.Preset.StreamBudget);
        Assert.Equal("max", nvRec.Preset.PrecompileCpuProfile);

        var amd8Gb = new HardwareProfile(
            SetupPlatformOs.Windows, "Windows 11", "AMD Radeon RX 6600",
            GpuVendor.Amd, 8L * 1024 * 1024 * 1024, 8, 16L * 1024 * 1024 * 1024, 16, 8);

        HardwarePortRecommendation amdRec = HardwareRecommendationEngine.RecommendPort(amd8Gb, catalog);
        Assert.Equal("vodka-continued", amdRec.RecommendedPort.Id);
        Assert.Equal("series-s", amdRec.Preset.ConsoleMode);
        Assert.Equal(30, amdRec.Preset.FrameRate);
        Assert.Equal("2000", amdRec.Preset.StreamBudget);
        Assert.Equal("amd", amdRec.Preset.Channel);
    }

    [Fact]
    public void Localization_HasEveryLanguage_AndEnglishForTheRest()
    {
        SetupLocalization.SetLanguage("es");
        Assert.Equal("Bienvenido a Scarlett", SetupLocalization.T("welcome.title"));

        SetupLocalization.SetLanguage("en");
        Assert.Equal("Welcome to Scarlett", SetupLocalization.T("welcome.title"));

        SetupLocalization.SetLanguage("PT");
        Assert.Equal("Boas-vindas à Scarlett", SetupLocalization.T("welcome.title"));

        SetupLocalization.SetLanguage("fr");
        Assert.Equal("en", SetupLocalization.CurrentCode);
    }
}
