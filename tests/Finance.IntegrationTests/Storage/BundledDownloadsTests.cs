using System.Text;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.IntegrationTests.Storage;

/// <summary>The rates and holidays that come inside the app: written when a version is made, read by the app.</summary>
public sealed class BundledDownloadsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "finances-tests-" + Guid.NewGuid().ToString("N"));

    public BundledDownloadsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Write_CopyOfTwoFiles_IsReadBackWithItsDayAndFiles()
    {
        File.WriteAllText(Path.Combine(_folder, "a.json"), "first");
        File.WriteAllText(Path.Combine(_folder, "b.json"), "second");
        using var zip = new MemoryStream();

        BundledDownloads.Write(zip, [("holidays", "ca", new DownloadStore.Copy(new(2026, 1, 5), _folder, ["a.json", "b.json"]))]);
        var copy = Assert.Single(new BundledDownloads(() => new MemoryStream(zip.ToArray())).Copies("holidays", "ca"));

        Assert.Equal((new DateOnly(2026, 1, 5), "a.json b.json", "second"), (copy.Day, string.Join(' ', copy.Files), Encoding.UTF8.GetString(copy.Read("b.json"))));
    }

    [Fact]
    public void Copies_NothingInsideTheApp_AreNone() =>
        Assert.Empty(new BundledDownloads(() => null).Copies("holidays", "ca"));
}
