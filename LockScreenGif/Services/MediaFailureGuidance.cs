using System.Runtime.InteropServices;
using LockscreenGif.Services.Analytics;

namespace LockscreenGif.Services;

internal static class MediaFailureGuidance
{
    // Recovery only replaces the Windows decoder. Access and policy failures need
    // to remain visible, and cancellation must never start another decoder.
    public static bool CanUseVideoFallback(Exception exception) =>
        exception is COMException or InvalidDataException or TimeoutException
        && AnalyticsProperties.ClassifyError(exception)
            is AnalyticsErrorKind.CodecMissing
                or AnalyticsErrorKind.NativeFailure
                or AnalyticsErrorKind.InvalidMedia
                or AnalyticsErrorKind.Timeout;

    // Keep the key until presentation so a cached warning follows the active UI language.
    public static string MessageKey(Exception exception, string fallback, string missingCodecKey = "Main_MediaCodec") =>
        AnalyticsProperties.ClassifyError(exception) switch
        {
            AnalyticsErrorKind.SecurityPolicyBlocked => "Main_MediaSecurity",
            AnalyticsErrorKind.CodecMissing => missingCodecKey,
            AnalyticsErrorKind.PermissionDenied => "Main_MediaAccess",
            AnalyticsErrorKind.DiskFull => "Main_MediaDisk",
            AnalyticsErrorKind.OutOfMemory => "Main_MediaMemory",
            _ => fallback,
        };
}
