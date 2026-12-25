using System.Formats.Tar;
using System.IO.Compression;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>A new version taking the place of the installed app, and going back, with real files.</summary>
public sealed class InstalledAppTests : IDisposable
{
    private static readonly string ProgramName = OperatingSystem.IsWindows() ? "ProductivityApp.exe" : "ProductivityApp";
    private readonly string _root = Directory.CreateTempSubdirectory("installed-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Written(string path, string text)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private string Text(string path) => File.ReadAllText(Path.Combine(_root, path));

    /// <summary>Every file under a folder, by its path from there.</summary>
    private IEnumerable<string> Files(string folder) =>
        Directory.EnumerateFiles(Path.Combine(_root, folder), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Path.Combine(_root, folder), f).Replace('\\', '/')).Order(StringComparer.Ordinal);

    private (InstalledApp App, InstalledApp Next) SingleFile() =>
        (new(InstallKind.File, Written("apps/Finances 0.1.0.exe", "old")), new(InstallKind.File, Written("new/ProductivityApp.exe", "new")));

    /// <summary>A folder of the archive, in which the person keeps a file of theirs; the new version has one file more and one less.</summary>
    private (InstalledApp App, InstalledApp Next) Folder()
    {
        Written("app/" + ProgramName, "old");
        Written("app/library.dll", "old");
        Written("app/dropped.dll", "old");
        Written("app/my statements/october.txt", "mine");
        Written("new/" + ProgramName, "new");
        Written("new/library.dll", "new");
        Written("new/added.dll", "new");
        return (new(InstallKind.Folder, Path.Combine(_root, "app")), new(InstallKind.Folder, Path.Combine(_root, "new")));
    }

    [Fact]
    public void ReplaceWith_SingleFile_TakesItsPlaceUnderItsNameAndKeepsTheOneBefore()
    {
        var (app, next) = SingleFile();

        app.ReplaceWith(next);

        Assert.Equal("new", File.ReadAllText(app.Path));
        Assert.Equal(["Finances 0.1.0.exe", "Finances 0.1.0.exe.update-old"], Files("apps"));
    }

    [Fact]
    public void InstallTo_NothingInstalledYet_CopiesTheDownloadedFile()
    {
        var downloaded = new InstalledApp(InstallKind.File, Written("downloads/ProductivityApp-1.0.0-windows-x64-setup.exe", "new"));

        downloaded.InstallTo(downloaded.Home(_root, _root, false));

        Assert.Equal(["ProductivityApp/ProductivityApp.exe"], Files("Programs"));
        Assert.Equal("new", File.ReadAllText(downloaded.Path));
    }

    [Fact]
    public void InstallTo_AVersionAlreadyInstalled_TakesItsPlaceAndLeavesNothingElse()
    {
        Written(".local/opt/ProductivityApp/" + ProgramName, "old");
        Written("downloads/" + ProgramName, "new");
        var downloaded = new InstalledApp(InstallKind.Folder, Path.Combine(_root, "downloads"));

        downloaded.InstallTo(downloaded.Home(_root, _root, false));

        Assert.Equal([ProgramName], Files(".local/opt/ProductivityApp"));
        Assert.Equal("new", Text(".local/opt/ProductivityApp/" + ProgramName));
    }

    [Fact]
    public void Clean_AfterAReplacement_LeavesTheNewVersionAlone()
    {
        var (app, next) = SingleFile();
        app.ReplaceWith(next);

        app.Clean();

        Assert.Equal(["Finances 0.1.0.exe"], Files("apps"));
        Assert.Equal("new", File.ReadAllText(app.Path));
    }

    [Fact]
    public void Restore_AfterAReplacement_PutsTheVersionBeforeBack()
    {
        var (app, next) = SingleFile();
        app.ReplaceWith(next);

        app.Restore(next);

        Assert.Equal(["Finances 0.1.0.exe"], Files("apps"));
        Assert.Equal("old", File.ReadAllText(app.Path));
    }

    [Fact]
    public void ReplaceWith_Folder_ReplacesTheAppsFilesAndKeepsThePersons()
    {
        var (app, next) = Folder();

        app.ReplaceWith(next);
        app.Clean();

        Assert.Equal(new[] { ProgramName, "added.dll", "dropped.dll", "library.dll", "my statements/october.txt" }.Order(StringComparer.Ordinal), Files("app"));
        Assert.Equal(("new", "new", "mine"), (Text("app/" + ProgramName), Text("app/library.dll"), Text("app/my statements/october.txt")));
    }

    [Fact]
    public void Restore_Folder_PutsEveryFileBackAndTakesTheAddedOnesAway()
    {
        var (app, next) = Folder();
        app.ReplaceWith(next);

        app.Restore(next);

        Assert.Equal(new[] { ProgramName, "dropped.dll", "library.dll", "my statements/october.txt" }.Order(StringComparer.Ordinal), Files("app"));
        Assert.Equal(("old", "old"), (Text("app/" + ProgramName), Text("app/library.dll")));
    }

    [Fact]
    public void ReplaceWith_AFileHeldByAnotherProgram_LeavesTheVersionBeforeWhole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to move a file in use.");
        var (app, next) = Folder();
        using (File.Open(Path.Combine(_root, "app", "library.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => app.ReplaceWith(next));

        Assert.Equal(new[] { ProgramName, "dropped.dll", "library.dll", "my statements/october.txt" }.Order(StringComparer.Ordinal), Files("app"));
        Assert.Equal(("old", "old"), (Text("app/" + ProgramName), Text("app/library.dll")));
    }

    [Fact]
    public void Unpack_SingleFile_IsTheProgram()
    {
        var download = Written("app-1.2.3.exe", "new");

        var next = new InstalledApp(InstallKind.File, "x").Unpack(download, Path.Combine(_root, "unpacked"));

        Assert.Equal("new", File.ReadAllText(next.Program));
    }

    [Fact]
    public void Unpack_MacZip_GivesTheAppWithItsProgram()
    {
        Written("content/ProductivityApp.app/Contents/MacOS/ProductivityApp", "new");
        var download = Path.Combine(_root, "app.zip");
        ZipFile.CreateFromDirectory(Path.Combine(_root, "content"), download);

        var next = new InstalledApp(InstallKind.Bundle, "x").Unpack(download, Path.Combine(_root, "unpacked"));

        Assert.Equal(Path.Combine(_root, "unpacked", "ProductivityApp.app"), next.Path);
        Assert.Equal("new", File.ReadAllText(next.Program));
    }

    [Fact]
    public void Unpack_LinuxArchive_GivesTheFolderWithItsProgram()
    {
        Written("content/ProductivityApp/" + ProgramName, "new");
        var download = Path.Combine(_root, "app.tar.gz");
        using (var file = File.Create(download))
        using (var zipped = new GZipStream(file, CompressionLevel.Fastest)) TarFile.CreateFromDirectory(Path.Combine(_root, "content"), zipped, includeBaseDirectory: false);

        var next = new InstalledApp(InstallKind.Folder, "x").Unpack(download, Path.Combine(_root, "unpacked"));

        Assert.Equal("new", File.ReadAllText(next.Program));
    }

    [Fact]
    public void Unpack_FileWithoutTheApp_IsRefused()
    {
        Written("content/readme.txt", "nothing here");
        var download = Path.Combine(_root, "app.zip");
        ZipFile.CreateFromDirectory(Path.Combine(_root, "content"), download);

        Assert.Throws<UpdateException>(() => new InstalledApp(InstallKind.Bundle, "x").Unpack(download, Path.Combine(_root, "unpacked")));
    }

    [Fact]
    public void CanReplace_FolderOfThePerson_IsTrueAndLeavesNothing()
    {
        var (app, _) = SingleFile();

        Assert.True(app.CanReplace());
        Assert.Equal(["Finances 0.1.0.exe"], Files("apps"));
    }

    [Fact]
    public void CanReplace_FolderThatIsNotThere_IsFalse() =>
        Assert.False(new InstalledApp(InstallKind.File, Path.Combine(_root, "gone", "app.exe")).CanReplace());
}
