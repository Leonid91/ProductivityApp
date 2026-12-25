using System.Globalization;
using System.IO.Compression;

namespace ProductivityApp.Finance.Storage;

/// <summary>
/// The exchange rates and the holidays that come inside the app, so that amounts are converted and holidays known before
/// the first download and without the Internet: one ZIP made with each version (tools/Package), holding the files as the
/// banks and calendars give them, in folders like the downloads' own (see <see cref="DownloadStore"/>) but named by the
/// layout of the bank or the calendar: "exchange-rates/boc/2026-12-25/rates.json".
/// </summary>
public sealed class BundledDownloads(Func<Stream?> open)
{
    /// <summary>The ones inside this app.</summary>
    public static readonly BundledDownloads App = new(() => typeof(BundledDownloads).Assembly.GetManifestResourceStream("downloads.zip"));

    /// <summary>The days a copy of <paramref name="id"/> is there for, the latest first, each with its files to read.</summary>
    public List<DownloadStore.Readable> Copies(string kind, string id)
    {
        using var zip = Open();
        if (zip is null) return [];
        var prefix = $"{kind}/{id}/";
        return [.. zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.Name.Length > 0)
            .GroupBy(e => e.FullName[prefix.Length..].Split('/')[0])
            .Select(g => new DownloadStore.Readable(DateOnly.ParseExact(g.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture), prefix + g.Key,
                [.. g.Select(e => e.Name).Order(StringComparer.Ordinal)], file => Read($"{prefix}{g.Key}/{file}")))
            .OrderByDescending(c => c.Day)];
    }

    private byte[] Read(string path)
    {
        using var zip = Open() ?? throw new FileNotFoundException(path);
        using var from = (zip.GetEntry(path) ?? throw new FileNotFoundException(path)).Open();
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    }

    private ZipArchive? Open() => open() is { } stream ? new ZipArchive(stream, ZipArchiveMode.Read) : null;

    /// <summary>Writes the ZIP: the files of <paramref name="copies"/>, each under its kind, id and day.</summary>
    public static void Write(Stream to, IEnumerable<(string Kind, string Id, DownloadStore.Copy Copy)> copies)
    {
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var (kind, id, copy) in copies)
        {
            var day = copy.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var file in copy.Files)
            {
                var entry = zip.CreateEntry($"{kind}/{id}/{day}/{file}", CompressionLevel.SmallestSize);
                entry.LastWriteTime = new DateTimeOffset(copy.Day, TimeOnly.MinValue, TimeSpan.Zero);
                using var s = entry.Open();
                s.Write(File.ReadAllBytes(Path.Combine(copy.Folder, file)));
            }
        }
    }
}
