using System.Xml.Linq;
using LockscreenGif.Contracts.Services;
using LockscreenGif.Localization;
using LockscreenGif.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.AppNotifications;
using Windows.Foundation;

namespace LockscreenGif.Views;

internal static partial class LocalizationScenario
{
    private static async Task InspectOverlays(ShellPage shell, SettingsPage settings)
    {
        var picker = (ComboBox)settings.FindName("LanguagePicker");
        picker.IsDropDownOpen = true;
        try
        {
            await Settle(shell);
            var menu = FindOpenPopup(shell, root => Elements<ComboBoxItem>(root).Any());
            var scroll = Elements<ScrollViewer>(menu).Single();
            var expected = Loc.Languages.Select(language => language.NativeName).ToHashSet(StringComparer.Ordinal);
            var observed = new HashSet<string>(StringComparer.Ordinal);
            Ensure(scroll.ViewportHeight > 0, "Language menu viewport is empty");
            bool InViewport(TextBlock label)
            {
                var bounds = label.TransformToVisual(scroll).TransformBounds(new Rect(0, 0, label.ActualWidth, label.ActualHeight));
                return bounds.Right > 0 && bounds.Left < scroll.ActualWidth && bounds.Bottom > 0 && bounds.Top < scroll.ActualHeight;
            }
            for (var offset = 0.0; ; offset = Math.Min(offset + scroll.ViewportHeight, scroll.ScrollableHeight))
            {
                scroll.ChangeView(null, offset, null, true);
                await Settle(menu);
                foreach (var item in Elements<ComboBoxItem>(menu))
                {
                    Ensure(item.FlowDirection == shell.FlowDirection, "Language menu direction");
                    foreach (var label in Elements<TextBlock>(item).Where(InViewport))
                    {
                        Ensure(expected.Contains(label.Text), "Unexpected rendered native name " + label.Text);
                        observed.Add(label.Text);
                    }
                }
                Inspect(scroll, "Language menu", InViewport);
                if (offset >= scroll.ScrollableHeight)
                {
                    break;
                }
            }
            Ensure(expected.SetEquals(observed), "Native menu names missing: " + string.Join(", ", expected.Except(observed)));
        }
        finally
        {
            picker.IsDropDownOpen = false;
            await Settle(shell);
        }

        // Show the production countdown directly. No diagnostic session or lock action is attached.
        var countdown = new DiagnosticLockDialog(shell.XamlRoot, shell.DispatcherQueue);
        var decision = countdown.ShowAsync();
        try
        {
            await Settle(shell);
            var body = Loc.Get("Diag_CountdownBody");
            var popup = FindOpenPopup(shell, child => Elements<TextBlock>(child).Any(label => label.Text == body));
            var labels = Elements<TextBlock>(popup).Where(label => label.ActualWidth > 0 && label.ActualHeight > 0).ToList();
            Ensure(
                labels.Any(label => label.Text == body && label.FlowDirection == shell.FlowDirection),
                "Diagnostic dialog body or direction"
            );
            Ensure(labels.Any(label => label.Text == Loc.Get("Diag_CountdownLock")), "Diagnostic dialog lock action");
            Ensure(labels.Any(label => label.Text == Loc.Get("Diag_CountdownCancel")), "Diagnostic dialog cancel action");
            Ensure(
                Enumerable.Range(1, 5).Any(seconds => labels.Any(label => label.Text == Loc.Get("Diag_Countdown", seconds))),
                "Diagnostic dialog countdown"
            );
            Inspect(popup, "Diagnostic countdown");
            Ensure(!decision.IsCompleted, "Countdown expired before cancellation");
        }
        finally
        {
            countdown.Cancel();
            Ensure(!await decision, "Diagnostic dialog cancellation returned a lock request");
            await Settle(shell);
        }

        if (Loc.Current.Tag == "de-DE")
        {
            await VerifyNotificationHistory();
        }
    }

    private static async Task VerifyNotificationHistory()
    {
        var manager = AppNotificationManager.Default;
        var token = Guid.NewGuid().ToString("N");
        var toast = XElement.Parse(Loc.Toast("Shell_AppliedToast"));
        toast.SetAttributeValue("launch", token);
        var xml = toast.ToString(SaveOptions.DisableFormatting);
        var expected = Loc.Get("Shell_AppliedToast");
        var nativePayload = XElement.Parse(new AppNotification(xml).Payload);
        Ensure(
            expected != "GIF applied to the lock screen." && nativePayload.Descendants("text").Single().Value == expected,
            "German WinRT notification payload"
        );
        var accepted = App.GetService<IAppNotificationService>().Show(xml);
        Ensure(accepted, $"Windows did not accept the German notification (setting {manager.Setting})");
        AppNotification? entry = null;
        try
        {
            for (var attempt = 0; attempt < 20 && entry is null; attempt++)
            {
                await Task.Delay(150);
                entry = (await manager.GetAllAsync()).SingleOrDefault(item =>
                    XElement.Parse(item.Payload).Attribute("launch")?.Value == token
                );
            }
            Ensure(entry is not null, "German notification missing from Windows history");
            Ensure(
                XElement
                    .Parse(entry!.Payload)
                    .Descendants("text")
                    .Select(e => e.Value)
                    .SequenceEqual(toast.Descendants("text").Select(e => e.Value)),
                "Unexpected German notification payload"
            );
            Write("German notification accepted and localized text verified in Windows history.");
        }
        finally
        {
            if (entry != null)
            {
                await manager.RemoveByIdAsync(entry.Id);
                Ensure(
                    !(await manager.GetAllAsync()).Any(item => item.Id == entry.Id),
                    "The test notification remained in Windows history"
                );
            }
        }
    }

    private static FrameworkElement FindOpenPopup(ShellPage shell, Func<FrameworkElement, bool> contains)
    {
        var roots = VisualTreeHelper
            .GetOpenPopupsForXamlRoot(shell.XamlRoot)
            .Where(popup => popup.IsOpen)
            .Select(popup => popup.Child)
            .OfType<FrameworkElement>();
        return roots.Single(contains);
    }

    private static IEnumerable<T> Elements<T>(DependencyObject parent)
        where T : DependencyObject
    {
        if (parent is UIElement { Visibility: Visibility.Collapsed })
        {
            yield break;
        }
        if (parent is T match)
        {
            yield return match;
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            foreach (var descendant in Elements<T>(VisualTreeHelper.GetChild(parent, index)))
            {
                yield return descendant;
            }
        }
    }
}
