using System.IO;
using System.Threading;
using System.Windows;
using WolarinAudio.Services;
using AppLocalization = WolarinAudio.Services.Localization;

namespace WolarinAudio;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Local\\WolarinAudio.SingleInstance";
    private const string ShowEventName = "Local\\WolarinAudio.ShowSettings";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showRegistration;
    private AudioDeviceService? _audio;
    private TrayService? _tray;
    private HotkeyService? _hotkeys;
    private OsdWindow? _osd;
    private MainWindow? _window;
    private AppSettings? _settings;
    private bool _isQa;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) => LogError("DispatcherUnhandledException", exArgs.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            if (exArgs.ExceptionObject is Exception ex) LogError("UnhandledException", ex);
        };

        var genIconsArg = e.Args.FirstOrDefault(x => x.StartsWith("--generate-icons=", StringComparison.OrdinalIgnoreCase));
        if (genIconsArg is not null)
        {
            var assetsDir = genIconsArg["--generate-icons=".Length..].Trim('"');
            TrayIconFactory.GenerateAppIconAssets(
                Path.Combine(assetsDir, "WolarinAudio.ico"),
                Path.Combine(assetsDir, "WolarinAudio.png"));
            Shutdown(0);
            return;
        }

        _isQa = e.Args.Any(x => string.Equals(x, "--qa", StringComparison.OrdinalIgnoreCase));
        var mutexName = _isQa ? MutexName + ".QA" : MutexName;
        var showEventName = _isQa ? ShowEventName + ".QA" : ShowEventName;
        _mutex = new Mutex(true, mutexName, out var isFirst);
        if (!isFirst)
        {
            try { EventWaitHandle.OpenExisting(showEventName).Set(); } catch { }
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName);
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => Dispatcher.Invoke(ShowSettings),
            null,
            Timeout.Infinite,
            false);

        var store = new SettingsStore();
        _audio = new AudioDeviceService();
        _settings = store.Load();

        if (_isQa)
        {
            _settings.StartMinimized = false;
            _settings.StartWithWindows = false;
            _settings.ShowOutputIcon = false;
            _settings.ShowInputIcon = false;
        }

        AppLocalization.Apply(_settings.Language);
        ThemeManager.Apply(_settings.Theme);

        _osd = new OsdWindow();
        _tray = new TrayService(_audio, store, _settings, Dispatcher, _osd, ShowSettings, ExitApplication);

        _window = new MainWindow(
            _audio,
            store,
            _settings,
            (dir, id) => _tray.SelectDeviceById(dir, id, userInitiated: true),
            (dir, id) =>
            {
                if (_audio.TryEnableDevice(id))
                    _window?.RefreshDevices(forceRefresh: true);
            },
            pos =>
            {
                var activeOut = _window?.OutputRows.FirstOrDefault(x => x.IsDefault);
                var (vol, muted) = activeOut is not null ? _audio.GetDeviceVolume(activeOut.Id) : (0.72f, false);
                _osd.ShowToast(
                    AppLocalization.T("OutputSwitched"),
                    activeOut?.DisplayName ?? "Wolarin Audio",
                    activeOut?.ResolvedGlyph ?? DeviceGlyph.Earbuds,
                    activeOut?.ColorHex ?? "#7F8EC9",
                    (int)Math.Round(vol * 100f),
                    muted,
                    pos);
            });

        _window.SettingsSaved += (_, _) => ApplySettings();
        _window.HideRequested += (_, _) => _window.Hide();

        _tray.StateUpdated += () =>
        {
            if (_window?.IsVisible == true)
                _window.RefreshDevices(forceRefresh: false);
        };

        _hotkeys = new HotkeyService(_window);
        _hotkeys.OutputRequested += (_, _) => _tray.SwitchNext(AudioDirection.Output);
        _hotkeys.InputRequested += (_, _) => _tray.SwitchNext(AudioDirection.Input);
        _hotkeys.DeviceRequested += (_, target) => _tray.SelectDeviceById(target.Direction, target.DeviceId, userInitiated: true);

        ApplySettings();

        var forceTray = e.Args.Any(x => string.Equals(x, "--tray", StringComparison.OrdinalIgnoreCase));
        var forceShow = e.Args.Any(x => string.Equals(x, "--show", StringComparison.OrdinalIgnoreCase));
        var qaPreviewArg = e.Args.FirstOrDefault(x => x.StartsWith("--qa-preview=", StringComparison.OrdinalIgnoreCase));
        MainWindow = _window;

        if (qaPreviewArg is not null)
        {
            var outDir = qaPreviewArg["--qa-preview=".Length..].Trim('"');
            _ = Dispatcher.BeginInvoke(async () =>
            {
                await RunQaPreviewAsync(outDir);
                ExitApplication();
            });
            return;
        }

        if (forceShow || (!_settings.StartMinimized && !forceTray))
            ShowSettings();
    }

    private void ApplySettings()
    {
        if (_settings is null) return;
        AppLocalization.Apply(_settings.Language);
        ThemeManager.Apply(_settings.Theme, _window, _tray?.FlyoutWindow);
        _tray?.ApplySettings(_settings);
        var failures = _hotkeys?.Register(_settings) ?? [];
        if (!_isQa)
            StartupService.Apply(_settings.StartWithWindows);
        _window?.SetHotkeyStatus(failures);
        _window?.RefreshLocalization();
    }

    private void ShowSettings()
    {
        if (_window is null) return;
        _window.RefreshDevices(forceRefresh: false);
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Focus();
    }

    private void ExitApplication()
    {
        _tray?.Dispose();
        _hotkeys?.Dispose();
        _osd?.Close();
        _window?.AllowClose();
        _window?.Close();
        _audio?.Dispose();
        _showRegistration?.Unregister(null);
        _showEvent?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        Shutdown();
    }

    private async Task RunQaPreviewAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        if (_window is null || _tray is null || _osd is null) return;

        // Render clean Wolarin Dark screenshots for GitHub README & visual QA
        ThemeManager.Apply("dark", _window, _tray.FlyoutWindow);
        ShowSettings();
        await Task.Delay(350);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-outputs.png"), lightBg: false);

        _window.SelectNavTab(2);
        await Task.Delay(250);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-settings.png"), lightBg: false);

        // Also capture Aurora theme preview!
        ThemeManager.Apply("aurora", _window, _tray.FlyoutWindow);
        _window.SelectNavTab(0);
        await Task.Delay(250);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-aurora.png"), lightBg: false);

        ThemeManager.Apply("dark", _window, _tray.FlyoutWindow);
        _window.Hide();

        _tray.FlyoutWindow.ShowAtCursor(AudioDirection.Output);
        await Task.Delay(300);
        CaptureVisual(_tray.FlyoutWindow, Path.Combine(outDir, "wolarin-flyout.png"), lightBg: false);
        _tray.FlyoutWindow.HideFlyout();

        var activeOut = _window.OutputRows.FirstOrDefault(x => x.IsDefault);
        _osd.ShowToast(
            AppLocalization.T("OutputSwitched"),
            activeOut?.DisplayName ?? "Наушники (realme Buds Air7 Pro)",
            activeOut?.ResolvedGlyph ?? DeviceGlyph.Earbuds,
            activeOut?.ColorHex ?? "#8B78FF",
            68,
            false,
            "Bottom");
        await Task.Delay(300);
        CaptureVisual(_osd, Path.Combine(outDir, "wolarin-osd.png"), lightBg: false);
    }

    private static void CaptureVisual(Window window, string outputPath, bool lightBg)
    {
        window.UpdateLayout();
        var w = Math.Max(1, (int)Math.Ceiling(window.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(window.ActualHeight));
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);

        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = new System.Windows.Media.LinearGradientBrush(
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(lightBg ? "#E4E9F8" : "#07080C"),
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(lightBg ? "#EEF2FB" : "#151B30"),
                new System.Windows.Point(0, 0),
                new System.Windows.Point(1, 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(window), null, new Rect(0, 0, w, h));
        }

        rtb.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(outputPath);
        enc.Save(fs);
    }

    private static void LogError(string context, Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WolarinAudio");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }
}
