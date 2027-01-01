using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ScarlettSetup.Core.Services;
using Xunit;

namespace ScarlettSetup.Tests;

public sealed class GitHubReleaseClientTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private const string Api = "https://api.github.com/repos/JAlquezar/ScarlettLauncher/releases/latest";
    private const string Page = "https://github.com/JAlquezar/ScarlettLauncher/releases/latest";
    private const string Files = "https://github.com/JAlquezar/ScarlettLauncher/releases/download/v2.22.0";

    /// <summary>GitHub sends the page of the last release on to the page of its version.</summary>
    private static HttpResponseMessage SentOnTo(string address) =>
        new(HttpStatusCode.OK) { RequestMessage = new HttpRequestMessage(HttpMethod.Head, address) };

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task GetReleaseAsync_WhenTheApiDoesNotAnswer_ReadsThePublicPage(HttpStatusCode api)
    {
        string sha = new('a', 64);
        FakeSites sites = new FakeSites()
            .Fails(Api, api)
            .On(Page, _ => SentOnTo("https://github.com/JAlquezar/ScarlettLauncher/releases/tag/v2.22.0"))
            .Text($"{Files}/SHA256SUMS.txt", $"{sha}  ScarlettLauncher-v2.22.0-win-x64.zip\n");
        var client = new GitHubReleaseClient(sites.Client());

        ReleasePackageInfo? release = await client.GetReleaseAsync("JAlquezar", "ScarlettLauncher");

        Assert.Equal("v2.22.0", release?.Tag);
        ReleaseAssetInfo? zip = GitHubReleaseClient.SelectBestZipAsset(release!.Assets, "win-x64");
        Assert.Equal($"{Files}/ScarlettLauncher-v2.22.0-win-x64.zip", zip?.Url);
        Assert.Equal(sha, await client.ResolveExpectedSha256Async(release, zip!));
    }

    [Theory]
    [InlineData("https://github.com/JAlquezar/ScarlettLauncher/releases")]
    [InlineData("https://github.com/JAlquezar/Other/releases/tag/v2.22.0")]
    [InlineData("https://example.test/JAlquezar/ScarlettLauncher/releases/tag/v2.22.0")]
    public async Task GetReleaseAsync_WhenNobodyKnowsTheVersion_FindsNothing_AndAsksOnlyGitHub(string sentTo)
    {
        FakeSites sites = new FakeSites().Fails(Api, HttpStatusCode.Forbidden).On(Page, _ => SentOnTo(sentTo));

        Assert.Null(await new GitHubReleaseClient(sites.Client()).GetReleaseAsync("JAlquezar", "ScarlettLauncher"));

        Assert.Equal([Api, Page], sites.Asked);
    }

    [Fact]
    public async Task DownloadAndExtractZipAsync_VerifiesSha256_AndRejectsMismatch()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"scarlett-setup-dl-test-{Guid.NewGuid():N}");
        string destDir = Path.Combine(tempRoot, "out");
        Directory.CreateDirectory(tempRoot);

        try
        {
            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (var arc = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    ZipArchiveEntry entry = arc.CreateEntry("WrapperDir/ScarlettLauncher.exe");
                    using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                    writer.Write("launcher-v241");
                }
                zipBytes = ms.ToArray();
            }

            string sha = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            string sumsBody = $"{sha}  ScarlettLauncher-v2.4.1-win-x64.zip\n";

            var http = new HttpClient(new StubHttpHandler(req =>
            {
                string url = req.RequestUri!.ToString();
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sumsBody, Encoding.UTF8) };

                if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            var client = new GitHubReleaseClient(http);
            var asset = new ReleaseAssetInfo("ScarlettLauncher-v2.4.1-win-x64.zip", "https://example.test/ScarlettLauncher-v2.4.1-win-x64.zip", zipBytes.Length, null);
            var pkg = new ReleasePackageInfo("v2.4.1", "https://example.test/rel", [
                asset,
                new ReleaseAssetInfo("SHA256SUMS.txt", "https://example.test/SHA256SUMS.txt", sumsBody.Length, null),
            ]);

            string? resolvedSha = await client.ResolveExpectedSha256Async(pkg, asset);
            Assert.Equal(sha, resolvedSha);

            await client.DownloadAndExtractZipAsync(asset, destDir, resolvedSha, requireSha256: true);
            Assert.True(File.Exists(Path.Combine(destDir, "ScarlettLauncher.exe")));

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                client.DownloadAndExtractZipAsync(asset, destDir, new string('f', 64), requireSha256: true));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
