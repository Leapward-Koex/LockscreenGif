using LockscreenGif.Localization;
using LockscreenGif.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LockscreenGif.Views;

// Compiled only in the opt-in sandbox test build. Use actual, activated WinUI controls and the
// production navigation cache. Never call the lock, permission, apply or analytics workflows.
internal static partial class LocalizationScenario
{
    private const string Results = @"C:\Results";
    private static readonly HashSet<string> Problems = [];
    private static int _labels;
    private static int _screens;

    public static async Task RunAsync(ShellPage shell)
    {
        var restart =
            File.Exists(Path.Combine(Results, "result.txt")) && File.ReadAllText(Path.Combine(Results, "result.txt")).Trim() == "PASS";
        var resultPath = Path.Combine(Results, restart ? "restart.txt" : "result.txt");
        try
        {
            App.MainWindow.Width = 550;
            App.MainWindow.Height = 500;
            await Task.Delay(400);
            var frame = shell.NavigationFrame;
            var main = (MainPage)frame.Content;
            var startingTag = Loc.Current.Tag;
            Write(
                $"Start {startingTag} at {shell.ActualWidth} × {shell.ActualHeight}, Windows text scale {new Windows.UI.ViewManagement.UISettings().TextScaleFactor}"
            );
            if (restart)
            {
                Ensure(startingTag == "de-DE", "Saved language was not restored at startup");
                Ensure(MenuItem(shell, "SettingsItem").Content?.ToString() == "Einstellungen", "First shell frame was not German");
                File.WriteAllText(resultPath, "PASS");
                Environment.Exit(0);
            }
            await VerifyClippingDetector(shell);
            foreach (var language in Loc.Languages)
            {
                await Visit<SettingsPage>(shell, "SettingsItem");
                var settings = (SettingsPage)frame.Content;
                var picker = (ComboBox)settings.FindName("LanguagePicker");
                Ensure(
                    picker
                        .Items.Cast<ComboBoxItem>()
                        .Select(item => item.Content as string)
                        .SequenceEqual(Loc.Languages.Select(item => item.NativeName)),
                    "Language names or order changed"
                );
                Ensure(
                    picker.Focus(FocusState.Keyboard) && picker.FocusState == FocusState.Keyboard,
                    "Language selector is not keyboard focusable"
                );
                picker.SelectedIndex = Loc.Languages.ToList().IndexOf(language);
                await Settle(shell);
                Ensure(Loc.Current.Tag == language.Tag && !Loc.HasSaveError, "Selection or persistence failed");
                Ensure(picker.Header?.ToString() == Loc.Get("SettingsUI_Language"), "Stale picker header");
                Ensure(
                    shell.FlowDirection == (language.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
                    "Shell direction"
                );
                Ensure(MenuItem(shell, "SettingsItem").Content?.ToString() == Loc.Get("ShellUI_Settings"), "Stale navigation label");
                if (language.Tag != "en-US")
                {
                    Ensure(picker.Header?.ToString() != "Language", "Unavailable translation: " + language.Tag);
                }
                Inspect(shell, "Settings");
                await Exercise(shell, main);
            }
            await Visit<SettingsPage>(shell, "SettingsItem");
            Loc.PseudoLocalize();
            await Settle(shell);
            Inspect(shell, "Expanded Settings");
            await Exercise(shell, main);
            Loc.Select("de-DE");
            await Settle(shell);
            Ensure(Loc.Current.Tag == "de-DE" && !Loc.HasSaveError, "Final saved language");
            Write($"{_screens} screens, {_labels} text measurements, {Problems.Count} issues.");
            File.WriteAllText(resultPath, Problems.Count == 0 ? "PASS" : "FAIL");
        }
        catch (Exception error)
        {
            Write(error.ToString());
            File.WriteAllText(resultPath, "FAIL");
        }
        Environment.Exit(0);
    }

    private static async Task Exercise(ShellPage shell, MainPage main)
    {
        var frame = shell.NavigationFrame;
        await InspectOverlays(shell, (SettingsPage)frame.Content);
        await Visit<DiagnosticsPage>(shell, "DiagnosticsItem");
        Inspect(shell, "Diagnostics");
        await Visit<MainPage>(shell, "LockscreenItem");
        Ensure(ReferenceEquals(frame.Content, main), "Draft page was recreated");
        await main.CheckDraftAsync();
        main.SetStage(MainFlowStage.Choose);
        await Settle(shell);
        Inspect(shell, "Choose");
        await InspectRecoveryNotices(shell, main);
        main.SetStage(MainFlowStage.Set);
        await Settle(shell);
        Inspect(shell, "GIF preview");
        main.SetStage(MainFlowStage.Edit);
        await Settle(shell);
        Inspect(shell, "Video editor");
        main.SetStage(MainFlowStage.Done);
        await Settle(shell);
        Inspect(shell, "Applied");
        main.SetStage(MainFlowStage.Edit);
        await Settle(shell);
        main.LeaveDraft();
        Write($"Checked {Loc.Current.Tag} ({_screens} screens)");
    }

    private static NavigationViewItem MenuItem(ShellPage shell, string itemName) =>
        ((NavigationView)shell.FindName("Navigation")).MenuItems.OfType<NavigationViewItem>().Single(item => item.Name == itemName);

    private static async Task Visit<T>(ShellPage shell, string itemName)
    {
        var frame = shell.NavigationFrame;
        var navigation = (NavigationView)shell.FindName("Navigation");
        var item = MenuItem(shell, itemName);
        Button? overflow = null;
        if (!item.IsLoaded || item.ActualWidth == 0)
        {
            // At the minimum width, longer localized menu items can move into More.
            overflow = Elements<Button>(navigation).Single(button => button.Name == "TopNavOverflowButton");
            Ensure(overflow.Focus(FocusState.Keyboard), "Cannot focus the navigation overflow");
            overflow.Flyout.ShowAt(overflow);
            await Settle(shell);
        }
        Ensure(
            item.Focus(FocusState.Keyboard) && item.FocusState == FocusState.Keyboard,
            "Cannot move keyboard focus to navigation item " + itemName
        );
        // Let LostFocus run before changing pages, just like a user moving to the shell
        // and then activating the menu item. The navigation service handles the selection.
        await Settle(shell);
        navigation.SelectedItem = item;
        overflow?.Flyout.Hide();
        await Settle(shell);
        Ensure(frame.Content is T && ((FrameworkElement)frame.Content).IsLoaded, "Unexpected page " + typeof(T).Name);
    }

    internal static async Task Settle(FrameworkElement root)
    {
        await Task.Delay(65);
        root.UpdateLayout();
        await Task.Delay(30);
        root.UpdateLayout();
    }

    private static void Ensure(bool result, string message)
    {
        if (!result)
        {
            throw new InvalidOperationException($"{Loc.Current.Tag}: {message}");
        }
    }

    private static void Write(string value) => File.AppendAllText(Path.Combine(Results, "measurements.log"), value + Environment.NewLine);

    // Query the line positions DirectWrite actually arranged. A disconnected copy can choose
    // a different fallback font and introduce a spurious extra line, particularly in Arabic.
    private static Rect RenderedTextBounds(TextBlock label)
    {
        var first = label.ContentStart;
        var count = label.ContentEnd.Offset - first.Offset;
        var bounds = Rect.Empty;
        for (var offset = 0; offset <= count; offset++)
        {
            var pos = first.GetPositionAtOffset(offset, LogicalDirection.Forward);
            if (pos is null)
            {
                continue;
            }
            var rect = pos.GetCharacterRect(offset == count ? LogicalDirection.Backward : LogicalDirection.Forward);
            if (!rect.IsEmpty && rect.Height > 0)
            {
                bounds.Union(rect);
            }
        }
        return bounds;
    }

    // WinUI TextBlock.ActualWidth can return the natural text width even when Width clips it.
    // Compare the text on the activated surface with the space its parent actually allocated.
    private static Size Available(TextBlock label)
    {
        var slot = Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(label);
        var width = Math.Min(slot.Width - label.Margin.Left - label.Margin.Right, label.MaxWidth);
        var height = Math.Min(slot.Height - label.Margin.Top - label.Margin.Bottom, label.MaxHeight);
        return new Size(
            double.IsNaN(label.Width) ? width : Math.Min(width, label.Width),
            double.IsNaN(label.Height) ? height : Math.Min(height, label.Height)
        );
    }

    private static bool Clipped(TextBlock label, Rect glyphs, Size space)
    {
        // Character rectangles can include the font's first/last side bearing. A negative bearing
        // alone does not imply clipping. The control reports the complete shaped block width.
        return label.IsTextTrimmed
            || label.ActualWidth > space.Width + 2
            || label.ActualHeight > space.Height + 2
            || (!glyphs.IsEmpty && glyphs.Height > space.Height + 3);
    }

    private static async Task VerifyClippingDetector(ShellPage shell)
    {
        var grid = (Grid)shell.Content;
        var sample = new TextBlock
        {
            Text = "A deliberately clipped test label",
            Width = 28,
            Height = 18,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
        };
        grid.Children.Add(sample);
        try
        {
            await Settle(shell);
            var space = Available(sample);
            Ensure(Clipped(sample, RenderedTextBounds(sample), space), "Horizontal clipping was missed");
            sample.Width = 95;
            sample.TextWrapping = TextWrapping.Wrap;
            await Settle(shell);
            Ensure(Clipped(sample, RenderedTextBounds(sample), Available(sample)), "Vertical clipping was missed");
            sample.Text = "OK";
            sample.Height = double.NaN;
            await Settle(shell);
            Ensure(!Clipped(sample, RenderedTextBounds(sample), Available(sample)), "Unclipped control was flagged");
            Write("Clipping calibration passed for constrained width, constrained height, and a fully visible label.");
        }
        finally
        {
            grid.Children.Remove(sample);
        }
    }

    private static void Inspect(FrameworkElement root, string screen, Func<TextBlock, bool>? include = null)
    {
        _screens++;
        var before = _labels;
        Walk(root);
        Ensure(_labels > before + 2, "No usable rendered text for " + screen);

        void Walk(DependencyObject node)
        {
            if (node is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 })
            {
                return;
            }
            if (
                node is TextBlock label
                && !string.IsNullOrWhiteSpace(label.Text)
                && label.ActualWidth > 0
                && label.ActualHeight > 0
                && (include?.Invoke(label) ?? true)
            )
            {
                _labels++;
                var rect = label.TransformToVisual(root).TransformBounds(new Rect(0, 0, label.ActualWidth, label.ActualHeight));
                var glyphs = RenderedTextBounds(label);
                var space = Available(label);
                var outside = rect.Left < -2 || rect.Right > root.ActualWidth + 2;
                if (outside || Clipped(label, glyphs, space))
                {
                    var issue =
                        $"{Loc.Current.Tag} {screen}: {label.Text} [{rect.X:F0}..{rect.Right:F0}, {rect.Width:F0}x{rect.Height:F0}, available {space.Width:F0}x{space.Height:F0}, glyphs {glyphs.Left:F0}..{glyphs.Right:F0}/{glyphs.Top:F0}..{glyphs.Bottom:F0}, trimmed={label.IsTextTrimmed}]";
                    if (Problems.Add(issue))
                    {
                        Write(issue);
                    }
                }
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                Walk(VisualTreeHelper.GetChild(node, i));
            }
        }
    }
}

public sealed partial class MainPage
{
    private bool _hasTestDraft;

    internal void SetStage(MainFlowStage stage)
    {
        Flow.TryReset();
        _frames = null;
        _mediaReady = false;
        HideVideoUi();
        if (stage != MainFlowStage.Choose)
        {
            Flow.TryBeginOperation(MainFlowOperation.Selecting, out var selection);
            if (stage == MainFlowStage.Set)
            {
                Flow.TryCommitSelection(selection, MainFlowSource.Gif);
            }
            else
            {
                _frames = new VideoFrameIndex(Enumerable.Range(0, 150).Select(n => n / 30.0), 1.0 / 30);
                _videoWidth = 1280;
                _videoHeight = 720;
                _videoFps = 30;
                _startFrame = 5;
                _previewFrame = 10;
                _endFrame = 125;
                _editSignature = null;
                PopulateResolutionList();
                PopulateFpsList();
                TrimTimeline.Configure(_frames);
                _mediaReady = true;
                ShowVideoUi();
                UpdateEditor();
                Flow.TryCommitSelection(selection, MainFlowSource.Video);
                SyncDraftState();
                OutputSettingsExpander.IsExpanded = true;
                if (stage == MainFlowStage.Done)
                {
                    Flow.TryBeginOperation(MainFlowOperation.Generating, out var generate);
                    Flow.TryCompleteGeneration(generate, true);
                    Flow.TryBeginOperation(MainFlowOperation.Applying, out var apply);
                    Flow.TryCompleteApply(apply, new LockscreenApplyResult { Success = true });
                }
            }
        }
        RefreshFlowUi();
        if (Flow.Stage != stage)
        {
            throw new InvalidOperationException($"Expected stage {stage}, got {Flow.Stage}");
        }
    }

    internal void LeaveDraft()
    {
        if (
            !Flow.TryBeginOperation(MainFlowOperation.Generating, out var generation)
            || !Flow.TryCompleteGeneration(generation, true)
            || !Flow.TryNavigate(MainFlowStage.Edit)
            || !StartTimeTextBox.Focus(FocusState.Keyboard)
        )
        {
            throw new InvalidOperationException("Could not focus the trim field of the prepared video.");
        }
        StartTimeTextBox.Text = "00:0";
        _hasTestDraft = true;
    }

    internal async Task CheckDraftAsync()
    {
        if (
            ToolTipService.GetToolTip(EndTimeTextBox)?.ToString() != Loc.Get("MainUI_EndTimeTip")
            || Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(StartTimeTextBox) != Loc.Get("MainUI_StartTimeName")
            || StartTimeTextBox.FlowDirection != FlowDirection.LeftToRight
            || ((FrameworkElement)TrimTimeline.FindName("Root")).FlowDirection != FlowDirection.LeftToRight
        )
        {
            throw new InvalidOperationException("Stale editor tooltip, accessible label, or reversed video chronology.");
        }
        if (!_hasTestDraft)
        {
            return;
        }
        if (
            Flow.Stage != MainFlowStage.Edit
            || _startFrame != 5
            || _endFrame != 125
            || _previewFrame != 10
            || StartTimeTextBox.Text != "00:0"
            || !Flow.HasPendingEdits
            || !Flow.HasCurrentPreparedOutput
            || StageHeading.Text != Loc.Get("Main_EditHeading")
        )
        {
            throw new InvalidOperationException("Language switch lost a cached edit or left a stale heading.");
        }
        if (!StartTimeTextBox.Focus(FocusState.Keyboard) || !EndTimeTextBox.Focus(FocusState.Keyboard))
        {
            throw new InvalidOperationException("Could not move keyboard focus between the trim fields.");
        }
        await LocalizationScenario.Settle(this);
        if (
            _startFrame != 0
            || StartTimeTextBox.Text != VideoFrameIndex.FormatTime(0)
            || Flow.HasPendingEdits
            || Flow.HasCurrentPreparedOutput
        )
        {
            throw new InvalidOperationException("Moving focus within the editor did not commit the new trim boundary.");
        }
    }
}
