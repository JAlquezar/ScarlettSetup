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
                if (_currentInspection is not null)
                    await InspectSelectedImportAsync(_currentInspection.SourceFolder);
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
            IReadOnlyList<PortCatalogEntry> ordered = _recommendation?.RankedPorts ?? PortCatalogService.Installable(_catalog);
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
        UpdatePortAbout();
    }

    private void OnAvailablePortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressUiEvents) UpdatePortAbout();
    }

    private void UpdatePortAbout()
    {
        PortCatalogEntry? port = (CmbAvailablePorts.SelectedItem as ComboBoxItem)?.Tag as PortCatalogEntry;
        string key = $"portdesc.{port?.Id}";
        string about = SetupLocalization.T(key);
        TxtPortAbout.Text = port is null ? "" : about == key ? port.Description : about;
    }

    /// <summary>Shown before installing and used when installing: what the player reads is what happens.</summary>
    private PortImportPlan? PlanCurrentImport(bool move) => _currentInspection is null || _recommendation is null
        ? null
        : ExistingPortScanner.PlanImport(_currentInspection, _catalog, _recommendation.RecommendedPort, move);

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

        if (PlanCurrentImport(move: false) is { IncludeBinaries: false } plan)
            TxtImportInspectionSummary.Text += Environment.NewLine + SetupLocalization.F(
                plan.IncludeCache ? "ports.import_new_engine_cache_fmt" : "ports.import_new_engine_fmt", plan.TargetPort.Name);
    }

    private void UpdateGameDetectHint()
    {
        string dir = TxtGameDir.Text.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "game_scarlett_master.exe")))
            TxtGameDetectHint.Text = SetupLocalization.F("paths.game_found_fmt", dir);
        else
            TxtGameDetectHint.Text = SetupLocalization.T("paths.game_not_found");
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
}
