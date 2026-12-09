using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using LockscreenGif.Contracts.Services;
using LockscreenGif.Helpers;
using LockscreenGif.Localization;
using LockscreenGif.Models;
using LockscreenGif.Services;
using LockscreenGif.Services.Analytics;
using LockscreenGif.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT;

namespace LockscreenGif.Views;

public sealed partial class MainPage : Page
{
    public MainViewModel ViewModel { get; }

    private readonly ILockscreenService _lockscreenService;
    private readonly IAppNotificationService _notificationService;
    private readonly AnalyticsService _analyticsService;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _lockscreenModeTimer;

    private StorageFile? _videoFile;
    private uint _videoWidth;
    private uint _videoHeight;
    private double? _videoFps;
    private MediaPlaybackSession? _session;

    private void Seek(double sec)
    {
        if (_session != null)
        {
            _session.Position = TimeSpan.FromSeconds(sec);
        }
    }

    public MainPage()
    {
        ViewModel = App.GetService<MainViewModel>();
        _lockscreenService = App.GetService<ILockscreenService>();
        _notificationService = App.GetService<IAppNotificationService>();
        _analyticsService = App.GetService<AnalyticsService>();
        InitializeComponent();
        _flowReady = true;
        RefreshFlowUi();

        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        Loaded += (_, _) =>
        {
            Loc.Changed -= LanguageChanged;
            Loc.Changed += LanguageChanged;
            LanguageChanged(this, EventArgs.Empty);
            StartLockscreenModePolling();
            FocusStage();
        };

        Unloaded += (_, _) => Loc.Changed -= LanguageChanged;
        Unloaded += MainPage_Unloaded;
        App.MainWindow.Closed += MainWindow_Closed;
    }

    // This page is cached across Settings navigation. Refresh presentation only:
    // repopulating lists or committing the time fields here would invalidate the draft.
    private void LanguageChanged(object? sender, EventArgs args)
    {
        if (_frames is { } frames)
        {
            if (ComboResolution.Items.Count > 0 && ComboResolution.Items[0] is ComboBoxItem original)
            {
                original.Content = OriginalResolution();
            }
            foreach (var item in ComboFps.Items.OfType<ComboBoxItem>())
            {
                item.Content = FrameRateLabel((double)item.Tag);
            }
            RefreshSelectionText(frames);
            RefreshTrimError();
            TrimTimeline.RefreshFrameLabels();
            SetPreviewStatus(_previewMessage);
            if (FileSizeWarning.IsOpen)
            {
                UpdateFileSizeWarning();
            }
        }
        UpdatePlaybackButtons();
        RefreshNotice();
        RefreshLoadingText();
        RefreshPrerequisiteText();
        RefreshRebootDialog();
        RefreshFlowUi();
    }

    private string OriginalResolution() => Loc.Get("Main_OriginalResolution", _videoHeight.ToString(CultureInfo.InvariantCulture));

    private static string FrameRateLabel(double fps) => fps == 0 ? Loc.Get("Main_AllFrames") : Loc.Get("Main_FpsTarget", fps);

    static double RoundToSigFigs(double value, int digits = 2)
    {
        if (value == 0)
        {
            return 0;
        }

        var abs = Math.Abs(value);
        var exponent = (int)Math.Floor(Math.Log10(abs)); // 5329 → 3
        var scale = Math.Pow(10, exponent - digits + 1); // 10^(3-2+1)=100
        return Math.Round(value / scale) * scale; // → 5300
    }

    private void UpdateFileSizeWarning()
    {
        if (ComboResolution.SelectedItem is not ComboBoxItem || ComboFps.SelectedItem is not ComboBoxItem)
        {
            return;
        }

        var width = (int)((ComboBoxItem)ComboResolution.SelectedItem).Tag; // e.g. 480, 720, 1080
        var fps = (double?)((ComboBoxItem)ComboFps.SelectedItem).Tag ?? 0;

        //   * preserve the source aspect ratio
        //   * assume 24-bit RGB                    → 3 bytes / pixel
        //   * assume PNG compresses to ~35 %       → factor 0.35 (empirical)
        var height = (int)Math.Round(width * (double)_videoHeight / Math.Max(1, _videoWidth));
        var bytesPerFrame =
            width
            * height
            * 3 /*RGB*/
            * 0.35;
        var kbPerFrame = bytesPerFrame / 1024.0;

        var durationSec = _endSec - _startSec;
        var frameCount = fps == 0 ? _endFrame - _startFrame : Math.Min(_endFrame - _startFrame, Math.Ceiling(durationSec * fps) + 1);
        var totalMB = frameCount * kbPerFrame / 1024.0;

        var rounded = RoundToSigFigs(totalMB, 2);

        FileSizeWarning.Message = Loc.Get("Main_SpaceEstimate", rounded);
        FileSizeWarning.IsOpen = true;
        if (totalMB > 5000)
        {
            FileSizeWarning.Severity = InfoBarSeverity.Error;
        }
        else if (totalMB > 1000)
        {
            FileSizeWarning.Severity = InfoBarSeverity.Warning;
        }
        else
        {
            FileSizeWarning.Severity = InfoBarSeverity.Informational;
        }
    }

    private void HideVideoUi()
    {
        VideoPreviewPanel.Visibility = Visibility.Collapsed;
        TrimControlsPanel.Visibility = Visibility.Collapsed;
        ComboSettingsStack.Visibility = Visibility.Collapsed;
        ComboFps.Visibility = Visibility.Collapsed;
        FileSizeWarning.IsOpen = false;
    }

    private void ShowVideoUi()
    {
        VideoPreviewPanel.Visibility = Visibility.Visible;
        TrimControlsPanel.Visibility = Visibility.Visible;
        ComboSettingsStack.Visibility = Visibility.Visible;
        ComboFps.Visibility = Visibility.Visible;
    }

    private void PopulateResolutionList()
    {
        ComboResolution.Items.Clear();
        ComboResolution.Items.Add(new ComboBoxItem { Content = OriginalResolution(), Tag = (int)_videoWidth });
        if (_videoWidth > 2560)
        {
            ComboResolution.Items.Add(new ComboBoxItem { Content = "1440p", Tag = 2560 });
        }
        if (_videoWidth > 1920)
        {
            ComboResolution.Items.Add(new ComboBoxItem { Content = "1080p", Tag = 1920 });
        }
        if (_videoWidth > 1280)
        {
            ComboResolution.Items.Add(new ComboBoxItem { Content = "720p", Tag = 1280 });
        }
        if (_videoWidth > 854)
        {
            ComboResolution.Items.Add(new ComboBoxItem { Content = "480p", Tag = 854 });
        }
        ComboResolution.SelectedIndex = 0;
    }

    private void PopulateFpsList()
    {
        ComboFps.Items.Clear();
        ComboFps.Items.Add(new ComboBoxItem { Content = FrameRateLabel(0), Tag = 0.0 });
        if (_videoFps > 30)
        {
            ComboFps.Items.Add(new ComboBoxItem { Content = FrameRateLabel(30), Tag = 30.0 });
        }
        if (_videoFps > 15)
        {
            ComboFps.Items.Add(new ComboBoxItem { Content = FrameRateLabel(15), Tag = 15.0 });
        }
        if (_videoFps > 10)
        {
            ComboFps.Items.Add(new ComboBoxItem { Content = FrameRateLabel(10), Tag = 10.0 });
        }
        if (_videoFps > 5)
        {
            ComboFps.Items.Add(new ComboBoxItem { Content = FrameRateLabel(5), Tag = 5.0 });
        }
        ComboFps.SelectedIndex = 0;
    }

    private async void GenerateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_videoFile is null || _frames is null || !_mediaReady || _actionPending || Flow.Stage != MainFlowStage.Edit)
        {
            return;
        }
        var valid = CommitTime(StartTimeTextBox) & CommitTime(EndTimeTextBox);
        if (!valid)
        {
            return;
        }
        if (Flow.TryContinue())
        {
            OperationStatus.IsOpen = false;
            RefreshFlowUi();
            return;
        }
        if (!Flow.TryBeginOperation(MainFlowOperation.Generating, out var flowToken))
        {
            return;
        }

        var operation = new AnalyticsProperties { OperationId = Guid.NewGuid() };
        var timer = Stopwatch.StartNew();
        var stage = AnalyticsGenerationStage.Preparing;
        var stageTimer = Stopwatch.StartNew();
        var source = _videoFile;
        var frames = _frames;
        var startFrame = _startFrame;
        var endFrame = _endFrame;
        var duration = _endSec - _startSec;
        try
        {
            var chosenWidth = (int)((ComboBoxItem)ComboResolution.SelectedItem).Tag;
            var chosenFps = (double)((ComboBoxItem)ComboFps.SelectedItem).Tag;
            operation = operation with
            {
                OutputWidth = chosenWidth,
                TargetFps = chosenFps,
                SourceFps = _videoFps,
                ClipDurationSeconds = duration,
                SelectedFrameCount = endFrame - startFrame,
            };
            _analyticsService.Track(AnalyticsEvent.GifGenerationStarted, operation);
            SuspendEditorPlayback();
            ClearGeneratedGif();
            OperationStatus.IsOpen = false;
            GenerateLoading.ShowError = false;
            GenerateLoading.Value = 0;
            GenerateLoading.IsIndeterminate = true;
            GenerateLoading.Visibility = Visibility.Visible;
            RefreshFlowUi();

            var ExtractFramesProgress = (double percent) =>
            {
                var display = percent * 0.3;
                DispatcherQueue.TryEnqueue(() =>
                {
                    GenerateLoading.IsIndeterminate = false;
                    GenerateLoading.Value = display;
                });
            };

            var CreateGifProgress = (double percent) =>
            {
                var display = 30 + percent * 0.7;
                DispatcherQueue.TryEnqueue(() =>
                {
                    GenerateLoading.IsIndeterminate = false;
                    GenerateLoading.Value = display;
                });
            };

            stage = AnalyticsGenerationStage.ExtractingFrames;
            stageTimer.Restart();
            var extracted = await VideoFrameService.ExportAsync(
                source.Path,
                frames,
                startFrame,
                endFrame,
                chosenWidth,
                chosenFps,
                ExtractFramesProgress
            );
            operation = operation with
            {
                ExtractionDurationMs = stageTimer.Elapsed.TotalMilliseconds,
                ExtractedFrameCount = extracted.Timestamps.Length,
            };
            stage = AnalyticsGenerationStage.EncodingGif;
            stageTimer.Restart();
            var gifLocation = await GifSkiService.CreateGif(extracted.Directory, CreateGifProgress, extracted.Timestamps, duration);
            operation = operation with { EncodingDurationMs = stageTimer.Elapsed.TotalMilliseconds };

            stage = AnalyticsGenerationStage.OpeningOutput;
            stageTimer.Restart();
            var generated = await StorageFile.GetFileFromPathAsync(gifLocation);
            stage = AnalyticsGenerationStage.LoadingPreview;
            stageTimer.Restart();
            var bitmap = await PrepareGifPreviewAsync(generated, value => operation = operation with { MediaLoadStage = value });
            operation = operation with { PreviewDurationMs = stageTimer.Elapsed.TotalMilliseconds, MediaLoadStage = null };
            if (!Flow.IsCurrentOperation(flowToken))
            {
                _analyticsService.Track(
                    AnalyticsEvent.GifGenerationCompleted,
                    operation with
                    {
                        Outcome = AnalyticsOutcome.Cancelled,
                        DurationMs = timer.Elapsed.TotalMilliseconds,
                    }
                );
                return;
            }
            stage = AnalyticsGenerationStage.Completing;
            stageTimer.Restart();
            _preparedGif = _generatedGif = generated;
            _lockscreenService.SetCurrentImage(generated, LockscreenSourceKind.Video);
            currentImage.Source = bitmap;
            _generatedGifName = Path.GetFileNameWithoutExtension(source.Name);
            Flow.TryCompleteGeneration(flowToken, true);
            GenerateLoading.Value = 100;
            _analyticsService.Track(
                AnalyticsEvent.GifGenerationCompleted,
                operation with
                {
                    Outcome = AnalyticsOutcome.Succeeded,
                    DurationMs = timer.Elapsed.TotalMilliseconds,
                }
            );
        }
        catch (Exception ex)
        {
            _analyticsService.TrackFailure(
                AnalyticsEvent.GifGenerationCompleted,
                ex,
                operation with
                {
                    DurationMs = timer.Elapsed.TotalMilliseconds,
                    FailureStage = stage,
                    FailureStageDurationMs = stageTimer.Elapsed.TotalMilliseconds,
                }
            );
            GenerateLoading.ShowError = true;
            ShowMediaFailure("Main_GifGenerateFailed", ex, "Main_GifGenerateRecovery");
            Flow.TryCompleteGeneration(flowToken, false);
            Logger.Error("Failed to create gif from video", ex);
        }
        finally
        {
            Flow.TryFinishOperation(flowToken);
            FfmpegService.CleanupTempDirectories();
            GenerateLoading.IsIndeterminate = false;
            RefreshFlowUi();
            FocusStage();
        }

        return;
    }

    public static async Task<(double Fps, uint Width, uint Height)> GetVideoInfoAsync(StorageFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        try
        {
            var clip = await MediaClip.CreateFromFileAsync(file);
            var props = clip.GetVideoEncodingProperties();

            double? fps = props.FrameRate.Denominator == 0 ? null : (double)props.FrameRate.Numerator / props.FrameRate.Denominator;
            if (fps is null || !double.IsFinite(fps.Value) || fps <= 0 || props.Width == 0 || props.Height == 0)
            {
                throw new InvalidDataException("This video has no usable video stream metadata.");
            }

            return (fps.Value, props.Width, props.Height);
        }
        catch (Exception ex)
        {
            Logger.Error("failed to get video info", ex);
            throw;
        }
    }

    private void ComboResolution_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ComboFps.SelectedItem != null && ComboResolution.SelectedItem != null)
        {
            UpdateFileSizeWarning();
            SyncDraftState();
        }
    }
}
