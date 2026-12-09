using System.Text.Json;
using System.Xml.Linq;
using LockscreenGif.Localization;
using static Localization.Tests.RuntimeChecks;

namespace Localization.Tests;

internal static class Fixtures
{
    internal static void Run()
    {
        static void InvalidEnglish(string xml, string expected)
        {
            try
            {
                CatalogChecks.ReadEnglish(XDocument.Parse(xml));
            }
            catch (InvalidDataException e) when (e.Message.Contains(expected, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            throw new InvalidOperationException($"Expected English fixture failure: {expected}");
        }
        const string message = "<data name='Test'><value>File {0}</value><comment>Picker label. {0} is a filename.</comment></data>";
        InvalidEnglish($"<root>{message}{message}</root>", "duplicate");
        InvalidEnglish($"<root>{message.Replace("<comment>Picker label. {0} is a filename.</comment>", "")}</root>", "comment");
        InvalidEnglish($"<root>{message.Replace("{0} is a filename.", "Ready.")}</root>", "describe");
        InvalidEnglish($"<root>{message.Replace("File {0}", "Wrong {0")}</root>", "invalid English format");
        var source = CatalogChecks.ReadEnglish(XDocument.Parse($"<root>{message}</root>"));
        var entry = source["Test"];
        var lang = AppLanguage.Find(Loc.Languages, "ar")!;
        string Errors(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return string.Join('\n', CatalogChecks.Validate(lang, source, doc));
        }
        var valid = JsonSerializer.Serialize(new { source = entry.Fingerprint, text = "ملف {0}" });
        Require(Errors("{\"Test\":" + valid + "}") == "", "Valid fixture rejected");
        foreach (
            var (json, expected) in new (string, string)[]
            {
                ("[]", "object"),
                ("{}", "missing translation"),
                ("{\"Test\":false}", "translation object"),
                ("{\"Test\":" + valid + ",\"Test\":" + valid + "}", "duplicate key"),
                ("{\"Old\":" + valid + "}", "obsolete"),
                ("{\"Test\":{\"source\":\"x\",\"text\":\"\",\"text\":\" \"}}", "duplicate field"),
                ("{\"Test\":{}}", "empty"),
                ("{\"Test\":" + valid.Replace(entry.Fingerprint, "old") + "}", "stale"),
                ("{\"Test\":{\"text\":\"{1}\"}}", "placeholder"),
                ("{\"Test\":{\"text\":\"{0} {0}\"}}", "placeholder"),
                ("{\"Test\":{\"text\":\"{0}\\nmore\"}}", "paragraph breaks"),
            }
        )
        {
            Require(Errors(json).Contains(expected), $"Fixture failed to detect {expected}: {json}");
        }
        var old = entry;
        source["Test"] = entry with { Comment = entry.Comment + " Read-only." };
        Require(Errors("{\"Test\":" + valid + "}").Contains("stale"), "Comment-only changes must flag stale translations");
        source["Test"] = old;
        source.Add("Files_One", new("{0} file", "Count {0}."));
        source.Add("Files_Other", new("{0} files", "Count {0}."));
        Require(
            Errors("{}").Contains("ar/Files_Two: missing") && Errors("{}").Contains("ar/Files_Many: missing"),
            "Missing Arabic forms must fail validation"
        );
        Require(
            Loc.ValidFormat("{0} for {1}", "{1} · {0}") && !Loc.ValidFormat("{0}", "{{0}}"),
            "Only reorderable numbered placeholders are supported"
        );

        HashSet<string> keys = ["Test"];
        string Xaml(string x) => string.Join('\n', SurfaceChecks.Xaml("example.xaml", x, keys));
        string Cs(string cs) => string.Join('\n', SurfaceChecks.CSharp("Widget.cs", cs, keys, true, true));
        Require(Xaml("""<Panel><Button Content="Open"/></Panel>""").Contains("Open"), "Literal button caption should fail");
        Require(
            Xaml("""<Button><TextBlock><Run>Untranslated</Run></TextBlock></Button>""").Contains("Untranslated"),
            "Inline text should fail"
        );
        Require(
            Xaml("""<Setter Property="AutomationProperties.Name" Value="Retry"/>""").Contains("Retry"),
            "Style setters should fail for unlocalized captions"
        );
        Require(
            Xaml(
                    """<TextBlock Text="{Binding Revision, Source={StaticResource Strings}, Converter={StaticResource Strings}, ConverterParameter=Typo}"/>"""
                )
                .Contains("unknown English"),
            "Missing XAML binding key should fail"
        );
        Require(
            Xaml("""<TextBlock Name="TechnicalId" Text="{Binding Title}"/>""") == "",
            "Bound view model properties and control IDs must not fail"
        );
        Require(
            Cs("""class C { void M(){ button.Content = ready ? Loc.Get("Test") : "Retry"; } }""").Contains("Retry"),
            "Nested fallback caption should fail"
        );
        Require(
            Cs("""class C { void M(){ picker.FileTypeChoices.Add("Archive", types); } }""").Contains("Archive"),
            "Native picker caption should fail"
        );
        Require(
            Cs("""class C { void M(){ AutomationProperties.SetName(icon, "Warning"); } }""").Contains("Warning"),
            "Accessibility caption should fail"
        );
        Require(Cs("""class C { void M(){ bar.Title = $"Problem {error}"; } }""").Contains("Problem"), "Interpolated literal should fail");
        Require(
            Cs("""class C { void M(){ var msg = "Wait"; bar.Title = msg; } }""").Contains("Wait"),
            "Caption stored in a local variable should fail"
        );
        Require(
            Cs("""class C { void M(){ ShowStatus(bar, severity, () => ("Retry", message)); } }""").Contains("Retry"),
            "Deferred status literals should fail"
        );
        Require(Cs("""class C { public string Detail => "Written"; }""").Contains("Written"), "Visible view-model property should fail");
        Require(
            Cs("""class C { void M(){ button.Content = Loc.Get("Missing"); } }""").Contains("unknown English"),
            "Bad C# key should fail"
        );
        Require(
            Cs(
                """class C { void M(){ title.Text = Loc.Get("Test", count.ToString("N0")); logger.Log("Invariant event"); box.Text = string.Empty; } }"""
            ) == "",
            "Internal logs, number formats and empty UI states must remain valid"
        );
    }
}
