namespace LockscreenGif.Services.Diagnostics;

public enum LockscreenCheckPhase
{
    Preparing,
    WaitingForUnlock,
    Finishing,
    MonitoringEnded,
}

public enum LockscreenReadOutcome
{
    Observed,
    TimedOut,
    IncompleteTrace,
    NoReadObserved,
    ApplyIncomplete,
    MonitoringUnavailable,
    Cancelled,
    Failed,
    LockFailed,
    NoLockCycle,
}

public sealed record LockscreenVerificationResult(bool UnlockObserved, LockscreenReadOutcome Outcome)
{
    public bool ReadConfirmed => Outcome == LockscreenReadOutcome.Observed;
}
