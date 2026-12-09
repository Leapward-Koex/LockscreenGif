using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using LockscreenGif.Contracts.Services;
using LockscreenGif.Localization;
using LockscreenGif.Models.Diagnostics;
using LockscreenGif.Services;
using LockscreenGif.Services.Analytics;
using LockscreenGif.Services.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace LockscreenGif.ViewModels;

public sealed class DiagnosticsViewModel : ObservableObject
{
    private readonly DiagnosticsSessionService _service;
    private readonly ILockscreenService _lockscreen;
    private readonly AnalyticsService _analytics;
    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _timer;
    private DiagnosticSession? _session;
    private bool _busy;
    private bool _stopping;
    private bool _useReference;
    private bool _attached;
    private DiagnosticMessage? _notice;
    private int _refreshQueued;
    private string? _findingsSession;

    public DiagnosticsViewModel(
        DiagnosticsSessionService service,
        ILockscreenService lockscreen,
        AnalyticsService analytics,
        LockscreenPreferences preferences
    )
    {
        _service = service;
        _lockscreen = lockscreen;
        _analytics = analytics;
        Preferences = preferences;
    }

    public ObservableCollection<DiagnosticSetupWarning> SetupWarnings { get; } = [];
    public Visibility SetupWarningsVisibility =>
        _session is null && !IsRunning && SetupWarnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public ObservableCollection<DiagnosticFindingViewModel> Findings { get; } = [];
    public bool UseReference
    {
        get => _useReference;
        set
        {
            if (SetProperty(ref _useReference, value))
            {
                OnPropertyChanged(nameof(SourceDescription));
                OnPropertyChanged(nameof(CanStart));
                Refresh();
            }
        }
    }
    public bool UseWindowsApi
    {
        get => Preferences.UseWindowsApi;
        set => Preferences.UseWindowsApi = value;
    }
    public LockscreenPreferences Preferences { get; }
    public string Notice => _notice is null ? string.Empty : DiagnosticFindingViewModel.Render(_notice);

    private void SetNotice(DiagnosticMessage? notice)
    {
        _notice = notice;
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
    }

    public bool HasNotice => _notice is not null;
    public bool IsRunning => _service.IsRunning;
    public bool CanConfigure => !_busy && !_stopping && !IsRunning;
    public bool CanStart => CanConfigure && !_service.IsVerificationRunning && (UseReference || _lockscreen.CurrentImage is not null);
    public bool CanStop => IsRunning && !_stopping;
    public bool CanLock => !_busy && !_stopping && IsRunning && _session?.Phase == DiagnosticPhase.WaitingForLock;
    public bool CanExport => CanConfigure && _session is not null;
    public Visibility SessionVisibility => _session is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ResultVisibility => _session is not null && !IsRunning ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RunningVisibility => IsRunning ? Visibility.Visible : Visibility.Collapsed;
    public string Phase =>
        _session?.Phase switch
        {
            DiagnosticPhase.Preparing => Loc.Get("Diag_Preparing"),
            DiagnosticPhase.Applying => Loc.Get("Diag_Applying"),
            DiagnosticPhase.WaitingForLock => Loc.Get("Diag_Waiting"),
            DiagnosticPhase.Locked => Loc.Get("Diag_Locked"),
            DiagnosticPhase.Collecting => Loc.Get("Diag_Collecting"),
            DiagnosticPhase.Results => Loc.Get("Diag_Results"),
            DiagnosticPhase.Cancelled => Loc.Get("Diag_Cancelled"),
            DiagnosticPhase.Interrupted => Loc.Get("Diag_Interrupted"),
            DiagnosticPhase.TimedOut => Loc.Get("Diag_TimedOut"),
            _ => Loc.Get("Diag_Ready"),
        };
    public string SessionDescription =>
        _session is null
            ? string.Empty
            : Loc.Get(
                _session.UseWindowsApi ? "Diag_SessionOn" : "Diag_SessionOff",
                Loc.Isolate(_session.SourceName),
                Loc.Isolate(Elapsed)
            );
    public string SourceDescription =>
        IsRunning && _session is not null
            ? string.IsNullOrWhiteSpace(_session.SourceName)
                ? Loc.Get("Diag_SourcePreparing")
                : Loc.Isolate(_session.SourceName)
            : UseReference
                ? Loc.Get("Diag_SourceReference")
                : _lockscreen.CurrentImage is { } source
                    ? Loc.Isolate(source.Name)
                    : Loc.Get("Diag_SourceRequired");
    public string ProgressDescription =>
        _session?.Phase switch
        {
            DiagnosticPhase.Preparing => Loc.Get("Diag_ProgressPreparing"),
            DiagnosticPhase.Applying => Loc.Get("Diag_ProgressApplying"),
            DiagnosticPhase.WaitingForLock => Loc.Get("Diag_ProgressWaiting"),
            DiagnosticPhase.Locked => Loc.Get("Diag_ProgressLocked"),
            DiagnosticPhase.Collecting => Loc.Get("Diag_ProgressCollecting"),
            _ => _session?.Error is null ? Loc.Get("Diag_ProgressResults") : Loc.Get("Diag_ProgressError"),
        };
    private string Elapsed =>
        FormatElapsed(_session is null ? TimeSpan.Zero : (_session.EndedAt ?? DateTimeOffset.UtcNow) - _session.StartedAt);

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        return $"{Math.Floor(elapsed.TotalHours):00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    public void Attach(DispatcherQueue dispatcher)
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        _dispatcher = dispatcher;
        _service.Changed += OnServiceChanged;
        Loc.Changed += OnLanguageChanged;
        Preferences.PropertyChanged += OnPreferencesChanged;
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += OnTimerTick;
        _timer.Start();
        Refresh();
    }

    public void Detach()
    {
        _attached = false;
        _service.Changed -= OnServiceChanged;
        Loc.Changed -= OnLanguageChanged;
        Preferences.PropertyChanged -= OnPreferencesChanged;
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            _timer = null;
        }
        _dispatcher = null;
    }

    private void OnLanguageChanged(object? sender, EventArgs args) => Refresh();

    private void OnTimerTick(DispatcherQueueTimer sender, object args) => OnPropertyChanged(nameof(SessionDescription));

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(LockscreenPreferences.UseWindowsApi) or nameof(LockscreenPreferences.HasSaveError))
        {
            OnServiceChanged(sender, EventArgs.Empty);
        }
    }

    private void OnServiceChanged(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
        {
            return;
        }

        if (
            _dispatcher?.TryEnqueue(() =>
            {
                Interlocked.Exchange(ref _refreshQueued, 0);
                if (_attached)
                {
                    Refresh();
                }
            }) != true
        )
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
        }
    }

    public Task RefreshReadinessAsync(bool clearNotice = true) => RunAsync(_service.RefreshReadinessAsync, clearNotice);

    public Task StartAsync() =>
        RunAsync(async () =>
        {
            _analytics.Track(
                AnalyticsEvent.DiagnosticTestRequested,
                new()
                {
                    Workflow = AnalyticsWorkflow.Diagnostics,
                    UsesReferenceGif = UseReference,
                    ApiRequested = Preferences.UseWindowsApi,
                }
            );
            await _service.StartAsync(UseReference, Preferences.UseWindowsApi);
        });

    public async Task StopAsync()
    {
        if (_stopping || !IsRunning)
        {
            return;
        }

        _stopping = true;
        _analytics.Track(AnalyticsEvent.DiagnosticStopRequested, new() { Workflow = AnalyticsWorkflow.Diagnostics });
        Refresh();
        try
        {
            await _service.StopAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            _stopping = false;
            Refresh();
        }
    }

    public async Task ExportAsync(string path) =>
        await RunAsync(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var exportedPath = await _service.ExportAsync(path);
                SetNotice(new DiagnosticMessage("Diag_ReportSaved", exportedPath));
                _analytics.Track(
                    AnalyticsEvent.DiagnosticReportExportCompleted,
                    new()
                    {
                        Workflow = AnalyticsWorkflow.Diagnostics,
                        Outcome = AnalyticsOutcome.Succeeded,
                        DurationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    }
                );
            }
            catch (Exception ex)
            {
                _analytics.TrackFailure(
                    AnalyticsEvent.DiagnosticReportExportCompleted,
                    ex,
                    new AnalyticsProperties
                    {
                        Workflow = AnalyticsWorkflow.Diagnostics,
                        DurationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    }
                );
                throw;
            }
        });

    public void LockNow()
    {
        try
        {
            if (!_service.TryLock(out _))
            {
                SetNotice(
                    new DiagnosticMessage(
                        _service.CurrentForDisplay?.Phase == DiagnosticPhase.WaitingForLock ? "Diag_LockFailed" : "Diag_LockPending"
                    )
                );
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    public void ShowError(Exception error)
    {
        _analytics.CaptureException(
            error,
            AnalyticsErrorContext.DiagnosticsAction,
            new AnalyticsProperties { Workflow = AnalyticsWorkflow.Diagnostics }
        );
        SetNotice(new DiagnosticMessage("Diag_ActionError", $"0x{error.HResult:X8}"));
    }

    private async Task RunAsync(Func<Task> action, bool clearNotice = true)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        if (clearNotice)
        {
            SetNotice(null);
        }
        Refresh();
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private void Refresh()
    {
        _session = _service.CurrentForDisplay;
        SetupWarnings.Clear();
        foreach (var check in _service.Readiness)
        {
            if (DiagnosticSetupWarning.FromCheck(check) is { } warning)
            {
                SetupWarnings.Add(warning);
            }
        }

        var expanded =
            _findingsSession == _session?.Id
                ? Findings.Where(item => item.IsExpanded).Select(item => item.StableKey).ToHashSet()
                : new HashSet<string>();
        _findingsSession = _session?.Id;
        Findings.Clear();
        foreach (var finding in _session?.Findings ?? [])
        {
            var item = new DiagnosticFindingViewModel(finding);
            item.IsExpanded = expanded.Contains(item.StableKey);
            Findings.Add(item);
        }

        foreach (
            var property in new[]
            {
                nameof(IsRunning),
                nameof(Notice),
                nameof(UseWindowsApi),
                nameof(CanConfigure),
                nameof(CanStart),
                nameof(CanStop),
                nameof(CanLock),
                nameof(CanExport),
                nameof(SessionVisibility),
                nameof(ResultVisibility),
                nameof(RunningVisibility),
                nameof(SetupWarningsVisibility),
                nameof(Phase),
                nameof(SessionDescription),
                nameof(SourceDescription),
                nameof(ProgressDescription),
            }
        )
        {
            OnPropertyChanged(property);
        }
    }
}
