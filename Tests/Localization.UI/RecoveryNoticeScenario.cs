using LockscreenGif.Localization;
using LockscreenGif.Privileged;
using Microsoft.UI.Xaml.Controls;

namespace LockscreenGif.Views;

internal static partial class LocalizationScenario
{
    private static async Task InspectRecoveryNotices(ShellPage shell, MainPage main)
    {
        var notice = (InfoBar)main.FindName("OperationStatus");
        try
        {
            main.ShowTestPlaybackFailure();
            await Settle(shell);
            Ensure(
                notice.IsOpen && notice.Severity == InfoBarSeverity.Warning && notice.Message == Loc.Get("Main_MediaAccess"),
                "Unreadable video should display permission-specific recovery"
            );
            Inspect(shell, "Playback permission warning");

            main.ShowTestFeatureCancellation();
            await Settle(shell);
            Ensure(
                notice.IsOpen
                    && notice.Severity == InfoBarSeverity.Informational
                    && notice.Message == Loc.Get("Main_FeatureDisableCancelled"),
                "Declining the feature permission request should display cancellation"
            );
            Inspect(shell, "Cancelled Windows feature request");
        }
        finally
        {
            notice.IsOpen = false;
        }
    }
}

public sealed partial class MainPage
{
    internal void ShowTestPlaybackFailure() => ShowPlaybackUnavailable(new UnauthorizedAccessException());

    internal void ShowTestFeatureCancellation() => ShowFeatureActionResult(new WindowsImageFeatureResult { Outcome = "Cancelled" });
}
