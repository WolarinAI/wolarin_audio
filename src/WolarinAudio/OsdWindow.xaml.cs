using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WolarinAudio.Services;
using Forms = System.Windows.Forms;

namespace WolarinAudio;

public partial class OsdWindow : Window
{
    private readonly DispatcherTimer _hideTimer;

    public OsdWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1650) };
        _hideTimer.Tick += (_, _) => FadeOut();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            ThemeManager.MakeNonActivatingOverlay(hwnd, clickThrough: true);
        };
    }

    public void ShowToast(
        string category,
        string title,
        DeviceGlyph glyph,
        string colorHex,
        int? volumePercent,
        bool muted,
        string position,
        int? batteryPercent = null)
    {
        _hideTimer.Stop();

        var accentHex = muted ? "#FF6B6B" : colorHex;
        var accent = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(
            DeviceColorPalette.Normalize(accentHex, "#7F8EC9"));
        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();

        IconBadge.Background = accentBrush;
        IconPath.Data = Geometry.Parse(GlyphCatalog.GetWpfPath(glyph));
        CategoryText.Text = category;
        TitleText.Text = title;

        if (batteryPercent is int bat)
        {
            BatteryBadge.Visibility = Visibility.Visible;
            BatteryText.Text = $"🔋 {bat}%";
        }
        else
        {
            BatteryBadge.Visibility = Visibility.Collapsed;
        }

        if (volumePercent.HasValue)
        {
            var pct = Math.Clamp(volumePercent.Value, 0, 100);
            VolumeBarHost.Visibility = Visibility.Visible;
            VolumeText.Visibility = Visibility.Visible;
            VolumeText.Text = muted ? "Mute" : $"{pct}%";
            VolumeFillBar.Background = muted ? (System.Windows.Media.Brush)FindResource("ErrorBrush") : accentBrush;
            VolumeFillBar.Width = muted ? 0 : Math.Max(0, 1.9 * pct);
        }
        else
        {
            VolumeBarHost.Visibility = Visibility.Collapsed;
            VolumeText.Visibility = Visibility.Collapsed;
        }

        UpdateLayout();
        PositionOnPrimaryScreen(position);

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        var fromY = string.Equals(position, "Top", StringComparison.OrdinalIgnoreCase) ? -14 : 14;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        PillShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });

        _hideTimer.Start();
    }

    private void PositionOnPrimaryScreen(string position)
    {
        var screen = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens.FirstOrDefault();
        if (screen is null) return;
        var work = screen.WorkingArea;

        var scaleX = 1.0;
        var scaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            scaleX = source.CompositionTarget.TransformToDevice.M11;
            scaleY = source.CompositionTarget.TransformToDevice.M22;
        }
        else
        {
            using var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
            scaleX = g.DpiX / 96.0;
            scaleY = g.DpiY / 96.0;
        }

        var workLeft = work.Left / scaleX;
        var workTop = work.Top / scaleY;
        var workWidth = work.Width / scaleX;
        var workBottom = work.Bottom / scaleY;

        Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = DesiredSize.Width > 0 ? DesiredSize.Width : 320;
        var h = DesiredSize.Height > 0 ? DesiredSize.Height : 96;

        Left = workLeft + (workWidth - w) / 2.0;
        Top = string.Equals(position, "Top", StringComparison.OrdinalIgnoreCase)
            ? workTop + 14
            : workBottom - h - 18;
    }

    private void FadeOut()
    {
        _hideTimer.Stop();
        var anim = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(210))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        anim.Completed += (_, _) =>
        {
            if (Opacity <= 0.02) Hide();
        };
        BeginAnimation(OpacityProperty, anim);
    }
}
