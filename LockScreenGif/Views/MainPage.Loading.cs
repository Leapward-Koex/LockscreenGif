using LockscreenGif.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.System;

namespace LockscreenGif.Views;

public sealed partial class MainPage
{
    private bool _isVideoLoading;
    private (string Key, int? Count) _videoLoadStatus;
    private int _loadingFrame;

    private void SetVideoLoadStatus(string key, int? count = null)
    {
        _videoLoadStatus = (key, count);
        VideoLoadStatus.Text = count switch
        {
            null => Loc.Get(key),
            int total when key == "Main_VideoOpening" => Loc.Plural("Main_VideoOpening", total),
            int found => Loc.Get(key, found.ToString("N0")),
        };
    }

    private void RefreshLoadingText()
    {
        if (_isVideoLoading)
        {
            SetVideoLoadStatus(_videoLoadStatus.Key, _videoLoadStatus.Count);
            CancelVideoLoadButton.Content = CancelVideoLoadButton.IsEnabled ? Loc.Get("Main_VideoCancel") : Loc.Get("Main_VideoCancelling");
            RefreshVideoPercentage();
        }
        if (PreviewLoadingRing.IsActive)
        {
            PreviewLoadingText.Text = Loc.Get("Main_LoadingFrame", _loadingFrame.ToString("N0"));
        }
    }

    private void BeginVideoLoading(string fileName)
    {
        _isVideoLoading = true;
        PageContent.IsEnabled = false;
        VideoLoadFileName.Text = Loc.Isolate(fileName);
        SetVideoLoadStatus("Main_VideoReading");
        CancelVideoLoadButton.Content = Loc.Get("Main_VideoCancel");
        CancelVideoLoadButton.IsEnabled = true;
        VideoLoadPanel.Visibility = Visibility.Visible;
        UpdateVideoLoadProgress(null);
        CancelVideoLoadButton.Focus(FocusState.Programmatic);
    }

    private void EndVideoLoading()
    {
        _isVideoLoading = false;
        VideoLoadProgress.IsIndeterminate = false;
        VideoLoadProgress.Value = 0;
        VideoLoadPercentage.Visibility = Visibility.Collapsed;
        VideoLoadPanel.Visibility = Visibility.Collapsed;
        PageContent.IsEnabled = true;
        if (IsLoaded)
        {
            RefreshFlowUi();
            FocusStage();
        }
    }

    private void UpdateVideoLoadProgress(double? fraction)
    {
        var known = fraction is { } value && double.IsFinite(value) && value >= 0;
        VideoLoadProgress.IsIndeterminate = !known;
        VideoLoadProgress.Value = known ? Math.Clamp(fraction!.Value * 100, 0, 100) : 0;
        VideoLoadPercentage.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        RefreshVideoPercentage();
    }

    private void RefreshVideoPercentage()
    {
        VideoLoadPercentage.Text = VideoLoadProgress.IsIndeterminate
            ? string.Empty
            : Loc.Get("Main_VideoPercentage", (Math.Floor(VideoLoadProgress.Value) / 100).ToString("P0"));
    }

    private async void CancelVideoLoad_Click(object sender, RoutedEventArgs e) => await CancelVideoLoadingAsync();

    private async void VideoLoadPanel_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
        {
            return;
        }

        e.Handled = true;
        await CancelVideoLoadingAsync();
    }

    private async Task CancelVideoLoadingAsync()
    {
        if (!_isVideoLoading || _videoLoadCts is not { IsCancellationRequested: false } source)
        {
            return;
        }

        CancelVideoLoadButton.IsEnabled = false;
        CancelVideoLoadButton.Content = Loc.Get("Main_VideoCancelling");
        SetVideoLoadStatus("Main_VideoStopping");
        UpdateVideoLoadProgress(null);
        // Process cancellation callbacks must not delay rendering the cancelling state.
        await source.CancelAsync();
    }

    private void SetPreviewLoading(bool loading, int frame = 0)
    {
        PreviewLoadingRing.IsActive = loading;
        PreviewLoadingPanel.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        if (loading)
        {
            _loadingFrame = frame + 1;
            PreviewLoadingText.Text = Loc.Get("Main_LoadingFrame", _loadingFrame.ToString("N0"));
        }
    }

    private static Task<MediaPlayer> OpenPreviewPlayerAsync(StorageFile file, CancellationToken token) =>
        Task.Run(
            async () =>
            {
                token.ThrowIfCancellationRequested();
                var player = new MediaPlayer { IsMuted = true, AutoPlay = false };
                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Opened(MediaPlayer sender, object args) => ready.TrySetResult(true);
                void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
                    ready.TrySetException(args.ExtendedErrorCode ?? new InvalidDataException("The video preview could not be opened."));
                var opened = false;
                player.MediaOpened += Opened;
                player.MediaFailed += Failed;
                try
                {
                    player.Source = MediaSource.CreateFromStorageFile(file);
                    await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                    opened = true;
                    return player;
                }
                finally
                {
                    player.MediaOpened -= Opened;
                    player.MediaFailed -= Failed;
                    if (!opened)
                    {
                        player.Dispose();
                    }
                }
            },
            token
        );
}
