using LockscreenGif.Contracts.Services;
using LockscreenGif.Localization;
using LockscreenGif.Models;
using LockscreenGif.Services.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LockscreenGif.Views;

public sealed partial class ShellPage
{
    private readonly CancellationTokenSource _lockscreenFeedbackLifetime = new();
    private ContentDialog? _applyLockDialog;
    private Func<(string Title, string Message)>? _verificationText;

    public async Task CompleteLockscreenApplyAsync(LockscreenApplyResult apply, string sourcePath)
    {
        var token = _lockscreenFeedbackLifetime.Token;
        if (token.IsCancellationRequested)
        {
            return;
        }

        LockscreenVerificationStatus.IsOpen = false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = (XamlRoot.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap },
            DefaultButton = ContentDialogButton.Close,
        };
        _applyLockDialog = dialog;
        RefreshLockscreenFeedback(this, EventArgs.Empty);
        try
        {
            var choice = await dialog.ShowAsync();
            _applyLockDialog = null;
            token.ThrowIfCancellationRequested();
            if (choice == ContentDialogResult.Primary)
            {
                var diagnostics = App.GetService<DiagnosticsSessionService>();
                if (diagnostics.IsRunning)
                {
                    ShowLockscreenVerificationStatus(
                        () => (Loc.Get("Shell_CheckUnavailable"), Loc.Get("Shell_CheckConflict")),
                        InfoBarSeverity.Warning
                    );
                }
                else
                {
                    ShowLockscreenVerificationStatus(
                        () => (Loc.Get("Shell_CheckPreparing"), Loc.Get("Shell_CheckPermission")),
                        InfoBarSeverity.Informational
                    );
                    var verification = App.GetService<LockscreenVerificationService>();
                    void OnVerificationChanged(object? sender, EventArgs args) =>
                        DispatcherQueue.TryEnqueue(() =>
                        {
                            if (!token.IsCancellationRequested && verification.IsRunning)
                            {
                                var phase = verification.Status;
                                _verificationText = () => (VerificationPhase(phase), Loc.Get("Shell_CheckMonitoring"));
                                RefreshLockscreenFeedback(this, EventArgs.Empty);
                            }
                        });
                    verification.Changed += OnVerificationChanged;
                    LockscreenVerificationResult result;
                    try
                    {
                        result = await verification.VerifyAndLockAsync(apply, sourcePath);
                    }
                    finally
                    {
                        verification.Changed -= OnVerificationChanged;
                    }
                    token.ThrowIfCancellationRequested();
                    ShowLockscreenVerificationStatus(
                        () =>
                            (
                                result.ReadConfirmed ? Loc.Get("Shell_ReadConfirmed") : Loc.Get("Shell_ReadUnconfirmed"),
                                VerificationDetail(result.Outcome)
                            ),
                        result.ReadConfirmed ? InfoBarSeverity.Success : InfoBarSeverity.Warning
                    );
                }

                // Give the compact in-app result time to appear before the Windows notification.
                await Task.Delay(TimeSpan.FromSeconds(3), token);
                if (LockscreenVerificationStatus.Severity == InfoBarSeverity.Success)
                {
                    LockscreenVerificationStatus.IsOpen = false;
                }
            }

            token.ThrowIfCancellationRequested();
            App.GetService<IAppNotificationService>().Show(Loc.Toast("Shell_AppliedToast"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _applyLockDialog = null;
        }
    }

    private static string VerificationPhase(LockscreenCheckPhase phase) =>
        phase switch
        {
            LockscreenCheckPhase.WaitingForUnlock => Loc.Get("Shell_CheckUnlock"),
            LockscreenCheckPhase.Finishing => Loc.Get("Shell_CheckFinishing"),
            LockscreenCheckPhase.MonitoringEnded => Loc.Get("Shell_CheckMonitorEnded"),
            _ => Loc.Get("Shell_CheckPreparing"),
        };

    private static string VerificationDetail(LockscreenReadOutcome outcome) =>
        outcome switch
        {
            LockscreenReadOutcome.Observed => Loc.Get("Shell_ReadObserved"),
            LockscreenReadOutcome.TimedOut => Loc.Get("Shell_ReadTimeout"),
            LockscreenReadOutcome.IncompleteTrace => Loc.Get("Shell_ReadIncomplete"),
            LockscreenReadOutcome.NoReadObserved => Loc.Get("Shell_ReadNotObserved"),
            LockscreenReadOutcome.ApplyIncomplete => Loc.Get("Shell_ReadNotApplied"),
            LockscreenReadOutcome.MonitoringUnavailable => Loc.Get("Shell_ReadUnavailable"),
            LockscreenReadOutcome.Cancelled => Loc.Get("Shell_ReadCancelled"),
            LockscreenReadOutcome.LockFailed => Loc.Get("Shell_ReadLockFailed"),
            LockscreenReadOutcome.NoLockCycle => Loc.Get("Shell_ReadNoCycle"),
            _ => Loc.Get("Shell_ReadFailed"),
        };

    private void RefreshLockscreenFeedback(object? sender, EventArgs args)
    {
        if (_applyLockDialog is { Content: TextBlock body } dialog)
        {
            dialog.FlowDirection = Loc.Current.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            dialog.Title = Loc.Get("Shell_LockPrompt");
            body.Text = Loc.Get("Shell_LockPromptDetails");
            dialog.PrimaryButtonText = Loc.Get("Shell_LockNow");
            dialog.CloseButtonText = Loc.Get("Shell_LockLater");
        }
        if (_verificationText is not null)
        {
            (LockscreenVerificationStatus.Title, LockscreenVerificationStatus.Message) = _verificationText();
        }
    }

    private void ShowLockscreenVerificationStatus(Func<(string Title, string Message)> render, InfoBarSeverity severity)
    {
        _verificationText = render;
        RefreshLockscreenFeedback(this, EventArgs.Empty);
        LockscreenVerificationStatus.Severity = severity;
        LockscreenVerificationStatus.IsOpen = true;
    }

    public void StopLockscreenFeedback()
    {
        _lockscreenFeedbackLifetime.Cancel();
        _applyLockDialog?.Hide();
    }
}
