namespace ProductivityApp.Host;

/// <summary>Command line switches. Without any, the app opens normally with its data in the user's local app data.</summary>
internal sealed class AppOptions
{
    /// <summary>--data-dir &lt;folder&gt;: keep the database somewhere else (tests use a throw-away folder).</summary>
    public string DataDir { get; init; } = DefaultDataDir;

    /// <summary>--offscreen: run without ever showing a window on screen (automated checks).</summary>
    public bool Offscreen { get; init; }

    /// <summary>--size WxH: window size in pixels, mostly for screenshots.</summary>
    public Size? Size { get; init; }

    /// <summary>--capture &lt;file.png&gt;: save a picture of the interface once it is ready, then quit.</summary>
    public string? Capture { get; init; }

    /// <summary>--cdp-port &lt;port&gt;: debug builds only, lets automated checks drive the interface.</summary>
    public int? CdpPort { get; init; }

    /// <summary>--dev-url &lt;url&gt;: debug builds only, load the interface from the Vite dev server.</summary>
    public string? DevUrl { get; init; }

    /// <summary>--install-update &lt;kind&gt; &lt;path&gt;: this program is a new version, unpacked beside the data, that takes the place of the app at this path.</summary>
    public (ProductivityApp.Finance.Services.InstallKind Kind, string Path)? InstallInto { get; init; }

    /// <summary>--replacing &lt;process&gt;: the app to wait for before it is replaced.</summary>
    public int Replacing { get; init; }

    /// <summary>--updated-from &lt;version&gt;: the version an update has just replaced (said to the person once).</summary>
    public string? UpdatedFrom { get; init; }

    /// <summary>--update-failed &lt;why&gt;: an update was not installed (said to the person once).</summary>
    public string? UpdateFailed { get; init; }

    /// <summary>--installer &lt;process&gt;: the new version that put this one in place, and waits to know it started.</summary>
    public int? Installer { get; init; }

    /// <summary>--setup, --no-setup: this start installs the app, or does not (null: its file says; see Installing).</summary>
    public bool? Setup { get; init; }

    /// <summary>Where this start installs the app, found once the data is open (null: the app itself opens).</summary>
    public ProductivityApp.Finance.Services.InstalledApp? SetupPlace { get; set; }

    /// <summary>--after &lt;process&gt;: opens once that process has ended (the installation that started this one).</summary>
    public int? After { get; init; }

    /// <summary>--uninstall: removes the installed app (see Installing).</summary>
    public bool Uninstall { get; init; }

    /// <summary>The switches other than an update's own: kept when an update starts the app again.</summary>
    public IReadOnlyList<string> Kept { get; init; } = [];

    public static string DefaultDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProductivityApp", "Finances");

    public bool IsolatedRun => Offscreen || Capture is not null || DataDir != DefaultDataDir;

    public static AppOptions Parse(string[] args)
    {
        string? dataDir = null, capture = null, devUrl = null;
        int? port = null;
        Size? size = null;
        var offscreen = false;
        (ProductivityApp.Finance.Services.InstallKind, string)? into = null;
        string? updatedFrom = null, updateFailed = null;
        int? replacing = null, installer = null;
        int? after = null;
        bool? setup = null;
        var uninstall = false;
        var kept = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var at = i;
            var own = args[i] is "--install-update" or "--replacing" or "--updated-from" or "--update-failed" or "--installer"
                or "--setup" or "--no-setup" or "--after" or "--uninstall";
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--data-dir": dataDir = Path.GetFullPath(Next()); break;
                case "--offscreen": offscreen = true; break;
                case "--capture": capture = Path.GetFullPath(Next()); break;
                case "--install-update": into = (Enum.Parse<ProductivityApp.Finance.Services.InstallKind>(Next()), Path.GetFullPath(Next())); break;
                case "--replacing": replacing = int.Parse(Next()); break;
                case "--updated-from": updatedFrom = Next(); break;
                case "--update-failed": updateFailed = Next(); break;
                case "--installer": installer = int.Parse(Next()); break;
                case "--setup": setup = true; break;
                case "--no-setup": setup = false; break;
                case "--after": after = int.Parse(Next()); break;
                case "--uninstall": uninstall = true; break;
                case "--size":
                    var parts = Next().Split('x');
                    size = new Size(int.Parse(parts[0]), int.Parse(parts[1]));
                    break;
#if DEBUG || E2E
                case "--cdp-port": port = int.Parse(Next()); break;
                case "--dev-url": devUrl = Next(); break;
#endif
                default: throw new ArgumentException($"Unknown option {args[i]}.");
            }
            // A folder as its full path: the app started again may be in another folder.
            if (args[at] == "--data-dir") kept.AddRange(["--data-dir", dataDir!]);
            else if (!own) kept.AddRange(args[at..(i + 1)]);
        }
        return new AppOptions { DataDir = dataDir ?? DefaultDataDir, Offscreen = offscreen, Capture = capture, Size = size, CdpPort = port, DevUrl = devUrl,
            InstallInto = into, Replacing = replacing ?? 0, UpdatedFrom = updatedFrom, UpdateFailed = updateFailed, Installer = installer, Kept = kept,
            Setup = setup, After = after, Uninstall = uninstall };
    }
}
