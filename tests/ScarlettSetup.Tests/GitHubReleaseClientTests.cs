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
