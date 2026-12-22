using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using ScarlettSetup.Windows.Platform;

namespace ScarlettSetup.Windows;

public partial class MainWindow
{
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
