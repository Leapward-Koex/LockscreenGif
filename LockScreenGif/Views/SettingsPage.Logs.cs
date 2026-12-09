using System.Diagnostics;
using System.Globalization;
using LockscreenGif.Localization;
using LockscreenGif.Services;
using LockscreenGif.Services.Analytics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace LockscreenGif.Views;

public sealed partial class SettingsPage
{
    private bool _logActionPending;

    private async void OpenLogFolder_Click(object sender, RoutedEventArgs args)
    {
        if (_logActionPending)
        {
            return;
        }

        SetLogActionPending(true);
        try
        {
            var path = await Task.Run(Logger.GetLogPath);
            var folder = await StorageFolder.GetFolderFromPathAsync(path);
            if (!await Launcher.LaunchFolderAsync(folder))
            {
                throw new IOException("Windows could not open the log folder.");
            }
        }
        catch (Exception ex)
        {
            _analytics?.CaptureException(ex, AnalyticsErrorContext.LogFolderOpen);
            ShowStatus(LogsStatus, InfoBarSeverity.Error, () => (Loc.Get("Settings_LogsOpenFailed"), Loc.Get("Settings_LogsOpenAdvice")));
        }
        finally
        {
            SetLogActionPending(false);
        }
    }

    private async void SaveLogs_Click(object sender, RoutedEventArgs args)
    {
        if (_logActionPending)
        {
            return;
        }

        SetLogActionPending(true);
        string? temporaryPath = null;
        Stopwatch? timer = null;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                SuggestedFileName = "LockscreenGif-logs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
                DefaultFileExtension = ".zip",
            };
            picker.FileTypeChoices.Add(Loc.Get("Settings_ZipType"), new List<string> { ".zip" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            var destination = await picker.PickSaveFileAsync();
            if (destination is null)
            {
                TrackLogExport(AnalyticsOutcome.Cancelled, timer);
                return;
            }
            if (!string.Equals(Path.GetExtension(destination.Name), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                ShowStatus(
                    LogsStatus,
                    InfoBarSeverity.Error,
                    () => (Loc.Get("Settings_LogsSaveFailed"), Loc.Get("Settings_LogsZipRequired"))
                );
                TrackLogExport(AnalyticsOutcome.Failed, timer, new IOException("Log destination has the wrong extension."));
                return;
            }

            timer = Stopwatch.StartNew();
            LogExportProgress.Visibility = Visibility.Visible;
            LogExportRing.IsActive = true;
            var logDirectory = await Task.Run(Logger.GetLogPath);
            temporaryPath = Path.Combine(Path.GetTempPath(), "LockscreenGif-logs-" + Guid.NewGuid().ToString("N") + ".zip");
            int count;
            try
            {
                count = await LogArchiveWriter.WriteAsync(logDirectory, temporaryPath);
            }
            catch (NoApplicationLogsException ex)
            {
                ShowStatus(LogsStatus, InfoBarSeverity.Error, () => (Loc.Get("Settings_LogsSaveFailed"), Loc.Get("Settings_LogsMissing")));
                TrackLogExport(AnalyticsOutcome.Failed, timer, ex);
                return;
            }
            var archive = await StorageFile.GetFileFromPathAsync(temporaryPath);
            await PickedFileWriter.CopyAsync(archive, destination);
            var archivePath = destination.Path;
            ShowStatus(
                LogsStatus,
                InfoBarSeverity.Success,
                () => (Loc.Get("Settings_LogsSaved"), Loc.Plural("Settings_LogsSavedCount", count, Loc.Isolate(archivePath)))
            );
            TrackLogExport(AnalyticsOutcome.Succeeded, timer);
        }
        catch (Exception ex)
        {
            ShowStatus(LogsStatus, InfoBarSeverity.Error, () => (Loc.Get("Settings_LogsSaveFailed"), Loc.Get("Settings_LogsSaveAdvice")));
            TrackLogExport(ex is OperationCanceledException ? AnalyticsOutcome.Cancelled : AnalyticsOutcome.Failed, timer, ex);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try
                {
                    await Task.Run(() => File.Delete(temporaryPath));
                }
                catch { }
            }
            SetLogActionPending(false);
        }
    }

    private void TrackLogExport(AnalyticsOutcome outcome, Stopwatch? timer, Exception? error = null)
    {
        var properties = new AnalyticsProperties { Outcome = outcome, DurationMs = timer?.Elapsed.TotalMilliseconds };
        if (error is null)
        {
            _analytics?.Track(AnalyticsEvent.LogExportCompleted, properties);
        }
        else
        {
            _analytics?.TrackFailure(AnalyticsEvent.LogExportCompleted, error, properties);
        }
    }

    private void SetLogActionPending(bool pending)
    {
        _logActionPending = pending;
        OpenLogFolderButton.IsEnabled = SaveLogsButton.IsEnabled = !pending;
        if (pending)
        {
            LogsStatus.IsOpen = false;
        }
        else
        {
            LogExportRing.IsActive = false;
            LogExportProgress.Visibility = Visibility.Collapsed;
        }
    }
}
