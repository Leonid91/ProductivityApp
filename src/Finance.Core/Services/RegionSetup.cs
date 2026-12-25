using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Storage;

namespace ProductivityApp.Finance.Services;

/// <summary>What was chosen in the installation steps: settings by name, and the calendars of holidays.</summary>
public sealed record SetupChoice(Dictionary<string, string> Settings, List<string> Holidays)
{
    /// <summary>
    /// The answers given to the Debian package while the system installed it (its /etc/productivityapp/setup.conf): a
    /// "setting=value" per line, and "holidays=ca,qc".
    /// </summary>
    public static SetupChoice Read(string text)
    {
        var answers = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());
        var holidays = answers.Remove("holidays", out var ids) ? ids.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
        return new SetupChoice(answers, [.. holidays]);
    }
}

/// <summary>
/// The installation steps: a region (<see cref="RegionPreset"/>), then what it proposes, kept or changed. A database made
/// by this version waits for them (<see cref="Due"/>); one with data from before does not.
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

    /// <summary>The bank a new database starts with goes when it is of another region and has no account: banks come with the files imported.</summary>
    public static void DropBankOfAnotherRegion(Database db, RegionPreset region)
    {
        if (!Due(db)) return;
        var used = db.Accounts().Select(a => a.BankId).ToHashSet();
        foreach (var bank in db.Banks().Where(b => b.Country != region.Name && !used.Contains(b.Id)).ToList()) db.DeleteBank(bank.Id);
    }
}
