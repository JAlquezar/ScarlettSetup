using System.Text.Json;
using System.Text.Json.Nodes;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services.Ports;

namespace ScarlettSetup.Core.Services;

public sealed partial class SetupOrchestrator
{
    private readonly IPlatformProbe _probe;
    private readonly GitHubReleaseClient _releases;
    private readonly PortInstaller _ports;

    public SetupOrchestrator(IPlatformProbe probe, GitHubReleaseClient? releases = null, PortInstaller? ports = null)
    {
        _probe = probe;
        _releases = releases ?? new GitHubReleaseClient();
        _ports = ports ?? new PortInstaller();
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
        string? portProblem = null;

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
                    ?? throw new InvalidOperationException(SetupLocalization.F("err.no_release_fmt", "Scarlett Launcher"));
                ReleaseAssetInfo asset = GitHubReleaseClient.SelectBestZipAsset(rel.Assets, "win-x64", "ScarlettLauncher")
                    ?? throw new InvalidOperationException(SetupLocalization.F("err.no_package_fmt", "Scarlett Launcher", rel.Tag));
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
                    ?? throw new InvalidOperationException(SetupLocalization.F("err.no_release_fmt", "Scarlett Server"));
                ReleaseAssetInfo asset = GitHubReleaseClient.SelectBestZipAsset(rel.Assets, "win-x64", "ScarlettServer")
                    ?? throw new InvalidOperationException(SetupLocalization.F("err.no_package_fmt", "Scarlett Server", rel.Tag));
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
                (installedPortDir, portProblem) = await SetUpPortAsync(plan, hardware, portsDir, progress, log, ct);
            }

            progress?.Report(new SetupStepProgress("config", 0.3, SetupLocalization.T("prog.step_config")));

            if (plan.InstallLauncher)
                WriteMergedLauncherConfig(launcherCfgDir, portsDir, plan);

            if (plan.InstallServer)
                WriteMergedServerConfig(serverDir, plan);

            CreateConfiguredShortcuts(plan, launcherExe, serverExe, log);

            progress?.Report(new SetupStepProgress("config", 1.0, SetupLocalization.T("prog.step_config")));
            IReadOnlyList<string> warnings = _probe.CheckSystemReadinessWarnings(plan, hardware);

            return new SetupResult(true, launcherExe, serverExe, installedPortDir, warnings, PortProblem: portProblem);
        }
        catch (OperationCanceledException)
        {
            return new SetupResult(false, launcherExe, serverExe, installedPortDir, Array.Empty<string>(), SetupLocalization.T("err.cancelled"));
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
