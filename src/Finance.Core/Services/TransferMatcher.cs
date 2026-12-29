using System.Text;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// Finds the two halves of a movement between the person's own accounts (paying the credit card from chequing,
/// moving money to savings, sending euros from a French bank to a Canadian one...) so that neither half is counted as
/// spending or income.
/// </summary>
/// <remarks>
/// Halves in one currency have the same amount. Halves in two currencies (an international transfer) differ by the
/// rate and fees of the banks; two ways of finding them are tried every time the movements are linked, and the one
/// pairing the most operations is kept:
/// <list type="bullet">
/// <item>the general way: the amount received is the amount sent at the rate of its day, within
/// <see cref="CurrencyTolerance"/>, up to <see cref="Window"/> days apart, worded as a transfer on one side at least;</item>
/// <item>the way of the transfer services first, then the general way for the rest: a half naming the service (or in
/// an account held there) pairs with the other half up to <see cref="ServiceWindow"/> days apart, and the exchanges
/// between the currencies of an account held at the service (a balance in CAD to a balance in EUR) are paired as
/// movements. A transfer service is one of <see cref="Services"/>, or any bank of the person holding money in several
/// currencies when the wording of an operation names it.</item>
/// </list>
/// The accounts the person chose for a movement win over all of it: its other half is looked for in the account they
/// chose and nowhere else, and made when that account has no line for it (see <see cref="MakeHalves"/>).
/// One transfer is one movement however it reached the app: a transfer entered by hand that a statement already holds is
/// that line (see <see cref="JoinByHand"/>), and the two lines of a file holding two accounts are one (see <see cref="InOneAccount"/>).
/// </remarks>
public static class TransferMatcher
{
    /// <summary>Days allowed between the two halves (banks post them on different days).</summary>
    public const int Window = 4;

    /// <summary>Days allowed between the two halves of a transfer through a transfer service (it may hold the money a few days).</summary>
    public const int ServiceWindow = 6;

    /// <summary>
    /// How far the amount received in another currency may be from the amount sent converted at the rate of its day: the
    /// banks' own exchange rate and fees (a few percent).
    /// </summary>
    public const decimal CurrencyTolerance = 0.04m;

    /// <summary>
    /// The transfer services known by name, recognised even when the person has no account there (in the wording of an
    /// operation, or as the bank of an account); any other bank holding several currencies is one too (see the remarks).
    /// </summary>
    public static readonly (string Name, string[] Words)[] Services =
    [
        ("Wise", ["WISE", "TRANSFERWISE"]),
        ("Revolut", ["REVOLUT"]),
    ];

    /// <summary>
    /// Wordings of money sent to or received from another person (Interac e-Transfer, a transfer to another client of
    /// the bank, Zelle, Lydia...). Such money that is not half of a movement between the person's own imported accounts
    /// left them (an expense) or came to them (an income).
    /// </summary>
    public static readonly string[] PeopleWords =
    [
        "VIREMENT INTERAC", "INTERAC E TRANSFER", "INTERAC E TRF", "INTERAC TRANSFER", "E TRANSFER", "ETRANSFER", "E TFR", "SEND E TFR",
        "EMAIL MONEY TRANSFER", "EMAIL MONEY TRF", "E MAIL MONEY TRANSFER", "E MAIL MONEY TRF", "VIREMENT ENTRE CLIENTS",
        "ZELLE", "VENMO", "CASH APP", "LYDIA", "PAYLIB", "WERO", "TWINT", "BIZUM", "SWISH", "MOBILEPAY", "VIPPS", "SATISPAY", "BLIK",
    ];

    private static readonly string[] PeoplePadded = [.. PeopleWords.Select(w => " " + w + " ")];

    /// <summary>The wording names money sent to or received from another person (see <see cref="PeopleWords"/>).</summary>
    public static bool WithPeople(string rawLabel)
    {
        var padded = Words(rawLabel);
        return PeoplePadded.Any(w => padded.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>Converts an amount from one currency to another at the rate of a day (null when no rate is known).</summary>
    public delegate decimal? Converter(decimal amount, string from, string to, DateOnly day);

    /// <param name="convert">
    /// Pairs the halves of a movement between accounts in two currencies (the amount received is the amount sent
    /// converted, within <see cref="CurrencyTolerance"/>); without it only halves in the same currency are paired.
    /// </param>
    public static int Link(Database db, Converter? convert = null)
    {
        var accounts = db.Accounts().ToDictionary(a => a.Id);
        var changed = CardSpendingWithoutCard(db, accounts);
        var bankNames = db.Banks().ToDictionary(b => b.Id, b => b.Name);
        // The person's banks holding money in several currencies are transfer services too, whatever their name, when a
        // wording names them (an ordinary bank with a second currency is not one for every operation of its accounts).
        var known = Known.ToList();
        foreach (var b in accounts.Values.Where(a => a.BankId is not null).GroupBy(a => a.BankId!.Value))
            if (b.Select(a => a.Currency).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1 && bankNames.GetValueOrDefault(b.Key) is { } name
                && Words(name) is { Length: > 2 } padded && Service(name, known) is null)
                known.Add((name, [padded]));
        // The same wordings come back on many operations, and every operation of an account has its bank: each one is
        // looked up once.
        var seen = new Dictionary<(string, string), string?>();
        var held = accounts.Values.ToDictionary(a => a.Id, a => a.BankId is { } b && bankNames.GetValueOrDefault(b) is { } n ? Service(n, Known) : null);
        string? ServiceOf(Transaction t)
        {
            if (!seen.TryGetValue((t.RawLabel, t.Brand), out var s)) seen[(t.RawLabel, t.Brand)] = s = Service(t.RawLabel + " " + t.Brand, known);
            return s ?? held.GetValueOrDefault(t.AccountId);
        }
        var used = new HashSet<long>();
        var pairs = new List<(Transaction Out, Transaction In)>();
        var all = db.AllTransactions();
        var made = all.Where(t => t.MadeFor is not null).GroupBy(t => t.MadeFor!.Value).ToDictionary(g => g.Key, g => g.First());
        foreach (var (t, real) in Chosen(all, accounts, convert))
        {
            if ((real ?? made.GetValueOrDefault(t.Id)) is not { } half || !used.Add(half.Id)) continue;
            used.Add(t.Id);
            pairs.Add(t.Amount < 0 ? (t, half) : (half, t));
        }
        // A movement the person marked by hand still pairs with its other half (to show where the money went);
        // anything else they categorised by hand stays out of the pairing, and so do the ones whose sides they chose.
        var txs = all.Where(t => t.MadeFor is null && !t.Deferred && t.OtherAccount is null && (t.CategorySource != ValueSource.User || IsMovement(t))).ToList();
        var service = txs.ToDictionary(t => t.Id, ServiceOf);
        var outgoing = txs.Where(t => t.Amount < 0).OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();
        var incoming = txs.Where(t => t.Amount > 0).GroupBy(t => (t.Amount, t.Currency)).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Date).ToList());

        foreach (var o in outgoing)
        {
            if (used.Contains(o.Id) || !incoming.TryGetValue((-o.Amount, o.Currency), out var list)) continue;
            Transaction? best = null;
            var bestGap = int.MaxValue;
            var window = service[o.Id] is not null ? ServiceWindow : Window;
            foreach (var i in list)
            {
                if (used.Contains(i.Id) || i.AccountId == o.AccountId) continue;
                var days = Math.Abs(i.Date.DayNumber - o.Date.DayNumber);
                if (days > Math.Max(window, service[i.Id] is not null ? ServiceWindow : Window)) continue;
                // Same amount on two candidates: the one whose wording agrees wins (a card payment goes to the card,
                // a transfer between accounts to the other account).
                var cardSide = accounts.GetValueOrDefault(i.AccountId)?.Kind == AccountKind.CreditCard;
                var cardWording = o.CategoryId == Categories.CardPayments;
                var gap = days * 10 + (cardSide == cardWording ? 0 : 5);
                if (gap >= bestGap) continue;
                if (!Related(o, i, accounts, service)) continue;
                best = i;
                bestGap = gap;
            }
            if (best is null) continue;
            used.Add(o.Id);
            used.Add(best.Id);
            pairs.Add((o, best));
        }

        pairs.AddRange(EnteredFromOutside(all, txs, used));

        // Then the halves in two currencies, among what is left: each way tried on its own, the one pairing the most kept.
        if (convert is not null && txs.Select(t => t.Currency).Distinct().Skip(1).Any())
        {
            var general = Across(outgoing, txs, used, convert, accounts, service, services: false);
            var withServices = Across(outgoing, txs, used, convert, accounts, service, services: true);
            var kept = withServices.Count > general.Count ? withServices : general;
            pairs.AddRange(kept);
            foreach (var (o, i) in kept) { used.Add(o.Id); used.Add(i.Id); }
        }
        pairs.AddRange(InOneAccount(txs, used));

        db.InTransaction(() =>
        {
            foreach (var (o, i) in pairs) Pair(o, i);
            WriteLinks(db, pairs);
        });
        return changed + People(db, pairs);

        void Pair(Transaction o, Transaction best)
        {
            var cardInvolved = accounts[o.AccountId].Kind == AccountKind.CreditCard || accounts[best.AccountId].Kind == AccountKind.CreditCard
                               || o.CategoryId == Categories.CardPayments || best.CategoryId == Categories.CardPayments;
            var category = cardInvolved ? Categories.CardPayments
                : o.CategoryId == Categories.Investments || best.CategoryId == Categories.Investments ? Categories.Investments
                : Categories.Transfers;
            foreach (var t in new[] { o, best })
            {
                if (t.CategorySource == ValueSource.User) continue;
                if (t.CategoryId == category && t.CategorySource == ValueSource.Linked) continue;
                t.CategoryId = category;
                t.CategorySource = ValueSource.Linked;
                db.UpdateTransaction(t);
                changed++;
            }
        }
    }

    /// <summary>
    /// The movements whose other account the person chose, each with the line of that account that is its other half: the
    /// opposite amount (within <see cref="CurrencyTolerance"/> in another currency), the nearest day up to
    /// <see cref="ServiceWindow"/> days apart; null when the account has none.
    /// </summary>
    private static List<(Transaction Movement, Transaction? Half)> Chosen(List<Transaction> all, Dictionary<long, Account> accounts, Converter? convert)
    {
        var chosen = all.Where(t => t.MadeFor is null && t.OtherAccount is { } o && o != t.AccountId && accounts.ContainsKey(o) && IsMovement(t)).ToList();
        if (chosen.Count == 0) return [];
        var wanted = chosen.Select(t => t.OtherAccount!.Value).ToHashSet();
        var lines = all.Where(t => t.MadeFor is null && wanted.Contains(t.AccountId) && (IsMovement(t) || (t.CategorySource != ValueSource.User && !IsSpendingOrIncome(t))))
            .ToLookup(t => t.AccountId);
        var taken = new HashSet<long>();
        var result = new List<(Transaction, Transaction?)>();
        foreach (var t in chosen)
        {
            if (taken.Contains(t.Id)) continue; // the other half of one before it, chosen from both sides
            Transaction? best = null;
            foreach (var i in lines[t.OtherAccount!.Value])
            {
                if (i.Id == t.Id || taken.Contains(i.Id) || Math.Sign(i.Amount) == Math.Sign(t.Amount) || (i.OtherAccount is { } back && back != t.AccountId && !FromOutsideByHand(i))) continue;
                if (Days(i, t) > ServiceWindow || (best is not null && Days(i, t) >= Days(best, t)) || !SameMoney(t, i, convert)) continue;
                best = i;
            }
            taken.Add(t.Id);
            if (best is not null) taken.Add(best.Id);
            result.Add((t, best));
        }
        return result;
    }

    /// <summary>A transfer entered by hand as coming from (or going) outside the app.</summary>
    private static bool FromOutsideByHand(Transaction t) => t is { StatementId: null, MadeFor: null, OtherAccount: Transaction.OutsideApp } && IsMovement(t);

    /// <summary>
    /// A transfer entered by hand between the outside and an account kept by hand (1,500 received on a savings book), and
    /// the line of a statement for the same money whose other side nobody chose: one movement, not one to the outside
    /// followed by one from it. A side chosen on the statement's line keeps them apart.
    /// </summary>
    private static List<(Transaction Out, Transaction In)> EnteredFromOutside(List<Transaction> all, List<Transaction> txs, HashSet<long> used)
    {
        var pairs = new List<(Transaction, Transaction)>();
        var imported = all.Where(t => t.StatementId is not null).Select(t => t.AccountId).ToHashSet();
        foreach (var t in all.Where(t => FromOutsideByHand(t) && !used.Contains(t.Id) && !imported.Contains(t.AccountId)).OrderBy(t => t.Date).ThenBy(t => t.Id))
        {
            var line = txs.Where(x => x.StatementId is not null && !used.Contains(x.Id) && x.AccountId != t.AccountId && x.Amount == -t.Amount && x.Currency == t.Currency
                    && Days(x, t) <= Window && IsMovement(x) && !WithPeople(x.RawLabel))
                .OrderBy(x => Days(x, t)).ThenBy(x => x.Id).FirstOrDefault();
            if (line is null) continue;
            used.Add(t.Id);
            used.Add(line.Id);
            pairs.Add(t.Amount < 0 ? (t, line) : (line, t));
        }
        return pairs;
    }

    /// <summary>
    /// A bank can export two accounts in one file: a transfer between them is then two lines of one account of the app,
    /// out and in, the same day, for the same amount and in the same words. One movement, inside that account.
    /// </summary>
    private static List<(Transaction Out, Transaction In)> InOneAccount(List<Transaction> txs, HashSet<long> used)
    {
        var pairs = new List<(Transaction, Transaction)>();
        var left = txs.Where(t => t.StatementId is not null && !used.Contains(t.Id) && t.CategoryId == Categories.Transfers && !WithPeople(t.RawLabel)).ToList();
        var received = left.Where(t => t.Amount > 0).OrderBy(t => t.Id).ToLookup(t => (t.AccountId, t.Date, t.Amount, t.Currency));
        foreach (var o in left.Where(t => t.Amount < 0).OrderBy(t => t.Date).ThenBy(t => t.Id))
        {
            var i = received[(o.AccountId, o.Date, -o.Amount, o.Currency)].FirstOrDefault(x => !used.Contains(x.Id) && SameWords(o.RawLabel, x.RawLabel));
            if (i is null) continue;
            used.Add(o.Id);
            used.Add(i.Id);
            pairs.Add((o, i));
        }
        return pairs;
    }

    /// <summary>Words saying that money moves, and which way: the two lines of one transfer may differ by them.</summary>
    private static readonly HashSet<string> WayWords = new(StringComparer.Ordinal)
    {
        "VIR", "VIREMENT", "VIRT", "VRT", "SEPA", "INST", "INSTANTANE", "INSTANT", "PERMANENT", "EMIS", "RECU", "VERS", "DE", "DU", "DEPUIS", "A", "AU", "EN", "FAVEUR",
        "TRANSFER", "TRANSFERT", "TFR", "TRF", "TO", "FROM", "SENT", "RECEIVED", "DEBIT", "CREDIT", "IN", "OUT",
    };

    private static bool SameWords(string a, string b)
    {
        static HashSet<string> Named(string label) => [.. Words(Classification.Classifier.Normalize(label)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !WayWords.Contains(w) && !w.Any(char.IsDigit))];
        return Named(a).SetEquals(Named(b));
    }

    /// <summary>
    /// A transfer entered by hand in an account whose statement already holds it (the same amount, up to
    /// <see cref="ServiceWindow"/> days apart, on a day the statement covers) is that line: the line takes the account, the
    /// name, the note and the tags given by hand, and the one entered goes, so the money leaves once. One for one. Run before
    /// the halves are made. Gives, for each operation gone, the line it became.
    /// </summary>
    public static Dictionary<long, long> JoinByHand(Database db)
    {
        var all = db.AllTransactions();
        var joined = new Dictionary<long, long>();
        var entered = all.Where(t => t is { StatementId: null, MadeFor: null, Deferred: false } && IsMovement(t)).OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();
        if (entered.Count == 0) return joined;
        var byId = all.ToDictionary(t => t.Id);
        var amounts = entered.Select(t => (t.AccountId, t.Amount)).ToHashSet();
        var lines = all.Where(t => t.StatementId is not null && !t.Deferred && amounts.Contains((t.AccountId, t.Amount))
            && (IsMovement(t) || (t.CategorySource != ValueSource.User && !IsSpendingOrIncome(t)))).ToLookup(t => (t.AccountId, t.Amount));
        var days = all.Where(t => t.StatementId is not null).GroupBy(t => t.StatementId!.Value).ToDictionary(g => g.Key, g => (From: g.Min(t => t.Date), To: g.Max(t => t.BookedDay)));
        foreach (var s in db.Statements().Where(s => s.PeriodStart is not null && s.PeriodEnd is not null)) days[s.Id] = (s.PeriodStart!.Value, s.PeriodEnd!.Value);
        var tags = db.TagIndex();
        db.InTransaction(() =>
        {
            foreach (var t in entered)
            {
                var line = lines[(t.AccountId, t.Amount)]
                    .Where(x => !joined.ContainsValue(x.Id) && Days(x, t) <= ServiceWindow && Covers(x) && Agrees(x))
                    .OrderBy(x => Days(x, t)).ThenBy(x => x.Id).FirstOrDefault();
                if (line is null) continue;
                if (RealHalf(line) is null)
                {
                    // (Said to go outside: the line does already, until its other half is found.)
                    if (t.OtherAccount != Transaction.OutsideApp) line.OtherAccount ??= t.OtherAccount;
                    line.OtherAmount ??= t.OtherAmount;
                    (line.CategoryId, line.CategorySource) = (t.CategoryId, ValueSource.User);
                }
                if (line.BrandSource != ValueSource.User && t.Brand != Classification.Classifier.OwnTransferBrand) (line.Brand, line.BrandSource) = (t.Brand, ValueSource.User);
                if (line.Note.Length == 0) line.Note = t.Note;
                line.Earned ??= t.Earned;
                db.UpdateTransaction(line);
                if (tags.Own(t.Id) is { Length: > 0 } own) db.SetOperationTags(line.Id, [.. tags.Own(line.Id), .. own]);
                db.DeleteTransaction(t.Id);
                joined[t.Id] = line.Id;

                bool Covers(Transaction x) => days.TryGetValue(x.StatementId!.Value, out var d) && t.Date >= d.From && t.Date <= d.To;
                // The side chosen on the line, or the account its other half was read in, is the one given by hand (or none was).
                bool Agrees(Transaction x) => t.OtherAccount is not { } wanted || (x.OtherAccount is { } chosen ? chosen == wanted : RealHalf(x) is not { } half || half.AccountId == wanted);
            }
        });
        return joined;

        Transaction? RealHalf(Transaction x) => x.LinkedId is { } id && byId.GetValueOrDefault(id) is { StatementId: not null } half && half.AccountId != x.AccountId ? half : null;
    }

    private static int Days(Transaction a, Transaction b) => Math.Abs(a.Date.DayNumber - b.Date.DayNumber);

    private static bool SameMoney(Transaction t, Transaction half, Converter? convert)
    {
        if (half.Currency == t.Currency) return half.Amount == -t.Amount;
        var expected = t.OtherAmount ?? convert?.Invoke(Math.Abs(t.Amount), t.Currency, half.Currency, t.Date);
        return expected is > 0 && Math.Abs(Math.Abs(half.Amount) - expected.Value) / expected.Value <= CurrencyTolerance;
    }

    /// <summary>
    /// Makes the other half of every movement whose other account the person chose when that account has no line for it
    /// (an account kept by hand), keeps it the same as its movement, and takes it away once a statement brings the real
    /// line or the movement is no longer one. Run before the movements are linked.
    /// </summary>
    public static void MakeHalves(Database db, Converter? convert = null)
    {
        var all = db.AllTransactions();
        var made = all.Where(t => t.MadeFor is not null).ToList();
        var accounts = db.Accounts().ToDictionary(a => a.Id);
        var missing = Chosen(all, accounts, convert).Where(x => x.Half is null).ToDictionary(x => x.Movement.Id, x => x.Movement);
        if (made.Count == 0 && missing.Count == 0) return;
        db.InTransaction(() =>
        {
            foreach (var m in made)
            {
                var wanted = missing.Remove(m.MadeFor!.Value, out var movement) ? Half(movement) : null;
                if (wanted is null) { db.DeleteTransaction(m.Id); continue; }
                wanted.Id = m.Id;
                if (Same(m, wanted)) continue;
                db.UpdateTransaction(wanted);
            }
            foreach (var movement in missing.Values)
                if (Half(movement) is { } half) db.AddTransaction(half);
        });

        Transaction? Half(Transaction t)
        {
            var account = accounts[t.OtherAccount!.Value];
            var amount = account.Currency == t.Currency ? Math.Abs(t.Amount) : t.OtherAmount ?? convert?.Invoke(Math.Abs(t.Amount), t.Currency, account.Currency, t.Date);
            if (amount is not > 0) return null;
            return new Transaction
            {
                AccountId = account.Id, Currency = account.Currency, Date = t.Date, MadeFor = t.Id,
                Amount = -Math.Sign(t.Amount) * Math.Round(amount.Value, 2, MidpointRounding.AwayFromZero),
                Brand = t.Brand, BrandSource = ValueSource.User, CategoryId = t.CategoryId, CategorySource = ValueSource.User, MerchantKey = t.MerchantKey,
            };
        }

        static bool Same(Transaction a, Transaction b) => (a.AccountId, a.Currency, a.Date, a.Amount, a.Brand, a.CategoryId, a.BrandSource, a.CategorySource)
            == (b.AccountId, b.Currency, b.Date, b.Amount, b.Brand, b.CategoryId, b.BrandSource, b.CategorySource);
    }

    /// <summary>
    /// The halves in two currencies found one way (see the remarks of the class), among what <paramref name="taken"/>
    /// leaves; nothing is written.
    /// </summary>
    private static List<(Transaction Out, Transaction In)> Across(List<Transaction> outgoing, List<Transaction> txs, HashSet<long> taken, Converter convert,
        Dictionary<long, Account> accounts, Dictionary<long, string?> service, bool services)
    {
        var used = new HashSet<long>(taken);
        var pairs = new List<(Transaction, Transaction)>();
        // What is left, by day: only the days around each outgoing half are looked at.
        var left = txs.Where(t => t.Amount > 0 && !used.Contains(t.Id)).GroupBy(t => t.Date.DayNumber).ToDictionary(g => g.Key, g => g.ToList());
        // With the services: their halves first (wider window, their own wording), then the general way for the rest.
        foreach (var round in services ? new[] { true, false } : [false])
        {
            foreach (var o in outgoing)
            {
                if (used.Contains(o.Id)) continue;
                Transaction? best = null;
                var bestScore = decimal.MaxValue;
                var expectedIn = new Dictionary<string, decimal?>(StringComparer.Ordinal);
                var window = round ? ServiceWindow : Window;
                for (var day = o.Date.DayNumber - window; day <= o.Date.DayNumber + window; day++)
                {
                    foreach (var i in left.GetValueOrDefault(day) ?? [])
                    {
                        if (used.Contains(i.Id) || i.AccountId == o.AccountId || i.Currency == o.Currency) continue;
                        if (round ? !ThroughService(o, i, accounts, service) : !RelatedAcrossCurrencies(o, i, accounts, service)) continue;
                        if (!expectedIn.TryGetValue(i.Currency, out var e)) expectedIn[i.Currency] = e = convert(-o.Amount, o.Currency, i.Currency, o.Date);
                        if (e is not { } expected || expected <= 0) continue;
                        var gap = Math.Abs(i.Amount - expected) / expected;
                        if (gap > CurrencyTolerance) continue;
                        var score = gap * 100 + Math.Abs(day - o.Date.DayNumber);
                        if (score >= bestScore) continue;
                        best = i;
                        bestScore = score;
                    }
                }
                if (best is null) continue;
                used.Add(o.Id);
                used.Add(best.Id);
                pairs.Add((o, best));
            }
        }
        return pairs;
    }

    /// <summary>The transfer service an operation names (or whose name a bank has), or null.</summary>
    public static string? Service(string text) => Service(text, Known);

    private static string? Service(string text, IEnumerable<(string Name, string[] Padded)> services)
    {
        var padded = Words(text);
        foreach (var (name, keys) in services)
            foreach (var k in keys)
                if (padded.Contains(k, StringComparison.Ordinal)) return name;
        return null;
    }

    /// <summary>The known services, each word between spaces (as <see cref="Words"/> writes a text).</summary>
    private static readonly (string Name, string[] Padded)[] Known = [.. Services.Select(s => (s.Name, s.Words.Select(w => " " + w + " ").ToArray()))];

    /// <summary>A text in capitals, every sign a space, with a space at both ends: words are found whole.</summary>
    private static string Words(string text)
    {
        var words = new StringBuilder(text.Length + 2).Append(' ');
        foreach (var c in text) words.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ');
        return words.Append(' ').ToString();
    }

    /// <summary>
    /// Two halves through a transfer service: one of them names it (or is in an account held there), they do not name two
    /// different services, and neither is a purchase or a salary.
    /// </summary>
    private static bool ThroughService(Transaction o, Transaction i, Dictionary<long, Account> accounts, Dictionary<long, string?> service)
    {
        var (a, b) = (service[o.Id], service[i.Id]);
        if (a is null && b is null) return false;
        if (a is not null && b is not null && a != b) return false;
        if (accounts.GetValueOrDefault(o.AccountId)?.Kind == AccountKind.CreditCard && !IsMovement(o)) return false;
        if (accounts.GetValueOrDefault(i.AccountId)?.Kind == AccountKind.CreditCard && !IsMovement(i)) return false;
        return (a is not null || !IsSpendingOrIncome(o)) && (b is not null || !IsSpendingOrIncome(i));
    }

    /// <summary>
    /// Two amounts in two currencies are one movement only when the money is said to move: at least one side worded as a
    /// transfer (or card payment, investment), and neither side a purchase, a salary or another known spending or income.
    /// </summary>
    private static bool RelatedAcrossCurrencies(Transaction o, Transaction i, Dictionary<long, Account> accounts, Dictionary<long, string?> service) =>
        (IsMovement(o) || IsMovement(i)) && !IsSpendingOrIncome(o) && !IsSpendingOrIncome(i) && Related(o, i, accounts, service);

    /// <summary>
    /// Two opposite amounts on two accounts are one movement when a credit card or a savings account is involved
    /// (North America), or a savings account (France), or when the wording already says it is a transfer, or names a
    /// transfer service (money put on or taken from a Wise or Revolut account). A recognised purchase or income (an
    /// insurance premium, a salary) is never half of one, even beside a transfer of the same amount.
    /// </summary>
    private static bool Related(Transaction o, Transaction i, Dictionary<long, Account> accounts, Dictionary<long, string?> service)
    {
        var a = accounts.GetValueOrDefault(o.AccountId)?.Kind;
        var b = accounts.GetValueOrDefault(i.AccountId)?.Kind;
        // A purchase or a salary is never half of a transfer, whatever its amount: at least one side must be worded as
        // a movement (card payment, transfer, investment), except between savings and another own account.
        if (a == AccountKind.CreditCard && !IsMovement(o)) return false;
        if (b == AccountKind.CreditCard && !IsMovement(i)) return false;
        if (IsMovement(o) || IsMovement(i)) return !IsSpendingOrIncome(o) && !IsSpendingOrIncome(i);
        if (service[o.Id] is not null || service[i.Id] is not null) return ThroughService(o, i, accounts, service);
        return (a == AccountKind.Savings || b == AccountKind.Savings) && !IsSpendingOrIncome(o) && !IsSpendingOrIncome(i);
    }

    private static bool IsMovement(Transaction t) => Categories.Get(t.CategoryId).Kind == CategoryKind.Transfer;

    /// <summary>Recognised spending or income (a shop, a salary...), as opposed to an unknown "other" line.</summary>
    private static bool IsSpendingOrIncome(Transaction t) => t.CategoryId is not (Categories.OtherExpense or Categories.OtherIncome) && !IsMovement(t);

    /// <summary>
    /// Money sent to or received from another person, left a transfer because no imported account holds its other half:
    /// sent, it is an expense ("Other expenses"); received, an income ("Other income"). A category set by hand stays.
    /// </summary>
    private static int People(Database db, List<(Transaction Out, Transaction In)> pairs)
    {
        var linked = pairs.SelectMany(p => new[] { p.Out.Id, p.In.Id }).ToHashSet();
        var changed = 0;
        db.InTransaction(() =>
        {
            foreach (var t in db.AllTransactions())
            {
                if (t.CategorySource == ValueSource.User || t.CategoryId != Categories.Transfers || linked.Contains(t.Id) || !WithPeople(t.RawLabel)) continue;
                t.CategoryId = t.Amount < 0 ? Categories.OtherExpense : Categories.OtherIncome;
                t.CategorySource = ValueSource.Keyword;
                db.UpdateTransaction(t);
                changed++;
            }
        });
        return changed;
    }

    /// <summary>The pairings found replace the previous ones: only the operations whose other half changed are written.</summary>
    private static void WriteLinks(Database db, List<(Transaction Out, Transaction In)> pairs)
    {
        var other = new Dictionary<long, long>(pairs.Count * 2);
        foreach (var (o, i) in pairs) { other[o.Id] = i.Id; other[i.Id] = o.Id; }
        db.InTransaction(() =>
        {
            foreach (var t in db.AllTransactions())
            {
                long? now = other.TryGetValue(t.Id, out var x) ? x : null;
                if (t.LinkedId != now) db.SetLinkOf(t.Id, now);
            }
        });
    }

    /// <summary>
    /// Paying a card on a day no imported card account covers (no card imported, or not that card's statements of the
    /// time: an older card, a card replaced) is the only trace of what was bought with it: that payment counts as
    /// "Card statement spending". On a day an imported card covers, the card's own lines hold the purchases: the payment
    /// is a card payment, a movement paired with the card's line. A card covers its statements' periods, or the days from
    /// its first operation to its last; it says nothing of the cards of the other banking system. The debit of a deferred
    /// card whose purchases are lines of the same account always counts: those purchases do not (see <see cref="DeferredCards"/>).
    /// </summary>
    private static int CardSpendingWithoutCard(Database db, Dictionary<long, Account> accounts)
    {
        var cards = accounts.Values.Where(a => a.Kind == AccountKind.CreditCard).Select(a => a.Id).ToHashSet();
        var all = db.AllTransactions();
        var spans = all.Where(t => t.MadeFor is null && cards.Contains(t.AccountId)).GroupBy(t => t.AccountId)
            .Select(g => (accounts[g.Key].System, From: g.Min(t => t.Date), To: g.Max(t => t.Date)))
            .Concat(db.Statements().Where(s => cards.Contains(s.AccountId) && s.PeriodStart is not null && s.PeriodEnd is not null)
                .Select(s => (accounts[s.AccountId].System, From: s.PeriodStart!.Value, To: s.PeriodEnd!.Value)))
            .ToList();
        var deferring = all.Where(t => t.Deferred).Select(t => t.AccountId).ToHashSet();
        var changed = 0;
        db.InTransaction(() =>
        {
            foreach (var t in all.Where(t => t.CategorySource != ValueSource.User && t.Amount < 0))
            {
                var account = accounts.GetValueOrDefault(t.AccountId);
                if (account?.Kind == AccountKind.CreditCard) continue;
                var covered = !deferring.Contains(t.AccountId) && spans.Any(s => s.System == (account?.System ?? s.System) && t.Date >= s.From && t.Date <= s.To);
                var next = !covered && t.CategoryId == Categories.CardPayments ? Categories.CardSpending
                    : covered && t.CategoryId == Categories.CardSpending ? Categories.CardPayments
                    : null;
                if (next is null) continue;
                t.CategoryId = next;
                db.UpdateTransaction(t);
                changed++;
            }
        });
        return changed;
    }
}
