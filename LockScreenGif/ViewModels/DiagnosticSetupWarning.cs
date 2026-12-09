using LockscreenGif.Localization;
using LockscreenGif.Models.Diagnostics;

namespace LockscreenGif.ViewModels;

/// <summary>Explains a preparation problem without exposing internal readiness states.</summary>
public sealed record DiagnosticSetupWarning(string Title, string Message)
{
    public static DiagnosticSetupWarning? FromCheck(DiagnosticCheck check)
    {
        if (check.Status is not ("Unavailable" or "Attention" or "Failed"))
        {
            return null;
        }

        return check.Name switch
        {
            "Session monitoring" => new(Loc.Get("Diag_NoSession"), Loc.Get("Diag_NoSessionHelp")),
            "Display-power monitoring" => new(Loc.Get("Diag_NoPower"), Loc.Get("Diag_NoPowerHelp")),
            "Cache inventory" => new(Loc.Get("Diag_NoCache"), Loc.Get("Diag_NoCacheHelp")),
            // Source selection already has an explanation next to its controls.
            // Trace availability is established during the test and appears in Findings.
            _ => null,
        };
    }
}
