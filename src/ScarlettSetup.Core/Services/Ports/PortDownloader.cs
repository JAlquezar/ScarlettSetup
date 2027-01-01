using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace ScarlettSetup.Core.Services.Ports;

/// <summary>
/// Brings files of hundreds of megabytes from sites that are often one person's server: a download that is cut
/// goes on from where it was, and one that stops moving does not wait forever.
/// </summary>
public sealed class PortDownloader(HttpClient http, TimeSpan? pause = null)
{
    private const int Attempts = 5;
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(45);

    public async Task DownloadAsync(string url, long size, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            long before = LengthOf(destination);
            try
            {
                await ContinueAsync(url, size, destination, progress, ct);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsPassing(ex))
            {
                // While it moves forward it is worth going on. The limit is for a server that gives nothing.
                if (LengthOf(destination) > before) attempt = 1;
                if (attempt >= Attempts) throw;
                await Task.Delay(pause ?? TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
    }

    private static long LengthOf(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    private static bool IsPassing(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } code } => (int)code >= 500 || code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        HttpRequestException or HttpIOException or OperationCanceledException => true,
        IOException { InnerException: SocketException } => true,
        _ => false,
    };

    private async Task ContinueAsync(string url, long size, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        long have = LengthOf(destination);
        if (size > 0 && have == size) return;
        if (size > 0 && have > size) have = 0;

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(Stalled);
        using var ask = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) ask.Headers.Range = new RangeHeaderValue(have, null);
        using HttpResponseMessage answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        if (answer.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && have > 0)
        {
            File.Delete(destination);
            throw new HttpRequestException("range refused", null, HttpStatusCode.ServiceUnavailable);
        }
        answer.EnsureSuccessStatusCode();

        bool continues = answer.StatusCode == HttpStatusCode.PartialContent && answer.Content.Headers.ContentRange?.From == have;
        long done = continues ? have : 0;
        long total = size > 0 ? size : done + (answer.Content.Headers.ContentLength ?? 0);
        await using Stream input = await answer.Content.ReadAsStreamAsync(stall.Token);
        await using var output = new FileStream(destination, continues ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
        var buffer = new byte[1 << 17];
        while (true)
        {
            stall.CancelAfter(Stalled);
            int read = await input.ReadAsync(buffer, stall.Token);
            if (read == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
        }
        if (total > 0 && done < total) throw new HttpIOException(HttpRequestError.ResponseEnded, $"{done} / {total}");
    }
}
