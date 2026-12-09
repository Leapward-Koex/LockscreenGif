using LockscreenGif.Privileged;

namespace LockscreenGif.Services.Lockscreen;

// Presentation resolves these complete messages on demand, including after a language change.
internal sealed record PrerequisiteStatus(bool Satisfied, bool CanAct, string DetailKey, string? CacheKey = null, uint? FeatureId = null);

internal sealed record LockscreenPrerequisiteStatus(PrerequisiteStatus PictureAndCache, PrerequisiteStatus ImageFeature)
{
    public bool Satisfied => PictureAndCache.Satisfied && ImageFeature.Satisfied;
}

/// <summary>Read-only prerequisite checks. An unreadable cache or unknown preference never counts as ready.</summary>
internal static class LockscreenPrerequisites
{
    public static LockscreenPrerequisiteStatus Read(string cacheDirectory)
    {
        var mode = LockscreenSettings.InferMode();
        int? folders = null;
        try
        {
            folders = CountCacheFolders(cacheDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // No access repair or elevation during a prerequisite read.
        }
        return Evaluate(mode, folders, Environment.OSVersion.Version, WindowsImageFeatureSettings.Current.Read());
    }

    internal static int CountCacheFolders(string cacheDirectory)
    {
        try
        {
            return Directory
                .EnumerateDirectories(cacheDirectory, "LockScreen*", SearchOption.TopDirectoryOnly)
                .Count(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0);
        }
        catch (DirectoryNotFoundException)
        {
            return 0;
        }
    }

    internal static bool Is25H2OrLater(Version version) => version >= new Version(10, 0, 26200);

    internal static LockscreenPrerequisiteStatus Evaluate(
        LockscreenService.LockScreenMode mode,
        int? folders,
        Version version,
        WindowsImageFeatureState feature
    )
    {
        var picture = mode == LockscreenService.LockScreenMode.PictureOrOther;
        var modeKey = mode switch
        {
            LockscreenService.LockScreenMode.PictureOrOther => "Main_PictureActive",
            LockscreenService.LockScreenMode.Slideshow => "Main_PictureSlideshow",
            LockscreenService.LockScreenMode.Spotlight => "Main_PictureSpotlight",
            _ => "Main_PictureUnknown",
        };
        var cacheKey = folders switch
        {
            > 0 => "Main_CacheReady",
            0 => "Main_CacheAbsent",
            _ => "Main_CacheUnknown",
        };
        return new(new(picture && folders > 0, true, modeKey, cacheKey), ImageFeature(version, feature));
    }

    internal static PrerequisiteStatus ImageFeature(Version version, WindowsImageFeatureState feature)
    {
        var id = feature.FeatureId;
        var custom = id != WindowsImageFeature.DefaultFeatureId;
        if (!Is25H2OrLater(version))
        {
            return new(true, false, "Main_FeatureNotRequired", FeatureId: id);
        }
        return WindowsImageFeature.Evaluate(feature).Outcome switch
        {
            "AlreadyDisabled" => new(true, false, custom ? "Main_FeatureCustomOff" : "Main_FeatureOff", FeatureId: id),
            "NeedsChange" when feature.RuntimeState == 1 => new(
                false,
                true,
                custom ? "Main_FeatureCustomPending" : "Main_FeaturePending",
                FeatureId: id
            ),
            "NeedsChange" => new(false, true, custom ? "Main_FeatureCustomOn" : "Main_FeatureOn", FeatureId: id),
            _ => new(false, false, "Main_FeatureUnknown", FeatureId: id),
        };
    }
}
