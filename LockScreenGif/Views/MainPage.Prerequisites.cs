using System.Diagnostics;
using LockscreenGif.Localization;
using LockscreenGif.Privileged;
using LockscreenGif.Services.Diagnostics;
using LockscreenGif.Services.Lockscreen;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LockscreenGif.Views;

public sealed partial class MainPage
{
    private bool _prerequisitesLoaded;
    private bool _refreshingPrerequisites;
    private bool _prerequisiteRefreshPending;
    private LockscreenPrerequisiteStatus? _prerequisites;
    private bool? _lastPrerequisitesSatisfied;
    private ContentDialog? _featureRebootDialog;

    private void StartLockscreenModePolling()
    {
        _prerequisitesLoaded = true;
        _lockscreenModeTimer ??= DispatcherQueue.CreateTimer();
        _lockscreenModeTimer.Interval = TimeSpan.FromSeconds(5);
        _lockscreenModeTimer.IsRepeating = true;
        _lockscreenModeTimer.Tick -= PrerequisitesTimer_Tick;
        _lockscreenModeTimer.Tick += PrerequisitesTimer_Tick;
        App.MainWindow.Activated -= PrerequisitesWindow_Activated;
        App.MainWindow.Activated += PrerequisitesWindow_Activated;
        var sessions = App.GetService<WindowsSessionMonitor>();
        sessions.Observed -= PrerequisitesSession_Observed;
        sessions.Observed += PrerequisitesSession_Observed;
        sessions.WindowActivated -= PrerequisitesNativeWindow_Activated;
        sessions.WindowActivated += PrerequisitesNativeWindow_Activated;
        _lockscreenModeTimer.Start();
        _ = RefreshPrerequisitesAsync();
    }

    private void StopLockscreenModePolling()
    {
        _prerequisitesLoaded = false;
        _prerequisiteRefreshPending = false;
        _featureRebootDialog?.Hide();
        _lockscreenModeTimer?.Stop();
        App.MainWindow.Activated -= PrerequisitesWindow_Activated;
        var sessions = App.GetService<WindowsSessionMonitor>();
        sessions.Observed -= PrerequisitesSession_Observed;
        sessions.WindowActivated -= PrerequisitesNativeWindow_Activated;
    }

    private void PrerequisitesTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) =>
        _ = RefreshPrerequisitesAsync();

    private void PrerequisitesWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            RequestPrerequisiteRefresh("WindowActivated");
        }
    }

    private void PrerequisitesSession_Observed(string observation)
    {
        if (observation == "SessionUnlock")
        {
            RequestPrerequisiteRefresh("SessionUnlock");
        }
    }

    private void PrerequisitesNativeWindow_Activated() => RequestPrerequisiteRefresh("WindowActivated");

    private void RequestPrerequisiteRefresh(string reason)
    {
        if (!_prerequisitesLoaded)
        {
            return;
        }
        Logger.Info($"Prerequisite refresh requested: {reason}.");
        _ = RefreshPrerequisitesAsync();
    }

    private async Task RefreshPrerequisitesAsync()
    {
        if (!_prerequisitesLoaded)
        {
            return;
        }
        if (_refreshingPrerequisites)
        {
            _prerequisiteRefreshPending = true;
            return;
        }
        _prerequisiteRefreshPending = false;
        _refreshingPrerequisites = true;
        try
        {
            var state = await Task.Run(() => LockscreenPrerequisites.Read(_lockscreenService.CacheDirectory));
            if (!_prerequisitesLoaded)
            {
                return;
            }
            _prerequisites = state;
            UpdatePrerequisiteExpansion(state.Satisfied);
            RefreshPrerequisiteText();
            PrerequisitesPanel.Style = (Style)Resources[state.Satisfied ? "PrerequisitesReadyStyle" : "PrerequisitesWarningStyle"];
            UpdatePrerequisiteButtons();
        }
        catch (Exception ex)
        {
            Logger.Error("Prerequisite inspection failed", ex);
            _prerequisites = null;
            if (!_prerequisitesLoaded)
            {
                return;
            }
            RefreshPrerequisiteText(failed: true);
            PrerequisitesPanel.Style = (Style)Resources["PrerequisitesWarningStyle"];
            UpdatePrerequisiteExpansion(false);
            DisableWindowsImageFeatureButton.IsEnabled = false;
        }
        finally
        {
            _refreshingPrerequisites = false;
            if (_prerequisitesLoaded)
            {
                RefreshFlowUi();
                if (_prerequisiteRefreshPending)
                {
                    _ = RefreshPrerequisitesAsync();
                }
            }
        }
    }

    private static string PrerequisiteDetail(PrerequisiteStatus status)
    {
        if (status.FeatureId is { } id)
        {
            return Loc.Get(status.DetailKey, Loc.Isolate(id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        // These describe two independent checks. Each is a fully translated message.
        return status.CacheKey is null
            ? Loc.Get(status.DetailKey)
            : string.Join(Environment.NewLine, Loc.Get(status.DetailKey), Loc.Get(status.CacheKey));
    }

    private void RefreshPrerequisiteText(bool failed = false)
    {
        if (_prerequisites is { } state)
        {
            PicturePrerequisiteDetail.Text = PrerequisiteDetail(state.PictureAndCache);
            FeaturePrerequisiteDetail.Text = PrerequisiteDetail(state.ImageFeature);
            SetPrerequisiteIcon(PicturePrerequisiteIcon, state.PictureAndCache.Satisfied);
            SetPrerequisiteIcon(FeaturePrerequisiteIcon, state.ImageFeature.Satisfied);
        }
        else if (failed || _lastPrerequisitesSatisfied is not null)
        {
            PicturePrerequisiteDetail.Text = Loc.Get("Main_PrerequisitesFailed");
            FeaturePrerequisiteDetail.Text = Loc.Get("Main_FeatureCheckFailed");
            SetPrerequisiteIcon(PicturePrerequisiteIcon, false);
            SetPrerequisiteIcon(FeaturePrerequisiteIcon, false);
        }
    }

    private void UpdatePrerequisiteExpansion(bool satisfied)
    {
        if (_lastPrerequisitesSatisfied == satisfied)
        {
            return;
        }
        _lastPrerequisitesSatisfied = satisfied;
        PrerequisitesExpander.IsExpanded = !satisfied;
    }

    private void SetPrerequisiteIcon(FontIcon icon, bool satisfied)
    {
        icon.Glyph = satisfied ? "\uE73E" : "\uE7BA";
        icon.Style = (Style)Resources[satisfied ? "PrerequisiteCompleteIconStyle" : "PrerequisiteWarningIconStyle"];
        AutomationProperties.SetName(icon, satisfied ? Loc.Get("Main_PrerequisiteReady") : Loc.Get("Main_PrerequisiteAttention"));
    }

    private void UpdatePrerequisiteButtons()
    {
        var busy =
            _actionPending
            || _lockscreenService.IsApplying
            || App.GetService<WindowsImageFeatureService>().IsBusy
            || App.GetService<DiagnosticsSessionService>().IsRunning
            || App.GetService<LockscreenVerificationService>().IsRunning;
        OpenLockscreenSettingsButton.IsEnabled = !busy;
        DisableWindowsImageFeatureButton.IsEnabled = !busy && _prerequisites?.ImageFeature.CanAct == true;
    }

    private async Task RunPrerequisiteActionAsync(string action, Func<Task> perform)
    {
        if (
            _actionPending
            || _lockscreenService.IsApplying
            || App.GetService<WindowsImageFeatureService>().IsBusy
            || App.GetService<DiagnosticsSessionService>().IsRunning
            || App.GetService<LockscreenVerificationService>().IsRunning
        )
        {
            DiagnosticsActionLog.Record(
                action,
                "Blocked",
                "Another apply, Windows feature action, diagnostic test, or lock-screen check is running."
            );
            ShowNotice("Main_SetupBusy", "Main_SetupWait");
            return;
        }
        await RunActionAsync(async () =>
        {
            DiagnosticsActionLog.Record(action, "Started");
            try
            {
                await perform();
            }
            catch (Exception ex)
            {
                DiagnosticsActionLog.Record(action, "Failed", $"{ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}");
                throw;
            }
        });
        await RefreshPrerequisitesAsync();
    }

    private async void OpenLockscreenSettings_Click(object sender, RoutedEventArgs args) =>
        await RunPrerequisiteActionAsync(
            "OpenLockscreenSettings",
            async () =>
            {
                var opened = await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:lockscreen"));
                DiagnosticsActionLog.Record(
                    "OpenLockscreenSettings",
                    opened ? "Succeeded" : "Failed",
                    "Requested Windows lock-screen settings."
                );
                if (!opened)
                {
                    ShowNotice("Main_SettingsFailed", "Main_SettingsManual");
                }
            }
        );

    private async void DisableWindowsImageFeature_Click(object sender, RoutedEventArgs args) =>
        await RunPrerequisiteActionAsync(
            "DisableWindowsImageFeature",
            async () =>
            {
                if (!LockscreenPrerequisites.Is25H2OrLater(Environment.OSVersion.Version))
                {
                    DiagnosticsActionLog.Record("DisableWindowsImageFeature", "NotRequired", "Windows is earlier than 25H2.");
                    return;
                }
                var result = await App.GetService<WindowsImageFeatureService>().SetEnabledAsync(false);
                DiagnosticsActionLog.Record("DisableWindowsImageFeature", result.Outcome, feature: result);
                ShowFeatureActionResult(result);
                if (result.Outcome is "Disabled" or "AlreadyDisabled" && !result.ChangeOutcomeUnknown)
                {
                    await OfferFeatureRebootAsync();
                }
            }
        );

    private void RefreshRebootDialog()
    {
        if (_featureRebootDialog is { Content: TextBlock body } dialog)
        {
            dialog.FlowDirection = FlowDirection;
            dialog.Title = Loc.Get("Main_RebootTitle");
            body.Text = Loc.Get("Main_RebootBody");
            dialog.PrimaryButtonText = Loc.Get("Main_RebootConfirm");
            dialog.CloseButtonText = Loc.Get("Main_RebootLater");
        }
    }

    private async Task OfferFeatureRebootAsync()
    {
        if (!_prerequisitesLoaded)
        {
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = (XamlRoot.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap },
            DefaultButton = ContentDialogButton.Close,
        };
        _featureRebootDialog = dialog;
        RefreshRebootDialog();
        ContentDialogResult choice;
        try
        {
            choice = await dialog.ShowAsync();
        }
        finally
        {
            _featureRebootDialog = null;
        }
        if (choice != ContentDialogResult.Primary || !_prerequisitesLoaded)
        {
            return;
        }

        DiagnosticsActionLog.Record("RestartWindows", "Requested");
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // A nonzero timeout implies forced app closure; keep the restart graceful.
            start.ArgumentList.Add("/r");
            start.ArgumentList.Add("/t");
            start.ArgumentList.Add("0");
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The Windows restart command could not start.");
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Windows declined the restart request (exit code {process.ExitCode}).");
            }
            DiagnosticsActionLog.Record("RestartWindows", "RequestAccepted");
        }
        catch (Exception ex)
        {
            var unknown = ex is TimeoutException;
            DiagnosticsActionLog.Record(
                "RestartWindows",
                unknown ? "Unobserved" : "Failed",
                $"{ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}"
            );
            Logger.Error("Windows restart request failed", ex);
            ShowNotice(
                unknown ? "Main_RebootUnknown" : "Main_RebootFailed",
                unknown ? "Main_RebootUnknownDetail" : "Main_RebootManual",
                InfoBarSeverity.Warning
            );
        }
    }

    private void ShowFeatureActionResult(WindowsImageFeatureResult result)
    {
        if (result.Outcome == "Cancelled" && !result.ChangeOutcomeUnknown)
        {
            ShowNotice("SettingsUI_FeatureSection", "Main_FeatureDisableCancelled", InfoBarSeverity.Informational);
            return;
        }
        var success = result.Outcome is "Disabled" or "AlreadyDisabled" && !result.ChangeOutcomeUnknown;
        ShowNotice(
            success ? "Main_FeatureDisabled" : "Main_FeatureNotConfigured",
            result.ChangeOutcomeUnknown ? "Main_FeatureUnconfirmed"
                : success ? "Main_FeatureVerify"
                : "Main_FeatureRetry",
            success ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
            result.FeatureId
        );
    }
}
