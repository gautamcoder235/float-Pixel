using System.Runtime.InteropServices;

namespace FloatPixel.Core.Services;

public sealed record LockKeyChange(string KeyName, bool IsActive);

/// <summary>
/// Tracks Caps Lock / Num Lock toggle state transitions and low-battery / AC-power
/// changes so Float Pixel can raise lightweight HUDs without polling heavy APIs.
/// </summary>
public sealed class InputEventService
{
    private const int VK_CAPITAL = 0x14;
    private const int VK_NUMLOCK = 0x90;

    private bool? _lastCapsLock;
    private bool? _lastNumLock;
    private bool? _lastCharging;
    private bool _lowBatteryNotified;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    public IReadOnlyList<LockKeyChange> PollLockKeys()
    {
        var changes = new List<LockKeyChange>();

        bool caps = (GetKeyState(VK_CAPITAL) & 0x0001) != 0;
        bool num = (GetKeyState(VK_NUMLOCK) & 0x0001) != 0;

        if (_lastCapsLock.HasValue && _lastCapsLock.Value != caps)
        {
            changes.Add(new LockKeyChange("Caps Lock", caps));
        }
        if (_lastNumLock.HasValue && _lastNumLock.Value != num)
        {
            changes.Add(new LockKeyChange("Num Lock", num));
        }

        _lastCapsLock = caps;
        _lastNumLock = num;
        return changes;
    }

    public (bool? ChargingChangedTo, bool LowBatteryTriggered) PollBatteryEvents(int? batteryPercent, bool isCharging)
    {
        bool? chargingChanged = null;
        bool lowTriggered = false;

        if (batteryPercent.HasValue)
        {
            if (_lastCharging.HasValue && _lastCharging.Value != isCharging)
            {
                chargingChanged = isCharging;
            }
            _lastCharging = isCharging;

            if (!isCharging && batteryPercent.Value <= 20 && !_lowBatteryNotified)
            {
                _lowBatteryNotified = true;
                lowTriggered = true;
            }
            else if (isCharging || batteryPercent.Value > 25)
            {
                _lowBatteryNotified = false;
            }
        }

        return (chargingChanged, lowTriggered);
    }
}
