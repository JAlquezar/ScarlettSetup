using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public sealed partial class SetupOrchestrator
{
    /// <summary>
    /// Imports or installs the port. One that cannot be had today is not a reason to lose the rest of the
    /// installation: it is told at the end, and the launcher can install it, or another, later.
    /// </summary>
    private async Task<(string? Folder, string? Problem)> SetUpPortAsync(
        SetupPlan plan, HardwareProfile hardware, string portsDir, IProgress<SetupStepProgress>? progress, IProgress<string>? log, CancellationToken ct)
    {
        PortImportPlan? import = plan.PortMode == PortActionMode.ImportExisting ? plan.ImportPlan : null;
        PortCatalogEntry? port = plan.PortMode == PortActionMode.ImportExisting ? import?.TargetPort : plan.SelectedPort;
        if (port is null) return (null, null);
        string title = $"{SetupLocalization.T("prog.step_port")} ({port.Name})";
        var bar = new Progress<double>(f => progress?.Report(new SetupStepProgress("port", f, title)));
        string? folder = null;

        if (import is not null)
        {
            plan.SelectedPort = port;
            folder = Path.Combine(portsDir, port.FolderName);
            await ExistingPortScanner.ImportAsync(import, folder, plan.GameDir, bar, log, ct);
            if (import.IncludeBinaries) return (folder, null);
        }

        try
        {
            return (await _ports.InstallAsync(port, portsDir, plan.GameDir, hardware.GpuVendor, bar, log, ct), null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log?.Report($"[setup] {port.Name}: {ex.Message}");
            return (folder, SetupLocalization.F("done.port_failed_fmt", port.Name, ex.Message));
        }
    }
}
