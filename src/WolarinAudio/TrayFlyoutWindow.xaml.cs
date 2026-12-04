using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WolarinAudio.Services;
using Forms = System.Windows.Forms;

namespace WolarinAudio;

public partial class TrayFlyoutWindow : Window
{
    private const string SpeakerWavePath = "M3.5,9.5 H7.8 L13.2,5 A1,1 0 0,1 14.8,5.8 V18.2 A1,1 0 0,1 13.2,19 L7.8,14.5 H3.5 A1.5,1.5 0 0,1 2,13 V11 A1.5,1.5 0 0,1 3.5,9.5 Z M17.5,8.2 A5.5,5.5 0 0,1 17.5,15.8 A1,1 0 1,1 16.1,14.4 A3.5,3.5 0 0,0 16.1,9.6 A1,1 0 1,1 17.5,8.2 Z";
    private const string SpeakerMutePath = "M3.5,9.5 H7.8 L13.2,5 A1,1 0 0,1 14.8,5.8 V18.2 A1,1 0 0,1 13.2,19 L7.8,14.5 H3.5 A1.5,1.5 0 0,1 2,13 V11 A1.5,1.5 0 0,1 3.5,9.5 Z M16.4,9.2 L20.8,13.6 M20.8,9.2 L16.4,13.6";

    private static readonly Geometry SpeakerWaveGeometry = CreateFrozenGeometry(SpeakerWavePath);
    private static readonly Geometry SpeakerMuteGeometry = CreateFrozenGeometry(SpeakerMutePath);

    private readonly AudioDeviceService _audio;
    private readonly Func<AudioDirection, bool, IReadOnlyList<DeviceRow>> _rowsProvider;
    private readonly Action<AudioDirection, string> _selectDevice;
    private readonly Action<AudioDirection> _switchNext;
    private readonly Action<AudioDirection> _toggleMute;
    private readonly Action<AudioDirection, string?, float> _setVolume;
    private readonly Action<AudioDirection, string> _enableDevice;
    private readonly Action _openSettings;
    private readonly Action _exitApp;

    private AudioDirection _direction = AudioDirection.Output;
    private string? _activeDeviceId;
    private bool _updatingVolume;
    private DateTimeOffset _lastHiddenAt = DateTimeOffset.MinValue;
    private System.Drawing.Point _anchorCursor;
    private bool _isReady;

    public TrayFlyoutWindow(
        AudioDeviceService audio,
        Func<AudioDirection, bool, IReadOnlyList<DeviceRow>> rowsProvider,
        Action<AudioDirection, string> selectDevice,
        Action<AudioDirection> switchNext,
        Action<AudioDirection> toggleMute,
        Action<AudioDirection, string?, float> setVolume,
        Action<AudioDirection, string> enableDevice,
        Action openSettings,
        Action exitApp)
    {
        InitializeComponent();
        _audio = audio;
        _rowsProvider = rowsProvider;
        _selectDevice = selectDevice;
        _switchNext = switchNext;
        _toggleMute = toggleMute;
        _setVolume = setVolume;
        _enableDevice = enableDevice;
        _openSettings = openSettings;
        _exitApp = exitApp;

        SourceInitialized += (_, _) =>
        {
            ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: true, stripSystemMenu: true);
            ThemeManager.MakeToolWindow(this);
            _isReady = true;
        };
        Loaded += (_, _) =>
        {
            ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: true, stripSystemMenu: true);
            PositionNearAnchor();
        };
        SizeChanged += (_, _) =>
        {
            if (IsVisible) PositionNearAnchor();
        };
    }

    public bool WasJustHidden => (DateTimeOffset.UtcNow - _lastHiddenAt).TotalMilliseconds < 220;

    public void ShowAtCursor(AudioDirection direction)
    {
        _anchorCursor = Forms.Cursor.Position;
        _direction = direction;
        OutputsSegment.IsChecked = direction == AudioDirection.Output;
        InputsSegment.IsChecked = direction == AudioDirection.Input;

        RefreshContent(forceRefresh: false);

        if (_isReady)
            ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: true, stripSystemMenu: true);

        PositionNearAnchor();
        Show();
        UpdateLayout();
        PositionNearAnchor();
        Activate();
    }

    public void RefreshIfVisible()
    {
        if (!IsVisible) return;
        RefreshContent(forceRefresh: false);
        UpdateLayout();
        PositionNearAnchor();
    }

    private void RefreshContent(bool forceRefresh)
    {
        var rows = _rowsProvider(_direction, forceRefresh);
        DevicesList.ItemsSource = rows;
        EmptyStateText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshVolumeBar(rows);
    }

    private void RefreshVolumeBar(IReadOnlyList<DeviceRow>? rows = null)
    {
        _updatingVolume = true;
        try
        {
            var activeRow = (rows ?? DevicesList.ItemsSource as IEnumerable<DeviceRow>)?
                .FirstOrDefault(x => x.IsDefault);
            var defaultId = activeRow?.Id ?? _audio.GetDefaultDeviceId(_direction);
            _activeDeviceId = defaultId;

            ActiveDeviceHeaderText.Text = activeRow?.DisplayName
                ?? Services.Localization.T("NotSelected");

            var (vol, muted) = _audio.GetDeviceVolume(defaultId);
            var pct = (int)Math.Round(vol * 100f);
            VolumeSlider.IsEnabled = !string.IsNullOrWhiteSpace(defaultId);
            MuteButton.IsEnabled = !string.IsNullOrWhiteSpace(defaultId);
            VolumeSlider.Value = pct;
            VolumePercentText.Text = muted ? "Mute" : $"{pct}%";

            if (muted)
            {
                MuteGlyph.Data = SpeakerMuteGeometry;
                MuteGlyph.Stroke = (System.Windows.Media.Brush)FindResource("ErrorBrush");
                MuteGlyph.StrokeThickness = 1.6;
                MuteGlyph.Fill = (System.Windows.Media.Brush)FindResource("ErrorBrush");
            }
            else
            {
                MuteGlyph.Data = SpeakerWaveGeometry;
                MuteGlyph.Stroke = null;
                MuteGlyph.StrokeThickness = 0;
                MuteGlyph.Fill = (System.Windows.Media.Brush)FindResource("TextBrush");
            }
        }
        finally
        {
            _updatingVolume = false;
        }
    }

    private void PositionNearAnchor()
    {
        var screen = Forms.Screen.FromPoint(_anchorCursor);
        var working = screen.WorkingArea;

        var dpiScaleX = 1.0;
        var dpiScaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }
        else
        {
            using var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
            dpiScaleX = g.DpiX / 96.0;
            dpiScaleY = g.DpiY / 96.0;
        }

        var workLeft = working.Left / dpiScaleX;
        var workTop = working.Top / dpiScaleY;
        var workRight = working.Right / dpiScaleX;
        var workBottom = working.Bottom / dpiScaleY;
        var cursorX = _anchorCursor.X / dpiScaleX;
        var cursorY = _anchorCursor.Y / dpiScaleY;

        var width = ActualWidth > 10 ? ActualWidth : Width;
        double height;
        if (ActualHeight > 10)
        {
            height = Math.Min(MaxHeight, ActualHeight);
        }
        else
        {
            Measure(new System.Windows.Size(width, MaxHeight));
            height = Math.Min(MaxHeight, Math.Max(260, DesiredSize.Height));
        }

        const double horizontalMargin = 18;
        const double verticalMargin = 18;

        var left = cursorX - width / 2.0;
        left = Math.Clamp(left, workLeft + horizontalMargin, Math.Max(workLeft + horizontalMargin, workRight - width - horizontalMargin));

        var top = cursorY > (workTop + workBottom) / 2.0
            ? workBottom - height - verticalMargin
            : workTop + verticalMargin;

        Left = Math.Round(left);
        Top = Math.Round(Math.Clamp(top, workTop + verticalMargin, Math.Max(workTop + verticalMargin, workBottom - height - verticalMargin)));
    }

    private void DirectionSegmentChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _direction = InputsSegment.IsChecked == true ? AudioDirection.Input : AudioDirection.Output;
        RefreshContent(forceRefresh: false);
        UpdateLayout();
        PositionNearAnchor();
    }

    private void DeviceRowClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        if (!row.IsOnline) return;
        _selectDevice(_direction, row.Id);
    }

    private void EnableDeviceClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        _enableDevice(_direction, row.Id);
    }

    private void VolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume || !IsLoaded) return;
        var pct = (int)Math.Round(e.NewValue);
        VolumePercentText.Text = $"{pct}%";
        _setVolume(_direction, _activeDeviceId, pct / 100f);
    }

    private void MuteClick(object sender, RoutedEventArgs e)
    {
        _toggleMute(_direction);
        RefreshVolumeBar();
    }

    private void WindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!VolumeSlider.IsEnabled) return;
        var step = e.Delta > 0 ? 4 : -4;
        var next = Math.Clamp(VolumeSlider.Value + step, 0, 100);
        VolumeSlider.Value = next;
        e.Handled = true;
    }

    private void RefreshClick(object sender, RoutedEventArgs e)
    {
        _audio.InvalidateCache();
        RefreshContent(forceRefresh: true);
        UpdateLayout();
        PositionNearAnchor();
    }

    private void NextDeviceClick(object sender, RoutedEventArgs e) => _switchNext(_direction);

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _openSettings();
    }

    private void ExitClick(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _exitApp();
    }

    private void WindowDeactivated(object sender, EventArgs e) => HideFlyout();

    private void WindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideFlyout();
            e.Handled = true;
        }
    }

    public void HideFlyout()
    {
        if (!IsVisible) return;
        _lastHiddenAt = DateTimeOffset.UtcNow;
        Hide();
    }

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        var g = Geometry.Parse(pathData);
        g.Freeze();
        return g;
    }
}
