using System.IO;
using Microsoft.Win32;

namespace WolarinAudio.Services;

public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WolarinAudio";

    public static void Apply(bool enabled)
    {
        RemoveLegacyEntries();

        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;

        if (enabled)
        {
            var executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "WolarinAudio.exe");
            var dllFallback = Path.Combine(AppContext.BaseDirectory, "WolarinAudio.dll");
            var command = string.Equals(Path.GetFileName(executable), "dotnet.exe", StringComparison.OrdinalIgnoreCase)
                ? $"\"{executable}\" \"{dllFallback}\" --tray"
                : $"\"{executable}\" --tray";
            key.SetValue(ValueName, command);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    public static void RemoveLegacyEntries()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue("AudioFlow", throwOnMissingValue: false);
        }
        catch { }

        try
        {
            var startupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            var legacyLink = Path.Combine(startupFolder, "AudioFlow.lnk");
            if (File.Exists(legacyLink))
                File.Delete(legacyLink);
        }
        catch { }
    }
}
