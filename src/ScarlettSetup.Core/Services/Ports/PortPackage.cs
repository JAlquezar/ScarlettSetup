using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services.Ports;

/// <summary>What is done with the file of a port once it is on disk.</summary>
public static class PortPackage
{
    /// <summary>Checks the file against what its developer published. False when they publish no SHA-256 and only the size could be checked.</summary>
    public static async Task<bool> VerifyAsync(ReleaseAssetInfo asset, string file, Func<Task<string?>> publishedSha, CancellationToken ct)
    {
        long size = new FileInfo(file).Length;
        if (asset.Size > 0 && size != asset.Size)
            throw new InvalidDataException(SetupLocalization.F("port.err_damaged_fmt", asset.Name));
        string? expected = await publishedSha();
        if (expected is null) return false;
        await using FileStream stream = File.OpenRead(file);
        string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(SetupLocalization.F("port.err_damaged_fmt", asset.Name));
        return true;
    }

    /// <summary>The SHA-256 of a file in the text of a <c>.sha256</c> or a <c>SHA256SUMS</c>.</summary>
    public static string? FindSha(string text, string fileName, bool onlyOne)
    {
        if (onlyOne) return Regex.Match(text, @"\b[0-9a-fA-F]{64}\b") is { Success: true } one ? one.Value : null;
        return text.Split('\n')
            .Select(line => Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$"))
            .Where(m => m.Success && m.Groups[2].Value.Trim().Split('/', '\\')[^1].Equals(fileName, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Groups[1].Value)
            .FirstOrDefault();
    }

    /// <summary>Puts a port that is a single program where its profile says.</summary>
    public static void PlaceProgram(PortCatalogEntry port, string file, string assetName, string folder)
    {
        if (!IsWindowsProgram(file)) throw new InvalidDataException(SetupLocalization.F("port.err_damaged_fmt", assetName));
        string relative = port.Program.Length > 0 ? port.Program : Path.GetFileName(assetName);
        string target = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, overwrite: true);
    }

    public static bool IsWindowsProgram(string file)
    {
        using FileStream stream = File.OpenRead(file);
        return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
    }

    /// <summary>Unpacks without the folder that wraps everything, when there is one and it is not part of the port.</summary>
    public static void Extract(string zipPath, string folder, string program, CancellationToken ct)
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        // Some packages are made with "\" between folders, which .NET takes as part of the name.
        var entries = archive.Entries.Select(e => (Entry: e, Name: e.FullName.Replace('\\', '/'))).ToList();
        bool inPlace = entries.Any(e => e.Name.Equals(program.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        string wrapper = inPlace ? "" : Wrapper(entries.Select(e => e.Name));
        foreach ((ZipArchiveEntry entry, string name) in entries)
        {
            ct.ThrowIfCancellationRequested();
            string relative = name[wrapper.Length..];
            if (relative.Length == 0) continue;
            string target = Path.GetFullPath(Path.Combine(root, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Blocked unsafe zip entry path: {entry.FullName}");
            if (relative.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static string Wrapper(IEnumerable<string> names)
    {
        string? top = null;
        foreach (string name in names)
        {
            int slash = name.IndexOf('/');
            if (slash <= 0) return "";
            top ??= name[..(slash + 1)];
            if (!name.StartsWith(top, StringComparison.Ordinal)) return "";
        }
        return top ?? "";
    }

    /// <summary>
    /// Takes the prepared port to its place. What the player already has in the folders the port keeps (saves,
    /// mods, shaders) stays as it is.
    /// </summary>
    public static void MoveInto(string prepared, string target, IReadOnlyList<string> keep)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(prepared, "*", SearchOption.AllDirectories).ToList())
        {
            string relative = Path.GetRelativePath(prepared, file);
            string destination = Path.Combine(target, relative);
            bool kept = keep.Any(dir => dir.Length > 0 && relative.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (kept && File.Exists(destination)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(file, destination, overwrite: true);
        }
    }

    /// <summary>
    /// VODKA and its relatives leave out the libraries of Microsoft, NVIDIA and AMD, and bring a script that fetches
    /// them from their makers and checks them. It is the same one the launcher runs.
    /// </summary>
    public static async Task RunLibraryScriptAsync(string folder, IProgress<string>? log, CancellationToken ct)
    {
        string script = Path.Combine(folder, "scripts", "get-runtimes.ps1");
        if (!OperatingSystem.IsWindows() || !File.Exists(script)) return;
        string[] expected = ["D3D12/D3D12Core.dll", "SDL3.dll", "dlss/nvngx_dlss.dll", "streamline/sl.interposer.dll",
            "mfg/MFGUnlocker.dll", "fsr/amd_fidelityfx_loader_dx12.dll"];
        if (expected.All(f => File.Exists(Path.Combine(folder, f)))) return;

        var start = new ProcessStartInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Destination", folder })
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log?.Report($"[libraries] {e.Data}"); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log?.Report($"[libraries] {e.Data}"); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        if (process.ExitCode != 0) throw new InvalidDataException(SetupLocalization.T("port.err_libraries"));
    }
}
