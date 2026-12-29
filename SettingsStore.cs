using System.IO;
using Microsoft.Win32;

namespace AudioSwitch;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "AudioSwitch";

    public static bool CanRegister => GetSafeExePath() != null;

    // On first launch only read any existing per-user registration. The
    // settings switch is the only place allowed to change Windows startup.
    internal static void Initialize(AppSettings settings)
    {
        if (settings.LaunchOnLogin.HasValue || !CanRegister) return;
        settings.LaunchOnLogin=IsEnabled() && !BlockedByWindows();
        SettingsStore.Save(settings);
    }

    internal static bool BlockedByWindows()
    {
        try
        {
            using var approved=Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            return approved?.GetValue(AppValueName) is byte[] {Length:>0} state && state[0] is 3 or 7;
        }
        catch (Exception) {return false;}
    }

    public static bool IsEnabled() => RegisteredCommand(legacyTrayOnly:false);
    internal static bool LegacyTrayLogin() => RegisteredCommand(legacyTrayOnly:true);

    private static bool RegisteredCommand(bool legacyTrayOnly)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(AppValueName) is not string raw || string.IsNullOrWhiteSpace(raw))
                return false;

            string trimmed = raw.Trim();
            string? currentExe = GetSafeExePath();
            if (currentExe == null)
                return false;

            return string.Equals(trimmed, $"\"{currentExe}\" --tray", StringComparison.OrdinalIgnoreCase)
                || (!legacyTrayOnly && (string.Equals(trimmed, $"\"{currentExe}\" --restore", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, $"\"{currentExe}\"", StringComparison.OrdinalIgnoreCase)));
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null) return false;

            if (!enable)
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
                return true;
            }

            string? exePath = GetSafeExePath();
            if (exePath == null) return false;

            key.SetValue(AppValueName, $"\"{exePath}\" --restore", RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetSafeExePath()
    {
        string? path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (!File.Exists(path)) return null;
        return Path.GetFullPath(path);
    }
}