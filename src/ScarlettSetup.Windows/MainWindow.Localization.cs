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
    private string _proposedName = "";

    private void FillLanguages()
    {
        foreach ((string code, string name) in SetupLocalization.Languages)
            CmbLanguage.Items.Add(new ComboBoxItem { Content = name, Tag = code, IsSelected = code == SetupLocalization.CurrentCode });
        CmbLanguage.SelectionChanged += (_, _) =>
        {
            if (CmbLanguage.SelectedItem is not ComboBoxItem { Tag: string code }) return;
            SetupLocalization.SetLanguage(code);
            ApplyLocalization();
        };
    }

    private void ApplyLocalization()
    {
        Title = SetupLocalization.T("app.title");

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
            TxtRecReason.Text = _recommendation.Reason;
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
        UpdatePortAbout();
        TxtPortSkipTitle.Text = SetupLocalization.T("ports.opt_skip_title");
        TxtPortSkipDesc.Text = SetupLocalization.T("ports.opt_skip_desc");
        UpdateInspectionSummary();

        TxtSrvTitle.Text = SetupLocalization.T("srv.title");
        TxtSrvDesc.Text = SetupLocalization.T("srv.desc");
        // The name that the wizard proposes follows the language; one that the player wrote stays.
        string proposed = SetupLocalization.T("srv.default_name");
        if (TxtServerName.Text == _proposedName) TxtServerName.Text = proposed;
        _proposedName = proposed;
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
}
