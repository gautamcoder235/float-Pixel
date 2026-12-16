using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace FloatPixel.Core.Services;

public sealed record WifiNetworkInfo(
    string Ssid,
    int SignalPercent,
    bool IsSecured,
    bool IsConnected,
    bool HasProfile,
    string ProfileName);

public sealed record BluetoothDeviceItem(
    string Id,
    string Name,
    ulong Address,
    bool IsConnected,
    bool IsPaired,
    string Category);

public sealed record NightLightState(
    bool IsOn,
    int StrengthPercent,
    bool IsSupported);

/// <summary>
/// Direct Windows CloudStore Night Light, WlanApi Wi-Fi, and Bluetooth device control helpers.
/// </summary>
public static class WindowsRadioControlHelper
{
    private const string NightLightStateSubKey =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    private const string NightLightSettingsSubKey =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.settings\windows.data.bluelightreduction.settings";

    private const uint WlanAvailableNetworkConnected = 0x00000001;
    private const uint WlanAvailableNetworkHasProfile = 0x00000002;

    private static readonly Guid KsPropSetIdBtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    private const uint IoCtlKsProperty = 0x002F0003;
    private const uint KsPropertyTypeGet = 0x00000001;
    private const uint KsPropertyOneShotReconnect = 0;
    private const uint KsPropertyOneShotDisconnect = 1;

    private static readonly Guid[] BluetoothAudioControlInterfaceGuids =
    [
        new("0000110B-0000-1000-8000-00805F9B34FB"), // Audio Sink (A2DP)
        new("0000111E-0000-1000-8000-00805F9B34FB"), // Handsfree (HFP)
        new("6994AD04-93EF-11D0-A3CC-00A0C9223196"), // KSCATEGORY_AUDIO
        new("E630310C-1733-42BB-9847-7E45D1A27490"), // BthA2dp Control
        new("EE39CC43-D390-49CB-A3F2-5F221581E91F")  // BthHfp/A2DP Control
    ];

    public static NightLightState ReadNightLightState()
    {
        try
        {
            using var stateKey = Registry.CurrentUser.OpenSubKey(NightLightStateSubKey, writable: false);
            var stateData = stateKey?.GetValue("Data") as byte[];
            bool supported = stateData is { Length: >= 25 };
            bool isOn = IsNightLightEnabled(stateData);

            int strength = 48;
            using var settingsKey = Registry.CurrentUser.OpenSubKey(NightLightSettingsSubKey, writable: false);
            if (settingsKey?.GetValue("Data") is byte[] settingsData)
            {
                strength = ReadNightLightStrengthPercent(settingsData);
            }

            return new NightLightState(isOn, strength, supported);
        }
        catch
        {
            return new NightLightState(false, 48, false);
        }
    }

    public static bool ToggleNightLight()
    {
        var cur = ReadNightLightState();
        return SetNightLightEnabled(!cur.IsOn);
    }

    public static bool SetNightLightEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(NightLightStateSubKey, writable: true);
            if (key?.GetValue("Data") is not byte[] current) return false;

            var next = BuildNightLightStateBytes(current, enable);
            if (next is null) return true;

            key.SetValue("Data", next, RegistryValueKind.Binary);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static long _lastCloudStoreTimestamp;

    public static bool SetNightLightStrength(int strengthPercent, bool autoEnable = false)
    {
        try
        {
            if (autoEnable && !ReadNightLightState().IsOn)
            {
                SetNightLightEnabled(true);
            }

            using var key = Registry.CurrentUser.OpenSubKey(NightLightSettingsSubKey, writable: true);
            if (key?.GetValue("Data") is not byte[] current) return false;

            var next = BuildNightLightSettingsBytes(current, strengthPercent);
            if (next is null) return false;

            key.SetValue("Data", next, RegistryValueKind.Binary);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsNightLightEnabled(byte[]? data)
    {
        return data is { Length: >= 25 }
            && data[23] == 0x10
            && data[24] == 0x00;
    }

    public static byte[]? BuildNightLightStateBytes(byte[] current, bool enable)
    {
        if (current.Length < 25) return null;
        bool currentlyEnabled = IsNightLightEnabled(current);
        if (currentlyEnabled == enable) return null;

        byte[] next;
        if (enable)
        {
            next = new byte[current.Length + 2];
            Array.Copy(current, 0, next, 0, 23);
            next[23] = 0x10;
            next[24] = 0x00;
            Array.Copy(current, 23, next, 25, current.Length - 23);
            next[18] = (byte)Math.Min(255, current[18] + 2);
        }
        else
        {
            next = new byte[current.Length - 2];
            Array.Copy(current, 0, next, 0, 23);
            Array.Copy(current, 25, next, 23, current.Length - 25);
            next[18] = (byte)Math.Max(0, current[18] - 2);
        }

        BumpCloudStoreTimestamp(next);
        return next;
    }

    public static int ReadNightLightStrengthPercent(byte[] data)
    {
        int idx = FindKelvinTagIndex(data);
        if (idx < 0 || idx + 2 >= data.Length) return 48;

        int kelvin = (data[idx + 2] & 0x80) != 0 && idx + 3 < data.Length
            ? (data[idx + 2] & 0x7F) | ((data[idx + 3] & 0x7F) << 7)
            : data[idx + 2];

        kelvin = Math.Clamp(kelvin, 1200, 6500);
        return Math.Clamp((int)Math.Round((6500.0 - kelvin) / 53.0), 0, 100);
    }

    public static byte[]? BuildNightLightSettingsBytes(byte[] current, int strengthPercent)
    {
        if (current.Length < 22) return null;
        int idx = FindKelvinTagIndex(current);
        if (idx < 0 || idx + 2 >= current.Length) return null;

        int existingVarintLen = (current[idx + 2] & 0x80) != 0 && idx + 3 < current.Length ? 2 : 1;
        int kelvin = Math.Clamp((int)Math.Round(6500.0 - Math.Clamp(strengthPercent, 0, 100) * 53.0), 1200, 6500);

        byte[] encoded = kelvin >= 128
            ? [(byte)((kelvin & 0x7F) | 0x80), (byte)(kelvin >> 7)]
            : [(byte)kelvin];

        int delta = encoded.Length - existingVarintLen;
        var next = new byte[current.Length + delta];
        Array.Copy(current, 0, next, 0, idx + 2);
        Array.Copy(encoded, 0, next, idx + 2, encoded.Length);
        Array.Copy(current, idx + 2 + existingVarintLen, next, idx + 2 + encoded.Length, current.Length - (idx + 2 + existingVarintLen));

        if (delta != 0)
        {
            next[18] = (byte)Math.Clamp(current[18] + delta, 0, 255);
        }

        BumpCloudStoreTimestamp(next);
        return next;
    }

    private static int FindKelvinTagIndex(byte[] data)
    {
        for (int i = 19; i < data.Length - 2; i++)
        {
            if (data[i] == 0xCF && data[i + 1] == 0x28)
            {
                return i;
            }
        }
        return -1;
    }

    private static void BumpCloudStoreTimestamp(byte[] buffer)
    {
        if (buffer.Length < 15) return;

        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long prev, nextTs;
        do
        {
            prev = Volatile.Read(ref _lastCloudStoreTimestamp);
            nextTs = Math.Max(nowUnix, prev + 1);
        }
        while (Interlocked.CompareExchange(ref _lastCloudStoreTimestamp, nextTs, prev) != prev);

        // Windows CloudStore stores a 5-byte LEB128 Unix epoch timestamp at bytes [10..14].
        ulong v = (ulong)nextTs;
        for (int i = 0; i < 5; i++)
        {
            byte chunk = (byte)(v & 0x7F);
            v >>= 7;
            buffer[10 + i] = i < 4 ? (byte)(chunk | 0x80) : chunk;
        }
    }

    public static string? GetConnectedWifiSsid()
    {
        var list = ListWifiNetworks();
        return list.FirstOrDefault(w => w.IsConnected)?.Ssid;
    }

    public static async Task<IReadOnlyList<WifiNetworkInfo>> ScanWifiNetworksAsync(bool forceScan = true)
    {
        if (forceScan)
        {
            TryTriggerWlanScan();
            await Task.Delay(320).ConfigureAwait(false);
        }
        return ListWifiNetworks();
    }

    public static IReadOnlyList<WifiNetworkInfo> ListWifiNetworks()
    {
        var results = new Dictionary<string, WifiNetworkInfo>(StringComparer.Ordinal);
        IntPtr client = IntPtr.Zero;
        IntPtr ifaceList = IntPtr.Zero;

        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out client) != 0) return [];
            if (WlanEnumInterfaces(client, IntPtr.Zero, out ifaceList) != 0 || ifaceList == IntPtr.Zero) return [];

            int ifaceCount = Marshal.ReadInt32(ifaceList);
            if (ifaceCount <= 0) return [];

            var ifaceInfo = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ifaceList + 8);
            var guid = ifaceInfo.InterfaceGuid;

            if (WlanGetAvailableNetworkList(client, ref guid, 0, IntPtr.Zero, out IntPtr netList) != 0 || netList == IntPtr.Zero)
            {
                return [];
            }

            try
            {
                int netCount = Marshal.ReadInt32(netList);
                int structSize = Marshal.SizeOf<WLAN_AVAILABLE_NETWORK>();
                IntPtr cur = netList + 8;

                for (int i = 0; i < netCount; i++)
                {
                    var net = Marshal.PtrToStructure<WLAN_AVAILABLE_NETWORK>(cur);
                    cur += structSize;

                    int ssidLen = (int)Math.Min(net.dot11Ssid.uSSIDLength, 32u);
                    if (ssidLen <= 0 || net.dot11Ssid.ucSSID is null) continue;

                    string ssid = Encoding.UTF8.GetString(net.dot11Ssid.ucSSID, 0, ssidLen).Trim('\0');
                    if (string.IsNullOrWhiteSpace(ssid)) continue;

                    bool connected = (net.dwFlags & WlanAvailableNetworkConnected) != 0;
                    bool hasProfile = (net.dwFlags & WlanAvailableNetworkHasProfile) != 0 || !string.IsNullOrWhiteSpace(net.strProfileName);
                    int signal = (int)Math.Clamp(net.wlanSignalQuality, 0u, 100u);
                    bool secured = net.bSecurityEnabled != 0;
                    string profileName = string.IsNullOrWhiteSpace(net.strProfileName) ? ssid : net.strProfileName;

                    if (results.TryGetValue(ssid, out var existing))
                    {
                        bool keepConnected = existing.IsConnected || connected;
                        bool keepProfile = existing.HasProfile || hasProfile;
                        int maxSig = Math.Max(existing.SignalPercent, signal);
                        string bestProfile = connected ? profileName : (existing.HasProfile ? existing.ProfileName : profileName);
                        results[ssid] = new WifiNetworkInfo(ssid, maxSig, secured || existing.IsSecured, keepConnected, keepProfile, bestProfile);
                    }
                    else
                    {
                        results[ssid] = new WifiNetworkInfo(ssid, signal, secured, connected, hasProfile, profileName);
                    }
                }
            }
            finally
            {
                WlanFreeMemory(netList);
            }
        }
        catch
        {
        }
        finally
        {
            if (ifaceList != IntPtr.Zero) WlanFreeMemory(ifaceList);
            if (client != IntPtr.Zero) WlanCloseHandle(client, IntPtr.Zero);
        }

        return results.Values
            .OrderByDescending(w => w.IsConnected)
            .ThenByDescending(w => w.HasProfile)
            .ThenByDescending(w => w.SignalPercent)
            .ToList();
    }

    public static Task<bool> ConnectWifiAsync(string ssid, string? passphrase = null) => Task.Run(() =>
    {
        if (string.IsNullOrWhiteSpace(ssid)) return false;

        IntPtr client = IntPtr.Zero;
        IntPtr ifaceList = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out client) != 0) return false;
            if (WlanEnumInterfaces(client, IntPtr.Zero, out ifaceList) != 0 || ifaceList == IntPtr.Zero) return false;

            int ifaceCount = Marshal.ReadInt32(ifaceList);
            if (ifaceCount <= 0) return false;
            var guid = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ifaceList + 8).InterfaceGuid;

            string profileName = ssid;
            if (passphrase is not null)
            {
                string profileXml = BuildWifiProfileXml(ssid, passphrase);
                uint setErr = WlanSetProfile(client, ref guid, 0, profileXml, null, true, IntPtr.Zero, out _);
                if (setErr != 0) return false;
            }
            else
            {
                var existing = ListWifiNetworks().FirstOrDefault(w => string.Equals(w.Ssid, ssid, StringComparison.Ordinal));
                if (existing is not null)
                {
                    if (!existing.HasProfile && !existing.IsSecured)
                    {
                        string openXml = BuildWifiProfileXml(ssid, null);
                        uint setErr = WlanSetProfile(client, ref guid, 0, openXml, null, true, IntPtr.Zero, out _);
                        if (setErr != 0) return false;
                    }
                    else if (!string.IsNullOrWhiteSpace(existing.ProfileName))
                    {
                        profileName = existing.ProfileName;
                    }
                }
            }

            var connParams = new WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = 0, // wlan_connection_mode_profile
                strProfile = profileName,
                pDot11Ssid = IntPtr.Zero,
                pDesiredBssidList = IntPtr.Zero,
                dot11BssType = 1, // infrastructure
                dwFlags = 0
            };

            return WlanConnect(client, ref guid, ref connParams, IntPtr.Zero) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (ifaceList != IntPtr.Zero) WlanFreeMemory(ifaceList);
            if (client != IntPtr.Zero) WlanCloseHandle(client, IntPtr.Zero);
        }
    });

    public static Task<bool> DisconnectWifiAsync() => Task.Run(() =>
    {
        IntPtr client = IntPtr.Zero;
        IntPtr ifaceList = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out client) != 0) return false;
            if (WlanEnumInterfaces(client, IntPtr.Zero, out ifaceList) != 0 || ifaceList == IntPtr.Zero) return false;
            if (Marshal.ReadInt32(ifaceList) <= 0) return false;

            var guid = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ifaceList + 8).InterfaceGuid;
            return WlanDisconnect(client, ref guid, IntPtr.Zero) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (ifaceList != IntPtr.Zero) WlanFreeMemory(ifaceList);
            if (client != IntPtr.Zero) WlanCloseHandle(client, IntPtr.Zero);
        }
    });

    public static string? ReadConnectedBluetoothName()
    {
        try
        {
            var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                fReturnAuthenticated = true,
                fReturnRemembered = true,
                fReturnUnknown = false,
                fReturnConnected = true,
                fIssueInquiry = false,
                cTimeoutMultiplier = 0,
                hRadio = IntPtr.Zero
            };
            var info = new BLUETOOTH_DEVICE_INFO { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>() };
            IntPtr find = BluetoothFindFirstDevice(ref search, ref info);
            if (find == IntPtr.Zero) return null;

            try
            {
                do
                {
                    if (info.fConnected && !string.IsNullOrWhiteSpace(info.szName))
                    {
                        return info.szName.Trim();
                    }
                }
                while (BluetoothFindNextDevice(find, ref info));
            }
            finally
            {
                BluetoothFindDeviceClose(find);
            }
        }
        catch { }
        return null;
    }

    public static async Task<IReadOnlyList<BluetoothDeviceItem>> ListBluetoothDevicesAsync(bool includeDiscoverable = false)
    {
        var byKey = new Dictionary<string, BluetoothDeviceItem>(StringComparer.OrdinalIgnoreCase);

        await Task.Run(() =>
        {
            try
            {
                var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
                {
                    dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                    fReturnAuthenticated = true,
                    fReturnRemembered = true,
                    fReturnUnknown = includeDiscoverable,
                    fReturnConnected = true,
                    fIssueInquiry = includeDiscoverable,
                    cTimeoutMultiplier = (byte)(includeDiscoverable ? 2 : 0),
                    hRadio = IntPtr.Zero
                };
                var info = new BLUETOOTH_DEVICE_INFO { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>() };
                IntPtr find = BluetoothFindFirstDevice(ref search, ref info);
                if (find != IntPtr.Zero)
                {
                    try
                    {
                        do
                        {
                            string name = info.szName?.Trim() ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(name)) continue;

                            bool paired = info.fRemembered || info.fAuthenticated;
                            string category = ClassifyBluetoothClass(info.ulClassofDevice);
                            string key = info.Address != 0 ? $"addr:{info.Address:X}" : name;
                            byKey[key] = new BluetoothDeviceItem(
                                key,
                                name,
                                info.Address,
                                info.fConnected,
                                paired,
                                category);
                        }
                        while (BluetoothFindNextDevice(find, ref info));
                    }
                    finally
                    {
                        BluetoothFindDeviceClose(find);
                    }
                }
            }
            catch { }
        }).ConfigureAwait(false);

        try
        {
            string[] props = ["System.Devices.Aep.IsConnected", "System.Devices.Aep.DeviceAddress"];
            var pairedClassic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), props);
            MergeAepDevices(byKey, pairedClassic, isPairedDefault: true);

            var pairedLe = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), props);
            MergeAepDevices(byKey, pairedLe, isPairedDefault: true);

            if (includeDiscoverable)
            {
                var unPaired = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(false), props);
                MergeAepDevices(byKey, unPaired, isPairedDefault: false);
            }
        }
        catch { }

        return byKey.Values
            .OrderByDescending(d => d.IsConnected)
            .ThenByDescending(d => d.IsPaired)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string FormatBluetoothMacHex(ulong address) => address.ToString("X12");

    public static async Task<(bool Ok, string? Note)> SetBluetoothDeviceConnectedAsync(BluetoothDeviceItem device, bool connect)
    {
        if (connect)
        {
            try
            {
                var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
                var btRadio = radios.FirstOrDefault(r => r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth);
                if (btRadio is not null && btRadio.State != Windows.Devices.Radios.RadioState.On)
                {
                    await btRadio.SetStateAsync(Windows.Devices.Radios.RadioState.On);
                    await Task.Delay(550).ConfigureAwait(false);
                }
            }
            catch { }
        }

        if (!device.IsPaired && connect && !string.IsNullOrWhiteSpace(device.Id) && !device.Id.StartsWith("addr:", StringComparison.Ordinal))
        {
            try
            {
                var di = await DeviceInformation.CreateFromIdAsync(device.Id);
                if (di?.Pairing.CanPair == true && !di.Pairing.IsPaired)
                {
                    var pairRes = await di.Pairing.PairAsync();
                    if (pairRes.Status != DevicePairingResultStatus.Paired &&
                        pairRes.Status != DevicePairingResultStatus.AlreadyPaired)
                    {
                        return (false, "Pairing was canceled or refused.");
                    }
                }
            }
            catch
            {
                return (false, "Could not pair device.");
            }
        }

        if (device.Address == 0) return (false, "Bluetooth address unavailable.");

        string macHex = FormatBluetoothMacHex(device.Address);

        // Layer 1: Windows Bluetooth Audio One-Shot Reconnect/Disconnect IOCTL (A2DP / HFP)
        bool ioctlIssued = await SendBtAudioOneShotAsync(macHex, connect).ConfigureAwait(false);

        // Layer 2: Wake / initiate ACL + SDP/RFCOMM or GATT connection via WinRT
        if (connect)
        {
            await TryTriggerWinRtBluetoothConnectAsync(device).ConfigureAwait(false);
            if (!ioctlIssued)
            {
                ioctlIssued = await SendBtAudioOneShotAsync(macHex, connect: true).ConfigureAwait(false);
            }
        }

        // Poll live connection status so we reflect hardware completion accurately
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (IsBluetoothDeviceConnected(device.Address) == connect)
            {
                return (true, null);
            }
        }

        bool finalState = IsBluetoothDeviceConnected(device.Address);
        if (finalState == connect) return (true, null);

        return connect
            ? (false, "Make sure the device is turned on and nearby.")
            : (ioctlIssued, ioctlIssued ? null : "Could not disconnect device.");
    }

    private static bool IsBluetoothDeviceConnected(ulong address)
    {
        try
        {
            var info = new BLUETOOTH_DEVICE_INFO
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(),
                Address = address
            };
            if (BluetoothGetDeviceInfo(IntPtr.Zero, ref info) == 0 && info.fConnected)
            {
                return true;
            }
        }
        catch { }
        return false;
    }

    private static async Task<bool> SendBtAudioOneShotAsync(string macHex, bool connect)
    {
        bool anySucceeded = false;
        try
        {
            string filter = string.Join(" OR ", BluetoothAudioControlInterfaceGuids.Select(g => $"System.Devices.InterfaceClassGuid:=\"{{{g}}}\""));
            var interfaces = await DeviceInformation.FindAllAsync(filter);

            await Task.Run(() =>
            {
                var prop = new KSPROPERTY
                {
                    Set = KsPropSetIdBtAudio,
                    Id = connect ? KsPropertyOneShotReconnect : KsPropertyOneShotDisconnect,
                    Flags = KsPropertyTypeGet
                };

                foreach (var iface in interfaces)
                {
                    if (!iface.Id.Contains(macHex, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!iface.Id.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase)) continue;

                    IntPtr handle = CreateFileW(iface.Id, 0xC0000000 /* GENERIC_READ | GENERIC_WRITE */, 3 /* READ | WRITE */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
                    if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    {
                        handle = CreateFileW(iface.Id, 0x80000000 /* GENERIC_READ */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    }
                    if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    {
                        handle = CreateFileW(iface.Id, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    }
                    if (handle == IntPtr.Zero || handle == new IntPtr(-1)) continue;

                    try
                    {
                        if (DeviceIoControl(handle, IoCtlKsProperty, ref prop, (uint)Marshal.SizeOf<KSPROPERTY>(), IntPtr.Zero, 0, out _, IntPtr.Zero))
                        {
                            anySucceeded = true;
                        }
                    }
                    finally
                    {
                        CloseHandle(handle);
                    }
                }
            }).ConfigureAwait(false);
        }
        catch { }
        return anySucceeded;
    }

    private static async Task TryTriggerWinRtBluetoothConnectAsync(BluetoothDeviceItem device)
    {
        try
        {
            using var bt = await BluetoothDevice.FromBluetoothAddressAsync(device.Address);
            if (bt is not null)
            {
                _ = await bt.GetRfcommServicesAsync(BluetoothCacheMode.Uncached);
                return;
            }
        }
        catch { }

        try
        {
            using var le = await BluetoothLEDevice.FromBluetoothAddressAsync(device.Address);
            if (le is not null)
            {
                _ = await le.GetGattServicesAsync(BluetoothCacheMode.Uncached);
            }
        }
        catch { }
    }

    private static void MergeAepDevices(
        Dictionary<string, BluetoothDeviceItem> byKey,
        DeviceInformationCollection collection,
        bool isPairedDefault)
    {
        foreach (var d in collection)
        {
            string name = d.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name)) continue;

            ulong addr = 0;
            if (d.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var addrObj) && addrObj is string addrStr)
            {
                string clean = addrStr.Replace(":", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
                ulong.TryParse(clean, System.Globalization.NumberStyles.HexNumber, null, out addr);
            }

            bool isConnected = d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var connObj) && connObj is true;
            string key = addr != 0 ? $"addr:{addr:X}" : d.Id;

            if (byKey.TryGetValue(key, out var existing))
            {
                string preferredId = !existing.Id.StartsWith("addr:", StringComparison.Ordinal) ? existing.Id : d.Id;
                byKey[key] = existing with
                {
                    Id = preferredId,
                    IsConnected = existing.IsConnected || isConnected,
                    IsPaired = existing.IsPaired || isPairedDefault
                };
            }
            else if (byKey.Values.All(v => !string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                byKey[key] = new BluetoothDeviceItem(d.Id, name, addr, isConnected, isPairedDefault, "Bluetooth");
            }
        }
    }

    private static string ClassifyBluetoothClass(uint cod)
    {
        uint major = (cod >> 8) & 0x1F;
        return major switch
        {
            4 => "Audio",
            2 => "Phone",
            5 => "Input",
            1 => "Computer",
            _ => "Bluetooth"
        };
    }

    private static void TryTriggerWlanScan()
    {
        IntPtr client = IntPtr.Zero;
        IntPtr ifaceList = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out client) != 0) return;
            if (WlanEnumInterfaces(client, IntPtr.Zero, out ifaceList) != 0 || ifaceList == IntPtr.Zero) return;
            if (Marshal.ReadInt32(ifaceList) <= 0) return;

            var guid = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ifaceList + 8).InterfaceGuid;
            _ = WlanScan(client, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
        finally
        {
            if (ifaceList != IntPtr.Zero) WlanFreeMemory(ifaceList);
            if (client != IntPtr.Zero) WlanCloseHandle(client, IntPtr.Zero);
        }
    }

    private static string BuildWifiProfileXml(string ssid, string? passphrase)
    {
        string escapedSsid = SecurityElement.Escape(ssid) ?? ssid;
        string hexSsid = Convert.ToHexString(Encoding.UTF8.GetBytes(ssid));
        if (string.IsNullOrEmpty(passphrase))
        {
            return $"""
                <?xml version="1.0"?>
                <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
                    <name>{escapedSsid}</name>
                    <SSIDConfig><SSID><hex>{hexSsid}</hex><name>{escapedSsid}</name></SSID></SSIDConfig>
                    <connectionType>ESS</connectionType>
                    <connectionMode>auto</connectionMode>
                    <MSM><security><authEncryption><authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption></security></MSM>
                </WLANProfile>
                """;
        }

        string escapedKey = SecurityElement.Escape(passphrase) ?? passphrase;
        return $"""
            <?xml version="1.0"?>
            <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
                <name>{escapedSsid}</name>
                <SSIDConfig><SSID><hex>{hexSsid}</hex><name>{escapedSsid}</name></SSID></SSIDConfig>
                <connectionType>ESS</connectionType>
                <connectionMode>auto</connectionMode>
                <MSM><security><authEncryption><authentication>WPA2PSK</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption><sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>{escapedKey}</keyMaterial></sharedKey></security></MSM>
            </WLANProfile>
            """;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pDot11Ssid, IntPtr pIeData, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetAvailableNetworkList(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags, IntPtr pReserved, out IntPtr ppAvailableNetworkList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanConnect(IntPtr hClientHandle, ref Guid pInterfaceGuid, ref WLAN_CONNECTION_PARAMETERS pConnectionParameters, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanDisconnect(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pReserved);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanSetProfile(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        uint dwFlags,
        string strProfileXml,
        string? strAllUserProfileSecurity,
        [MarshalAs(UnmanagedType.Bool)] bool bOverwrite,
        IntPtr pReserved,
        out uint pdwReasonCode);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(IntPtr hFind, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(IntPtr hFind);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothGetDeviceInfo(IntPtr hRadio, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        ref KSPROPERTY lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct KSPROPERTY
    {
        public Guid Set;
        public uint Id;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DOT11_SSID
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_AVAILABLE_NETWORK
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public DOT11_SSID dot11Ssid;
        public int dot11BssType;
        public uint uNumberOfBssids;
        public int bNetworkConnectable;
        public uint wlanNotConnectableReason;
        public uint uNumberOfPhyTypes;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public int[] dot11PhyTypes;
        public int bMorePhyTypes;
        public uint wlanSignalQuality;
        public int bSecurityEnabled;
        public int dot11DefaultAuthAlgorithm;
        public int dot11DefaultCipherAlgorithm;
        public uint dwFlags;
        public uint dwReserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_PARAMETERS
    {
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string strProfile;
        public IntPtr pDot11Ssid;
        public IntPtr pDesiredBssidList;
        public int dot11BssType;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort wYear;
        public ushort wMonth;
        public ushort wDayOfWeek;
        public ushort wDay;
        public ushort wHour;
        public ushort wMinute;
        public ushort wSecond;
        public ushort wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }
}
