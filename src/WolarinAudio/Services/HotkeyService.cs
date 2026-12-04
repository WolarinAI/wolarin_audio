using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace WolarinAudio.Services;

public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int OutputId = 0xB001;
    private const int InputId = 0xB002;
    private const int MicMuteId = 0xB003;
    private const int DirectBaseId = 0xB100;
    private const int ProfileBaseId = 0xB500;

    private readonly IntPtr _handle;
    private readonly HwndSource _source;
    private readonly List<int> _registeredIds = [];
    private readonly Dictionary<int, (AudioDirection Direction, string DeviceId)> _directMap = [];
    private readonly Dictionary<int, string> _profileMap = [];

    public event EventHandler? OutputRequested;
    public event EventHandler? InputRequested;
    public event EventHandler? MicMuteRequested;
    public event EventHandler<(AudioDirection Direction, string DeviceId)>? DeviceRequested;
    public event EventHandler<string>? ProfileRequested;

    public HotkeyService(Window owner)
    {
        _handle = new WindowInteropHelper(owner).EnsureHandle();
        _source = HwndSource.FromHwnd(_handle);
        _source.AddHook(WndProc);
    }

    public IReadOnlyList<string> Register(AppSettings settings)
    {
        Unregister();
        var failures = new List<string>();
        RegisterOne(OutputId, settings.OutputHotkey, Localization.T("OutputLabel"), failures);
        RegisterOne(InputId, settings.InputHotkey, Localization.T("InputLabel"), failures);
        RegisterOne(MicMuteId, settings.MicMuteHotkey, Localization.T("MicMuteLabel"), failures);

        var nextId = DirectBaseId;
        foreach (var pref in settings.OutputDevices)
        {
            if (string.IsNullOrWhiteSpace(pref.DirectHotkey)) continue;
            if (RegisterOne(nextId, pref.DirectHotkey, pref.DisplayName, failures))
            {
                _directMap[nextId] = (AudioDirection.Output, pref.Id);
                nextId++;
            }
        }

        foreach (var pref in settings.InputDevices)
        {
            if (string.IsNullOrWhiteSpace(pref.DirectHotkey)) continue;
            if (RegisterOne(nextId, pref.DirectHotkey, pref.DisplayName, failures))
            {
                _directMap[nextId] = (AudioDirection.Input, pref.Id);
                nextId++;
            }
        }

        var nextProfileId = ProfileBaseId;
        foreach (var profile in settings.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Hotkey)) continue;
            if (RegisterOne(nextProfileId, profile.Hotkey, profile.Name, failures))
            {
                _profileMap[nextProfileId] = profile.Id;
                nextProfileId++;
            }
        }

        return failures;
    }

    private bool RegisterOne(int id, string text, string label, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!TryParse(text, out var modifiers, out var virtualKey))
        {
            failures.Add(string.Format(Localization.T("HotkeyInvalid"), label, text));
            return false;
        }

        if (!RegisterHotKey(_handle, id, modifiers | 0x4000, virtualKey))
        {
            failures.Add(string.Format(Localization.T("HotkeyBusy"), label, text));
            return false;
        }

        _registeredIds.Add(id);
        return true;
    }

    public static bool TryFormatKeyEvent(System.Windows.Input.KeyEventArgs e, out string formatted)
    {
        formatted = "";
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.DeadCharProcessed)
            return false;

        var parts = new List<string>();
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        var isFunctionKey = key >= Key.F1 && key <= Key.F24;
        if (parts.Count == 0 && !isFunctionKey)
            return false;

        var keyLabel = key >= Key.D0 && key <= Key.D9
            ? ((int)(key - Key.D0)).ToString()
            : key.ToString();
        if (string.IsNullOrWhiteSpace(keyLabel)) return false;

        parts.Add(keyLabel);
        formatted = string.Join("+", parts);
        return true;
    }

    private static bool TryParse(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= 0x0002; break;
                case "alt": modifiers |= 0x0001; break;
                case "shift": modifiers |= 0x0004; break;
                case "win": case "windows": modifiers |= 0x0008; break;
                default: return false;
            }
        }

        try
        {
            var rawKey = parts[^1];
            if (rawKey.Length == 1 && char.IsDigit(rawKey[0]))
                rawKey = "D" + rawKey;
            var key = (Key)new KeyConverter().ConvertFromString(rawKey)!;
            virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            return virtualKey != 0;
        }
        catch
        {
            return false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey) return IntPtr.Zero;
        handled = true;
        var id = wParam.ToInt32();
        if (id == OutputId) OutputRequested?.Invoke(this, EventArgs.Empty);
        else if (id == InputId) InputRequested?.Invoke(this, EventArgs.Empty);
        else if (id == MicMuteId) MicMuteRequested?.Invoke(this, EventArgs.Empty);
        else if (_directMap.TryGetValue(id, out var target)) DeviceRequested?.Invoke(this, target);
        else if (_profileMap.TryGetValue(id, out var profileId)) ProfileRequested?.Invoke(this, profileId);
        return IntPtr.Zero;
    }

    private void Unregister()
    {
        foreach (var id in _registeredIds)
            UnregisterHotKey(_handle, id);
        _registeredIds.Clear();
        _directMap.Clear();
        _profileMap.Clear();
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(WndProc);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
