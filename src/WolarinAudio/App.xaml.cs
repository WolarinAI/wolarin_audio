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
    private AudioSessionService? _sessions;
    private BluetoothBatteryService? _battery;
    private VolumeGuardService? _volumeGuard;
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
            (_, _) => _ = Dispatcher.BeginInvoke(ShowSettings),
            null,
            Timeout.Infinite,
            false);

        var store = new SettingsStore();
        _audio = new AudioDeviceService();
        _sessions = new AudioSessionService();
        _battery = new BluetoothBatteryService();
        _volumeGuard = new VolumeGuardService();
        _settings = store.Load();

        if (_isQa)
        {
            _settings.StartMinimized = false;
            _settings.StartWithWindows = false;
            _settings.ShowOutputIcon = false;
            _settings.ShowInputIcon = false;
            _settings.CheckUpdatesOnStartup = false;

            var qaLangArg = e.Args.FirstOrDefault(x => x.StartsWith("--qa-lang=", StringComparison.OrdinalIgnoreCase));
            if (qaLangArg is not null)
                _settings.Language = AppLocalization.NormalizeLanguage(qaLangArg["--qa-lang=".Length..].Trim('"'));
        }

        AppLocalization.Apply(_settings.Language);
        ThemeManager.Apply(_settings.Theme, _settings.PreferredDarkTheme);

        _osd = new OsdWindow();
        _tray = new TrayService(
            _audio,
            _sessions,
            _battery,
            _volumeGuard,
            store,
            _settings,
            Dispatcher,
            _osd,
            ShowSettings,
            ExitApplication);

        _window = new MainWindow(
            _audio,
            _battery,
            store,
            _settings,
            (dir, id) => _tray.SelectDeviceById(dir, id, userInitiated: true),
            (dir, id) =>
            {
                if (_audio.TryEnableDevice(id))
                    _window?.RefreshDevices(forceRefresh: true);
            },
            profileId => _tray.ApplyProfile(profileId, userInitiated: true),
            () => _tray.ActiveProfileId,
            pos =>
            {
                var activeOut = _window?.OutputRows.FirstOrDefault(x => x.IsDefault);
                var (vol, muted) = activeOut is not null ? _audio.GetDeviceVolume(activeOut.Id) : (0.72f, false);
                var bat = activeOut is not null && _settings.ShowBluetoothBattery
                    ? _battery.GetBatteryForDevice(activeOut.Name)
                    : null;
                _osd.ShowToast(
                    AppLocalization.T("OutputSwitched"),
                    activeOut?.DisplayName ?? "Wolarin Audio",
                    activeOut?.ResolvedGlyph ?? DeviceGlyph.Earbuds,
                    activeOut?.ColorHex ?? "#7F8EC9",
                    (int)Math.Round(vol * 100f),
                    muted,
                    pos,
                    bat);
            });

        _window.SettingsSaved += (_, _) => ApplySettings();
        _window.HideRequested += (_, _) => _window.Hide();

        _tray.StateUpdated += () =>
        {
            if (_window?.IsVisible == true)
            {
                _window.RefreshDevices(forceRefresh: false);
                _window.SyncActiveProfile(_tray.ActiveProfileId);
            }
        };

        _hotkeys = new HotkeyService(_window);
        _hotkeys.OutputRequested += (_, _) => _tray.SwitchNext(AudioDirection.Output);
        _hotkeys.InputRequested += (_, _) => _tray.SwitchNext(AudioDirection.Input);
        _hotkeys.MicMuteRequested += (_, _) => _tray.ToggleMicMuteGlobal();
        _hotkeys.DeviceRequested += (_, target) => _tray.SelectDeviceById(target.Direction, target.DeviceId, userInitiated: true);
        _hotkeys.ProfileRequested += (_, profileId) => _tray.ApplyProfile(profileId, userInitiated: true);

        ThemeManager.StartSystemThemeWatch(() => Dispatcher.BeginInvoke(() =>
        {
            if (_settings is null) return;
            ThemeManager.Apply(_settings.Theme, _settings.PreferredDarkTheme, _window, _tray?.FlyoutWindow);
            _window?.RefreshLocalization();
        }));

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

        if (_settings.CheckUpdatesOnStartup && !_isQa && !StartupService.IsPackagedApp)
            _ = CheckUpdatesSilentlyAsync();

        if (forceShow || (!_settings.StartMinimized && !forceTray))
            ShowSettings();
    }

    private async Task CheckUpdatesSilentlyAsync()
    {
        await Task.Delay(3500);
        var result = await UpdateService.CheckLatestAsync();
        if (result.Success && result.IsUpdateAvailable)
            _ = Dispatcher.BeginInvoke(() => _window?.ShowUpdateAvailable(result));
    }

    private void ApplySettings()
    {
        if (_settings is null) return;
        AppLocalization.Apply(_settings.Language);
        ThemeManager.Apply(_settings.Theme, _settings.PreferredDarkTheme, _window, _tray?.FlyoutWindow);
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
        _window.SyncActiveProfile(_tray?.ActiveProfileId);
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
        ThemeManager.StopSystemThemeWatch();
        _tray?.Dispose();
        _hotkeys?.Dispose();
        _osd?.Close();
        _window?.AllowClose();
        _window?.Close();
        _volumeGuard?.Dispose();
        _sessions?.Dispose();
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
        if (_window is null || _tray is null || _osd is null || _settings is null) return;

        static string EnglishizeDeviceName(string raw) =>
            (raw ?? "")
                .Replace("Динамики", "Speakers", StringComparison.OrdinalIgnoreCase)
                .Replace("Наушники", "Headphones", StringComparison.OrdinalIgnoreCase)
                .Replace("Головной телефон", "Headset", StringComparison.OrdinalIgnoreCase)
                .Replace("Микрофон", "Microphone", StringComparison.OrdinalIgnoreCase)
                .Replace("Линейный вход", "Line In", StringComparison.OrdinalIgnoreCase)
                .Replace(" Ayturgan", "", StringComparison.OrdinalIgnoreCase)
                .Trim();

        // Seed transient in-memory English aliases & demo profiles ONLY for QA visual preview (never saved to disk)
        var isRu = string.Equals(AppLocalization.CurrentLanguage, "ru", StringComparison.OrdinalIgnoreCase);
        if (!isRu)
        {
            _window.RefreshDevices(forceRefresh: true);
            foreach (var pref in _settings.OutputDevices.Concat(_settings.InputDevices))
            {
                var src = string.IsNullOrWhiteSpace(pref.Alias) ? pref.Name : pref.Alias;
                var eng = EnglishizeDeviceName(src);
                if (!string.Equals(eng, pref.Name, StringComparison.Ordinal))
                    pref.Alias = eng;
            }
            foreach (var row in _window.OutputRows.Concat(_window.InputRows))
            {
                var src = string.IsNullOrWhiteSpace(row.Alias) ? row.Name : row.Alias;
                var eng = EnglishizeDeviceName(src);
                if (!string.Equals(eng, row.Name, StringComparison.Ordinal))
                {
                    row.Name = eng;
                    row.Alias = "";
                    var list = row.Direction == AudioDirection.Output ? _settings.OutputDevices : _settings.InputDevices;
                    var existing = list.FirstOrDefault(x => string.Equals(x.Id, row.Id, StringComparison.OrdinalIgnoreCase));
                    if (existing is not null)
                        existing.Alias = eng;
                    else
                        list.Add(new DevicePreference { Id = row.Id, Name = eng, Alias = eng, Enabled = row.Enabled, ColorHex = row.ColorHex, IconGlyph = row.IconGlyph });
                }
            }
            _window.RefreshDevices(forceRefresh: false);
            _window.RefreshLocalization();
            _tray.ApplySettings(_settings);
        }

        var seededProfiles = false;
        if (_settings.Profiles.Count == 0)
        {
            seededProfiles = true;
            _window.RefreshDevices(forceRefresh: true);
            if (!isRu)
            {
                foreach (var pref in _settings.OutputDevices.Concat(_settings.InputDevices))
                {
                    var src = string.IsNullOrWhiteSpace(pref.Alias) ? pref.Name : pref.Alias;
                    pref.Alias = EnglishizeDeviceName(src);
                }
            }
            var activeOutRow = _window.OutputRows.FirstOrDefault(x => x.IsDefault) ?? _window.OutputRows.FirstOrDefault();
            var altOutRow = _window.OutputRows.FirstOrDefault(x => !ReferenceEquals(x, activeOutRow)) ?? activeOutRow;
            var activeInRow = _window.InputRows.FirstOrDefault(x => x.IsDefault) ?? _window.InputRows.FirstOrDefault();

            _settings.Profiles.Add(new AudioProfile
            {
                Id = "qa-gaming",
                Name = isRu ? "Игры" : "Gaming",
                ColorHex = "#8B78FF",
                OutputDeviceId = activeOutRow?.Id,
                OutputVolumePercent = 75,
                InputDeviceId = activeInRow?.Id,
                InputVolumePercent = 85,
                MuteInput = false,
                Hotkey = "Ctrl+Alt+1",
                TriggerProcesses = "cs2, dota2",
                AutoActivateOnProcess = true
            });
            _settings.Profiles.Add(new AudioProfile
            {
                Id = "qa-cinema",
                Name = isRu ? "Кино и музыка" : "Movies & Music",
                ColorHex = "#5BE3C2",
                OutputDeviceId = altOutRow?.Id,
                OutputVolumePercent = 55,
                MuteInput = true,
                Hotkey = "Ctrl+Alt+2",
                AutoActivateOnProcess = false
            });
        }

        void ApplyQaEnglishDeviceNames()
        {
            if (isRu) return;
            foreach (var row in _window.OutputRows.Concat(_window.InputRows))
            {
                var eng = EnglishizeDeviceName(string.IsNullOrWhiteSpace(row.Alias) ? row.Name : row.Alias);
                row.Name = eng;
                row.Alias = "";
            }
            _window.RefreshLocalization();
        }

        // 1. Wolarin Dark — Outputs tab
        ThemeManager.Apply("dark", "dark", _window, _tray.FlyoutWindow);
        ShowSettings();
        ApplyQaEnglishDeviceNames();
        _window.SelectNavTab(0);
        await Task.Delay(350);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-outputs.png"), lightBg: false);

        // 2. Wolarin Dark — Profiles tab
        _window.SelectNavTab(2);
        await Task.Delay(260);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-profiles.png"), lightBg: false);

        // 3. Wolarin Dark — Settings tab
        _window.SelectNavTab(3);
        await Task.Delay(260);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-settings.png"), lightBg: false);

        // 4. Aurora theme preview
        ThemeManager.Apply("aurora", "aurora", _window, _tray.FlyoutWindow);
        ApplyQaEnglishDeviceNames();
        _window.SelectNavTab(0);
        await Task.Delay(260);
        CaptureVisual(_window, Path.Combine(outDir, "wolarin-aurora.png"), lightBg: false);

        // 5. Glass Control Center Flyout (with Quick Profiles, VU-Meter & expanded App Mixer)
        ThemeManager.Apply("dark", "dark", _window, _tray.FlyoutWindow);
        _window.Hide();

        _tray.FlyoutWindow.ShowAtCursor(AudioDirection.Output);
        _tray.FlyoutWindow.SetMixerExpandedForPreview(true);
        await Task.Delay(340);
        CaptureVisual(_tray.FlyoutWindow, Path.Combine(outDir, "wolarin-flyout.png"), lightBg: false);
        _tray.FlyoutWindow.HideFlyout();

        // 6. Glass OSD capsule with Bluetooth battery pill
        var activeOut = _window.OutputRows.FirstOrDefault(x => x.IsDefault);
        _osd.ShowToast(
            AppLocalization.T("OutputSwitched"),
            activeOut?.DisplayName ?? "Headphones (Redmi Buds 6)",
            activeOut?.ResolvedGlyph ?? DeviceGlyph.Earbuds,
            activeOut?.ColorHex ?? "#8B78FF",
            68,
            false,
            "Bottom",
            batteryPercent: activeOut?.BatteryPercent ?? 90);
        await Task.Delay(300);
        CaptureVisual(_osd, Path.Combine(outDir, "wolarin-osd.png"), lightBg: false);

        if (seededProfiles)
            _settings.Profiles.Clear();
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
