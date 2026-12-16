using System.Runtime.InteropServices;

namespace FloatPixel.Core.Services;

/// <summary>
/// Reads live Windows CoreAudio master output stereo peaks (IAudioMeterInformation)
/// with minimal COM overhead (~0.01 ms per sample) for audio-reactive UI visualizers.
/// </summary>
public sealed class AudioMeterService : IDisposable
{
    private readonly float[] _channelPeaks = new float[2];
    private IAudioMeterInformation? _meter;
    private DateTimeOffset _lastAcquireUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    private enum eDataFlow { eRender = 0 }
    private enum eRole { eMultimedia = 1 }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(eDataFlow dataFlow, uint dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(eDataFlow dataFlow, eRole role, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        int GetPeakValue(out float pfPeak);
        int GetMeteringChannelCount(out int pnChannelCount);
        int GetChannelsPeakValues(int u32ChannelCount, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] afPeakValues);
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);
    }

    public (float Peak, float Left, float Right) SampleLevels()
    {
        if (_disposed) return (0f, 0f, 0f);

        var now = DateTimeOffset.UtcNow;
        if (_meter is null || (now - _lastAcquireUtc).TotalSeconds >= 4.0)
        {
            ReacquireMeter();
            _lastAcquireUtc = now;
        }

        var meter = _meter;
        if (meter is null) return (0f, 0f, 0f);

        try
        {
            if (meter.GetPeakValue(out float peak) != 0)
            {
                ReleaseMeter();
                return (0f, 0f, 0f);
            }

            float left = peak;
            float right = peak;
            if (meter.GetMeteringChannelCount(out int count) == 0 && count >= 2)
            {
                if (meter.GetChannelsPeakValues(2, _channelPeaks) == 0)
                {
                    left = Math.Clamp(_channelPeaks[0], 0f, 1f);
                    right = Math.Clamp(_channelPeaks[1], 0f, 1f);
                }
            }

            return (Math.Clamp(peak, 0f, 1f), left, right);
        }
        catch
        {
            ReleaseMeter();
            return (0f, 0f, 0f);
        }
    }

    private void ReacquireMeter()
    {
        ReleaseMeter();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(eDataFlow.eRender, eRole.eMultimedia, out var dev) == 0 && dev is not null)
                {
                    try
                    {
                        var iid = typeof(IAudioMeterInformation).GUID;
                        if (dev.Activate(ref iid, 23, IntPtr.Zero, out var obj) == 0 && obj is IAudioMeterInformation m)
                        {
                            _meter = m;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }
        catch
        {
            _meter = null;
        }
    }

    private void ReleaseMeter()
    {
        if (_meter is not null)
        {
            try { Marshal.ReleaseComObject(_meter); } catch { }
            _meter = null;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        ReleaseMeter();
    }
}
