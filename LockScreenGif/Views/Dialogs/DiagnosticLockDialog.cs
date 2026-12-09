using LockscreenGif.Localization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LockscreenGif.Views.Dialogs;

/// <summary>A visible, cancellable countdown. The caller performs the lock after the dialog closes.</summary>
internal sealed class DiagnosticLockDialog
{
    private readonly ContentDialog _dialog;
    private readonly DispatcherQueueTimer _timer;
    private int _seconds = 5;
    private bool _expired;
    private bool _cancelled;
    private bool _opened;

    public DiagnosticLockDialog(XamlRoot root, DispatcherQueue dispatcher)
    {
        _dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = (root.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default,
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap },
            DefaultButton = ContentDialogButton.Close,
        };
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.IsRepeating = true;
    }

    public async Task<bool> ShowAsync()
    {
        if (_cancelled)
        {
            return false;
        }

        UpdateLanguage(null, EventArgs.Empty);
        Loc.Changed += UpdateLanguage;
        _dialog.Opened += OnOpened;
        _dialog.Closing += OnClosing;
        _timer.Tick += OnTick;
        try
        {
            var result = await _dialog.ShowAsync();
            return !_cancelled && (_expired || result == ContentDialogResult.Primary);
        }
        finally
        {
            Loc.Changed -= UpdateLanguage;
            _timer.Stop();
            _opened = false;
            _timer.Tick -= OnTick;
            _dialog.Opened -= OnOpened;
            _dialog.Closing -= OnClosing;
        }
    }

    private void UpdateLanguage(object? sender, EventArgs args)
    {
        _dialog.FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _dialog.Title = Loc.Get("Diag_Countdown", _seconds);
        ((TextBlock)_dialog.Content).Text = Loc.Get("Diag_CountdownBody");
        _dialog.PrimaryButtonText = Loc.Get("Diag_CountdownLock");
        _dialog.CloseButtonText = Loc.Get("Diag_CountdownCancel");
    }

    public void Cancel()
    {
        _cancelled = true;
        _timer.Stop();
        if (_opened)
        {
            _dialog.Hide();
        }
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        _opened = true;
        if (_cancelled)
        {
            _dialog.Hide();
        }
        else
        {
            _timer.Start();
        }
    }

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        _timer.Stop();
        _opened = false;
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        if (_cancelled || !_opened)
        {
            return;
        }

        if (--_seconds > 0)
        {
            _dialog.Title = Loc.Get("Diag_Countdown", _seconds);
        }
        else
        {
            _timer.Stop();
            _expired = true;
            _dialog.Hide();
        }
    }
}
