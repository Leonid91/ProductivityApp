using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ProductivityApp.Finance.Testing;

/// <summary>
/// Fictitious statements in the layout of 2026 of the Caisse d'Epargne ("Votre relevé de comptes"): first the balance of
/// every account in a summary, abbreviated and with its whole number ("LIV.A EN CPTE N° 01234 55555 ..."), then each
/// account in detail with its short number. One column of amounts, the sign printed apart before each; a value date;
/// the operations in parts, each under a bold title (transfers received, cheques, bank fees "POUR UN TOTAL DE", the
/// purchases of a deferred card with the sum taken, withdrawals, direct debits); references under the label, closer than
/// the next operation; balances "SOLDE CREDITEUR AU" (or "DEBITEUR") above and under the operations and no period. The
/// heading is printed again on each page with the account "(suite)" in it, and a label can go on after it.
/// The accounts, the people, the shops and the amounts are invented.
/// </summary>
public static class CaisseEpargneSectionsGenerator
{
    /// <param name="Lines">The label's first line, then the lines under it.</param>
    /// <param name="BreakAfterLine">The page ends after this many of its lines (0: it does not).</param>
    public sealed record Operation(DateOnly Date, string[] Lines, decimal Amount, int BreakAfterLine = 0);

    /// <param name="Note">The second line of the title, not bold as a whole ("montant prélevé le 04/03 : 86,40 €").</param>
    public sealed record Part(string Title, string? Note, Operation[] Operations);

    public sealed record Account(string Title, string Short, string Number, decimal Opening, Part[] Parts)
    {
        public IEnumerable<Operation> Operations => Parts.SelectMany(p => p.Operations);
        public decimal Closing => Opening + Operations.Sum(o => o.Amount);
    }

    private static readonly DateOnly Start = new(2025, 3, 1);
    public static readonly DateOnly End = new(2025, 3, 31);

    private static DateOnly Day(int d) => new(2025, 3, d);

    /// <summary>A current account over three pages: 15 operations, one label cut by the foot of the first page.</summary>
    public static readonly Account Current = new("COMPTE DE DEPOT", "COMPTE DE DEPOT", "04012345678", 412.30m,
    [
        new("VIREMENTS RECUS", null,
        [
            new(Day(2), ["VIR SEPA CARSAT EXEMPLE", "RETRAITE PERSONNELLE", "-Réf. donneur d'ordre : 100200300"], 1320.45m),
            new(Day(4), ["VIR SEPA MME ALEX SAMPLE", "VIREMENT VERS COMPTE N° 04012345678"], 150.00m),
            new(Day(9), ["VIR SEPA AGIRC ARRCO EXEMPLE", "REF : 0001112223/400500600", "M.1 1/2025 ALEX SAMPLE", "-Réf. donneur d'ordre : 400500600"], 1215.10m, BreakAfterLine: 3),
        ]),
        new("PAIEMENTS CHEQUES", null, [new(Day(12), ["CHEQUE N°0000123"], -95.00m)]),
        new("FRAIS BANCAIRES ET COTISATIONS POUR UN TOTAL DE + 0,00 €", null,
        [
            new(Day(17), ["* COTIS FORMULE EXEMPLE"], -8.20m),
            new(Day(17), ["* REMB COTIS FORMULE EXEMPLE"], 8.20m),
        ]),
        new("PAIEMENTS DIFFERES carte bancaire N° 1234 ALEX SAMPLE", "montant prélevé le 04/03 : 1 086,40 €",
        [
            new(Day(4), ["CB BOULANGERIE DU PORT FACT 030225"], -6.40m),
            new(Day(4), ["CB CARREFOUR MARKET FACT 080225"], -80.00m),
            new(Day(4), ["CB PHIE EXEMPLE FACT 130225"], -1000.00m, BreakAfterLine: 1),
        ]),
        new("RETRAITS carte bancaire N° 1234 ALEX SAMPLE", null, [new(Day(5), ["RETRAIT DAB 0001234 050325 09H30"], -40.00m)]),
        new("PRELEVEMENTS", null,
        [
            new(Day(5), ["ECH PRET 0000001 DU 05/03/25"], -510.12m),
            new(Day(5), ["PRLV EDF clients particuliers", "Numero de client : 1000000001", "-Réf. du mandat : ++MM1000000001"], -64.90m),
            new(Day(6), ["VIR SEPA MME ALEX SAMPLE", "VIR. VERS LIVRET A"], -260.00m),
            new(Day(9), ["PRLV BPCE ASSURANCES IARD", "-Réf. donneur d'ordre : 100000001"], -12.75m),
            new(Day(20), ["ACHAT EXEMPLE ACT.FR SICAV"], -27.50m),
        ]),
    ]);

    /// <summary>A savings book, named in full in the detail and abbreviated in the summary.</summary>
    public static readonly Account Savings = new("LIVRET A", "LIV.A EN CPTE", "00387654321", 5000.00m,
        [new("VIREMENTS RECUS", null, [new(Day(6), ["VIR SEPA MME ALEX SAMPLE", "VIR. VERS LIVRET A"], 260.00m)])]);

    /// <summary>A current account overdrawn at the end of the month.</summary>
    public static readonly Account Overdrawn = Current with
    {
        Opening = 60.00m,
        Parts = [new("PRELEVEMENTS", null, [new(Day(5), ["PRLV EDF clients particuliers"], -64.90m), new(Day(9), ["PRLV ORANGE SA"], -31.20m)])],
    };

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>"1 234,56", grouped with a plain space as the bank prints it.</summary>
    private static string Money(decimal v) => Math.Abs(v).ToString("#,##0.00", Fr).Replace('\u202F', ' ').Replace('\u00A0', ' ');

    private static string Balance(decimal v, DateOnly day) => $"SOLDE {(v < 0 ? "DEBITEUR" : "CREDITEUR")} AU {day:dd/MM/yyyy}";

    public static byte[] Pdf(params Account[] accounts) => Draw(accounts, accounts);

    /// <summary>One account in detail, the others only listed in the summary (a savings book without operations this month).</summary>
    public static byte[] PdfListing(Account account, params Account[] listed) => Draw([account, .. listed], [account]);

    private static byte[] Draw(Account[] listed, Account[] accounts)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginVertical(36);
            page.MarginLeft(42);
            page.MarginRight(40);
            page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(8));
            page.Header().Height(60).Text("CAISSE D'EPARGNE EXEMPLE").FontSize(12);
            page.Content().Column(col =>
            {
                Summary(col, listed);
                foreach (var account in accounts) Detail(col, account);
                col.Item().PaddingTop(6).PaddingLeft(140).Text("Les lignes d'opérations correspondant à des frais et cotisations commencent par une étoile.").FontSize(6.5f);
            });
            page.Footer().Text("Caisse d'Epargne et de Prévoyance Exemple, société anonyme à directoire, 1 rue de l'Exemple 75000 VILLE EXEMPLE").FontSize(6);
        })).GeneratePdf();
    }

    private static void Summary(ColumnDescriptor col, Account[] accounts)
    {
        col.Item().Text($"Votre relevé de comptes N° 3 au {End:dd/MM/yyyy}").FontSize(12).Bold();
        col.Item().PaddingTop(14).Row(r => { r.RelativeItem().Text("SYNTHESE DE VOS COMPTES").Bold(); r.AutoItem().Text("EN EUR").Bold(); });
        col.Item().PaddingTop(6).Text("MME ALEX SAMPLE").Bold();
        foreach (var a in accounts)
            col.Item().PaddingTop(5).Row(r =>
            {
                r.RelativeItem().Text($"{a.Short} N° 01234 55555 {a.Number}");
                r.ConstantItem(110).Text($"Solde au {End:dd/MM/yyyy}");
                Amount(r.ConstantItem(70), a.Closing, bold: false);
            });
        // An account the detail has nothing about.
        col.Item().PaddingTop(5).Row(r => { r.RelativeItem().Text("P.E.L N° 01234 55555 00399999999"); r.ConstantItem(110).Text($"Solde au {End:dd/MM/yyyy}"); Amount(r.ConstantItem(70), 7500m, bold: false); });
        col.Item().PaddingTop(24).Text("DETAIL DE VOS OPERATIONS").FontSize(11).Bold();
    }

    private static void Detail(ColumnDescriptor col, Account a)
    {
        col.Item().PaddingTop(12).Text("MME ALEX SAMPLE").Bold();
        col.Item().Text($"{a.Title} - N° {a.Number}").Bold();
        col.Item().PaddingTop(6).Column(h =>
        {
            Row(h.Item(), "DATE", "DATE DE", "", "MONTANT", bold: true);
            Row(h.Item(), "D'OPERATION", "VALEUR", "DETAIL DES OPERATIONS", "EN EUR", bold: true);
        });
        col.Item().PaddingTop(6).PaddingLeft(8).Row(r => { r.RelativeItem().Text(Balance(a.Opening, Start.AddDays(-1))).Bold(); Amount(r.ConstantItem(70), a.Opening, bold: true); });
        foreach (var part in a.Parts)
        {
            col.Item().PaddingTop(5).PaddingLeft(142).Text(part.Title).Bold();
            if (part.Note is { } note) col.Item().PaddingLeft(142).Text(t => { t.Span(note[..(note.IndexOf(':') + 1)]).Bold(); t.Span(note[(note.IndexOf(':') + 1)..]); });
            foreach (var o in part.Operations)
            {
                for (var i = 0; i < o.Lines.Length; i++)
                {
                    if (i == 0) Row(col.Item().PaddingTop(5), $"  {o.Date:dd/MM/yyyy}", o.Date.ToString("dd/MM/yyyy", Fr), o.Lines[0], o.Amount);
                    else Row(col.Item(), "", "", o.Lines[i], null);
                    if (i + 1 == o.BreakAfterLine) Continue(col, a);
                }
            }
        }
        col.Item().PaddingTop(6).PaddingLeft(8).Row(r => { r.RelativeItem().Text(Balance(a.Closing, End)).Bold(); Amount(r.ConstantItem(70), a.Closing, bold: true); });
    }

    /// <summary>The next page, with the heading printed again and the account carried on inside it.</summary>
    private static void Continue(ColumnDescriptor col, Account a)
    {
        col.Item().PageBreak();
        Row(col.Item(), "DATE", "DATE DE", "DETAIL DES OPERATIONS", "MONTANT", bold: true);
        Row(col.Item(), "D'OPERATION", "VALEUR", $"{a.Title} N° 01234 55555 {a.Number} (suite)", "EN EUR", bold: true);
    }

    private static void Row(IContainer at, string date, string value, string label, object? amount, bool bold = false) => at.Row(r =>
    {
        void Cell(IContainer c, string text) { if (bold) c.Text(text).Bold(); else c.Text(text); }
        Cell(r.ConstantItem(80), date);
        Cell(r.ConstantItem(62), value);
        Cell(r.RelativeItem(), label);
        if (amount is decimal v) Amount(r.ConstantItem(70), v, bold);
        else Cell(r.ConstantItem(70).AlignRight(), amount as string ?? "");
    });

    /// <summary>The sign, a small gap, then the amount, against the right of the column.</summary>
    private static void Amount(IContainer at, decimal v, bool bold) => at.AlignRight().Row(r =>
    {
        void Cell(IContainer c, string text) { if (bold) c.Text(text).Bold(); else c.Text(text); }
        Cell(r.AutoItem(), v < 0 ? "-" : "+");
        r.ConstantItem(2);
        Cell(r.AutoItem(), Money(v));
    });
}
