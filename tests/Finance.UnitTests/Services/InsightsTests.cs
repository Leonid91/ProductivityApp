using System.Globalization;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>Which operations come back: a subscription does, the purchases and the monthly debit of a deferred card do not.</summary>
public sealed class InsightsTests
{
    private static Transaction[] Monthly(string category, string brand, bool deferred = false) =>
        [.. Enumerable.Range(1, 6).Select(m => new Transaction
        {
            Id = m, AccountId = 1, Date = DateOnly.ParseExact(m.ToString("'2026-'00'-04'", CultureInfo.InvariantCulture), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Amount = -20m, Currency = "EUR", Brand = brand, RawLabel = brand, CategoryId = category, Deferred = deferred,
        })];

    [Fact]
    public void Detect_SameAmountEveryMonth_IsMonthly() =>
        Assert.Equal(6, RecurringDetector.Detect(Monthly("subscriptions", "Example Stream")).Count);

    [Fact]
    public void Detect_PurchasesOfADeferredCard_AreLeftOut() =>
        Assert.Empty(RecurringDetector.Detect(Monthly("subscriptions", "Example Stream", deferred: true)));

    [Fact]
    public void Detect_MonthlyDebitOfACard_IsNotRecurring() =>
        Assert.Empty(RecurringDetector.Detect(Monthly(Categories.CardSpending, "Deferred debit card")));
}
