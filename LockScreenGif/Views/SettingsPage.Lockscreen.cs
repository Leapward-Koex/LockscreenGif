using LockscreenGif.Contracts.Services;
using LockscreenGif.Localization;
using LockscreenGif.Services.Analytics;
using LockscreenGif.Services.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LockscreenGif.Views;

public sealed partial class SettingsPage
{
    private bool _removalPending;

    private async void RemoveLockscreen_Click(object sender, RoutedEventArgs args)
    {
        if (_removalPending)
        {
            return;
        }

        if (_busy || App.GetService<LockscreenGif.Services.Lockscreen.WindowsImageFeatureService>().IsBusy)
        {
            ShowStatus(
                RemovalStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_RemoveFeatureBusy"), Loc.Get("Settings_RemoveFeatureWait"))
            );
            return;
        }

        var lockscreen = App.GetService<ILockscreenService>();
        if (App.GetService<DiagnosticsSessionService>().IsRunning)
        {
            ShowStatus(
                RemovalStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_RemoveTestBusy"), Loc.Get("Settings_RemoveTestWait"))
            );
            return;
        }
        if (App.GetService<LockscreenVerificationService>().IsRunning)
        {
            ShowStatus(
                RemovalStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_RemoveCheckBusy"), Loc.Get("Settings_RemoveCheckWait"))
            );
            return;
        }
        if (lockscreen.IsApplying)
        {
            ShowStatus(
                RemovalStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_RemoveApplyBusy"), Loc.Get("Settings_RemoveApplyWait"))
            );
            return;
        }

        _removalPending = true;
        _busy = true;
        UpdatePreferenceControls();
        EnableWindowsImageFeatureButton.IsEnabled = false;
        RemoveLockscreenButton.IsEnabled = false;
        RefreshRemovalText();
        RemovalStatus.IsOpen = false;
        try
        {
            var notifications = App.GetService<IAppNotificationService>();
            var result = await lockscreen.RemoveAppliedGif();
            if (result is null)
            {
                ShowStatus(
                    RemovalStatus,
                    InfoBarSeverity.Error,
                    () => (Loc.Get("Settings_RemoveFailed"), Loc.Get("Settings_RemoveFailedDetails"))
                );
                notifications.Show(Loc.Toast("Settings_RemoveFailed"));
            }
            else if (result.FailedDeletions != 0)
            {
                var removed = result.SuccessfulDeletions;
                var failed = result.FailedDeletions;
                ShowStatus(
                    RemovalStatus,
                    InfoBarSeverity.Warning,
                    () => (Loc.Get("Settings_RemovePartial"), Loc.Get("Settings_RemoveCounts", removed, failed))
                );
                notifications.Show(Loc.Toast("Settings_RemovePartialToast", removed, failed));
            }
            else
            {
                ShowStatus(
                    RemovalStatus,
                    InfoBarSeverity.Success,
                    () => (Loc.Get("Settings_RemoveSuccess"), Loc.Get("Settings_RemoveSuccessDetails"))
                );
                notifications.Show(Loc.Toast("Settings_RemoveSuccess"));
            }
        }
        catch (Exception ex)
        {
            _analytics?.CaptureException(ex, AnalyticsErrorContext.LockscreenRemoval);
            Logger.Error("Settings lockscreen removal failed", ex);
            ShowStatus(
                RemovalStatus,
                InfoBarSeverity.Error,
                () => (Loc.Get("Settings_RemoveFailed"), Loc.Get("Settings_RemoveFailedDetails"))
            );
        }
        finally
        {
            _removalPending = false;
            _busy = false;
            UpdatePreferenceControls();
            RefreshRemovalText();
            await RefreshFeatureAsync();
        }
    }

    private void RefreshRemovalText() =>
        RemoveLockscreenButton.Content = _removalPending ? Loc.Get("Settings_Removing") : Loc.Get("Settings_Remove");
}
