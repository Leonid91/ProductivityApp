using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Host;

/// <summary>
/// The update of the app, asked for from the menu. The new version is downloaded into the data folder (updates/), checked,
/// unpacked, and started there without a window: it says it runs, this one closes, and it takes this one's place
/// (<see cref="Install"/>), starts the app again and waits until its page shows. A version that does not start is taken
/// away and the one before comes back, with the data as it was. The Debian package is installed by the system instead,
/// which asks for the person's password.
/// </summary>
internal sealed class Updating
{
    private const string Repository = "github.com/Leonid91/ProductivityApp";
    private const string PublishedAddress = "https://raw.githubusercontent.com/Leonid91/ProductivityApp/master/release/latest.json";

    /// <summary>Files of the updates folder through which the version put in place and the one putting it there speak.</summary>
    private const string RunsFile = "new-version-runs", ReadyFile = "app-ready", LogFile = "install.txt", BackupFolder = "backup", UnpackedFolder = "new";

    private const string DoesNotStart = "The new version does not start on this computer. Nothing was changed.";

    private readonly AppOptions _options;
    private readonly AppServices _services;
    private readonly IAppWindow _window;
    private readonly Action<string, long, long> _progress;
    private readonly InstalledApp? _app;
    private readonly AppUpdates _updates;
    private CancellationTokenSource? _cancel;
    private static bool _newsTold;

    private static OSPlatform System => OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Linux;
    private static Version Current => UpdateManifest.ThreeParts(typeof(Updating).Assembly.GetName().Version!);
    private static string FolderOf(AppOptions options) => Path.Combine(options.DataDir, "updates");
    private string Folder => FolderOf(_options);

    /// <param name="progress">Told how far an update is: its stage ("download" or "install"), bytes received and expected.</param>
    public Updating(AppOptions options, AppServices services, IAppWindow window, Action<string, long, long> progress)
    {
        _options = options;
        _services = services;
        _window = window;
        _progress = progress;
        _app = FindApp();
        var system = (_app ?? new InstalledApp(InstallKind.File, "")).SystemName(System, RuntimeInformation.ProcessArchitecture);
        var (address, key) = Source();
        _updates = new AppUpdates(address, key, Current, system);
        _updates.Progress += (received, total) => _progress("download", received, total);
    }

    /// <summary>The app running, as an update or the installation handles it (null for a build of the source).</summary>
    public static InstalledApp? FindApp()
    {
        var program = Environment.ProcessPath ?? "";
#if DEBUG || E2E
        // Automated checks on Windows of the way macOS and Linux are updated: a folder of files, replaced whole.
        if (Environment.GetEnvironmentVariable("PRODUCTIVITYAPP_UPDATE_AS_FOLDER") == "1") return new InstalledApp(InstallKind.Folder, Path.GetDirectoryName(program)!);
#endif
        return InstalledApp.Find(System, program, AppContext.BaseDirectory, File.Exists("/var/lib/dpkg/info/productivityapp.list"));
    }

    /// <summary>Where the versions are published, and the key they are signed with (automated checks: their own).</summary>
    private static (string Address, string Key) Source()
    {
#if DEBUG || E2E
        if (Environment.GetEnvironmentVariable("PRODUCTIVITYAPP_UPDATE_ADDRESS") is { Length: > 0 } address
            && Environment.GetEnvironmentVariable("PRODUCTIVITYAPP_UPDATE_KEY") is { Length: > 0 } key) return (address, File.ReadAllText(key));
#endif
        return (PublishedAddress, UpdateKey.Published);
    }

    public Task<UpdateStatus> CheckAsync() => _updates.CheckAsync();

    public void Cancel() => _cancel?.Cancel();

    /// <summary>Downloads the latest version and has it installed; the window then closes. False when the person cancelled.</summary>
    public async Task<bool> InstallAsync()
    {
        var app = _app ?? throw new UpdateException($"This copy of the app cannot replace itself. Download the new version from {Repository}.");
        if (app.Kind != InstallKind.Package && !app.CanReplace())
            throw new UpdateException($"The app cannot write to the folder it is in ({Path.GetDirectoryName(app.Path)}). Move it to another folder, or download the new version from {Repository}.");
        using var cancel = new CancellationTokenSource();
        if (Interlocked.CompareExchange(ref _cancel, cancel, null) is not null) throw new UpdateException("An update is already being installed.");
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            var (file, version) = await _updates.DownloadAsync(Folder, cancel.Token).ConfigureAwait(false);
            _progress("install", 0, 0);
            _services.Logs.Info("app", "Update", $"from: {Current}\nto: {version}\nkind: {app.Kind}\npath: {app.Path}\nfile: {file}");
            if (app.Kind == InstallKind.Package) await InstallPackageAsync(app, file).ConfigureAwait(false);
            else await StartNewVersionAsync(app, file).ConfigureAwait(false);
            _window.CloseWindow();
            return true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return false; }
        finally { _cancel = null; }
    }

    /// <summary>The new version, unpacked in the updates folder, started without a window: it waits for this app to close.</summary>
    private async Task StartNewVersionAsync(InstalledApp app, string file)
    {
        var next = app.Unpack(file, Path.Combine(Folder, UnpackedFolder));
        Process process;
        try { process = Start(next.Program, ["--install-update", app.Kind.ToString(), app.Path, "--replacing", Number(Environment.ProcessId), "--updated-from", Current.ToString(3), .. _options.Kept]); }
        catch (Win32Exception e) { throw new UpdateException(DoesNotStart, e); }
        using var _ = process;
        for (var waited = Stopwatch.StartNew(); !File.Exists(Path.Combine(Folder, RunsFile)); await Task.Delay(100).ConfigureAwait(false))
        {
            if (!process.HasExited && waited.Elapsed < TimeSpan.FromMinutes(2)) continue;
            if (!process.HasExited) process.Kill();
            throw new UpdateException(DoesNotStart);
        }
    }

    /// <summary>The Debian package, installed by the system: it asks for the password in its own window.</summary>
    private async Task InstallPackageAsync(InstalledApp app, string file)
    {
        var start = new ProcessStartInfo("pkexec") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "env", "DEBIAN_FRONTEND=noninteractive", "apt-get", "install", "-y", file }) start.ArgumentList.Add(a);
        try
        {
            using var install = Process.Start(start)!;
            var output = install.StandardOutput.ReadToEndAsync();
            var errors = install.StandardError.ReadToEndAsync();
            await install.WaitForExitAsync().ConfigureAwait(false);
            _services.Logs.Info("app", "Update.Package", $"exit code: {install.ExitCode}\n{await output.ConfigureAwait(false)}\n{await errors.ConfigureAwait(false)}");
            if (install.ExitCode is 126 or 127) throw new UpdateException("The system did not give permission to install the update. Nothing was changed.");
            if (install.ExitCode != 0) throw new UpdateException($"The system could not install the update (code {install.ExitCode}). The details were written to the log.");
        }
        catch (Win32Exception e)
        {
            throw new UpdateException($"This system has no way to ask for the password (pkexec). Download the new version from {Repository}.", e);
        }
        // The new version opens once this one has closed.
        using var _ = Start("/bin/sh", ["-c", "while kill -0 \"$0\" 2>/dev/null; do sleep 0.2; done; exec \"$@\"", Number(Environment.ProcessId), app.Program, "--updated-from", Current.ToString(3), .. _options.Kept]);
    }

    // ------------------------------------------------------------------------------------ after an update

    /// <summary>What the update that started this app did, for its page (once): the version before, or why it failed.</summary>
    public object? News()
    {
        if (_newsTold || (_options.UpdatedFrom ?? _options.UpdateFailed) is null) return null;
        _newsTold = true;
        return new { from = _options.UpdatedFrom, failed = _options.UpdateFailed };
    }

    /// <summary>The page shows: the version that put this one in place knows it works, and lets the one before go.</summary>
    public void Started()
    {
        if (_options.Installer is not null) File.WriteAllText(Path.Combine(Folder, ReadyFile), "");
    }

    /// <summary>In the background: what an update left (its files, the version before) is deleted once it has ended.</summary>
    public static void CleanUp(AppOptions options, AppServices services)
    {
#if DEBUG || E2E
        // Automated checks: a version put in place that does not start.
        if (options.Installer is not null && Environment.GetEnvironmentVariable("PRODUCTIVITYAPP_UPDATE_BREAKS") == "1") Environment.Exit(7);
#endif
        var folder = FolderOf(options);
        if (!Directory.Exists(folder)) return;
        // Started by the person while an update may still be going on: left to it.
        if (options is { Installer: null, UpdateFailed: null } && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < TimeSpan.FromMinutes(10)) return;
        new Thread(() =>
        {
            try
            {
                if (options.Installer is { } installer && !Ended(installer, TimeSpan.FromMinutes(5))) return;
                var log = Path.Combine(folder, LogFile);
                if (File.Exists(log)) services.Logs.Info("app", "Update.Installed", File.ReadAllText(log));
                FindApp()?.Clean();
                // Windows can hold a program for a moment after it ended.
                for (var tries = 0; ; tries++)
                {
                    try { Directory.Delete(folder, true); return; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20) { Thread.Sleep(500); }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Report("Updating.CleanUp", e); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
    }

    // ------------------------------------------------------------------------------------ the new version, without a window

    /// <summary>
    /// Run by the new version from the updates folder (--install-update): waits for the app to close, takes its place, starts it,
    /// and puts the version before back, with its data, when the new one does not start.
    /// </summary>
    public static int Install(AppOptions options)
    {
        var folder = FolderOf(options);
        var (kind, path) = options.InstallInto!.Value;
        var app = new InstalledApp(kind, path);
        var next = InstalledApp.Unpacked(kind, Path.Combine(folder, UnpackedFolder));
        void Note(string text) => File.AppendAllText(Path.Combine(folder, LogFile), DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + text + "\n");
        Note($"version {Current} replaces {options.UpdatedFrom} at {path}");
        File.WriteAllText(Path.Combine(folder, RunsFile), "");
        if (!Ended(options.Replacing, TimeSpan.FromMinutes(2)))
        {
            Note("the app did not close: nothing was changed");
            return 1;
        }
        var data = AppServices.DbFolderOf(options.DataDir);
        var backup = Path.Combine(folder, BackupFolder);
        try
        {
            CopyData(data, backup);
            app.ReplaceWith(next);
        }
        catch (Exception e)
        {
            Note("not installed, the version before is in its place: " + e);
            Restart(app, options, ["--update-failed", "The update was not installed: " + e.Message]);
            return 1;
        }
        Note("in place, starting it");
        using var started = Restart(app, options, ["--updated-from", options.UpdatedFrom ?? "", "--installer", Number(Environment.ProcessId)]);
        for (var waited = Stopwatch.StartNew(); !File.Exists(Path.Combine(folder, ReadyFile)); Thread.Sleep(100))
        {
            if (!started.HasExited)
            {
                if (waited.Elapsed < TimeSpan.FromMinutes(3)) continue;
                Note("its page has not shown after three minutes: left as it is");
                return 1;
            }
            // Closed by the person before its page showed.
            if (started.ExitCode == 0) break;
            Note($"it did not start (code {started.ExitCode}): the version before is put back, with its data");
            app.Restore(next);
            CopyData(backup, data);
            Restart(app, options, ["--update-failed", "The new version did not start. The version before was put back."]);
            return 1;
        }
        app.Clean();
        Note("started");
        return 0;
    }

    /// <summary>The database (with its journals, when it has any) from one folder to another; one there no longer is deleted.</summary>
    private static void CopyData(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var name in new[] { AppServices.DbFile, AppServices.DbFile + "-wal", AppServices.DbFile + "-shm" })
        {
            if (File.Exists(Path.Combine(from, name))) File.Copy(Path.Combine(from, name), Path.Combine(to, name), true);
            else File.Delete(Path.Combine(to, name));
        }
    }

    private static Process Restart(InstalledApp app, AppOptions options, string[] update) => Start(app.Program, [.. update, .. options.Kept]);

    public static Process Start(string program, string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program)! };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        return Process.Start(start)!;
    }

    public static bool Ended(int process, TimeSpan within)
    {
        try
        {
            using var p = Process.GetProcessById(process);
            return p.WaitForExit(within);
        }
        // No such process: it has ended.
        catch (ArgumentException) { return true; }
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
