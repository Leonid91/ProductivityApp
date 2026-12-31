namespace ProductivityApp.Finance.Model;

/// <summary>Where a brand or category value came from. User wins over everything.</summary>
public enum ValueSource
{
    Default = 0, Keyword = 1, BuiltIn = 2, Learned = 3, User = 4,
    /// <summary>The category the bank itself printed or exported.</summary>
    Bank = 5,
    /// <summary>Recognised as the other half of a movement between two of the person's own accounts.</summary>
    Linked = 6,
    /// <summary>Learned from the history: a salary, paid again and again on a pay cycle (see Services.SalaryDetector).</summary>
    Detected = 7,
}

/// <summary>Bank is a chequing / current account (with a debit card).</summary>
/// <remarks>DeferredBank is a French current account whose card is a deferred debit card: the purchases of a month are taken from it on one day.</remarks>
public enum AccountKind { Bank = 0, CreditCard = 1, Savings = 2, DeferredBank = 3 }

/// <summary>
/// North America: chequing, savings and credit card accounts are separate, and paying the card from chequing is a
/// movement between own accounts. France has no credit cards: purchases with the debit card come out of the current
/// account directly; a deferred-debit card (an option of the debit card) is settled by one monthly debit.
/// </summary>
public enum BankingSystem { NorthAmerica = 0, France = 1 }

/// <summary>Account types named the way the banking system names them (same words as the interface).</summary>
public static class AccountTypes
{
    public static string Label(AccountKind kind, BankingSystem system) => (kind, system) switch
    {
        (AccountKind.CreditCard, BankingSystem.France) => "Deferred debit card (own statement)",
        (AccountKind.DeferredBank, BankingSystem.France) => "Current account (deferred debit card)",
        (AccountKind.Savings, BankingSystem.France) => "Savings (livret)",
        (AccountKind.Bank, BankingSystem.France) => "Current account (debit card)",
        (AccountKind.CreditCard, _) => "Credit card",
        (AccountKind.Savings, _) => "Savings account",
        _ => "Chequing account",
    };
}

public sealed class Account
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Currency { get; set; } = "CAD";
    public AccountKind Kind { get; set; }
    /// <summary>Bank name read on the statement, if any.</summary>
    public string? Bank { get; set; }
    /// <summary>Last four digits only. The full number is never stored.</summary>
    public string? Last4 { get; set; }
    /// <summary>The bank (of the person's bank list) this account is at; null for cash and manual entries.</summary>
    public long? BankId { get; set; }
    /// <summary>Banking system of that bank (read with the account, never stored on it).</summary>
    public BankingSystem System { get; set; }
}

/// <summary>How a bank writes the dates of its files: the person sets it for each bank (see Parsing.BankDates).</summary>
public enum DateFormat { DayMonthYear = 0, MonthDayYear = 1, YearMonthDay = 2 }

/// <summary>A bank of the person's list. Its banking system decides how its cards and movements are read, its date format how its dates are.</summary>
public sealed class Bank
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public BankingSystem System { get; set; }
    /// <summary>Currency new accounts of this bank are imported in.</summary>
    public string Currency { get; set; } = "CAD";
    /// <summary>How the bank writes its dates; when a bank is added without one, the format of its country and banking system.</summary>
    public DateFormat? DateFormat { get; set; }
}

public sealed class Transaction
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public long? StatementId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>
    /// The day the bank took the money from the account (or put it in), when the operation is dated otherwise: a French card
    /// purchase is dated the day of the purchase, written in its label (see Parsing.PurchaseDates).
    /// </summary>
    public DateOnly? Booked { get; set; }
    /// <summary>The day the balance of the account moved.</summary>
    public DateOnly BookedDay => Booked ?? Date;
    /// <summary>
    /// A purchase made with a deferred debit card, which the account pays later in the card's one debit of the month: shown
    /// for information, never counted (that debit is what is spent). Worked out by <see cref="Services.DeferredCards"/>.
    /// </summary>
    public bool Deferred { get; set; }
    /// <summary>Signed: negative is money going out, positive is money coming in.</summary>
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "CAD";
    /// <summary>The label exactly as printed on the statement (empty for manual entries).</summary>
    public string RawLabel { get; set; } = "";
    public string MerchantKey { get; set; } = "";
    public string Brand { get; set; } = "";
    public ValueSource BrandSource { get; set; }
    public string CategoryId { get; set; } = Categories.OtherExpense;
    public ValueSource CategorySource { get; set; }
    public string Note { get; set; } = "";
    /// <summary>Category given by the bank in its export, if any ("Epicerie", "Paiement carte de credit"...).</summary>
    public string BankCategory { get; set; } = "";
    /// <summary>The other half of a movement between two of the person's own accounts, when it was found.</summary>
    public long? LinkedId { get; set; }
    /// <summary>
    /// The account the person chose for the other side of a movement (where the money went, or came from):
    /// <see cref="OutsideApp"/> when they said it is none of theirs; null when they chose nothing (the other half is looked for).
    /// </summary>
    public long? OtherAccount { get; set; }
    public const long OutsideApp = 0;
    /// <summary>What the other account received (or sent), without sign, when it is in another currency.</summary>
    public decimal? OtherAmount { get; set; }
    /// <summary>
    /// This operation is the other half of that one, made by the app because the account the person chose has no line for
    /// it (an account kept by hand). It follows that operation, and goes when a statement brings the real line.
    /// </summary>
    public long? MadeFor { get; set; }
    /// <summary>
    /// For money coming back from an investment (a movement): the part the person says was earned (gain, interest),
    /// counted as income. The rest is their own money coming back. Null when not given: never guessed.
    /// </summary>
    public decimal? Earned { get; set; }
}

public sealed class StatementRecord
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public string FileName { get; set; } = "";
    public string FileHash { get; set; } = "";
    public DateOnly? PeriodStart { get; set; }
    public DateOnly? PeriodEnd { get; set; }
    public decimal? OpeningBalance { get; set; }
    public decimal? ClosingBalance { get; set; }
    /// <summary>The day the closing balance is of, when it is not <see cref="PeriodEnd"/>.</summary>
    public DateOnly? ClosingDay { get; set; }
    public bool Verified { get; set; }
    public string Method { get; set; } = "";
    public DateTime ImportedAt { get; set; }
    public int TransactionCount { get; set; }
}

/// <summary>A learned dictionary entry: a merchant key (or a brand) mapped to a brand and/or a category.</summary>
public sealed class BrandRule
{
    public long Id { get; set; }
    /// <summary>Normalised merchant key, or empty when the rule is a brand-level category override.</summary>
    public string MerchantKey { get; set; } = "";
    public string Brand { get; set; } = "";
    public string? CategoryId { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public static class KnownBanks
{
    /// <summary>The bank whose statements and exports the reader is proven on.</summary>
    public const string National = "National Bank of Canada";
}

/// <summary>
/// A balance of an account typed by hand: what it holds at the end of <see cref="Day"/>, in its own currency. HoldsTo: the last
/// day whose operations it counts (the day itself, or the day it was typed on when the period was not over yet: the operations
/// that come later are added to it).
/// </summary>
public sealed record TypedCash(long AccountId, DateOnly Day, DateOnly HoldsTo, decimal Amount);

/// <summary>What the transfers of an account come to over a period, typed by hand, in the currency it was typed in.</summary>
public sealed record TypedNet(long AccountId, DateOnly From, DateOnly To, string Currency, decimal Amount);
