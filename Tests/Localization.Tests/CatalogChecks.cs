using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LockscreenGif.Localization;

namespace Localization.Tests;

internal sealed record SourceEntry(string Text, string Comment)
{
    public string Fingerprint => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text + "\n" + Comment)))[..16];
}

internal static class CatalogChecks
{
    internal static Dictionary<string, SourceEntry> ReadEnglish(XDocument document)
    {
        var source = new Dictionary<string, SourceEntry>(StringComparer.Ordinal);
        foreach (var entry in document.Root!.Elements("data"))
        {
            var key = (string?)entry.Attribute("name");
            var text = (string?)entry.Element("value");
            var comment = (string?)entry.Element("comment");
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(comment))
            {
                throw new InvalidDataException($"{key}: missing key, English text or translator comment");
            }
            if (!source.TryAdd(key, new(text, comment)))
            {
                throw new InvalidDataException($"{key}: duplicate English message");
            }
            // All arguments in the English message must be explained in its own context.
            foreach (Match match in Regex.Matches(text, @"\{[0-9]+\}"))
            {
                if (!comment.Contains(match.Value, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"{key}: describe {match.Value} in the translator comment");
                }
            }
            if (!Loc.ValidFormat(text, text))
            {
                throw new InvalidDataException($"{key}: invalid English format string");
            }
        }
        if (source.Count == 0)
        {
            throw new InvalidDataException("Empty English catalog");
        }
        return source;
    }

    internal static IEnumerable<string> RequiredForms(AppLanguage language) =>
        Enumerable.Range(0, 201).Select(i => language.Form(i)).Append(language.Form(1_000_000)).Append("Other").Distinct();

    internal static Dictionary<string, SourceEntry> Expected(IReadOnlyDictionary<string, SourceEntry> source, AppLanguage language)
    {
        var expected = new Dictionary<string, SourceEntry>(source, StringComparer.Ordinal);
        foreach (var (key, value) in source.Where(pair => pair.Key.EndsWith("_Other", StringComparison.Ordinal)))
        {
            var family = key[..^"Other".Length];
            if (!source.ContainsKey(family + "One"))
            {
                throw new InvalidDataException($"{family}One: English singular form missing");
            }
            foreach (var form in RequiredForms(language))
            {
                // Additional forms are reviewed against the same English source and context as Other.
                expected.TryAdd(family + form, value);
            }
        }
        foreach (var key in source.Keys.Where(key => key.EndsWith("_One", StringComparison.Ordinal)))
        {
            if (!source.ContainsKey(key[..^3] + "Other"))
            {
                throw new InvalidDataException($"{key}: English plural form missing");
            }
        }
        return expected;
    }

    internal static List<string> Validate(AppLanguage language, IReadOnlyDictionary<string, SourceEntry> english, JsonDocument catalog)
    {
        var errors = new List<string>();
        var expected = Expected(english, language);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (catalog.RootElement.ValueKind != JsonValueKind.Object)
        {
            return [$"{language.Tag}: translation catalog must be an object"];
        }
        foreach (var entry in catalog.RootElement.EnumerateObject())
        {
            var where = $"{language.Tag}/{entry.Name}";
            if (!seen.Add(entry.Name))
            {
                errors.Add($"{where}: duplicate key");
            }
            if (!expected.TryGetValue(entry.Name, out var source))
            {
                errors.Add($"{where}: obsolete or unexpected key");
                continue;
            }
            if (entry.Value.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{where}: expected a translation object");
                continue;
            }
            if (entry.Value.EnumerateObject().GroupBy(field => field.Name).Any(group => group.Count() > 1))
            {
                errors.Add($"{where}: duplicate field");
            }
            if (
                !entry.Value.TryGetProperty("source", out var fingerprint)
                || fingerprint.ValueKind != JsonValueKind.String
                || fingerprint.GetString() != source.Fingerprint
            )
            {
                errors.Add($"{where}: stale source text or context");
            }
            if (
                !entry.Value.TryGetProperty("text", out var text)
                || text.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(text.GetString())
            )
            {
                errors.Add($"{where}: empty or invalid translation");
                continue;
            }
            var translated = text.GetString()!;
            if (!Loc.ValidFormat(source.Text, translated))
            {
                errors.Add($"{where}: placeholder mismatch or invalid braces");
            }
            if (source.Text.Count(ch => ch == '\n') != translated.Count(ch => ch == '\n'))
            {
                errors.Add($"{where}: paragraph breaks changed");
            }
        }
        errors.AddRange(expected.Keys.Except(seen).Select(key => $"{language.Tag}/{key}: missing translation"));
        return errors;
    }
}
