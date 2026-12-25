using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>What the installation steps save: the holidays and the banks of the region chosen.</summary>
public sealed class RegionSetupTests : IDisposable
{
    private readonly TestStore _store = new();

    public void Dispose() => _store.Dispose();

    private void Choose(params string[] banks) => RegionSetup.ChooseBanks(_store.Db, banks, "France", BankingSystem.France, "EUR");

    [Fact]
    public void Due_NewDatabase_IsTrue() => Assert.True(RegionSetup.Due(_store.Db));

    [Fact]
    public void Due_DatabaseOpenedAgainOnceTheStepsAreDone_IsFalse()
    {
        _store.Db.SetSetting(RegionSetup.DueSetting, "false");

        using var again = new Database(_store.DatabasePath);

        Assert.False(RegionSetup.Due(again));
    }

    [Fact]
    public void ChooseBanks_FirstTimeInFrance_ReplacesTheBankANewDatabaseStartsWith()
    {
        Choose("Caisse d'Epargne");

        var bank = Assert.Single(_store.Db.Banks());
        Assert.Equal(("Caisse d'Epargne", "France", BankingSystem.France, "EUR"), (bank.Name, bank.Country, bank.System, bank.Currency));
    }

    [Fact]
    public void ChooseBanks_BankWithAnAccountNotChosen_StaysInTheList()
    {
        _store.AddAccount();

        Choose("CIC");

        Assert.Equal(["CIC", "National Bank of Canada"], _store.Db.Banks().Select(b => b.Name).Order());
    }

    [Fact]
    public void ChooseBanks_StepsOpenedAgain_AddsWithoutRemoving()
    {
        _store.Db.SetSetting(RegionSetup.DueSetting, "false");

        Choose("CIC", "national bank of canada");

        Assert.Equal(["CIC", "National Bank of Canada"], _store.Db.Banks().Select(b => b.Name).Order());
    }

    [Theory]
    [InlineData("CA", "ca,qc")]
    [InlineData("FR", "fr")]
    public void ChooseHolidays_RegionsOwn_AreTheOnlyOnesChecked(string region, string active)
    {
        var holidays = new Holidays(_store.Db, () => "6,7", () => null);

        RegionSetup.ChooseHolidays(holidays, [.. RegionPreset.Of(region).Holidays]);

        Assert.Equal(active, string.Join(',', holidays.Calendars().Where(c => c.Active).Select(c => c.Id)));
    }

    [Fact]
    public async Task Choose_BankNotInTheListYet_WorksTheWayChosenForNewBanks()
    {
        var imports = new ImportService(_store.Db, () => "EUR", _store.Transactions, newBankSystem: () => BankingSystem.France);
        var draft = await imports.ParseAsync("a.pdf", Testing.CaisseEpargneSectionsGenerator.Pdf(Testing.CaisseEpargneSectionsGenerator.Overdrawn), TestContext.Current.CancellationToken);

        var chosen = imports.Choose(draft.Id, null, null, null);

        Assert.Equal((BankingSystem.France, DateFormat.DayMonthYear), (chosen.System, chosen.DateFormat));
    }
}
