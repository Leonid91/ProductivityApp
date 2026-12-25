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
