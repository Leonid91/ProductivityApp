using System.Runtime.InteropServices;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>Where the app is installed, from its program file: what an update replaces, and with which file.</summary>
public class InstalledAppTests
{
    [Theory]
    [InlineData("WINDOWS", @"C:\Apps\ProductivityApp.exe", @"C:\Temp\.net\ProductivityApp\abc\", false, InstallKind.File, @"C:\Apps\ProductivityApp.exe")]
    [InlineData("OSX", "/Applications/ProductivityApp.app/Contents/MacOS/ProductivityApp", "/Applications/ProductivityApp.app/Contents/MacOS/", false, InstallKind.Bundle, "/Applications/ProductivityApp.app")]
    [InlineData("LINUX", "/home/alex/ProductivityApp/ProductivityApp", "/home/alex/ProductivityApp/", false, InstallKind.Folder, "/home/alex/ProductivityApp")]
    [InlineData("LINUX", "/opt/productivityapp/ProductivityApp", "/opt/productivityapp/", true, InstallKind.Package, "/opt/productivityapp")]
    [InlineData("LINUX", "/home/alex/ProductivityApp/ProductivityApp", "/home/alex/ProductivityApp/", true, InstallKind.Folder, "/home/alex/ProductivityApp")]
    public void Find_ReleasedApp_GivesWhatAnUpdateReplaces(string os, string program, string files, bool packaged, InstallKind kind, string path) =>
        Assert.Equal(new InstalledApp(kind, path), InstalledApp.Find(OSPlatform.Create(os), program, files, packaged));

    [Theory]
    [InlineData("WINDOWS", @"C:\Source\bin\Debug\ProductivityApp.exe", @"C:\Source\bin\Debug\")]
    [InlineData("OSX", "/Users/alex/source/bin/ProductivityApp", "/Users/alex/source/bin/")]
    [InlineData("OSX", "/private/var/folders/x/T/AppTranslocation/1234/d/ProductivityApp.app/Contents/MacOS/ProductivityApp", "/private/var/folders/x/T/AppTranslocation/1234/d/ProductivityApp.app/Contents/MacOS/")]
    public void Find_CopyNoReleaseFileCanReplace_GivesNone(string os, string program, string files) =>
        Assert.Null(InstalledApp.Find(OSPlatform.Create(os), program, files, packaged: false));

    [Theory]
    [InlineData(InstallKind.File, false, "/data/Programs/ProductivityApp/ProductivityApp.exe")]
    [InlineData(InstallKind.Bundle, true, "/Applications/ProductivityApp.app")]
    [InlineData(InstallKind.Bundle, false, "/home/alex/Applications/ProductivityApp.app")]
    [InlineData(InstallKind.Folder, false, "/home/alex/.local/opt/ProductivityApp")]
    public void Home_EachKind_IsWhereThePersonsAppsGo(InstallKind kind, bool shared, string place) =>
        Assert.Equal(place, new InstalledApp(kind, "x").Home("/home/alex", "/data", shared).Path.Replace('\\', '/'));

    [Theory]
    [InlineData("the file downloaded", InstallKind.File, "/downloads/ProductivityApp-1.0.0-windows-x64-setup.exe", null, false, true)]
    [InlineData("downloaded twice", InstallKind.File, "/downloads/ProductivityApp-1.0.0-windows-x64-setup (1).exe", null, true, true)]
    [InlineData("a program of another name", InstallKind.File, "/publish/ProductivityApp.exe", null, true, false)]
    [InlineData("already installed", InstallKind.File, "/data/Programs/ProductivityApp/ProductivityApp.exe", null, true, false)]
    [InlineData(".app opened from the downloads, never set up", InstallKind.Bundle, "/home/alex/Downloads/ProductivityApp.app", null, true, true)]
    [InlineData(".app opened from the downloads, already set up", InstallKind.Bundle, "/home/alex/Downloads/ProductivityApp.app", null, false, false)]
    [InlineData(".app put in Applications by hand", InstallKind.Bundle, "/Applications/ProductivityApp.app", null, true, false)]
    [InlineData(".app started from the source folder", InstallKind.Bundle, "/source/.run/ProductivityApp.app", false, true, false)]
    [InlineData("the archive, asked to install", InstallKind.Folder, "/home/alex/Downloads/ProductivityApp", true, false, true)]
    [InlineData("the archive, only opened", InstallKind.Folder, "/home/alex/Downloads/ProductivityApp", null, true, false)]
    [InlineData("the Debian package", InstallKind.Package, "/opt/productivityapp", true, true, false)]
    public void IsSetup_StartOfTheApp_SaysWhetherItInstallsIt(string start, InstallKind kind, string path, bool? asked, bool due, bool setup)
    {
        var app = new InstalledApp(kind, path);

        Assert.True(app.IsSetup(app.Home("/home/alex", "/data", false), asked, due) == setup, start);
    }

    [Theory]
    [InlineData("/home/alex/.local/opt/ProductivityApp/ProductivityApp", "Exec=/home/alex/.local/opt/ProductivityApp/ProductivityApp\n")]
    [InlineData("/home/alex s/ProductivityApp", "Exec=\"/home/alex s/ProductivityApp\"\n")]
    public void DesktopEntry_ProgramPath_IsQuotedWhenItHoldsASpace(string program, string line) =>
        Assert.Contains(line, InstalledApp.DesktopEntry(program, "productivityapp"));

    [Theory]
    [InlineData(InstallKind.File, "WINDOWS", Architecture.X64, "windows-x64")]
    [InlineData(InstallKind.Bundle, "OSX", Architecture.Arm64, "macos-arm64")]
    [InlineData(InstallKind.Bundle, "OSX", Architecture.X64, "macos-x64")]
    [InlineData(InstallKind.Folder, "LINUX", Architecture.X64, "linux-x64")]
    [InlineData(InstallKind.Folder, "LINUX", Architecture.Arm64, "linux-arm64")]
    [InlineData(InstallKind.Package, "LINUX", Architecture.X64, "linux-x64-deb")]
    [InlineData(InstallKind.Package, "LINUX", Architecture.Arm64, "linux-arm64-deb")]
    public void SystemName_KindSystemAndProcessor_NamesTheReleaseFile(InstallKind kind, string os, Architecture processor, string name) =>
        Assert.Equal(name, new InstalledApp(kind, "x").SystemName(OSPlatform.Create(os), processor));
}
