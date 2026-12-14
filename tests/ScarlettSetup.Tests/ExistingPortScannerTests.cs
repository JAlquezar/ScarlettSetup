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
}
