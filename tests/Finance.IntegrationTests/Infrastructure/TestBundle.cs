using System.IO.Compression;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.IntegrationTests.Infrastructure;

/// <summary>A stand-in for the downloads that come inside the app: a ZIP of the files given, by their path in it.</summary>
public static class TestBundle
{
    public static BundledDownloads Of(params (string Path, byte[] Bytes)[] files)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            files.ToList().ForEach(f => Add(archive, f.Path, f.Bytes));
        var content = zip.ToArray();
        return new BundledDownloads(() => new MemoryStream(content));
    }

    private static void Add(ZipArchive archive, string path, byte[] bytes)
    {
        using var entry = archive.CreateEntry(path).Open();
        entry.Write(bytes);
    }
}
