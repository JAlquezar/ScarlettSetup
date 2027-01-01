using System.IO.Compression;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services.Ports;

/// <summary>
/// The libraries some ports leave out of their package, fetched from their makers. They are the same versions and
/// addresses the launcher uses in its PC check.
/// </summary>
public static class PortRuntimes
{
    private const string Dlss = "https://github.com/NVIDIA/DLSS/raw/9981c6350dc58c0ce21f024fd65e31e851c31689/lib/Windows_x86_64/rel/";
    private const string Fsr = "https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/raw/7539ae8b6568ad29ed78a753404351daf3b5cca7/Kits/FidelityFX/signedbin/";

    /// <param name="Archive">The package the files are in. Empty when each file has its own address.</param>
    /// <param name="Essential">Without it the port does not start, so it is not left installed.</param>
    private sealed record Library(string Id, string Title, string Folder, string Archive, string[] Files, bool Essential = false, bool NvidiaOnly = false);

    private static readonly Library[] All =
    [
        new("agility", "Direct3D 12 Agility SDK 1.620.2", "D3D12",
            "https://api.nuget.org/v3-flatcontainer/microsoft.direct3d.d3d12/1.620.2/microsoft.direct3d.d3d12.1.620.2.nupkg",
            ["build/native/bin/x64/D3D12Core.dll", "build/native/bin/x64/d3d12SDKLayers.dll"], Essential: true),
        new("sdl3", "SDL 3.4.20", "", "https://github.com/libsdl-org/SDL/releases/download/release-3.4.20/SDL3-3.4.20-win32-x64.zip",
            ["SDL3.dll"], Essential: true),
        new("dlss", "NVIDIA DLSS 310.9.16", "dlss", "", [Dlss + "nvngx_dlss.dll"], NvidiaOnly: true),
        new("dlss-rr", "NVIDIA DLSS Ray Reconstruction 310.9.16", "dlss", "", [Dlss + "nvngx_dlssd.dll"], NvidiaOnly: true),
        new("streamline", "NVIDIA Streamline 2.14.16", "streamline",
            "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip",
            ["bin/x64/sl.interposer.dll", "bin/x64/sl.common.dll", "bin/x64/sl.dlss.dll", "bin/x64/sl.dlss_g.dll",
                "bin/x64/sl.reflex.dll", "bin/x64/sl.pcl.dll", "bin/x64/nvngx_dlssg.dll"], NvidiaOnly: true),
        new("fsr", "AMD FidelityFX FSR", "fsr", "",
            [Fsr + "amd_fidelityfx_loader_dx12.dll", Fsr + "amd_fidelityfx_upscaler_dx12.dll", Fsr + "amd_fidelityfx_framegeneration_dx12.dll"]),
        new("xess", "Intel XeSS 3.0.2", "xess", "https://github.com/intel/xess/releases/download/v3.0.2/XeSS_SDK_3.0.2.zip",
            ["bin/libxess.dll", "bin/libxess_fg.dll", "bin/libxell.dll"]),
    ];

    public static bool IsKnown(string id) => All.Any(l => l.Id == id);

    public static async Task AddMissingAsync(
        PortCatalogEntry port, string folder, GpuVendor gpu, PortDownloader downloader, IProgress<double>? progress, IProgress<string>? log, CancellationToken ct)
    {
        string programDir = Path.GetDirectoryName(port.ExeRelativePath) ?? "";
        string home = programDir.Equals("bin", StringComparison.OrdinalIgnoreCase) ? Path.Combine(folder, programDir) : folder;
        List<Library> missing = [.. All.Where(l => port.Runtimes.Contains(l.Id)
            && (!l.NvidiaOnly || gpu is GpuVendor.Nvidia or GpuVendor.Unknown)
            && !File.Exists(Path.Combine(home, l.Folder, FileName(l.Files[0]))))];
        for (int i = 0; i < missing.Count; i++)
        {
            Library library = missing[i];
            log?.Report($"[setup] {library.Title}...");
            try
            {
                await AddAsync(library, Path.Combine(home, library.Folder), downloader, ct);
            }
            catch (Exception ex) when (!library.Essential && !ct.IsCancellationRequested
                && ex is IOException or HttpRequestException or InvalidDataException or OperationCanceledException)
            {
                log?.Report($"[setup] {library.Title}: {ex.Message}");
            }
            progress?.Report((i + 1.0) / missing.Count);
        }
    }

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static async Task AddAsync(Library library, string folder, PortDownloader downloader, CancellationToken ct)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"scarlett-library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            if (library.Archive.Length > 0)
            {
                string package = Path.Combine(temp, "package");
                await downloader.DownloadAsync(library.Archive, 0, package, null, ct);
                using ZipArchive archive = ZipFile.OpenRead(package);
                foreach (string file in library.Files)
                    archive.Entries.FirstOrDefault(e => $"/{e.FullName.Replace('\\', '/')}".EndsWith($"/{file}", StringComparison.OrdinalIgnoreCase))
                        ?.ExtractToFile(Path.Combine(temp, FileName(file)));
            }
            else
            {
                foreach (string file in library.Files)
                    await downloader.DownloadAsync(file, 0, Path.Combine(temp, FileName(file)), null, ct);
            }

            List<string> ready = [.. library.Files.Select(FileName).Where(name => File.Exists(Path.Combine(temp, name)))];
            if (!ready.Contains(FileName(library.Files[0])) || !ready.All(name => PortPackage.IsWindowsProgram(Path.Combine(temp, name))))
                throw new InvalidDataException(SetupLocalization.F("port.err_damaged_fmt", library.Title));
            Directory.CreateDirectory(folder);
            foreach (string name in ready) File.Move(Path.Combine(temp, name), Path.Combine(folder, name), overwrite: true);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
