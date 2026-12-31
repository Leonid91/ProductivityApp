using System.Collections.Concurrent;
using System.Security.Cryptography;
using ProductivityApp.Finance.Classification;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Pdf;
using ProductivityApp.Finance.Storage;
using ProductivityApp.Finance.Text;

namespace ProductivityApp.Finance.Services;

public sealed class DraftRow
{
    public int Index { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>The day the bank printed: the same, but for a French card purchase (see <see cref="PurchaseDates"/>).</summary>
    public DateOnly Booked { get; set; }
    /// <summary>A purchase of a deferred debit card, not counted (see <see cref="DeferredCards"/>).</summary>
    public bool Deferred { get; set; }
    public string Label { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal? Balance { get; set; }
    public string MerchantKey { get; set; } = "";
    public string BankCategory { get; set; } = "";
    public string Brand { get; set; } = "";
    public ValueSource BrandSource { get; set; }
    public string CategoryId { get; set; } = "";
    public ValueSource CategorySource { get; set; }
    /// <summary>
    /// Already in the data from an earlier, overlapping statement: left out unless the person says it is an operation of
    /// its own (<see cref="DraftEdit.Include"/>).
    /// </summary>
    public bool Duplicate { get; set; }
    /// <summary>
    /// The operation of the account this row is the same as (<see cref="Duplicate"/>), or may be: the same amount at the
    /// same time, without enough to be sure. Null when the account has nothing like it.
    /// </summary>
    public SameEntry? Same { get; set; }
    public int Page { get; set; }
    public double Top { get; set; }
}

/// <summary>An operation already in the account, shown beside the row of a file that is (or may be) the same one.</summary>
/// <param name="Label">The label its file printed; the brand of one entered by hand.</param>
/// <param name="FileName">The file it came from; null when it was entered by hand.</param>
public sealed record SameEntry(long Id, DateOnly Date, string Label, string? FileName);

public sealed class ImportDraft
{
    public Guid Id { get; } = Guid.NewGuid();
    public required string FileName { get; init; }
    public required string FileHash { get; init; }
    public required byte[] Bytes { get; init; }
    public required IReadOnlyList<PageWords> Pages { get; init; }
    public required StatementParse Parse { get; set; }
    public List<DraftRow> Rows { get; set; } = [];
    public bool AlreadyImported { get; init; }
    /// <summary>Account the person chose for this file; nothing is chosen for them.</summary>
    public long? AccountId { get; set; }
    /// <summary>Account type the person chose (for a new account, or the type of the chosen account).</summary>
    public AccountKind? Kind { get; set; }
    public BankTemplate? Template { get; set; }
    /// <summary>Banking system of the chosen account's bank (or of the bank chosen for a new account).</summary>
    public BankingSystem System { get; set; }
    /// <summary>The date format the file is read with: the one the person chose for it, else its bank's; null until a bank is chosen.</summary>
    public DateFormat? DateFormat { get; set; }
    /// <summary>The date format the person chose for this file, if they changed the bank's.</summary>
    public DateFormat? ChosenDateFormat { get; set; }
    /// <summary>The currency of the account or bank chosen: a file that names none is in it (null before one is chosen).</summary>
    public string? ChosenCurrency { get; set; }

    /// <summary>The purchases of a month are taken on one day: the account's card is a deferred debit card (France).</summary>
    public bool DeferredCard { get; set; }

    /// <summary>The name of the bank chosen for the file (null: none yet).</summary>
    public string? ChosenBank { get; set; }
    /// <summary>The account of a statement of several this draft is (its pages, title and number), or null.</summary>
    public AccountSections.Section? Section { get; init; }
    /// <summary>The other accounts of the same file (a statement of several accounts gives one draft per account).</summary>
    public List<ImportDraft> Others { get; } = [];
}

/// <summary>
/// Edits the person made to a draft row before saving it. <see cref="AllOfBrand"/> false: the new category is for this
/// line only and is not learned for the brand. <see cref="Include"/>: whether the row is imported, as the person
/// decided; null when they decided nothing (every row is, but the duplicates).
/// </summary>
public sealed record DraftEdit(int Index, string? Brand, string? CategoryId, bool? Include = null, bool? AllOfBrand = null);


/// <param name="BankId">Bank of a new account; or <paramref name="NewBankName"/> to add the bank to the list.</param>
public sealed record CommitRequest(Guid DraftId, long? AccountId, string? NewAccountName, string Currency, AccountKind? Kind, List<DraftEdit> Edits,
    long? BankId = null, string? NewBankName = null);

public sealed record CommitResult(long StatementId, long AccountId, int Added, int SkippedDuplicates, string? FirstDate, string? LastDate);

/// <summary>
/// Turns a statement into a draft the person reviews, then saves it. Statements come as PDF (with text, or scanned),
/// as a picture of the page, or as the files banks let people download: CSV, Excel, OpenDocument, Word, web pages,
/// OFX / QFX / QBO and QIF.
/// </summary>
public sealed class ImportService(Database db, Func<string> defaultCurrency, TransactionService transactions, Func<BankingSystem>? newBankSystem = null)
{
    /// <summary>Every kind of file the import takes, by extension.</summary>
    public static readonly string[] Extensions =
    [
        ".pdf", ".csv", ".tsv", ".txt", ".xlsx", ".xlsm", ".xls", ".ods", ".odt", ".docx", ".htm", ".html", ".ofx", ".qfx", ".qbo", ".qif",
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff",
    ];

    private readonly ConcurrentDictionary<Guid, ImportDraft> _drafts = new();

    public ImportDraft? Get(Guid id) => _drafts.GetValueOrDefault(id);

    public void Discard(Guid id) => _drafts.TryRemove(id, out _);

    public async Task<ImportDraft> ParseAsync(string fileName, byte[] bytes, CancellationToken ct = default)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        // A picture of a statement (a photo, a screenshot) becomes a one-page PDF and is read like a scanned statement.
        if (PdfReader.IsImage(bytes)) bytes = await PdfReader.ImageToPdfAsync(bytes).ConfigureAwait(false);
        var isPdf = bytes.Length >= 5 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F';
        if (!isPdf)
        {
            if (TableFiles.Kind(bytes, fileName) is null && MoneyFiles.Kind(bytes, fileName) is null && !CsvStatementReader.LooksLikeCsv(bytes, fileName))
                throw new InvalidDataException("This file is not a statement the app can read: PDF, picture, CSV, Excel, OpenDocument, Word, OFX, QFX, QBO or QIF.");
            // A text file (CSV, OFX, QIF, web page) that is not UTF-8 is read as Windows-1252: written to the log.
            if (TableFiles.Kind(bytes, fileName) is null or "Web page" && CsvStatementReader.IsWindows1252(bytes))
                Diagnostics.Note("ImportService.ParseAsync", $"{fileName}: not UTF-8, read as Windows-1252.");
            // One export of several accounts (a sheet per account; one per currency, or per product named on each line):
            // one draft per account, each holding its own lines as a file of its own.
            var sheets = TableFiles.Kind(bytes, fileName) is not null ? TableFiles.ReadAccounts(bytes, fileName) : null;
            var table = sheets is { Count: 1 } ? sheets[0].Table
                : sheets is null && MoneyFiles.Kind(bytes, fileName) is null ? CsvStatementReader.Table(bytes) : null;
            var accounts = sheets is { Count: > 1 } ? sheets : table is null ? [] : CsvStatementReader.Accounts(table, defaultCurrency());
            if (accounts.Count > 1)
            {
                // Named after its file, then its account, the extension last ("export · Savings · EUR.csv").
                var parts = accounts.Select((a, i) => FileDraft($"{Path.GetFileNameWithoutExtension(fileName)} · {a.Title}{Path.GetExtension(fileName)}", $"{hash}#{i + 1}", CsvStatementReader.Write(a.Table))).ToList();
                parts[0].Others.AddRange(parts.Skip(1));
                return parts[0];
            }
            return FileDraft(fileName, hash, bytes);
        }
        var pages = await PdfReader.ReadAsync(bytes, ct).ConfigureAwait(false);
        // One statement of several accounts (current account and savings books): one draft per account.
        var sections = AccountSections.Split(pages);
        if (sections.Count > 1)
        {
            var drafts = sections.Select((sec, i) => PdfDraft($"{fileName} · {sec.Title}", $"{hash}#{i + 1}", bytes, sec.Pages, sec)).ToList();
            drafts[0].Others.AddRange(drafts.Skip(1));
            return drafts[0];
        }
        // The title of the only account says what it is: the savings books listed above it are others.
        return PdfDraft(fileName, hash, bytes, pages, sections[0].Title.Length > 0 ? sections[0] : null);
    }

    private ImportDraft FileDraft(string fileName, string hash, byte[] bytes)
    {
        var file = new ImportDraft
        {
            FileName = fileName, FileHash = hash, Bytes = bytes, Pages = [],
            Parse = ReadFile(bytes, fileName, null, defaultCurrency()),
            AlreadyImported = db.HasStatementHash(hash),
        };
        Fill(file);
        _drafts[file.Id] = file;
        return file;
    }

    private ImportDraft PdfDraft(string fileName, string hash, byte[] bytes, IReadOnlyList<PageWords> pages, AccountSections.Section? section = null)
    {
        var firstPage = TextNorm.Fold(string.Join(' ', pages[0].Words.Select(w => w.Text)));
        var template = db.Templates()
            .Where(t => t.MatchText.Trim().Length > 0 && firstPage.Contains(TextNorm.Fold(t.MatchText.Trim()), StringComparison.Ordinal))
            .OrderByDescending(t => t.MatchText.Length)
            .FirstOrDefault();

        var parse = StatementParser.Parse(pages, template, defaultCurrency());
        if (template is not null && !parse.Verified)
        {
            var auto = StatementParser.Parse(pages, null, defaultCurrency());
            if (auto.Verified) { parse = auto; template = null; }
        }
        OfSection(parse, section);

        var draft = new ImportDraft
        {
            FileName = fileName,
            FileHash = hash,
            Bytes = bytes,
            Pages = pages,
            Parse = parse,
            AlreadyImported = db.HasStatementHash(hash),
            Template = template,
            Section = section,
        };
        Fill(draft);
        _drafts[draft.Id] = draft;
        return draft;
    }

    /// <summary>Reads the draft again with a template being edited (live preview), or with the automatic reader when null.</summary>
    public ImportDraft Reparse(Guid id, BankTemplate? template)
    {
        var draft = _drafts.GetValueOrDefault(id) ?? throw new KeyNotFoundException("This import is no longer open.");
        if (draft.Pages.Count == 0) throw new InvalidOperationException("Columns can only be set on PDF statements.");
        draft.Template = template;
        Read(draft);
        return draft;
    }

    /// <summary>Reads the file for the account type the person chose (a card statement is read as a card statement).</summary>
    private void Read(ImportDraft draft)
    {
        // A file that names no currency is in that of its account or bank, once chosen; the person's own before.
        var currency = draft.ChosenCurrency is { Length: 3 } chosen ? chosen : defaultCurrency();
        if (draft.Pages.Count == 0)
            draft.Parse = ReadFile(draft.Bytes, draft.FileName, draft.Kind == AccountKind.DeferredBank ? AccountKind.Bank : draft.Kind, currency, draft.DateFormat);
        else
        {
            var hint = draft.Kind switch
            {
                AccountKind.CreditCard => StatementKindHint.CreditCard,
                AccountKind.Bank or AccountKind.DeferredBank or AccountKind.Savings => StatementKindHint.Bank,
                _ => StatementKindHint.Auto,
            };
            var t = draft.Template;
            if (t is not null && hint != StatementKindHint.Auto) t = new BankTemplate { Id = t.Id, Name = t.Name, MatchText = t.MatchText, Columns = t.Columns, DateOrder = t.DateOrder, Kind = hint, UpdatedAt = t.UpdatedAt };
            draft.Parse = StatementParser.Parse(draft.Pages, t, currency, hint, draft.DateFormat);
            OfSection(draft.Parse, draft.Section);
        }
        if (draft.Kind is { } k) draft.Parse.Kind = k;
        Fill(draft);
    }

    /// <summary>One account of a statement of several: its own number, and its type from its own title (a savings book or not).</summary>
    private static void OfSection(StatementParse parse, AccountSections.Section? section)
    {
        if (section is null) return;
        if (section.Number.Length >= 4) parse.Last4 = section.Number[^4..];
        if (parse.Kind != AccountKind.CreditCard)
            parse.Kind = Keywords.NamesSavings(TextNorm.Fold(section.Title)) ? AccountKind.Savings : AccountKind.Bank;
    }

    /// <summary>Reads a file that is not a PDF: a table file (Excel, OpenDocument, Word, web page), OFX / QFX / QBO, QIF or CSV.</summary>
    private StatementParse ReadFile(byte[] bytes, string fileName, AccountKind? kind, string currency, DateFormat? format = null)
    {
        if (TableFiles.Kind(bytes, fileName) is { } table)
            return CsvStatementReader.ParseTable(TableFiles.Read(bytes, fileName), fileName, currency, kind, table, null, format);
        return MoneyFiles.Kind(bytes, fileName) switch
        {
            "OFX" => MoneyFiles.ParseOfx(bytes, currency, kind),
            "QIF" => MoneyFiles.ParseQif(bytes, currency, kind, format),
            _ => CsvStatementReader.Parse(bytes, fileName, currency, kind, format),
        };
    }

    private void Fill(ImportDraft draft)
    {
        var classifier = transactions.NewClassifier(draft.System);
        // A French card purchase is dated the day of the purchase, not the day the bank took the money.
        var dates = draft.Parse.Rows.Select(r => draft.System == BankingSystem.France ? PurchaseDates.Of(r.Label, r.Date) ?? r.Date : r.Date).ToList();
        // Its debit day is the one printed, or the value date of a file that gives both.
        var booked = draft.Parse.Rows.Select((r, i) => draft.System == BankingSystem.France ? DeferredCards.DebitDay(r, dates[i]) ?? r.Date : r.Date).ToList();
        var deferred = draft.System == BankingSystem.France
            ? DeferredCards.Find([.. draft.Parse.Rows.Select((r, i) => new DeferredCards.Line(i, dates[i], booked[i], r.Label, r.Amount))], draft.Parse.PeriodEnd) : [];
        CountWithout(draft.Parse, deferred);
        draft.DeferredCard = draft.System == BankingSystem.France && (deferred.Count > 0 || PurchaseDates.AreDeferred(dates.Zip(booked).Where(x => x.First != x.Second)));
        draft.Rows = draft.Parse.Rows.Select((r, i) =>
        {
            var c = classifier.Classify(r.Label, r.Amount, r.BankCategory);
            return new DraftRow
            {
                Index = i, Date = dates[i], Booked = booked[i], Deferred = deferred.Contains(i), Label = r.Label, Amount = r.Amount, Balance = r.Balance, MerchantKey = c.MerchantKey, BankCategory = r.BankCategory,
                Brand = c.Brand, BrandSource = c.BrandSource, CategoryId = c.CategoryId, CategorySource = c.CategorySource,
                Page = r.Page, Top = r.Top,
            };
        }).ToList();
        LearnSalaries(draft);

        MarkDuplicates(draft, draft.AccountId);
    }

    /// <summary>
    /// The balances of a file holding the purchases of a deferred debit card: what they buy moves no balance, the card's debit
    /// does. They are left out of the sum that leads from one balance to the other. (A balance on each line proves itself.)
    /// </summary>
    private static void CountWithout(StatementParse parse, HashSet<long> deferred)
    {
        if (deferred.Count == 0 || parse.RowBalanceChecks > 0 || parse.ClosingBalance is not { } closing || parse.OpeningBalance is not { } opening) return;
        var counted = parse.Rows.Where((_, i) => !deferred.Contains(i)).Sum(r => r.Amount);
        // OFX gives one balance, the last: the first one is counted from it.
        if (parse.Method == "OFX") parse.OpeningBalance = closing - counted;
        else if (parse.Status == VerificationStatus.Mismatch)
        {
            (parse.ComputedClosing, parse.Difference) = (opening + counted, closing - opening - counted);
            if (parse.Difference == 0) parse.Status = VerificationStatus.Verified;
        }
    }

    /// <summary>
    /// The salaries of the file, as they will be once it is imported: its rows read with the operations already kept
    /// (the pays of the months before make a pay cycle with the file's).
    /// </summary>
    private void LearnSalaries(ImportDraft draft)
    {
        var accounts = db.Accounts().ToDictionary(a => a.Id);
        var lines = new List<SalaryDetector.Line>();
        var kept = db.AllTransactions();
        for (var i = 0; i < kept.Count; i++)
        {
            var t = kept[i];
            var system = accounts.GetValueOrDefault(t.AccountId)?.System ?? BankingSystem.NorthAmerica;
            var label = t.RawLabel.Length > 0 ? t.RawLabel : t.Brand;
            if (SalaryDetector.Candidate(t.Amount, t.CategoryId, t.CategorySource, t.LinkedId is not null, label, t.BankCategory, system))
                lines.Add(new SalaryDetector.Line(-1 - i, t.Date, t.Amount, t.Currency, Classifier.PayerKey(label)));
        }
        var currency = draft.ChosenCurrency is { Length: 3 } chosen ? chosen : defaultCurrency();
        foreach (var r in draft.Rows)
            if (SalaryDetector.Candidate(r.Amount, r.CategoryId, r.CategorySource, false, r.Label, r.BankCategory, draft.System))
                lines.Add(new SalaryDetector.Line(r.Index, r.Date, r.Amount, currency, Classifier.PayerKey(r.Label)));
        foreach (var i in SalaryDetector.Find(lines))
        {
            if (i < 0) continue;
            var r = draft.Rows[i];
            if (r.CategoryId == "salary") continue;
            r.CategoryId = "salary";
            r.CategorySource = ValueSource.Detected;
        }
    }

    /// <summary>Days apart the same operation can be dated in two files of one account (the day of the purchase, the day the bank posted it).</summary>
    public const int DateShift = 3;

    /// <summary>
    /// Marks rows already stored in the chosen account: the same amount and the same operation (labels equal, one
    /// containing the other, or the same merchant), on the same day first. Matched one for one: two identical coffees
    /// the same day are two operations, and a card payment is never taken for a transfer of the same amount.
    /// </summary>
    /// <remarks>
    /// The day is the one the bank booked, then that of the purchase (a deferred debit card's: one file can give either).
    /// Then, among what is left on both sides, the same operation dated up to <see cref="DateShift"/> days apart (one
    /// file gives the day of the purchase, the other the day it was posted), but only when one of the two files covers
    /// the other's day without holding the operation itself: a file that covers a day and has nothing on it for that
    /// amount and that shop shows the operation under another day. Two real coffees on both sides of the end of a
    /// statement stay two. An operation entered by hand is the person's: never taken for a line of a file (it has no
    /// bank wording); the person is warned when entering it if the same one is already there (see
    /// <see cref="TransactionService.SameOnDay"/>).
    /// What is left on both sides and looks alike is no duplicate, but it is shown to the person, who knows: see
    /// <see cref="MarkPossible"/>.
    /// </remarks>
    private void MarkDuplicates(ImportDraft draft, long? accountId)
    {
        foreach (var r in draft.Rows) (r.Duplicate, r.Same) = (false, null);
        if (accountId is null || draft.Rows.Count == 0) return;
        var from = draft.Rows.Min(r => r.Booked);
        var to = draft.Rows.Max(r => r.Booked);
        var pool = db.TransactionsForAccount(accountId.Value, from.AddDays(-DateShift - PurchaseDates.MaxDays), to.AddDays(DateShift)).ToList();
        var left = new HashSet<long>(pool.Select(t => t.Id));
        var statements = db.Statements().Where(st => st.AccountId == accountId.Value).ToDictionary(st => st.Id);
        void Mark(DraftRow r, Transaction same, bool sure)
        {
            r.Duplicate = sure;
            r.Same = new SameEntry(same.Id, same.Date, same.RawLabel.Length > 0 ? same.RawLabel : same.Brand,
                same.StatementId is { } from ? statements.GetValueOrDefault(from)?.FileName : null);
            left.Remove(same.Id);
        }
        var unmatched = draft.Rows;
        void Match<TDay>(Func<Transaction, TDay> stored, Func<DraftRow, TDay> read) where TDay : notnull
        {
            var exact = pool.GroupBy(t => (stored(t), t.Amount)).ToDictionary(g => g.Key, g => g.ToList());
            var none = new List<DraftRow>();
            foreach (var r in unmatched)
            {
                var same = exact.GetValueOrDefault((read(r), r.Amount))?.FirstOrDefault(t => left.Contains(t.Id) && SameOperation(t.RawLabel, r.Label));
                if (same is null) { none.Add(r); continue; }
                Mark(r, same, sure: true);
            }
            unmatched = none;
        }
        Match(t => (t.BookedDay, t.Date), r => (r.Booked, r.Date));
        Match(t => t.BookedDay, r => r.Booked);
        Match(t => t.Date, r => r.Date);
        if (unmatched.Count == 0 || left.Count == 0) return;

        // What each file says it covers: its period, or the days of its operations.
        var fileFrom = draft.Parse.PeriodStart ?? from;
        var fileTo = draft.Parse.PeriodEnd ?? to;
        Dictionary<long, (DateOnly From, DateOnly To)>? spans = null;
        (DateOnly From, DateOnly To)? Covers(long? statementId)
        {
            if (statementId is not { } id || !statements.TryGetValue(id, out var st)) return null;
            if (st.PeriodStart is { } a && st.PeriodEnd is { } b) return (a, b);
            spans ??= db.TransactionsForAccount(accountId.Value, DateOnly.MinValue, DateOnly.MaxValue)
                .Where(t => t.StatementId is not null).GroupBy(t => t.StatementId!.Value)
                .ToDictionary(g => g.Key, g => (g.Min(t => t.BookedDay), g.Max(t => t.BookedDay)));
            return spans.TryGetValue(id, out var span) ? span : null;
        }
        // Only operations of the same amount can be the same: looked up by amount, not searched among all of them.
        var byAmount = pool.ToLookup(t => t.Amount);
        var apart = new List<DraftRow>();
        foreach (var r in unmatched)
        {
            var near = byAmount[r.Amount]
                .Where(t => left.Contains(t.Id) && t.BookedDay != r.Booked && Math.Abs(t.BookedDay.DayNumber - r.Booked.DayNumber) <= DateShift)
                .Where(t => SameOperation(t.RawLabel, r.Label))
                .Where(t => (t.BookedDay >= fileFrom && t.BookedDay <= fileTo) || (Covers(t.StatementId) is { } c && r.Booked >= c.From && r.Booked <= c.To))
                .OrderBy(t => Math.Abs(t.BookedDay.DayNumber - r.Booked.DayNumber)).ThenBy(t => t.Id)
                .FirstOrDefault();
            if (near is null) apart.Add(r);
            else Mark(r, near, sure: true);
        }
        MarkPossible(apart, byAmount, left, Mark);
    }

    /// <summary>
    /// Rows that may be an operation of the account under another form, for the person to decide: the same amount on the
    /// same day with another wording, or up to <see cref="DateShift"/> days apart for the same shop (two statements that
    /// meet) or for an operation entered by hand. One for one, the nearest day first.
    /// </summary>
    private static void MarkPossible(List<DraftRow> rows, ILookup<decimal, Transaction> byAmount, HashSet<long> left, Action<DraftRow, Transaction, bool> mark)
    {
        foreach (var r in rows)
        {
            int Days(Transaction t) => Math.Min(Math.Abs(t.BookedDay.DayNumber - r.Booked.DayNumber), Math.Abs(t.Date.DayNumber - r.Date.DayNumber));
            var like = byAmount[r.Amount]
                // The half of a transfer the app made gives way to the real line by itself.
                .Where(t => left.Contains(t.Id) && t.MadeFor is null)
                .Where(t => Days(t) == 0 || (Days(t) <= DateShift && (t.StatementId is null || SameOperation(t.RawLabel, r.Label))))
                .OrderBy(Days).ThenBy(t => t.Id)
                .FirstOrDefault();
            if (like is not null) mark(r, like, false);
        }
    }

    public static bool SameOperation(string a, string b)
    {
        var na = Classifier.Normalize(a);
        var nb = Classifier.Normalize(b);
        if (na == nb) return true;
        if (na.Length >= 4 && nb.Length >= 4 && (na.Contains(nb, StringComparison.Ordinal) || nb.Contains(na, StringComparison.Ordinal))) return true;
        var ka = Classifier.MerchantKey(na).Split(' ')[0];
        var kb = Classifier.MerchantKey(nb).Split(' ')[0];
        return ka.Length >= 3 && ka == kb;
    }

    /// <summary>
    /// The person picks the account (or a new one, its type and its bank), and may change the date format of the file;
    /// the file is then read with the banking system and the date format of that bank.
    /// </summary>
    public ImportDraft Choose(Guid id, long? accountId, AccountKind? newKind, long? bankId = null, DateFormat? dateFormat = null)
    {
        var draft = _drafts.GetValueOrDefault(id) ?? throw new KeyNotFoundException("This import is no longer open.");
        if (dateFormat is not null) draft.ChosenDateFormat = dateFormat;
        Bank? bank;
        if (accountId is { } a)
        {
            var account = db.Accounts().FirstOrDefault(x => x.Id == a) ?? throw new KeyNotFoundException("This account no longer exists.");
            draft.AccountId = a;
            draft.Kind = account.Kind;
            draft.System = account.System;
            draft.ChosenCurrency = account.Currency;
            bank = db.Banks().FirstOrDefault(b => b.Id == account.BankId);
        }
        else
        {
            draft.AccountId = null;
            draft.Kind = newKind;
            bank = db.Banks().FirstOrDefault(b => b.Id == bankId);
            // A bank not in the list yet works the way chosen for new banks.
            draft.System = bank?.System ?? newBankSystem?.Invoke() ?? BankingSystem.NorthAmerica;
            draft.ChosenCurrency = bank?.Currency;
        }
        draft.ChosenBank = bank?.Name;
        // A new bank named in the card starts with the format of its banking system, until the person chooses one.
        draft.DateFormat = draft.ChosenDateFormat ?? bank?.DateFormat ?? BankDates.Default(null, draft.System);
        Read(draft);
        return draft;
    }

    public CommitResult Commit(CommitRequest request)
    {
        var draft = _drafts.GetValueOrDefault(request.DraftId) ?? throw new KeyNotFoundException("This import is no longer open.");
        if (draft.AlreadyImported) throw new InvalidOperationException("This statement was already imported.");
        if (request.AccountId is null && request.Kind is null) throw new ArgumentException("Choose the account this file belongs to, or the type of the new account.");
        Choose(draft.Id, request.AccountId, request.Kind, request.BankId);
        var existing = request.AccountId is { } chosen ? db.Accounts().First(a => a.Id == chosen) : null;
        // An existing account keeps its currency; a new one takes the one chosen (its bank's by default).
        var currency = existing?.Currency ?? request.Currency;
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) throw new ArgumentException("A currency is a three-letter code such as CAD.");
        // Dates the format cannot read leave no operation: the format is said first.
        if (draft.Parse.DateFormatMismatch is { } mismatch) throw new InvalidOperationException(mismatch);
        if (draft.Rows.Count == 0) throw new InvalidOperationException("No operations were found in this statement.");
        var edits = request.Edits.ToDictionary(e => e.Index);
        foreach (var e in request.Edits)
            if (e.CategoryId is not null && !Categories.Exists(e.CategoryId)) throw new ArgumentException($"Unknown category '{e.CategoryId}'.");

        MarkDuplicates(draft, request.AccountId);
        long accountId = 0, statementId = 0;
        int added = 0, skipped = 0;
        var learned = new List<(string Key, string Brand, string? Category)>();
        var kept = new List<DraftRow>();
        var debitDays = new List<(long, DateOnly, DateOnly)>();
        db.InTransaction(() =>
        {
            var bankId = request.BankId;
            if (existing is null && bankId is null && request.NewBankName?.Trim() is { Length: > 0 } bankName)
                bankId = db.AddBank(new Bank { Name = bankName, Currency = currency, System = draft.System, DateFormat = draft.DateFormat });
            // The date format chosen for this file becomes its bank's: its next files are read the same way.
            else if (draft.ChosenDateFormat is { } chosenFormat && db.Banks().FirstOrDefault(b => b.Id == (existing?.BankId ?? bankId)) is { } bankOfFile && bankOfFile.DateFormat != chosenFormat)
            {
                bankOfFile.DateFormat = chosenFormat;
                db.UpdateBank(bankOfFile);
            }
            if (request.AccountId is null && bankId is null) throw new ArgumentException("Choose the bank of the new account.");
            accountId = request.AccountId ?? db.AddAccount(new Account
            {
                Name = string.IsNullOrWhiteSpace(request.NewAccountName) ? DefaultAccountName(draft.Parse, draft.ChosenBank) : request.NewAccountName.Trim(),
                Currency = currency,
                Kind = request.Kind!.Value,
                Bank = draft.Parse.Bank,
                Last4 = draft.Parse.Last4,
                BankId = bankId,
            });
            statementId = db.AddStatement(new StatementRecord
            {
                AccountId = accountId,
                FileName = Path.GetFileName(draft.FileName),
                FileHash = draft.FileHash,
                PeriodStart = draft.Parse.PeriodStart,
                PeriodEnd = draft.Parse.PeriodEnd,
                OpeningBalance = draft.Parse.OpeningBalance,
                ClosingBalance = draft.Parse.ClosingBalance,
                ClosingDay = draft.Parse.ClosingDay,
                Verified = draft.Parse.Verified,
                Method = draft.Parse.Method + (draft.Parse.UsedOcr ? " + OCR" : ""),
                ImportedAt = DateTime.UtcNow,
            });
            foreach (var r in draft.Rows)
            {
                if (!(edits.GetValueOrDefault(r.Index)?.Include ?? !r.Duplicate))
                {
                    if (r.Same is not null) skipped++;
                    // This file tells when a card purchase already kept is debited, which the file it came from did not.
                    if (r is { Duplicate: true, Same: { } known } && r.Booked != r.Date && db.GetTransaction(known.Id) is { Booked: null } first && first.Date < r.Booked)
                        debitDays.Add((first.Id, first.Date, r.Booked));
                    continue;
                }
                kept.Add(r);
                var t = new Transaction
                {
                    AccountId = accountId, StatementId = statementId, Date = r.Date, Booked = r.Booked == r.Date ? null : r.Booked, Amount = r.Amount, Currency = currency,
                    RawLabel = r.Label, MerchantKey = r.MerchantKey, Brand = r.Brand, BrandSource = r.BrandSource, BankCategory = r.BankCategory,
                    CategoryId = r.CategoryId, CategorySource = r.CategorySource,
                };
                if (edits.TryGetValue(r.Index, out var e))
                {
                    if (e.Brand is { } b && b.Trim().Length > 0 && b.Trim() != r.Brand) { t.Brand = b.Trim(); t.BrandSource = ValueSource.User; }
                    if (e.CategoryId is { } c && c != r.CategoryId) { t.CategoryId = c; t.CategorySource = ValueSource.User; }
                    var teachCategory = t.CategorySource == ValueSource.User && e.AllOfBrand != false;
                    if (t.BrandSource == ValueSource.User || teachCategory)
                        learned.Add((t.MerchantKey, t.Brand, teachCategory ? t.CategoryId : null));
                }
                db.AddTransaction(t);
                added++;
            }
            db.SetDates(debitDays);
            foreach (var (key, brand, category) in learned)
            {
                if (key.Length > 0) db.UpsertKeyRule(key, brand, category);
                if (category is not null) db.UpsertBrandCategory(brand, category);
            }
        });
        // Classify and link again over everything: a transfer whose other half arrives in a later file is paired
        // with it, whatever the order the files were imported in.
        transactions.ReapplyRules();
        transactions.RecogniseDeferredCards(accountId);
        _drafts.TryRemove(draft.Id, out _);
        return new CommitResult(statementId, accountId, added, skipped,
            kept.Count > 0 ? kept.Min(r => r.Date).ToString("yyyy-MM-dd") : null,
            kept.Count > 0 ? kept.Max(r => r.Date).ToString("yyyy-MM-dd") : null);
    }

    /// <summary>The name a new account starts with: the bank the statement names (or the one chosen), its kind and its last digits.</summary>
    public static string DefaultAccountName(StatementParse p, string? chosenBank = null)
    {
        var kind = p.Kind switch { AccountKind.CreditCard => "Card", AccountKind.Savings => "Savings", _ => "Account" };
        var name = (p.Bank ?? chosenBank) is not { } bank ? kind : $"{bank} {kind.ToLowerInvariant()}";
        return p.Last4 is null ? name : $"{name} •••• {p.Last4}";
    }

    public Task<byte[]> RenderPageAsync(Guid id, int page, uint width)
    {
        var draft = _drafts.GetValueOrDefault(id) ?? throw new KeyNotFoundException("This import is no longer open.");
        return PdfReader.RenderPagePngAsync(draft.Bytes, page, width);
    }
}
