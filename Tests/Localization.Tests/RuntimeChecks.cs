using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using LockscreenGif.Localization;

namespace Localization.Tests;

internal static class RuntimeChecks
{
    internal static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    internal static void Run()
    {
        var languages = Loc.Languages;
        foreach (
            var (expected, preferences) in new (string, string[])[]
            {
                ("en-US", []),
                ("en-US", ["fi-FI", "zz-ZZ"]),
                ("en-US", ["en-NZ", "sv-SE"]),
                ("fr-FR", ["fi-FI", "fr-CA", "de-DE"]),
                ("sv-SE", ["sv-FI", "en-US"]),
                ("zh-Hant", ["zh-HK"]),
                ("zh-Hant", ["zh-MO"]),
                ("zh-Hant", ["ZH-tw"]),
                ("zh-Hans", ["zh"]),
                ("zh-Hans", ["zh-SG"]),
                ("zh-Hans", ["zh-Hans-TW"]),
                ("zh-Hant", ["zh-Hant-CN"]),
                ("de-DE", ["zh-Latn-HK", "de-DE"]),
                ("ja-JP", ["de-foo", "fr--CA", "ja-jp"]),
                ("fr-FR", ["fr-CA-u-ca-gregory"]),
                ("fr-FR", ["fr-Latn-CA-x-personal"]),
                ("ja-JP", ["de-DE-u", "de-DE-u-kn-u-nu", "ja-JP"]),
                ("tr-TR", ["tr-TR-x-a"]),
                ("uk-UA", ["ru-Latn-RU", "uk-Cyrl"]),
            }
        )
        {
            var actual = AppLanguage.Match(languages, preferences).Tag;
            Require(
                actual == expected,
                $"Windows preferences [{string.Join(", ", preferences)}] resolved to {actual}, expected {expected}"
            );
        }

        foreach (
            var (tag, count, form) in new (string, long, string)[]
            {
                ("en-US", 0, "Other"),
                ("en-US", 1, "One"),
                ("ja-JP", 1, "Other"),
                ("id-ID", 20, "Other"),
                ("ar", 0, "Zero"),
                ("ar", 1, "One"),
                ("ar", 2, "Two"),
                ("ar", 3, "Few"),
                ("ar", 11, "Many"),
                ("ar", 100, "Other"),
                ("ar", 103, "Few"),
                ("ru-RU", 1, "One"),
                ("ru-RU", 2, "Few"),
                ("ru-RU", 5, "Many"),
                ("ru-RU", 11, "Many"),
                ("ru-RU", 21, "One"),
                ("uk-UA", 22, "Few"),
                ("pl-PL", 1, "One"),
                ("pl-PL", 21, "Many"),
                ("pl-PL", 22, "Few"),
                ("pl-PL", 112, "Many"),
                ("cs-CZ", 3, "Few"),
                ("cs-CZ", 12, "Other"),
                ("fr-FR", 0, "One"),
                ("pt-BR", 1_000_000, "Many"),
                ("it-IT", 0, "Other"),
                ("es-ES", 2_000_000, "Many"),
            }
        )
        {
            Require(AppLanguage.Find(languages, tag)?.Form(count) == form, $"Incorrect {tag} cardinal form for {count}");
        }

        PreferenceAndSwitching();
        FallbackAndFormatting();
    }

    private static void PreferenceAndSwitching()
    {
        var temp = Directory.CreateTempSubdirectory("LockscreenGifLocalizationTests-");
        var path = Path.Combine(temp.FullName, "language.json");
        var changes = 0;
        EventHandler changed = (_, _) => changes++;
        var region = CultureInfo.CurrentCulture;
        Loc.Changed += changed;
        try
        {
            var detections = 0;
            Loc.Initialize(
                path,
                () =>
                {
                    detections++;
                    return ["de-AT"];
                }
            );
            Require(
                Loc.Current.Tag == "de-DE" && Loc.IsPreferenceSaved && detections == 1 && File.ReadAllText(path) == "\"de-DE\"",
                "First launch must resolve and persist the Windows language"
            );
            Loc.Initialize(
                path,
                () =>
                {
                    detections++;
                    return ["sv-SE"];
                }
            );
            Require(Loc.Current.Tag == "de-DE" && detections == 1, "Restart must ignore changes to Windows languages");
            Loc.Select("ar");
            Require(
                Loc.Current.Tag == "ar" && Loc.IsRtl && Loc.Isolate("a.gif") == "\u2068a.gif\u2069",
                "Arabic must activate immediately and isolate technical values"
            );
            Loc.Select("ja-JP");
            Require(
                !Loc.IsRtl
                    && Loc.Isolate("a.gif") == "a.gif"
                    && Loc.Isolate("مثال.gif") == "\u2068مثال.gif\u2069"
                    && File.ReadAllText(path) == "\"ja-JP\"",
                "Rapid switches must persist the last selection and restore LTR"
            );
            Require(
                changes == 4 && CultureInfo.CurrentCulture.Equals(region),
                "Language refresh should fire once and preserve regional formats"
            );
            Loc.Select("not-supported");
            Require(changes == 4 && Loc.Current.Tag == "ja-JP", "Unexpected picker values must have no effect");

            // Hold the last successful file open for reading while Windows rejects replacement.
            if (OperatingSystem.IsWindows())
            {
                using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Loc.Select("tr-TR");
                    Require(
                        Loc.Current.Tag == "tr-TR" && Loc.HasSaveError && !Loc.IsPreferenceSaved && File.ReadAllText(path) == "\"ja-JP\"",
                        "Write failure must preserve last good save and keep the session selection"
                    );
                }
                Loc.Select("tr-TR");
                Require(!Loc.HasSaveError && File.ReadAllText(path) == "\"tr-TR\"", "Reselecting the active language must retry the write");
                using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Loc.Initialize(
                        path,
                        () =>
                        {
                            detections++;
                            return ["sv-SE"];
                        }
                    );
                    Require(
                        Loc.Current.Tag == "en-US" && !Loc.IsPreferenceSaved && !Loc.HasSaveError && detections == 1,
                        "Unreadable existing preference must fall back without detection"
                    );
                }
                Require(File.ReadAllText(path) == "\"tr-TR\"", "Failed read must not replace previous content");
                Loc.Select("en-US");
                Loc.Initialize(path, () => ["tr-TR"]);
                Require(
                    Loc.Current.Tag == "en-US" && Loc.IsPreferenceSaved,
                    "Explicit fallback choice must survive restart after read recovery"
                );
            }
            foreach (var content in new[] { "invalid json", "\"fi-FI\"", "{}", "null", "\"\"" })
            {
                File.WriteAllText(path, content);
                Loc.Initialize(
                    path,
                    () =>
                    {
                        detections++;
                        return ["sv-SE"];
                    }
                );
                Require(
                    Loc.Current.Tag == "en-US"
                        && !Loc.IsPreferenceSaved
                        && !Loc.HasSaveError
                        && detections == 1
                        && File.ReadAllText(path) == content,
                    "Invalid existing preference must be preserved until explicit selection"
                );
                Loc.Select("en-US");
                Require(
                    Loc.IsPreferenceSaved && File.ReadAllText(path) == "\"en-US\"",
                    "Explicit English selection must replace the invalid preference"
                );
            }
            File.Delete(path);
            Loc.Initialize(path, () => throw new IOException("Simulated unavailable Windows profile"));
            Require(Loc.Current.Tag == "en-US" && File.ReadAllText(path) == "\"en-US\"", "Detection errors must save English fallback");
            File.Delete(path);
            Directory.CreateDirectory(path);
            Loc.Select("fr-FR");
            Require(
                Loc.Current.Tag == "fr-FR" && Loc.HasSaveError && !temp.EnumerateFiles("*.tmp").Any(),
                "Unwritable destination must preserve selection and clean temporary files"
            );
            Directory.Delete(path);
            Loc.Select("fr-FR");
            Require(!Loc.HasSaveError && File.ReadAllText(path) == "\"fr-FR\"", "Retry must clear the save warning");
            Loc.Select("en-US");
        }
        finally
        {
            Loc.Changed -= changed;
            temp.Delete(recursive: true);
        }
    }

    private static void FallbackAndFormatting()
    {
        const string key = "Main_CurrentSelection";
        const string file = "Lake <&> 海.gif";
        var expected = Loc.Get(key, file);
        Require(expected.Contains(file) && !expected.Contains("{0}"), "English source must interpolate the actual file");
        foreach (
            var json in new[]
            {
                "{}",
                "[]",
                """{"Main_CurrentSelection":null}""",
                """{"Main_CurrentSelection":{"text":"  "}}""",
                """{"Main_CurrentSelection":{"text":0}}""",
                """{"Main_CurrentSelection":{"text":"Missing argument"}}""",
                """{"Main_CurrentSelection":{"text":"{1}"}}""",
                """{"Main_CurrentSelection":{"text":"{0} {"}}""",
            }
        )
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            var catalog = Loc.ReadTranslations(stream);
            Require(
                Loc.Render(catalog, key, key, [file]) == expected,
                "Missing or malformed translated entry must fall back to English with identical arguments: " + json
            );
        }
        using var mixed = new MemoryStream(
            Encoding.UTF8.GetBytes("""{"Main_CurrentSelection":{"text":"{9}"},"Diag_StatusTitle":{"text":"{1} TEST {0}"}}""")
        );
        var loaded = Loc.ReadTranslations(mixed);
        Require(
            Loc.Render(loaded, "Diag_StatusTitle", "Diag_StatusTitle", ["Ready", file]) == file + " TEST Ready",
            "One malformed entry must not discard a valid translation; reordered placeholders must work"
        );
        Require(
            Loc.Render(loaded, "Main_VideoOpening_Few", "Main_VideoOpening_Other", [3]) == Loc.Get("Main_VideoOpening_Other", 3),
            "Missing target plural variant must recover using formatted English"
        );
        Require(
            Loc.Get("NONEXISTENT") == Loc.Get("AppDisplayName") && Loc.Get(key) == Loc.Get("AppDisplayName"),
            "Unknown keys and invalid call sites must not leak keys or placeholders"
        );
        var toast = XDocument.Parse(Loc.Toast(key, file));
        Require(
            toast.Descendants("text").Single().Value == expected,
            "Toast must escape user filenames without changing the displayed message"
        );
        Loc.Apply(AppLanguage.Find(Loc.Languages, "ru-RU")!, _ => throw new FileNotFoundException());
        Require(
            Loc.Current.Tag == "ru-RU" && Loc.Plural("Main_VideoOpening", 21) == "Read 21 frames. Opening preview…",
            "A missing Russian catalog must fall back to the English plural for 21 frames"
        );
        Loc.Apply(AppLanguage.Find(Loc.Languages, "ja-JP")!, _ => new MemoryStream("{"u8.ToArray()));
        Require(
            Loc.Current.Tag == "ja-JP" && Loc.Plural("Main_VideoOpening", 1) == "Read 1 frame. Opening preview…",
            "An unreadable Japanese catalog must fall back to the English singular for one frame"
        );
    }
}
