using Microsoft.Win32;

namespace FloatPixel.Core.Services;

/// <summary>
/// Manages Windows HKCU Run startup registration for Float Pixel.
/// </summary>
public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "FloatPixel";

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public string? GetRegisteredCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    public bool SetEnabled(bool enabled, string? executablePath = null)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return false;

            if (enabled)
            {
                var path = string.IsNullOrWhiteSpace(executablePath)
                    ? Environment.ProcessPath
                    : executablePath.Trim();

                if (string.IsNullOrWhiteSpace(path)) return false;

                var command = path.StartsWith('"') ? path : $"\"{path}\"";
                key.DeleteValue("NotchPixelFree", throwOnMissingValue: false);
                key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue("NotchPixelFree", throwOnMissingValue: false);
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
