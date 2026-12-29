using System.Text;

namespace ProductivityApp.Finance.Testing;

/// <summary>
/// A fictitious export of the operations of a Caisse d'Epargne current account with two deferred debit cards, in its own
/// columns: a simplified label, the kind of operation, two categories, the debit (negative) and the credit apart, the day
/// of the operation and its value date. A purchase ("Carte bancaire") has the day its card is debited as value date; the
/// debit of each card ("DEBIT DIFFERE N° ...1111") is of the same kind. The first debit pays purchases made before the
/// file starts; those of March are debited after it ends. Everything in it is invented.
/// </summary>
public static class CaisseEpargneExportGenerator
{
    private const string Card = "Carte bancaire";

    public static readonly string[] Header =
        ["Libelle simplifie", "Type operation", "Categorie", "Sous categorie", "Debit", "Credit", "Date operation", "Date de valeur"];

    /// <summary>Latest first, as the bank gives them.</summary>
    public static readonly string[][] Operations =
    [
        Debit("CB CINEMA LE PHARE", Card, "Loisirs", "-18.00", "2026-03-24", "2026-04-03"),
        Debit("CB BOULANGERIE DES QUAIS", Card, "Alimentation", "-4.20", "2026-03-06", "2026-04-03"),
        Debit("DEBIT DIFFERE N° ...1111", Card, "Transaction exclue", "-20.50", "2026-03-04", "2026-03-04"),
        ["CB LIBRAIRIE DU PORT", Card, "Loisirs", "Remboursement", "", "20.00", "2026-02-18", "2026-02-18"],
        Debit("RETRAIT D'ESPECES CB PLACE DU MARCHE", "Retrait d'especes", "Retrait", "-40.00", "2026-02-14", "2026-02-16"),
        Debit("CB PHARMACIE DU LAC", Card, "Sante", "-8.50", "2026-02-10", "2026-03-04"),
        Debit("DEBIT DIFFERE N° ...2222", Card, "Transaction exclue", "-35.50", "2026-02-04", "2026-02-04"),
        Debit("DEBIT DIFFERE N° ...1111", Card, "Transaction exclue", "-20.00", "2026-02-04", "2026-02-04"),
        Debit("CB GARE ROUTIERE", Card, "Transports", "-12.00", "2026-01-30", "2026-03-04"),
        ["SALAIRE EXEMPLE SARL", "Virement recu", "Revenus et rentrees d'argent", "Salaire", "", "1800.00", "2026-01-28", "2026-01-28"],
        Debit("OPERATEUR MOBILE", "Prelevement", "Logement - maison", "-19.99", "2026-01-20", "2026-01-20"),
        Debit("CB MARCHE DES HALLES", Card, "Alimentation", "-35.50", "2026-01-15", "2026-02-04"),
        Debit("CB LIBRAIRIE DU PORT", Card, "Loisirs", "-20.00", "2026-01-08", "2026-02-04"),
        Debit("DEBIT DIFFERE N° ...1111", Card, "Transaction exclue", "-300.00", "2026-01-05", "2026-01-05"),
    ];

    /// <summary>The purchases of the cards, latest first.</summary>
    public static readonly string[] Purchases =
        ["CB CINEMA LE PHARE", "CB BOULANGERIE DES QUAIS", "CB PHARMACIE DU LAC", "CB GARE ROUTIERE", "CB MARCHE DES HALLES", "CB LIBRAIRIE DU PORT"];

    /// <summary>The April debit that pays the purchases of March.</summary>
    public static readonly string[] AprilDebit = Debit("DEBIT DIFFERE N° ...1111", Card, "Transaction exclue", "-22.20", "2026-04-03", "2026-04-03");

    /// <summary>The export opened in a spreadsheet program and saved.</summary>
    public static byte[] OpenDocument() => ExportFormatsGenerator.OpenDocument([Header, .. Operations]);

    /// <summary>The export as the bank gives it.</summary>
    public static byte[] Csv() => Csv(Operations);

    /// <summary>The same columns with the operations of <paramref name="operations"/>.</summary>
    public static byte[] Csv(IEnumerable<string[]> operations) =>
        Encoding.UTF8.GetBytes(string.Concat(new[] { Header }.Concat(operations).Select(r => string.Join(';', r) + "\r\n")));

    private static string[] Debit(string label, string kind, string category, string amount, string day, string value) =>
        [label, kind, category, category, amount, "", day, value];
}
