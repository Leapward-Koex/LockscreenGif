using LockscreenGif.Localization;
using LockscreenGif.Services.Analytics;
using LockscreenGif.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LockscreenGif.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; } = App.GetService<SettingsViewModel>();
    private AnalyticsService? _analytics;
    private bool _updatingToggle;
    private bool _updatingLanguage;
    private bool _languageConfirmationQueued;
    private readonly Dictionary<InfoBar, Func<(string Title, string Message)>> _statusMessages = [];

    public SettingsPage()
    {
        InitializeComponent();
        _analytics = App.GetService<AnalyticsService>();
        var confirmKey = new KeyEventHandler(LanguagePicker_ConfirmKey);
        LanguagePicker.AddHandler(PreviewKeyDownEvent, confirmKey, true);
        foreach (var language in Loc.Languages)
        {
            var item = new ComboBoxItem { Content = language.NativeName };
            item.AddHandler(PreviewKeyDownEvent, confirmKey, true);
            item.AddHandler(TappedEvent, new TappedEventHandler((_, _) => ConfirmCurrentLanguage(language.Tag)), true);
            LanguagePicker.Items.Add(item);
        }
        Loaded += (_, _) =>
        {
            Loc.Changed += LanguageChanged;
            LanguageChanged(this, EventArgs.Empty);
        };
        Unloaded += (_, _) => Loc.Changed -= LanguageChanged;
        RefreshLanguagePicker();
        RefreshPreference();
        InitializeWindowsImageFeatureSettings();
        InitializeHardwareDecodingSettings();
    }

    private void LanguagePicker_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!IsLoaded || _updatingLanguage || LanguagePicker.SelectedIndex < 0)
        {
            return;
        }
        var selected = Loc.Languages[LanguagePicker.SelectedIndex].Tag;
        if (Loc.Current.Tag != selected)
        {
            Loc.Select(selected);
        }
    }

    private void LanguagePicker_ConfirmKey(object sender, KeyRoutedEventArgs args)
    {
        if (LanguagePicker.IsDropDownOpen && args.Key is VirtualKey.Enter or VirtualKey.Space)
        {
            ConfirmCurrentLanguage(Loc.Current.Tag);
        }
    }

    private void ConfirmCurrentLanguage(string tag)
    {
        // Selecting the displayed fallback a second time does not raise SelectionChanged.
        // Let the native control finish committing its highlighted row before saving it.
        if (Loc.IsPreferenceSaved || tag != Loc.Current.Tag || _languageConfirmationQueued)
        {
            return;
        }
        _languageConfirmationQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _languageConfirmationQueued = false;
            if (IsLoaded && !LanguagePicker.IsDropDownOpen && !Loc.IsPreferenceSaved && Loc.Current.Tag == tag)
            {
                Loc.Select(tag);
            }
        });
    }

    private void RefreshLanguagePicker()
    {
        _updatingLanguage = true;
        try
        {
            var selected = Loc.Current.Tag;
            for (var i = 0; i < Loc.Languages.Count; i++)
            {
                if (Loc.Languages[i].Tag == selected)
                {
                    LanguagePicker.SelectedIndex = i;
                    break;
                }
            }
            LanguageSaveWarning.IsOpen = Loc.HasSaveError;
        }
        finally
        {
            _updatingLanguage = false;
        }
    }

    private void LanguageChanged(object? sender, EventArgs args)
    {
        RefreshLanguagePicker();
        RefreshHardwareDecodingSettings();
        RefreshFeatureText();
        RefreshRemovalText();
        if (_analytics?.IsConfigured != true)
        {
            AnalyticsStatus.Title = Loc.Get("Settings_AnalyticsUnavailable");
        }
        foreach (var (bar, render) in _statusMessages)
        {
            (bar.Title, bar.Message) = render();
        }
    }

    // Keep a description of each outcome, not a snapshot of its text or an operation to replay.
    private void ShowStatus(InfoBar bar, InfoBarSeverity severity, Func<(string Title, string Message)> render)
    {
        _statusMessages[bar] = render;
        (bar.Title, bar.Message) = render();
        bar.Severity = severity;
        bar.IsOpen = true;
    }

    private void RefreshPreference()
    {
        _updatingToggle = true;
        AnalyticsToggle.IsOn = _analytics?.IsEnabled == true;
        AnalyticsToggle.IsEnabled = _analytics?.IsConfigured == true;
        _updatingToggle = false;
        if (_analytics?.IsConfigured != true)
        {
            AnalyticsStatus.Title = Loc.Get("Settings_AnalyticsUnavailable");
            AnalyticsStatus.IsOpen = true;
        }
    }

    private void AnalyticsToggle_Toggled(object sender, RoutedEventArgs args)
    {
        if (_updatingToggle || _analytics is null)
        {
            return;
        }

        AnalyticsSettingsError.IsOpen = !_analytics.SetEnabled(AnalyticsToggle.IsOn);
        RefreshPreference();
    }
}
