namespace ProductivityApp.Finance.Classification;

/// <summary>The chains found in France (Assets/french-shops.txt), found by the first word of a shop's name.</summary>
internal static class FrenchShops
{
    private static readonly Lazy<(ILookup<string, (string Pattern, BrandEntry Entry)> ByWord, (string Pattern, BrandEntry Entry)[] All)> Shops = new(Load);

    /// <summary>Every chain of the list.</summary>
    public static IReadOnlyList<BrandEntry> All => [.. Shops.Value.All.Select(s => s.Entry).Distinct()];

    /// <summary>The chain with the longest name that starts this one, word for word.</summary>
    public static (BrandEntry Entry, int Length)? Starting(string firstWord, string name)
    {
        (BrandEntry, int)? best = null;
        var length = 0;
        foreach (var (pattern, entry) in Shops.Value.ByWord[firstWord])
        {
            if (pattern.Length <= length || !name.StartsWith(pattern, StringComparison.Ordinal) || name.Length > pattern.Length && name[pattern.Length] != ' ') continue;
            best = (entry, length = pattern.Length);
        }
        return best;
    }

    /// <summary>The only chain whose name goes on where this one is cut.</summary>
    public static BrandEntry? Cut(string name)
    {
        var entries = Shops.Value.All.Where(s => s.Pattern.Length > name.Length && s.Pattern.StartsWith(name, StringComparison.Ordinal)).Select(s => s.Entry).Distinct().Take(2).ToList();
        return entries.Count == 1 ? entries[0] : null;
    }

    private static (ILookup<string, (string, BrandEntry)>, (string, BrandEntry)[]) Load()
    {
        using var stream = typeof(FrenchShops).Assembly.GetManifestResourceStream("french-shops.txt") ?? throw new InvalidOperationException("french-shops.txt is missing");
        using var reader = new StreamReader(stream);
        var all = new List<(string Pattern, BrandEntry Entry)>();
        var category = "";
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[') { category = line[1..^1]; continue; }
            var parts = line.Split('|');
            var entry = new BrandEntry(parts[0], category, parts.Length > 1 ? parts[1].Split(';') : [parts[0]]);
            foreach (var name in entry.Patterns.Select(Classifier.Normalize))
            {
                all.Add((name, entry));
                // Some terminals print a name without its spaces ("CAFEJOYEUX").
                if (name.Contains(' ') && name.Length > 8) all.Add((name.Replace(" ", ""), entry));
            }
        }
        return (all.ToLookup(s => s.Pattern.Split(' ')[0]), [.. all]);
    }
}
