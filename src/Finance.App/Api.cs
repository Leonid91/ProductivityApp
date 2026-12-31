using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Reports;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Host;

/// <summary>Everything the interface can ask the engine. Each method takes and returns plain JSON.</summary>
internal static class Api
{
    public static void Register(Bridge b, AppServices s, IAppWindow window, AppOptions options, bool nonClientRegions, bool nativeFrame)
    {
        var updating = new Updating(options, s, window, (stage, received, total) => b.Emit("updates.progress", new { stage, received, total }));
        // ------------------------------------------------------------ app & window
        b.Register("app.init", _ => new
        {
            // What an update that has just ended did, said once.
            update = updating.News(),
            version = typeof(Api).Assembly.GetName().Version?.ToString(3),
            settings = s.Settings(),
            categories = CategoryList(),
            tags = TagList(s),
            dateFormats = Formatting.DateFormats,
            regions = RegionPreset.All,
            // This start installs the app: only the steps are shown (see Installing).
            installing = options.SetupPlace is not null,
            ocrAvailable = Finance.Pdf.PdfReader.OcrAvailable,
            nonClientRegions,
            // macOS and Linux: the system's own title bar and edges (the interface draws none).
            nativeFrame,
            platform = OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "windows",
            maximized = window.Maximized,
            dataFolder = s.DbFolder,
            logFile = s.Logs.FilePath,
            firstLaunch = FirstLaunchLog.Current is not null,
        });
        b.Register("app.ready", _ => { updating.Started(); return null; });
        // First launch of a build: what the interface drew, a few seconds after it started (its first-launch log).
        b.Register("app.drawn", p => { FirstLaunchLog.Current?.Write("interface drawn: " + p.GetRawText()); return null; });
        b.Register("window.minimize", _ => { window.Minimize(); return null; });
        b.Register("window.toggleMaximize", _ => { window.ToggleMaximize(); return new { maximized = window.Maximized }; });
        b.Register("window.close", _ => { window.CloseWindow(); return null; });
        b.Register("window.drag", _ => { window.StartDrag(); return null; });
        b.Register("window.resize", p => { window.StartResize(p.Get<string>("edge")); return null; });

        b.Register("settings.set", p =>
        {
            var key = p.Get<string>("key");
            s.SetSetting(key, p.Get<string>("value"));
            if (key == "ratesSource") s.RatesChanged();
            if (key == "theme") window.ApplyTheme(s.Setting("theme") == "dark");
            return s.Settings();
        });

        // The installation steps finished (the region and what goes with it); the settings back.
        b.Register("setup.finish", p =>
        {
            s.FinishSetup(p.Get<SetupChoice>("choice"));
            return s.Settings();
        });
        // The same at the end of an installation: the app is put in its place and opens, then this window closes.
        b.RegisterBackground("setup.install", p =>
        {
            Installing.Install(options, s, window, options.SetupPlace ?? throw new InvalidOperationException("The app is already installed."), p.Get<SetupChoice>("choice"));
            return Task.FromResult<object?>(null);
        });

        // ------------------------------------------------------------ updates of the app
        // The latest published version, beside the one in use.
        b.RegisterBackground("updates.check", async _ => await updating.CheckAsync());
        // Downloads and installs it (updates.progress says how far it is), then the window closes and the new version opens.
        b.RegisterBackground("updates.install", async _ => new { installed = await updating.InstallAsync() });
        b.Register("updates.cancel", _ => { updating.Cancel(); return null; });

        // ------------------------------------------------------------ periods
        // Without a currency: every bank (the periods and the calendar); with one: only the operations in it.
        b.Register("periods.index", p => s.Summaries.Index(p.Opt<string>("currency")));
        // first: only the latest operations of each bank (a long period shows at once; see periods.operations).
        b.Register("periods.report", p =>
        {
            var report = ReportFrom(p, s);
            return p.Opt<int?>("first") is { } first and > 0 ? report.Listing(first) : report;
        });
        // The older operations of a bank of a long period, from one place to another (the report is kept: not made again).
        b.Register("periods.operations", p => ReportFrom(p, s).Slice(p.Get<string>("bank"), p.Get<int>("start"), p.Get<int>("end")));

        // ------------------------------------------------------------ holidays
        // The calendars of Definitions > Holidays, with the number of holidays of this year each one holds.
        b.Register("holidays.calendars", _ => s.Holidays.Views());
        // The calendars every database starts with (the choices offered for a new line).
        b.Register("holidays.presets", _ => HolidayCalendar.Defaults);
        b.Register("holidays.save", p =>
        {
            var saved = s.Holidays.SaveCalendar(p.Opt<string>("id"), p.Get<string>("location"), p.Get<string>("url"), p.Opt<string>("parent"));
            return new { id = saved.Id, calendars = s.Holidays.Views() };
        });
        // The holidays of a year in the checked calendars together, each day once.
        b.Register("holidays.total", p => { var year = p.Opt<int?>("year") ?? DateTime.Today.Year; return new { year, total = s.Holidays.TotalHolidays(year) }; });
        b.Register("holidays.setActive", p => { s.Holidays.SetActive(p.Get<string>("id"), p.Get<bool>("active")); return s.Holidays.Views(); });
        b.Register("holidays.remove", p => { s.Holidays.RemoveCalendar(p.Get<string>("id")); return s.Holidays.Views(); });
        // Downloads a calendar again, which checks its address too.
        b.RegisterBackground("holidays.update", async p => await s.Holidays.UpdateAsync(p.Get<string>("id")));
        // Every calendar downloaded again now (the Refresh button): today's copy replaces today's, the day before stays.
        b.RegisterBackground("holidays.refresh", async _ =>
        {
            var updated = await s.Holidays.UpdateAllAsync(force: true);
            return new { updated, calendars = s.Holidays.Views() };
        });
        // Every calendar is downloaded again about once a month (checked at start and every hour). Says whether a checked one changed.
        b.RegisterBackground("holidays.ensure", async _ => new { updated = await s.Holidays.UpdateAllAsync(force: false) });
        // The holidays of the checked calendars over a period (the calendar page).
        b.Register("holidays.list", p => s.Holidays.List(ParseDate(p.Get<string>("from")), ParseDate(p.Get<string>("to"))));

        // ------------------------------------------------------------ exchange rates
        b.Register("rates.status", _ => s.Rates.Status());
        // Downloads a source's rates again (the chosen one by default); this checks its address too.
        b.RegisterBackground("rates.update", async p =>
        {
            var status = await s.Rates.UpdateAsync(p.Opt<string>("id"));
            s.RatesChanged();
            return status;
        });
        // The sources the person defined (Definitions > Exchange rates): name and address of the file of rates.
        b.Register("rates.sources", _ => s.Rates.Views());
        // The currencies of the rates in use, and the rate of one currency in another day by day (the calendar).
        b.Register("rates.currencies", _ => s.Rates.Currencies());
        b.Register("rates.pair", p => s.Rates.Daily(p.Get<string>("from"), p.Get<string>("to"), ParseDate(p.Get<string>("start")), ParseDate(p.Get<string>("end"))));
        // The central banks whose files the app reads (the choices of a new line of the table).
        b.Register("rates.banks", _ => CentralBank.All);
        b.Register("rates.saveSource", p =>
        {
            var saved = s.Rates.SaveSource(p.Opt<string>("id"), p.Opt<string>("format"), p.Get<string>("url"));
            return new { id = saved.Id, sources = s.Rates.Views() };
        });
        b.Register("rates.removeSource", p => { s.Rates.RemoveSource(p.Get<string>("id")); return s.Rates.Views(); });
        // Every source downloaded again now (the Refresh button): today's copy replaces today's, the day before stays.
        b.RegisterBackground("rates.refresh", async _ =>
        {
            var updated = await s.Rates.UpdateAllAsync(force: true);
            if (updated) s.RatesChanged();
            return new { updated, sources = s.Rates.Views() };
        });
        // Every source is downloaded again once a day (checked at start and at each new day). Says whether the rates in use changed.
        b.RegisterBackground("rates.ensure", async p =>
        {
            var updated = await s.Rates.UpdateInUseAsync(force: false);
            if (updated) s.RatesChanged();
            // The banks not in use follow: on a slow connection the page does not wait for them.
            _ = s.Rates.UpdateOthersAsync(force: false);
            return new { updated, status = s.Rates.Status() };
        });
        b.Register("periods.summary", p => s.Summaries.Summarize(
            ParseDate(p.Get<string>("from")), ParseDate(p.Get<string>("to")),
            p.Opt<Granularity?>("granularity") ?? Granularity.Month,
            p.Opt<string>("currency") ?? s.Setting("currency")));

        // ------------------------------------------------------------ operations
        b.Register("tx.setCategory", p => new { changed = s.Transactions.SetCategory(p.Get<long>("id"), p.Get<string>("categoryId"), p.Opt<bool?>("allOfBrand") ?? true) });
        b.Register("tx.setBrand", p => new { changed = s.Transactions.SetBrand(p.Get<long>("id"), p.Get<string>("brand")) });
        // An operation as its bank wrote it (the periods show it converted to the display currency): what is edited.
        b.Register("tx.get", p => s.Db.AllTransactions().FirstOrDefault(t => t.Id == p.Get<long>("id")) is { } tx
            ? SummaryService.View(tx, s.Db.TagIndex()) : throw new ArgumentException("This operation no longer exists."));
        b.Register("tx.create", p => s.Transactions.Create(p.Get<TransactionInput>("input")));
        // While an operation is entered: how many identical ones the day already has (a warning, never a refusal).
        b.Register("tx.sameOnDay", p => new
        {
            count = s.Transactions.SameOnDay(p.Get<string>("date"), p.Get<decimal>("amount"), p.Get<string>("brand"), p.Opt<long?>("accountId"), p.Opt<long?>("except"),
                p.Opt<bool?>("transfer") ?? false),
        });
        // A transfer from account to account: what is edited, and its two sides chosen in place in the table.
        b.Register("tx.transfer", p => s.Transactions.Transfer(p.Get<long>("id")));
        b.Register("tx.setEnds", p => s.Transactions.SetEnds(p.Get<long>("id"), p.Get<TransferEnds>("ends")));
        // What an amount is in another currency on a day (null: no rate known).
        b.Register("tx.convert", p => new
        {
            amount = s.Transactions.Convert?.Invoke(p.Get<decimal>("amount"), p.Get<string>("from"), p.Get<string>("to"), ParseDate(p.Get<string>("date"))) is { } v
                ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : (decimal?)null,
        });
        b.Register("tx.update", p => s.Transactions.Update(p.Get<long>("id"), p.Get<TransactionInput>("input"), p.Opt<bool?>("allOfBrand") ?? true));
        b.Register("tx.delete", p => { s.Transactions.Delete(p.Get<long>("id")); return null; });

        // ------------------------------------------------------------ brands & dictionary
        b.Register("brands.list", _ => Brands(s));
        // A brand renamed everywhere (its operations and what was learned for it).
        b.Register("brands.rename", p => new { changed = s.Transactions.RenameBrand(p.Get<string>("from"), p.Get<string>("to")) });
        b.Register("brands.setCategory", p => new { changed = s.Transactions.SetBrandCategory(p.Get<string>("brand"), p.Get<string>("categoryId")) });
        // Forgets every correction learned for a brand (its wordings and its category).
        b.Register("brands.forget", p =>
        {
            s.Db.DeleteBrandRules(p.Get<string>("brand"));
            return new { changed = s.Transactions.ReapplyRules() };
        });

        // ------------------------------------------------------------ categories
        b.Register("categories.create", p =>
        {
            s.Categories.Create(p.Get<string>("name"), p.Opt<string>("parentId"), p.Opt<CategoryKind?>("kind") ?? CategoryKind.Expense, p.Opt<string>("color"));
            return CategoryList();
        });
        b.Register("categories.update", p =>
        {
            s.Categories.Update(p.Get<string>("id"), p.Get<string>("name"), p.Opt<string>("parentId"), p.Opt<string>("color"));
            return CategoryList();
        });
        b.Register("categories.delete", p => { s.Categories.Delete(p.Get<string>("id")); return CategoryList(); });

        // ------------------------------------------------------------ tags
        b.Register("tags.list", _ => TagList(s));
        b.Register("tags.create", p => { s.Tags.Create(p.Get<string>("name"), p.Opt<string>("color")); return TagList(s); });
        b.Register("tags.update", p => { s.Tags.Update(p.Get<long>("id"), p.Get<string>("name"), p.Opt<string>("color")); return TagList(s); });
        b.Register("tags.delete", p => { s.Tags.Delete(p.Get<long>("id")); return TagList(s); });
        b.Register("tags.setForOperation", p => { s.Tags.SetOperationTags(p.Get<long>("id"), p.Get<long[]>("tagIds")); return TagList(s); });
        b.Register("tags.setForCategory", p => { s.Tags.SetCategoryTags(p.Get<string>("categoryId"), p.Get<long[]>("tagIds")); return TagList(s); });

        // ------------------------------------------------------------ banks
        b.Register("banks.list", _ => s.Db.Banks());
        // The banks read by themselves, by country (Settings > Information): a JSON file the person changes with the pencils.
        b.Register("banks.supported", _ => s.Supported.All());
        b.Register("banks.supportedSave", p => s.Supported.Update(p.Get<string>("country"), p.Get<string>("name"), p.Get<SupportedBank>("bank")));
        b.Register("banks.save", p =>
        {
            var bank = p.Get<Bank>("bank");
            bank.Name = bank.Name.Trim();
            bank.Country = bank.Country.Trim();
            if (bank.Name.Length is 0 or > 80) throw new ArgumentException("The bank name must be 1 to 80 characters.");
            if (bank.Currency.Length != 3 || !bank.Currency.All(char.IsAsciiLetterUpper)) throw new ArgumentException("A currency is a three-letter code such as CAD.");
            var before = s.Db.Banks().FirstOrDefault(x => x.Id == bank.Id);
            if (before is null) bank.Id = s.Db.AddBank(bank);
            else s.Db.UpdateBank(bank);
            // How cards and movements are read depends on the banking system.
            if (before is not null && before.System != bank.System) s.Transactions.ReapplyRules();
            return s.Db.Banks();
        });
        b.Register("banks.delete", p =>
        {
            // An account is always at a bank: a bank with accounts stays until they are deleted.
            var id = p.Get<long>("id");
            if (s.Db.Accounts().Any(a => a.BankId == id)) throw new ArgumentException("This bank still has accounts: delete them first (Bank Configuration).");
            s.Db.DeleteBank(id);
            return s.Db.Banks();
        });

        // ------------------------------------------------------------ accounts & statements
        b.Register("accounts.list", _ => s.Db.Accounts());
        // The money held now (top of the window), in the display currency, with what keeps it from being exact.
        b.Register("accounts.held", _ => MoneyHeld.Compute(s.Db.Accounts(), s.Db.Statements(), s.Db.AllTransactions(), s.Setting("currency"),
            DateOnly.FromDateTime(DateTime.Today), (amount, from, to, day) => s.Rates.Convert(amount, from, to, day)?.Amount, s.Db.TypedCash()));
        // An amount of "Transfers over time" typed by hand, in the currency it was shown in (no amount: back to the one worked out).
        b.Register("accounts.setCash", p =>
        {
            s.Summaries.SetCash(p.Get<long>("id"), ParseDate(p.Get<string>("from")), ParseDate(p.Get<string>("to")), p.Get<bool>("atEnd"), p.Opt<decimal?>("amount"), p.Get<string>("currency"), s.Rates);
            return null;
        });
        b.Register("accounts.setNet", p =>
        {
            s.Summaries.SetNet(p.Get<long>("id"), ParseDate(p.Get<string>("from")), ParseDate(p.Get<string>("to")), p.Opt<decimal?>("amount"), p.Get<string>("currency"));
            return null;
        });
        b.Register("accounts.add", p =>
        {
            // An account added by hand, at one of the person's banks (Settings > Bank Configuration).
            var bankId = p.Get<long>("bankId");
            var bank = s.Db.Banks().FirstOrDefault(x => x.Id == bankId) ?? throw new ArgumentException("Unknown bank.");
            var name = p.Get<string>("name").Trim();
            if (name.Length is 0 or > 80) throw new ArgumentException("The account name must be 1 to 80 characters.");
            var currency = p.Opt<string>("currency") ?? bank.Currency;
            if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) throw new ArgumentException("A currency is a three-letter code such as CAD.");
            if (s.Db.Accounts().Any(a => a.BankId == bankId && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"{bank.Name} already has an account named {name}.");
            var account = new Account { Name = name, Currency = currency, Kind = p.Opt<AccountKind?>("kind") ?? AccountKind.Bank, Bank = bank.Name, BankId = bankId };
            account.Id = s.Db.AddAccount(account);
            return s.Db.Accounts().First(a => a.Id == account.Id);
        });
        b.Register("accounts.update", p =>
        {
            var a = s.Db.Accounts().FirstOrDefault(x => x.Id == p.Get<long>("id")) ?? throw new KeyNotFoundException("This account no longer exists.");
            var name = p.Get<string>("name").Trim();
            if (name.Length is 0 or > 80) throw new ArgumentException("The account name must be 1 to 80 characters.");
            a.Name = name;
            var reread = false;
            if (p.Opt<AccountKind?>("kind") is { } kind && kind != a.Kind) { a.Kind = kind; reread = true; }
            if (p.Opt<string>("currency") is { } currency)
            {
                if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) throw new ArgumentException("A currency is a three-letter code such as CAD.");
                a.Currency = currency;
            }
            if (p.Opt<long?>("bankId") is { } bankId && bankId != a.BankId)
            {
                if (!s.Db.Banks().Any(x => x.Id == bankId)) throw new ArgumentException("Unknown bank.");
                a.BankId = bankId;
                reread = true;
            }
            s.Db.UpdateAccount(a);
            if (reread) s.Transactions.ReapplyRules();
            return a;
        });
        b.Register("accounts.delete", p => { s.Db.DeleteAccount(p.Get<long>("id")); s.Transactions.ReapplyRules(); return null; });
        b.Register("statements.list", _ =>
        {
            var accounts = s.Db.Accounts().ToDictionary(a => a.Id);
            var banks = s.Db.Banks().ToDictionary(x => x.Id);
            return s.Db.Statements().Select(st => new
            {
                bankId = accounts.GetValueOrDefault(st.AccountId)?.BankId,
                bank = accounts.GetValueOrDefault(st.AccountId)?.BankId is { } bid ? banks.GetValueOrDefault(bid)?.Name : null,
                st.Id, st.AccountId, account = accounts.GetValueOrDefault(st.AccountId)?.Name ?? "", st.FileName,
                periodStart = st.PeriodStart?.ToString("yyyy-MM-dd"), periodEnd = st.PeriodEnd?.ToString("yyyy-MM-dd"),
                st.OpeningBalance, st.ClosingBalance, st.Verified, st.Method, importedAt = st.ImportedAt.ToString("O"), st.TransactionCount,
                currency = accounts.GetValueOrDefault(st.AccountId)?.Currency ?? "",
            });
        });
        b.Register("statements.delete", p => { s.Db.DeleteStatement(p.Get<long>("id")); s.Transactions.ReapplyRules(); return null; });

        // ------------------------------------------------------------ import
        b.RegisterBackground("import.parseFile", async p =>
        {
            var path = p.Get<string>("path");
            if (!File.Exists(path)) throw new FileNotFoundException("This file no longer exists.");
            if (new FileInfo(path).Length > 60 * 1024 * 1024) throw new InvalidDataException("This file is larger than 60 MB.");
            if (!ImportService.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                throw new InvalidDataException("This file is not a statement the app can read: PDF, picture, CSV, Excel, OpenDocument, Word, OFX, QFX, QBO or QIF.");
            var draft = await s.Imports.ParseAsync(Path.GetFileName(path), await File.ReadAllBytesAsync(path));
            return WithOthers(draft, s);
        });
        b.RegisterBackground("import.parseBytes", async p =>
        {
            var name = p.Get<string>("name");
            var bytes = Convert.FromBase64String(p.Get<string>("base64"));
            if (bytes.Length > 60 * 1024 * 1024) throw new InvalidDataException("This file is larger than 60 MB.");
            var draft = await s.Imports.ParseAsync(Path.GetFileName(name), bytes);
            return WithOthers(draft, s);
        });
        // The person says which account the file belongs to (or the type of a new account); nothing is guessed.
        b.RegisterBackground("import.choose", p =>
        {
            var id = p.Get<Guid>("draftId");
            return Task.FromResult<object?>(DraftView(s.Imports.Choose(id, p.Opt<long?>("accountId"), p.Opt<AccountKind?>("kind"), p.Opt<long?>("bankId"), p.Opt<DateFormat?>("dateFormat")), s));
        });
        b.Register("import.commit", p => s.Imports.Commit(new CommitRequest(
            p.Get<Guid>("draftId"), p.Opt<long?>("accountId"), p.Opt<string>("newAccountName"),
            p.Get<string>("currency"), p.Opt<AccountKind?>("kind"), p.Opt<List<DraftEdit>>("edits") ?? [],
            p.Opt<long?>("bankId"), p.Opt<string>("newBankName"))));
        b.Register("import.discard", p => { s.Imports.Discard(p.Get<Guid>("draftId")); return null; });
        b.RegisterBackground("import.page", async p =>
        {
            var id = p.Get<Guid>("draftId");
            var draft = s.Imports.Get(id) ?? throw new KeyNotFoundException("This import is no longer open.");
            var index = p.Get<int>("page");
            if (index < 0 || index >= draft.Pages.Count) throw new ArgumentException("No such page.");
            var width = (uint)Math.Clamp(p.Opt<int?>("width") ?? 1400, 400, 3000);
            var png = await s.Imports.RenderPageAsync(id, index, width);
            var page = draft.Pages[index];
            return new
            {
                png = Convert.ToBase64String(png),
                widthPt = page.Width,
                heightPt = page.Height,
                pageCount = draft.Pages.Count,
                fromOcr = page.FromOcr,
            };
        });
        b.RegisterBackground("import.preview", p =>
        {
            var id = p.Get<Guid>("draftId");
            var template = p.Opt<BankTemplate>("template");
            return Task.FromResult<object?>(DraftView(s.Imports.Reparse(id, template), s));
        });

        // ------------------------------------------------------------ templates
        b.Register("templates.list", _ => s.Db.Templates());
        b.Register("templates.save", p =>
        {
            var t = p.Get<BankTemplate>("template");
            t.Name = t.Name.Trim();
            t.MatchText = t.MatchText.Trim();
            if (t.Name.Length is 0 or > 80) throw new ArgumentException("Give the template a name.");
            if (t.MatchText.Length < 3) throw new ArgumentException("The recognition text must be at least 3 characters.");
            if (!t.Columns.Any(c => c.Role == ColumnRole.Date)) throw new ArgumentException("Mark the date column.");
            if (!t.Columns.Any(c => c.Role is ColumnRole.Debit or ColumnRole.Credit or ColumnRole.Amount)) throw new ArgumentException("Mark at least one amount column.");
            t.Id = s.Db.SaveTemplate(t);
            return t;
        });
        b.Register("templates.delete", p => { s.Db.DeleteTemplate(p.Get<long>("id")); return null; });

        // ------------------------------------------------------------ files (in-app browser, no system dialogs)
        b.Register("fs.places", _ => Places());
        b.RegisterBackground("fs.list", p => Task.FromResult<object?>(ListFolder(p.Get<string>("path"), p.Opt<bool?>("foldersOnly") ?? false)));
        b.Register("shell.open", p =>
        {
            var path = p.Get<string>("path");
            if (!File.Exists(path) || !path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException("The report is no longer there.");
            // Only reports this app wrote can be opened from the interface.
            var reports = s.Setting("reportsFolder") is { Length: > 0 } rf ? rf : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(reports), StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Only reports can be opened.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return null;
        });
        b.Register("shell.reveal", p =>
        {
            var path = p.Get<string>("path");
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("It is no longer there.");
            Reveal(path);
            return null;
        });

        // ------------------------------------------------------------ reports
        b.Register("report.defaults", p =>
        {
            var report = ReportFrom(p, s);
            return new { folder = ReportsFolder(s), fileName = ReportBuilder.FileName(report.Global) };
        });
        b.RegisterBackground("report.export", p =>
        {
            var report = ReportFrom(p, s);
            var folder = p.Opt<string>("folder") is { Length: > 0 } f ? f : ReportsFolder(s);
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("This folder does not exist.");
            var name = p.Opt<string>("fileName") is { Length: > 0 } n ? n.Trim() : ReportBuilder.FileName(report.Global);
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException(OperatingSystem.IsWindows() ? "The file name contains characters Windows does not allow." : "The file name contains characters a file name cannot hold.");
            if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name += ".pdf";
            var path = Path.Combine(folder, name);
            using var amounts = Formatting.WriteAmounts(s.Setting("amountFormat"));
            var pdf = ReportBuilder.Build(report, s.Setting("dateFormat"), DateTime.Now, ReportOptions(s),
                p.Opt<ReportBuilder.Parts>("parts"), p.Opt<string>("timelineSvg"));
            File.WriteAllBytes(path, pdf);
            s.Db.SetSetting("reportsFolder", folder);
            return Task.FromResult<object?>(new { path });
        });

        // ------------------------------------------------------------ data
        b.Register("data.eraseAll", _ => { s.Db.EraseAll(); return null; });
        b.Register("data.moveDatabase", p => { s.MoveDatabase(p.Get<string>("folder")); return new { dataFolder = s.DbFolder }; });

        // ------------------------------------------------------------ logs
        // A page of the log, newest entry first (page 0: the latest).
        b.RegisterBackground("logs.read", p =>
        {
            var (total, entries) = s.Logs.Read(p.Opt<int?>("page") ?? 0, p.Opt<int?>("size") ?? 100);
            return Task.FromResult<object?>(new { total, entries, file = s.Logs.FilePath });
        });
        // What the person did in the window (clicks, keys, changes, scrolls, drops, pages opened, messages shown), sent in small batches.
        b.Register("logs.write", p =>
        {
            var entries = p.Get<List<WindowEntry>>("entries");
            if (entries.Count > 100_000) throw new ArgumentException("Too many entries.");
            foreach (var e in entries)
            {
                var level = e.Level is { } l && ActionLog.Levels.Contains(l) ? l : "info";
                var source = e.Source is "you" or "app" ? e.Source : "app";
                var time = e.At > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(e.At).LocalDateTime : DateTime.Now;
                // The window's own call stack: where in the interface the entry was written.
                s.Logs.WriteWithStack(level, source, e.Action ?? "", time, e.Stack ?? "", e.Detail ?? "");
            }
            return null;
        });
        // One entry in full (a page of the log cuts long ones).
        b.RegisterBackground("logs.entry", p => Task.FromResult<object?>(s.Logs.ReadEntry(p.Get<long>("n")) ?? throw new KeyNotFoundException("This entry is no longer in the log.")));
        // The Logs page opened (on: true) or closed: told of new entries only while it is open.
        b.Register("logs.watch", p => { s.Logs.Watched = p.Get<bool>("on"); return null; });
        b.Register("logs.clear", _ => { s.Logs.Clear(); return null; });
        b.Register("logs.move", p => { s.Logs.MoveTo(p.Get<string>("folder")); return new { logFile = s.Logs.FilePath }; });
    }

    private sealed record WindowEntry(long At, string? Level, string? Source, string? Action, string? Detail, string? Stack);

    private static DateOnly ParseDate(string s) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new ArgumentException("Invalid date.");

    /// <summary>The period of a report: every bank, then all of them in the global currency.</summary>
    private static PeriodReport ReportFrom(JsonElement p, AppServices s) => s.Summaries.Report(
        ParseDate(p.Get<string>("from")), ParseDate(p.Get<string>("to")),
        p.Opt<Granularity?>("granularity") ?? Granularity.Month, s.Setting("currency"), s.Rates, s.Holidays, s.Gross());

    private static ReportBuilder.Options ReportOptions(AppServices s) => new(
        PieShowAll: s.Setting("pieShowAllCategories") != "false",
        BrandPieShowAll: s.Setting("pieShowAllBrands") == "true",
        Transfers: s.Setting("periodTransfers"),
        TopLevelCategories: s.Setting("chartsTopLevel") != "false");

    private static string ReportsFolder(AppServices s)
    {
        var saved = s.Setting("reportsFolder");
        if (saved.Length > 0 && Directory.Exists(saved)) return saved;
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    /// <summary>A draft, and the drafts of the other accounts of the same file.</summary>
    private static object WithOthers(ImportDraft d, AppServices s)
    {
        var view = JsonSerializer.SerializeToElement(DraftView(d, s), Bridge.Json);
        if (d.Others.Count == 0) return view;
        var node = System.Text.Json.Nodes.JsonObject.Create(view)!;
        node["others"] = JsonSerializer.SerializeToNode(d.Others.Select(o => DraftView(o, s)).ToList(), Bridge.Json);
        return node;
    }

    private static object DraftView(ImportDraft d, AppServices s)
    {
        var p = d.Parse;
        return new
        {
            id = d.Id,
            d.FileName,
            d.AlreadyImported,
            status = p.Status,
            p.Difference,
            p.ComputedClosing,
            opening = p.OpeningBalance,
            closing = p.ClosingBalance,
            closingDay = p.ClosingDay?.ToString("yyyy-MM-dd"),
            periodStart = p.PeriodStart?.ToString("yyyy-MM-dd"),
            periodEnd = p.PeriodEnd?.ToString("yyyy-MM-dd"),
            p.Currency,
            kind = d.Kind,
            deferredCard = d.DeferredCard,
            accountId = d.AccountId,
            p.Bank,
            p.Last4,
            p.Method,
            p.UsedOcr,
            p.Profile,
            p.NewestFirst,
            p.ZeroRowsSkipped,
            p.DateOrder,
            dateFormat = d.DateFormat,
            dateFormatMismatch = p.DateFormatMismatch,
            rowChecks = p.RowBalanceChecks,
            rowMismatches = p.RowBalanceMismatches,
            defaultAccountName = ImportService.DefaultAccountName(p, d.ChosenBank),
            // The bank of the list whose name the statement shows, if any.
            suggestedBankId = p.Bank is null ? null : s.Db.Banks().FirstOrDefault(x => x.Name.Contains(p.Bank, StringComparison.OrdinalIgnoreCase)
                || p.Bank.Contains(x.Name, StringComparison.OrdinalIgnoreCase))?.Id,
            template = d.Template,
            columns = p.Columns,
            pageCount = d.Pages.Count,
            suggestedMatch = SuggestMatch(p.FirstPageText, p.Bank),
            rows = d.Rows.Select(r => new
            {
                r.Index, date = r.Date.ToString("yyyy-MM-dd"), r.Label, r.Amount, r.Balance, r.Brand, r.CategoryId,
                brandSource = r.BrandSource.ToString(), categorySource = r.CategorySource.ToString(), r.Duplicate, r.Deferred,
                same = r.Same is { } x ? new { date = x.Date.ToString("yyyy-MM-dd"), x.Label, x.FileName } : null, r.Page, r.Top,
            }),
        };
    }

    /// <summary>Proposes the recognition text for a template: the bank name if known, otherwise the first line of the statement.</summary>
    private static string SuggestMatch(string firstPage, string? bank)
    {
        if (bank is not null) return bank;
        var line = firstPage.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length >= 4 && l.Any(char.IsLetter) && !l.Any(char.IsDigit));
        return line is null ? "" : line.Length > 40 ? line[..40] : line;
    }

    /// <summary>Every tag, with the categories that carry it and how many operations carry it themselves.</summary>
    private static object TagList(AppServices s)
    {
        var index = s.Db.TagIndex();
        return new
        {
            tags = index.Tags.Select(t => new
            {
                t.Id, t.Name, t.Color,
                operations = index.ByTransaction.Count(kv => kv.Value.Contains(t.Id)),
            }),
            categoryTags = index.ByCategory,
        };
    }

    private static object CategoryList() =>
        Categories.All.Select(c => new { c.Id, c.Name, kind = c.Kind, c.Icon, parentId = c.Parent, c.Color, c.BuiltIn });

    private static object Brands(AppServices s)
    {
        var rules = s.Db.BrandRules();
        var txs = s.Db.AllTransactions().Where(t => t.MadeFor is null).ToList();
        var brandCats = rules.Where(r => r.MerchantKey.Length == 0).ToDictionary(r => r.Brand, StringComparer.OrdinalIgnoreCase);
        var brands = txs.GroupBy(t => t.Brand, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var main = g.GroupBy(t => t.CategoryId).OrderByDescending(x => x.Count()).First().Key;
            return new
            {
                brand = g.First().Brand,
                count = g.Count(),
                spent = -g.Where(t => t.Amount < 0).Sum(t => t.Amount),
                received = g.Where(t => t.Amount > 0).Sum(t => t.Amount),
                categoryId = brandCats.TryGetValue(g.Key, out var r) && r.CategoryId is not null ? r.CategoryId : main,
                learned = brandCats.ContainsKey(g.Key) || rules.Any(x => x.MerchantKey.Length > 0 && string.Equals(x.Brand, g.Key, StringComparison.OrdinalIgnoreCase)),
                currency = g.First().Currency,
                lastDate = g.Max(t => t.Date).ToString("yyyy-MM-dd"),
                // How the brand is written on the statements (operations entered by hand have no wording).
                wordings = g.Select(t => t.RawLabel).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList(),
            };
        }).OrderByDescending(x => x.count).ToList();
        return new
        {
            brands,
            rules = rules.OrderByDescending(r => r.UpdatedAt).Select(r => new { r.Id, r.MerchantKey, r.Brand, r.CategoryId, updatedAt = r.UpdatedAt.ToString("O") }),
            builtInCount = BuiltInBrandsCount,
        };
    }

    private static readonly int BuiltInBrandsCount = Finance.Classification.BuiltInBrands.All.Count;

    private static object Places()
    {
        var list = new List<object>();
        void Add(string name, Environment.SpecialFolder f, string icon)
        {
            var path = Environment.GetFolderPath(f);
            if (path.Length > 0 && Directory.Exists(path)) list.Add(new { name, path, icon });
        }
        Add("Desktop", Environment.SpecialFolder.DesktopDirectory, "desktop");
        Add("Documents", Environment.SpecialFolder.MyDocuments, "documents");
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads)) list.Add(new { name = "Downloads", path = downloads, icon = "downloads" });
        if (OperatingSystem.IsWindows())
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network))
            {
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local disk" : drive.VolumeLabel;
                list.Add(new { name = $"{label} ({drive.Name.TrimEnd('\\')})", path = drive.RootDirectory.FullName, icon = drive.DriveType == DriveType.Removable ? "usb" : "drive" });
            }
            return list;
        }
        // macOS and Linux: the home folder, the whole disk, then the disks plugged in or mounted by hand (the system's own
        // mounts, /proc, /sys and the like, are not places to look for statements).
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (Directory.Exists(home)) list.Insert(0, new { name = "Home", path = home, icon = "drive" });
        list.Add(new { name = "Computer (/)", path = "/", icon = "drive" });
        var user = Environment.UserName;
        IEnumerable<string> mounts = OperatingSystem.IsMacOS() ? Sub("/Volumes") : [.. Sub($"/media/{user}"), .. Sub($"/run/media/{user}"), .. Sub("/mnt")];
        foreach (var dir in mounts)
        {
            // macOS lists the startup disk under /Volumes too, as a link to /.
            if (new DirectoryInfo(dir).LinkTarget is "/") continue;
            list.Add(new { name = Path.GetFileName(dir), path = dir, icon = "usb" });
        }
        return list;

        static List<string> Sub(string dir)
        {
            try { return Directory.Exists(dir) ? [.. Directory.EnumerateDirectories(dir).Order(StringComparer.CurrentCultureIgnoreCase)] : []; }
            catch (UnauthorizedAccessException) { return []; }
            catch (IOException) { return []; }
        }
    }

    /// <summary>Shows a file selected in its folder (or a folder) in the system's file manager.</summary>
    private static void Reveal(string path)
    {
        ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
            start = new ProcessStartInfo("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"") { UseShellExecute = true };
        else if (OperatingSystem.IsMacOS())
        {
            start = new ProcessStartInfo("open") { UseShellExecute = false };
            if (File.Exists(path)) start.ArgumentList.Add("-R");
            start.ArgumentList.Add(path);
        }
        else
        {
            // Linux file managers have no common way to select a file: its folder is opened.
            start = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            start.ArgumentList.Add(File.Exists(path) ? Path.GetDirectoryName(path)! : path);
        }
        Process.Start(start)?.Dispose();
    }

    private static object ListFolder(string path, bool foldersOnly)
    {
        var dir = new DirectoryInfo(path);
        if (!dir.Exists) throw new DirectoryNotFoundException("This folder does not exist.");
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var folders = dir.EnumerateDirectories("*", options).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(d => new { name = d.Name, path = d.FullName, isFolder = true, size = 0L, modified = d.LastWriteTime.ToString("O") });
        var files = foldersOnly
            ? []
            : dir.EnumerateFiles("*", options).Where(f => ImportService.Extensions.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.LastWriteTime)
                .Select(f => new { name = f.Name, path = f.FullName, isFolder = false, size = f.Length, modified = f.LastWriteTime.ToString("O") });
        return new { path = dir.FullName, parent = dir.Parent?.FullName, entries = folders.Concat(files).Take(2000).ToList() };
    }
}
