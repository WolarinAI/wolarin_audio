using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Media;
using WolarinAudio.Services;

namespace WolarinAudio;

public enum AudioDirection { Output, Input }

public enum DeviceConnectionState
{
    Active,
    Disabled,
    Unplugged,
    NotPresent
}

public enum DeviceGlyph
{
    Auto,
    Speakers,
    Headphones,
    Earbuds,
    Monitor,
    UsbDac,
    Microphone,
    Headset
}

public enum TrayIconStyle
{
    WolarinGlass,
    WolarinWave,
    MinimalGlow
}

public sealed class AudioDeviceInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required AudioDirection Direction { get; init; }
    public DeviceConnectionState State { get; init; } = DeviceConnectionState.Active;
    public bool IsDefault { get; init; }
    public bool IsDefaultCommunications { get; init; }
    public float Volume { get; init; } = 1f;
    public bool IsMuted { get; init; }
    public bool IsActive => State == DeviceConnectionState.Active;
}

public sealed class DevicePreference
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Alias { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string ColorHex { get; set; } = "";
    public string IconGlyph { get; set; } = nameof(DeviceGlyph.Auto);
    public string DirectHotkey { get; set; } = "";
    public bool AutoSwitchOnConnect { get; set; }
    public int? SavedVolumePercent { get; set; }
    public int? MaxVolumePercent { get; set; }
    public int? LockedVolumePercent { get; set; }

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? Name : Alias.Trim();
}

public sealed class AudioProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public string ColorHex { get; set; } = "#8B78FF";
    public string? OutputDeviceId { get; set; }
    public int? OutputVolumePercent { get; set; }
    public string? InputDeviceId { get; set; }
    public int? InputVolumePercent { get; set; }
    public bool? MuteInput { get; set; }
    public string Hotkey { get; set; } = "";
    public string TriggerProcesses { get; set; } = "";
    public bool AutoActivateOnProcess { get; set; }

    public IReadOnlyList<string> ParsedProcessNames() =>
        (TriggerProcesses ?? "")
            .Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? x[..^4] : x)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

public sealed class AppSettings
{
    public string Language { get; set; } = Services.Localization.DetectDefaultLanguage();
    public string Theme { get; set; } = "dark";
    public string PreferredDarkTheme { get; set; } = "dark";
    public bool StartMinimized { get; set; }
    public bool StartWithWindows { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public bool ShowOutputIcon { get; set; } = true;
    public bool ShowInputIcon { get; set; } = true;
    public bool UseDeviceColors { get; set; } = true;
    public string TrayIconStyle { get; set; } = nameof(WolarinAudio.TrayIconStyle.WolarinGlass);
    public bool ShowOfflineDevicesInTray { get; set; } = true;
    public bool SwitchCommunicationsRole { get; set; } = true;
    public bool RememberDeviceVolume { get; set; } = true;
    public bool AutoSwitchEnabled { get; set; } = true;
    public bool UseGlassOsd { get; set; } = true;
    public string OsdPosition { get; set; } = "Bottom";
    public bool MiddleClickMute { get; set; } = true;
    public int VolumeStepPercent { get; set; } = 4;
    public bool ShowBluetoothBattery { get; set; } = true;
    public bool ShowVuMeter { get; set; } = true;
    public bool ShowAppMixerInFlyout { get; set; } = true;
    public bool AutoProfilesEnabled { get; set; } = true;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public string OutputHotkey { get; set; } = "Ctrl+Alt+F11";
    public string InputHotkey { get; set; } = "Ctrl+Alt+F12";
    public string MicMuteHotkey { get; set; } = "Ctrl+Alt+M";
    public List<DevicePreference> OutputDevices { get; set; } = [];
    public List<DevicePreference> InputDevices { get; set; } = [];
    public List<AudioProfile> Profiles { get; set; } = [];
}

public sealed class DeviceRow : INotifyPropertyChanged
{
    private string _name = "";
    private string _alias = "";
    private bool _enabled;
    private bool _isDefault;
    private DeviceConnectionState _state = DeviceConnectionState.Active;
    private string _colorHex = DeviceColorPalette.Colors[0];
    private string _iconGlyph = nameof(DeviceGlyph.Auto);
    private string _directHotkey = "";
    private bool _autoSwitchOnConnect;
    private int? _savedVolumePercent;
    private int? _maxVolumePercent;
    private int? _lockedVolumePercent;
    private int? _batteryPercent;
    private int _currentVolumePercent;
    private bool _isMuted;
    private SolidColorBrush? _colorBrushCache;
    private SolidColorBrush? _softTintBrushCache;

    public required string Id { get; init; }
    public required AudioDirection Direction { get; init; }

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnChanged();
            OnChanged(nameof(DisplayName));
            OnChanged(nameof(HasAlias));
            OnChanged(nameof(ResolvedGlyph));
            OnChanged(nameof(GlyphPathData));
        }
    }

    public string Alias
    {
        get => _alias;
        set
        {
            var clean = value ?? "";
            if (_alias == clean) return;
            _alias = clean;
            OnChanged();
            OnChanged(nameof(DisplayName));
            OnChanged(nameof(HasAlias));
        }
    }

    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? Name : Alias.Trim();
    public bool HasAlias => !string.IsNullOrWhiteSpace(Alias) && !string.Equals(Alias.Trim(), Name, StringComparison.Ordinal);

    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled != value) { _enabled = value; OnChanged(); } }
    }

    public bool IsDefault
    {
        get => _isDefault;
        set
        {
            if (_isDefault == value) return;
            _isDefault = value;
            OnChanged();
            OnChanged(nameof(Status));
            OnChanged(nameof(StatusDotBrush));
            OnChanged(nameof(StatusBadgeBrush));
            OnChanged(nameof(StatusTextBrush));
        }
    }

    public DeviceConnectionState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            OnChanged();
            OnChanged(nameof(IsOnline));
            OnChanged(nameof(IsOffline));
            OnChanged(nameof(IsDisabledInWindows));
            OnChanged(nameof(CanRemove));
            OnChanged(nameof(CardOpacity));
            OnChanged(nameof(Status));
            OnChanged(nameof(StatusDotBrush));
            OnChanged(nameof(StatusBadgeBrush));
            OnChanged(nameof(StatusTextBrush));
        }
    }

    public bool IsOnline => State == DeviceConnectionState.Active;
    public bool IsOffline => State != DeviceConnectionState.Active;
    public bool IsDisabledInWindows => State == DeviceConnectionState.Disabled;
    public bool CanRemove => !IsOnline;
    public double CardOpacity => IsOnline ? 1.0 : 0.64;

    public string ColorHex
    {
        get => _colorHex;
        set
        {
            var normalized = DeviceColorPalette.Normalize(value, DeviceColorPalette.Colors[0]);
            if (_colorHex == normalized) return;
            _colorHex = normalized;
            _colorBrushCache = null;
            _softTintBrushCache = null;
            OnChanged();
            OnChanged(nameof(ColorBrush));
            OnChanged(nameof(SoftTintBrush));
        }
    }

    public string IconGlyph
    {
        get => _iconGlyph;
        set
        {
            var normalized = GlyphCatalog.Normalize(value);
            if (_iconGlyph == normalized) return;
            _iconGlyph = normalized;
            OnChanged();
            OnChanged(nameof(ResolvedGlyph));
            OnChanged(nameof(GlyphPathData));
        }
    }

    public DeviceGlyph ResolvedGlyph => GlyphCatalog.Resolve(IconGlyph, Name, Direction);
    public string GlyphPathData => GlyphCatalog.GetWpfPath(ResolvedGlyph);

    public string DirectHotkey
    {
        get => _directHotkey;
        set
        {
            var clean = value?.Trim() ?? "";
            if (_directHotkey == clean) return;
            _directHotkey = clean;
            OnChanged();
            OnChanged(nameof(HasDirectHotkey));
        }
    }

    public bool HasDirectHotkey => !string.IsNullOrWhiteSpace(DirectHotkey);

    public bool AutoSwitchOnConnect
    {
        get => _autoSwitchOnConnect;
        set { if (_autoSwitchOnConnect != value) { _autoSwitchOnConnect = value; OnChanged(); } }
    }

    public int? SavedVolumePercent
    {
        get => _savedVolumePercent;
        set
        {
            if (_savedVolumePercent == value) return;
            _savedVolumePercent = value;
            OnChanged();
            OnChanged(nameof(VolumeHint));
        }
    }

    public int? MaxVolumePercent
    {
        get => _maxVolumePercent;
        set
        {
            if (_maxVolumePercent == value) return;
            _maxVolumePercent = value;
            OnChanged();
            OnChanged(nameof(GuardHint));
            OnChanged(nameof(HasGuardHint));
        }
    }

    public int? LockedVolumePercent
    {
        get => _lockedVolumePercent;
        set
        {
            if (_lockedVolumePercent == value) return;
            _lockedVolumePercent = value;
            OnChanged();
            OnChanged(nameof(GuardHint));
            OnChanged(nameof(HasGuardHint));
        }
    }

    public string GuardHint
    {
        get
        {
            if (Direction == AudioDirection.Output && MaxVolumePercent is int max)
                return string.Format(Localization.T("GuardMaxShort"), max);
            if (Direction == AudioDirection.Input && LockedVolumePercent is int locked)
                return string.Format(Localization.T("GuardLockShort"), locked);
            return "";
        }
    }

    public bool HasGuardHint => !string.IsNullOrEmpty(GuardHint);

    public int? BatteryPercent
    {
        get => _batteryPercent;
        set
        {
            if (_batteryPercent == value) return;
            _batteryPercent = value;
            OnChanged();
            OnChanged(nameof(HasBattery));
            OnChanged(nameof(BatteryText));
            OnChanged(nameof(BatteryBrush));
        }
    }

    public bool HasBattery => IsOnline && BatteryPercent.HasValue;
    public string BatteryText => BatteryPercent is int b ? $"{b}%" : "";

    public SolidColorBrush BatteryBrush => BatteryPercent switch
    {
        int b when b <= 20 => FrozenBrush(ThemeManager.IsLight ? "#B3261E" : "#FF9A9A"),
        int b when b <= 45 => FrozenBrush("#F5B952"),
        _ => FrozenBrush(ThemeManager.IsLight ? "#0B7A55" : "#7BE3B8")
    };

    public int CurrentVolumePercent
    {
        get => _currentVolumePercent;
        set { if (_currentVolumePercent != value) { _currentVolumePercent = value; OnChanged(); } }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set { if (_isMuted != value) { _isMuted = value; OnChanged(); } }
    }

    public string VolumeHint => SavedVolumePercent is int v ? $"{v}%" : "";

    public SolidColorBrush ColorBrush
    {
        get
        {
            if (_colorBrushCache is not null) return _colorBrushCache;
            var brush = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(ColorHex));
            brush.Freeze();
            _colorBrushCache = brush;
            return brush;
        }
    }

    public SolidColorBrush SoftTintBrush
    {
        get
        {
            if (_softTintBrushCache is not null) return _softTintBrushCache;
            var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(ColorHex);
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(42, c.R, c.G, c.B));
            brush.Freeze();
            _softTintBrushCache = brush;
            return brush;
        }
    }

    public string Status => State switch
    {
        DeviceConnectionState.Active when IsDefault => Localization.T("StatusCurrent"),
        DeviceConnectionState.Active => Localization.T("StatusOnline"),
        DeviceConnectionState.Disabled => Localization.T("StatusDisabled"),
        _ => Localization.T("StatusOffline")
    };

    public SolidColorBrush StatusDotBrush => State switch
    {
        DeviceConnectionState.Active when IsDefault => FrozenBrush(ThemeManager.IsLight ? "#0B7A55" : "#7BE3B8"),
        DeviceConnectionState.Active => FrozenBrush(ThemeManager.IsLight ? "#5B63E8" : "#A9B8FF"),
        DeviceConnectionState.Disabled => FrozenBrush("#F5B952"),
        _ => FrozenBrush("#7C86A4")
    };

    public SolidColorBrush StatusBadgeBrush => State switch
    {
        DeviceConnectionState.Active when IsDefault => FrozenBrush(ThemeManager.IsLight ? "#1D0B7A55" : "#247BE3B8"),
        DeviceConnectionState.Active => FrozenBrush(ThemeManager.IsLight ? "#1F6F7BEA" : "#268B78FF"),
        DeviceConnectionState.Disabled => FrozenBrush("#26F5B952"),
        _ => FrozenBrush("#1E7C86A4")
    };

    public SolidColorBrush StatusTextBrush => State switch
    {
        DeviceConnectionState.Active when IsDefault => FrozenBrush(ThemeManager.IsLight ? "#0B7A55" : "#7BE3B8"),
        DeviceConnectionState.Active => FrozenBrush(ThemeManager.IsLight ? "#34408F" : "#DCE1FF"),
        DeviceConnectionState.Disabled => FrozenBrush(ThemeManager.IsLight ? "#B45309" : "#FDE68A"),
        _ => FrozenBrush(ThemeManager.IsLight ? "#68738D" : "#A6AFC6")
    };

    private static SolidColorBrush FrozenBrush(string hex)
    {
        var b = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public void RefreshLocalization()
    {
        OnChanged(nameof(Status));
        OnChanged(nameof(VolumeHint));
        OnChanged(nameof(GuardHint));
        OnChanged(nameof(HasGuardHint));
        OnChanged(nameof(StatusDotBrush));
        OnChanged(nameof(StatusBadgeBrush));
        OnChanged(nameof(StatusTextBrush));
        OnChanged(nameof(BatteryBrush));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class ProfileRow : INotifyPropertyChanged
{
    private string _name = "";
    private string _colorHex = "#8B78FF";
    private string? _outputDeviceId;
    private string _outputSummary = "";
    private int? _outputVolumePercent;
    private string? _inputDeviceId;
    private string _inputSummary = "";
    private int? _inputVolumePercent;
    private bool? _muteInput;
    private string _hotkey = "";
    private string _triggerProcesses = "";
    private bool _autoActivateOnProcess;
    private bool _isActive;
    private SolidColorBrush? _colorBrush;

    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];

    public string Name { get => _name; set { if (_name != value) { _name = value; OnChanged(); } } }

    public string ColorHex
    {
        get => _colorHex;
        set
        {
            var n = DeviceColorPalette.Normalize(value, "#8B78FF");
            if (_colorHex == n) return;
            _colorHex = n;
            _colorBrush = null;
            OnChanged();
            OnChanged(nameof(ColorBrush));
        }
    }

    public SolidColorBrush ColorBrush
    {
        get
        {
            if (_colorBrush is not null) return _colorBrush;
            var b = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(ColorHex));
            b.Freeze();
            _colorBrush = b;
            return b;
        }
    }

    public string? OutputDeviceId { get => _outputDeviceId; set { _outputDeviceId = value; OnChanged(); } }
    public string OutputSummary { get => _outputSummary; set { _outputSummary = value; OnChanged(); } }
    public int? OutputVolumePercent { get => _outputVolumePercent; set { _outputVolumePercent = value; OnChanged(); } }
    public string? InputDeviceId { get => _inputDeviceId; set { _inputDeviceId = value; OnChanged(); } }
    public string InputSummary { get => _inputSummary; set { _inputSummary = value; OnChanged(); } }
    public int? InputVolumePercent { get => _inputVolumePercent; set { _inputVolumePercent = value; OnChanged(); } }
    public bool? MuteInput { get => _muteInput; set { _muteInput = value; OnChanged(); OnChanged(nameof(MicActionHint)); OnChanged(nameof(HasMicAction)); } }

    public string Hotkey
    {
        get => _hotkey;
        set { _hotkey = value?.Trim() ?? ""; OnChanged(); OnChanged(nameof(HasHotkey)); }
    }
    public bool HasHotkey => !string.IsNullOrWhiteSpace(Hotkey);

    public string TriggerProcesses
    {
        get => _triggerProcesses;
        set { _triggerProcesses = value?.Trim() ?? ""; OnChanged(); OnChanged(nameof(HasTriggers)); }
    }
    public bool HasTriggers => AutoActivateOnProcess && !string.IsNullOrWhiteSpace(TriggerProcesses);

    public bool AutoActivateOnProcess
    {
        get => _autoActivateOnProcess;
        set { _autoActivateOnProcess = value; OnChanged(); OnChanged(nameof(HasTriggers)); }
    }

    public bool IsActive { get => _isActive; set { if (_isActive != value) { _isActive = value; OnChanged(); } } }

    public bool HasMicAction => MuteInput.HasValue;
    public string MicActionHint => MuteInput switch
    {
        true => Localization.T("ProfileMicMuteBadge"),
        false => Localization.T("ProfileMicUnmuteBadge"),
        _ => ""
    };

    public AudioProfile ToModel() => new()
    {
        Id = Id,
        Name = Name,
        ColorHex = ColorHex,
        OutputDeviceId = OutputDeviceId,
        OutputVolumePercent = OutputVolumePercent,
        InputDeviceId = InputDeviceId,
        InputVolumePercent = InputVolumePercent,
        MuteInput = MuteInput,
        Hotkey = Hotkey,
        TriggerProcesses = TriggerProcesses,
        AutoActivateOnProcess = AutoActivateOnProcess
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class AppAudioSessionRow : INotifyPropertyChanged
{
    private int _volumePercent;
    private bool _isMuted;

    public required string SessionKey { get; init; }
    public int ProcessId { get; init; }
    public required string DisplayName { get; init; }
    public ImageSource? AppIcon { get; init; }
    public bool HasIcon => AppIcon is not null;

    public int VolumePercent
    {
        get => _volumePercent;
        set
        {
            var clamped = Math.Clamp(value, 0, 100);
            if (_volumePercent == clamped) return;
            _volumePercent = clamped;
            OnChanged();
            OnChanged(nameof(VolumeText));
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            OnChanged();
            OnChanged(nameof(VolumeText));
            OnChanged(nameof(MuteOpacity));
        }
    }

    public string VolumeText => IsMuted ? "Mute" : $"{VolumePercent}%";
    public double MuteOpacity => IsMuted ? 0.52 : 1.0;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class DeviceRows : ObservableCollection<DeviceRow> { }
public sealed class ProfileRows : ObservableCollection<ProfileRow> { }

public static class DeviceColorPalette
{
    public static readonly string[] Colors =
    [
        "#7F8EC9", // Wolarin Periwinkle
        "#8B78FF", // Wolarin Violet Glow
        "#5B7BFF", // Wolarin Cobalt
        "#5BE3C2", // Wolarin Aurora Mint
        "#38BDF8", // Wolarin Sky
        "#7BE3B8", // Wolarin OK Mint
        "#FF6B8A", // Wolarin Ember Rose
        "#FFA45B", // Wolarin Dawn Amber
        "#B9A6FF", // Wolarin Lavender
        "#2BC3C0", // Wolarin Ocean Teal
        "#F43F5E", // Crimson
        "#6366F1", // Indigo
        "#A3AFCB", // Platinum
        "#5F6C9E"  // Slate Facet
    ];

    public static string ForIndex(int index) => Colors[Math.Abs(index) % Colors.Length];

    public static string Normalize(string? value, string fallback)
    {
        var candidate = value?.Trim() ?? "";
        if (candidate.Length == 7 && candidate[0] == '#' &&
            int.TryParse(candidate[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            return candidate.ToUpperInvariant();
        return fallback;
    }
}

public static class GlyphCatalog
{
    public const string WolarinWavePath = "M14,40 C26,40 30,90 40,90 C52,90 54,40 60,40 C66,40 68,90 80,90 C90,90 94,40 106,40";

    public static readonly DeviceGlyph[] All =
    [
        DeviceGlyph.Auto,
        DeviceGlyph.Speakers,
        DeviceGlyph.Headphones,
        DeviceGlyph.Earbuds,
        DeviceGlyph.Monitor,
        DeviceGlyph.UsbDac,
        DeviceGlyph.Microphone,
        DeviceGlyph.Headset
    ];

    public static string Normalize(string? glyph)
    {
        if (Enum.TryParse<DeviceGlyph>(glyph, true, out var parsed))
            return parsed.ToString();
        return nameof(DeviceGlyph.Auto);
    }

    public static DeviceGlyph Parse(string? glyph) =>
        Enum.TryParse<DeviceGlyph>(glyph, true, out var parsed) ? parsed : DeviceGlyph.Auto;

    public static DeviceGlyph Resolve(string? configuredGlyph, string deviceName, AudioDirection direction)
    {
        var parsed = Parse(configuredGlyph);
        if (parsed != DeviceGlyph.Auto) return parsed;
        return Detect(deviceName, direction);
    }

    public static DeviceGlyph Detect(string deviceName, AudioDirection direction)
    {
        var n = (deviceName ?? "").ToLowerInvariant();
        if (direction == AudioDirection.Input)
        {
            if (n.Contains("headset") || n.Contains("гарнитур") || n.Contains("головной телефон") ||
                n.Contains("hands-free") || n.Contains("buds") || n.Contains("airpods"))
                return DeviceGlyph.Headset;
            return DeviceGlyph.Microphone;
        }

        if (n.Contains("buds") || n.Contains("airpods") || n.Contains("earbuds") || n.Contains("tws") ||
            n.Contains("freebuds") || n.Contains("pods") || n.Contains("вкладыш"))
            return DeviceGlyph.Earbuds;

        if (n.Contains("наушник") || n.Contains("headphone") || n.Contains("headset") || n.Contains("гарнитур") ||
            n.Contains("головной") || n.Contains("hands-free") || n.Contains("hyperx") || n.Contains("arctis") ||
            n.Contains("cloud") || n.Contains("wh-1000") || n.Contains("airpods max") || n.Contains("bose"))
            return DeviceGlyph.Headphones;

        if (n.Contains("nvidia") || n.Contains("amd high definition") || n.Contains("hdmi") ||
            n.Contains("displayport") || n.Contains("monitor") || n.Contains("монитор") ||
            n.Contains("2462w") || n.Contains("r240hy") || n.Contains("lg ultragear") || n.Contains("benq"))
            return DeviceGlyph.Monitor;

        if (n.Contains("usbaudio") || n.Contains("usb audio") || n.Contains("dac") || n.Contains("цап") ||
            n.Contains("focusrite") || n.Contains("scarlett") || n.Contains("fiio") || n.Contains("audient") ||
            n.Contains("topping") || n.Contains("sound blaster") || n.Contains("steinberg") || n.Contains("motu"))
            return DeviceGlyph.UsbDac;

        return DeviceGlyph.Speakers;
    }

    public static string GetWpfPath(DeviceGlyph glyph) => glyph switch
    {
        DeviceGlyph.Headphones => "M4,13 A8,8 0 0,1 20,13 V18 A2,2 0 0,1 18,20 H17 A1.5,1.5 0 0,1 15.5,18.5 V14.5 A1.5,1.5 0 0,1 17,13 H18.5 A6.5,6.5 0 0,0 5.5,13 H7 A1.5,1.5 0 0,1 8.5,14.5 V18.5 A1.5,1.5 0 0,1 7,20 H6 A2,2 0 0,1 4,18 Z",
        DeviceGlyph.Earbuds => "M6.5,5 A3.5,3.5 0 0,1 10,8.5 V10.5 A3.5,3.5 0 0,1 8.2,13.5 V18.5 A1.2,1.2 0 0,1 5.8,18.5 V13.5 A3.5,3.5 0 0,1 3,10 V8.5 A3.5,3.5 0 0,1 6.5,5 Z M17.5,5 A3.5,3.5 0 0,1 21,8.5 V10 A3.5,3.5 0 0,1 18.2,13.5 V18.5 A1.2,1.2 0 0,1 15.8,18.5 V13.5 A3.5,3.5 0 0,1 14,10.5 V8.5 A3.5,3.5 0 0,1 17.5,5 Z",
        DeviceGlyph.Monitor => "M3,5.5 A2,2 0 0,1 5,3.5 H19 A2,2 0 0,1 21,5.5 V14.5 A2,2 0 0,1 19,16.5 H13.5 V19 H16.5 A1,1 0 0,1 16.5,21 H7.5 A1,1 0 0,1 7.5,19 H10.5 V16.5 H5 A2,2 0 0,1 3,14.5 Z M5.5,6 V14 H18.5 V6 Z",
        DeviceGlyph.UsbDac => "M4,9.5 A1.5,1.5 0 0,1 7,9.5 V14.5 A1.5,1.5 0 0,1 4,14.5 Z M10.5,5 A1.5,1.5 0 0,1 13.5,5 V19 A1.5,1.5 0 0,1 10.5,19 Z M17,8 A1.5,1.5 0 0,1 20,8 V16 A1.5,1.5 0 0,1 17,16 Z",
        DeviceGlyph.Microphone => "M12,3 A3.2,3.2 0 0,1 15.2,6.2 V11.5 A3.2,3.2 0 0,1 8.8,11.5 V6.2 A3.2,3.2 0 0,1 12,3 Z M6.5,11.5 A1,1 0 0,1 8.5,11.5 A3.5,3.5 0 0,0 15.5,11.5 A1,1 0 0,1 17.5,11.5 A5.5,5.5 0 0,1 13,16.9 V19 H15.5 A1,1 0 0,1 15.5,21 H8.5 A1,1 0 0,1 8.5,19 H11 V16.9 A5.5,5.5 0 0,1 6.5,11.5 Z",
        DeviceGlyph.Headset => "M4,12.5 A8,8 0 0,1 20,12.5 V16.5 A2,2 0 0,1 18,18.5 H17 V20 A1.5,1.5 0 0,1 15.5,21.5 H12.5 A1,1 0 0,1 12.5,19.5 H15 V18.5 A1.5,1.5 0 0,1 15.5,17 V13.5 A1.5,1.5 0 0,1 17,12 H18.5 A6.5,6.5 0 0,0 5.5,12 H7 A1.5,1.5 0 0,1 8.5,13.5 V17 A1.5,1.5 0 0,1 7,18.5 H6 A2,2 0 0,1 4,16.5 Z",
        _ => "M3.5,9.5 H7.8 L13.2,5 A1,1 0 0,1 14.8,5.8 V18.2 A1,1 0 0,1 13.2,19 L7.8,14.5 H3.5 A1.5,1.5 0 0,1 2,13 V11 A1.5,1.5 0 0,1 3.5,9.5 Z M17.5,8.2 A5.5,5.5 0 0,1 17.5,15.8 A1,1 0 1,1 16.1,14.4 A3.5,3.5 0 0,0 16.1,9.6 A1,1 0 1,1 17.5,8.2 Z M20.2,5.6 A9,9 0 0,1 20.2,18.4 A1,1 0 1,1 18.8,17 A7,7 0 0,0 18.8,7 A1,1 0 1,1 20.2,5.6 Z"
    };

    public static string GetLabel(DeviceGlyph glyph) => Localization.T("Glyph" + glyph);
}
