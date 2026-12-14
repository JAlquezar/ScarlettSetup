using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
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
