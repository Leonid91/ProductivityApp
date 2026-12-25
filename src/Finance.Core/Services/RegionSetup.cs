using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.Services;

/// <summary>
/// The installation steps, shown when the app opens for the first time on any system: a region (<see
/// cref="RegionPreset"/>), then what it proposes, kept or changed. A database made by this version waits for them (<see
/// cref="Due"/>); one with data from before does not.
/// </summary>
public static class RegionSetup
{
    /// <summary>The setting saying that the steps are still to be done ("true"), written with a new database.</summary>
    public const string DueSetting = "setupDue";

    public static bool Due(Database db) => db.GetSetting(DueSetting) == "true";

    /// <summary>Checks the calendars of holidays chosen and unchecks the others.</summary>
    public static void ChooseHolidays(Holidays holidays, IReadOnlyCollection<string> chosen)
    {
        foreach (var c in holidays.Calendars().ToList())
            if (c.Active != chosen.Contains(c.Id)) holidays.SetActive(c.Id, chosen.Contains(c.Id));
    }

    /// <summary>
    /// Adds the banks chosen that are not in the person's list, on the banking system chosen and in the region's currency. The
    /// first time, the bank a new database starts with goes when it was not chosen (it has no account).
    /// </summary>
    public static void ChooseBanks(Database db, IEnumerable<string> chosen, string country, BankingSystem system, string currency)
    {
        var names = chosen.Select(n => n.Trim()).Where(n => n.Length is > 0 and <= 80).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var first = Due(db);
        db.InTransaction(() =>
        {
            var used = db.Accounts().Select(a => a.BankId).ToHashSet();
            foreach (var bank in db.Banks())
            {
                if (names.RemoveAll(n => string.Equals(n, bank.Name, StringComparison.OrdinalIgnoreCase)) == 0)
                {
                    if (first && !used.Contains(bank.Id)) db.DeleteBank(bank.Id);
                }
                else if (first && !used.Contains(bank.Id))
                {
                    (bank.System, bank.Currency) = (system, currency);
                    db.UpdateBank(bank);
                }
            }
            foreach (var name in names) db.AddBank(new Bank { Name = name, Country = country, System = system, Currency = currency });
        });
    }
}
