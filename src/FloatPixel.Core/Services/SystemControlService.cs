using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Windows.Devices.Radios;

namespace FloatPixel.Core.Services;

public enum PowerModeKind
{
    Battery,
    Balanced,
    Performance
}

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault);

public sealed record SystemControlSnapshot(
    int VolumePercent,
    bool IsMuted,
    bool IsMicMuted,
    int BrightnessPercent,
    bool BrightnessSupported,
    bool WifiOn,
    string WifiName,
    bool BluetoothOn,
    bool BluetoothAvailable,
    PowerModeKind PowerMode,
    string DefaultSpeakerName,
    IReadOnlyList<AudioDeviceInfo> OutputDevices,
    IReadOnlyList<AudioDeviceInfo> InputDevices,
    int? BatteryPercent = null,
    bool IsCharging = false,
    int? EstimatedMinutes = null,
    string ConnectedBluetoothName = "",
    bool NightLightOn = false,
    int NightLightStrength = 48,
    bool NightLightSupported = false);

public sealed class SystemControlService
{
    // Windows Power Overlay Scheme GUIDs
    private static readonly Guid OverlayBetterBattery = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid OverlayBalanced = Guid.Empty;
    private static readonly Guid OverlayMaxPerf = new("ded574b5-45a0-4f42-8737-46345c09c238");

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActualOverlayScheme(out Guid actualOverlayGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid overlayGuid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    public async Task<SystemControlSnapshot> ReadSnapshotAsync()
    {
        var (vol, muted, speakerName) = ReadEndpointVolume(eDataFlow.eRender);
        var (_, micMuted, _) = ReadEndpointVolume(eDataFlow.eCapture);
        var (bright, brightOk) = ReadDdcBrightness();
        var (wifiOn, wifiName, btOn, btAvail) = await ReadRadiosAsync();
        var powerMode = ReadPowerMode();
        var outputs = EnumerateAudioDevices(eDataFlow.eRender);
        var inputs = EnumerateAudioDevices(eDataFlow.eCapture);
        var (batPct, charging, estMin) = ReadBatteryStatus();
        string btConnected = btOn ? (WindowsRadioControlHelper.ReadConnectedBluetoothName() ?? string.Empty) : string.Empty;
        var night = WindowsRadioControlHelper.ReadNightLightState();

        return new SystemControlSnapshot(
            vol, muted, micMuted,
            bright, brightOk,
            wifiOn, wifiName,
            btOn, btAvail,
            powerMode,
            speakerName,
            outputs, inputs,
            batPct, charging, estMin,
            btConnected,
            night.IsOn,
            night.StrengthPercent,
            night.IsSupported);
    }

    public Task<IReadOnlyList<WifiNetworkInfo>> ScanWifiNetworksAsync(bool forceScan = true)
        => WindowsRadioControlHelper.ScanWifiNetworksAsync(forceScan);

    public Task<bool> ConnectWifiAsync(string ssid, string? passphrase = null)
        => WindowsRadioControlHelper.ConnectWifiAsync(ssid, passphrase);

    public Task<bool> DisconnectWifiAsync()
        => WindowsRadioControlHelper.DisconnectWifiAsync();

    public Task<IReadOnlyList<BluetoothDeviceItem>> ListBluetoothDevicesAsync(bool includeDiscoverable = false)
        => WindowsRadioControlHelper.ListBluetoothDevicesAsync(includeDiscoverable);

    public Task<(bool Ok, string? Note)> SetBluetoothDeviceConnectedAsync(BluetoothDeviceItem device, bool connect)
        => WindowsRadioControlHelper.SetBluetoothDeviceConnectedAsync(device, connect);

    public bool ToggleNightLight() => WindowsRadioControlHelper.ToggleNightLight();

    public bool SetNightLightEnabled(bool enable) => WindowsRadioControlHelper.SetNightLightEnabled(enable);

    public bool SetNightLightStrength(int strengthPercent, bool autoEnable = false)
        => WindowsRadioControlHelper.SetNightLightStrength(strengthPercent, autoEnable);

    private int _pendingNightLight = -1;
    private int _nightLightWorkerRunning;

    public void SetNightLightStrengthQueued(int percent, bool autoEnable = true)
    {
        Interlocked.Exchange(ref _pendingNightLight, Math.Clamp(percent, 0, 100));
        if (Interlocked.CompareExchange(ref _nightLightWorkerRunning, 1, 0) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        int next = Interlocked.Exchange(ref _pendingNightLight, -1);
                        if (next < 0) break;
                        SetNightLightStrength(next, autoEnable);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _nightLightWorkerRunning, 0);
                    if (Volatile.Read(ref _pendingNightLight) >= 0)
                    {
                        SetNightLightStrengthQueued(Volatile.Read(ref _pendingNightLight), autoEnable);
                    }
                }
            });
        }
    }

    public bool SetDefaultOutputDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClientComObject();
            try
            {
                int hrConsole = policy.SetDefaultEndpoint(deviceId, eRole.eConsole);
                int hrMedia = policy.SetDefaultEndpoint(deviceId, eRole.eMultimedia);
                int hrComms = policy.SetDefaultEndpoint(deviceId, eRole.eCommunications);
                return hrConsole == 0 || hrMedia == 0 || hrComms == 0;
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
        }
        catch
        {
            return false;
        }
    }

    public bool SetDefaultOutputDeviceByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var devices = EnumerateAudioDevices(eDataFlow.eRender);
        var match = devices.FirstOrDefault(d => string.Equals(d.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                 ?? devices.FirstOrDefault(d => d.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase));
        return match is not null && SetDefaultOutputDevice(match.Id);
    }

    public void SetVolumePercent(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        WithEndpointVolume(eDataFlow.eRender, ep =>
        {
            var guid = Guid.Empty;
            ep.SetMasterVolumeLevelScalar(percent / 100f, ref guid);
        });
    }

    public void ToggleSpeakerMute()
    {
        WithEndpointVolume(eDataFlow.eRender, ep =>
        {
            ep.GetMute(out bool muted);
            var guid = Guid.Empty;
            ep.SetMute(!muted, ref guid);
        });
    }

    public void ToggleMicMute()
    {
        WithEndpointVolume(eDataFlow.eCapture, ep =>
        {
            ep.GetMute(out bool muted);
            var guid = Guid.Empty;
            ep.SetMute(!muted, ref guid);
        });
    }

    private int _pendingBrightness = -1;
    private int _brightnessWorkerRunning;
    private int _pendingVolume = -1;
    private int _volumeWorkerRunning;

    public void SetBrightnessQueued(int percent)
    {
        Interlocked.Exchange(ref _pendingBrightness, Math.Clamp(percent, 0, 100));
        if (Interlocked.CompareExchange(ref _brightnessWorkerRunning, 1, 0) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        int next = Interlocked.Exchange(ref _pendingBrightness, -1);
                        if (next < 0) break;
                        SetBrightnessPercent(next);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _brightnessWorkerRunning, 0);
                    if (Volatile.Read(ref _pendingBrightness) >= 0)
                    {
                        SetBrightnessQueued(Volatile.Read(ref _pendingBrightness));
                    }
                }
            });
        }
    }

    public void SetVolumeQueued(int percent)
    {
        Interlocked.Exchange(ref _pendingVolume, Math.Clamp(percent, 0, 100));
        if (Interlocked.CompareExchange(ref _volumeWorkerRunning, 1, 0) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        int next = Interlocked.Exchange(ref _pendingVolume, -1);
                        if (next < 0) break;
                        SetVolumePercent(next);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _volumeWorkerRunning, 0);
                    if (Volatile.Read(ref _pendingVolume) >= 0)
                    {
                        SetVolumeQueued(Volatile.Read(ref _pendingVolume));
                    }
                }
            });
        }
    }

    public void SetBrightnessPercent(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        try
        {
            var hMon = MonitorFromPoint(new POINT { X = 10, Y = 10 }, 2);
            if (hMon == IntPtr.Zero) return;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0) return;

            var mons = new PHYSICAL_MONITOR[count];
            if (GetPhysicalMonitorsFromHMONITOR(hMon, count, mons))
            {
                try
                {
                    if (GetMonitorBrightness(mons[0].hPhysicalMonitor, out uint min, out _, out uint max) && max > min)
                    {
                        uint target = min + (uint)Math.Round((max - min) * (percent / 100.0));
                        SetMonitorBrightness(mons[0].hPhysicalMonitor, target);
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, mons);
                }
            }
        }
        catch { }
    }

    public void SetPowerMode(PowerModeKind mode)
    {
        try
        {
            var guid = mode switch
            {
                PowerModeKind.Battery => OverlayBetterBattery,
                PowerModeKind.Performance => OverlayMaxPerf,
                _ => OverlayBalanced
            };
            PowerSetActiveOverlayScheme(guid);
        }
        catch { }
    }

    public async Task ToggleRadioAsync(RadioKind kind)
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var target = radios.FirstOrDefault(r => r.Kind == kind);
            if (target is not null)
            {
                var next = target.State == RadioState.On ? RadioState.Off : RadioState.On;
                await target.SetStateAsync(next);
            }
        }
        catch { }
    }

    private static (int percent, bool ok) ReadDdcBrightness()
    {
        try
        {
            var hMon = MonitorFromPoint(new POINT { X = 10, Y = 10 }, 2);
            if (hMon == IntPtr.Zero) return (100, false);
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0) return (100, false);

            var mons = new PHYSICAL_MONITOR[count];
            if (GetPhysicalMonitorsFromHMONITOR(hMon, count, mons))
            {
                try
                {
                    if (GetMonitorBrightness(mons[0].hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
                    {
                        int pct = (int)Math.Round((cur - min) * 100.0 / (max - min));
                        return (Math.Clamp(pct, 0, 100), true);
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, mons);
                }
            }
        }
        catch { }
        return (100, false);
    }

    private static async Task<(bool wifiOn, string wifiName, bool btOn, bool btAvail)> ReadRadiosAsync()
    {
        bool wifiOn = NetworkInterface.GetAllNetworkInterfaces()
            .Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && n.OperationalStatus == OperationalStatus.Up);
        string wifiName = wifiOn ? "On" : "Off";
        bool btOn = false;
        bool btAvail = false;

        try
        {
            var radios = await Radio.GetRadiosAsync();
            var wifiRadio = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
            if (wifiRadio is not null)
            {
                wifiOn = wifiRadio.State == RadioState.On;
                wifiName = wifiOn
                    ? (WindowsRadioControlHelper.GetConnectedWifiSsid() ?? "Not connected")
                    : "Off";
            }
            else if (wifiOn)
            {
                wifiName = WindowsRadioControlHelper.GetConnectedWifiSsid() ?? "On";
            }
            var btRadio = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (btRadio is not null)
            {
                btAvail = true;
                btOn = btRadio.State == RadioState.On;
            }
        }
        catch { }

        return (wifiOn, wifiName, btOn, btAvail);
    }

    private static PowerModeKind ReadPowerMode()
    {
        try
        {
            if (PowerGetActualOverlayScheme(out var guid) == 0)
            {
                if (guid == OverlayBetterBattery) return PowerModeKind.Battery;
                if (guid == OverlayMaxPerf) return PowerModeKind.Performance;
            }
        }
        catch { }
        return PowerModeKind.Balanced;
    }

    // --- CoreAudio COM Interop ---
    private enum eDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    private enum eRole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(eDataFlow dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        int GetDefaultAudioEndpoint(eDataFlow dataFlow, eRole role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        int GetCount(out uint pcDevices);
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p1;
        public IntPtr p2;
    }

    private static PROPERTYKEY PKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 14
    };

    private static (int volume, bool muted, string deviceName) ReadEndpointVolume(eDataFlow flow)
    {
        int vol = 50;
        bool muted = false;
        string name = flow == eDataFlow.eRender ? "Speakers" : "Microphone";

        WithDevice(flow, dev =>
        {
            name = ReadFriendlyName(dev) ?? name;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var obj) == 0 && obj is IAudioEndpointVolume ep)
            {
                ep.GetMasterVolumeLevelScalar(out float scalar);
                ep.GetMute(out muted);
                vol = (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100f);
                Marshal.ReleaseComObject(ep);
            }
        });

        return (vol, muted, name);
    }

    private static void WithEndpointVolume(eDataFlow flow, Action<IAudioEndpointVolume> action)
    {
        WithDevice(flow, dev =>
        {
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var obj) == 0 && obj is IAudioEndpointVolume ep)
            {
                try { action(ep); }
                finally { Marshal.ReleaseComObject(ep); }
            }
        });
    }

    private static void WithDevice(eDataFlow flow, Action<IMMDevice> action)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(flow, eRole.eMultimedia, out var dev) == 0 && dev is not null)
                {
                    try { action(dev); }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch { }
    }

    private static IReadOnlyList<AudioDeviceInfo> EnumerateAudioDevices(eDataFlow flow)
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try
            {
                string? defaultId = null;
                if (enumerator.GetDefaultAudioEndpoint(flow, eRole.eMultimedia, out var defDev) == 0 && defDev is not null)
                {
                    defDev.GetId(out defaultId);
                    Marshal.ReleaseComObject(defDev);
                }

                if (enumerator.EnumAudioEndpoints(flow, 1 /* DEVICE_STATE_ACTIVE */, out var col) == 0 && col is not null)
                {
                    col.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        if (col.Item(i, out var dev) == 0 && dev is not null)
                        {
                            dev.GetId(out var id);
                            var name = ReadFriendlyName(dev) ?? "Audio Device";
                            list.Add(new AudioDeviceInfo(id, name, string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)));
                            Marshal.ReleaseComObject(dev);
                        }
                    }
                    Marshal.ReleaseComObject(col);
                }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch { }
        return list;
    }

    private static string? ReadFriendlyName(IMMDevice dev)
    {
        try
        {
            if (dev.OpenPropertyStore(0, out var store) == 0 && store is not null)
            {
                try
                {
                    if (store.GetValue(ref PKEY_Device_FriendlyName, out var pv) == 0 && pv.vt == 31 && pv.p1 != IntPtr.Zero)
                    {
                        return Marshal.PtrToStringUni(pv.p1);
                    }
                }
                finally { Marshal.ReleaseComObject(store); }
            }
        }
        catch { }
        return null;
    }

    private static (int? batteryPercent, bool isCharging, int? estimatedMinutes) ReadBatteryStatus()
    {
        try
        {
            if (GetSystemPowerStatus(out var pwr))
            {
                bool noBattery = (pwr.BatteryFlag & 128) != 0;
                int? pct = (!noBattery && pwr.BatteryLifePercent <= 100) ? pwr.BatteryLifePercent : null;
                bool charging = pwr.ACLineStatus == 1 || (pwr.BatteryFlag & 8) != 0;
                int? estMin = (!noBattery && !charging && pwr.BatteryLifeTime > 0)
                    ? (int)Math.Round(pwr.BatteryLifeTime / 60.0)
                    : null;
                return (pct, charging, estMin);
            }
        }
        catch { }
        return (null, false, null);
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClientComObject { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bFxStore, IntPtr key, IntPtr pv);
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bFxStore, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, eRole role);
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
    }
}
