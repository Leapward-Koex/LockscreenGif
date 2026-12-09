using System.Globalization;
using LockscreenGif.Contracts.Services;
using LockscreenGif.Localization;
using LockscreenGif.Privileged;
using LockscreenGif.Services.Diagnostics;
using LockscreenGif.Services.Lockscreen;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LockscreenGif.Views;

public sealed partial class SettingsPage
{
    private bool _busy;
    private bool _loaded;
    private bool _refreshing;
    private ContentDialog? _featureIdDialog;
    private uint _pendingFeatureId;
    private WindowsImageFeatureState? _featureState;
    private bool _featureReadFailed;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _refreshTimer;

    private void InitializeWindowsImageFeatureSettings()
    {
        Loaded += (_, _) =>
        {
            _loaded = true;
            FeatureIdInput.Text = WindowsImageFeatureSettings.Current.FeatureId.ToString(CultureInfo.InvariantCulture);
            RefreshFeatureText();
            UpdatePreferenceControls();
            _refreshTimer ??= DispatcherQueue.CreateTimer();
            _refreshTimer.Interval = TimeSpan.FromSeconds(5);
            _refreshTimer.Tick -= RefreshTimer_Tick;
            _refreshTimer.Tick += RefreshTimer_Tick;
            App.MainWindow.Activated -= Window_Activated;
            App.MainWindow.Activated += Window_Activated;
            _refreshTimer.Start();
            _ = RefreshFeatureAsync();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            _featureIdDialog?.Hide();
            _refreshTimer?.Stop();
            App.MainWindow.Activated -= Window_Activated;
        };
    }

    private void RefreshTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => _ = RefreshFeatureAsync();

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            _ = RefreshFeatureAsync();
        }
    }

    private async Task RefreshFeatureAsync()
    {
        if (!_loaded || _refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            WindowsImageFeatureState state;
            do
            {
                state = await Task.Run(WindowsImageFeatureSettings.Current.Read);
            } while (_loaded && state.FeatureId != WindowsImageFeatureSettings.Current.FeatureId);
            if (!_loaded)
            {
                return;
            }
            _featureState = state;
            _featureReadFailed = false;
            RefreshFeatureText();
            EnableWindowsImageFeatureButton.IsEnabled =
                !IsOperationBusy && WindowsImageFeature.Evaluate(state, enabled: true).Outcome == "NeedsChange";
            UpdatePreferenceControls();
        }
        catch (Exception ex)
        {
            Logger.Error("Windows feature settings inspection failed", ex);
            if (_loaded)
            {
                _featureState = null;
                _featureReadFailed = true;
                RefreshFeatureText();
                EnableWindowsImageFeatureButton.IsEnabled = false;
                UpdatePreferenceControls();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static string FormatFeatureId(uint id) => Loc.Isolate(id.ToString(CultureInfo.InvariantCulture));

    private void RefreshFeatureText()
    {
        DefaultFeatureIdText.Text = Loc.Get("Settings_FeatureDefault", FormatFeatureId(WindowsImageFeature.DefaultFeatureId));
        FeatureStateText.Text = _featureState switch
        {
            null when _featureReadFailed => Loc.Get("Settings_FeatureReadFailed"),
            null => Loc.Get("Settings_FeatureReading"),
            { QueryStatus: 0, QueryError: null, RuntimeState: 2 } state => Loc.Get(
                "Settings_FeatureEnabled",
                FormatFeatureId(state.FeatureId)
            ),
            { QueryStatus: 0, QueryError: null, RuntimeState: 1 } state => Loc.Get(
                "Settings_FeatureDisabled",
                FormatFeatureId(state.FeatureId)
            ),
            var state => Loc.Get("Settings_FeatureUnreadable", FormatFeatureId(state.FeatureId)),
        };
        if (_featureIdDialog is { Content: TextBlock body } dialog)
        {
            dialog.FlowDirection = Loc.Current.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            dialog.Title = Loc.Get("Settings_FeatureIdConfirm");
            body.Text = Loc.Get("Settings_FeatureIdRisk", FormatFeatureId(_pendingFeatureId));
            dialog.PrimaryButtonText = Loc.Get("Settings_FeatureIdConfirmSave");
            dialog.CloseButtonText = Loc.Get("Settings_FeatureIdCancel");
        }
    }

    private bool IsOperationBusy =>
        _busy
        || App.GetService<WindowsImageFeatureService>().IsBusy
        || App.GetService<ILockscreenService>().IsApplying
        || App.GetService<LockscreenVerificationService>().IsRunning
        || App.GetService<DiagnosticsSessionService>().IsRunning;

    private void UpdatePreferenceControls()
    {
        var available = !IsOperationBusy;
        FeatureIdInput.IsEnabled = available;
        SaveFeatureIdButton.IsEnabled = available;
        ResetFeatureIdButton.IsEnabled = available;
        WindowsApiToggle.IsEnabled = available;
        RemoveLockscreenButton.IsEnabled = available;
    }

    private async void SaveFeatureId_Click(object sender, RoutedEventArgs args) => await SaveFeatureIdAsync(reset: false);

    private async void ResetFeatureId_Click(object sender, RoutedEventArgs args) => await SaveFeatureIdAsync(reset: true);

    private async Task SaveFeatureIdAsync(bool reset)
    {
        var action = reset ? "ResetWindowsImageFeatureId" : "ChangeWindowsImageFeatureId";
        if (IsOperationBusy)
        {
            DiagnosticsActionLog.Record(action, "Blocked", "Another apply, Windows feature action, or diagnostic test is running.");
            ShowStatus(
                FeatureIdStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_FeatureWait"), Loc.Get("Settings_FeatureIdWait"))
            );
            return;
        }
        var featureId = WindowsImageFeature.DefaultFeatureId;
        if (!reset && !WindowsImageFeatureSettings.TryParseFeatureId(FeatureIdInput.Text, out featureId))
        {
            DiagnosticsActionLog.Record(action, "InvalidInput", "The feature ID must be a positive 32-bit decimal number.");
            ShowStatus(
                FeatureIdStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_FeatureIdInvalid"), Loc.Get("Settings_FeatureIdRange"))
            );
            return;
        }
        var settings = WindowsImageFeatureSettings.Current;
        var previous = settings.FeatureId;
        _busy = true;
        EnableWindowsImageFeatureButton.IsEnabled = false;
        UpdatePreferenceControls();
        DiagnosticsActionLog.Record(action, "Started", $"PreviousFeatureId={previous}; FeatureId={featureId}.");
        try
        {
            if (!reset && !await ConfirmFeatureIdChangeAsync(featureId))
            {
                DiagnosticsActionLog.Record(
                    action,
                    "Cancelled",
                    $"PreviousFeatureId={previous}; RequestedFeatureId={featureId}; WindowsFeaturesChanged=False."
                );
                return;
            }
            if (reset)
            {
                settings.Reset();
            }
            else
            {
                settings.Save(featureId);
            }
            FeatureIdInput.Text = settings.FeatureId.ToString(CultureInfo.InvariantCulture);
            FeatureActionStatus.IsOpen = false;
            DiagnosticsActionLog.Record(
                action,
                "Succeeded",
                $"PreviousFeatureId={previous}; FeatureId={settings.FeatureId}; WindowsFeaturesChanged=False."
            );
            var savedId = settings.FeatureId;
            ShowStatus(
                FeatureIdStatus,
                InfoBarSeverity.Success,
                () =>
                    (
                        reset ? Loc.Get("Settings_FeatureIdReset") : Loc.Get("Settings_FeatureIdSaved"),
                        Loc.Get("Settings_FeatureIdSelected", FormatFeatureId(savedId))
                    )
            );
        }
        catch (Exception ex)
        {
            DiagnosticsActionLog.Record(
                action,
                "Failed",
                $"PreviousFeatureId={previous}; RequestedFeatureId={featureId}; {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}"
            );
            var retainedId = settings.FeatureId;
            ShowStatus(
                FeatureIdStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_FeatureIdSaveFailed"), Loc.Get("Settings_FeatureIdUnchanged", FormatFeatureId(retainedId)))
            );
        }
        finally
        {
            _busy = false;
            UpdatePreferenceControls();
            await RefreshFeatureAsync();
        }
    }

    private async Task<bool> ConfirmFeatureIdChangeAsync(uint featureId)
    {
        if (!_loaded)
        {
            return false;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = (XamlRoot.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap },
            DefaultButton = ContentDialogButton.Close,
        };
        _pendingFeatureId = featureId;
        _featureIdDialog = dialog;
        RefreshFeatureText();
        try
        {
            var choice = await dialog.ShowAsync();
            return _loaded && choice == ContentDialogResult.Primary;
        }
        finally
        {
            _featureIdDialog = null;
        }
    }

    private async void EnableWindowsImageFeature_Click(object sender, RoutedEventArgs args)
    {
        const string action = "EnableWindowsImageFeature";
        var service = App.GetService<WindowsImageFeatureService>();
        if (IsOperationBusy)
        {
            DiagnosticsActionLog.Record(action, "Blocked", "Another apply, Windows feature action, or diagnostic test is running.");
            ShowStatus(
                FeatureActionStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_FeatureWait"), Loc.Get("Settings_FeatureActionWait"))
            );
            return;
        }
        _busy = true;
        EnableWindowsImageFeatureButton.IsEnabled = false;
        UpdatePreferenceControls();
        FeatureActionStatus.IsOpen = false;
        DiagnosticsActionLog.Record(action, "Started");
        var requestedId = WindowsImageFeatureSettings.Current.FeatureId;
        try
        {
            var result = await service.SetEnabledAsync(true);
            DiagnosticsActionLog.Record(action, result.Outcome, feature: result);
            var success = result.Outcome is "Enabled" or "AlreadyEnabled";
            var id = result.FeatureId;
            var unknown = result.ChangeOutcomeUnknown;
            var cancelled = result.Outcome == "Cancelled";
            ShowStatus(
                FeatureActionStatus,
                InfoBarSeverity.Warning,
                () =>
                {
                    if (unknown)
                    {
                        return (Loc.Get("Settings_FeatureUnconfirmed", FormatFeatureId(id)), Loc.Get("Settings_FeatureActionUnknown"));
                    }
                    if (success)
                    {
                        return (
                            Loc.Get("Settings_FeatureOn", FormatFeatureId(id)),
                            id == WindowsImageFeature.DefaultFeatureId
                                ? Loc.Get("Settings_FeatureDefaultOn")
                                : Loc.Get("Settings_FeatureCustomOn")
                        );
                    }
                    return (
                        Loc.Get("Settings_FeatureNotEnabled", FormatFeatureId(id)),
                        cancelled ? Loc.Get("Settings_FeatureActionCancelled") : Loc.Get("Settings_FeatureActionFailed")
                    );
                }
            );
        }
        catch (Exception ex)
        {
            DiagnosticsActionLog.Record(action, "Failed", $"{ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}");
            ShowStatus(
                FeatureActionStatus,
                InfoBarSeverity.Warning,
                () => (Loc.Get("Settings_FeatureNotEnabled", FormatFeatureId(requestedId)), Loc.Get("Settings_FeatureActionFailed"))
            );
        }
        finally
        {
            _busy = false;
            UpdatePreferenceControls();
            await RefreshFeatureAsync();
        }
    }
}
