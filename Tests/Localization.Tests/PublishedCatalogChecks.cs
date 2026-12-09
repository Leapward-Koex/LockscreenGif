using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Localization.Tests;

internal static class PublishedCatalogChecks
{
    public static void Run(string assemblyPath, string stringsDirectory)
    {
        var assembly = Assembly.LoadFrom(Path.GetFullPath(assemblyPath));
        if (assembly.GetName().Name != "LockscreenGif")
        {
            throw new InvalidDataException($"Expected the published LockscreenGif assembly at {assemblyPath}.");
        }

        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Strings.languages.json"] = Path.Combine(stringsDirectory, "languages.json"),
            ["Strings.en-US.resw"] = Path.Combine(stringsDirectory, "en-us", "Resources.resw"),
        };
        using var languages = JsonDocument.Parse(File.ReadAllBytes(expected["Strings.languages.json"]));
        foreach (var language in languages.RootElement.EnumerateArray())
        {
            var tag = language.GetProperty("tag").GetString();
            if (tag != "en-US")
            {
                expected.Add($"Strings.{tag}.json", Path.Combine(stringsDirectory, "Translations", $"{tag}.json"));
            }
        }

        foreach (var (name, sourcePath) in expected)
        {
            using var embedded =
                assembly.GetManifestResourceStream(name)
                ?? throw new InvalidDataException($"Missing {name} from published {assemblyPath}.");
            using var source = File.OpenRead(sourcePath);
            if (!SHA256.HashData(embedded).AsSpan().SequenceEqual(SHA256.HashData(source)))
            {
                throw new InvalidDataException($"Published {name} differs from {sourcePath}.");
            }
        }
        Console.WriteLine($"Verified {expected.Count} embedded localization resources in {assembly.Location}.");
    }
}
