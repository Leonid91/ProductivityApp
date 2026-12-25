using System.Net;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// Reads what an address sends (exchange rates, holidays), up to a size, and only while it keeps sending. On a slow
/// connection the downloads would share it until each one is given up: a few at a time (<see cref="InTurnAsync"/>), and
/// compressed (<see cref="Client"/>).
/// </summary>
internal static class DownloadBody
{
    private static readonly SemaphoreSlim Turns = new(3);

    /// <summary>Asks for compressed files (the Bank of Canada's is 19 times smaller) and waits 90 seconds for an answer to begin.</summary>
    public static HttpClient Client() =>
        new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(90) };

    /// <summary>A whole download, once fewer than three others are going on: its time to answer starts then.</summary>
    public static async Task<T> InTurnAsync<T>(Func<Task<T>> download, CancellationToken ct)
    {
        await Turns.WaitAsync(ct).ConfigureAwait(false);
        try { return await download().ConfigureAwait(false); }
        finally { Turns.Release(); }
    }

    /// <summary>An address that sends nothing for this long has stopped answering (a slow one that still sends is waited for).</summary>
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(60);

    /// <summary>The whole content; null when it is larger than <paramref name="most"/> bytes.</summary>
    /// <exception cref="TaskCanceledException">The address stopped sending.</exception>
    public static async Task<byte[]?> ReadAsync(HttpResponseMessage response, int most, CancellationToken ct, TimeSpan? stalled = null)
    {
        if (response.Content.Headers.ContentLength > most) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(stalled ?? Stalled);
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var copy = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                if (copy.Length + read > most) return null;
                copy.Write(buffer, 0, read);
                limit.CancelAfter(stalled ?? Stalled);
            }
            return copy.ToArray();
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested) { throw new TaskCanceledException("The address stopped sending.", e); }
    }
}
