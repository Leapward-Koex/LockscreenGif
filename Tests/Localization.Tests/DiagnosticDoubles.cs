// The real view models and language service run in this process. No WinUI window,
// analytics transport, file export or actual workstation lock is used here.
namespace Microsoft.UI.Dispatching
{
    public sealed class DispatcherQueue
    {
        private readonly Queue<Action> _work = [];

        public DispatcherQueueTimer CreateTimer() => new();

        public bool TryEnqueue(Action action)
        {
            _work.Enqueue(action);
            return true;
        }

        public int Pending => _work.Count;

        public void Drain()
        {
            while (_work.TryDequeue(out var action))
            {
                action();
            }
        }
    }

    public sealed class DispatcherQueueTimer
    {
        public TimeSpan Interval { get; set; }
        public event Action<DispatcherQueueTimer, object>? Tick;

        public void Start() { }

        public void Stop() { }

        public void Pulse() => Tick?.Invoke(this, EventArgs.Empty);
    }
}

namespace LockscreenGif.Contracts.Services
{
    public sealed record FakeImage(string Name);

    public interface ILockscreenService
    {
        FakeImage? CurrentImage { get; }
    }

    internal sealed class FakeLockscreenService : ILockscreenService
    {
        public FakeImage CurrentImage { get; } = new("a.gif");
    }
}

namespace LockscreenGif.Services
{
    public sealed class LockscreenPreferences : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        public bool UseWindowsApi { get; set; }
        public bool HasSaveError => false;
    }
}

namespace LockscreenGif.Services.Diagnostics
{
    public sealed class DiagnosticsSessionService
    {
        public event EventHandler? Changed;
        public Models.Diagnostics.DiagnosticSession? CurrentForDisplay { get; set; }
        public bool IsRunning { get; set; }
        public bool IsVerificationRunning => false;
        public Models.Diagnostics.DiagnosticCheck[] Readiness { get; set; } = [];
        public int Starts { get; private set; }
        public int Stops { get; private set; }
        public int Locks { get; private set; }
        public int Exports { get; private set; }
        public TaskCompletionSource<string> ExportCompletion { get; } = new();

        public void Notify() => Changed?.Invoke(this, EventArgs.Empty);

        public Task RefreshReadinessAsync() => Task.CompletedTask;

        public Task StartAsync(bool useReference, bool useApi)
        {
            Starts++;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Stops++;
            return Task.CompletedTask;
        }

        public bool TryLock(out string error)
        {
            Locks++;
            error = "";
            return true;
        }

        public Task<string> ExportAsync(string path)
        {
            Exports++;
            return ExportCompletion.Task;
        }
    }
}

namespace LockscreenGif.Services.Analytics
{
    public enum AnalyticsWorkflow
    {
        Diagnostics,
    }

    public enum AnalyticsOutcome
    {
        Succeeded,
    }

    public enum AnalyticsEvent
    {
        DiagnosticTestRequested,
        DiagnosticStopRequested,
        DiagnosticReportExportCompleted,
    }

    public enum AnalyticsErrorContext
    {
        DiagnosticsAction,
    }

    public sealed class AnalyticsProperties
    {
        public AnalyticsWorkflow Workflow { get; init; }
        public AnalyticsOutcome Outcome { get; init; }
        public bool UsesReferenceGif { get; init; }
        public bool ApiRequested { get; init; }
        public double DurationMs { get; init; }
    }

    public sealed class AnalyticsService
    {
        public int Tracked { get; private set; }

        public void Track(AnalyticsEvent name, AnalyticsProperties properties) => Tracked++;

        public void TrackFailure(AnalyticsEvent name, Exception exception, AnalyticsProperties properties) => Tracked++;

        public void CaptureException(Exception exception, AnalyticsErrorContext context, AnalyticsProperties properties) => Tracked++;
    }
}
