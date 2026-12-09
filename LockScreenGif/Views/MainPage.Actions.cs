using System.Diagnostics;
using LockscreenGif.Helpers;
using LockscreenGif.Localization;
using LockscreenGif.Models;
using LockscreenGif.Services;
using LockscreenGif.Services.Analytics;
using LockscreenGif.Services.Diagnostics;
using LockscreenGif.Services.Lockscreen;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LockscreenGif.Views;

public sealed partial class MainPage
{
    private bool _actionPending => Flow.IsBusy;
    private (string Title, string Message, uint? FeatureId)? _notice;

    private void ShowNotice(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational, uint? featureId = null)
    {
        _notice = (title, message, featureId);
        RefreshNotice();
        OperationStatus.Severity = severity;
        OperationStatus.IsOpen = true;
    }

    private void RefreshNotice()
    {
        if (_notice is { } notice)
        {
            OperationStatus.Title = notice.FeatureId is { } id
                ? Loc.Get(notice.Title, Loc.Isolate(id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                : Loc.Get(notice.Title);
            OperationStatus.Message = Loc.Get(notice.Message);
        }
    }

    private Task RunActionAsync(Func<Task> action) => RunActionAsync(_ => action());

    private async Task RunActionAsync(
        Func<MainFlowOperationToken, Task> action,
        MainFlowOperation operation = MainFlowOperation.Selecting,
        bool changesLockscreen = false
    )
    {
        if (_actionPending)
        {
            return;
        }

        if (changesLockscreen && App.GetService<WindowsImageFeatureService>().IsBusy)
        {
            ShowNotice("Main_CheckingFeatureBusy", "Main_CheckingFeatureWait");
            return;
        }

        if (changesLockscreen && App.GetService<DiagnosticsSessionService>().IsRunning)
        {
            ShowNotice("Main_DiagnosticsBusy", "Main_DiagnosticsWait");
            return;
        }
        if (changesLockscreen && App.GetService<LockscreenVerificationService>().IsRunning)
        {
            ShowNotice("Main_VerificationBusy", "Main_VerificationWait");
            return;
        }
        if (!Flow.TryBeginOperation(operation, out var token))
        {
            return;
        }
        OperationStatus.IsOpen = false;
        RefreshFlowUi();
        try
        {
            await action(token);
        }
        catch (Exception ex)
        {
            _analyticsService.CaptureException(ex, AnalyticsErrorContext.MainAction);
            Logger.Error($"Main page action failed: {ex.GetType().Name} (0x{ex.HResult:X8})", ex);
            // Feedback after a completed apply can outlive the draft it belonged to.
            if (!Flow.IsCurrentOperation(token))
            {
                return;
            }
            ShowNotice("Main_ActionFailed", MediaFailureGuidance.MessageKey(ex, "Main_ActionRecovery"), InfoBarSeverity.Error);
            if (operation == MainFlowOperation.Applying)
            {
                Flow.TryCompleteApply(token, new LockscreenApplyResult { Cancelled = ex is OperationCanceledException });
                ShowApplyOutcome();
            }
        }
        finally
        {
            Flow.TryFinishOperation(token);
            RefreshFlowUi();
        }
    }

    private async void SetLockscreenButton_click(object sender, RoutedEventArgs e) =>
        await RunActionAsync(
            async token =>
            {
                Logger.Info("Trying to set lockscreen");
                var source = _preparedGif ?? throw new InvalidOperationException("Prepare an animation before applying.");
                var sourcePath = source.Path;
                // The normal entry point snapshots this source synchronously and preserves normal-usage analytics.
                _lockscreenService.SetCurrentImage(
                    source,
                    Flow.Source == MainFlowSource.Video ? LockscreenSourceKind.Video : LockscreenSourceKind.UserGif
                );
                var result = await _lockscreenService.ApplyGifAsLockscreenAsync();
                // Keep the source available for retries and diagnostics until next startup.
                if (!Flow.TryCompleteApply(token, result))
                {
                    return;
                }
                ShowApplyOutcome();
                RefreshFlowUi();
                if (Flow.LastApplyOutcome != MainFlowApplyOutcome.Succeeded)
                {
                    _notificationService.Show(Loc.Toast(ApplyTitleKey()));
                    return;
                }
                if (App.MainWindow.Content is ShellPage shell)
                {
                    await shell.CompleteLockscreenApplyAsync(result, sourcePath);
                }
            },
            MainFlowOperation.Applying,
            changesLockscreen: true
        );

    private void ShowApplyOutcome()
    {
        if (Flow.LastApplyOutcome == MainFlowApplyOutcome.Succeeded)
        {
            OperationStatus.IsOpen = false;
            return;
        }
        var message = Flow.LastApplyOutcome switch
        {
            MainFlowApplyOutcome.Cancelled when Flow.LastApplyChangedFiles => "Main_CancelledChanged",
            MainFlowApplyOutcome.Cancelled => "Main_CancelledReady",
            MainFlowApplyOutcome.Partial => "Main_PartialRetry",
            _ => "Main_ApplyRetry",
        };
        ShowNotice(
            ApplyTitleKey(),
            message,
            Flow.LastApplyOutcome == MainFlowApplyOutcome.Cancelled ? InfoBarSeverity.Warning : InfoBarSeverity.Error
        );
    }

    private string ApplyTitleKey() =>
        Flow.LastApplyOutcome switch
        {
            MainFlowApplyOutcome.Cancelled => "Main_ApplyCancelled",
            MainFlowApplyOutcome.Partial => "Main_ApplyPartial",
            _ => "Main_ApplyFailed",
        };

    private static async Task<StorageFile?> PickFileAsync(PickerLocationId location, params string[] extensions)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = location };
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        foreach (var extension in extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        return await picker.PickSingleFileAsync();
    }

    private async void OpenGifButton_click(object sender, RoutedEventArgs e) =>
        await RunActionAsync(async token =>
        {
            var stage = AnalyticsMediaLoadStage.PickingFile;
            var operation = new AnalyticsProperties { OperationId = Guid.NewGuid() };
            var timer = Stopwatch.StartNew();
            try
            {
                var file = await PickFileAsync(PickerLocationId.PicturesLibrary, ".gif");
                if (file is null)
                {
                    _analyticsService.Track(AnalyticsEvent.GifSelected, new AnalyticsProperties { Outcome = AnalyticsOutcome.Cancelled });
                    return;
                }

                // Decode before committing so a failed replacement cannot discard the previous draft.
                var bitmap = await PrepareGifPreviewAsync(file, value => stage = value);
                if (!Flow.IsCurrentOperation(token))
                {
                    return;
                }
                stage = AnalyticsMediaLoadStage.Completing;
                ReleaseVideoDraft();
                _sourceFile = _preparedGif = file;
                _editSignature = null;
                ClearGeneratedGif();
                _lockscreenService.SetCurrentImage(file, LockscreenSourceKind.UserGif);
                currentImage.Source = bitmap;
                Flow.TryCommitSelection(token, MainFlowSource.Gif);
                _analyticsService.Track(
                    AnalyticsEvent.GifSelected,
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
                    AnalyticsEvent.GifSelected,
                    ex,
                    operation with
                    {
                        MediaLoadStage = stage,
                        DurationMs = timer.Elapsed.TotalMilliseconds,
                    }
                );
                Logger.Error($"GIF selection failed at {stage}", ex);
                ShowMediaFailure("Main_GifOpenFailed", ex, "Main_GifOpenRecovery");
            }
        });

    private void ShowMediaFailure(string titleKey, Exception exception, string fallbackKey) =>
        ShowNotice(titleKey, MediaFailureGuidance.MessageKey(exception, fallbackKey), InfoBarSeverity.Error);

    private static async Task<BitmapImage> PrepareGifPreviewAsync(StorageFile file, Action<AnalyticsMediaLoadStage>? onStage = null)
    {
        onStage?.Invoke(AnalyticsMediaLoadStage.OpeningFile);
        using var stream = await file.OpenReadAsync();
        onStage?.Invoke(AnalyticsMediaLoadStage.DecodingImage);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    private async void OpenVideoButton_click(object sender, RoutedEventArgs e) =>
        await RunActionAsync(async flowToken =>
        {
            StorageFile? file;
            try
            {
                file = await PickFileAsync(PickerLocationId.VideosLibrary, ".mp4", ".mkv");
            }
            catch (Exception ex)
            {
                _analyticsService.TrackFailure(
                    AnalyticsEvent.VideoLoadCompleted,
                    ex,
                    new AnalyticsProperties { MediaLoadStage = AnalyticsMediaLoadStage.PickingFile }
                );
                Logger.Error("Video picker failed", ex);
                ShowMediaFailure("Main_VideoSelectFailed", ex, "Main_VideoSelectRecovery");
                return;
            }
            if (file is null)
            {
                _analyticsService.Track(
                    AnalyticsEvent.VideoLoadCompleted,
                    new AnalyticsProperties { Outcome = AnalyticsOutcome.Cancelled }
                );
                return;
            }

            var operationId = Guid.NewGuid();
            var timer = Stopwatch.StartNew();
            var capability = App.GetService<HardwareDecodingCapabilityService>().Snapshot;
            var decodeOptions = new VideoDecodeOptions(
                App.GetService<VideoEditingPreferences>().UseHardwareDecoding,
                capability.Availability == HardwareDecodingAvailability.Available ? capability.AdapterIndex : null
            );
            var operation = new AnalyticsProperties
            {
                OperationId = operationId,
                MetadataFallbackUsed = false,
                HardwareDecodingRequested = decodeOptions.UseHardwareDecoding,
            };
            var stage = AnalyticsMediaLoadStage.ReadingMetadata;
            _analyticsService.Track(AnalyticsEvent.VideoLoadStarted, operation);
            MediaPlayer? preparedPlayer = null;
            Exception? playbackError = null;
            var scanning = false;
            try
            {
                PausePreview();
                GenerateButton.IsEnabled = false;
                _videoLoadCts?.Dispose();
                var loadSource = _videoLoadCts = new CancellationTokenSource();
                var token = loadSource.Token;
                BeginVideoLoading(file.Name);
                double fps;
                uint width,
                    height;
                try
                {
                    (fps, width, height) = await Task.Run(() => GetVideoInfoAsync(file), token).WaitAsync(token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested && MediaFailureGuidance.CanUseVideoFallback(ex))
                {
                    operation = operation with { MetadataFallbackUsed = true };
                    _analyticsService.CaptureException(ex, AnalyticsErrorContext.VideoLoad, operation with { MediaLoadStage = stage });
                    Logger.Error("Windows video metadata failed; trying the bundled decoder", ex);
                    stage = AnalyticsMediaLoadStage.ReadingFallbackMetadata;
                    var metadata = await VideoFrameService.ReadMetadataAsync(file.Path, token);
                    (fps, width, height) = (metadata.Fps, metadata.Width, metadata.Height);
                }

                token.ThrowIfCancellationRequested();
                stage = AnalyticsMediaLoadStage.IndexingFrames;
                scanning = true;
                SetVideoLoadStatus("Main_VideoScanning");
                var progress = new Progress<VideoIndexProgress>(value =>
                {
                    if (_isVideoLoading && scanning && ReferenceEquals(_videoLoadCts, loadSource) && !token.IsCancellationRequested)
                    {
                        SetVideoLoadStatus("Main_VideoFound", value.FrameCount);
                        UpdateVideoLoadProgress(value.Fraction);
                    }
                });
                VideoIndexingResult indexing;
                var indexingTimer = Stopwatch.StartNew();
                try
                {
                    indexing = await VideoFrameService.IndexAsync(file.Path, fps, decodeOptions, null, token, detailedProgress: progress);
                    operation = operation with
                    {
                        IndexDecoder =
                            indexing.Decoder == VideoIndexDecoder.D3D11 ? AnalyticsVideoIndexDecoder.D3D11 : AnalyticsVideoIndexDecoder.Cpu,
                        HardwareDecodingFallbackUsed = indexing.HardwareFallbackUsed,
                    };
                }
                finally
                {
                    operation = operation with { IndexingDurationMs = indexingTimer.Elapsed.TotalMilliseconds };
                }
                var frames = indexing.Index;
                scanning = false;
                token.ThrowIfCancellationRequested();
                SetVideoLoadStatus("Main_VideoOpening", frames.Count);
                UpdateVideoLoadProgress(null);
                stage = AnalyticsMediaLoadStage.OpeningPreview;
                try
                {
                    preparedPlayer = await OpenPreviewPlayerAsync(file, token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested && MediaFailureGuidance.CanUseVideoFallback(ex))
                {
                    playbackError = ex;
                    _analyticsService.CaptureException(
                        ex,
                        AnalyticsErrorContext.VideoPreview,
                        operation with
                        {
                            MediaLoadStage = stage,
                            PlaybackAvailable = false,
                        }
                    );
                    Logger.Error("Windows video playback unavailable; keeping frame editing and conversion", ex);
                }
                operation = operation with { PlaybackAvailable = preparedPlayer is not null };
                token.ThrowIfCancellationRequested();
                if (!Flow.IsCurrentOperation(flowToken))
                {
                    return;
                }

                stage = AnalyticsMediaLoadStage.Completing;
                // Commit only after decoding/indexing succeeds. Windows playback is optional.
                _previewCts?.Cancel();
                _editorCts?.Cancel();
                _editorCts?.Dispose();
                _editorCts = new CancellationTokenSource();
                _previewErrorReported = false;
                _thumbnailErrorReported = false;
                _previewCache.Clear();
                PreviewStill.Source = null;
                PreviewStill.Visibility = Visibility.Collapsed;
                ClearGeneratedGif();
                _videoFile = file;
                _sourceFile = file;
                _preparedGif = null;
                currentImage.Source = null;
                _editSignature = null;
                _frames = frames;
                _startFrame = _previewFrame = 0;
                _endFrame = frames.Count;
                _videoFps = fps;
                _videoWidth = width;
                _videoHeight = height;
                PopulateResolutionList();
                PopulateFpsList();
                TrimTimeline.Configure(frames);
                GenerateLoading.Visibility = Visibility.Collapsed;
                ReleasePreviewPlayer();
                if (preparedPlayer is not null)
                {
                    VideoPreview.SetMediaPlayer(preparedPlayer);
                    preparedPlayer = null; // The page now owns this player.
                    VideoPreview.MediaPlayer.MediaEnded += VideoPreview_MediaEnded;
                    VideoPreview.MediaPlayer.MediaFailed += VideoPreview_MediaFailed;
                    _session = VideoPreview.MediaPlayer.PlaybackSession;
                    _session.SeekCompleted += Session_SeekCompleted;
                }
                _mediaReady = true;
                UpdatePlaybackButtons();
                ShowVideoUi();
                UpdateEditor();
                Flow.TryCommitSelection(flowToken, MainFlowSource.Video);
                SyncDraftState();
                ShowFrame(0);
                _ = LoadThumbnailsAsync(file.Path, frames, _editorCts.Token);
                if (playbackError is not null)
                {
                    ShowPlaybackUnavailable(playbackError);
                }
                _analyticsService.Track(
                    AnalyticsEvent.VideoLoadCompleted,
                    operation with
                    {
                        Outcome = AnalyticsOutcome.Succeeded,
                        DurationMs = timer.Elapsed.TotalMilliseconds,
                    }
                );
            }
            catch (OperationCanceledException ex)
            {
                _analyticsService.TrackFailure(
                    AnalyticsEvent.VideoLoadCompleted,
                    ex,
                    operation with
                    {
                        MediaLoadStage = stage,
                        DurationMs = timer.Elapsed.TotalMilliseconds,
                    }
                );
                ShowNotice("Main_VideoCancelled", _sourceFile is null ? "Main_VideoChooseAgain" : "Main_VideoKept");
            }
            catch (Exception ex)
            {
                _analyticsService.TrackFailure(
                    AnalyticsEvent.VideoLoadCompleted,
                    ex,
                    operation with
                    {
                        MediaLoadStage = stage,
                        DurationMs = timer.Elapsed.TotalMilliseconds,
                    }
                );
                Logger.Error($"Video loading failed at {stage}", ex);
                ShowMediaFailure("Main_VideoOpenFailed", ex, "Main_VideoOpenRecovery");
            }
            finally
            {
                scanning = false;
                preparedPlayer?.Dispose();
                EndVideoLoading();
            }
        });
}
