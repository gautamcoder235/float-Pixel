using Microsoft.Win32;

namespace FloatPixel.Core.Services;

public readonly record struct PrivacySensorState(
    bool MicrophoneActive,
    bool CameraActive,
    string? ActiveAppName)
{
    public bool AnyActive => MicrophoneActive || CameraActive;
}

/// <summary>
/// Monitors Windows CapabilityAccessManager ConsentStore registry keys to detect
/// live microphone or webcam capture without polling media drivers directly.
/// </summary>
public sealed class PrivacySensorService
{
    private const string ConsentRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    private PrivacySensorState _lastState;

    public PrivacySensorState CurrentState => _lastState;

    public bool Poll(out PrivacySensorState state)
    {
        var micApp = FindActiveConsumer("microphone");
        var camApp = FindActiveConsumer("webcam");

        state = new PrivacySensorState(
            MicrophoneActive: micApp is not null,
            CameraActive: camApp is not null,
            ActiveAppName: camApp ?? micApp);

        bool changed = state != _lastState;
        _lastState = state;
        return changed;
    }

    private static string? FindActiveConsumer(string capability)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey($@"{ConsentRoot}\{capability}", writable: false);
            if (root is null) return null;

            foreach (var subKeyName in root.GetSubKeyNames())
            {
                if (string.Equals(subKeyName, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var np = root.OpenSubKey(subKeyName, writable: false);
                    if (np is null) continue;
                    foreach (var npName in np.GetSubKeyNames())
                    {
                        using var appKey = np.OpenSubKey(npName, writable: false);
                        if (IsActiveConsentKey(appKey))
                        {
                            return FormatConsumerName(npName);
                        }
                    }
                    continue;
                }

                using var packagedKey = root.OpenSubKey(subKeyName, writable: false);
                if (IsActiveConsentKey(packagedKey))
                {
                    return FormatConsumerName(subKeyName);
                }
            }
        }
        catch
        {
            // Consent keys may be unavailable on restricted profiles
        }

        return null;
    }

    private static bool IsActiveConsentKey(RegistryKey? key)
    {
        if (key is null) return false;
        var startObj = key.GetValue("LastUsedTimeStart");
        var stopObj = key.GetValue("LastUsedTimeStop");
        if (startObj is null || stopObj is null) return false;

        try
        {
            long start = Convert.ToInt64(startObj);
            long stop = Convert.ToInt64(stopObj);
            return start > 0 && stop == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string FormatConsumerName(string rawKeyName)
    {
        if (string.IsNullOrWhiteSpace(rawKeyName)) return "App";
        var cleaned = rawKeyName.Replace('#', '\\');
        var fileName = Path.GetFileNameWithoutExtension(cleaned);
        if (!string.IsNullOrWhiteSpace(fileName)) return fileName;

        int underscore = rawKeyName.IndexOf('_');
        return underscore > 0 ? rawKeyName[..underscore] : rawKeyName;
    }
}
