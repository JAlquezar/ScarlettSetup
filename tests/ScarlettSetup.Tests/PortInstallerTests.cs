using System.Net;
using System.Text;
using System.Text.Json;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using ScarlettSetup.Core.Services.Ports;
using Xunit;

namespace ScarlettSetup.Tests;

[Collection("Language")]
public sealed class PortInstallerTests : IDisposable
{
    private const string Api = "https://git.site.test/api/v1/repos/dev/polka/releases?limit=30";
    private const string MirrorApi = "https://api.github.com/repos/dev/polka/releases?per_page=30";
    private const string File1 = "https://git.site.test/polka.zip";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"scarlett-setup-port-{Guid.NewGuid():N}");

    public PortInstallerTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static PortCatalogEntry Polka() => new()
    {
        Id = "polka", Name = "Polka", Source = "git.site.test/dev/polka", Mirrors = ["dev/polka"], AssetRegex = @"^polka\.(zip|exe)$",
        Subfolder = "Polka", ExeRelativePath = Path.Combine("bin", "polka.exe"), LaunchKind = "larp",
    };

    private Task<string> InstallAsync(FakeSites sites, PortCatalogEntry? port = null, GpuVendor gpu = GpuVendor.Nvidia) =>
        new PortInstaller(sites.Client(), TimeSpan.Zero).InstallAsync(port ?? Polka(), _root, _root, gpu);

    private void AssertNothingLeft() => Assert.Empty(Directory.EnumerateFileSystemEntries(_root));

    [Fact]
    public async Task Installs_WithTheMarksTheLauncherReads_AndKeepsWhatIsThePlayers()
    {
        string mine = Path.Combine(_root, "Polka", "data", "save1");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "my save");
        File.WriteAllText(Path.Combine(_root, "Polka", "old.txt"), "stays");
        byte[] zip = FakeSites.Zip((@"polka-1.2\bin\polka.exe", "MZ new"), ("polka-1.2/data/save1", "from the package"), ("polka-1.2/mods/readme.txt", "hello"));

        string folder = await InstallAsync(new FakeSites().Text(Api, FakeSites.Releases("v1.2", "polka.zip", File1, zip)).CutOnce(File1, zip));

        Assert.Equal(Path.Combine(_root, "Polka"), folder);
        Assert.Equal("MZ new", File.ReadAllText(Path.Combine(folder, "bin", "polka.exe")));
        Assert.Equal("my save", File.ReadAllText(mine));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(folder, "mods", "readme.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "old.txt")));
        Assert.Equal(_root, File.ReadAllText(Path.Combine(folder, "game-dir.txt")));
        using JsonDocument mark = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "installed-runner.json")));
        Assert.Equal("polka", mark.RootElement.GetProperty("Id").GetString());
        Assert.Equal("v1.2", mark.RootElement.GetProperty("Tag").GetString());
        Assert.Equal("polka.zip", mark.RootElement.GetProperty("AssetName").GetString());
        Assert.True(mark.RootElement.TryGetProperty("InstalledAtUtc", out _));
        Assert.Single(Directory.EnumerateDirectories(_root));
    }

    [Fact]
    public async Task UsesTheMirror_WhenTheFirstSiteFails_AndSkipsTestVersions()
    {
        byte[] zip = FakeSites.Zip(("bin/polka.exe", "MZ"));
        var sites = new FakeSites().Fails(Api, HttpStatusCode.BadGateway).Text(MirrorApi, FakeSites.Releases("v1", "polka.zip", File1, zip)).Bytes(File1, zip);
        Assert.True(Directory.Exists(await InstallAsync(sites)));

        sites.Text(Api, FakeSites.Releases("v2-beta", "polka.zip", File1, zip, prerelease: true));
        Assert.Equal("v1", (await new PortInstaller(sites.Client()).FindAsync(Polka(), default)).Release.Tag);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "port.err_limit_fmt")]
    [InlineData(HttpStatusCode.NotFound, "port.err_gone_fmt")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "port.err_offline_fmt")]
    public async Task SaysWhyItCannotBeHad(HttpStatusCode code, string reason)
    {
        var sites = new FakeSites().Fails(Api, code).Fails(MirrorApi, code);
        var error = await Assert.ThrowsAsync<PortUnavailableException>(() => InstallAsync(sites));
        Assert.Equal(SetupLocalization.F(reason, "GitHub"), error.Message);
        AssertNothingLeft();
    }

    [Fact]
    public async Task LeavesNothing_WhenTheFileIsNotTheOnePublished_OrHasNoProgram()
    {
        byte[] zip = FakeSites.Zip(("bin/polka.exe", "MZ"));
        await Assert.ThrowsAsync<InvalidDataException>(() => InstallAsync(
            new FakeSites().Text(Api, FakeSites.Releases("v1", "polka.zip", File1, zip, sha: new string('a', 64))).Bytes(File1, zip)));
        AssertNothingLeft();

        byte[] empty = FakeSites.Zip(("readme.txt", "moved"));
        await Assert.ThrowsAsync<InvalidDataException>(() => InstallAsync(
            new FakeSites().Text(Api, FakeSites.Releases("v1", "polka.zip", File1, empty)).Bytes(File1, empty)));
        AssertNothingLeft();

        byte[] outside = FakeSites.Zip(("bin/polka.exe", "MZ"), ("../../outside.txt", "x"));
        await Assert.ThrowsAsync<InvalidDataException>(() => InstallAsync(
            new FakeSites().Text(Api, FakeSites.Releases("v1", "polka.zip", File1, outside)).Bytes(File1, outside)));
        AssertNothingLeft();
    }

    [Fact]
    public async Task APortThatIsOneProgram_GoesToItsPlace_IfItIsAProgram()
    {
        const string url = "https://git.site.test/polka.exe";
        byte[] program = Encoding.ASCII.GetBytes("MZ program"), page = Encoding.ASCII.GetBytes("<html>error");
        string folder = await InstallAsync(new FakeSites().Text(Api, FakeSites.Releases("v1", "polka.exe", url, program)).Bytes(url, program));
        Assert.Equal(program, File.ReadAllBytes(Path.Combine(folder, "bin", "polka.exe")));

        Directory.Delete(folder, recursive: true);
        await Assert.ThrowsAsync<InvalidDataException>(() => InstallAsync(
            new FakeSites().Text(Api, FakeSites.Releases("v1", "polka.exe", url, page)).Bytes(url, page)));
        AssertNothingLeft();
    }

    [Fact]
    public async Task ChecksTheShaOfASeparateList()
    {
        byte[] zip = FakeSites.Zip(("bin/polka.exe", "MZ"));
        const string sums = "https://git.site.test/SHA256SUMS";
        string Json() => $$"""[{"tag_name":"v1","published_at":"2026-12-30T10:00:00Z","assets":[{"name":"polka.zip","browser_download_url":"{{File1}}","size":{{zip.Length}}},{"name":"SHA256SUMS","browser_download_url":"{{sums}}","size":1}]}]""";
        var sites = new FakeSites().Text(Api, Json()).Bytes(File1, zip).Text(sums, $"{FakeSites.Sha(zip)} *dist/polka.zip\n");
        Assert.True(Directory.Exists(await InstallAsync(sites)));
        sites.Text(sums, $"{new string('b', 64)}  polka.zip\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => InstallAsync(sites));
    }

    [Fact]
    public async Task AddsTheLibrariesThePackageLeavesOut_ForTheCard_AndNeedsTheEssentialOnes()
    {
        PortCatalogEntry port = Polka();
        port.Runtimes = ["agility", "dlss", "fsr"];
        byte[] zip = FakeSites.Zip(("bin/polka.exe", "MZ"));
        const string agility = "https://api.nuget.org/v3-flatcontainer/microsoft.direct3d.d3d12/1.620.2/microsoft.direct3d.d3d12.1.620.2.nupkg";
        var sites = new FakeSites().Text(Api, FakeSites.Releases("v1", "polka.zip", File1, zip)).Bytes(File1, zip);

        // Without Direct3D it does not start: better not to leave it there looking installed.
        await Assert.ThrowsAnyAsync<Exception>(() => InstallAsync(sites, port));
        AssertNothingLeft();

        sites.Bytes(agility, FakeSites.Zip(("build/native/bin/x64/D3D12Core.dll", "MZ core"), ("build/native/bin/x64/d3d12SDKLayers.dll", "MZ layers")));
        string folder = await InstallAsync(sites, port, GpuVendor.Amd);
        Assert.Equal("MZ core", File.ReadAllText(Path.Combine(folder, "bin", "D3D12", "D3D12Core.dll")));
        Assert.True(File.Exists(Path.Combine(folder, "bin", "D3D12", "d3d12SDKLayers.dll")));
        Assert.False(Directory.Exists(Path.Combine(folder, "bin", "fsr")));
        Assert.Contains(sites.Asked, u => u.Contains("FidelityFX"));
        Assert.DoesNotContain(sites.Asked.Skip(sites.Asked.FindLastIndex(u => u == Api)), u => u.Contains("NVIDIA"));
    }
}
