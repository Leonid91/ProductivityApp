namespace ProductivityApp.Host;

internal static class Program
{
    private const string InstanceName = @"Local\ProductivityApp.Finances";

    [STAThread]
    private static int Main(string[] args)
    {
        AppOptions options;
        try { options = AppOptions.Parse(args); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IndexOutOfRangeException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        // A new version started to take the place of the app: no window, nothing opened (see Updating.Install).
        if (options.InstallInto is not null) return Updating.Install(options);
        if (options.Uninstall) return Installing.Uninstall();
        if (options.After is { } setup) Updating.Ended(setup, TimeSpan.FromMinutes(1));
        // The first launch of this build writes its own short log (first-launch.txt), the whole run long.
        FirstLaunchLog.Start(options, args, "WebView2");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (FirstLaunchLog.Current is { Mirrored: false } first) first.Write("error: the app stopped: " + e.ExceptionObject, whole: true); };
        try
        {
            var code = Run(options, args);
            FirstLaunchLog.Current?.Write("exit code: " + code);
            return code;
        }
        finally { FirstLaunchLog.Current?.Dispose(); }
    }

    private static int Run(AppOptions options, string[] args)
    {

        // One window per data folder: a second launch brings the first one forward.
        using var mutex = new Mutex(true, InstanceName + (options.IsolatedRun ? "." + Environment.ProcessId : ""), out var first);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Activate" + (options.IsolatedRun ? "." + Environment.ProcessId : ""));
        if (!first)
        {
            activate.Set();
            return 0;
        }

        // Copies of earlier builds unpacked on drive C: are deleted in the background.
        new Thread(UnpackedCopies.RemoveOld) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();

        ApplicationConfiguration.Initialize();
        using var services = new AppServices(options.DataDir, $"version: {typeof(Program).Assembly.GetName().Version}\nexe: {Environment.ProcessPath}\nprocessId: {Environment.ProcessId}\nargs: {string.Join(' ', args)}\ndataDir: {options.DataDir}\nos: {Environment.OSVersion}\nruntime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        if (FirstLaunchLog.Current is { } firstLaunch) { services.Logs.Mirror = firstLaunch.Mirror; firstLaunch.Mirrored = true; }
        _ = Task.Run(services.Warm);
        Installing.TakePackageAnswers(services);
        options.SetupPlace = Installing.Place(options, services);
        if (options.SetupPlace is null) _ = Task.Run(Installing.KeepListed);
        Updating.CleanUp(options, services);
        Application.ThreadException += (_, e) => services.Log(e.Exception, "ui");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) services.Log(ex, "fatal"); };
        TaskScheduler.UnobservedTaskException += (_, e) => { services.Log(e.Exception, "task"); e.SetObserved(); };

        using var form = new MainForm(options, services);
        var watcher = new Thread(() =>
        {
            while (activate.WaitOne())
            {
                if (form.IsDisposed) return;
                services.Logs.Info("app", "SecondInstance", "a second launch asked this window to come forward");
                form.BeginInvoke(form.BringToFront2);
            }
        }) { IsBackground = true };
        watcher.Start();
        Application.Run(form);
        return 0;
    }
}
