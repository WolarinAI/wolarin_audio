using System.Drawing;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace WolarinAudio.Services;

public sealed class TrayService : IDisposable
{
    private const string DefaultOutputColor = "#7F8EC9";
    private const string DefaultInputColor = "#8B78FF";

    private readonly AudioDeviceService _audio;
    private readonly AudioSessionService _sessions;
    private readonly BluetoothBatteryService _battery;
    private readonly VolumeGuardService _volumeGuard;
    private readonly ProfileAutomationService _profileAutomation;
    private readonly SettingsStore _store;
    private readonly Dispatcher _dispatcher;
    private readonly OsdWindow _osd;
    private readonly Action _showSettings;
    private readonly Action _exit;
    private readonly Forms.NotifyIcon _outputIcon;
    private readonly Forms.NotifyIcon _inputIcon;
    private readonly TrayFlyoutWindow _flyout;
    private readonly DispatcherTimer _volumePollTimer;
    private readonly DispatcherTimer _devicesDebounceTimer;

    private Icon _outputIconImage;
    private Icon _inputIconImage;
    private string? _lastOutputIconKey;
    private string? _lastInputIconKey;
    private AppSettings _settings;
    private string? _lastOutputId;
    private string? _lastInputId;
    private bool _lastOutputMuted;
    private bool _lastInputMuted;
    private string? _activeProfileId;

    private readonly Dictionary<string, DeviceConnectionState> _knownStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<AudioDirection, string?> _autoSwitchFallback = [];
    private readonly Dictionary<AudioDirection, string?> _autoSwitchedTarget = [];
    private bool _disposed;

    public event Action? StateUpdated;

    public TrayService(
        AudioDeviceService audio,
        AudioSessionService sessions,
        BluetoothBatteryService battery,
        VolumeGuardService volumeGuard,
        SettingsStore store,
        AppSettings settings,
        Dispatcher dispatcher,
        OsdWindow osd,
        Action showSettings,
        Action exit)
    {
        _audio = audio;
        _sessions = sessions;
        _battery = battery;
        _volumeGuard = volumeGuard;
        _store = store;
        _settings = settings;
        _dispatcher = dispatcher;
        _osd = osd;
        _showSettings = showSettings;
        _exit = exit;

        var initialStyle = ParseIconStyle(settings.TrayIconStyle);
        _outputIconImage = TrayIconFactory.CreateTrayIcon(DeviceGlyph.Speakers, ParseColor(DefaultOutputColor), initialStyle, muted: false);
        _inputIconImage = TrayIconFactory.CreateTrayIcon(DeviceGlyph.Microphone, ParseColor(DefaultInputColor), initialStyle, muted: false);
        _lastOutputIconKey = $"{DeviceGlyph.Speakers}|{DefaultOutputColor}|{initialStyle}|False";
        _lastInputIconKey = $"{DeviceGlyph.Microphone}|{DefaultInputColor}|{initialStyle}|False";

        _outputIcon = new Forms.NotifyIcon
        {
            Icon = _outputIconImage,
            Text = Truncate(string.Format(Localization.T("TrayOutput"), Localization.T("NotSelected")), 63)
        };
        _inputIcon = new Forms.NotifyIcon
        {
            Icon = _inputIconImage,
            Text = Truncate(string.Format(Localization.T("TrayInput"), Localization.T("NotSelected")), 63)
        };

        _flyout = new TrayFlyoutWindow(
            _audio,
            _sessions,
            () => _settings,
            BuildTrayRows,
            BuildProfileRows,
            (dir, id) => SelectDeviceById(dir, id, userInitiated: true),
            profileId => ApplyProfile(profileId, userInitiated: true),
            SwitchNext,
            ToggleMute,
            SetDirectionVolume,
            EnableDevice,
            _showSettings,
            _exit);

        _profileAutomation = new ProfileAutomationService(
            _dispatcher,
            CaptureAudioSnapshot,
            profile => ApplyProfile(profile.Id, userInitiated: false),
            RestoreAudioSnapshot);

        _outputIcon.MouseClick += (_, e) => HandleTrayClick(AudioDirection.Output, e.Button);
        _inputIcon.MouseClick += (_, e) => HandleTrayClick(AudioDirection.Input, e.Button);

        _devicesDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _devicesDebounceTimer.Tick += (_, _) =>
        {
            _devicesDebounceTimer.Stop();
            HandleDevicesChanged();
        };

        _audio.DevicesChanged += _ => _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _battery.Invalidate();
            _devicesDebounceTimer.Stop();
            _devicesDebounceTimer.Start();
        });
        _audio.DefaultDeviceChanged += (dir, _) => _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            SyncDirection(dir, force: false);
            _flyout.RefreshIfVisible();
        });
        _audio.DeviceStateChanged += (id, state) => _dispatcher.BeginInvoke(() => HandleDeviceStateTransition(id, state));

        _volumePollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _volumePollTimer.Tick += (_, _) => SyncVisualState(force: false);

        SeedKnownStates();
    }

    public TrayFlyoutWindow FlyoutWindow => _flyout;
    public string? ActiveProfileId => _activeProfileId;

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        _outputIcon.Visible = settings.ShowOutputIcon;
        _inputIcon.Visible = settings.ShowInputIcon;
        _volumeGuard.ApplySettings(settings);
        _profileAutomation.ApplySettings(settings);
        ThemeManager.ApplyGlassBackdrop(_flyout, preferAcrylic: true, stripSystemMenu: true);
        SyncVisualState(force: true);
        _flyout.RefreshIfVisible();
        _volumePollTimer.Start();
    }

    public void SwitchNext(AudioDirection direction)
    {
        try
        {
            var available = _audio.GetDevices(direction, forceRefresh: false, includeInactive: false);
            var byId = available.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
            var preferences = Preferences(direction);
            var orderedIds = preferences.Where(x => x.Enabled).Select(x => x.Id).ToList();
            if (orderedIds.Count == 0)
                orderedIds = available.Select(x => x.Id).ToList();

            var candidates = orderedIds
                .Where(byId.ContainsKey)
                .Select(id => byId[id])
                .ToList();

            if (candidates.Count == 0)
            {
                ShowFeedback(direction, Localization.T("NoActiveDevices"), DeviceGlyph.Speakers, DefaultOutputColor, null, false);
                return;
            }

            var currentId = _audio.GetDefaultDeviceId(direction);
            var currentIndex = candidates.FindIndex(x => string.Equals(x.Id, currentId, StringComparison.OrdinalIgnoreCase));
            var next = candidates[(currentIndex + 1 + candidates.Count) % candidates.Count];
            SelectDevice(direction, next.Id, next.Name, userInitiated: true);
        }
        catch (Exception ex)
        {
            ShowFeedback(direction, string.Format(Localization.T("SwitchFailed"), ex.Message), DeviceGlyph.Speakers, "#FF9A9A", null, false);
        }
    }

    public void SelectDeviceById(AudioDirection direction, string deviceId, bool userInitiated, string? customCategory = null)
    {
        try
        {
            var devices = _audio.GetDevices(direction, forceRefresh: false, includeInactive: false);
            var target = devices.FirstOrDefault(x => string.Equals(x.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                devices = _audio.GetDevices(direction, forceRefresh: true, includeInactive: false);
                target = devices.FirstOrDefault(x => string.Equals(x.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            }

            if (target is null)
            {
                var pref = FindPreference(direction, deviceId);
                ShowFeedback(
                    direction,
                    $"{pref?.DisplayName ?? Localization.T("NotSelected")} — {Localization.T("StatusOffline")}",
                    GlyphCatalog.Resolve(pref?.IconGlyph, pref?.Name ?? "", direction),
                    "#7C86A4",
                    null,
                    false);
                return;
            }

            SelectDevice(direction, target.Id, target.Name, userInitiated, customCategory);
        }
        catch (Exception ex)
        {
            ShowFeedback(direction, string.Format(Localization.T("SwitchFailed"), ex.Message), DeviceGlyph.Speakers, "#FF9A9A", null, false);
        }
    }

    public void ApplyProfile(string profileId, bool userInitiated)
    {
        var profile = _settings.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return;

        if (userInitiated)
            _profileAutomation.ClearAutoState();

        _activeProfileId = profile.Id;

        int? displayVol = null;
        bool displayMuted = false;

        if (!string.IsNullOrWhiteSpace(profile.OutputDeviceId))
        {
            var activeOutputs = _audio.GetDevices(AudioDirection.Output, forceRefresh: false, includeInactive: false);
            if (activeOutputs.Any(d => string.Equals(d.Id, profile.OutputDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                _audio.SetDefaultDevice(profile.OutputDeviceId, _settings.SwitchCommunicationsRole);
                if (profile.OutputVolumePercent is int ov)
                    _audio.SetDeviceVolume(profile.OutputDeviceId, Math.Clamp(ov, 0, 100) / 100f);
                var (v, m) = _audio.GetDeviceVolume(profile.OutputDeviceId);
                displayVol = (int)Math.Round(v * 100f);
                displayMuted = m;
            }
        }
        else if (profile.OutputVolumePercent is int ovOnly)
        {
            var curOut = _audio.GetDefaultDeviceId(AudioDirection.Output);
            if (!string.IsNullOrWhiteSpace(curOut))
            {
                _audio.SetDeviceVolume(curOut, Math.Clamp(ovOnly, 0, 100) / 100f);
                displayVol = ovOnly;
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.InputDeviceId))
        {
            var activeInputs = _audio.GetDevices(AudioDirection.Input, forceRefresh: false, includeInactive: false);
            if (activeInputs.Any(d => string.Equals(d.Id, profile.InputDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                _audio.SetDefaultDevice(profile.InputDeviceId, _settings.SwitchCommunicationsRole);
                if (profile.InputVolumePercent is int iv)
                    _audio.SetDeviceVolume(profile.InputDeviceId, Math.Clamp(iv, 0, 100) / 100f);
                if (profile.MuteInput is bool micMute)
                    _audio.SetDeviceMute(profile.InputDeviceId, micMute);
            }
        }
        else
        {
            var curIn = _audio.GetDefaultDeviceId(AudioDirection.Input);
            if (!string.IsNullOrWhiteSpace(curIn))
            {
                if (profile.InputVolumePercent is int iv)
                    _audio.SetDeviceVolume(curIn, Math.Clamp(iv, 0, 100) / 100f);
                if (profile.MuteInput is bool micMute)
                    _audio.SetDeviceMute(curIn, micMute);
            }
        }

        _volumeGuard.ApplySettings(_settings);
        SyncVisualState(force: true);
        _flyout.RefreshIfVisible();
        StateUpdated?.Invoke();

        ShowFeedback(
            AudioDirection.Output,
            profile.Name,
            DeviceGlyph.Headset,
            profile.ColorHex,
            displayVol,
            displayMuted,
            Localization.T("ProfileSwitched"));
    }

    public void ToggleMicMuteGlobal() => ToggleMute(AudioDirection.Input);

    public void ToggleMute(AudioDirection direction)
    {
        var result = _audio.ToggleDefaultMute(direction);
        if (!result.Success || result.DeviceId is null) return;

        var pref = FindPreference(direction, result.DeviceId);
        var displayName = pref is not null && !string.IsNullOrWhiteSpace(pref.Alias) ? pref.Alias.Trim() : result.DeviceName;
        var glyph = GlyphCatalog.Resolve(pref?.IconGlyph, result.DeviceName, direction);
        var colorHex = GetDeviceColorHex(direction, result.DeviceId);
        var pct = (int)Math.Round(result.Volume * 100f);

        SyncDirection(direction, force: true);
        _flyout.RefreshIfVisible();
        StateUpdated?.Invoke();

        var labelKey = direction == AudioDirection.Input
            ? (result.Muted ? "MicMuted" : "MicUnmuted")
            : (result.Muted ? "Muted" : "Unmuted");

        ShowFeedback(direction, displayName, glyph, colorHex, pct, result.Muted, Localization.T(labelKey));
    }

    private AudioStateSnapshot CaptureAudioSnapshot()
    {
        var outId = _audio.GetDefaultDeviceId(AudioDirection.Output);
        var (outVol, _) = _audio.GetDeviceVolume(outId);
        var inId = _audio.GetDefaultDeviceId(AudioDirection.Input);
        var (inVol, inMuted) = _audio.GetDeviceVolume(inId);

        return new AudioStateSnapshot(
            outId,
            outId is not null ? (int)Math.Round(outVol * 100f) : null,
            inId,
            inId is not null ? (int)Math.Round(inVol * 100f) : null,
            inId is not null ? inMuted : null);
    }

    private void RestoreAudioSnapshot(AudioStateSnapshot snap)
    {
        _activeProfileId = null;

        if (!string.IsNullOrWhiteSpace(snap.OutputDeviceId))
        {
            var active = _audio.GetDevices(AudioDirection.Output, forceRefresh: false, includeInactive: false);
            if (active.Any(d => string.Equals(d.Id, snap.OutputDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                _audio.SetDefaultDevice(snap.OutputDeviceId, _settings.SwitchCommunicationsRole);
                if (snap.OutputVolumePercent is int ov)
                    _audio.SetDeviceVolume(snap.OutputDeviceId, Math.Clamp(ov, 0, 100) / 100f);
            }
        }

        if (!string.IsNullOrWhiteSpace(snap.InputDeviceId))
        {
            var active = _audio.GetDevices(AudioDirection.Input, forceRefresh: false, includeInactive: false);
            if (active.Any(d => string.Equals(d.Id, snap.InputDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                _audio.SetDefaultDevice(snap.InputDeviceId, _settings.SwitchCommunicationsRole);
                if (snap.InputVolumePercent is int iv)
                    _audio.SetDeviceVolume(snap.InputDeviceId, Math.Clamp(iv, 0, 100) / 100f);
                if (snap.InputMuted is bool im)
                    _audio.SetDeviceMute(snap.InputDeviceId, im);
            }
        }

        _volumeGuard.ApplySettings(_settings);
        SyncVisualState(force: true);
        _flyout.RefreshIfVisible();
        StateUpdated?.Invoke();

        var curOut = _audio.GetDefaultDeviceId(AudioDirection.Output);
        var pref = curOut is not null ? FindPreference(AudioDirection.Output, curOut) : null;
        ShowFeedback(
            AudioDirection.Output,
            pref?.DisplayName ?? Localization.T("NotSelected"),
            GlyphCatalog.Resolve(pref?.IconGlyph, pref?.Name ?? "", AudioDirection.Output),
            GetDeviceColorHex(AudioDirection.Output, curOut),
            snap.OutputVolumePercent,
            false,
            Localization.T("AutoProfileRestored"));
    }

    private void SetDirectionVolume(AudioDirection direction, string? activeDeviceId, float volume01)
    {
        var id = string.IsNullOrWhiteSpace(activeDeviceId) ? _audio.GetDefaultDeviceId(direction) : activeDeviceId;
        if (string.IsNullOrWhiteSpace(id)) return;

        // Respect Max Volume Cap / Mic Lock even when dragging inside Wolarin Audio
        var pref = FindPreference(direction, id);
        if (direction == AudioDirection.Output && pref?.MaxVolumePercent is int maxCap && maxCap > 0)
            volume01 = Math.Min(volume01, maxCap / 100f);
        if (direction == AudioDirection.Input && pref?.LockedVolumePercent is int lockPct && lockPct > 0)
            volume01 = lockPct / 100f;

        if (!_audio.SetDeviceVolume(id, volume01)) return;

        if (_settings.RememberDeviceVolume && pref is not null)
        {
            var pct = (int)Math.Round(Math.Clamp(volume01, 0f, 1f) * 100f);
            if (pref.SavedVolumePercent != pct)
            {
                pref.SavedVolumePercent = pct;
                _store.SaveDebounced(_settings);
            }
        }
    }

    private void EnableDevice(AudioDirection direction, string deviceId)
    {
        if (!_audio.TryEnableDevice(deviceId))
        {
            ShowFeedback(direction, Localization.T("EnableFailed"), DeviceGlyph.Speakers, "#F5B952", null, false);
            return;
        }

        _dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(250);
            _audio.InvalidateCache();
            _volumeGuard.ApplySettings(_settings);
            SyncVisualState(force: true);
            _flyout.RefreshIfVisible();
            StateUpdated?.Invoke();
        });
    }

    private void SelectDevice(
        AudioDirection direction,
        string id,
        string rawName,
        bool userInitiated,
        string? customCategory = null)
    {
        var previousId = _audio.GetDefaultDeviceId(direction);
        if (_settings.RememberDeviceVolume &&
            !string.IsNullOrWhiteSpace(previousId) &&
            !string.Equals(previousId, id, StringComparison.OrdinalIgnoreCase))
        {
            SaveCurrentVolumeForDevice(direction, previousId);
        }

        if (userInitiated)
        {
            _activeProfileId = null;
            _autoSwitchedTarget.Remove(direction);
            _autoSwitchFallback.Remove(direction);
        }

        _audio.SetDefaultDevice(id, _settings.SwitchCommunicationsRole);

        var pref = FindPreference(direction, id);
        if (_settings.RememberDeviceVolume && pref?.SavedVolumePercent is int savedPct)
        {
            var targetVol = savedPct;
            if (direction == AudioDirection.Output && pref.MaxVolumePercent is int cap && cap > 0)
                targetVol = Math.Min(targetVol, cap);
            if (direction == AudioDirection.Input && pref.LockedVolumePercent is int locked && locked > 0)
                targetVol = locked;
            _audio.SetDeviceVolume(id, Math.Clamp(targetVol, 0, 100) / 100f);
        }

        var (vol, muted) = _audio.GetDeviceVolume(id);
        var pct = (int)Math.Round(vol * 100f);
        var displayName = pref is not null && !string.IsNullOrWhiteSpace(pref.Alias) ? pref.Alias.Trim() : rawName;
        var glyph = GlyphCatalog.Resolve(pref?.IconGlyph, rawName, direction);
        var colorHex = GetDeviceColorHex(direction, id);
        var bat = _settings.ShowBluetoothBattery ? _battery.GetBatteryForDevice(rawName) : null;

        SetKnownActiveDevice(direction, id, rawName, displayName, glyph, colorHex, muted);
        _flyout.RefreshIfVisible();
        StateUpdated?.Invoke();

        ShowFeedback(direction, displayName, glyph, colorHex, pct, muted, customCategory, bat);
    }

    private void SaveCurrentVolumeForDevice(AudioDirection direction, string deviceId)
    {
        var (vol, _) = _audio.GetDeviceVolume(deviceId);
        var pct = (int)Math.Round(vol * 100f);
        var pref = FindPreference(direction, deviceId);
        if (pref is null || pref.SavedVolumePercent == pct) return;
        pref.SavedVolumePercent = pct;
        _store.SaveDebounced(_settings);
    }

    private void HandleTrayClick(AudioDirection direction, Forms.MouseButtons button)
    {
        if (button == Forms.MouseButtons.Left)
        {
            _flyout.HideFlyout();
            SwitchNext(direction);
            return;
        }

        if (button == Forms.MouseButtons.Middle && _settings.MiddleClickMute)
        {
            _flyout.HideFlyout();
            ToggleMute(direction);
            return;
        }

        if (button == Forms.MouseButtons.Right)
        {
            if (_flyout.IsVisible || _flyout.WasJustHidden)
            {
                _flyout.HideFlyout();
                return;
            }
            _flyout.ShowAtCursor(direction);
        }
    }

    private IReadOnlyList<DeviceRow> BuildTrayRows(AudioDirection direction, bool forceRefresh)
    {
        var preferences = Preferences(direction);
        var merged = _audio.GetDevicesWithPreferences(direction, preferences, includeUnlistedInactive: false, forceRefresh: forceRefresh);
        var hasPreferences = preferences.Count > 0;
        var prefById = preferences.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);

        if (forceRefresh) _battery.Invalidate();

        var rows = new List<DeviceRow>();
        var idx = 0;
        foreach (var dev in merged)
        {
            prefById.TryGetValue(dev.Id, out var pref);
            var enabled = pref?.Enabled ?? !hasPreferences;
            if (hasPreferences && !enabled && !dev.IsDefault) continue;
            if (!dev.IsActive && !_settings.ShowOfflineDevicesInTray) continue;

            var fallbackColor = DeviceColorPalette.ForIndex(idx++);
            var colorHex = DeviceColorPalette.Normalize(pref?.ColorHex, fallbackColor);
            var bat = dev.IsActive && _settings.ShowBluetoothBattery
                ? _battery.GetBatteryForDevice(dev.Name)
                : null;

            rows.Add(new DeviceRow
            {
                Id = dev.Id,
                Direction = direction,
                Name = dev.Name,
                Alias = pref?.Alias ?? "",
                Enabled = enabled,
                IsDefault = dev.IsDefault,
                State = dev.State,
                ColorHex = colorHex,
                IconGlyph = pref?.IconGlyph ?? nameof(DeviceGlyph.Auto),
                DirectHotkey = pref?.DirectHotkey ?? "",
                AutoSwitchOnConnect = pref?.AutoSwitchOnConnect ?? false,
                SavedVolumePercent = pref?.SavedVolumePercent,
                MaxVolumePercent = pref?.MaxVolumePercent,
                LockedVolumePercent = pref?.LockedVolumePercent,
                BatteryPercent = bat
            });
        }

        return rows;
    }

    private IReadOnlyList<ProfileRow> BuildProfileRows()
    {
        return _settings.Profiles.Select(p => new ProfileRow
        {
            Id = p.Id,
            Name = p.Name,
            ColorHex = p.ColorHex,
            OutputDeviceId = p.OutputDeviceId,
            OutputVolumePercent = p.OutputVolumePercent,
            InputDeviceId = p.InputDeviceId,
            InputVolumePercent = p.InputVolumePercent,
            MuteInput = p.MuteInput,
            Hotkey = p.Hotkey,
            TriggerProcesses = p.TriggerProcesses,
            AutoActivateOnProcess = p.AutoActivateOnProcess,
            IsActive = string.Equals(p.Id, _activeProfileId, StringComparison.OrdinalIgnoreCase)
        }).ToList();
    }

    private void SeedKnownStates()
    {
        try
        {
            foreach (var dir in new[] { AudioDirection.Output, AudioDirection.Input })
            {
                foreach (var dev in _audio.GetDevicesWithPreferences(dir, Preferences(dir), includeUnlistedInactive: false, forceRefresh: true))
                    _knownStates[dev.Id] = dev.State;
            }
        }
        catch { }
    }

    private void HandleDevicesChanged()
    {
        if (_disposed) return;
        _volumeGuard.ApplySettings(_settings);
        SyncVisualState(force: false);
        _flyout.RefreshIfVisible();
        StateUpdated?.Invoke();
    }

    private void HandleDeviceStateTransition(string deviceId, DeviceConnectionState newState)
    {
        if (_disposed) return;
        _knownStates.TryGetValue(deviceId, out var previousState);
        _knownStates[deviceId] = newState;

        if (!_settings.AutoSwitchEnabled) return;

        var direction = FindPreferenceDirection(deviceId) ?? _audio.TryGetDeviceDirection(deviceId);
        if (direction is null) return;

        var pref = FindPreference(direction.Value, deviceId);
        if (pref is null || !pref.AutoSwitchOnConnect) return;

        if (newState == DeviceConnectionState.Active && previousState != DeviceConnectionState.Active)
        {
            var currentId = _audio.GetDefaultDeviceId(direction.Value);
            if (!string.Equals(currentId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                _autoSwitchFallback[direction.Value] = currentId;
                _autoSwitchedTarget[direction.Value] = deviceId;

                _ = Task.Run(async () =>
                {
                    await Task.Delay(320);
                    _ = _dispatcher.BeginInvoke(() =>
                    {
                        if (_disposed) return;
                        SelectDeviceById(direction.Value, deviceId, userInitiated: false, customCategory: Localization.T("AutoSwitched"));
                    });
                });
            }
            return;
        }

        if (newState != DeviceConnectionState.Active &&
            _autoSwitchedTarget.TryGetValue(direction.Value, out var switchedId) &&
            string.Equals(switchedId, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            _autoSwitchedTarget.Remove(direction.Value);
            if (_autoSwitchFallback.TryGetValue(direction.Value, out var fallbackId) &&
                !string.IsNullOrWhiteSpace(fallbackId))
            {
                _autoSwitchFallback.Remove(direction.Value);
                _ = Task.Run(async () =>
                {
                    await Task.Delay(250);
                    _ = _dispatcher.BeginInvoke(() =>
                    {
                        if (_disposed) return;
                        var active = _audio.GetDevices(direction.Value, forceRefresh: true, includeInactive: false);
                        if (active.Any(d => string.Equals(d.Id, fallbackId, StringComparison.OrdinalIgnoreCase)))
                        {
                            SelectDeviceById(direction.Value, fallbackId, userInitiated: false, customCategory: Localization.T("AutoFallback"));
                        }
                    });
                });
            }
        }
    }

    private void SyncVisualState(bool force)
    {
        if (_disposed) return;
        try
        {
            if (_settings.ShowOutputIcon || force)
                SyncDirection(AudioDirection.Output, force);
            if (_settings.ShowInputIcon || force)
                SyncDirection(AudioDirection.Input, force);
        }
        catch { }
    }

    private void SyncDirection(AudioDirection direction, bool force)
    {
        if (direction == AudioDirection.Output && !_settings.ShowOutputIcon) return;
        if (direction == AudioDirection.Input && !_settings.ShowInputIcon) return;

        var id = _audio.GetDefaultDeviceId(direction);
        var (_, muted) = _audio.GetDeviceVolume(id);
        var previousId = direction == AudioDirection.Output ? _lastOutputId : _lastInputId;
        var previousMuted = direction == AudioDirection.Output ? _lastOutputMuted : _lastInputMuted;

        if (!force &&
            string.Equals(id, previousId, StringComparison.OrdinalIgnoreCase) &&
            muted == previousMuted)
            return;

        var devices = _audio.GetDevices(direction, forceRefresh: false, includeInactive: false);
        var device = devices.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        var pref = id is not null ? FindPreference(direction, id) : null;
        var rawName = device?.Name ?? pref?.Name ?? Localization.T("NotSelected");
        var displayName = pref is not null && !string.IsNullOrWhiteSpace(pref.Alias) ? pref.Alias.Trim() : rawName;
        var glyph = GlyphCatalog.Resolve(pref?.IconGlyph, rawName, direction);
        var colorHex = GetDeviceColorHex(direction, id, devices);

        SetKnownActiveDevice(direction, id, rawName, displayName, glyph, colorHex, muted);
    }

    private void SetKnownActiveDevice(
        AudioDirection direction,
        string? id,
        string rawName,
        string displayName,
        DeviceGlyph glyph,
        string colorHex,
        bool muted)
    {
        if (direction == AudioDirection.Output)
        {
            _lastOutputId = id;
            _lastOutputMuted = muted;
        }
        else
        {
            _lastInputId = id;
            _lastInputMuted = muted;
        }

        var style = ParseIconStyle(_settings.TrayIconStyle);
        var effectiveHex = _settings.UseDeviceColors
            ? colorHex
            : (direction == AudioDirection.Output ? DefaultOutputColor : DefaultInputColor);
        var renderKey = $"{glyph}|{effectiveHex}|{style}|{muted}";
        var lastKey = direction == AudioDirection.Output ? _lastOutputIconKey : _lastInputIconKey;

        if (!string.Equals(renderKey, lastKey, StringComparison.Ordinal))
        {
            ReplaceIcon(direction, glyph, ParseColor(effectiveHex), style, muted, renderKey);
        }

        var notifyIcon = direction == AudioDirection.Output ? _outputIcon : _inputIcon;
        var suffix = muted ? " (Mute)" : "";
        notifyIcon.Text = Truncate(
            string.Format(Localization.T(direction == AudioDirection.Output ? "TrayOutput" : "TrayInput"), displayName) + suffix,
            63);
    }

    private void ReplaceIcon(AudioDirection direction, DeviceGlyph glyph, Color color, TrayIconStyle style, bool muted, string renderKey)
    {
        var next = TrayIconFactory.CreateTrayIcon(glyph, color, style, muted);
        if (direction == AudioDirection.Output)
        {
            var prev = _outputIconImage;
            _outputIconImage = next;
            _lastOutputIconKey = renderKey;
            _outputIcon.Icon = next;
            prev.Dispose();
        }
        else
        {
            var prev = _inputIconImage;
            _inputIconImage = next;
            _lastInputIconKey = renderKey;
            _inputIcon.Icon = next;
            prev.Dispose();
        }
    }

    private void ShowFeedback(
        AudioDirection direction,
        string title,
        DeviceGlyph glyph,
        string colorHex,
        int? volumePercent,
        bool muted,
        string? customCategory = null,
        int? batteryPercent = null)
    {
        if (!_settings.ShowNotifications) return;

        var category = customCategory ?? Localization.T(direction == AudioDirection.Output ? "OutputSwitched" : "InputSwitched");
        if (_settings.UseGlassOsd)
        {
            _osd.ShowToast(category, title, glyph, colorHex, volumePercent, muted, _settings.OsdPosition, batteryPercent);
            return;
        }

        var icon = direction == AudioDirection.Output ? _outputIcon : _inputIcon;
        if (!icon.Visible) icon = direction == AudioDirection.Output ? _inputIcon : _outputIcon;
        if (!icon.Visible) return;
        icon.BalloonTipTitle = category;
        icon.BalloonTipText = title;
        icon.ShowBalloonTip(1600);
    }

    private List<DevicePreference> Preferences(AudioDirection direction) =>
        direction == AudioDirection.Output ? _settings.OutputDevices : _settings.InputDevices;

    private DevicePreference? FindPreference(AudioDirection direction, string id) =>
        Preferences(direction).FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));

    private AudioDirection? FindPreferenceDirection(string id)
    {
        if (_settings.OutputDevices.Any(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)))
            return AudioDirection.Output;
        if (_settings.InputDevices.Any(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)))
            return AudioDirection.Input;
        return null;
    }

    private string GetDeviceColorHex(AudioDirection direction, string? id, IReadOnlyList<AudioDeviceInfo>? devices = null)
    {
        var fallback = direction == AudioDirection.Output ? DefaultOutputColor : DefaultInputColor;
        if (!_settings.UseDeviceColors || string.IsNullOrWhiteSpace(id)) return fallback;

        var prefs = Preferences(direction);
        var prefIndex = prefs.FindIndex(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        var pref = prefIndex >= 0 ? prefs[prefIndex] : null;

        var devIndex = devices?.ToList().FindIndex(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) ?? 0;
        var paletteColor = DeviceColorPalette.ForIndex(Math.Max(prefIndex >= 0 ? prefIndex : devIndex, 0));
        return DeviceColorPalette.Normalize(pref?.ColorHex, paletteColor);
    }

    private static TrayIconStyle ParseIconStyle(string? style) =>
        Enum.TryParse<TrayIconStyle>(style, true, out var parsed) ? parsed : TrayIconStyle.WolarinGlass;

    private static Color ParseColor(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); }
        catch { return Color.FromArgb(127, 142, 201); }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _volumePollTimer.Stop();
        _devicesDebounceTimer.Stop();
        _profileAutomation.Dispose();
        _flyout.Close();
        _outputIcon.Visible = false;
        _inputIcon.Visible = false;
        _outputIcon.Dispose();
        _inputIcon.Dispose();
        _outputIconImage.Dispose();
        _inputIconImage.Dispose();
    }
}
