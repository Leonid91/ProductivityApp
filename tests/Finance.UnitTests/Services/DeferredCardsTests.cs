using System.Globalization;
using ProductivityApp.Finance.Parsing;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>Which lines of a French account are purchases of a deferred debit card, paid by a debit of their own.</summary>
public sealed class DeferredCardsTests
{
    private static readonly DateOnly Covered = Day("2026-02-28");

    private static DateOnly Day(string day) => DateOnly.Parse(day, CultureInfo.InvariantCulture);

    private static DeferredCards.Line Line(long id, string day, string booked, string label = "CB BOOKSHOP", decimal amount = -10m) => new(id, Day(day), Day(booked), label, amount);

    private static ParsedRow Row(string operation, string? value, string label = "CB BOOKSHOP") =>
        new() { Label = label, Date = Day("2026-01-08"), Operation = operation, ValueDate = value is null ? null : Day(value) };

    [Theory]
    [InlineData("Carte bancaire", "2026-02-04")]
    [InlineData("CARTE", "2026-01-09")]
    public void DebitDay_CardPurchaseWithALaterValueDate_IsTheValueDate(string operation, string value) =>
        Assert.Equal(Day(value), DeferredCards.DebitDay(Row(operation, value), Day("2026-01-08")));

    [Theory]
    [InlineData("Carte bancaire", "2026-01-08", "CB BOOKSHOP")] // debited the same day
    [InlineData("Carte bancaire", null, "CB BOOKSHOP")]
    [InlineData("Carte bancaire", "2027-01-08", "CB BOOKSHOP")] // a year later: not the day of a debit
    [InlineData("Carte bancaire", "2026-02-04", "DEBIT DIFFERE N° ...1111")]
    [InlineData("Prelevement", "2026-02-04", "MOBILE OPERATOR")]
    [InlineData("", "2026-02-04", "CB BOOKSHOP")]
    public void DebitDay_AnyOtherLine_IsNone(string operation, string? value, string label) =>
        Assert.Null(DeferredCards.DebitDay(Row(operation, value, label), Day("2026-01-08")));

    [Fact]
    public void Find_DebitOfTheCardOnTheirDay_TakesThePurchasesAndNotTheDebit() =>
        Assert.Equal([1L, 2L], DeferredCards.Find(
            [Line(1, "2026-01-08", "2026-02-04"), Line(2, "2026-02-03", "2026-02-04"), Line(3, "2026-02-04", "2026-02-04", "DEBIT DIFFERE N° ...1111", -20m)], Covered).Order());

    [Fact]
    public void Find_DayCoveredWithoutADebit_TakesNothing() =>
        Assert.Empty(DeferredCards.Find([Line(1, "2026-01-08", "2026-02-04"), Line(2, "2026-01-20", "2026-02-04")], Covered));

    [Fact]
    public void Find_DebitStillToCome_TakesItsPurchases() =>
        Assert.Equal([1L, 2L], DeferredCards.Find([Line(1, "2026-02-08", "2026-03-04"), Line(2, "2026-02-27", "2026-03-04")], Covered).Order());

    [Fact]
    public void Find_PurchaseDebitedAFewDaysAfterTheEnd_IsAnImmediateCard() =>
        Assert.Empty(DeferredCards.Find([Line(1, "2026-02-27", "2026-03-02")], Covered));

    [Fact]
    public void Find_EndOfTheFilesUnknown_TakesNoDebitAsStillToCome() =>
        Assert.Empty(DeferredCards.Find([Line(1, "2026-02-08", "2026-03-04")], null));

    [Theory]
    [InlineData("RETRAIT D'ESPECES CB PLACE", "2026-02-04")] // cash leaves the account at once
    [InlineData("CB BOOKSHOP", "2026-01-08")] // debited the day it is made
    public void Find_LineNotPaidByTheDebit_IsLeftOut(string label, string booked) =>
        Assert.Empty(DeferredCards.Find([Line(1, "2026-01-08", booked, label), Line(2, "2026-02-04", "2026-02-04", "DEBIT DIFFERE N° ...1111", -20m)], Covered));

    [Fact]
    public void Find_CreditWithTheWordsOfTheDebit_IsNotTheDebit() =>
        Assert.Empty(DeferredCards.Find([Line(1, "2026-01-08", "2026-02-04"), Line(2, "2026-02-04", "2026-02-04", "DEBIT DIFFERE N° ...1111", 20m)], Covered));
}
