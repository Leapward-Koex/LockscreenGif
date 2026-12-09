using System.Text.Json;
using LockscreenGif.Models.Diagnostics;
using LockscreenGif.Services.Diagnostics;
using LockscreenGif.ViewModels;

namespace LockscreenGif.Localization
{
    // Keep this portable harness independent of WinUI. Make keys and arguments visible
    // so a missed translation or accidental reuse of report text is observable.
    internal static class Loc
    {
        internal static string Prefix { get; set; } = "";

        public static string Get(string key, params object?[] arguments) => Prefix + key + string.Join(" ", arguments);

        public static string Isolate(string value) => value;
    }
}

namespace Diagnostics.Tests
{
    internal static class DiagnosticLocalizationTests
    {
        public static void Run()
        {
            var session = new DiagnosticSession
            {
                Phase = DiagnosticPhase.WaitingForLock,
                Error = "Technical error in exported evidence",
                MonitoringComplete = false,
                Gif = new() { FrameCount = 1 },
            };
            session.Findings = DiagnosticAnalyzer.Analyze(session);
            var recorder = new DiagnosticRecorder(session);
            var snapshot = recorder.Snapshot(false);
            var report = JsonSerializer.Serialize(recorder.Snapshot());
            Program.Check(
                snapshot.Phase == DiagnosticPhase.WaitingForLock
                    && snapshot.Findings.All(finding => finding.Presentation is not null)
                    && report.Contains(session.Error)
                    && !report.Contains("Diag_")
                    && !report.Contains("Presentation"),
                "Display snapshots retain message descriptors while exports keep invariant evidence only"
            );
            try
            {
                var original = new DiagnosticFindingViewModel(snapshot.Findings[0]) { IsExpanded = true };
                LockscreenGif.Localization.Loc.Prefix = "pseudo:";
                var translated = new DiagnosticFindingViewModel(snapshot.Findings[0]);
                Program.Check(
                    translated.Title == "pseudo:Diag_AttentionTitle"
                        && translated.Detail == "pseudo:Diag_AttentionDetail"
                        && translated.StatusDescription == "pseudo:Diag_NeedsAttention"
                        && translated.StableKey == original.StableKey
                        && translated.WarningVisibility == original.WarningVisibility
                        && translated.Title != original.Title
                        && report == JsonSerializer.Serialize(recorder.Snapshot()),
                    "Changing the presentation preserves grouping, phase, severity and raw evidence"
                );
                var nested = DiagnosticFindingViewModel.Render(
                    new("Diag_ReadBy", new DiagnosticMessage("Diag_Identity", "reader.exe", 8, 3, 2))
                );
                Program.Check(
                    nested.Contains("pseudo:Diag_ReadBy") && nested.Contains("pseudo:Diag_Identity") && nested.Contains("reader.exe"),
                    "Nested process details render in the active language with executable names unchanged"
                );
            }
            finally
            {
                LockscreenGif.Localization.Loc.Prefix = "";
            }
        }
    }
}
