using ProductivityApp.Finance.Classification;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.Services;

/// <param name="Earned">For money back from an investment: the part that was gain, counted as income (null: none given).</param>
/// <param name="Ends">For a transfer: the accounts it goes from and to. Amount is then what left the first (or what arrived, from outside the app), without sign, and AccountId is not used.</param>
public sealed record TransactionInput(string Date, decimal Amount, string Brand, string CategoryId, long? AccountId, string? Note, decimal? Earned = null, TransferEnds? Ends = null);

/// <summary>The two sides of a transfer, each one of the person's accounts, or null for outside the app.</summary>
/// <param name="Received">What arrived, in the currency of the account it arrives in, when that is not the currency it left in (null: converted at the rate of the day).</param>
public sealed record TransferEnds(long? From, long? To, decimal? Received = null);

/// <summary>A transfer as it is edited: its operation, its two sides (null: outside the app), what left and what arrived.</summary>
/// <param name="BothRead">Each side is a line of its own account: the amount of the other one is not changed with this one.</param>
public sealed record TransferView(TransactionView Operation, long? From, long? To, decimal Amount, decimal? Received, bool BothRead);

/// <summary>Manual changes to operations. Every brand or category correction teaches the dictionary.</summary>
public sealed class TransactionService(Database db)
{
    /// <summary>Operations are read with the banking system of their account's bank.</summary>
    public Classifier NewClassifier(BankingSystem system = BankingSystem.NorthAmerica) => new(db.BrandRules(), system);

    private BankingSystem SystemOf(long accountId) => db.Accounts().FirstOrDefault(a => a.Id == accountId)?.System ?? BankingSystem.NorthAmerica;

    /// <summary>
    /// The operation to change: the half of a transfer made by the app stands for the operation it was made for.
    /// </summary>
    private Transaction Find(long id)
    {
        var t = db.GetTransaction(id) ?? throw new KeyNotFoundException("This operation no longer exists.");
        return t.MadeFor is { } of ? db.GetTransaction(of) ?? t : t;
    }

    /// <summary>
    /// Sets the category of one operation. With <paramref name="allOfBrand"/>, every operation of the same brand, past and
    /// future, gets it too (the brand is learned); otherwise only this one changes and nothing is learned.
    /// Returns how many other operations changed.
    /// </summary>
    public int SetCategory(long id, string categoryId, bool allOfBrand = true)
    {
        if (!Categories.Exists(categoryId)) throw new ArgumentException($"Unknown category '{categoryId}'.");
        var t = Find(id);
        id = t.Id;
        var before = db.AllTransactions().ToDictionary(x => x.Id, x => x.CategoryId);
        t.CategoryId = categoryId;
        t.CategorySource = ValueSource.User;
        db.InTransaction(() =>
        {
            db.UpdateTransaction(t);
            if (allOfBrand) ApplyToBrand(t, categoryId);
        });
        ReapplyRules();
        return db.AllTransactions().Count(x => x.Id != id && before.TryGetValue(x.Id, out var c) && c != x.CategoryId);
    }

    /// <summary>Every operation of the brand takes the category, and new ones will too.</summary>
    private void ApplyToBrand(Transaction t, string categoryId)
    {
        var label = t.RawLabel.Length > 0 ? t.RawLabel : t.Brand;
        var key = Classifier.LearningKey(label, t.Amount, t.BankCategory, SystemOf(t.AccountId));
        if (key.Length > 0) db.UpsertKeyRule(key, t.Brand, categoryId);
        db.UpsertBrandCategory(t.Brand, categoryId);
        db.SetCategoryOf(db.AllTransactions()
            .Where(x => x.Id != t.Id && string.Equals(x.Brand, t.Brand, StringComparison.OrdinalIgnoreCase)
                && !(x.CategoryId == categoryId && x.CategorySource == ValueSource.User))
            .Select(x => x.Id).ToList(), categoryId, ValueSource.User);
    }

    /// <summary>Renames the brand of one operation and teaches it for the merchant. Returns how many other operations followed.</summary>
    public int SetBrand(long id, string brand)
    {
        brand = brand.Trim();
        if (brand.Length == 0) throw new ArgumentException("The brand name is empty.");
        if (brand.Length > 80) throw new ArgumentException("The brand name is too long.");
        var t = Find(id);
        t.Brand = brand;
        t.BrandSource = ValueSource.User;
        db.InTransaction(() =>
        {
            db.UpdateTransaction(t);
            Learn(t, brand, t.CategorySource == ValueSource.User ? t.CategoryId : null);
        });
        // The brand may carry a learned category.
        if (t.CategorySource != ValueSource.User)
        {
            var c = NewClassifier(SystemOf(t.AccountId)).Classify(t.RawLabel.Length > 0 ? t.RawLabel : brand, t.Amount, t.BankCategory);
            if (c.CategoryId != t.CategoryId) { t.CategoryId = c.CategoryId; t.CategorySource = c.CategorySource; db.UpdateTransaction(t); }
        }
        return ReapplyRules();
    }

    /// <summary>
    /// How many operations already stored are exactly the one being entered: the same day, amount, brand and account
    /// (<paramref name="except"/>: the one being edited). Two identical coffees in a day happen: the person is told,
    /// nothing is refused. A <paramref name="transfer"/> is the same whatever its brand: a bank words it its own way.
    /// </summary>
    public int SameOnDay(string date, decimal amount, string brand, long? accountId, long? except, bool transfer = false)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day) || amount == 0 || (!transfer && brand.Trim().Length == 0)) return 0;
        var rounded = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        return db.Transactions(day, day).Count(t => t.Id != except && t.MadeFor is null && t.Amount == rounded
            && (transfer ? Categories.IsTransfer(t.CategoryId) : string.Equals(t.Brand, brand.Trim(), StringComparison.OrdinalIgnoreCase)) && (accountId is null || t.AccountId == accountId));
    }

    public TransactionView Create(TransactionInput input)
    {
        var t = new Transaction();
        input = Place(t, input);
        Apply(t, input);
        // Every operation is in an account, and every account is at a bank.
        t.AccountId = input.AccountId is { } id && db.Accounts().Any(a => a.Id == id) ? id : throw new ArgumentException("Choose the account of the operation.");
        t.Currency = db.Accounts().First(a => a.Id == t.AccountId).Currency;
        t.Id = db.AddTransaction(t);
        var stored = t.Id;
        if (Categories.IsTransfer(t.CategoryId))
        {
            // Already a line of the account's statement: that line is the transfer.
            stored = TransferMatcher.JoinByHand(db).GetValueOrDefault(t.Id, t.Id);
            // The other half of a transfer: found in the other account, or made there.
            ReapplyRules();
        }
        return SummaryService.View(db.GetTransaction(stored)!, db.TagIndex());
    }

    /// <summary>
    /// The transfer an operation is (either half of it), as the period shows it: from which account to which.
    /// </summary>
    public TransferView Transfer(long id)
    {
        var t = Find(id);
        var other = t.LinkedId is { } l ? db.GetTransaction(l) : null;
        var (from, to) = EndsOf(t, other);
        var received = other is not null && other.Currency != t.Currency ? Math.Max(t.Amount, other.Amount) : (decimal?)null;
        var amount = other is not null && t.Amount > 0 ? -other.Amount : Math.Abs(t.Amount);
        return new TransferView(SummaryService.View(t, db.TagIndex()), from, to, amount, received, other is { MadeFor: null });
    }

    private (long? From, long? To) EndsOf(Transaction t, Transaction? other)
    {
        var known = other is null ? new Dictionary<long, Transaction>() : new Dictionary<long, Transaction> { [other.Id] = other };
        var shown = Movements.Build([t], known, db.Accounts().ToDictionary(a => a.Id)).FirstOrDefault();
        return shown is not null ? (shown.FromAccount, shown.ToAccount) : t.Amount < 0 ? (t.AccountId, null) : (null, t.AccountId);
    }

    /// <summary>Gives a transfer its two sides, chosen in place in the table; everything else stays.</summary>
    public TransactionView SetEnds(long id, TransferEnds ends)
    {
        var now = Transfer(id);
        var (t, view) = (db.GetTransaction(now.Operation.Id)!, now.Operation);
        var currencies = db.Accounts().ToDictionary(a => a.Id, a => a.Currency);
        // The operation's own amount stays; the other side's, in another currency, is the one it had, or converted.
        var amount = Math.Abs(t.Amount);
        decimal? received = null;
        if (ends.From is { } f && ends.To is { } o && currencies.GetValueOrDefault(f) is { } left && currencies.GetValueOrDefault(o) is { } arrived && left != arrived)
        {
            if (o == t.AccountId || (f != t.AccountId && t.Amount > 0))
            {
                received = amount;
                amount = (ends.From == now.From && now.Received is not null ? now.Amount : Convert?.Invoke(amount, arrived, left, t.Date))
                    ?? throw new ArgumentException($"Enter the amount sent in {left}: no exchange rate is known for that day.");
            }
            else if (ends.To == now.To) received = now.Received;
        }
        return Update(t.Id, new TransactionInput(view.Date, amount, t.Brand, t.CategoryId, null, t.Note, t.Earned, ends with { Received = received }), allOfBrand: false);
    }

    /// <summary>
    /// Puts a transfer on its two sides: the operation stays in its own account when that is one of them, with the sign of
    /// that side, and remembers the other one. Sides left as they were shown are not a choice: the other half goes on
    /// being looked for. Returns the operation as its own account sees it.
    /// </summary>
    private TransactionInput Place(Transaction t, TransactionInput input)
    {
        if (input.Ends is not { } ends) return input;
        if (!Categories.IsTransfer(input.CategoryId)) throw new ArgumentException("Only a transfer has an account it comes from and one it goes to.");
        var accounts = db.Accounts().ToDictionary(a => a.Id);
        Account? Known(long? id) => id is not { } x ? null : accounts.GetValueOrDefault(x) ?? throw new ArgumentException("This account no longer exists.");
        var (from, to) = (Known(ends.From), Known(ends.To));
        if (from is null && to is null) throw new ArgumentException("Choose at least one of your accounts.");
        if (from is not null && from.Id == to?.Id) throw new ArgumentException("Choose two different accounts.");

        var leaves = to is null || (from is not null && (t.AccountId == from.Id || (t.AccountId != to.Id && t.Amount <= 0)));
        var (own, other) = leaves ? (from!, to) : (to!, from);
        var amount = Math.Abs(input.Amount);
        decimal? received = null;
        if (from is not null && to is not null && from.Currency != to.Currency)
        {
            if (!DateOnly.TryParseExact(input.Date, "yyyy-MM-dd", out var day)) throw new ArgumentException("The date is not valid.");
            received = ends.Received is > 0 ? ends.Received : Convert?.Invoke(amount, from.Currency, to.Currency, day);
            if (received is not > 0) throw new ArgumentException($"Enter the amount received in {to.Currency}: no exchange rate is known for that day.");
            received = decimal.Round(received.Value, 2, MidpointRounding.AwayFromZero);
        }

        var linked = t.LinkedId is { } l ? db.GetTransaction(l) : null;
        if (t.Id == 0 || t.OtherAccount is not null || !Categories.IsTransfer(t.CategoryId) || EndsOf(t, linked) != (ends.From, ends.To))
        {
            t.OtherAccount = other?.Id ?? Transaction.OutsideApp;
            // The person says it is a transfer: no wording read again makes it something else.
            t.CategorySource = ValueSource.User;
        }
        t.OtherAmount = t.OtherAccount is not null && received is not null ? (leaves ? received : amount) : null;
        if (t.AccountId != own.Id) (t.AccountId, t.Currency) = (own.Id, own.Currency);
        return input with { Amount = leaves ? -amount : received ?? amount, AccountId = own.Id, Earned = leaves ? null : input.Earned };
    }

    /// <summary>
    /// A half made by the app, edited as an operation of its own account: the same change, seen from the operation it was
    /// made for.
    /// </summary>
    private static TransactionInput FromHalf(Transaction half, Transaction t, TransactionInput input)
    {
        var amount = t.Amount;
        if (half.Currency == t.Currency) amount = -input.Amount;
        else if (input.Amount != half.Amount) t.OtherAmount = Math.Abs(decimal.Round(input.Amount, 2, MidpointRounding.AwayFromZero));
        return input with { Amount = amount, AccountId = t.AccountId, Note = input.Note is { Length: > 0 } ? input.Note : t.Note, Earned = t.Earned };
    }

    /// <summary>Saves the edits of one operation. A new category goes to the whole brand only with <paramref name="allOfBrand"/>.</summary>
    public TransactionView Update(long id, TransactionInput input, bool allOfBrand = true)
    {
        var t = Find(id);
        if (t.Id != id && input.Ends is null) input = FromHalf(db.GetTransaction(id)!, t, input);
        // A transfer inside one account (see TransferMatcher.InOneAccount): its two lines are one transfer.
        var twin = t is { LinkedId: { } l, StatementId: not null } && db.GetTransaction(l) is { } o && o.AccountId == t.AccountId ? o : null;
        // Given another account it comes from, it is the line received that is kept as the transfer.
        if (twin is not null && input.Ends is { } ends && ends.To == t.AccountId == t.Amount < 0) (t, twin) = (twin, null);
        id = t.Id;
        var brandChanged = input.Brand.Trim() != t.Brand;
        var categoryChanged = input.CategoryId != t.CategoryId;
        input = Place(t, input);
        // An operation put in another account is in that account's currency.
        if (input.AccountId is { } moved && moved != t.AccountId && db.Accounts().FirstOrDefault(x => x.Id == moved) is { } account) t.Currency = account.Currency;
        Apply(t, input, keepSources: true);
        if (brandChanged) t.BrandSource = ValueSource.User;
        if (categoryChanged) t.CategorySource = ValueSource.User;
        if (input.AccountId is { } a && db.Accounts().Any(x => x.Id == a)) t.AccountId = a;
        db.UpdateTransaction(t);
        if (twin is not null && input.Ends is null && Categories.IsTransfer(t.CategoryId))
        {
            (twin.Date, twin.Amount) = (t.Date, -t.Amount);
            db.UpdateTransaction(twin);
        }
        if (brandChanged || categoryChanged)
        {
            db.InTransaction(() =>
            {
                if (brandChanged) Learn(t, t.Brand, null);
                if (categoryChanged && allOfBrand) ApplyToBrand(t, t.CategoryId);
            });
        }
        // A transfer whose day, amount or accounts changed has its other half found (or made) again.
        if (Categories.IsTransfer(t.CategoryId)) id = TransferMatcher.JoinByHand(db).GetValueOrDefault(id, id);
        if (brandChanged || categoryChanged || Categories.IsTransfer(t.CategoryId) || t.LinkedId is not null) ReapplyRules();
        return SummaryService.View(db.GetTransaction(id)!, db.TagIndex());
    }

    /// <summary>Deletes an operation, and the other half of it the app made; what was linked to it is looked at again.</summary>
    public void Delete(long id)
    {
        var t = Find(id);
        db.DeleteTransaction(t.Id);
        if (t.LinkedId is not null || Categories.IsTransfer(t.CategoryId) || t.CategoryId == Categories.CardSpending) ReapplyRules();
    }

    /// <summary>
    /// The category of a brand, set from the brand list: every operation of the brand and every wording learned for it
    /// take it. Returns how many operations changed.
    /// </summary>
    /// <summary>
    /// Renames a brand everywhere: every operation of it and every wording learned for it take the new name (kept as
    /// the person's choice). Two brands renamed to one become one. Says how many operations changed.
    /// </summary>
    public int RenameBrand(string from, string to)
    {
        to = to.Trim();
        if (to.Length == 0) throw new ArgumentException("The brand name is empty.");
        if (to.Length > 80) throw new ArgumentException("The brand name is too long.");
        if (to == from) return 0;
        var txs = db.AllTransactions().Where(x => string.Equals(x.Brand, from, StringComparison.OrdinalIgnoreCase)).ToList();
        db.InTransaction(() =>
        {
            foreach (var t in txs)
            {
                t.Brand = to;
                t.BrandSource = ValueSource.User;
                db.UpdateTransaction(t);
            }
            db.RenameBrandRules(from, to);
        });
        ReapplyRules();
        return txs.Count;
    }

    public int SetBrandCategory(string brand, string categoryId)
    {
        if (!Categories.Exists(categoryId)) throw new ArgumentException($"Unknown category '{categoryId}'.");
        var before = db.AllTransactions().ToDictionary(x => x.Id, x => x.CategoryId);
        db.InTransaction(() =>
        {
            db.UpsertBrandCategory(brand, categoryId);
            db.SetBrandRulesCategory(brand, categoryId);
            db.SetCategoryOf(db.AllTransactions()
                .Where(x => string.Equals(x.Brand, brand, StringComparison.OrdinalIgnoreCase) && x.CategoryId != categoryId)
                .Select(x => x.Id).ToList(), categoryId, ValueSource.User);
        });
        ReapplyRules();
        return db.AllTransactions().Count(x => before.TryGetValue(x.Id, out var c) && c != x.CategoryId);
    }

    /// <summary>
    /// Remembers a correction. A real merchant is learned by its name (and its brand for the category);
    /// generic bank wording ("Paiement de facture", "Transfert entre comptes") only together with its exact amount.
    /// </summary>
    private void Learn(Transaction t, string brand, string? categoryId)
    {
        var label = t.RawLabel.Length > 0 ? t.RawLabel : brand;
        var system = SystemOf(t.AccountId);
        var key = Classifier.LearningKey(label, t.Amount, t.BankCategory, system);
        if (key.Length > 0) db.UpsertKeyRule(key, brand, categoryId);
        if (categoryId is not null && !Classifier.IsGenericLabel(label, t.BankCategory, system)) db.UpsertBrandCategory(brand, categoryId);
    }

    private static void Apply(Transaction t, TransactionInput input, bool keepSources = false)
    {
        if (!DateOnly.TryParseExact(input.Date, "yyyy-MM-dd", out var date)) throw new ArgumentException("The date is not valid.");
        if (input.Amount == 0) throw new ArgumentException("The amount cannot be zero.");
        if (Math.Abs(input.Amount) > 1_000_000_000m) throw new ArgumentException("The amount is too large.");
        if (!Categories.Exists(input.CategoryId)) throw new ArgumentException($"Unknown category '{input.CategoryId}'.");
        var brand = input.Brand.Trim();
        if (brand.Length == 0) throw new ArgumentException("The brand name is empty.");
        // The day the bank booked it stays known when the person dates it otherwise.
        if (t.StatementId is not null && date != t.Date) t.Booked ??= t.Date;
        t.Date = date;
        t.Amount = decimal.Round(input.Amount, 2, MidpointRounding.AwayFromZero);
        t.Brand = brand;
        t.CategoryId = input.CategoryId;
        t.Note = input.Note?.Trim() ?? "";
        // Only money coming back from a movement (an investment closed, a transfer in) has an earned part.
        if (input.Earned is { } earned && earned != 0)
        {
            if (t.Amount < 0 || !Categories.IsTransfer(t.CategoryId)) throw new ArgumentException("Only money coming back from an investment or a transfer can have an earned part.");
            if (earned < 0 || earned > t.Amount) throw new ArgumentException("The earned part must be between 0 and the amount received.");
            t.Earned = decimal.Round(earned, 2, MidpointRounding.AwayFromZero);
        }
        else t.Earned = null;
        if (!keepSources)
        {
            t.BrandSource = ValueSource.User;
            t.CategorySource = ValueSource.User;
            t.MerchantKey = Classifier.MerchantKey(Classifier.Normalize(brand));
        }
    }

    /// <summary>
    /// Dates the card purchases of French accounts the day of the purchase (see <see cref="PurchaseDates"/>), those imported
    /// before the app did it at import too; an operation the person dated keeps their date.
    /// </summary>
    private void DateCardPurchases()
    {
        var french = db.Accounts().Where(a => a.System == BankingSystem.France).ToDictionary(a => a.Id);
        if (french.Count == 0) return;
        var dates = new List<(long, DateOnly, DateOnly)>();
        foreach (var t in db.AllTransactions())
            if (t.Booked is null && t.StatementId is not null && french.ContainsKey(t.AccountId) && PurchaseDates.Of(t.RawLabel, t.Date) is { } day && day != t.Date)
                dates.Add((t.Id, day, t.Date));
        db.SetDates(dates);
    }

    /// <summary>
    /// The French current accounts whose purchases of a month are taken on one day have a deferred debit card: their type
    /// says it. <paramref name="accountId"/>: only that account (null: every one).
    /// </summary>
    public void RecogniseDeferredCards(long? accountId = null)
    {
        foreach (var account in db.Accounts().Where(a => a.System == BankingSystem.France && a.Kind == AccountKind.Bank && (accountId is null || a.Id == accountId)))
        {
            var own = db.AllTransactions().Where(t => t.AccountId == account.Id && t.Booked is not null).ToList();
            if (!own.Any(t => t.Deferred) && !PurchaseDates.AreDeferred(own.Select(t => (t.Date, t.BookedDay)))) continue;
            account.Kind = AccountKind.DeferredBank;
            db.UpdateAccount(account);
        }
    }

    /// <summary>
    /// The exchange rates used to pair the two halves of a movement between accounts in two currencies (see <see
    /// cref="TransferMatcher.Link"/>); without them, only halves in one currency are paired.
    /// </summary>
    public TransferMatcher.Converter? Convert { get; set; }

    /// <summary>
    /// Files as salaries the operations <see cref="SalaryDetector"/> recognises in <paramref name="all"/>; returns the
    /// ones changed.
    /// </summary>
    public static List<Transaction> LearnSalaries(IReadOnlyList<Transaction> all, IReadOnlyDictionary<long, Account> accounts)
    {
        var lines = new List<SalaryDetector.Line>();
        for (var i = 0; i < all.Count; i++)
        {
            var t = all[i];
            var system = accounts.GetValueOrDefault(t.AccountId)?.System ?? BankingSystem.NorthAmerica;
            var label = t.RawLabel.Length > 0 ? t.RawLabel : t.Brand;
            if (SalaryDetector.Candidate(t.Amount, t.CategoryId, t.CategorySource, t.LinkedId is not null, label, t.BankCategory, system))
                lines.Add(new SalaryDetector.Line(i, t.Date, t.Amount, t.Currency, Classifier.PayerKey(label)));
        }
        var changed = new List<Transaction>();
        foreach (var i in SalaryDetector.Find(lines))
        {
            var t = all[i];
            if (t.CategoryId == "salary") continue;
            t.CategoryId = "salary";
            t.CategorySource = ValueSource.Detected;
            changed.Add(t);
        }
        return changed;
    }

    /// <summary>
    /// Re-runs the dictionary over every operation the person has not corrected by hand, then links the movements
    /// between their own accounts again. Returns how many operations ended up different.
    /// </summary>
    public int ReapplyRules()
    {
        DateCardPurchases();
        DeferredCards.Mark(db);
        TransferMatcher.JoinByHand(db);
        TransferMatcher.MakeHalves(db, Convert);
        var before = db.AllTransactions().ToDictionary(t => t.Id, t => (t.Brand, t.BrandSource, t.CategoryId, t.CategorySource));
        var classifiers = new Dictionary<BankingSystem, Classifier>();
        var accounts = db.Accounts().ToDictionary(a => a.Id);
        // The new brands and categories are set on the operations kept in memory (what the linking reads) and written
        // once the movements are linked again, only where they end up different: a paired half the dictionary reads
        // as something else, then linked again, is not written twice for nothing.
        var changed = new List<Transaction>();
        try
        {
            foreach (var t in db.AllTransactions())
            {
                if (t.BrandSource == ValueSource.User && t.CategorySource == ValueSource.User) continue;
                var account = accounts.GetValueOrDefault(t.AccountId);
                var system = account?.System ?? BankingSystem.NorthAmerica;
                if (!classifiers.TryGetValue(system, out var classifier)) classifiers[system] = classifier = NewClassifier(system);
                var c = classifier.Classify(t.RawLabel.Length > 0 ? t.RawLabel : t.Brand, t.Amount, t.BankCategory);
                var dirty = false;
                if (t.BrandSource != ValueSource.User && t.RawLabel.Length > 0 && c.Brand != t.Brand) { t.Brand = c.Brand; t.BrandSource = c.BrandSource; dirty = true; }
                if (t.CategorySource != ValueSource.User && (c.CategoryId != t.CategoryId || t.CategorySource == ValueSource.Linked)) { t.CategoryId = c.CategoryId; t.CategorySource = c.CategorySource; dirty = true; }
                if (dirty) changed.Add(t);
            }
            TransferMatcher.Link(db, Convert);
            changed.AddRange(LearnSalaries(db.AllTransactions(), accounts));
        }
        finally
        {
            db.InTransaction(() =>
            {
                foreach (var t in changed)
                    if (before.TryGetValue(t.Id, out var b) && (b.Brand, b.BrandSource, b.CategoryId, b.CategorySource) != (t.Brand, t.BrandSource, t.CategoryId, t.CategorySource))
                        db.UpdateTransaction(t);
            });
        }
        return db.AllTransactions().Count(t => before.TryGetValue(t.Id, out var b) && (b.Brand != t.Brand || b.CategoryId != t.CategoryId));
    }
}
