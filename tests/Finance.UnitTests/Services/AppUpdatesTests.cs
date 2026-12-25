using System.Security.Cryptography;
using System.Text;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>The signed update file: written by the packaging, read by the installed apps.</summary>
public sealed class AppUpdatesTests : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose() { _key.Dispose(); _otherKey.Dispose(); }

    private static UpdateManifest Manifest(string name = "app-1.2.3.exe") => new()
    {
        Version = new Version(1, 2, 3),
        Files = new Dictionary<string, UpdateFile> { ["windows-x64"] = new(name, 1000, "AB"), ["linux-x64"] = new("app.tar.gz", 2000, "CD") },
    };

    private string Written(UpdateManifest manifest) => manifest.Write(_key.ExportPkcs8PrivateKeyPem());

    private UpdateManifest Read(string text) => UpdateManifest.Read(Encoding.UTF8.GetBytes(text), _key.ExportSubjectPublicKeyInfoPem());

    [Fact]
    public void Read_FileWritten_GivesItsVersionAndFiles()
    {
        var read = Read(Written(Manifest()));

        Assert.Equal(new Version(1, 2, 3), read.Version);
        Assert.Equal(new UpdateFile("app-1.2.3.exe", 1000, "AB"), read.Files["windows-x64"]);
        Assert.Equal(new UpdateFile("app.tar.gz", 2000, "CD"), read.Files["linux-x64"]);
    }

    [Theory]
    [InlineData("1.2.3", "1.2.4")]
    [InlineData("app-1.2.3.exe", "other.exe")]
    [InlineData("1000", "1001")]
    [InlineData("\"AB\"", "\"EE\"")]
    [InlineData("windows-x64", "macos-x64")]
    public void Read_SomethingChangedAfterSigning_IsRefused(string was, string changed)
    {
        var text = Written(Manifest()).Replace(was, changed);

        var refused = Assert.Throws<UpdateException>(() => Read(text));

        Assert.Contains("not signed by the author", refused.Message);
    }

    [Fact]
    public void Read_SignedWithAnotherKey_IsRefused()
    {
        var text = Manifest().Write(_otherKey.ExportPkcs8PrivateKeyPem());

        Assert.Throws<UpdateException>(() => Read(text));
    }

    [Theory]
    [InlineData("../app.exe")]
    [InlineData("folder/app.exe")]
    [InlineData("https://example.com/app.exe")]
    public void Read_FileNameThatIsAPath_IsRefused(string name)
    {
        var text = Written(Manifest(name));

        Assert.Throws<UpdateException>(() => Read(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Not found</html>")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"version\":\"one\",\"files\":{},\"signature\":\"\"}")]
    [InlineData("{\"version\":\"1.0.0\",\"files\":{},\"signature\":\"***\"}")]
    [InlineData("{\"version\":1,\"files\":[],\"signature\":null}")]
    public void Read_NotAnUpdateFile_SaysItCannotBeRead(string text)
    {
        var refused = Assert.Throws<UpdateException>(() => Read(text));

        Assert.Equal("The information about the latest version cannot be read.", refused.Message);
    }

    [Theory]
    [InlineData("1.2", "1.2.0")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3.4", "1.2.3")]
    public void ParseVersion_AnyNumberOfParts_GivesThree(string text, string expected) =>
        Assert.Equal(expected, UpdateManifest.ParseVersion(text).ToString());
}
