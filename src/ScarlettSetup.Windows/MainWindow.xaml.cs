using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using ScarlettSetup.Windows.Platform;

namespace ScarlettSetup.Windows;

public partial class MainWindow : Window
{
    private enum WizardPage
    {
        Welcome = 0,
        Components = 1,
        Paths = 2,
        Ports = 3,
        Server = 4,
        Progress = 5,
        Done = 6,
    }

    private readonly WindowsPlatformProbe _probe = new();
    private readonly GitHubReleaseClient _releases = new();
    private HardwareProfile _hardware = null!;
    private IReadOnlyList<PortCatalogEntry> _catalog = Array.Empty<PortCatalogEntry>();
    private HardwarePortRecommendation? _recommendation;
    private IReadOnlyList<DetectedPortSource> _detectedSources = Array.Empty<DetectedPortSource>();
    private PortInspection? _currentInspection;
    private SetupResult? _lastResult;

    private WizardPage _currentPage = WizardPage.Welcome;
    private bool _suppressUiEvents;
    private bool _isInstalling;
    private CancellationTokenSource? _installCts;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoadedAsync;
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        _hardware = _probe.DetectHardware();
        _catalog = PortCatalogService.LoadBuiltInCatalog();
        _recommendation = HardwareRecommendationEngine.RecommendPort(_hardware, _catalog);

        TxtInstallRoot.Text = _probe.DefaultInstallRoot;
        IReadOnlyList<string> detectedGames = _probe.AutoDetectGameDirectories();
        if (detectedGames.Count > 0)
            TxtGameDir.Text = detectedGames[0];

        PopulatePortCombos();
        RefreshDetectedPortsList();
        ApplyLocalization();
        ShowPage(WizardPage.Welcome);

        try
        {
            IReadOnlyList<PortCatalogEntry> remote = await PortCatalogService.LoadWithRemoteAsync();
            if (remote.Count > 0)
            {
                _catalog = remote;
                _recommendation = HardwareRecommendationEngine.RecommendPort(_hardware, _catalog);
                PopulatePortCombos();
                ApplyLocalization();
            }
        }
        catch { /* offline fallback already loaded */ }
    }

    private void OnToggleLanguage(object sender, RoutedEventArgs e)
    {
        SetupLocalization.SetLanguage(SetupLocalization.CurrentCode == "es" ? "en" : "es");
        ApplyLocalization();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (_isInstalling)
            _installCts?.Cancel();
        Close();
    }

    private void PopulatePortCombos()
    {
        _suppressUiEvents = true;
        try
        {
            CmbAvailablePorts.Items.Clear();
            IReadOnlyList<PortCatalogEntry> ordered = _recommendation?.RankedPorts ?? _catalog;
            foreach (PortCatalogEntry entry in ordered)
            {
                string label = _recommendation?.RecommendedPort.Id == entry.Id
                    ? $"★ {entry.Name} ({entry.GpuTag})"
                    : $"{entry.Name} ({entry.GpuTag})";
                CmbAvailablePorts.Items.Add(new ComboBoxItem { Content = label, Tag = entry });
            }
            if (CmbAvailablePorts.Items.Count > 0)
                CmbAvailablePorts.SelectedIndex = 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RefreshDetectedPortsList()
    {
        _detectedSources = ExistingPortScanner.DiscoverKnownSources(_probe, TxtGameDir.Text.Trim());
        _suppressUiEvents = true;
        try
        {
            CmbDetectedPorts.Items.Clear();
            foreach (DetectedPortSource src in _detectedSources)
                CmbDetectedPorts.Items.Add(new ComboBoxItem { Content = $"{src.Label} — {src.FolderPath}", Tag = src });

            if (_detectedSources.Count > 0)
            {
                CmbDetectedPorts.SelectedIndex = 0;
                TxtImportFolder.Text = _detectedSources[0].FolderPath;
                BannerImportDetected.Visibility = Visibility.Visible;
                RadPortImport.IsChecked = true;
                _ = InspectSelectedImportAsync(_detectedSources[0].FolderPath);
            }
            else
            {
                BannerImportDetected.Visibility = Visibility.Collapsed;
                RadPortInstall.IsChecked = true;
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
        UpdatePortSubPanels();
    }

    private void OnPortModeChanged(object sender, RoutedEventArgs e) => UpdatePortSubPanels();

    private void UpdatePortSubPanels()
    {
        if (PanelImportDetails is null || PanelInstallPortPicker is null)
            return;
        PanelImportDetails.Visibility = RadPortImport.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelInstallPortPicker.Visibility = RadPortInstall.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDetectedPortSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (CmbDetectedPorts.SelectedItem is ComboBoxItem { Tag: DetectedPortSource src })
        {
            TxtImportFolder.Text = src.FolderPath;
            _ = InspectSelectedImportAsync(src.FolderPath);
        }
    }

    private void OnBrowseInstallRoot(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = SetupLocalization.T("paths.install_root") };
        if (dlg.ShowDialog(this) == true)
            TxtInstallRoot.Text = dlg.FolderName;
    }

    private void OnBrowseGameDir(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = SetupLocalization.T("paths.game_dir") };
        if (dlg.ShowDialog(this) == true)
        {
            TxtGameDir.Text = dlg.FolderName;
            UpdateGameDetectHint();
            RefreshDetectedPortsList();
        }
    }

    private void OnAutoDetectGameDir(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> found = _probe.AutoDetectGameDirectories();
        if (found.Count > 0)
        {
            TxtGameDir.Text = found[0];
            RefreshDetectedPortsList();
        }
        UpdateGameDetectHint();
    }

    private void OnBrowseImportFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = SetupLocalization.T("ports.opt_import_title") };
        if (dlg.ShowDialog(this) == true)
        {
            TxtImportFolder.Text = dlg.FolderName;
            _ = InspectSelectedImportAsync(dlg.FolderName);
        }
    }

    private void OnInspectImportFolder(object sender, RoutedEventArgs e)
    {
        string folder = TxtImportFolder.Text.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(folder))
            _ = InspectSelectedImportAsync(folder);
    }

    private async Task InspectSelectedImportAsync(string folder)
    {
        try
        {
            _currentInspection = await ExistingPortScanner.InspectFolderAsync(folder, _catalog);
            UpdateInspectionSummary();
        }
        catch (Exception ex)
        {
            _currentInspection = null;
            TxtImportInspectionSummary.Text = ex.Message;
        }
    }

    private void UpdateInspectionSummary()
    {
        if (_currentInspection is null)
        {
            TxtImportInspectionSummary.Text = SetupLocalization.T("ports.inspect_none");
            return;
        }

        double mb = _currentInspection.CacheBytes / 1048576.0;
        string cacheStr = mb >= 1024.0 ? $"{mb / 1024.0:F2} GB" : $"{mb:F1} MB";
        string saves = SetupLocalization.T(_currentInspection.HasSaves ? "common.yes" : "common.no");

        TxtImportInspectionSummary.Text = SetupLocalization.F(
            "ports.inspect_summary_fmt",
            _currentInspection.DetectedKindLabel,
            _currentInspection.ShaderFileCount,
            _currentInspection.PipelineFileCount,
            cacheStr,
            saves,
            _currentInspection.ModCount);
    }

    private void UpdateGameDetectHint()
    {
        string dir = TxtGameDir.Text.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "game_scarlett_master.exe")))
            TxtGameDetectHint.Text = SetupLocalization.F("paths.game_found_fmt", dir);
        else
            TxtGameDetectHint.Text = SetupLocalization.T("paths.game_not_found");
    }

    private void ApplyLocalization()
    {
        Title = SetupLocalization.T("app.title");
        TxtLangToggle.Text = SetupLocalization.CurrentCode == "es" ? "ES · Switch EN" : "EN · Cambiar ES";

        TxtWelcomeTitle.Text = SetupLocalization.T("welcome.title");
        TxtWelcomeDesc.Text = SetupLocalization.T("welcome.desc");
        TxtHwHdr.Text = SetupLocalization.T("welcome.hw_hdr");
        if (_hardware is not null)
        {
            TxtHwGpu.Text = _hardware.VramGb > 0
                ? SetupLocalization.F("welcome.hw_gpu_fmt", _hardware.GpuName, _hardware.VramGb)
                : SetupLocalization.T("welcome.hw_gpu_unknown");
            TxtHwRamCpu.Text = SetupLocalization.F("welcome.hw_ram_cpu_fmt", _hardware.RamGb, _hardware.CpuThreads);
            TxtHwOs.Text = SetupLocalization.F("welcome.hw_os_fmt", _hardware.OsDescription);
        }
        TxtPortableNote.Text = SetupLocalization.T("welcome.portable_note");

        TxtCompTitle.Text = SetupLocalization.T("comp.title");
        TxtCompDesc.Text = SetupLocalization.T("comp.desc");
        TxtOptLauncherTitle.Text = SetupLocalization.T("comp.launcher_title");
        TxtOptLauncherDesc.Text = SetupLocalization.T("comp.launcher_desc");
        TxtOptServerTitle.Text = SetupLocalization.T("comp.server_title");
        TxtOptServerDesc.Text = SetupLocalization.T("comp.server_desc");
        TxtOptBothTitle.Text = SetupLocalization.T("comp.both_title");
        TxtOptBothDesc.Text = SetupLocalization.T("comp.both_desc");

        TxtPathsTitle.Text = SetupLocalization.T("paths.title");
        TxtPathsDesc.Text = SetupLocalization.T("paths.desc");
        TxtInstallRootLabel.Text = SetupLocalization.T("paths.install_root");
        BtnBrowseInstallRoot.Content = SetupLocalization.T("paths.browse");
        TxtGameDirLabel.Text = SetupLocalization.T("paths.game_dir");
        BtnAutoDetectGame.Content = SetupLocalization.T("paths.game_autodetect");
        BtnBrowseGameDir.Content = SetupLocalization.T("paths.browse");
        TxtShortcutsHdr.Text = SetupLocalization.T("paths.shortcuts");
        ChkDesktopShortcut.Content = SetupLocalization.T("paths.shortcut_desktop");
        ChkStartMenuShortcut.Content = SetupLocalization.T("paths.shortcut_start");
        UpdateGameDetectHint();

        TxtPortsTitle.Text = SetupLocalization.T("ports.title");
        TxtPortsDesc.Text = SetupLocalization.T("ports.desc");
        TxtRecHdr.Text = SetupLocalization.T("ports.rec_hdr");
        if (_recommendation is not null)
            TxtRecReason.Text = SetupLocalization.CurrentCode == "es" ? _recommendation.ReasonEs : _recommendation.ReasonEn;
        TxtImportDetectedBanner.Text = SetupLocalization.F("ports.import_found_banner_fmt", _detectedSources.Count);
        TxtPortImportTitle.Text = SetupLocalization.T("ports.opt_import_title");
        TxtPortImportDesc.Text = SetupLocalization.T("ports.opt_import_desc");
        BtnBrowseImport.Content = SetupLocalization.T("paths.browse");
        BtnAnalyzeImport.Content = SetupLocalization.T("ports.analyze_btn");
        RadImportCopy.Content = SetupLocalization.T("ports.copy_radio");
        RadImportMove.Content = SetupLocalization.T("ports.move_radio");
        TxtPortInstallTitle.Text = SetupLocalization.T("ports.opt_install_title");
        TxtPortInstallDesc.Text = SetupLocalization.T("ports.opt_install_desc");
        TxtChoosePortLabel.Text = SetupLocalization.T("ports.choose_port");
        TxtPortSkipTitle.Text = SetupLocalization.T("ports.opt_skip_title");
        TxtPortSkipDesc.Text = SetupLocalization.T("ports.opt_skip_desc");
        UpdateInspectionSummary();

        TxtSrvTitle.Text = SetupLocalization.T("srv.title");
        TxtSrvDesc.Text = SetupLocalization.T("srv.desc");
        TxtSrvNameLabel.Text = SetupLocalization.T("srv.name");
        TxtSrvVisLabel.Text = SetupLocalization.T("srv.visibility");
        ItemSrvPrivate.Content = SetupLocalization.T("srv.vis_private");
        ItemSrvPublic.Content = SetupLocalization.T("srv.vis_public");
        TxtSrvMaxPlayersLabel.Text = SetupLocalization.T("srv.max_players");
        TxtSrvHttpPortLabel.Text = SetupLocalization.T("srv.http_port");
        TxtSrvUdpPortLabel.Text = SetupLocalization.T("srv.udp_port");

        TxtProgTitle.Text = SetupLocalization.T("prog.title");
        TxtProgDesc.Text = SetupLocalization.T("prog.desc");
        ExpTechLog.Header = SetupLocalization.T("prog.show_log");

        BtnLaunchLauncher.Content = SetupLocalization.T("done.launch_launcher");
        BtnLaunchServer.Content = SetupLocalization.T("done.launch_server");
        BtnOpenInstallDir.Content = SetupLocalization.T("done.open_folder");
        BtnRetrySetup.Content = SetupLocalization.T("done.retry");
        TxtWarningsHdr.Text = SetupLocalization.T("done.warnings_hdr");

        UpdateNavButtons();
    }

    private bool IncludeLauncher => RadInstallLauncher.IsChecked == true || RadInstallBoth.IsChecked == true;
    private bool IncludeServer => RadInstallServer.IsChecked == true || RadInstallBoth.IsChecked == true;

    private List<WizardPage> ActivePages()
    {
        var pages = new List<WizardPage> { WizardPage.Welcome, WizardPage.Components, WizardPage.Paths };
        if (IncludeLauncher) pages.Add(WizardPage.Ports);
        if (IncludeServer) pages.Add(WizardPage.Server);
        pages.Add(WizardPage.Progress);
        pages.Add(WizardPage.Done);
        return pages;
    }

    private void ShowPage(WizardPage page)
    {
        _currentPage = page;
        PageWelcome.Visibility = page == WizardPage.Welcome ? Visibility.Visible : Visibility.Collapsed;
        PageComponents.Visibility = page == WizardPage.Components ? Visibility.Visible : Visibility.Collapsed;
        PagePaths.Visibility = page == WizardPage.Paths ? Visibility.Visible : Visibility.Collapsed;
        PagePorts.Visibility = page == WizardPage.Ports ? Visibility.Visible : Visibility.Collapsed;
        PageServer.Visibility = page == WizardPage.Server ? Visibility.Visible : Visibility.Collapsed;
        PageProgress.Visibility = page == WizardPage.Progress ? Visibility.Visible : Visibility.Collapsed;
        PageDone.Visibility = page == WizardPage.Done ? Visibility.Visible : Visibility.Collapsed;

        CardGameDir.Visibility = IncludeLauncher ? Visibility.Visible : Visibility.Collapsed;

        UpdateNavButtons();
    }

    private void UpdateNavButtons()
    {
        List<WizardPage> flow = ActivePages();
        int idx = flow.IndexOf(_currentPage);
        if (idx < 0) idx = 0;

        string stepKey = _currentPage switch
        {
            WizardPage.Welcome => "step.welcome",
            WizardPage.Components => "step.components",
            WizardPage.Paths => "step.paths",
            WizardPage.Ports => "step.ports",
            WizardPage.Server => "step.server",
            WizardPage.Progress => "step.progress",
            _ => "step.done",
        };
        TxtStepBreadcrumb.Text = SetupLocalization.T(stepKey);
        TxtStepCounter.Text = $"{idx + 1} / {flow.Count}";

        BtnBack.Visibility = _currentPage is WizardPage.Welcome or WizardPage.Progress or WizardPage.Done
            ? Visibility.Hidden
            : Visibility.Visible;
        BtnBack.Content = SetupLocalization.T("nav.back");

        bool isPreInstallPage = (idx + 1 < flow.Count && flow[idx + 1] == WizardPage.Progress);
        if (_currentPage == WizardPage.Progress)
        {
            BtnNext.Visibility = Visibility.Collapsed;
        }
        else if (_currentPage == WizardPage.Done)
        {
            BtnNext.Visibility = Visibility.Visible;
            BtnNext.Content = SetupLocalization.T("nav.finish");
        }
        else
        {
            BtnNext.Visibility = Visibility.Visible;
            BtnNext.Content = SetupLocalization.T(isPreInstallPage ? "nav.install" : "nav.next");
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        List<WizardPage> flow = ActivePages();
        int idx = flow.IndexOf(_currentPage);
        if (idx > 0)
            ShowPage(flow[idx - 1]);
    }

    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_currentPage == WizardPage.Done)
        {
            Close();
            return;
        }

        List<WizardPage> flow = ActivePages();
        int idx = flow.IndexOf(_currentPage);
        if (idx < 0 || idx + 1 >= flow.Count)
            return;

        WizardPage next = flow[idx + 1];
        ShowPage(next);
        if (next == WizardPage.Progress)
            await RunInstallationAsync();
    }

    private async Task RunInstallationAsync()
    {
        if (_isInstalling)
            return;

        _isInstalling = true;
        _installCts?.Cancel();
        _installCts?.Dispose();
        _installCts = new CancellationTokenSource();

        TxtInstallLog.Clear();
        BarSetupProgress.Value = 0;

        SetupPlan plan = BuildSetupPlan();
        var orchestrator = new SetupOrchestrator(_probe, _releases);

        var prog = new Progress<SetupStepProgress>(p =>
        {
            TxtCurrentStep.Text = p.Message;
            BarSetupProgress.Value = Math.Clamp(p.Fraction, 0.0, 1.0);
        });
        var log = new Progress<string>(line =>
        {
            TxtInstallLog.AppendText(line + Environment.NewLine);
            TxtInstallLog.ScrollToEnd();
        });

        _lastResult = await orchestrator.ExecuteAsync(plan, _hardware, prog, log, _installCts.Token);
        _isInstalling = false;

        ShowResultPage(_lastResult);
    }

    private SetupPlan BuildSetupPlan()
    {
        string installRoot = string.IsNullOrWhiteSpace(TxtInstallRoot.Text)
            ? _probe.DefaultInstallRoot
            : TxtInstallRoot.Text.Trim().Trim('"');

        PortCatalogEntry? chosenPort = (CmbAvailablePorts.SelectedItem as ComboBoxItem)?.Tag as PortCatalogEntry
            ?? _recommendation?.RecommendedPort;

        PortActionMode mode = PortActionMode.SkipForLater;
        PortImportPlan? importPlan = null;

        if (IncludeLauncher)
        {
            if (RadPortImport.IsChecked == true && _currentInspection is not null)
            {
                mode = PortActionMode.ImportExisting;
                PortCatalogEntry target = _catalog.FirstOrDefault(c =>
                    c.Id.Equals(_currentInspection.SuggestedTargetPortId, StringComparison.OrdinalIgnoreCase))
                    ?? chosenPort
                    ?? _catalog[0];

                importPlan = new PortImportPlan(
                    _currentInspection,
                    target,
                    IncludeBinaries: _currentInspection.HasBinaries,
                    IncludeRuntimes: _currentInspection.HasRuntimes,
                    IncludeCache: _currentInspection.CacheFileCount > 0,
                    IncludeSaves: _currentInspection.HasSaves,
                    IncludeMods: _currentInspection.ModCount > 0,
                    MoveInsteadOfCopy: RadImportMove.IsChecked == true);
            }
            else if (RadPortInstall.IsChecked == true)
            {
                mode = PortActionMode.InstallRecommended;
            }
        }

        _ = int.TryParse(TxtServerMaxPlayers.Text.Trim(), out int maxPlayers);
        _ = int.TryParse(TxtServerHttpPort.Text.Trim(), out int httpPort);
        _ = int.TryParse(TxtServerUdpPort.Text.Trim(), out int udpPort);

        return new SetupPlan
        {
            InstallLauncher = IncludeLauncher,
            InstallServer = IncludeServer,
            InstallRootDir = installRoot,
            LauncherConfigDir = _probe.DefaultLauncherConfigDir,
            PortsDir = _probe.DefaultPortsDir,
            GameDir = TxtGameDir.Text.Trim().Trim('"'),
            Language = SetupLocalization.CurrentCode,
            CreateDesktopShortcuts = ChkDesktopShortcut.IsChecked == true,
            CreateStartMenuShortcuts = ChkStartMenuShortcut.IsChecked == true,
            PortMode = mode,
            SelectedPort = chosenPort,
            ImportPlan = importPlan,
            Preset = _recommendation?.Preset ?? new VramPresetRecommendation("series-x", "default", 60, "max", "nvidia"),
            ServerName = string.IsNullOrWhiteSpace(TxtServerName.Text) ? "Mi Servidor Scarlett" : TxtServerName.Text.Trim(),
            ServerVisibility = (CmbServerVisibility.SelectedItem as ComboBoxItem)?.Tag as string ?? "private",
            ServerMaxPlayers = maxPlayers > 0 ? maxPlayers : 32,
            ServerInfoPort = httpPort >= 1024 ? httpPort : 27020,
            ServerRelayPort = udpPort >= 1024 ? udpPort : 27019,
        };
    }

    private void ShowResultPage(SetupResult result)
    {
        ShowPage(WizardPage.Done);

        if (result.Success)
        {
            TxtDoneTitle.Text = SetupLocalization.T("done.title");
            TxtDoneDesc.Text = SetupLocalization.T("done.desc");
            BtnLaunchLauncher.Visibility = !string.IsNullOrWhiteSpace(result.LauncherExePath) && File.Exists(result.LauncherExePath)
                ? Visibility.Visible
                : Visibility.Collapsed;
            BtnLaunchServer.Visibility = !string.IsNullOrWhiteSpace(result.ServerExePath) && File.Exists(result.ServerExePath)
                ? Visibility.Visible
                : Visibility.Collapsed;
            BtnRetrySetup.Visibility = Visibility.Collapsed;

            if (result.Warnings.Count > 0)
            {
                CardWarnings.Visibility = Visibility.Visible;
                TxtWarningsBody.Text = string.Join(Environment.NewLine + "• ", result.Warnings.Prepend("")).TrimStart();
            }
            else
            {
                CardWarnings.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            TxtDoneTitle.Text = SetupLocalization.T("done.error_title");
            TxtDoneDesc.Text = result.ErrorMessage ?? "Error";
            BtnLaunchLauncher.Visibility = Visibility.Collapsed;
            BtnLaunchServer.Visibility = Visibility.Collapsed;
            BtnRetrySetup.Visibility = Visibility.Visible;
            CardWarnings.Visibility = Visibility.Collapsed;
        }
    }

    private void OnLaunchLauncher(object sender, RoutedEventArgs e)
    {
        if (_lastResult?.LauncherExePath is string exe && File.Exists(exe))
        {
            Process.Start(new ProcessStartInfo(exe, "--tour")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            });
        }
    }

    private void OnLaunchServer(object sender, RoutedEventArgs e)
    {
        if (_lastResult?.ServerExePath is string exe && File.Exists(exe))
        {
            Process.Start(new ProcessStartInfo(exe, "--tour")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            });
        }
    }

    private void OnOpenInstallFolder(object sender, RoutedEventArgs e)
    {
        string dir = TxtInstallRoot.Text.Trim().Trim('"');
        if (Directory.Exists(dir))
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }

    private async void OnRetrySetup(object sender, RoutedEventArgs e)
    {
        ShowPage(WizardPage.Progress);
        await RunInstallationAsync();
    }
}
