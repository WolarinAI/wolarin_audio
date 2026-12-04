using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace WolarinAudio.Services;

/// <summary>
/// Wolarin spatial soft-glass design system — 1:1 token alignment with E:\Projects\Wolarin
/// (mobile-app/lib/ui/tokens.dart &amp; web/app/globals.css).
/// </summary>
public static class ThemeManager
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmSystemBackdropType = 38;

    private const int CornerRound = 2;
    private const int BackdropMica = 2;
    private const int BackdropAcrylic = 3; // DWMSBT_TRANSIENTWINDOW
    private const int BackdropMicaAlt = 4; // DWMSBT_TABBEDWINDOW (hardware-cached glass, zero drag stutter)

    private sealed record WolarinPalette(
        bool IsLight,
        string WindowTint,
        string FlyoutTint,
        string OsdTint,
        string Orb1,
        string Orb2,
        string Orb3,
        string CardGlass,
        string CardGlassHover,
        string CardGlassActive,
        string CardGlassSubtle,
        string CardBorder,
        string CardBorderStrong,
        string PillTrack,
        string PillActive,
        string ControlGlass,
        string ControlGlassHover,
        string ControlBorder,
        string InputGlass,
        string PopupBackground,
        string Divider,
        string Text,
        string Muted,
        string Subtle,
        string ChipText,
        string ChipBg,
        string ChipBorder,
        string Accent,
        string PrimaryBtnStart,
        string PrimaryBtnMid,
        string PrimaryBtnEnd,
        string PrimaryBtnText,
        string Success,
        string Error,
        string Warning,
        string ToggleOff,
        string ToggleOn,
        string SliderTrack,
        string SliderFill,
        string LogoStart,
        string LogoEnd,
        string DwmBorder);

    private static readonly WolarinPalette DarkPalette = new(
        IsLight: false,
        WindowTint: "#B207080C",
        FlyoutTint: "#C40A0D16",
        OsdTint: "#DA0B0E17",
        Orb1: "#2A3560",
        Orb2: "#1B2440",
        Orb3: "#6254C4",
        CardGlass: "#26B9C6FF",
        CardGlassHover: "#38B9C6FF",
        CardGlassActive: "#368B78FF",
        CardGlassSubtle: "#58080A12",
        CardBorder: "#26FFFFFF",
        CardBorderStrong: "#48FFFFFF",
        PillTrack: "#7A080A12",
        PillActive: "#2EB9C6FF",
        ControlGlass: "#1EB9C6FF",
        ControlGlassHover: "#33B9C6FF",
        ControlBorder: "#30FFFFFF",
        InputGlass: "#85080A12",
        PopupBackground: "#F20D101A",
        Divider: "#22FFFFFF",
        Text: "#F2F4FC",
        Muted: "#A6AFC6",
        Subtle: "#7C86A4",
        ChipText: "#DCE1FF",
        ChipBg: "#2E8B78FF",
        ChipBorder: "#66A9B8FF",
        Accent: "#A9B8FF",
        PrimaryBtnStart: "#F6F8FF",
        PrimaryBtnMid: "#C8D2EA",
        PrimaryBtnEnd: "#9AA8C7",
        PrimaryBtnText: "#0B0E17",
        Success: "#7BE3B8",
        Error: "#FF9A9A",
        Warning: "#F5B952",
        ToggleOff: "#33B9C6FF",
        ToggleOn: "#7BE3B8",
        SliderTrack: "#2EB9C6FF",
        SliderFill: "#F2F4FC",
        LogoStart: "#F2F4FC",
        LogoEnd: "#7F8EC9",
        DwmBorder: "#2B3452");

    private static readonly WolarinPalette LightPalette = new(
        IsLight: true,
        WindowTint: "#B8EDF0F8",
        FlyoutTint: "#D2F1F4FB",
        OsdTint: "#E6F4F7FE",
        Orb1: "#C3D0F7",
        Orb2: "#D9DFF1",
        Orb3: "#A8B4F2",
        CardGlass: "#ACFFFFFF",
        CardGlassHover: "#D8FFFFFF",
        CardGlassActive: "#D6E3E8FF",
        CardGlassSubtle: "#82FFFFFF",
        CardBorder: "#264A5894",
        CardBorderStrong: "#484A5894",
        PillTrack: "#224B5675",
        PillActive: "#E8FFFFFF",
        ControlGlass: "#9EFFFFFF",
        ControlGlassHover: "#D8FFFFFF",
        ControlBorder: "#2B4A5894",
        InputGlass: "#CCFFFFFF",
        PopupBackground: "#F5F7FCFF",
        Divider: "#204B5675",
        Text: "#12151F",
        Muted: "#4A5368",
        Subtle: "#68738D",
        ChipText: "#34408F",
        ChipBg: "#246F7BEA",
        ChipBorder: "#596F7BEA",
        Accent: "#5B63E8",
        PrimaryBtnStart: "#2B365E",
        PrimaryBtnMid: "#3E4A72",
        PrimaryBtnEnd: "#4B598E",
        PrimaryBtnText: "#FFFFFF",
        Success: "#0B7A55",
        Error: "#B3261E",
        Warning: "#D97706",
        ToggleOff: "#304B5675",
        ToggleOn: "#0B7A55",
        SliderTrack: "#264B5675",
        SliderFill: "#3E4A72",
        LogoStart: "#1A2140",
        LogoEnd: "#6C7DD0",
        DwmBorder: "#C5CEE6");

    private static readonly WolarinPalette AuroraPalette = DarkPalette with
    {
        Orb1 = "#194C4B",
        Orb2 = "#2A245D",
        Orb3 = "#5BE3C2",
        CardGlassActive = "#305BE3C2",
        ChipText = "#C8FFF2",
        ChipBg = "#285BE3C2",
        ChipBorder = "#665BE3C2",
        Accent = "#5BE3C2",
        PrimaryBtnStart = "#E8FFF9",
        PrimaryBtnMid = "#9BF0DC",
        PrimaryBtnEnd = "#7A6BFF",
        ToggleOn = "#5BE3C2",
        LogoStart = "#E8FFF9",
        LogoEnd = "#5BE3C2",
        DwmBorder = "#254B4C"
    };

    private static readonly WolarinPalette EmberPalette = DarkPalette with
    {
        Orb1 = "#583024",
        Orb2 = "#4A1E34",
        Orb3 = "#FF5B8A",
        CardGlassActive = "#32FFA45B",
        ChipText = "#FFE2C8",
        ChipBg = "#2CFFA45B",
        ChipBorder = "#66FFA45B",
        Accent = "#FFA45B",
        PrimaryBtnStart = "#FFF4EB",
        PrimaryBtnMid = "#FFC294",
        PrimaryBtnEnd = "#FF7A99",
        ToggleOn = "#FFA45B",
        LogoStart = "#FFF2E6",
        LogoEnd = "#FF7A8F",
        DwmBorder = "#52323A"
    };

    private static readonly WolarinPalette MintPalette = DarkPalette with
    {
        Orb1 = "#1E4B44",
        Orb2 = "#1A3D52",
        Orb3 = "#5BC8E3",
        CardGlassActive = "#307BE3B8",
        ChipText = "#D4FFF0",
        ChipBg = "#287BE3B8",
        ChipBorder = "#667BE3B8",
        Accent = "#7BE3B8",
        PrimaryBtnStart = "#F0FFF9",
        PrimaryBtnMid = "#A8EBD0",
        PrimaryBtnEnd = "#72C7DE",
        ToggleOn = "#7BE3B8",
        LogoStart = "#EEFFF8",
        LogoEnd = "#5BC8E3",
        DwmBorder = "#244A4A"
    };

    private static readonly WolarinPalette OceanPalette = DarkPalette with
    {
        Orb1 = "#144854",
        Orb2 = "#1D3263",
        Orb3 = "#3A7BD5",
        CardGlassActive = "#322BC3C0",
        ChipText = "#CFF8FF",
        ChipBg = "#2A2BC3C0",
        ChipBorder = "#662BC3C0",
        Accent = "#2BC3C0",
        PrimaryBtnStart = "#ECFCFF",
        PrimaryBtnMid = "#9CE0E8",
        PrimaryBtnEnd = "#669AE0",
        ToggleOn = "#2BC3C0",
        LogoStart = "#EBFAFF",
        LogoEnd = "#3A7BD5",
        DwmBorder = "#22425B"
    };

    public static string CurrentTheme { get; private set; } = "dark";
    public static string ConfiguredTheme { get; private set; } = "dark";
    public static string PreferredDarkTheme { get; private set; } = "dark";
    public static bool IsLight => string.Equals(CurrentTheme, "light", StringComparison.OrdinalIgnoreCase);

    private static UserPreferenceChangedEventHandler? _sysThemeHandler;

    public static void StartSystemThemeWatch(Action onSystemThemeChanged)
    {
        StopSystemThemeWatch();
        _sysThemeHandler = (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General) return;
            if (string.Equals(ConfiguredTheme, "auto", StringComparison.OrdinalIgnoreCase))
                onSystemThemeChanged();
        };
        SystemEvents.UserPreferenceChanged += _sysThemeHandler;
    }

    public static void StopSystemThemeWatch()
    {
        if (_sysThemeHandler is null) return;
        SystemEvents.UserPreferenceChanged -= _sysThemeHandler;
        _sysThemeHandler = null;
    }

    public static void Apply(string? theme, string? preferredDarkTheme, params Window?[] windows)
    {
        PreferredDarkTheme = NormalizeDarkTheme(preferredDarkTheme);
        Apply(theme, windows);
    }

    public static void Apply(string? theme, params Window?[] windows)
    {
        ConfiguredTheme = NormalizeConfiguredTheme(theme);
        CurrentTheme = ConfiguredTheme == "auto"
            ? (IsSystemLightTheme() ? "light" : PreferredDarkTheme)
            : ConfiguredTheme;
        var p = GetPalette(CurrentTheme);

        if (System.Windows.Application.Current is not null)
        {
            var res = System.Windows.Application.Current.Resources;
            SetBrush(res, "WindowTintBrush", p.WindowTint);
            SetBrush(res, "FlyoutTintBrush", p.FlyoutTint);
            SetBrush(res, "OsdTintBrush", p.OsdTint);
            SetBrush(res, "Orb1Brush", p.Orb1);
            SetBrush(res, "Orb2Brush", p.Orb2);
            SetBrush(res, "Orb3Brush", p.Orb3);
            SetBrush(res, "CardGlassBrush", p.CardGlass);
            SetBrush(res, "CardGlassHoverBrush", p.CardGlassHover);
            SetBrush(res, "CardGlassActiveBrush", p.CardGlassActive);
            SetBrush(res, "CardGlassSubtleBrush", p.CardGlassSubtle);
            SetBrush(res, "CardBorderBrush", p.CardBorder);
            SetBrush(res, "CardBorderStrongBrush", p.CardBorderStrong);
            SetBrush(res, "PillTrackBrush", p.PillTrack);
            SetBrush(res, "PillActiveBrush", p.PillActive);
            SetBrush(res, "ControlGlassBrush", p.ControlGlass);
            SetBrush(res, "ControlGlassHoverBrush", p.ControlGlassHover);
            SetBrush(res, "ControlBorderBrush", p.ControlBorder);
            SetBrush(res, "InputGlassBrush", p.InputGlass);
            SetBrush(res, "PopupBackgroundBrush", p.PopupBackground);
            SetBrush(res, "DividerBrush", p.Divider);
            SetBrush(res, "TextBrush", p.Text);
            SetBrush(res, "MutedBrush", p.Muted);
            SetBrush(res, "SubtleBrush", p.Subtle);
            SetBrush(res, "ChipTextBrush", p.ChipText);
            SetBrush(res, "ChipBgBrush", p.ChipBg);
            SetBrush(res, "ChipBorderBrush", p.ChipBorder);
            SetBrush(res, "AccentBrush", p.Accent);
            SetBrush(res, "PrimaryBtnTextBrush", p.PrimaryBtnText);
            SetBrush(res, "SuccessBrush", p.Success);
            SetBrush(res, "ErrorBrush", p.Error);
            SetBrush(res, "WarningBrush", p.Warning);
            SetBrush(res, "ToggleOffBrush", p.ToggleOff);
            SetBrush(res, "ToggleOnBrush", p.ToggleOn);
            SetBrush(res, "SliderTrackBrush", p.SliderTrack);
            SetBrush(res, "SliderFillBrush", p.SliderFill);

            // Signature Wolarin platinum metallic pill gradient (--btn)
            var primaryGrad = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(1, 1)
            };
            primaryGrad.GradientStops.Add(new GradientStop(ParseColor(p.PrimaryBtnStart), 0.0));
            primaryGrad.GradientStops.Add(new GradientStop(ParseColor(p.PrimaryBtnMid), 0.52));
            primaryGrad.GradientStops.Add(new GradientStop(ParseColor(p.PrimaryBtnEnd), 1.0));
            primaryGrad.Freeze();
            res["PrimaryButtonBrush"] = primaryGrad;

            // Signature Wolarin W-wave emblem stroke gradient
            var logoGrad = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(1, 0)
            };
            logoGrad.GradientStops.Add(new GradientStop(ParseColor(p.LogoStart), 0.0));
            logoGrad.GradientStops.Add(new GradientStop(ParseColor(p.LogoEnd), 1.0));
            logoGrad.Freeze();
            res["WolarinLogoBrush"] = logoGrad;

            // Radial ambient glass orbs (matching globals.css orb1/orb2/orb3)
            res["Orb1RadialBrush"] = CreateOrbRadial(p.Orb1);
            res["Orb2RadialBrush"] = CreateOrbRadial(p.Orb2);
            res["Orb3RadialBrush"] = CreateOrbRadial(p.Orb3);
        }

        foreach (var w in windows)
        {
            if (w is not null)
                ApplyGlassBackdrop(w, preferAcrylic: w is TrayFlyoutWindow, stripSystemMenu: true);
        }
    }

    public static void ApplyGlassBackdrop(Window window, bool preferAcrylic = true, bool clickThrough = false, bool stripSystemMenu = true)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        // Strip WS_SYSMENU so Windows 11 DWM never draws a ghost native [x] button over custom glass headers
        if (stripSystemMenu)
        {
            const int gwlStyle = -16;
            const int wsSysMenu = 0x00080000;
            var style = GetWindowLong(handle, gwlStyle);
            if ((style & wsSysMenu) != 0)
            {
                SetWindowLong(handle, gwlStyle, style & ~wsSysMenu);
                SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
            }
        }

        if (HwndSource.FromHwnd(handle)?.CompositionTarget is HwndTarget target)
            target.BackgroundColor = Colors.Transparent;

        var margins = new Margins(-1, -1, -1, -1);
        DwmExtendFrameIntoClientArea(handle, ref margins);

        var p = GetPalette(CurrentTheme);
        var dark = p.IsLight ? 0 : 1;
        DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));

        var corner = CornerRound;
        DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref corner, sizeof(int));

        var border = ColorFromHex(p.DwmBorder);
        DwmSetWindowAttribute(handle, DwmBorderColor, ref border, sizeof(int));

        var backdrop = preferAcrylic ? BackdropAcrylic : BackdropMicaAlt;
        var hr = DwmSetWindowAttribute(handle, DwmSystemBackdropType, ref backdrop, sizeof(int));
        if (hr != 0)
        {
            var fallback = BackdropMica;
            DwmSetWindowAttribute(handle, DwmSystemBackdropType, ref fallback, sizeof(int));
        }

        if (clickThrough)
            MakeNonActivatingOverlay(handle, clickThrough: true);
    }

    public static void MakeNonActivatingOverlay(IntPtr handle, bool clickThrough)
    {
        if (handle == IntPtr.Zero) return;
        const int gwlExStyle = -20;
        const int wsExToolWindow = 0x00000080;
        const int wsExNoActivate = 0x08000000;
        const int wsExTransparent = 0x00000020;

        var exStyle = GetWindowLong(handle, gwlExStyle);
        exStyle |= wsExToolWindow | wsExNoActivate;
        if (clickThrough) exStyle |= wsExTransparent;
        SetWindowLong(handle, gwlExStyle, exStyle);
    }

    public static void MakeToolWindow(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        const int gwlExStyle = -20;
        const int wsExToolWindow = 0x00000080;
        var exStyle = GetWindowLong(handle, gwlExStyle);
        SetWindowLong(handle, gwlExStyle, exStyle | wsExToolWindow);
    }

    private static string NormalizeConfiguredTheme(string? theme) => (theme ?? "").Trim().ToLowerInvariant() switch
    {
        "auto" => "auto",
        "light" => "light",
        "aurora" => "aurora",
        "ember" => "ember",
        "mint" => "mint",
        "ocean" => "ocean",
        _ => "dark"
    };

    private static string NormalizeDarkTheme(string? theme) => (theme ?? "").Trim().ToLowerInvariant() switch
    {
        "aurora" => "aurora",
        "ember" => "ember",
        "mint" => "mint",
        "ocean" => "ocean",
        _ => "dark"
    };

    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch
        {
            return false;
        }
    }

    private static WolarinPalette GetPalette(string theme) => theme switch
    {
        "light" => LightPalette,
        "aurora" => AuroraPalette,
        "ember" => EmberPalette,
        "mint" => MintPalette,
        "ocean" => OceanPalette,
        _ => DarkPalette
    };

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var brush = new SolidColorBrush(ParseColor(hex));
        brush.Freeze();
        res[key] = brush;
    }

    private static RadialGradientBrush CreateOrbRadial(string hex)
    {
        var c = ParseColor(hex);
        var grad = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(c, 0.0),
                new GradientStop(System.Windows.Media.Color.FromArgb(0, c.R, c.G, c.B), 1.0)
            }
        };
        grad.Freeze();
        return grad;
    }

    private static System.Windows.Media.Color ParseColor(string hex) =>
        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);

    private static int ColorFromHex(string hex)
    {
        var c = ParseColor(hex);
        return c.R | (c.G << 8) | (c.B << 16);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins(int left, int right, int top, int bottom)
    {
        public int Left = left;
        public int Right = right;
        public int Top = top;
        public int Bottom = bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
