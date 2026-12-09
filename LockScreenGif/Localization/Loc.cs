using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LockscreenGif.Localization;

public static class Loc
{
    private static Stream Resource(string name) =>
        typeof(Loc).Assembly.GetManifestResourceStream("Strings." + name)
        ?? throw new FileNotFoundException("Missing embedded language resource", name);

    private static readonly Dictionary<string, string> English = ReadEnglish();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public static IReadOnlyList<AppLanguage> Languages { get; } = ReadLanguages();
    public static AppLanguage Current { get; private set; } = AppLanguage.Find(Languages, "en-US")!;
    private static LanguagePreference? _preference;
    private static Dictionary<string, string> _strings = English;

    public static bool IsRtl => Current.IsRightToLeft;
    public static bool HasSaveError => _preference?.HasSaveError == true;
    internal static bool IsPreferenceSaved => _preference?.IsSaved == true;
    public static event EventHandler? Changed;

    private static IReadOnlyList<AppLanguage> ReadLanguages()
    {
        using var stream = Resource("languages.json");
        return JsonSerializer.Deserialize<AppLanguage[]>(stream, JsonOptions)!;
    }

    private static Dictionary<string, string> ReadEnglish()
    {
        using var stream = Resource("en-US.resw");
        return XDocument
            .Load(stream)
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => element.Element("value")!.Value);
    }

    internal static void Initialize(string path, Func<IEnumerable<string>> preferred)
    {
        _preference = new LanguagePreference(path);
        Apply(_preference.Resolve(Languages, preferred), Resource);
    }

    // Called on the UI thread. A failed write still applies the new language for the current session.
    public static void Select(string tag)
    {
        if (AppLanguage.Find(Languages, tag) is not { } language)
        {
            return;
        }
        _preference?.Save(language);
        Apply(language, Resource);
    }

    internal static void Apply(AppLanguage language, Func<string, Stream> openResource)
    {
        var strings = English;
        if (language.Tag != "en-US")
        {
            try
            {
                using var stream = openResource(language.Tag + ".json");
                strings = ReadTranslations(stream);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // Missing entries use English wording and the English plural form for the count.
                strings = [];
            }
        }
        Current = language;
        _strings = strings;
        Changed?.Invoke(null, EventArgs.Empty);
    }

#if LOCALIZATION_UI_TESTS
    internal static void PseudoLocalize()
    {
        Current = Languages[0];
        _strings = English.ToDictionary(
            pair => pair.Key,
            pair => "⟦" + Regex.Replace(pair.Value, @"[A-Za-z]+", match => match.Value + new string('š', (match.Length + 1) / 3)) + "⟧"
        );
        Changed?.Invoke(null, EventArgs.Empty);
    }
#endif

    internal static Dictionary<string, string> ReadTranslations(Stream stream)
    {
        using var doc = JsonDocument.Parse(stream);
        var result = new Dictionary<string, string>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return result;
        }
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            if (
                entry.Value.ValueKind != JsonValueKind.Object
                || !entry.Value.TryGetProperty("text", out var value)
                || value.ValueKind != JsonValueKind.String
            )
            {
                continue;
            }
            var text = value.GetString();
            var key = entry.Name;
            var source = English.GetValueOrDefault(key) ?? English.GetValueOrDefault(Regex.Replace(key, "_(Zero|Two|Few|Many)$", "_Other"));
            if (source != null && !string.IsNullOrWhiteSpace(text) && ValidFormat(source, text))
            {
                result[key] = text;
            }
        }
        return result;
    }

    private static readonly Regex Placeholder = new(@"\{[0-9]+\}", RegexOptions.CultureInvariant);

    internal static bool ValidFormat(string source, string text) =>
        !Placeholder.Replace(text, "").AsSpan().ContainsAny('{', '}')
        && Placeholder.Matches(source).Select(m => m.Value).Order().SequenceEqual(Placeholder.Matches(text).Select(m => m.Value).Order());

    public static string Get(string key, params object?[] args) => Render(_strings, key, key, args);

    internal static string Render(IReadOnlyDictionary<string, string> catalog, string key, string fallbackKey, object?[] args)
    {
        var english = English.GetValueOrDefault(fallbackKey);
        var pattern = catalog.GetValueOrDefault(key) ?? english;
        if (pattern != null)
        {
            try
            {
                return string.Format(CultureInfo.CurrentCulture, pattern, args);
            }
            catch (FormatException)
            {
                // A bad call site cannot be fixed by exposing an unformatted resource to the user.
            }
        }
        return English["AppDisplayName"];
    }

    public static string Plural(string key, long count, params object?[] args) =>
        Render(_strings, key + "_" + Current.Form(count), key + (count == 1 ? "_One" : "_Other"), [count.ToString("N0"), .. args]);

    // A filename can itself contain right-to-left text in an otherwise left-to-right UI.
    public static string Isolate(string value) => IsRtl || !System.Text.Ascii.IsValid(value) ? "\u2068" + value + "\u2069" : value;

    public static string Toast(string key, params object?[] args) =>
        new XElement(
            "toast",
            new XElement(
                "visual",
                new XElement(
                    "binding",
                    new XAttribute("template", "ToastGeneric"),
                    new XElement("text", Get(key, args)),
                    new XElement(
                        "image",
                        new XAttribute("placement", "appLogoOverride"),
                        new XAttribute("hint-crop", "circle"),
                        new XAttribute("src", Path.Combine(AppContext.BaseDirectory, "Assets", "WindowIcon.ico"))
                    )
                )
            )
        ).ToString(SaveOptions.DisableFormatting);
}
