using System.Text.Json;
using System.Text.Json.Nodes;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public sealed class SetupOrchestrator
{
    private readonly IPlatformProbe _probe;
    private readonly GitHubReleaseClient _releases;

    public SetupOrchestrator(IPlatformProbe probe, GitHubReleaseClient? releases = null)
    {
        _probe = probe;
        _releases = releases ?? new GitHubReleaseClient();
    }

    public async Task<SetupResult> ExecuteAsync(
        SetupPlan plan,
        HardwareProfile hardware,
        IProgress<SetupStepProgress>? progress = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        string? launcherExe = null;
        string? serverExe = null;
        string? installedPortDir = null;

        try
        {
            string installRoot = Path.GetFullPath(string.IsNullOrWhiteSpace(plan.InstallRootDir)
                ? _probe.DefaultInstallRoot
                : plan.InstallRootDir);
            Directory.CreateDirectory(installRoot);

            string launcherDir = Path.Combine(installRoot, "Launcher");
            string serverDir = Path.Combine(installRoot, "Server");
            string portsDir = string.IsNullOrWhiteSpace(plan.PortsDir)
                ? (string.IsNullOrWhiteSpace(plan.LauncherConfigDir)
                    ? _probe.DefaultPortsDir
                    : Path.Combine(plan.LauncherConfigDir, "ports"))
                : plan.PortsDir;
            string launcherCfgDir = string.IsNullOrWhiteSpace(plan.LauncherConfigDir)
                ? _probe.DefaultLauncherConfigDir
                : plan.LauncherConfigDir;

            if (plan.InstallLauncher)
            {
                progress?.Report(new SetupStepProgress("launcher", 0.0, SetupLocalization.T("prog.step_launcher")));
                ReleasePackageInfo? rel = await _releases.GetReleaseAsync("JAlquezar", "ScarlettLauncher", ct: ct)
                    ?? throw new InvalidOperationException("No se encontró ninguna release publicada de ScarlettLauncher.");
                ReleaseAssetInfo asset = GitHubReleaseClient.SelectBestZipAsset(rel.Assets, "win-x64", "ScarlettLauncher")
                    ?? throw new InvalidOperationException($"La release {rel.Tag} de ScarlettLauncher no contiene paquete .zip.");
                string? sha = await _releases.ResolveExpectedSha256Async(rel, asset, ct);

                log?.Report($"[setup] Downloading ScarlettLauncher {rel.Tag} ({asset.Name})...");
                var subProg = new Progress<double>(f =>
                    progress?.Report(new SetupStepProgress("launcher", f, $"{SetupLocalization.T("prog.step_launcher")} ({rel.Tag})")));
                await _releases.DownloadAndExtractZipAsync(asset, launcherDir, sha, requireSha256: true, subProg, ct);

                launcherExe = FindExecutable(launcherDir, "ScarlettLauncher.exe");
                log?.Report($"[setup] ScarlettLauncher installed at {launcherDir}");
            }

            if (plan.InstallServer)
            {
                progress?.Report(new SetupStepProgress("server", 0.0, SetupLocalization.T("prog.step_server")));
                ReleasePackageInfo? rel = await _releases.GetReleaseAsync("JAlquezar", "ScarlettServer", ct: ct)
                    ?? throw new InvalidOperationException("No se encontró ninguna release publicada de ScarlettServer.");
                ReleaseAssetInfo asset = GitHubReleaseClient.SelectBestZipAsset(rel.Assets, "win-x64", "ScarlettServer")
                    ?? throw new InvalidOperationException($"La release {rel.Tag} de ScarlettServer no contiene paquete .zip.");
                string? sha = await _releases.ResolveExpectedSha256Async(rel, asset, ct);

                log?.Report($"[setup] Downloading ScarlettServer {rel.Tag} ({asset.Name})...");
                var subProg = new Progress<double>(f =>
                    progress?.Report(new SetupStepProgress("server", f, $"{SetupLocalization.T("prog.step_server")} ({rel.Tag})")));
                await _releases.DownloadAndExtractZipAsync(asset, serverDir, sha, requireSha256: true, subProg, ct);

                serverExe = FindExecutable(serverDir, "ScarlettServer.exe");
                log?.Report($"[setup] ScarlettServer installed at {serverDir}");
            }

            if (plan.InstallLauncher && plan.PortMode != PortActionMode.SkipForLater)
            {
                progress?.Report(new SetupStepProgress("port", 0.0, SetupLocalization.T("prog.step_port")));
                if (plan.PortMode == PortActionMode.ImportExisting && plan.ImportPlan is not null)
                {
                    PortCatalogEntry target = plan.ImportPlan.TargetPort;
                    installedPortDir = Path.Combine(portsDir, string.IsNullOrWhiteSpace(target.Subfolder) ? "Larp" : target.Subfolder);
                    var subProg = new Progress<double>(f =>
                        progress?.Report(new SetupStepProgress("port", f, $"{SetupLocalization.T("prog.step_port")} ({target.Name})")));
                    await ExistingPortScanner.ImportAsync(plan.ImportPlan, installedPortDir, plan.GameDir, subProg, log, ct);
                    plan.SelectedPort = target;
                }
                else if (plan.PortMode == PortActionMode.InstallRecommended && plan.SelectedPort is not null)
                {
                    PortCatalogEntry port = plan.SelectedPort;
                    installedPortDir = Path.Combine(portsDir, string.IsNullOrWhiteSpace(port.Subfolder) ? "Larp" : port.Subfolder);
                    ReleasePackageInfo? rel = await _releases.GetReleaseAsync(
                        port.RepoOwner, port.RepoName, port.TagFilter, port.IncludePrereleases, ct: ct);

                    if (rel is not null)
                    {
                        ReleaseAssetInfo? asset = GitHubReleaseClient.SelectBestZipAsset(
                            rel.Assets, port.FullAssetPattern, port.UpdateAssetPattern);

                        if (asset is not null)
                        {
                            string? sha = await _releases.ResolveExpectedSha256Async(rel, asset, ct);
                            log?.Report($"[setup] Downloading port {port.Name} {rel.Tag} ({asset.Name})...");
                            var subProg = new Progress<double>(f =>
                                progress?.Report(new SetupStepProgress("port", f, $"{SetupLocalization.T("prog.step_port")} ({port.Name} {rel.Tag})")));
                            await _releases.DownloadAndExtractZipAsync(asset, installedPortDir, sha, requireSha256: false, subProg, ct);

                            if (!string.IsNullOrWhiteSpace(plan.GameDir) && Directory.Exists(plan.GameDir))
                                File.WriteAllText(Path.Combine(installedPortDir, "game-dir.txt"), plan.GameDir);

                            var meta = new
                            {
                                Id = port.Id,
                                Tag = rel.Tag,
                                AssetName = asset.Name,
                                InstalledAtUtc = DateTimeOffset.UtcNow,
                            };
                            File.WriteAllText(Path.Combine(installedPortDir, "installed-runner.json"),
                                JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
                        }
                        else
                        {
                            log?.Report($"[setup] warning: no .zip asset found for {port.Name}; user can install inside Launcher.");
                        }
                    }
                    else
                    {
                        log?.Report($"[setup] warning: could not fetch release for {port.Name}; Launcher will fetch it on demand.");
                    }
                }
            }

            progress?.Report(new SetupStepProgress("config", 0.3, SetupLocalization.T("prog.step_config")));

            if (plan.InstallLauncher)
                WriteMergedLauncherConfig(launcherCfgDir, portsDir, plan);

            if (plan.InstallServer)
                WriteMergedServerConfig(serverDir, plan);

            CreateConfiguredShortcuts(plan, launcherExe, serverExe, log);

            progress?.Report(new SetupStepProgress("config", 1.0, SetupLocalization.T("prog.step_config")));
            IReadOnlyList<string> warnings = _probe.CheckSystemReadinessWarnings(plan, hardware);

            return new SetupResult(true, launcherExe, serverExe, installedPortDir, warnings);
        }
        catch (OperationCanceledException)
        {
            return new SetupResult(false, launcherExe, serverExe, installedPortDir, Array.Empty<string>(), "Setup cancelled.");
        }
        catch (Exception ex)
        {
            log?.Report($"[setup] ERROR: {ex.Message}");
            return new SetupResult(false, launcherExe, serverExe, installedPortDir, Array.Empty<string>(), ex.Message);
        }
    }

    public static void WriteMergedLauncherConfig(string configDir, string portsDir, SetupPlan plan)
    {
        Directory.CreateDirectory(configDir);
        string path = Path.Combine(configDir, "config.json");
        JsonObject root = LoadOrCreateJsonObject(path);

        if (!string.IsNullOrWhiteSpace(plan.GameDir))
            root["GameDir"] = plan.GameDir;
        root["RunnerDir"] = portsDir;

        if (plan.SelectedPort is not null && !string.IsNullOrWhiteSpace(plan.SelectedPort.Id))
            root["ActiveRunnerId"] = plan.SelectedPort.Id;

        root["Channel"] = plan.Preset.Channel;
        root["ConsoleMode"] = plan.Preset.ConsoleMode;
        root["StreamBudget"] = plan.Preset.StreamBudget;
        root["FrameRate"] = plan.Preset.FrameRate;
        root["PrecompileCpuProfile"] = plan.Preset.PrecompileCpuProfile;
        root["Language"] = string.IsNullOrWhiteSpace(plan.Language) ? "auto" : plan.Language;
        root["AutoCheckLauncherUpdates"] = true;

        if (!root.ContainsKey("OnboardingTourCompleted"))
            root["OnboardingTourCompleted"] = false;

        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void WriteMergedServerConfig(string serverDir, SetupPlan plan)
    {
        Directory.CreateDirectory(serverDir);
        string path = Path.Combine(serverDir, "server-config.json");
        JsonObject root = LoadOrCreateJsonObject(path);

        if (!string.IsNullOrWhiteSpace(plan.ServerName))
            root["ServerName"] = plan.ServerName.Trim();
        root["Visibility"] = string.Equals(plan.ServerVisibility, "public", StringComparison.OrdinalIgnoreCase)
            ? "public"
            : "private";
        root["MaxPlayers"] = Math.Clamp(plan.ServerMaxPlayers, 1, 256);
        root["InfoPort"] = Math.Clamp(plan.ServerInfoPort, 1024, 65535);
        root["RelayPort"] = Math.Clamp(plan.ServerRelayPort, 1024, 65535);
        root["Language"] = string.IsNullOrWhiteSpace(plan.Language) ? "auto" : plan.Language;
        root["AutoCheckUpdates"] = true;

        if (!root.ContainsKey("OnboardingTourCompleted"))
            root["OnboardingTourCompleted"] = false;

        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private void CreateConfiguredShortcuts(SetupPlan plan, string? launcherExe, string? serverExe, IProgress<string>? log)
    {
        if (plan.CreateDesktopShortcuts)
        {
            if (launcherExe is not null)
                LogShortcut(ShortcutScope.Desktop, "Scarlett Launcher", launcherExe, log);
            if (serverExe is not null)
                LogShortcut(ShortcutScope.Desktop, "Scarlett Server", serverExe, log);
        }

        if (plan.CreateStartMenuShortcuts)
        {
            if (launcherExe is not null)
                LogShortcut(ShortcutScope.StartMenu, "Scarlett Launcher", launcherExe, log);
            if (serverExe is not null)
                LogShortcut(ShortcutScope.StartMenu, "Scarlett Server", serverExe, log);
        }
    }

    private void LogShortcut(ShortcutScope scope, string title, string exePath, IProgress<string>? log)
    {
        bool ok = _probe.TryCreateShortcut(scope, title, exePath, Path.GetDirectoryName(exePath), exePath, title);
        log?.Report(ok ? $"[setup] Shortcut created ({scope}): {title}" : $"[setup] Shortcut skipped ({scope}): {title}");
    }

    private static JsonObject LoadOrCreateJsonObject(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                JsonNode? parsed = JsonNode.Parse(File.ReadAllText(path));
                if (parsed is JsonObject obj)
                    return obj;
            }
        }
        catch { /* fall back to new object */ }
        return new JsonObject();
    }

    private static string? FindExecutable(string dir, string exeName)
    {
        string direct = Path.Combine(dir, exeName);
        if (File.Exists(direct))
            return direct;
        return Directory.EnumerateFiles(dir, exeName, SearchOption.AllDirectories).FirstOrDefault();
    }
}
