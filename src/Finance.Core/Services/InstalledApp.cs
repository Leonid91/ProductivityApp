using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace ProductivityApp.Finance.Services;

/// <summary>How the app sits on a computer, so how a new version takes its place.</summary>
public enum InstallKind
{
    /// <summary>Windows: one program file.</summary>
    File,
    /// <summary>macOS: ProductivityApp.app.</summary>
    Bundle,
    /// <summary>Linux, from the archive: a folder of files (others the person keeps there are left alone).</summary>
    Folder,
    /// <summary>Linux, from the Debian package: the system's package manager installs it.</summary>
    Package,
}

/// <summary>
/// The installed app as an update replaces it: <paramref name="Path"/> is the program file, the .app or the folder. A new
/// version is copied beside it first, then takes its place; the version before stays there until <see cref="Clean"/>,
/// and <see cref="Restore"/> puts it back.
/// </summary>
public sealed record InstalledApp(InstallKind Kind, string Path)
{
    private const string Name = "ProductivityApp";
    /// <summary>Endings of the copies beside the app, that nothing of the person's has.</summary>
    private const string New = ".update-new", Old = ".update-old";
    /// <summary>Where the Debian package puts the app.</summary>
    public const string PackageFolder = "/opt/productivityapp";

    /// <summary>
    /// The app running, from its program file and the folder of its own files. Null for a copy no release file can replace:
    /// a program built from the source, or one macOS runs from a protected place because it was never moved.
    /// </summary>
    public static InstalledApp? Find(OSPlatform os, string program, string files, bool packaged)
    {
        var folder = program[..Math.Max(0, program.LastIndexOfAny(['/', '\\']))];
        if (os == OSPlatform.Windows)
            // The released program unpacks its files elsewhere; a build of the source runs beside them.
            return SamePlace(folder, files) ? null : new InstalledApp(InstallKind.File, program);
        if (os == OSPlatform.OSX)
            return folder.EndsWith(".app/Contents/MacOS", StringComparison.Ordinal) && !folder.Contains("/AppTranslocation/", StringComparison.Ordinal)
                ? new InstalledApp(InstallKind.Bundle, folder[..^"/Contents/MacOS".Length]) : null;
        if (packaged && SamePlace(folder, PackageFolder)) return new InstalledApp(InstallKind.Package, PackageFolder);
        return new InstalledApp(InstallKind.Folder, folder);
    }

    private static bool SamePlace(string a, string b) =>
        string.Equals(System.IO.Path.TrimEndingDirectorySeparator(a), System.IO.Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------------------------ the installation

    /// <summary>
    /// Where the installation puts this app, for this person alone, so without an administrator's password.
    /// </summary>
    /// <param name="home">The person's folder.</param>
    /// <param name="localData">Windows: their local application data.</param>
    /// <param name="shared">macOS: they may write in /Applications.</param>
    public InstalledApp Home(string home, string localData, bool shared) => this with
    {
        Path = Kind switch
        {
            InstallKind.File => System.IO.Path.Combine(localData, "Programs", Name, Name + ".exe"),
            InstallKind.Bundle => System.IO.Path.Combine(shared ? "/" : home, "Applications", Name + ".app"),
            _ => System.IO.Path.Combine(home, ".local", "opt", Name),
        },
    };

    /// <summary>
    /// Whether this start of the app is its installation: the file downloaded for Windows is ("…-setup.exe"), and so is a
    /// .app opened outside of the Applications folder before it was ever set up.
    /// </summary>
    /// <param name="home">Where it would be installed (<see cref="Home"/>).</param>
    /// <param name="asked">--setup (true), --no-setup (false).</param>
    /// <param name="due">The installation steps were never done.</param>
    public bool IsSetup(InstalledApp home, bool? asked, bool due) =>
        Kind != InstallKind.Package && !SamePlace(Path, home.Path)
        && (asked ?? (Kind == InstallKind.File ? System.IO.Path.GetFileName(Path).Contains("-setup", StringComparison.OrdinalIgnoreCase)
            : Kind == InstallKind.Bundle && due && !Path.StartsWith("/Applications/", StringComparison.Ordinal)));

    /// <summary>Copies this app to <paramref name="home"/>, in place of the version there, if any.</summary>
    public void InstallTo(InstalledApp home)
    {
        Directory.CreateDirectory(home.Place);
        home.ReplaceWith(this);
        home.Clean();
    }

    /// <summary>The entry of Linux's applications menu.</summary>
    public static string DesktopEntry(string program, string icon) => $"""
        [Desktop Entry]
        Type=Application
        Name=ProductivityApp
        Comment=Personal finances from bank statements
        Exec={(program.Contains(' ') ? $"\"{program}\"" : program)}
        Icon={icon}
        Terminal=false
        Categories=Office;Finance;
        StartupWMClass=ProductivityApp

        """.Replace("\r\n", "\n");

    /// <summary>The system's name in the update file.</summary>
    public string SystemName(OSPlatform os, Architecture processor) =>
        (os == OSPlatform.Windows ? "windows" : os == OSPlatform.OSX ? "macos" : "linux") + (processor == Architecture.Arm64 ? "-arm64" : "-x64")
        + (Kind == InstallKind.Package ? "-deb" : "");

    /// <summary>The program that starts the app.</summary>
    public string Program => Kind switch
    {
        InstallKind.File => Path,
        InstallKind.Bundle => System.IO.Path.Combine(Path, "Contents", "MacOS", Name),
        _ => System.IO.Path.Combine(Path, OperatingSystem.IsWindows() ? Name + ".exe" : Name),
    };

    /// <summary>The folder a new version is written into.</summary>
    private string Place => Kind == InstallKind.Folder ? Path : System.IO.Path.GetDirectoryName(Path)!;

    /// <summary>Whether the app may write where it is installed (a program put in a folder of the system may not).</summary>
    public bool CanReplace()
    {
        var probe = System.IO.Path.Combine(Place, Name + ".update-check");
        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Report("InstalledApp.CanReplace", e);
            return false;
        }
    }

    /// <summary>The app of a release file unpacked in a folder.</summary>
    public static InstalledApp Unpacked(InstallKind kind, string folder) =>
        new(kind, System.IO.Path.Combine(folder, kind switch { InstallKind.File => Name + ".exe", InstallKind.Bundle => Name + ".app", _ => Name }));

    /// <summary>Unpacks a downloaded release file into a folder: the new version, ready to run from there.</summary>
    public InstalledApp Unpack(string download, string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        var app = Unpacked(Kind, folder);
        switch (Kind)
        {
            case InstallKind.File: File.Move(download, app.Path); break;
            case InstallKind.Bundle: ZipFile.ExtractToDirectory(download, folder); break;
            default:
                using (var file = File.OpenRead(download))
                using (var unzipped = new GZipStream(file, CompressionMode.Decompress)) TarFile.ExtractToDirectory(unzipped, folder, overwriteFiles: false);
                break;
        }
        if (!File.Exists(app.Program)) throw new UpdateException("The downloaded file does not hold the app. Nothing was installed.");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(app.Program, File.GetUnixFileMode(app.Program) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        return app;
    }

    /// <summary>
    /// Puts a new version in the place of this one, which is kept beside it. All or nothing: on a failure (a full disk, a file
    /// held by another program) this version is put back and the failure thrown.
    /// </summary>
    public void ReplaceWith(InstalledApp next)
    {
        var parts = Parts(next);
        Clean();
        var replaced = new List<string>();
        try
        {
            foreach (var (from, to) in parts) Copy(from, to + New);
            foreach (var (_, to) in parts)
            {
                if (Exists(to)) Patiently(() => Move(to, to + Old));
                replaced.Add(to);
                Patiently(() => Move(to + New, to));
            }
        }
        catch
        {
            foreach (var to in Enumerable.Reverse(replaced)) PutBack(to);
            foreach (var (_, to) in parts) Delete(to + New);
            throw;
        }
    }

    /// <summary>Puts the version before back in place of the one that took it (its files that were new go).</summary>
    public void Restore(InstalledApp next)
    {
        foreach (var (_, to) in Parts(next)) PutBack(to);
    }

    /// <summary>Deletes what a replacement left beside the app: the version before.</summary>
    public void Clean()
    {
        if (Kind == InstallKind.Folder)
        {
            foreach (var left in Directory.EnumerateFileSystemEntries(Path).Where(e => e.EndsWith(New, StringComparison.Ordinal) || e.EndsWith(Old, StringComparison.Ordinal)).ToList()) Delete(left);
            return;
        }
        Delete(Path + New);
        Delete(Path + Old);
    }

    /// <summary>What is copied, and to where: the whole file or .app, or each entry of the new version's folder.</summary>
    private List<(string From, string To)> Parts(InstalledApp next) => Kind == InstallKind.Folder
        ? [.. Directory.EnumerateFileSystemEntries(next.Path).Select(e => (e, System.IO.Path.Combine(Path, System.IO.Path.GetFileName(e))))]
        : [(next.Path, Path)];

    private static void PutBack(string to)
    {
        Patiently(() => Delete(to));
        if (Exists(to + Old)) Patiently(() => Move(to + Old, to));
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static void Move(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else File.Delete(path);
    }

    private static void Copy(string from, string to)
    {
        if (!Directory.Exists(from)) { File.Copy(from, to, true); return; }
        Directory.CreateDirectory(to);
        foreach (var e in Directory.EnumerateFileSystemEntries(from)) Copy(e, System.IO.Path.Combine(to, System.IO.Path.GetFileName(e)));
    }

    /// <summary>A program just closed, or an antivirus reading a new file, can hold it for a moment: tried again for ten seconds.</summary>
    private static void Patiently(Action action)
    {
        for (var tries = 0; ; tries++)
        {
            try { action(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 40) { Thread.Sleep(250); }
        }
    }
}
