using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using Xunit;

namespace ScarlettSetup.Tests;

public sealed class ExistingPortScannerTests
{
    [Fact]
    public async Task InspectAndImport_PreservesShadersPipelinesSavesAndMods()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"scarlett-setup-port-test-{Guid.NewGuid():N}");
        string sourceDir = Path.Combine(tempRoot, "old-vodka");
        string targetDir = Path.Combine(tempRoot, "target-vodka");
        string gameDir = Path.Combine(tempRoot, "game");

        try
        {
            Directory.CreateDirectory(Path.Combine(sourceDir, "cache", "shaders"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "cache", "pipelines"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "data", "7952987A", "saves"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "mods"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "dlss"));
            Directory.CreateDirectory(gameDir);

            await File.WriteAllTextAsync(Path.Combine(sourceDir, "vodka.exe"), "vodka-bin");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "BUILD.txt"), "vodka v1.2.3");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "cache", "shaders", "s1.cso"), "shader-1");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "cache", "shaders", "s2.cso"), "shader-2");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "cache", "pipelines", "p1.bin"), "pipe-1");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "data", "7952987A", "saves", "SGTA60000"), "save-data");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "mods", "cool.asi"), "mod-bin");
            await File.WriteAllTextAsync(Path.Combine(sourceDir, "dlss", "nvngx_dlss.dll"), "dlss-bin");

            IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
            PortInspection insp = await ExistingPortScanner.InspectFolderAsync(sourceDir, catalog);

            Assert.Equal("vodka-nvidia", insp.SuggestedTargetPortId);
            Assert.True(insp.HasBinaries);
            Assert.True(insp.HasRuntimes);
            Assert.Equal(2, insp.ShaderFileCount);
            Assert.Equal(1, insp.PipelineFileCount);
            Assert.Equal(3, insp.CacheFileCount);
            Assert.True(insp.HasSaves);
            Assert.Equal(1, insp.ModCount);
            Assert.Equal("v1.2.3", insp.DetectedVersionTag);

            PortCatalogEntry target = catalog.First(c => c.Id == "vodka-nvidia");
            var plan = new PortImportPlan(insp, target, true, true, true, true, true, MoveInsteadOfCopy: false);
            PortImportResult result = await ExistingPortScanner.ImportAsync(plan, targetDir, gameDir);

            Assert.True(result.FilesTransferred >= 7);
            Assert.True(File.Exists(Path.Combine(targetDir, "cache", "shaders", "s1.cso")));
            Assert.True(File.Exists(Path.Combine(targetDir, "cache", "pipelines", "p1.bin")));
            Assert.True(File.Exists(Path.Combine(targetDir, "data", "7952987A", "saves", "SGTA60000")));
            Assert.True(File.Exists(Path.Combine(targetDir, "mods", "cool.asi")));
            Assert.Equal(gameDir, await File.ReadAllTextAsync(Path.Combine(targetDir, "game-dir.txt")));
            Assert.True(File.Exists(Path.Combine(targetDir, "installed-runner.json")));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static async Task WriteAsync(string root, params string[] files)
    {
        foreach (string file in files)
        {
            string path = Path.Combine([root, .. file.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, file);
        }
    }

    [Fact]
    public async Task ImportsANewPortWhole_AndDoesNotTakeItForTheOldVodka()
    {
        string root = Path.Combine(Path.GetTempPath(), $"scarlett-setup-whole-{Guid.NewGuid():N}"), source = Path.Combine(root, "vodka-continued-win64"), target = Path.Combine(root, "out");
        try
        {
            await WriteAsync(source, "vodka-continued.exe", "native/core.dll", "D3D12/D3D12Core.dll", "logs/last.log",
                "cache/shaders/a.cso", "data/7952987A/saves/SGTA60000", "mods/cool.asi");
            await WriteAsync(target, "data/7952987A/saves/SGTA60000");
            File.WriteAllText(Path.Combine(target, "data", "7952987A", "saves", "SGTA60000"), "played here before");
            IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
            PortInspection found = await ExistingPortScanner.InspectFolderAsync(source, catalog);
            PortImportPlan plan = ExistingPortScanner.PlanImport(found, catalog, catalog.First(p => p.Id == "suspect"), move: false);

            Assert.Equal("vodka-continued", plan.TargetPort.Id);
            Assert.True(plan.IncludeBinaries && plan.IncludeCache && plan.IncludeSaves && plan.IncludeMods);
            await ExistingPortScanner.ImportAsync(plan, target, null);

            foreach (string file in new[] { "vodka-continued.exe", "native/core.dll", "D3D12/D3D12Core.dll", "cache/shaders/a.cso", "data/7952987A/saves/SGTA60000", "mods/cool.asi", "installed-runner.json" })
                Assert.True(File.Exists(Path.Combine([target, .. file.Split('/')])), file);
            Assert.False(Directory.Exists(Path.Combine(target, "logs")));
            string aside = Assert.Single(Directory.GetDirectories(target, "data-before-import-*"));
            Assert.Equal("played here before", File.ReadAllText(Path.Combine(aside, "7952987A", "saves", "SGTA60000")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The old ports cannot be downloaded any more: without their program, the player's things go to one that can.</summary>
    [Theory]
    [InlineData("old-vodka", "vodka-continued", true)]
    [InlineData("old-larp-amd", "suspect", false)]
    [InlineData("whatever", "suspect", false)]
    public async Task WithoutTheProgram_SavesGoToAPortThatCanBeInstalled(string name, string expected, bool shaders)
    {
        string root = Path.Combine(Path.GetTempPath(), $"scarlett-setup-heir-{Guid.NewGuid():N}"), source = Path.Combine(root, name);
        try
        {
            await WriteAsync(source, "cache/shaders/a.cso", "data/7952987A/saves/SGTA60000");
            IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
            PortImportPlan plan = ExistingPortScanner.PlanImport(
                await ExistingPortScanner.InspectFolderAsync(source, catalog), catalog, catalog.First(p => p.Id == "suspect"), move: false);
            Assert.Equal(expected, plan.TargetPort.Id);
            Assert.Equal(shaders, plan.IncludeCache);
            Assert.True(plan.IncludeSaves);
            Assert.False(plan.IncludeBinaries);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
