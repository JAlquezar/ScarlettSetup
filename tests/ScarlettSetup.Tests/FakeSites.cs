using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ScarlettSetup.Tests;

/// <summary>The sites ports are published on, in memory. What is not here answers 404.</summary>
internal sealed class FakeSites : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _pages = new();

    public List<string> Asked { get; } = new();

    public HttpClient Client() => new(this);

    public FakeSites Text(string url, string body) => On(url, _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) });

    public FakeSites Bytes(string url, byte[] body) => On(url, _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });

    public FakeSites Fails(string url, HttpStatusCode code) => On(url, _ => new HttpResponseMessage(code));

    public FakeSites On(string url, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        _pages[url] = answer;
        return this;
    }

    /// <summary>A file that is cut in the middle the first time and is then asked for from where it was.</summary>
    public FakeSites CutOnce(string url, byte[] body)
    {
        int half = body.Length / 2;
        bool cut = false;
        return On(url, ask =>
        {
            if (!cut)
            {
                cut = true;
                var first = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body[..half]) };
                return first;
            }
            long from = ask.Headers.Range?.Ranges.Single().From ?? 0;
            var rest = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body[(int)from..]) };
            rest.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, body.Length - 1, body.Length);
            return rest;
        });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string url = request.RequestUri!.AbsoluteUri;
        lock (Asked) Asked.Add(url);
        return Task.FromResult(_pages.TryGetValue(url, out var answer) ? answer(request) : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach ((string name, string text) in files)
            {
                using Stream entry = archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        return memory.ToArray();
    }

    public static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>What GitHub and Forgejo answer, with one version of one file.</summary>
    public static string Releases(string tag, string file, string url, byte[] data, bool prerelease = false, string? sha = null) => JsonSerializer.Serialize(new[]
    {
        new
        {
            tag_name = tag, prerelease, published_at = "2026-12-30T10:00:00Z",
            assets = new[] { new { name = file, browser_download_url = url, size = data.Length, digest = $"sha256:{sha ?? Sha(data)}" } },
        },
    });
}
