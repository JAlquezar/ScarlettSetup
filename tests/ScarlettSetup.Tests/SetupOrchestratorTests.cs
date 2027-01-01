using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using ScarlettSetup.Core.Services.Ports;
using Xunit;

namespace ScarlettSetup.Tests;

public sealed class SetupOrchestratorTests
{
    private sealed class FakePlatformProbe(string tempRoot) : IPlatformProbe
    {
        public List<(ShortcutScope Scope, string Name, string Target)> CreatedShortcuts { get; } = new();

        public SetupPlatformOs CurrentOs => SetupPlatformOs.Windows;
        public string DefaultInstallRoot => Path.Combine(tempRoot, "Scarlett");
        public string DefaultLauncherConfigDir => Path.Combine(tempRoot, "LauncherCfg");
        public string DefaultPortsDir => Path.Combine(tempRoot, "LauncherCfg", "ports");
        public string? UserRoamingAppDataDir => Path.Combine(tempRoot, "Roaming");
        public string? UserLocalAppDataDir => Path.Combine(tempRoot, "Local");

        public HardwareProfile DetectHardware() => new(
            SetupPlatformOs.Windows, "Windows 11", "NVIDIA GeForce RTX 4070",
            GpuVendor.Nvidia, 12L * 1024 * 1024 * 1024, 12, 32L * 1024 * 1024 * 1024, 32, 16);

        public IReadOnlyList<string> AutoDetectGameDirectories() => Array.Empty<string>();
        public IReadOnlyList<string> CheckSystemReadinessWarnings(SetupPlan plan, HardwareProfile hardware) => Array.Empty<string>();

        public bool TryCreateShortcut(ShortcutScope scope, string name, string targetExePath, string? workingDir, string? iconPath, string? description)
        {
            CreatedShortcuts.Add((scope, name, targetExePath));
            return true;
        }
    }

    private sealed class FakeReleaseHandler(
        byte[] launcherZip, string launcherSha,
        byte[] serverZip, string serverSha) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("/repos/JAlquezar/ScarlettLauncher/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                string json = JsonSerializer.Serialize(new
                {
                    tag_name = "v2.4.1",
                    html_url = "https://github.com/JAlquezar/ScarlettLauncher/releases/tag/v2.4.1",
                    assets = new[]
                    {
                        new { name = "ScarlettLauncher-v2.4.1-win-x64.zip", browser_download_url = "https://dl.test/launcher.zip", size = launcherZip.LongLength, digest = $"sha256:{launcherSha}" }
                    }
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }

            if (url.Contains("/repos/JAlquezar/ScarlettServer/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                string json = JsonSerializer.Serialize(new
                {
                    tag_name = "v2.5.0",
                    html_url = "https://github.com/JAlquezar/ScarlettServer/releases/tag/v2.5.0",
                    assets = new[]
                    {
                        new { name = "ScarlettServer-v2.5.0-win-x64.zip", browser_download_url = "https://dl.test/server.zip", size = serverZip.LongLength, digest = $"sha256:{serverSha}" }
                    }
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }

            if (url == "https://dl.test/launcher.zip")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(launcherZip) });

            if (url == "https://dl.test/server.zip")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(serverZip) });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task ExecuteAsync_InstallsBothApps_ImportsPort_AndPreservesExistingConfigKeys()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"scarlett-setup-orch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var probe = new FakePlatformProbe(tempRoot);
            Directory.CreateDirectory(probe.DefaultLauncherConfigDir);
            await File.WriteAllTextAsync(
                Path.Combine(probe.DefaultLauncherConfigDir, "config.json"),
                """{"CoopNickname":"JorgeTester","AccentHex":"#123456"}""");

            string oldPort = Path.Combine(tempRoot, "old-vodka");
            Directory.CreateDirectory(Path.Combine(oldPort, "cache", "shaders"));
            await File.WriteAllTextAsync(Path.Combine(oldPort, "vodka.exe"), "vodka-bin");
            await File.WriteAllTextAsync(Path.Combine(oldPort, "cache", "shaders", "cached.cso"), "shader-ok");

            IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
            PortInspection insp = await ExistingPortScanner.InspectFolderAsync(oldPort, catalog);
            PortCatalogEntry targetPort = catalog.First(c => c.Id == "vodka-nvidia");

            byte[] launcherZip = BuildZip("ScarlettLauncher.exe", "launcher-exe");
            byte[] serverZip = BuildZip("ScarlettServer.exe", "server-exe");
            string launcherSha = Convert.ToHexString(SHA256.HashData(launcherZip)).ToLowerInvariant();
            string serverSha = Convert.ToHexString(SHA256.HashData(serverZip)).ToLowerInvariant();

            var client = new GitHubReleaseClient(new HttpClient(new FakeReleaseHandler(launcherZip, launcherSha, serverZip, serverSha)));
            var orchestrator = new SetupOrchestrator(probe, client);

            var plan = new SetupPlan
            {
                InstallLauncher = true,
                InstallServer = true,
                InstallRootDir = probe.DefaultInstallRoot,
                LauncherConfigDir = probe.DefaultLauncherConfigDir,
                PortsDir = probe.DefaultPortsDir,
                Language = "es",
                CreateDesktopShortcuts = true,
                CreateStartMenuShortcuts = false,
                PortMode = PortActionMode.ImportExisting,
                SelectedPort = targetPort,
                ImportPlan = new PortImportPlan(insp, targetPort, true, false, true, false, false, false),
                Preset = new VramPresetRecommendation("series-x", "3500", 60, "max", "nvidia"),
                ServerName = "Sala de Prueba",
                ServerVisibility = "public",
                ServerMaxPlayers = 24,
            };

            SetupResult result = await orchestrator.ExecuteAsync(plan, probe.DetectHardware());

            Assert.True(result.Success, result.ErrorMessage);
            Assert.True(File.Exists(result.LauncherExePath));
            Assert.True(File.Exists(result.ServerExePath));
            Assert.True(File.Exists(Path.Combine(result.InstalledPortDir!, "cache", "shaders", "cached.cso")));
            Assert.Equal(2, probe.CreatedShortcuts.Count);

            using JsonDocument launcherCfg = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(probe.DefaultLauncherConfigDir, "config.json")));
            Assert.Equal("JorgeTester", launcherCfg.RootElement.GetProperty("CoopNickname").GetString());
            Assert.Equal("#123456", launcherCfg.RootElement.GetProperty("AccentHex").GetString());
            Assert.Equal("vodka-nvidia", launcherCfg.RootElement.GetProperty("ActiveRunnerId").GetString());
            Assert.Equal(60, launcherCfg.RootElement.GetProperty("FrameRate").GetInt32());

            using JsonDocument serverCfg = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(result.ServerExePath!)!, "server-config.json")));
            Assert.Equal("Sala de Prueba", serverCfg.RootElement.GetProperty("ServerName").GetString());
            Assert.Equal("public", serverCfg.RootElement.GetProperty("Visibility").GetString());
            Assert.Equal(24, serverCfg.RootElement.GetProperty("MaxPlayers").GetInt32());
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Who had the old VODKA without its program gets its successor with the saves in place, and a port that cannot be
    /// had does not take the rest of the installation with it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_InstallsTheSuccessorOfVodka_OrSaysThatItCouldNot(bool online)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"scarlett-setup-heir-{Guid.NewGuid():N}");
        try
        {
            var probe = new FakePlatformProbe(tempRoot);
            string old = Path.Combine(tempRoot, "old-vodka"), save = Path.Combine("data", "7952987A", "saves", "SGTA60000");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(old, save))!);
            File.WriteAllText(Path.Combine(old, save), "my save");
            IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
            PortInspection found = await ExistingPortScanner.InspectFolderAsync(old, catalog);

            byte[] launcher = BuildZip("ScarlettLauncher.exe", "launcher-exe"), port = FakeSites.Zip(("vodka-continued.exe", "MZ"));
            string sha = Convert.ToHexString(SHA256.HashData(launcher)).ToLowerInvariant();
            var sites = new FakeSites();
            if (online)
                sites.Text("https://git.gtahub.st/api/v1/repos/ClemEsBot1/vodka-continued/releases?limit=30",
                    FakeSites.Releases("vodka-continued-1.1.5", "vodka-continued-win64.zip", "https://git.gtahub.st/vc.zip", port)).Bytes("https://git.gtahub.st/vc.zip", port);
            var orchestrator = new SetupOrchestrator(probe,
                new GitHubReleaseClient(new HttpClient(new FakeReleaseHandler(launcher, sha, [], ""))), new PortInstaller(sites.Client(), TimeSpan.Zero));

            SetupResult result = await orchestrator.ExecuteAsync(new SetupPlan
            {
                InstallRootDir = probe.DefaultInstallRoot, LauncherConfigDir = probe.DefaultLauncherConfigDir, PortsDir = probe.DefaultPortsDir,
                PortMode = PortActionMode.ImportExisting,
                ImportPlan = ExistingPortScanner.PlanImport(found, catalog, catalog.First(p => p.Id == "suspect"), move: false),
            }, probe.DetectHardware());

            string folder = Path.Combine(probe.DefaultPortsDir, "VodkaContinued");
            Assert.True(result.Success, result.ErrorMessage);
            Assert.True(File.Exists(result.LauncherExePath));
            Assert.Equal("my save", File.ReadAllText(Path.Combine(folder, save)));
            Assert.Equal(online, result.PortProblem is null);
            Assert.Equal(online, File.Exists(Path.Combine(folder, "vodka-continued.exe")));
            Assert.Equal(online, File.Exists(Path.Combine(folder, "installed-runner.json")));
            using JsonDocument config = JsonDocument.Parse(File.ReadAllText(Path.Combine(probe.DefaultLauncherConfigDir, "config.json")));
            Assert.Equal("vodka-continued", config.RootElement.GetProperty("ActiveRunnerId").GetString());
            if (!online) Assert.Contains("VODKA Continued", result.PortProblem);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static byte[] BuildZip(string entryName, string content)
    {
        using var ms = new MemoryStream();
        using (var arc = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry e = arc.CreateEntry(entryName);
            using var w = new StreamWriter(e.Open(), Encoding.UTF8);
            w.Write(content);
        }
        return ms.ToArray();
    }
}
