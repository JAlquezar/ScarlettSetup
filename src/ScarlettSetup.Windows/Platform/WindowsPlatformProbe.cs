using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;

namespace ScarlettSetup.Windows.Platform;

public sealed class WindowsPlatformProbe : IPlatformProbe
{
    private const uint DxgiAdapterFlagSoftware = 2;

    public SetupPlatformOs CurrentOs => SetupPlatformOs.Windows;

    public string DefaultInstallRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scarlett");

    public string DefaultLauncherConfigDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScarlettLauncher");

    /// <summary>Where the launcher of this PC already keeps its ports, so that going through the wizard again does not lose them.</summary>
    public string DefaultPortsDir =>
        TryReadLauncherConfig("RunnerDir") is { Length: > 0 } saved && Directory.Exists(saved)
            ? saved
            : Path.Combine(DefaultLauncherConfigDir, "ports");

    public string? UserRoamingAppDataDir =>
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public string? UserLocalAppDataDir =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public HardwareProfile DetectHardware()
    {
        (string gpuName, long vramBytes) = DetectPrimaryGpuViaDxgi();
        GpuVendor vendor = ClassifyVendor(gpuName);
        int vramGb = vramBytes > 0 ? Math.Max(1, (int)Math.Round(vramBytes / (1024.0 * 1024.0 * 1024.0))) : 0;

        long ramBytes = ReadTotalPhysicalRamBytes();
        int ramGb = ramBytes > 0 ? Math.Max(1, (int)Math.Round(ramBytes / (1024.0 * 1024.0 * 1024.0))) : 0;

        return new HardwareProfile(
            SetupPlatformOs.Windows,
            $"Windows {Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor} (x64)",
            gpuName,
            vendor,
            vramBytes,
            vramGb,
            ramBytes,
            ramGb,
            Environment.ProcessorCount);
    }

    public IReadOnlyList<string> AutoDetectGameDirectories()
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    return;
                string exe = Path.Combine(dir, "game_scarlett_master.exe");
                if (File.Exists(exe) && seen.Add(Path.GetFullPath(dir)))
                    found.Add(Path.GetFullPath(dir));
            }
            catch { }
        }

        string? saved = TryReadLauncherConfig("GameDir");
        if (!string.IsNullOrWhiteSpace(saved))
            TryAdd(saved);

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;

            string root = drive.RootDirectory.FullName;
            string[] commonNames =
            [
                "GTA 6", "GTA6", "GTAVI", "Grand Theft Auto VI", "Games", "Juegos",
                "GTA6.Xbox.v1.0.2.1-CYBERLEEK", "Scarlett",
            ];

            foreach (string name in commonNames)
            {
                string sub = Path.Combine(root, name);
                TryAdd(sub);
                TryAdd(Path.Combine(sub, "GTA6.Xbox.v1.0.2.1-CYBERLEEK"));
                TryAdd(Path.Combine(sub, "GTA 6"));
            }

            try
            {
                foreach (string topDir in Directory.EnumerateDirectories(root).Take(32))
                {
                    TryAdd(topDir);
                }
            }
            catch { }
        }

        return found;
    }

    public IReadOnlyList<string> CheckSystemReadinessWarnings(SetupPlan plan, HardwareProfile hardware)
    {
        var warnings = new List<string>();
        bool es = SetupLocalization.CurrentCode == "es";

        if (plan.InstallLauncher)
        {
            bool hasVcRedist = CheckVcRedistInstalled();
            if (!hasVcRedist)
            {
                warnings.Add(es
                    ? "Falta Microsoft Visual C++ 2015–2022 Redistributable (x64). Puedes instalarlo con 1 clic desde Ajustes → Revisión de PC en Scarlett Launcher."
                    : "Microsoft Visual C++ 2015–2022 Redistributable (x64) is missing. You can install it with 1 click inside Scarlett Launcher → Settings → PC Check.");
            }

            if (hardware.RamGb > 0 && hardware.RamGb < 16)
            {
                warnings.Add(es
                    ? $"Tu equipo tiene {hardware.RamGb} GB de RAM (se recomiendan 16+ GB y archivo de paginación administrado por Windows para compilar shaders sin errores)."
                    : $"Your PC has {hardware.RamGb} GB RAM (16+ GB and a Windows-managed pagefile are recommended to compile shaders smoothly).");
            }
        }

        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(string.IsNullOrWhiteSpace(plan.InstallRootDir) ? DefaultInstallRoot : plan.InstallRootDir)) ?? "C:\\";
            var drive = new DriveInfo(root);
            double freeGb = drive.AvailableFreeSpace / 1073741824.0;
            if (freeGb < 15.0)
            {
                warnings.Add(es
                    ? $"Queda poco espacio libre en {drive.Name} ({freeGb:F1} GB). Se recomiendan al menos 15 GB libres para cachés de shaders."
                    : $"Low free disk space on {drive.Name} ({freeGb:F1} GB). At least 15 GB free is recommended for shader caches.");
            }
        }
        catch { }

        return warnings;
    }

    public bool TryCreateShortcut(
        ShortcutScope scope,
        string name,
        string targetExePath,
        string? workingDir,
        string? iconPath,
        string? description)
    {
        try
        {
            string folder = scope == ShortcutScope.Desktop
                ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Scarlett");

            Directory.CreateDirectory(folder);
            string lnkPath = Path.Combine(folder, $"{name}.lnk");

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
                return false;

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcut.TargetPath = targetExePath;
            shortcut.WorkingDirectory = workingDir ?? Path.GetDirectoryName(targetExePath) ?? "";
            if (!string.IsNullOrWhiteSpace(iconPath))
                shortcut.IconLocation = $"{iconPath},0";
            if (!string.IsNullOrWhiteSpace(description))
                shortcut.Description = description;
            shortcut.Save();
            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private string? TryReadLauncherConfig(string name)
    {
        try
        {
            string cfg = Path.Combine(DefaultLauncherConfigDir, "config.json");
            if (!File.Exists(cfg))
                return null;
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cfg));
            if (doc.RootElement.TryGetProperty(name, out var el))
                return el.GetString();
        }
        catch { }
        return null;
    }

    private static bool CheckVcRedistInstalled()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
            if (key?.GetValue("Installed") is int v && v == 1)
                return true;
        }
        catch { }
        return false;
    }

    private static GpuVendor ClassifyVendor(string gpuName)
    {
        if (string.IsNullOrWhiteSpace(gpuName))
            return GpuVendor.Unknown;
        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
            || gpuName.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
            || gpuName.Contains("RTX", StringComparison.OrdinalIgnoreCase)
            || gpuName.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Nvidia;
        if (gpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase)
            || gpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Amd;
        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)
            || gpuName.Contains("Arc", StringComparison.OrdinalIgnoreCase))
            return GpuVendor.Intel;
        return GpuVendor.Unknown;
    }

    private static (string Name, long VramBytes) DetectPrimaryGpuViaDxgi()
    {
        string bestName = "";
        long bestVram = -1;

        try
        {
            Guid iidFactory = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref iidFactory, out object? factoryObj) == 0 && factoryObj is IDXGIFactory1 factory)
            {
                try
                {
                    for (uint a = 0; factory.EnumAdapters1(a, out IDXGIAdapter1? adapter) == 0 && adapter is not null; a++)
                    {
                        try
                        {
                            if (adapter.GetDesc1(out DxgiAdapterDesc1 desc) == 0 && (desc.Flags & DxgiAdapterFlagSoftware) == 0)
                            {
                                long vram = (long)(ulong)desc.DedicatedVideoMemory;
                                if (vram > bestVram)
                                {
                                    bestVram = vram;
                                    bestName = (desc.Description ?? "GPU").Trim();
                                }
                            }
                        }
                        finally { Marshal.ReleaseComObject(adapter); }
                    }
                }
                finally { Marshal.ReleaseComObject(factory); }
            }
        }
        catch { }

        return bestVram > 0 ? (bestName, bestVram) : ("GPU", 0);
    }

    private static long ReadTotalPhysicalRamBytes()
    {
        try
        {
            var mem = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref mem))
                return (long)mem.ullTotalPhys;
        }
        catch { }
        return 0;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppFactory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, [MarshalAs(UnmanagedType.IUnknown)] object? unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? parent);
        [PreserveSig] int EnumAdapters(uint adapterIndex, out IntPtr adapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr windowHandle, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr windowHandle);
        [PreserveSig] int CreateSwapChain([MarshalAs(UnmanagedType.IUnknown)] object device, IntPtr desc, out IntPtr swapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        [PreserveSig] int EnumAdapters1(uint adapterIndex, out IDXGIAdapter1? adapter);
        [PreserveSig] bool IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, [MarshalAs(UnmanagedType.IUnknown)] object? unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? parent);
        [PreserveSig] int EnumOutputs(uint outputIndex, out IntPtr output);
        [PreserveSig] int GetDesc(IntPtr desc);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long umdVersion);
        [PreserveSig] int GetDesc1(out DxgiAdapterDesc1 desc);
    }
}
