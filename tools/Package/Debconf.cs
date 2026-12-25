using System.Text;
using ProductivityApp.Finance.Model;
using ProductivityApp.Finance.Services;

/// <summary>
/// The region's steps of the Debian package, asked by the system while it installs it (debconf), as the app asks them
/// elsewhere: the region, then what it proposes, kept or changed one by one. The answers go to
/// /etc/productivityapp/setup.conf, read by the app the first time it opens (SetupChoice.Read). Nothing is asked by an
/// update, nor where the system cannot ask: the app then does. "sudo dpkg-reconfigure productivityapp" asks again.
/// </summary>
static class Debconf
{
    private const string Prefix = "productivityapp/";

    /// <summary>One question: the setting it answers, what it asks, its choices (value, shown) and what each region proposes.</summary>
    private sealed record Question(string Setting, string Text, IReadOnlyList<(string Value, string Shown)> Choices, Func<RegionPreset, string> Of, bool Several = false);

    private static readonly string[] Currencies = ["CAD", "USD", "EUR", "GBP", "CHF", "AUD", "JPY", "MXN"];

    // A date and an amount as each format writes them. The values asked are plain words: a comma separates choices.
    private static readonly DateOnly Sample = new(2026, 12, 25);
    private static readonly (string Value, string Shown)[] Amounts = [("point", "1,234.50"), ("comma", "1 234,50")];

    private static readonly Question[] Questions =
    [
        new("currency", "Main currency", [.. Currencies.Select(c => (c, c))], r => r.Currency),
        new("ratesSource", "Exchange rates", [.. RateSource.Defaults.Select(s => (s.Id, s.Name))], r => RateSource.Defaults.Single(s => s.Format == r.RatesSource).Id),
        new("newBankSystem", "Banking system", [("northAmerica", "Credit card system"), ("france", "Debit card system")], r => r.System == BankingSystem.France ? "france" : "northAmerica"),
        new("dateFormat", "Date format", [.. Formatting.DateFormats.Select(f => (f, Formatting.FormatDate(Sample, f)))], r => r.DateFormat),
        new("amountFormat", "Amounts", Amounts, r => Amounts.Single(a => a.Shown == r.AmountFormat).Value),
        new("calendarFirstDay", "Week starts on", [("0", "Sunday"), ("1", "Monday"), ("6", "Saturday")], r => r.CalendarFirstDay),
        new("holidays", "Holidays", [.. HolidayCalendar.Defaults.Select(c => (c.Id, c.Location))], r => string.Join(", ", r.Holidays), Several: true),
        new("hoursPerWeek", "Hours worked per week", [.. new[] { "35", "37", "39", "40" }.Select(h => (h, h + " hours"))], r => r.HoursPerWeek),
    ];

    /// <summary>The files of the package's control archive, by name, and whether each is a program.</summary>
    public static IEnumerable<(string Name, string Text, bool Program)> Files =>
        [("templates", Templates(), false), ("config", Config(), true), ("postinst", PostInst(), true), ("postrm", PostRm, true)];

    private static string Templates()
    {
        var t = new StringBuilder();
        void Add(string name, string type, string text, IReadOnlyList<(string Value, string Shown)>? choices = null, string? preset = null)
        {
            t.Append($"Template: {Prefix}{name}\nType: {type}\n");
            // The values are named apart from what is shown when they differ.
            if (choices?.Any(c => c.Value != c.Shown) == true) t.Append($"Choices-C: {string.Join(", ", choices.Select(c => c.Value))}\n");
            if (choices is not null) t.Append($"Choices: {string.Join(", ", choices.Select(c => c.Shown.Replace(",", "\\,")))}\n");
            if (preset is not null) t.Append($"Default: {preset}\n");
            t.Append($"Description: {text}\n\n");
        }
        // Without a default: an installation that asks nothing leaves it empty, and the app asks.
        Add("region", "select", "Region:", [.. RegionPreset.All.Select(r => (r.Name, r.Name))]);
        Add("keep", "boolean", "Use the settings of ${region}?\n ${settings}", preset: "true");
        foreach (var q in Questions) Add(q.Setting, q.Several ? "multiselect" : "select", q.Text + ":", q.Choices);
        return t.ToString();
    }

    private static string Shown(Question q, RegionPreset r) =>
        q.Text + ": " + string.Join(" and ", q.Of(r).Split(", ").Select(v => q.Choices.Single(c => c.Value == v).Shown));

    private static string Config()
    {
        var regions = string.Concat(RegionPreset.All.Select(r =>
            $"    {r.Name})\n      db_subst {Prefix}keep region \"{r.Name}\"\n      db_subst {Prefix}keep settings \"{string.Join("; ", Questions.Select(q => Shown(q, r)))}\"\n"
            + (string.Concat(Questions.Select(q => $"      propose {q.Setting} \"{q.Of(r)}\"\n"))) + "      ;;\n"));
        return $$"""
            #!/bin/sh
            set -e
            . /usr/share/debconf/confmodule

            # An update asks nothing.
            if [ "$1" = configure ] && [ -n "$2" ]; then exit 0; fi

            db_get {{Prefix}}region || true
            before="$RET"
            db_input high {{Prefix}}region || true
            db_go || true
            db_get {{Prefix}}region || true
            region="$RET"

            # What the region proposes, unless this region was already answered.
            propose() {
              if [ "$region" != "$before" ]; then db_set {{Prefix}}$1 "$2"; fi
            }
            case "$region" in
            {{regions}}    *) exit 0 ;;
            esac

            db_input high {{Prefix}}keep || true
            db_go || true
            db_get {{Prefix}}keep || true
            if [ "$RET" = false ]; then
              for question in {{string.Join(' ', Questions.Select(q => q.Setting))}}; do
                db_input high {{Prefix}}$question || true
              done
              db_go || true
            fi

            """.Replace("\r\n", "\n");
    }

    private static string PostInst() => $$"""
        #!/bin/sh
        set -e
        . /usr/share/debconf/confmodule

        if [ "$1" = configure ]; then
          db_get {{Prefix}}region || true
          case "$RET" in
        {{string.Concat(RegionPreset.All.Select(r => $"    {r.Name}) region={r.Id} ;;\n"))}}    *) region= ;;
          esac
          if [ -n "$region" ]; then
            mkdir -p /etc/productivityapp
            {
              echo "region=$region"
              for question in {{string.Join(' ', Questions.Where(q => !q.Several && q.Setting != "amountFormat").Select(q => q.Setting))}}; do
                db_get {{Prefix}}$question || true
                echo "$question=$RET"
              done
              db_get {{Prefix}}amountFormat || true
              case "$RET" in
        {{string.Concat(Amounts.Select(a => $"        {a.Value}) echo \"amountFormat={a.Shown}\" ;;\n"))}}      esac
              db_get {{Prefix}}holidays || true
              echo "holidays=$RET" | tr -d ' '
            } > /etc/productivityapp/setup.conf
          fi
        fi
        db_stop
        exit 0

        """.Replace("\r\n", "\n");

    private const string PostRm = "#!/bin/sh\nset -e\nif [ \"$1\" = purge ]; then\n  rm -rf /etc/productivityapp\n  if [ -e /usr/share/debconf/confmodule ]; then\n    . /usr/share/debconf/confmodule\n    db_purge\n  fi\nfi\nexit 0\n";
}
