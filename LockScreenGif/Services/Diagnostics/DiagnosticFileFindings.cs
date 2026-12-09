using LockscreenGif.Models;
using LockscreenGif.Models.Diagnostics;

namespace LockscreenGif.Services.Diagnostics;

/// <summary>Turns per-file evidence into checks without treating missing or stale evidence as a pass.</summary>
internal static class DiagnosticFileFindings
{
    internal static bool Matches(string? actual, string? expected) =>
        !string.IsNullOrWhiteSpace(expected)
        && !string.IsNullOrWhiteSpace(actual)
        && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    public static DiagnosticFinding Applied(LockscreenApplyResult apply, string? expected)
    {
        var children = apply
            .Files.Select(file =>
            {
                var passed = file.Copied && file.Verified && file.Error is null && Matches(file.Sha256, expected);
                FileDetail detail =
                    passed ? new("Matches the selected GIF.", new("Diag_CopyMatch"))
                    : file.Error is not null ? new(file.Error, new("Diag_CopyError"))
                    : !file.Copied ? new("The image was not copied.", new("Diag_CopyAbsent"))
                    : string.IsNullOrWhiteSpace(expected)
                        ? new("The source hash is unavailable; the copy cannot be verified.", new("Diag_CopyNoHash"))
                    : new("The destination did not verify against the selected GIF.", new("Diag_CopyMismatch"));
                return File(file.Path, detail, passed, expected, file.Sha256);
            })
            .ToList();
        var verified = children.Count(child => child.Severity == "Success");
        var passed = apply.Success && !apply.Cancelled && children.Count > 0 && verified == children.Count;
        return new(
            apply.Cancelled ? "Applying was cancelled"
                : passed ? "Copies verified"
                : "The GIF was not fully applied",
            $"{verified} of {children.Count} destinations matched the selected GIF. "
                + (
                    passed
                        ? "This does not confirm playback."
                        : (apply.Error ?? "Expand to review each image.")
                            + " Inspect the reported apply stage and destination in the report before repeating the test."
                ),
            passed ? "Success" : "Warning"
        )
        {
            Presentation = new(
                apply.Cancelled ? "Diag_ApplyCancelled"
                    : passed ? "Diag_ApplyVerified"
                    : "Diag_ApplyPartial",
                passed ? "Diag_ApplyCountVerified" : "Diag_ApplyCountPartial",
                verified,
                children.Count
            ),
            Children = children,
        };
    }

    public static DiagnosticFinding? AfterUnlock(DiagnosticSession session)
    {
        var snapshot = session.Snapshots.LastOrDefault(item => item.Reason == "AfterUnlock");
        if (snapshot is null || session.ApplyResult is not { Files.Count: > 0 } apply)
        {
            return null;
        }

        var expected = session.Gif?.Sha256;
        var children = apply
            .Files.Select(target =>
            {
                var file = snapshot.Files.LastOrDefault(item => string.Equals(item.Path, target.Path, StringComparison.OrdinalIgnoreCase));
                if (file is null)
                {
                    return File(
                        target.Path,
                        snapshot.Complete
                        && target.VerifiedAt is { } missingBoundary
                        && missingBoundary != default
                        && snapshot.Timestamp >= missingBoundary
                            ? new("The expected image was absent from the final inventory.", new("Diag_FinalMissing"))
                            : new(
                                "Not verified: the final inventory was incomplete or its timing after verification is unavailable.",
                                new("Diag_FinalIncomplete")
                            ),
                        false,
                        expected,
                        null
                    );
                }

                if (!file.Stable || file.Error is not null)
                {
                    return File(
                        target.Path,
                        file.Error is null
                            ? new("The image changed while being read; its contents could not be verified.", new("Diag_ReadUnstable"))
                            : new(file.Error, new("Diag_CopyError")),
                        false,
                        expected,
                        null
                    );
                }

                var fresh =
                    target.VerifiedAt is { } verifiedAt
                    && verifiedAt != default
                    && snapshot.Timestamp >= verifiedAt
                    && file.HashReadAt >= snapshot.Timestamp
                    && file.HashSource.StartsWith("Full read", StringComparison.Ordinal);
                var passed = fresh && Matches(file.Sha256, expected);
                return File(
                    target.Path,
                    !fresh ? new("Not verified: a fresh read after verification and unlocking is required.", new("Diag_FreshNeeded"))
                        : passed ? new("Still matches the selected GIF after unlocking.", new("Diag_FinalMatch"))
                        : string.IsNullOrWhiteSpace(expected)
                            ? new("The source hash is unavailable; no comparison can be made.", new("Diag_FinalNoHash"))
                        : new("The image does not match the selected GIF after unlocking.", new("Diag_FinalMismatch")),
                    passed,
                    expected,
                    file.Sha256
                );
            })
            .ToList();
        var verified = children.Count(child => child.Severity == "Success");
        var complete = snapshot.Complete && session.LockObserved && session.UnlockObserved;
        var passed = complete && verified == children.Count;
        return new(
            passed ? "GIF retained after unlocking" : "Files after unlocking need attention",
            $"{verified} of {children.Count} images freshly verified. "
                + (
                    !complete
                        ? "The inventory or lock/unlock cycle was incomplete."
                        : "File checks do not confirm which image Windows displayed."
                ),
            passed ? "Success" : "Warning"
        )
        {
            Presentation = new(
                passed ? "Diag_RetainedTitle" : "Diag_FinalWarningTitle",
                complete ? "Diag_FinalCountComplete" : "Diag_FinalCountIncomplete",
                verified,
                children.Count
            ),
            Children = children,
        };
    }

    public static List<DiagnosticFinding> Changed(IEnumerable<string> paths, IEnumerable<CacheSnapshot> snapshots, string expected)
    {
        var evidence = snapshots.SelectMany(snapshot => snapshot.Files).ToList();
        return paths
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(path =>
            {
                var file = evidence.LastOrDefault(item =>
                    string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)
                    && item.Stable
                    && item.Error is null
                    && !string.IsNullOrWhiteSpace(item.Sha256)
                    && !Matches(item.Sha256, expected)
                );
                return File(
                    path,
                    new("Different bytes were observed after applying. Windows' use of this image is unknown.", new("Diag_BytesChanged")),
                    false,
                    expected,
                    file?.Sha256
                );
            })
            .ToList();
    }

    internal sealed record FileDetail(string Report, DiagnosticMessage Display);

    public static DiagnosticFinding File(string path, FileDetail detail, bool passed, string? expected, string? actual) =>
        new(
            path,
            detail.Report + $"\nExpected SHA-256: {Value(expected)}\nObserved SHA-256: {Value(actual)}",
            passed ? "Success" : "Warning"
        )
        {
            Presentation = new(null, detail.Display, new DiagnosticMessage("Diag_Hashes", DisplayValue(expected), DisplayValue(actual))),
        };

    private static object DisplayValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? new DiagnosticMessage("Diag_Unavailable") : value;

    private static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? "Unavailable" : value;
}
