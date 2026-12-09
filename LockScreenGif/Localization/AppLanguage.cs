namespace LockscreenGif.Localization;

public sealed record AppLanguage(
    string Tag,
    string NativeName,
    string Script,
    string Plural,
    bool IsRightToLeft = false,
    bool DefaultVariant = false,
    string[]? Regions = null
)
{
    public static AppLanguage? Find(IReadOnlyList<AppLanguage> catalog, string? tag) =>
        catalog.FirstOrDefault(item => item.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase));

    // Keep the Windows preference order even when an earlier entry requires a regional fallback.
    public static AppLanguage Match(IReadOnlyList<AppLanguage> catalog, IEnumerable<string> preferences)
    {
        foreach (var tag in preferences)
        {
            if (string.IsNullOrWhiteSpace(tag) || tag.Length > 85)
            {
                continue;
            }
            if (Find(catalog, tag) is { } exact)
            {
                return exact;
            }
            var parts = tag.Split('-');
            if (parts.Any(part => part.Length is 0 or > 8 || !part.All(char.IsAsciiLetterOrDigit)))
            {
                continue;
            }
            var candidates = catalog.Where(item => item.Tag.Split('-')[0].Equals(parts[0], StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length == 0)
            {
                continue;
            }
            var i = 1;
            if (parts.Length > i && parts[i].Length == 4 && parts[i].All(char.IsAsciiLetter))
            {
                var script = parts[i++];
                candidates = candidates.Where(item => item.Script.Equals(script, StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            var region =
                parts.Length > i
                && ((parts[i].Length == 2 && parts[i].All(char.IsAsciiLetter)) || (parts[i].Length == 3 && parts[i].All(char.IsAsciiDigit)))
                    ? parts[i++]
                    : null;
            // Only valid variant or extension sequences may follow the language, script and region.
            if (i < parts.Length && !ValidSuffix(parts.AsSpan(i)))
            {
                continue;
            }
            if (
                region != null
                && candidates.FirstOrDefault(item => item.Regions?.Contains(region, StringComparer.OrdinalIgnoreCase) == true)
                    is { } regional
            )
            {
                return regional;
            }
            if (candidates.Length == 1)
            {
                return candidates[0];
            }
            if (candidates.FirstOrDefault(item => item.DefaultVariant) is { } fallback)
            {
                return fallback;
            }
        }
        return catalog.First(item => item.Tag == "en-US");
    }

    private static bool ValidSuffix(ReadOnlySpan<string> parts)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < parts.Length && (parts[i].Length >= 5 || (parts[i].Length == 4 && char.IsAsciiDigit(parts[i][0]))))
        {
            if (!seen.Add(parts[i++]))
            {
                return false;
            }
        }
        while (i < parts.Length)
        {
            var singleton = parts[i++];
            if (singleton.Length != 1 || !seen.Add(singleton) || i == parts.Length)
            {
                return false;
            }
            if (singleton.Equals("x", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (parts[i].Length < 2)
            {
                return false;
            }
            while (i < parts.Length && parts[i].Length >= 2)
            {
                i++;
            }
        }
        return true;
    }

    // CLDR cardinal rules for the non-negative integer file and frame counts used by the app.
    public string Form(long n)
    {
        var last = n % 10;
        var pair = n % 100;
        return Plural switch
        {
            "other" => "Other",
            "arabic" => n switch
            {
                0 => "Zero",
                1 => "One",
                2 => "Two",
                _ when pair is >= 3 and <= 10 => "Few",
                _ when pair is >= 11 and <= 99 => "Many",
                _ => "Other",
            },
            "polish" or "slavic" when (Plural == "polish" ? n == 1 : last == 1 && pair != 11) => "One",
            "polish" or "slavic" => last is >= 2 and <= 4 && pair is not (>= 12 and <= 14) ? "Few" : "Many",
            "czech" when n is >= 2 and <= 4 => "Few",
            "zeroOneMillion" when n == 0 => "One",
            "zeroOneMillion" or "million" when n > 0 && n % 1_000_000 == 0 => "Many",
            _ => n == 1 ? "One" : "Other",
        };
    }
}
