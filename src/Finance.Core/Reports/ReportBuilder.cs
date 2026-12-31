using System.Globalization;
using System.Reflection;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ProductivityApp.Finance.Reports;

/// <summary>
/// The period report, always in the same layout (US Letter, portrait), with the same sections as the screen:
/// operations, recurring payments, regular income, transfers (From / To), totals,
/// pies (category, brand, recurring payments, regular income), expenses per day (or month, or year) and the
/// diagram of the money moved.
/// </summary>
public static class ReportBuilder
{
    private static readonly Lock InitGate = new();
    private static bool _initialized;

    private static void Initialize()
    {
        lock (InitGate)
        {
            if (_initialized) return;
            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.UseSystemFonts = false;
            var asm = typeof(ReportBuilder).Assembly;
            foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("Fonts.", StringComparison.Ordinal) && n.EndsWith(".ttf", StringComparison.Ordinal)))
            {
                using var s = asm.GetManifestResourceStream(name)!;
                FontManager.RegisterFontFromStream(s);
            }
            _initialized = true;
        }
    }

    /// <summary>
    /// What the report shows, following the settings: every slice in the pies or the five largest; transfers in their
    /// own table ("separate"), left out ("hidden") or among the operations ("inline").
    /// </summary>
    /// <param name="TopLevelCategories">Charts by first-level category (nested categories counted in theirs), or by the categories themselves.</param>
    /// <param name="PieShowAll">Every category in the pies (the brand pie aside); otherwise the largest five and "Other".</param>
    /// <param name="BrandPieShowAll">Every brand in the brand pie; otherwise the largest five and "Other".</param>
    public sealed record Options(bool PieShowAll = true, string Transfers = "separate", bool TopLevelCategories = true, bool BrandPieShowAll = false);

    /// <summary>
    /// The views of the period a report holds, as chosen when exporting: the summary (the balance, by month or by year),
    /// the statements (the totals and tables of each bank), the analytics (totals and charts of each bank and of every
    /// bank together) and the transfers (over time, then in total). All but the summary by default.
    /// </summary>
    public sealed record Parts(bool Summary = false, bool Statements = true, bool Analytics = true, bool Transfers = true)
    {
        public bool Any => Summary || Statements || Analytics || Transfers;
    }

    /// <summary>A period in one currency (one bank, or a single-currency summary).</summary>
    public static byte[] Build(PeriodSummary s, string dateFormat, DateTime generatedAt, Options? options = null) =>
        Document(s.Title, $"{s.Transactions.Count} operation{(s.Transactions.Count == 1 ? "" : "s")} · amounts in {s.Currency}", generatedAt,
            col =>
            {
                Part(col, s, s.Transactions, options ?? new Options(), dateFormat, tables: true, charts: true);
                if (s.Diagram.Nodes.Count > 0) col.Item().ShowEntire().Element(c => FlowBlock(c, s));
            });

    /// <summary>
    /// A period, with the views chosen (<paramref name="parts"/>): its summary; bank by bank its statements (totals and
    /// tables) and analytics (totals and charts) in the bank's currency, then every bank together in the global currency
    /// with how each amount was converted; its transfers, over time (<paramref name="timelineSvg"/>: the drawing of the
    /// screen) then in total.
    /// </summary>
    public static byte[] Build(PeriodReport r, string dateFormat, DateTime generatedAt, Options? options = null, Parts? parts = null, string? timelineSvg = null)
    {
        var o = options ?? new Options();
        var p = parts ?? new Parts();
        if (!p.Any) throw new ArgumentException("Choose at least one part of the period to export.");
        var count = r.Banks.Sum(b => b.Summary.Transactions.Count);
        return Document(r.Title, $"{count} operation{(count == 1 ? "" : "s")} · {r.Banks.Count} bank{(r.Banks.Count == 1 ? "" : "s")} · amounts in {r.Currency}", generatedAt, col =>
        {
            var started = false;
            void Start(bool newPage)
            {
                if (started && newPage) col.Item().PageBreak();
                started = true;
            }
            if (p.Summary)
            {
                Start(false);
                col.Item().ShowEntire().Element(c => SummaryBlock(c, r));
            }
            if (p.Statements || p.Analytics)
            {
                Start(true);
                if (p.Analytics && r.Salary is { } pay)
                    col.Item().Text($"Your net salary is {Formatting.Money(pay.PerHour, r.Currency)} per hour, {Formatting.Money(pay.PerDay, r.Currency)} per working day, {Formatting.Money(pay.PerTwoWeeks, r.Currency)} per two weeks, {Formatting.Money(pay.PerMonth, r.Currency)} per month and {Formatting.Money(pay.PerYear, r.Currency)} per year.").FontSize(10);
                if (p.Analytics && r.Salary is { Gross: { } gross, Taxes: { } taxes })
                {
                    col.Item().Text($"Your estimated gross salary is {Formatting.Money(gross.PerHour, r.Currency)} per hour, {Formatting.Money(gross.PerDay, r.Currency)} per working day, {Formatting.Money(gross.PerTwoWeeks, r.Currency)} per two weeks, {Formatting.Money(gross.PerMonth, r.Currency)} per month and {Formatting.Money(gross.PerYear, r.Currency)} per year.").FontSize(10);
                    col.Item().Text($"Your estimated taxes are {Formatting.Money(taxes.PerHour, r.Currency)} per hour, {Formatting.Money(taxes.PerDay, r.Currency)} per working day, {Formatting.Money(taxes.PerTwoWeeks, r.Currency)} per two weeks, {Formatting.Money(taxes.PerMonth, r.Currency)} per month and {Formatting.Money(taxes.PerYear, r.Currency)} per year: {Formatting.Percent(taxes.Rate.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))} of the gross salary.").FontSize(10);
                }
                foreach (var bank in r.Banks)
                {
                    col.Item().PaddingTop(4).Text(bank.Native == bank.Currency ? $"{bank.Name} · {bank.Currency}" : $"{bank.Name} · {bank.Native} → {bank.Currency}").FontSize(14).SemiBold();
                    Part(col, bank.Summary, bank.Summary.Transactions, o, dateFormat, tables: p.Statements, charts: p.Analytics);
                }
                if (ShowsGlobal(r))
                {
                    col.Item().PageBreak();
                    col.Item().Text($"All banks · {r.Currency}").FontSize(14).SemiBold();
                    Part(col, r.Global, [.. r.Banks.SelectMany(b => b.Summary.Transactions)], o, dateFormat, tables: false, charts: p.Analytics);
                    col.Item().ShowEntire().Element(c => ConversionBlock(c, r.Conversion, dateFormat));
                }
            }
            if (p.Transfers)
            {
                // Money moved between the accounts of every bank, in the display currency: over time, then in total.
                Start(true);
                col.Item().Text($"Transfers · {r.Currency}").FontSize(14).SemiBold();
                col.Item().ShowEntire().Element(c => TimelineBlock(c, r.Global.Timeline, r.Currency, timelineSvg));
                if (r.Global.Diagram.Nodes.Count > 0) col.Item().ShowEntire().Element(c => FlowBlock(c, r.Global));
            }
        });
    }

    /// <summary>The balance of the period, every bank together in the global currency: by month (or by year beyond a year), then in all.</summary>
    private static void SummaryBlock(IContainer container, PeriodReport r)
    {
        var s = r.Global;
        container.Column(col =>
        {
            col.Spacing(8);
            col.Item().Text($"Summary · {r.Currency}").FontSize(14).SemiBold();
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(d => { d.RelativeColumn(3); d.RelativeColumn(2); d.RelativeColumn(2); d.RelativeColumn(2); });
                foreach (var (h, right) in new[] { ("Period", false), ("Earnings", true), ("Expenses", true), ("Balance", true) })
                {
                    var cell = table.Cell().BorderBottom(0.6f).BorderColor(Palette.Hairline).PaddingBottom(4);
                    (right ? cell.AlignRight() : cell).Text(h).FontSize(7.5f).SemiBold().FontColor(Palette.InkSecondary);
                }
                void Line(string title, decimal expenses, decimal earnings, decimal balance, bool total)
                {
                    IContainer Cell() => table.Cell().BorderBottom(total ? 0 : 0.4f).BorderColor(Palette.Hairline).PaddingVertical(4);
                    var t = Cell().Text(title);
                    if (total) t.SemiBold();
                    Cell().AlignRight().Text(Formatting.Money(earnings, r.Currency));
                    Cell().AlignRight().Text(Formatting.Money(expenses, r.Currency));
                    var b = Cell().AlignRight().Text(Formatting.Money(balance, r.Currency, sign: true)).FontColor(balance > 0 ? Palette.Positive : balance < 0 ? Palette.Negative : Palette.Ink);
                    if (total) b.SemiBold();
                }
                if (s.Breakdown.Count > 1)
                    foreach (var b in s.Breakdown) Line(b.Title, b.Expenses, b.Earnings, b.Balance, false);
                Line("Balance", s.Expenses, s.Earnings, s.Balance, true);
            });
        });
    }

    /// <summary>The transfers over time: the totals of each kind, then the drawing of the screen (when given).</summary>
    private static void TimelineBlock(IContainer container, TransferTimeline t, string currency, string? svg)
    {
        container.Border(0.6f).BorderColor(Palette.Hairline).CornerRadius(8).Padding(12).Column(col =>
        {
            col.Spacing(6);
            col.Item().Text("Transfers over time").SemiBold().FontSize(10);
            col.Item().Text(x =>
            {
                x.DefaultTextStyle(s => s.FontSize(8).FontColor(Palette.InkSecondary));
                x.Span($"Inside a bank {Formatting.Money(t.Inside, currency)} · between banks {Formatting.Money(t.Between, currency)} · sent outside the app {Formatting.Money(t.SentOutside, currency)} · received from outside the app {Formatting.Money(t.ReceivedOutside, currency)}");
                if (t.Lost is { } lost) x.Span($" · lost to exchange and fees {Formatting.Money(lost, currency)}");
            });
            if (t.Lanes.Count == 0) col.Item().Text("No transfers in this period.").FontSize(8.5f).FontColor(Palette.InkSecondary);
            else if (svg is not null && ViewBox(svg) is { } box)
                // Drawn as on the screen, as wide as the page, as tall as its proportions ask.
                col.Item().PaddingTop(4).Height((float)(box.Height * 508 / box.Width)).Svg(svg);
        });
    }

    /// <summary>The width and height of a drawing's viewBox, or null.</summary>
    internal static (double Width, double Height)? ViewBox(string svg)
    {
        var m = System.Text.RegularExpressions.Regex.Match(svg, @"viewBox=""[-\d.]+[ ,]+[-\d.]+[ ,]+([\d.]+)[ ,]+([\d.]+)""");
        if (!m.Success) return null;
        var (w, h) = (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        return w > 0 && h > 0 ? (w, h) : null;
    }

    /// <summary>The global part is shown when there is more than one bank, or anything converted.</summary>
    public static bool ShowsGlobal(PeriodReport r) => r.Banks.Count > 1 || r.Conversion.Lines.Count > 0;

    private static byte[] Document(string title, string subtitle, DateTime generatedAt, Action<ColumnDescriptor> content)
    {
        Initialize();
        var doc = QuestPDF.Fluent.Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.MarginHorizontal(40);
            page.MarginVertical(36);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontFamily("Inter").FontSize(9).FontColor(Palette.Ink));

            page.Header().PaddingBottom(14).Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text("FINANCES · PERIOD REPORT").FontSize(7.5f).LetterSpacing(0.08f).SemiBold().FontColor(Palette.InkMuted);
                    row.AutoItem().Text($"Generated {generatedAt.ToString("dd MMMM yyyy", Formatting.English)}").FontSize(7.5f).FontColor(Palette.InkMuted);
                });
                // The title in full on the first page only: the footer of every page names the period.
                col.Item().ShowOnce().PaddingTop(6).Text(title).FontSize(17).SemiBold();
                col.Item().ShowOnce().PaddingTop(2).Text(subtitle).FontSize(8.5f).FontColor(Palette.InkSecondary);
            });

            page.Content().Column(col =>
            {
                col.Spacing(16);
                content(col);
            });

            page.Footer().PaddingTop(10).Row(row =>
            {
                row.RelativeItem().Text(title).FontSize(7).FontColor(Palette.InkMuted);
                row.AutoItem().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7).FontColor(Palette.InkMuted));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        }));
        return doc.GeneratePdf();
    }

    /// <summary>One currency's totals, then its statements and its charts (each when asked).</summary>
    /// <param name="operations">The operations the charts are drawn from: every bank's for all of them together (its summary holds only totals).</param>
    private static void Part(ColumnDescriptor col, PeriodSummary s, IReadOnlyList<TransactionView> operations, Options o, string dateFormat, bool tables, bool charts)
    {
        bool IsMove(TransactionView t) => Categories.Get(t.CategoryId).Kind == CategoryKind.Transfer;
        // Same split as the screen: every income in its own table (the earned part of an investment coming back
        // included), recurring payments apart, then movements; the main table keeps the other spending.
        // The purchases of a deferred debit card are in their own table only.
        var counted = s.Transactions.Where(t => !t.Deferred).ToList();
        var deferred = s.Transactions.Where(t => t.Deferred).ToList();
        var income = counted.Where(t => t.Amount > 0 && !IsMove(t))
            .Concat(counted.Where(t => IsMove(t) && t.Earned is > 0).Select(t => t with { Amount = t.Earned!.Value, Brand = t.Brand + " (earned part)" }))
            .OrderBy(t => t.Date).ToList();
        var main = Movements.Once(counted).Where(t => t.Recurring is null && !(t.Amount > 0 && !IsMove(t)) && (o.Transfers == "inline" || !IsMove(t))).ToList();
        var recurringOut = counted.Where(t => t.Recurring is not null && t.Amount < 0).ToList();
        col.Item().ShowEntire().Column(t =>
        {
            t.Spacing(8);
            t.Item().Element(c => Totals(c, s));
            t.Item().Element(c => Ratios(c, s));
            if (s.Held is { } held) t.Item().Element(c => Held(c, held, s.Currency, dateFormat));
        });
        if (tables)
        {
            // As on the screen: what the non-recurring table spends (transfers listed with it are not spending), and
            // beyond a month what the recurring payments and the income come to a month.
            var mainSpent = main.Where(t => t.Amount < 0 && !IsMove(t)).Sum(t => -t.Amount);
            var months = Math.Max(1, (int)Math.Round((DateOnly.ParseExact(s.To, "yyyy-MM-dd").DayNumber - DateOnly.ParseExact(s.From, "yyyy-MM-dd").DayNumber) / 30.44, MidpointRounding.AwayFromZero));
            string? Monthly(decimal v) => s.Granularity == Granularity.Month ? null : $"about {Formatting.Money(decimal.Round(v / months, 2), s.Currency)} a month";
            col.Item().EnsureSpace(SectionStart).Element(c => Section(c, "Non-recurring expenses", main.Count, mainSpent, null, s, Palette.NegativeSoft,
                x => OperationsTable(x, main, s, dateFormat, "No other spending in this period.")));
            if (recurringOut.Count > 0)
                col.Item().EnsureSpace(SectionStart).Element(c => Section(c, "Recurring payments & subscriptions", recurringOut.Count, s.RecurringExpenses, Monthly(s.RecurringExpenses), s, Palette.NegativeSoft,
                    x => OperationsTable(x, recurringOut, s, dateFormat, "", frequency: true)));
            if (deferred.Count > 0)
                col.Item().EnsureSpace(SectionStart).Element(c => Section(c, "Deferred expenses", deferred.Count, s.DeferredExpenses, null, s, Palette.DeferredSoft,
                    x => OperationsTable(x, deferred, s, dateFormat, "", frequency: true)));
            if (income.Count > 0)
                col.Item().EnsureSpace(SectionStart).Element(c => Section(c, "Income", income.Count, s.Earnings, Monthly(s.Earnings), s, Palette.PositiveSoft,
                    x => OperationsTable(x, income, s, dateFormat, "", frequency: true)));
            if (o.Transfers is "separate" or "table" && s.Movements.Count > 0)
                col.Item().EnsureSpace(SectionStart).Element(c => Section(c, "Transfers, card payments & investments", s.Movements.Count, s.Movements.Sum(m => m.Amount), null, s, Palette.Surface,
                    x => MovementsTable(x, s.Movements, s, dateFormat)));
        }
        if (!charts) return;
        var byCategory = o.TopLevelCategories ? s.ByTopCategory : s.ByCategory;
        Pie(col, "Expenses per category", o.PieShowAll ? byCategory : SummaryService.FoldPie(byCategory), s.Currency);
        Pie(col, "Expenses per brand", o.BrandPieShowAll ? s.ByBrand : s.BrandPie, s.Currency);
        Pie(col, "Recurring payments & subscriptions", o.PieShowAll ? s.RecurringExpensePie : SummaryService.FoldPie(s.RecurringExpensePie), s.Currency, "No recurring payments in this period.");
        Pie(col, "Income", o.PieShowAll ? s.IncomePie : SummaryService.FoldPie(s.IncomePie), s.Currency, "No income in this period.");
        Pie(col, "Tags", o.PieShowAll ? s.TagPie : SummaryService.FoldPie(s.TagPie), s.Currency, "No tagged expenses in this period.");
        // What was bought with a deferred debit card, in the same pies after them: detail only, its debit is in the ones above.
        if (s.Deferred is { } later) DeferredPies(col, later, s.Currency, o);
        col.Item().ShowEntire().Element(c => SeriesBlock(c, s));
        col.Item().ShowEntire().Element(c => LinesBlock(c, s, operations, byCategory, o.TopLevelCategories));
        if (s.Deferred is not null)
            col.Item().ShowEntire().Element(c => LinesBlock(c, s, operations, o.TopLevelCategories ? s.Deferred.ByTopCategory : s.Deferred.ByCategory, o.TopLevelCategories, deferred: true));
    }

    private static void DeferredPies(ColumnDescriptor col, DeferredSpending later, string currency, Options o)
    {
        var categories = o.TopLevelCategories ? later.ByTopCategory : later.ByCategory;
        Pie(col, "Deferred expenses per category", o.PieShowAll ? categories : SummaryService.FoldPie(categories), currency);
        Pie(col, "Deferred expenses per brand", o.BrandPieShowAll ? later.ByBrand : SummaryService.FoldPie(later.ByBrand), currency);
        Pie(col, "Deferred recurring payments & subscriptions", o.PieShowAll ? later.RecurringPie : SummaryService.FoldPie(later.RecurringPie), currency, "No recurring payments in this period.");
        Pie(col, "Deferred expenses per tag", o.PieShowAll ? later.TagPie : SummaryService.FoldPie(later.TagPie), currency, "No tagged expenses in this period.");
    }

    /// <summary>
    /// A pie and its legend: kept on one page, unless its legend is longer than a page (every brand of years of
    /// operations): then it starts on a new page when little room is left, and its legend goes on over the next.
    /// </summary>
    private static void Pie(ColumnDescriptor col, string title, List<Slice> slices, string currency, string empty = "No expenses in this period.")
    {
        if (slices.Count <= 40) col.Item().ShowEntire().Element(c => PieBlock(c, title, slices, currency, empty));
        else col.Item().EnsureSpace(260).Element(c => PieBlock(c, title, slices, currency, empty));
    }

    /// <summary>How the global figures were converted: the source of the rates, the method, and every bank's currency before and after.</summary>
    private static void ConversionBlock(IContainer container, Conversion c, string dateFormat)
    {
        container.Background(Palette.Surface).CornerRadius(8).Padding(12).Column(col =>
        {
            col.Spacing(6);
            col.Item().Text("How amounts are converted").FontSize(10).SemiBold();
            col.Item().Text($"Rates: {c.Source}, rates against {c.Base} ({c.Url}){(c.Latest is { } latest ? $", published up to {Day(latest, dateFormat)}" : "")}.").FontSize(8);
            col.Item().Text("Each operation is converted at the rate published for its own day (on a weekend or holiday, the last rate published before it). "
                + $"Between two currencies other than {c.Base} the rate goes through {c.Base}, the same day. Each converted amount is rounded to the cent. Totals add the rounded amounts.").FontSize(8);
            if (c.Lines.Count == 0)
            {
                col.Item().Text($"Nothing to convert: every amount is in {c.To}.").FontSize(8);
                return;
            }
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(d => { d.RelativeColumn(1.9f); d.RelativeColumn(1.1f); d.RelativeColumn(1f); d.RelativeColumn(2.25f); d.RelativeColumn(2.25f); d.RelativeColumn(2.6f); });
                foreach (var h in new[] { "Bank", "Currency", "Operations", "Earnings", "Expenses", "Rate (lowest to highest)" })
                    table.Cell().PaddingBottom(4).Text(h).FontSize(7.5f).SemiBold().FontColor(Palette.InkSecondary);
                foreach (var l in c.Lines)
                {
                    table.Cell().Text(l.Group).FontSize(8);
                    table.Cell().Text($"{l.From} to {l.To}").FontSize(8);
                    table.Cell().Text(l.Operations.ToString(CultureInfo.InvariantCulture)).FontSize(8);
                    table.Cell().Text($"{Formatting.Money(l.Earnings, l.From)} = {Formatting.Money(l.ConvertedEarnings, l.To)}").FontSize(8).EnableFontFeature("tnum");
                    table.Cell().Text($"{Formatting.Money(l.Expenses, l.From)} = {Formatting.Money(l.ConvertedExpenses, l.To)}").FontSize(8).EnableFontFeature("tnum");
                    table.Cell().Text(l.LowestRate is { } lo ? $"1 {l.From} = {Formatting.Number(lo.ToString("0.######", CultureInfo.InvariantCulture))}{(l.HighestRate != lo ? " to " + Formatting.Number(l.HighestRate!.Value.ToString("0.######", CultureInfo.InvariantCulture)) : "")} {l.To}" : "-").FontSize(8);
                }
            });
            foreach (var l in c.Lines.Where(l => l.Unconverted > 0))
                col.Item().Text($"{l.Group}: {l.Unconverted} operation{(l.Unconverted == 1 ? "" : "s")} in {l.From} ({Formatting.Money(l.UnconvertedAmount, l.From)}) left out, no rate known for their day.").FontSize(8).FontColor(Palette.Negative);
        });
    }

    private static string Day(string iso, string dateFormat) => Formatting.FormatDate(DateOnly.ParseExact(iso, "yyyy-MM-dd"), dateFormat);

    /// <summary>The room a table needs to start on a page (its title, its header and a few rows): else it starts on the next.</summary>
    private const int SectionStart = 120;

    /// <summary>A titled table (with how many rows it holds) and its total in the corner, what it comes to a month below it when given.</summary>
    private static void Section(IContainer container, string title, int count, decimal total, string? monthly, PeriodSummary s, string tint, Action<IContainer> body)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(4).Row(r =>
            {
                r.RelativeItem().AlignBottom().Text(t =>
                {
                    t.Span(title).SemiBold().FontSize(10.5f);
                    t.Span($"   {Formatting.Number(count.ToString("N0", Formatting.English))}").FontSize(9).FontColor(Palette.InkMuted).EnableFontFeature("tnum");
                });
                var per = s.Granularity == Granularity.Month ? "this month" : s.Granularity == Granularity.Year ? "this year" : "over the period";
                r.AutoItem().Column(c =>
                {
                    // The total sits on a faint tint: red for payments, green for income.
                    c.Item().AlignRight().Background(tint).CornerRadius(5).PaddingHorizontal(7).PaddingVertical(3)
                        .Text($"Total {per}: {Formatting.Money(total, s.Currency)}").SemiBold().FontSize(9).EnableFontFeature("tnum");
                    if (monthly is not null) c.Item().PaddingTop(2).AlignRight().Text(monthly).FontSize(7.5f).FontColor(Palette.InkMuted).EnableFontFeature("tnum");
                });
            });
            col.Item().Element(body);
        });
    }

    /// <summary>The names of the tags an operation carries (its own and its category's), joined.</summary>
    private static string TagText(long[]? ids, PeriodSummary s) =>
        ids is null or { Length: 0 } ? "" : string.Join(", ", ids.Select(id => s.Tags.FirstOrDefault(t => t.Id == id)?.Name).Where(n => n is not null));

    private static void OperationsTable(IContainer container, List<TransactionView> rows, PeriodSummary s, string dateFormat, string empty, bool frequency = false)
    {
        var currency = s.Currency;
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(108);
                c.RelativeColumn(1.1f);
                c.RelativeColumn(1.4f);
                c.RelativeColumn(0.8f);
                if (frequency) c.ConstantColumn(72);
                c.ConstantColumn(92);
            });
            var columns = frequency ? 6u : 5u;
            table.Header(h =>
            {
                IContainer Head(IContainer c) => c.BorderBottom(0.8f).BorderColor("#c9c8c3").PaddingVertical(5).PaddingHorizontal(4);
                h.Cell().Element(Head).Text("Date").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("Category").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("Brand Name").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("Tags").SemiBold().FontSize(8);
                if (frequency) h.Cell().Element(Head).Text("Comes back").SemiBold().FontSize(8);
                h.Cell().Element(Head).AlignRight().Text($"Amount ({currency})").SemiBold().FontSize(8);
            });
            if (rows.Count == 0)
            {
                table.Cell().ColumnSpan(columns).PaddingVertical(10).PaddingHorizontal(4).Text(empty).FontColor(Palette.InkMuted);
                return;
            }
            foreach (var t in rows)
            {
                // A row is never cut between two pages.
                IContainer Cell(IContainer c) => c.ShowEntire().BorderBottom(0.5f).BorderColor(Palette.Hairline).PaddingVertical(4).PaddingHorizontal(4);
                var cat = Categories.Get(t.CategoryId);
                var transfer = cat.Kind == CategoryKind.Transfer;
                table.Cell().Element(Cell).Text(Day(t.Date, dateFormat)).EnableFontFeature("tnum");
                table.Cell().Element(Cell).Text(cat.Name).FontColor(transfer ? Palette.InkMuted : Palette.Ink);
                table.Cell().Element(Cell).Text(t.Brand).ClampLines(1);
                table.Cell().Element(Cell).Text(TagText(t.Tags, s)).FontColor(Palette.InkSecondary).ClampLines(1);
                if (frequency) table.Cell().Element(Cell).Text(t.Recurring ?? "").FontColor(Palette.InkSecondary);
                table.Cell().Element(Cell).AlignRight().Text(Formatting.Money(t.Amount, t.Currency, sign: true)).EnableFontFeature("tnum")
                    .FontColor(t.Deferred ? Palette.Deferred : transfer ? Palette.InkMuted : t.Amount > 0 ? Palette.Positive : Palette.Ink);
            }
        });
    }

    private static void MovementsTable(IContainer container, List<MovementView> rows, PeriodSummary s, string dateFormat)
    {
        var currency = s.Currency;
        var byId = s.Transactions.ToDictionary(t => t.Id);
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                // The date on one line; the names of the accounts on two when they are long.
                c.ConstantColumn(88);
                c.ConstantColumn(92);
                c.RelativeColumn(1f);
                c.RelativeColumn(1f);
                c.RelativeColumn(1.2f);
                c.RelativeColumn(0.5f);
                c.ConstantColumn(70);
            });
            table.Header(h =>
            {
                IContainer Head(IContainer c) => c.BorderBottom(0.8f).BorderColor("#c9c8c3").PaddingVertical(5).PaddingHorizontal(4);
                h.Cell().Element(Head).Text("Date").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("Category").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("Description").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("From").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("To").SemiBold().FontSize(8);
                h.Cell().Element(Head).Text("Tags").SemiBold().FontSize(8);
                h.Cell().Element(Head).AlignRight().Text($"Amount ({currency})").SemiBold().FontSize(8);
            });
            foreach (var m in rows)
            {
                // A row is never cut between two pages.
                IContainer Cell(IContainer c) => c.ShowEntire().BorderBottom(0.5f).BorderColor(Palette.Hairline).PaddingVertical(4).PaddingHorizontal(4);
                table.Cell().Element(Cell).Text(Day(m.Date, dateFormat)).EnableFontFeature("tnum").FontSize(8f).ClampLines(1);
                table.Cell().Element(Cell).Text(Categories.Get(m.CategoryId).Name).FontSize(8f).FontColor(Palette.InkSecondary).ClampLines(2);
                table.Cell().Element(Cell).Text(m.Label).FontSize(8f).ClampLines(2);
                table.Cell().Element(Cell).Text(m.From).FontSize(8f).SemiBold().FontColor(m.FromOutside ? Palette.OutsideInk : Palette.Ink).ClampLines(2);
                table.Cell().Element(Cell).Text("→ " + m.To).FontSize(8f).SemiBold().FontColor(m.ToOutside ? Palette.OutsideInk : Palette.Ink).ClampLines(2);
                table.Cell().Element(Cell).Text(TagText(byId.GetValueOrDefault(m.EditId)?.Tags, s)).FontSize(8f).FontColor(Palette.InkSecondary).ClampLines(1);
                table.Cell().Element(Cell).AlignRight().Text(Formatting.Money(m.Amount, currency)).EnableFontFeature("tnum").FontSize(8f);
            }
        });
    }

    private static void Totals(IContainer container, PeriodSummary s)
    {
        var balanceColor = s.Balance > 0 ? Palette.Positive : s.Balance < 0 ? Palette.Negative : Palette.Ink;
        var balanceBack = s.Balance > 0 ? Palette.PositiveStrong : s.Balance < 0 ? Palette.NegativeStrong : Palette.Surface;
        container.Row(row =>
        {
            row.Spacing(8);
            // Four boxes instead of three: a little smaller, for the longest amounts.
            var size = s.DeferredExpenses != 0 ? 12.5f : 15f;
            void Stat(string label, string value, string color, string back)
            {
                row.RelativeItem().Background(back).CornerRadius(8).Padding(12).Column(c =>
                {
                    c.Item().Text(label).FontSize(8).FontColor(Palette.InkSecondary);
                    c.Item().PaddingTop(3).Text(value).FontSize(size).SemiBold().FontColor(color).EnableFontFeature("tnum");
                });
            }
            // Expenses faintly red, earnings faintly green, the balance more strongly in the colour of its sign.
            Stat("Earnings", Formatting.Money(s.Earnings, s.Currency), Palette.Ink, Palette.PositiveSoft);
            Stat("Expenses", Formatting.Money(s.Expenses, s.Currency), Palette.Ink, Palette.NegativeSoft);
            // What was bought with a deferred debit card, in yellow: in none of the other figures.
            if (s.DeferredExpenses != 0) Stat("Deferred expenses", Formatting.Money(s.DeferredExpenses, s.Currency), Palette.Deferred, Palette.DeferredSoft);
            Stat("Balance", Formatting.Money(s.Balance, s.Currency, sign: true), balanceColor, balanceBack);
        });
    }

    /// <summary>The balance at the start of the period, an arrow with what it changed by, and the balance at the end.</summary>
    private static void Held(IContainer container, BalanceChange held, string currency, string dateFormat)
    {
        var color = held.Change > 0 ? Palette.Positive : held.Change < 0 ? Palette.Negative : Palette.InkSecondary;
        container.Border(0.6f).BorderColor(Palette.Hairline).CornerRadius(8).PaddingVertical(10).PaddingHorizontal(12).Column(col =>
        {
            col.Item().Row(row =>
            {
                row.Spacing(12);
                void Side(string day, decimal amount) => row.AutoItem().Column(c =>
                {
                    c.Item().Text(Formatting.FormatDate(DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture), dateFormat)).FontSize(8).FontColor(Palette.InkSecondary);
                    c.Item().PaddingTop(3).Text(Formatting.Money(amount, currency)).FontSize(13).SemiBold().EnableFontFeature("tnum");
                });
                Side(held.From, held.Start);
                row.RelativeItem().AlignMiddle().Column(c =>
                {
                    c.Item().AlignCenter().Text(Formatting.Money(held.Change, currency, sign: true)).FontSize(11).SemiBold().FontColor(color).EnableFontFeature("tnum");
                    c.Item().Height(8).Row(arrow =>
                    {
                        arrow.RelativeItem().AlignMiddle().LineHorizontal(1.2f).LineColor(color);
                        arrow.ConstantItem(7).Svg($"<svg viewBox=\"0 0 7 8\" xmlns=\"http://www.w3.org/2000/svg\"><path d=\"M0 0L7 4L0 8Z\" fill=\"{color}\"/></svg>");
                    });
                });
                Side(held.To, held.End);
            });
            foreach (var g in held.Unknown.GroupBy(u => u.NoRate))
                col.Item().PaddingTop(6).Text($"{(g.Key ? "No exchange rate, left out" : "Balance not in the files, counted from 0")}: {string.Join(", ", g.Select(u => u.Account))}")
                    .FontSize(8).FontColor(Palette.Deferred);
        });
    }

    private static string Percent(double? share) => share is { } v ? Formatting.Percent($"{Math.Round(v * 100) + 0.0:0}") : "-"; // (+ 0.0: never "-0")

    /// <summary>The subscription burden (recurring payments, rent excluded) and the share of earnings spent.</summary>
    private static void Ratios(IContainer container, PeriodSummary s)
    {
        container.Row(row =>
        {
            row.Spacing(8);
            void Stat(string label, string value, string note)
            {
                row.RelativeItem().Background(Palette.Surface).CornerRadius(8).Padding(12).Column(c =>
                {
                    c.Item().Text(label).FontSize(8).FontColor(Palette.InkSecondary);
                    c.Item().PaddingTop(3).Text(value).FontSize(15).SemiBold().EnableFontFeature("tnum");
                    c.Item().PaddingTop(2).Text(note).FontSize(7.5f).FontColor(Palette.InkMuted);
                });
            }
            Stat("Recurring payments, rent excluded", Formatting.Money(s.RecurringWithoutHousing, s.Currency),
                $"{Percent(s.RecurringWithoutHousingShare)} of earnings");
            Stat("Expenses / earnings", Percent(s.ExpensesShare),
                $"{Formatting.Money(s.Expenses, s.Currency)} spent of {Formatting.Money(s.Earnings, s.Currency)} earned");
        });
    }

    private static void PieBlock(IContainer container, string title, List<Slice> slices, string currency, string empty = "No expenses in this period.")
    {
        container.Border(0.6f).BorderColor(Palette.Hairline).CornerRadius(8).Padding(12).Column(col =>
        {
            col.Item().Text(title).SemiBold().FontSize(10);
            if (slices.Count == 0)
            {
                col.Item().PaddingTop(10).Text(empty).FontColor(Palette.InkMuted);
                return;
            }
            var dense = slices.Count > 16;
            col.Item().PaddingTop(8).Row(row =>
            {
                row.ConstantItem(96).Height(96).Svg(SvgCharts.Donut(slices, 96));
                row.ConstantItem(28);
                row.RelativeItem().AlignMiddle().Column(legend =>
                {
                    legend.Spacing(dense ? 2 : 4);
                    for (var i = 0; i < slices.Count; i++)
                    {
                        var sl = slices[i];
                        var size = dense ? 7.5f : 8.5f;
                        var color = SvgCharts.SliceColor(i, sl.Key);
                        legend.Item().Row(r =>
                        {
                            r.ConstantItem(7).Height(7).OffsetY(2).CornerRadius(1.5f).Background(color);
                            r.ConstantItem(5);
                            r.RelativeItem().Text(sl.Label).FontSize(size).ClampLines(1);
                            r.ConstantItem(90).AlignRight().Text(Formatting.Money(sl.Amount, currency)).FontSize(size).EnableFontFeature("tnum");
                            r.ConstantItem(50).AlignRight().Text(Formatting.Percent((sl.Share * 100).ToString("0.00", CultureInfo.InvariantCulture))).FontSize(size).FontColor(Palette.InkSecondary).EnableFontFeature("tnum");
                        });
                    }
                });
            });
            col.Item().PaddingTop(6).AlignRight().Text($"Total {Formatting.Money(slices.Sum(x => x.Amount), currency)}").FontSize(7.5f).FontColor(Palette.InkSecondary);
        });
    }

    /// <summary>A small square of a colour and its name (and amount), as in a chart's legend.</summary>
    private static void Key(TextDescriptor t, string color, string label, string? amount = null)
    {
        // A name and its amount stay on one line (non-breaking spaces).
        t.Span("■ ").FontColor(color).FontSize(9);
        t.Span(label.Replace(' ', ' ')).FontColor(Palette.InkSecondary);
        if (amount is not null) t.Span(" " + amount).FontColor(Palette.Ink).EnableFontFeature("tnum");
        t.Span("      ");
    }

    /// <summary>The income and the expenses of each day, month or year, side by side (as on the screen).</summary>
    private static void SeriesBlock(IContainer container, PeriodSummary s)
    {
        container.Border(0.6f).BorderColor(Palette.Hairline).CornerRadius(8).Padding(12).Column(col =>
        {
            col.Item().Text($"Income and expenses per {s.SeriesUnit}").SemiBold().FontSize(10);
            col.Item().PaddingTop(4).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(7.5f));
                Key(t, Palette.Positive, "Income");
                Key(t, Palette.Negative, "Expenses");
                if (s.Deferred is not null) Key(t, Palette.DeferredBar, "Deferred expenses");
            });
            col.Item().PaddingTop(6).Height(150).Svg(size => SvgCharts.Bars(s.Series, size.Width, size.Height, s.Currency));
        });
    }

    /// <summary>
    /// The expenses of each category over the period, one point a day (within a month) or a month, as the screen draws
    /// them at first: the five largest categories and their total. The legend gives every line's amount and the total of
    /// every expense.
    /// </summary>
    private static void LinesBlock(IContainer container, PeriodSummary s, IReadOnlyList<TransactionView> operations, List<Slice> categories, bool topLevel, bool deferred = false)
    {
        var lines = SvgCharts.CategoryLines(s, operations, categories, topLevel, deferred);
        container.Border(0.6f).BorderColor(Palette.Hairline).CornerRadius(8).Padding(12).Column(col =>
        {
            col.Item().Text($"{(deferred ? "Deferred expenses" : "Expenses")} per category, per {lines.Unit}").SemiBold().FontSize(10);
            if (categories.Count == 0)
            {
                col.Item().PaddingTop(10).Text("No expenses in this period.").FontColor(Palette.InkMuted);
                return;
            }
            col.Item().PaddingTop(4).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(7.5f).LineHeight(1.5f));
                Key(t, Palette.Ink, "Five largest together", Formatting.Money(categories.Take(5).Sum(c => c.Amount), s.Currency));
                for (var i = 0; i < Math.Min(5, categories.Count); i++)
                    Key(t, SvgCharts.SliceColor(i, categories[i].Key), categories[i].Label, Formatting.Money(categories[i].Amount, s.Currency));
                t.Span(deferred ? "Every deferred expense " : "Every expense ").FontColor(Palette.InkSecondary);
                t.Span(Formatting.Money(categories.Sum(c => c.Amount), s.Currency)).EnableFontFeature("tnum");
            });
            col.Item().PaddingTop(6).Height(170).Svg(size => SvgCharts.Lines(lines, size.Width, size.Height, s.Currency));
        });
    }

    private static void FlowBlock(IContainer container, PeriodSummary s)
    {
        // The diagram keeps its proportions: drawn 508 points wide, as tall as its layout asks.
        var height = s.Diagram.Height * 508 / s.Diagram.Width;
        container.Border(0.6f).BorderColor(Palette.Hairline).CornerRadius(8).Padding(12).Column(col =>
        {
            col.Item().Text("Money moved: transfers, card payments & investments").SemiBold().FontSize(10);
            col.Item().PaddingTop(3).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Palette.InkSecondary));
                t.Span("→ ").FontColor(Palette.Accent).SemiBold();
                t.Span("between your accounts      ");
                t.Span("→ ").FontColor(Palette.OutsideInk).SemiBold();
                t.Span("to or from outside the app (accounts not imported, other people, investments)");
            });
            col.Item().PaddingTop(8).Height((float)height).Svg(size => SvgCharts.FlowDiagram(s.Diagram, size.Width, size.Height, s.Currency));
        });
    }

    /// <summary>File name for a report: "Finances 2025-10.pdf", "Finances 2025.pdf" or "Finances 2023-01-01 to 2025-12-31.pdf".</summary>
    public static string FileName(PeriodSummary s) => s.Granularity switch
    {
        Granularity.Month => $"Finances {s.From[..7]}.pdf",
        Granularity.Year => $"Finances {s.From[..4]}.pdf",
        _ => $"Finances {s.From} to {s.To}.pdf",
    };

    internal static Assembly Assembly => typeof(ReportBuilder).Assembly;
}
