using LockscreenGif.Contracts.Services;
using LockscreenGif.Localization;
using LockscreenGif.Models.Diagnostics;
using LockscreenGif.Services;
using LockscreenGif.Services.Analytics;
using LockscreenGif.Services.Diagnostics;
using LockscreenGif.ViewModels;
using Microsoft.UI.Dispatching;
using static Localization.Tests.RuntimeChecks;

namespace Localization.Tests;

internal static class LiveViewModelChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("LockscreenGifLanguageRefresh-");
        var dispatcher = new DispatcherQueue();
        var analytics = new AnalyticsService();
        var session = new DiagnosticSession
        {
            Phase = DiagnosticPhase.WaitingForLock,
            SourceName = "a.gif",
            Findings =
            [
                new DiagnosticFinding("Invariant report title", "Invariant evidence")
                {
                    Presentation = new("Diag_AttentionTitle", "Diag_AttentionDetail"),
                },
            ],
        };
        var service = new DiagnosticsSessionService { CurrentForDisplay = session, IsRunning = true };
        var vm = new DiagnosticsViewModel(service, new FakeLockscreenService(), analytics, new LockscreenPreferences());
        try
        {
            Loc.Initialize(Path.Combine(temp.FullName, "language.json"), () => ["en-US"]);
            vm.Attach(dispatcher);
            var heading = vm.Phase;
            var progress = vm.ProgressDescription;
            var finding = vm.Findings.Single().Title;
            vm.Findings.Single().IsExpanded = true;
            Require(vm.CanLock && heading == Loc.Get("Diag_Waiting"), "English waiting phase must offer Lock now");
            var id = session.Id;
            service.Notify();
            Require(dispatcher.Pending == 1, "A real service notification must enqueue a UI refresh");
            Loc.Select("de-DE");
            Require(
                vm.CanLock
                    && vm.Phase != heading
                    && vm.ProgressDescription != progress
                    && vm.Findings.Single().Title != finding
                    && vm.Findings.Single().IsExpanded,
                "Changing language while waiting must preserve Lock now and expansion while refreshing all visible findings and progress"
            );
            dispatcher.Drain();
            Require(
                vm.CanLock
                    && vm.Phase == Loc.Get("Diag_Waiting")
                    && session.Phase == DiagnosticPhase.WaitingForLock
                    && session.Id == id
                    && vm.Findings.Single().IsExpanded,
                "An already-queued callback must render the active language without changing the tracked session"
            );
            Require(
                service.Starts == 0 && service.Stops == 0 && service.Locks == 0 && analytics.Tracked == 0,
                "Neither refresh nor language selection may perform an action or track an event"
            );
            vm.LockNow();
            Require(service.Locks == 1, "One explicit lock command must produce one request");
            service.IsRunning = false;
            session.Phase = DiagnosticPhase.Results;
            service.Notify();
            dispatcher.Drain();
            var output = Path.Combine(temp.FullName, "診断.zip");
            var export = vm.ExportAsync(output);
            Require(!export.IsCompleted && service.Exports == 1, "Export must remain in flight until fake completion");
            Loc.Select("ar");
            service.ExportCompletion.SetResult(output);
            await export;
            Require(
                vm.Notice == Loc.Get("Diag_ReportSaved", Loc.Isolate(output)) && vm.Notice.Contains(output) && !vm.CanLock && vm.CanExport,
                "Completion of an older export must render a new Arabic notice with its original path and correct action availability"
            );
            vm.Detach();
            Loc.Select("fr-FR");
            vm.Attach(dispatcher);
            Require(
                vm.Notice == Loc.Get("Diag_ReportSaved", Loc.Isolate(output))
                    && vm.Findings.Single().IsExpanded
                    && vm.Findings.Single().Title == Loc.Get("Diag_AttentionTitle"),
                "Reattaching a cached page must retain its notice, expansion and session in the new language"
            );
            Require(
                service.Exports == 1 && service.Locks == 1 && analytics.Tracked == 1,
                "Only the explicit export completion may record an analytics outcome"
            );
        }
        finally
        {
            vm.Detach();
            temp.Delete(recursive: true);
        }
    }
}
