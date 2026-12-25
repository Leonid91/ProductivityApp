using ProductivityApp.Finance.IntegrationTests.Infrastructure;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.IntegrationTests.Services;

/// <summary>What the installation steps save, and the answers given while a package was installed.</summary>
public sealed class RegionSetupTests : IDisposable
{
    private readonly TestStore _store = new();

    public void Dispose() => _store.Dispose();

    [Fact]
    public void Due_NewDatabase_IsTrue() => Assert.True(RegionSetup.Due(_store.Db));

    [Fact]
    public void Due_DatabaseOpenedAgainOnceTheStepsAreDone_IsFalse()
    {
        _store.Db.SetSetting(RegionSetup.DueSetting, "false");

        using var again = new Database(_store.DatabasePath);

        Assert.False(RegionSetup.Due(again));
    }

    [Theory]
    [InlineData("CA", 1)]
    [InlineData("FR", 0)]
    public void DropBankOfAnotherRegion_NewDatabase_KeepsOnlyABankOfTheRegion(string region, int banks)
    {
        RegionSetup.DropBankOfAnotherRegion(_store.Db, RegionPreset.Of(region));

        Assert.Equal(banks, _store.Db.Banks().Count);
    }

    [Fact]
    public void DropBankOfAnotherRegion_BankWithAnAccount_StaysInTheList()
    {
        _store.AddAccount();

        RegionSetup.DropBankOfAnotherRegion(_store.Db, RegionPreset.France);

        Assert.Single(_store.Db.Banks());
    }

    [Fact]
    public void DropBankOfAnotherRegion_StepsOpenedAgain_RemovesNoBank()
    {
        _store.Db.SetSetting(RegionSetup.DueSetting, "false");

        RegionSetup.DropBankOfAnotherRegion(_store.Db, RegionPreset.France);

        Assert.Single(_store.Db.Banks());
    }

    [Fact]
    public void Read_AnswersOfAPackage_GivesEachSettingAndTheHolidays()
    {
        var choice = SetupChoice.Read("region=FR\namountFormat=1 234,50\nholidays=fr,ca\n");

        Assert.Equal(new Dictionary<string, string> { ["region"] = "FR", ["amountFormat"] = "1 234,50" }, choice.Settings);
        Assert.Equal(["fr", "ca"], choice.Holidays);
    }

    [Fact]
    public void Read_NoHolidays_GivesNone() => Assert.Empty(SetupChoice.Read("region=CA\nholidays=\n").Holidays);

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
