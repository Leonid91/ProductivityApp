using ProductivityApp.Finance.Classification;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Storage;
using ProductivityApp.Finance.Text;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// The deferred debit cards of French current accounts. What is bought with one in a month leaves the account in a single
/// debit early in the next month ("DEBIT DIFFERE N° ...1234", one per card). Some files hold both: every purchase on its
/// day, and the debit. The debit is the money spent; the purchases are what it is made of, shown and never counted.
/// </summary>
/// <remarks>
/// A purchase is deferred when the day it is debited has the debit of a card, or when that day is after the last one the
/// files of the account cover (the debit is still to come). When the files cover that day and hold no such debit (a
/// statement listing only the purchases), the purchases are the only trace of the money: they count.
/// </remarks>
public static class DeferredCards
{
    /// <summary>
    /// Days from a purchase to its debit that only a deferred card takes: an immediate one is debited in the days that
    /// follow. Asked of one purchase at least among those of a debit still to come.
    /// </summary>
    public const int DeferredDays = 5;

    /// <param name="Date">The day of the purchase.</param>
    /// <param name="Booked">The day the account is debited.</param>
    public sealed record Line(long Id, DateOnly Date, DateOnly Booked, string Label, decimal Amount);

    /// <summary>
    /// The day a card purchase is debited, for a file that names the kind of each operation ("Carte bancaire") and gives
    /// its value date; null for any other line, the debit of the card itself included.
    /// </summary>
    public static DateOnly? DebitDay(ParsedRow row, DateOnly date) =>
        row.ValueDate is { } day && day > date && day.DayNumber - date.DayNumber <= PurchaseDates.MaxDays
        && TextNorm.Fold(row.Operation).Contains("CARTE", StringComparison.Ordinal) && !Classifier.IsDeferredDebit(row.Label) ? day : null;

    /// <summary>The deferred purchases among the lines of one account.</summary>
    /// <param name="covered">The last day the files of the account cover (null: not known, no debit is taken as still to come).</param>
    public static HashSet<long> Find(IReadOnlyCollection<Line> lines, DateOnly? covered)
    {
        var purchases = lines.Where(l => l.Booked > l.Date && !IsWithdrawal(l.Label)).GroupBy(l => l.Booked).ToList();
        if (purchases.Count == 0) return [];
        var debits = lines.Where(l => l.Amount < 0 && Classifier.IsDeferredDebit(l.Label)).Select(l => l.Booked).ToHashSet();
        return [.. purchases
            .Where(g => debits.Contains(g.Key) || (g.Key > covered && g.Any(l => l.Booked.DayNumber - l.Date.DayNumber >= DeferredDays)))
            .SelectMany(g => g).Where(l => !Classifier.IsDeferredDebit(l.Label)).Select(l => l.Id)];
    }

    /// <summary>Marks the deferred purchases of every French current account, and unmarks what is no longer one.</summary>
    public static void Mark(Database db)
    {
        var accounts = db.Accounts().Where(a => a.System == BankingSystem.France && a.Kind is AccountKind.Bank or AccountKind.DeferredBank).Select(a => a.Id).ToHashSet();
        var all = db.AllTransactions();
        var covered = db.Statements().GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.Max(s => s.PeriodEnd));
        var deferred = all.Where(t => accounts.Contains(t.AccountId) && t.StatementId is not null).GroupBy(t => t.AccountId)
            .SelectMany(g => Find([.. g.Select(t => new Line(t.Id, t.Date, t.BookedDay, t.RawLabel, t.Amount))], covered.GetValueOrDefault(g.Key))).ToHashSet();
        db.SetDeferred([.. all.Where(t => !t.Deferred && deferred.Contains(t.Id)).Select(t => t.Id)], true);
        db.SetDeferred([.. all.Where(t => t.Deferred && !deferred.Contains(t.Id)).Select(t => t.Id)], false);
    }

    /// <summary>Cash is taken from the account at once, whatever the card.</summary>
    private static bool IsWithdrawal(string label) => TextNorm.Fold(label).TrimStart().StartsWith("RETRAIT", StringComparison.Ordinal);
}
