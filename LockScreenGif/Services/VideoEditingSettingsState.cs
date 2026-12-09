namespace LockscreenGif.Services;

/// <summary>The visible setting state never overwrites the user's saved decoding preference.</summary>
public sealed record VideoEditingSettingsState(bool IsEnabled, bool IsOn, HardwareDecodingAvailability Availability)
{
    public static VideoEditingSettingsState Create(HardwareDecodingAvailability availability, bool useHardwareDecoding)
    {
        var available = availability == HardwareDecodingAvailability.Available;
        return new(available, available && useHardwareDecoding, availability);
    }
}
