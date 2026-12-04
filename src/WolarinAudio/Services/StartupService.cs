using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace WolarinAudio.Services;

public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WolarinAudio";

    private static readonly Lazy<bool> PackagedFlag = new(DetectPackagedApp);

    /// <summary>
    /// True when running inside a Microsoft Store / MSIX package identity container.
    /// </summary>
    public static bool IsPackagedApp => PackagedFlag.Value;

    public static void Apply(bool enabled)
    {
        // Microsoft Store MSIX packages manage startup via declarative desktop:StartupTask
        // in Windows Settings -> Apps -> Startup (never write HKCU\...\Run inside MSIX).
        if (IsPackagedApp) return;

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

    public static void OpenWindowsStartupSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
        catch { }
    }

    public static void RemoveLegacyEntries()
    {
        if (IsPackagedApp) return;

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

    private static bool DetectPackagedApp()
    {
        try
        {
            var length = 0;
            var rc = GetCurrentPackageFullName(ref length, null);
            return rc != 15700; // APPMODEL_ERROR_NO_PACKAGE
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);
}
