using System.Globalization;
using ProductivityApp.Finance.Parsing;

namespace ProductivityApp.Finance.UnitTests.Parsing;

/// <summary>The day of a card purchase written in a French label (PurchaseDates).</summary>
public class PurchaseDatesTests
{
    private static DateOnly Day(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("CB EXEMPLE MARCHE FACT 031025", "2025-11-04", "2025-10-03")]          // Caisse d'Epargne, Banque Populaire
    [InlineData("RETRAIT DAB 0001234 051025 09H30", "2025-10-06", "2025-10-05")]
    [InlineData("CARTE 03/10/25 EXEMPLE CB*1234", "2025-10-05", "2025-10-03")]         // BoursoBank
    [InlineData("CARTE 28/12 EXEMPLE PARIS", "2026-01-02", "2025-12-28")]              // Fortuneo: no year
    [InlineData("PAIEMENT CB 0310 LYON EXEMPLE CARTE 1234", "2025-10-05", "2025-10-03")] // CIC, Crédit Mutuel
    [InlineData("FACTURE CARTE DU 031025 EXEMPLE", "2025-10-05", "2025-10-03")]        // BNP Paribas
    [InlineData("CARTE X1234 03/10 EXEMPLE", "2025-10-05", "2025-10-03")]              // Société Générale
    [InlineData("ACHAT CB EXEMPLE 03.10.25", "2025-10-05", "2025-10-03")]              // La Banque Postale
    public void Of_LabelWithThePurchaseDay_ReturnsThatDay(string label, string booked, string expected)
    {
        var day = PurchaseDates.Of(label, Day(booked));

        Assert.Equal(Day(expected), day);
    }

    [Theory]
    [InlineData("PRLV EDF CLIENTS PARTICULIERS", "2025-10-05")]
    [InlineData("ECH PRET 0000001 DU 05/10/25", "2025-10-05")]
    [InlineData("CB EXEMPLE FACT 071025", "2025-10-05")]       // after its own debit
    [InlineData("CB EXEMPLE FACT 031024", "2025-10-05")]       // a year before
    [InlineData("CB EXEMPLE FACT 310225", "2025-10-05")]       // no such day
    [InlineData("CB EXEMPLE FACT 031325", "2025-10-05")]       // no such month
    public void Of_LabelWithoutAPossiblePurchaseDay_ReturnsNull(string label, string booked)
    {
        var day = PurchaseDates.Of(label, Day(booked));

        Assert.Null(day);
    }

    [Fact]
    public void AreDeferred_AMonthOfPurchasesTakenOnOneDay_ReturnsTrue()
    {
        var debit = Day("2025-11-04");

        var deferred = PurchaseDates.AreDeferred([(Day("2025-10-02"), debit), (Day("2025-10-11"), debit), (Day("2025-10-27"), debit)]);

        Assert.True(deferred);
    }

    [Fact]
    public void AreDeferred_PurchasesTakenAfterAWeekend_ReturnsFalse()
    {
        var monday = Day("2025-10-06");

        var deferred = PurchaseDates.AreDeferred([(Day("2025-10-02"), monday), (Day("2025-10-03"), monday), (Day("2025-10-04"), monday)]);

        Assert.False(deferred);
    }
}
