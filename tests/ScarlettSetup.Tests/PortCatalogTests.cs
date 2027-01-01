using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services;
using ScarlettSetup.Core.Services.Ports;
using Xunit;

namespace ScarlettSetup.Tests;

[Collection("Language")]
public sealed class PortCatalogTests
{
    private static readonly string[] OldPorts =
        ["larpcity-nvidia", "larpcity-amd", "vodka-nvidia", "sixmoon-nvidia", "larp-iceboerg", "scarlett-layer", "xvalkyrie"];

    [Fact]
    public void BuiltIn_OffersTheNewPorts_AndOnlyKnowsTheOldOnes()
    {
        IReadOnlyList<PortCatalogEntry> catalog = PortCatalogService.LoadBuiltInCatalog();
        IReadOnlyList<PortCatalogEntry> offered = PortCatalogService.Installable(catalog);

        Assert.Equal(15, offered.Count);
        Assert.DoesNotContain(offered, p => OldPorts.Contains(p.Id) || p.Id is "wingvin" or "pengvin");
        Assert.All(OldPorts, id => Assert.True(catalog.Single(p => p.Id == id).Retired));
        Assert.Equal(catalog.Count, catalog.Select(p => p.FolderName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (PortCatalogEntry port in offered)
        {
            Assert.All(port.Mirrors.Prepend(port.Source), s => Assert.NotNull(RepoSource.Parse(s)));
            _ = new Regex(port.AssetRegex);
            Assert.All(port.Runtimes, id => Assert.True(PortRuntimes.IsKnown(id), id));
            foreach (string language in SetupLocalization.Languages.Select(l => l.Code))
                Assert.True(Strings(language).ContainsKey($"portdesc.{port.Id}"), $"{language} {port.Id}");
        }
    }

    [Fact]
    public void Languages_HaveTheSameKeys_AndTheSameGaps()
    {
        Dictionary<string, string> english = Strings("en");
        foreach ((string code, _) in SetupLocalization.Languages)
        {
            Dictionary<string, string> strings = Strings(code);
            Assert.Equal(english.Keys.Order(), strings.Keys.Order());
            foreach ((string key, string text) in english)
            {
                Assert.False(string.IsNullOrWhiteSpace(strings[key]), $"{code} {key}");
                Assert.True(Gaps(text).SequenceEqual(Gaps(strings[key])), $"{code} {key}");
            }
        }
    }

    private static IEnumerable<string> Gaps(string text) => Regex.Matches(text, @"\{[^}]*\}").Select(m => m.Value).Order();

    private static Dictionary<string, string> Strings(string language)
    {
        using Stream stream = typeof(SetupLocalization).Assembly.GetManifestResourceStream($"ScarlettSetup.Core.locales.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!["strings"];
    }

    [Theory]
    [InlineData(GpuVendor.Nvidia, "vodka-continued", "revive")]
    [InlineData(GpuVendor.Amd, "vodka-continued", "tequila")]
    [InlineData(GpuVendor.Intel, "suspect", "vodka-continued")]
    [InlineData(GpuVendor.Unknown, "suspect", "vodka-nvidia")]
    public void Recommendation_FitsTheCard(GpuVendor vendor, string first, string absent)
    {
        var hardware = new HardwareProfile(SetupPlatformOs.Windows, "Windows 11", "Card", vendor, 12L << 30, 12, 32L << 30, 32, 16);
        HardwarePortRecommendation advice = HardwareRecommendationEngine.RecommendPort(hardware, PortCatalogService.LoadBuiltInCatalog());

        Assert.Equal(first, advice.RecommendedPort.Id);
        string before = SetupLocalization.CurrentCode;
        var reasons = new HashSet<string>();
        foreach ((string code, _) in SetupLocalization.Languages)
        {
            SetupLocalization.SetLanguage(code);
            Assert.Contains(advice.RecommendedPort.Name, advice.Reason);
            reasons.Add(advice.Reason);
        }
        SetupLocalization.SetLanguage(before);
        Assert.Equal(SetupLocalization.Languages.Count, reasons.Count);
        Assert.DoesNotContain(advice.RankedPorts, p => p.Id == absent);
        Assert.All(advice.RankedPorts, p => Assert.True(p.CanInstall && p.RunsOn(vendor)));
    }

    [Fact]
    public async Task Remote_DecidesWhatIsOffered_AndKeepsTheOldOnesForImporting()
    {
        // The list says only what a port has different. A port it no longer names must not come back from the copy inside.
        const string json = """{"schemaVersion":2,"runners":[{"Id":"polka","Name":"Polka","Source":"a/polka","AssetRegex":"zip$","ExeRelativePath":"bin\\polka.exe"}]}""";
        IReadOnlyList<PortCatalogEntry> catalog = await PortCatalogService.LoadWithRemoteAsync(new FakeSites().Text(PortCatalogService.CatalogUrl, json).Client());

        PortCatalogEntry polka = Assert.Single(PortCatalogService.Installable(catalog));
        Assert.Equal(Path.Combine("bin", "polka.exe"), polka.ExeRelativePath);
        Assert.True(polka.RunsOn(GpuVendor.Nvidia) && polka.RunsOn(GpuVendor.Amd) && !polka.RunsOn(GpuVendor.Intel));
        Assert.Contains("mods", polka.PreserveDirs);
        Assert.Contains(catalog, p => p.Id == "vodka-nvidia" && p.Retired);
    }

    [Theory]
    [InlineData("""{"runners":[]}""")]
    [InlineData("not json")]
    [InlineData(null)]
    public async Task Remote_ThatSaysNothingUseful_LeavesTheCopyInside(string? body)
    {
        var sites = new FakeSites();
        if (body is not null) sites.Text(PortCatalogService.CatalogUrl, body);
        Assert.Equal(15, PortCatalogService.Installable(await PortCatalogService.LoadWithRemoteAsync(sites.Client())).Count);
    }

    [Theory]
    [InlineData("""{"Id":"x","Subfolder":"..\\..\\Windows"}""")]
    [InlineData("""{"Id":"x","ExeRelativePath":"C:\\Windows\\cmd.exe"}""")]
    [InlineData("""{"Id":"x","LauncherRelativePath":"/bin/sh"}""")]
    [InlineData("""{"Id":"x","PreserveDirs":["../.."]}""")]
    [InlineData("""{"Id":""}""")]
    [InlineData("null")]
    public void Parse_LeavesOutWhatCouldLeaveTheFolder(string port) =>
        Assert.Empty(PortCatalogService.Parse($$"""{"runners":[{{port}}]}"""));

    [Theory]
    [InlineData("DKSus17/Suspect", RepoHostKind.GitHub, "github.com", "", "DKSus17", "Suspect")]
    [InlineData("git.gtahub.st/TrustNo1/Darner", RepoHostKind.Forgejo, "git.gtahub.st", "", "TrustNo1", "Darner")]
    [InlineData("https://victorybogdy.xyz/git/victory-bogdy/victory-bogdy", RepoHostKind.Forgejo, "victorybogdy.xyz", "/git", "victory-bogdy", "victory-bogdy")]
    [InlineData("gitlab.com/a/b/c", RepoHostKind.GitLab, "gitlab.com", "", "a/b", "c")]
    [InlineData("rad:z3ULDktgDAGeQZNxJa1e6gfoNzFzt@oak.radicle.garden", RepoHostKind.Radicle, "oak.radicle.garden", "", "", "z3ULDktgDAGeQZNxJa1e6gfoNzFzt")]
    public void Source_ReadsEverySite(string text, RepoHostKind kind, string host, string basePath, string owner, string name) =>
        Assert.Equal(new RepoSource(kind, host, basePath, owner, name), RepoSource.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("http://git.gtahub.st/a/b")]
    [InlineData("localhost/a/b")]
    [InlineData("192.168.1.1/a/b")]
    [InlineData("router.lan/a/b")]
    [InlineData("git.gtahub.st/../b")]
    [InlineData("rad:z3ULDktgDAGeQZNxJa1e6gfoNzFzt@nas.local")]
    public void Source_RefusesWhatIsNotAPublicRepository(string text) => Assert.Null(RepoSource.Parse(text));

    [Fact]
    public void Radicle_OnlyBelievesItsDelegates()
    {
        const string json = """
            {"delegates":[{"id":"did:own"}],"releases":[
              {"creator":{"id":"did:other"},"tagName":"v9","createdAt":1798700000,"artifacts":[{"name":"a.zip","author":{"id":"did:other"},"locations":[{"user":{"id":"did:other"},"url":"https://x.test/a.zip"}]}]},
              {"creator":{"id":"did:own"},"tagName":"v2","createdAt":1798600000,"artifacts":[
                {"name":"a.zip","author":{"id":"did:own"},"metadata":{"sizeBytes":5},"locations":[{"user":{"id":"did:other"},"url":"https://bad.test/a.zip"},{"user":{"id":"did:own"},"url":"https://good.test/a.zip"}]},
                {"name":"b.zip","author":{"id":"did:own"},"locations":[]}]}]}
            """;
        using JsonDocument doc = JsonDocument.Parse(json);
        ReleasePackageInfo release = Assert.Single(RepoReleases.Read(RepoHostKind.Radicle, doc.RootElement));
        Assert.Equal("v2", release.Tag);
        Assert.Equal(new ReleaseAssetInfo("a.zip", "https://good.test/a.zip", 5, null), Assert.Single(release.Assets));
    }
}
