using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Localization.Tests;
using LockscreenGif.Localization;
using static Localization.Tests.RuntimeChecks;

try
{
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root is not null && !File.Exists(Path.Combine(root.FullName, "LockScreenGif", "Strings", "languages.json")))
    {
        root = root.Parent;
    }
    if (root is null)
    {
        throw new DirectoryNotFoundException("Run the localization checks from a repository checkout.");
    }
    var app = Path.Combine(root.FullName, "LockScreenGif");
    if (args is ["--published-app", var assemblyPath])
    {
        PublishedCatalogChecks.Run(assemblyPath, Path.Combine(app, "Strings"));
        return 0;
    }
    var resx = Path.Combine(app, "Strings", "en-us", "Resources.resw");
    var source = CatalogChecks.ReadEnglish(XDocument.Load(resx));
    var keys = source.Keys.ToHashSet(StringComparer.Ordinal);
    RuntimeChecks.Run();
    Fixtures.Run();
    Console.WriteLine("Passed preference, formatting, runtime fallback and deliberately broken resource/UI cases.");
    var errors = SurfaceChecks.Scan(app, keys).ToList();
    if (!args.Contains("--source-only"))
    {
        await LiveViewModelChecks.RunAsync();
        Console.WriteLine("Passed live diagnostic phase, cached findings and in-flight callback checks.");
        var assembly = typeof(Loc).Assembly;
        var embedded = assembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        var expectedResources = new HashSet<string>(StringComparer.Ordinal) { "Strings.en-US.resw", "Strings.languages.json" };
        var advertised = Loc.Languages.Select(lang => lang.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var launchTable = File.ReadLines(Path.Combine(root.FullName, "docs", "localization.md"))
            .SkipWhile(line => !line.StartsWith("| Language in the picker", StringComparison.Ordinal))
            .TakeWhile(line => line.StartsWith('|'));
        var documented = launchTable
            .SelectMany(line => Regex.Matches(line, @"`([A-Za-z-]+)`").Select(match => match.Groups[1].Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Require(advertised.SetEquals(documented), "Launch language tags in the specification must match the catalog");
        Require(
            advertised.Count == Loc.Languages.Count && Loc.Languages.Select(lang => lang.NativeName).Distinct().Count() == advertised.Count,
            "Duplicate language tag or picker name"
        );
        Require(
            Loc.Languages.All(lang =>
                !string.IsNullOrWhiteSpace(lang.NativeName) && lang.Script.Length == 4 && !string.IsNullOrWhiteSpace(lang.Plural)
            ),
            "Missing native name, script or plural rule"
        );
        using var glossary = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "Strings", "glossary.json")));
        var terms = glossary.RootElement.GetProperty("terms").GetArrayLength();
        var temp = Directory.CreateTempSubdirectory("LockscreenGifCatalogTests-");
        try
        {
            Loc.Initialize(Path.Combine(temp.FullName, "language.json"), () => []);
            foreach (var lang in Loc.Languages.Where(lang => lang.Tag != "en-US"))
            {
                var resource = "Strings." + lang.Tag + ".json";
                expectedResources.Add(resource);
                using var stream = assembly.GetManifestResourceStream(resource);
                if (stream is null)
                {
                    errors.Add($"{lang.Tag}: catalog missing from localization test assembly");
                    continue;
                }
                if (
                    !glossary.RootElement.TryGetProperty(lang.Tag, out var localizedTerms)
                    || localizedTerms.GetArrayLength() != terms
                    || localizedTerms.EnumerateArray().Any(term => string.IsNullOrWhiteSpace(term.GetString()))
                )
                {
                    errors.Add($"{lang.Tag}: glossary does not cover its source terms");
                }
                using var catalog = JsonDocument.Parse(stream);
                errors.AddRange(CatalogChecks.Validate(lang, source, catalog));
                if (catalog.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                Loc.Select(lang.Tag);
                // Exercise the published loader with a real translated caption and every applicable plural form.
                foreach (var count in new long[] { 0, 1, 2, 5, 11, 21, 100, 1_000_000 })
                {
                    var key = "Main_VideoOpening_" + lang.Form(count);
                    if (catalog.RootElement.TryGetProperty(key, out var entry) && entry.TryGetProperty("text", out var text))
                    {
                        var actual = Loc.Plural("Main_VideoOpening", count);
                        Require(
                            actual == text.GetString()!.Replace("{0}", count.ToString("N0")),
                            $"{lang.Tag}/{key}: embedded plural lookup differs from catalog"
                        );
                    }
                }
                if (catalog.RootElement.TryGetProperty("Settings_Remove", out var caption) && caption.TryGetProperty("text", out var label))
                {
                    Require(
                        Loc.Get("Settings_Remove") == label.GetString(),
                        $"{lang.Tag}: selected language not rendered from embedded content"
                    );
                }
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
        errors.AddRange(embedded.Except(expectedResources).Select(key => "Unexpected embedded catalog: " + key));
        errors.AddRange(expectedResources.Except(embedded).Select(key => "Missing embedded catalog: " + key));
    }
    if (errors.Count > 0)
    {
        Console.Error.WriteLine(string.Join(Environment.NewLine, errors));
        return 1;
    }
    Console.WriteLine(
        args.Contains("--source-only")
            ? "Passed source coverage checks."
            : $"Passed UI source and embedded resource checks for {Loc.Languages.Count} languages and {source.Count} English messages."
    );
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}
