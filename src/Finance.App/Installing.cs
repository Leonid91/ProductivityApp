using System.Diagnostics;
using System.Globalization;
using ProductivityApp.Finance.Services;
#if WINDOWS
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
#endif

namespace ProductivityApp.Host;

/// <summary>
/// The installation of the app, the same on every system: the downloaded file opens on the region's steps, then copies
/// itself where the person's apps go (<see cref="InstalledApp.Home"/>), enters the system's list of apps, and opens
/// the installed app. The Debian package is installed by the system instead, which asks the same (tools/Package).
/// </summary>
internal static class Installing
{
    private const string Name = "ProductivityApp", ShortcutFile = Name + ".lnk", EntryFile = "productivityapp.desktop", IconFile = "productivityapp.png";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>What was answered while the Debian package was installed.</summary>
    private const string PackageAnswers = "/etc/productivityapp/setup.conf";

    /// <summary>Automated checks: a folder standing for the person's own folders (null for the real ones).</summary>
    private static string? TestFolder =>
#if DEBUG || E2E
        Environment.GetEnvironmentVariable("PRODUCTIVITYAPP_INSTALL_FOLDER") is { Length: > 0 } folder ? Path.GetFullPath(folder) : null;
#else
        null;
#endif

    private static string Folder(Environment.SpecialFolder folder) => TestFolder is { } test ? Path.Combine(test, folder.ToString()) : Environment.GetFolderPath(folder);

    private static InstalledApp Home(InstalledApp app) => app.Home(Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.LocalApplicationData), SharedApplications());

    /// <summary>macOS: an administrator's account writes in /Applications; another has its own Applications folder.</summary>
    private static bool SharedApplications() => OperatingSystem.IsMacOS() && new InstalledApp(InstallKind.Bundle, "/Applications/" + Name + ".app").CanReplace();

    /// <summary>Where this start of the app installs it; null when it is not an installation: the app opens.</summary>
    public static InstalledApp? Place(AppOptions options, AppServices services)
    {
        if (options.Setup == false || Updating.FindApp() is not { } app) return null;
        var home = Home(app);
        return app.IsSetup(home, options.Setup, RegionSetup.Due(services.Db)) ? home : null;
    }

    /// <summary>The region's steps answered while the system installed the Debian package: done with those answers.</summary>
    public static void TakePackageAnswers(AppServices services)
    {
        var file = PackageAnswers;
#if DEBUG || E2E
        if (Environment.GetEnvironmentVariable("PRODUCTIVITYAPP_SETUP_ANSWERS") is { Length: > 0 } test) file = test;
#endif
        if (!RegionSetup.Due(services.Db) || !File.Exists(file)) return;
        try { services.FinishSetup(SetupChoice.Read(File.ReadAllText(file))); }
        // The app then asks.
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { services.Log(e, "setup.conf"); }
    }

    /// <summary>The last step: the app copied to <paramref name="home"/>, the choices saved, and the installed app opened once this one closed.</summary>
    public static void Install(AppOptions options, AppServices services, IAppWindow window, InstalledApp home, SetupChoice choice)
    {
        var app = Updating.FindApp()!;
        services.Logs.Info("app", "Install", $"from: {app.Path}\nto: {home.Path}");
        app.InstallTo(home);
        // The mark of a file downloaded with a browser came with the copy: Windows would warn at each start.
        if (OperatingSystem.IsWindows()) File.Delete(home.Path + ":Zone.Identifier");
        List(home);
        services.FinishSetup(choice);
        using var opened = Updating.Start(home.Program, ["--after", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), .. options.Kept]);
        window.CloseWindow();
    }

    /// <summary>The system's list of apps: the Start menu and the installed apps of Windows, the applications menu of Linux.</summary>
    private static void List(InstalledApp home)
    {
        if (home.Kind == InstallKind.Folder)
        {
            var (entry, icon) = LinuxFiles();
            Directory.CreateDirectory(Path.GetDirectoryName(entry)!);
            Directory.CreateDirectory(Path.GetDirectoryName(icon)!);
            if (Path.Combine(home.Path, IconFile) is var own && File.Exists(own)) File.Copy(own, icon, true);
            File.WriteAllText(entry, InstalledApp.DesktopEntry(home.Program, icon));
        }
#if WINDOWS
        Shortcut(home);
        Register(home);
#endif
    }

    private static (string Entry, string Icon) LinuxFiles()
    {
        // ~/.local/share (or XDG_DATA_HOME).
        var share = Folder(Environment.SpecialFolder.LocalApplicationData);
        return (Path.Combine(share, "applications", EntryFile), Path.Combine(share, "icons", "hicolor", "256x256", "apps", IconFile));
    }

    /// <summary>In the background, at each start of the installed app: Windows' list shows the version an update put in place.</summary>
    public static void KeepListed()
    {
#if WINDOWS
        if (Updating.FindApp() is not { } app || app != Home(app)) return;
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key is not null && key.GetValue("DisplayVersion") as string != Version) Register(app);
#endif
    }

    /// <summary>--uninstall, from Windows' installed apps: the program and what lists it go; the person's data stays.</summary>
    public static int Uninstall()
    {
#if WINDOWS
        if (Updating.FindApp() is not { } app || app != Home(app))
        {
            Console.Error.WriteLine("This copy of the app is not installed.");
            return 1;
        }
        File.Delete(ShortcutPath);
        Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false);
        // A program cannot delete itself: its folder goes once it has ended (tried for a minute while the app is still open).
        var folder = Path.GetDirectoryName(app.Path)!;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c for /l %i in (1,1,60) do @if exist \"{folder}\" (rmdir /s /q \"{folder}\" 2>nul & if exist \"{folder}\" ping -n 2 127.0.0.1 >nul)")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
        using var _ = Process.Start(start);
        return 0;
#else
        Console.Error.WriteLine("--uninstall is only available on Windows.");
        return 2;
#endif
    }

#if WINDOWS
    private static string Version => UpdateManifest.ThreeParts(typeof(Installing).Assembly.GetName().Version!).ToString(3);
    private static string KeyPath => UninstallKey + Name + (TestFolder is null ? "" : ".Test");
    private static string ShortcutPath => Path.Combine(Folder(Environment.SpecialFolder.Programs), ShortcutFile);

    private static void Register(InstalledApp home)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue("DisplayName", Name);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("DisplayIcon", home.Path);
        key.SetValue("Publisher", Name);
        key.SetValue("InstallLocation", Path.GetDirectoryName(home.Path)!);
        key.SetValue("UninstallString", $"\"{home.Path}\" --uninstall");
        key.SetValue("EstimatedSize", (int)(new FileInfo(home.Path).Length / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void Shortcut(InstalledApp home)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath)!);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(home.Path);
            link.SetWorkingDirectory(Path.GetDirectoryName(home.Path)!);
            link.SetDescription("Personal finances from bank statements");
            ((IPersistFile)link).Save(ShortcutPath, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // Windows' own interfaces, with every method up to the last one used, in their order. Declared here: the ones of .NET lose
    // the methods the app does not call when its libraries are trimmed, and the wrong one would be called.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010B-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint found, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
#endif
}
