using System.Text.Json;

namespace LockscreenGif.Localization;

internal sealed class LanguagePreference(string path)
{
    private enum Persistence
    {
        Unresolved,
        Saved,
        SaveFailed,
    }

    private Persistence _state;
    public bool IsSaved => _state == Persistence.Saved;
    public bool HasSaveError => _state == Persistence.SaveFailed;

    public AppLanguage Resolve(IReadOnlyList<AppLanguage> catalog, Func<IEnumerable<string>> preferred)
    {
        var english = AppLanguage.Find(catalog, "en-US")!;
        _state = Persistence.Unresolved;
        try
        {
            var tag = JsonSerializer.Deserialize<string>(File.ReadAllText(path));
            if (AppLanguage.Find(catalog, tag) is not { } saved)
            {
                return english;
            }
            _state = Persistence.Saved;
            return saved;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // First run, including upgrades from versions without a language preference.
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return english;
        }

        AppLanguage selected;
        try
        {
            selected = AppLanguage.Match(catalog, preferred());
        }
        catch (Exception)
        {
            // Windows language discovery is optional. Startup must also work on a damaged profile.
            selected = english;
        }
        Save(selected);
        return selected;
    }

    public void Save(AppLanguage language)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(language.Tag));
            File.Move(temporary, path, overwrite: true);
            _state = Persistence.Saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _state = Persistence.SaveFailed;
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // A leftover temporary file cannot supersede the last good preference.
            }
        }
    }
}
