using System.Net;
using System.Security.Cryptography;
using System.Text;
using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>Checking and downloading a published version, from a stand-in for the server, into a real folder.</summary>
public sealed class AppUpdatesTests : IDisposable
{
    private const string Address = "https://example.com/release/latest.json";
    private const string Content = "the new version of the app";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "updates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _key.Dispose();
        Directory.CreateDirectory(_folder);
        Directory.Delete(_folder, true);
    }

    private string Manifest(string version) => new UpdateManifest
    {
        Version = Version.Parse(version),
        Files = new Dictionary<string, UpdateFile> { ["windows-x64"] = new("app.exe", Content.Length, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Content)))) },
    }.Write(_key.ExportPkcs8PrivateKeyPem());

    private AppUpdates Updates(HttpMessageHandler web, string current = "1.0.0", string system = "windows-x64") =>
        new(Address, _key.ExportSubjectPublicKeyInfoPem(), Version.Parse(current), system, () => new HttpClient(web, disposeHandler: false));

    private FakeWeb Published(string version, string served = Content) => new(new Dictionary<string, (HttpStatusCode, string)>
    {
        [Address] = (HttpStatusCode.OK, Manifest(version)),
        ["https://example.com/release/app.exe"] = (HttpStatusCode.OK, served),
    }.GetByAddress);

    [Theory]
    [InlineData("1.0.0", "1.0.1", true)]
    [InlineData("1.0.0", "1.1.0", true)]
    [InlineData("1.9.0", "1.10.0", true)]
    [InlineData("1.0.0.0", "1.0.0", false)]
    [InlineData("1.0.1", "1.0.0", false)]
    public async Task Check_VersionPublished_SaysWhetherItIsNewer(string current, string published, bool available)
    {
        var status = await Updates(Published(published), current).CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal((published, available), (status.Latest, status.Available));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "No published version was found (404).")]
    [InlineData(HttpStatusCode.InternalServerError, "The server answered with an error (500).")]
    [InlineData(HttpStatusCode.OK, "The information about the latest version cannot be read.")]
    public async Task Check_NoUpdateFile_SaysWhy(HttpStatusCode code, string message)
    {
        var refused = await Assert.ThrowsAsync<UpdateException>(() => Updates(new FakeWeb(code, "")).CheckAsync(TestContext.Current.CancellationToken));

        Assert.Equal(message, refused.Message);
    }

    [Fact]
    public async Task Check_NoInternet_SaysToCheckTheConnection()
    {
        var refused = await Assert.ThrowsAsync<UpdateException>(() => Updates(new BrokenWeb(new HttpRequestException("no route"))).CheckAsync(TestContext.Current.CancellationToken));

        Assert.Contains("connection to the Internet", refused.Message);
    }

    [Fact]
    public async Task Download_NewerVersion_WritesItsFileAndTellsHowFarItIs()
    {
        var updates = Updates(Published("1.0.1"));
        var told = new List<(long, long)>();
        updates.Progress += (received, total) => told.Add((received, total));

        var (path, version) = await updates.DownloadAsync(_folder, TestContext.Current.CancellationToken);

        Assert.Equal(new Version(1, 0, 1), version);
        Assert.Equal(Content, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal((Content.Length, Content.Length), told[^1]);
    }

    [Theory]
    [InlineData("the new version of the ape")]
    [InlineData("the new version")]
    [InlineData("the new version of the app and more than was published")]
    public async Task Download_AnotherFileThanPublished_IsRefusedAndNotKept(string served)
    {
        var refused = await Assert.ThrowsAsync<UpdateException>(() => Updates(Published("1.0.1", served)).DownloadAsync(_folder, TestContext.Current.CancellationToken));

        Assert.Contains("not the one published", refused.Message);
        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    [Fact]
    public async Task Download_AlreadyTheLatest_IsRefused() =>
        await Assert.ThrowsAsync<UpdateException>(() => Updates(Published("1.0.0")).DownloadAsync(_folder, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Download_NoFileForTheSystem_IsRefused()
    {
        var refused = await Assert.ThrowsAsync<UpdateException>(() => Updates(Published("1.0.1"), system: "linux-x64").DownloadAsync(_folder, TestContext.Current.CancellationToken));

        Assert.Equal("The new version has no file for this system.", refused.Message);
    }

    [Fact]
    public async Task Download_Cancelled_StopsWithoutAMessage() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Updates(Published("1.0.1")).DownloadAsync(_folder, new CancellationToken(canceled: true)));
}

internal static class Answers
{
    /// <summary>The answer of a stand-in server for an address (404 for any it does not have).</summary>
    public static (HttpStatusCode Code, string Body) GetByAddress(this Dictionary<string, (HttpStatusCode, string)> pages, Uri address) =>
        pages.GetValueOrDefault(address.ToString(), (HttpStatusCode.NotFound, ""));
}
