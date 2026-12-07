using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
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
    private readonly AudioSessionService _sessions;
    private readonly Func<AppSettings> _settingsProvider;
    private readonly Func<AudioDirection, bool, IReadOnlyList<DeviceRow>> _rowsProvider;
    private readonly Func<IReadOnlyList<ProfileRow>> _profilesProvider;
    private readonly Action<AudioDirection, string> _selectDevice;
    private readonly Action<string> _applyProfile;
    private readonly Action<AudioDirection> _switchNext;
    private readonly Action<AudioDirection> _toggleMute;
    private readonly Action<AudioDirection, string?, float> _setVolume;
    private readonly Action<AudioDirection, string> _enableDevice;
    private readonly Action _openSettings;
    private readonly Action _exitApp;
    private readonly DispatcherTimer _vuTimer;

    private AudioDirection _direction = AudioDirection.Output;
    private string? _activeDeviceId;
    private bool _updatingVolume;
    private bool _updatingSessions;
    private bool _mixerExpanded;
    private double _smoothedPeak;
    private DateTimeOffset _lastHiddenAt = DateTimeOffset.MinValue;
    private System.Drawing.Point _anchorCursor;
    private bool _isReady;

    public TrayFlyoutWindow(
        AudioDeviceService audio,
        AudioSessionService sessions,
        Func<AppSettings> settingsProvider,
        Func<AudioDirection, bool, IReadOnlyList<DeviceRow>> rowsProvider,
        Func<IReadOnlyList<ProfileRow>> profilesProvider,
        Action<AudioDirection, string> selectDevice,
        Action<string> applyProfile,
        Action<AudioDirection> switchNext,
        Action<AudioDirection> toggleMute,
        Action<AudioDirection, string?, float> setVolume,
        Action<AudioDirection, string> enableDevice,
        Action openSettings,
        Action exitApp)
    {
        InitializeComponent();
        _audio = audio;
        _sessions = sessions;
        _settingsProvider = settingsProvider;
        _rowsProvider = rowsProvider;
        _profilesProvider = profilesProvider;
        _selectDevice = selectDevice;
        _applyProfile = applyProfile;
        _switchNext = switchNext;
        _toggleMute = toggleMute;
        _setVolume = setVolume;
        _enableDevice = enableDevice;
        _openSettings = openSettings;
        _exitApp = exitApp;

        // Lightweight 20fps VU-meter timer that ONLY runs while flyout is visible (0% CPU when closed)
        _vuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _vuTimer.Tick += (_, _) => UpdateVuMeter();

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

    public void SetMixerExpandedForPreview(bool expanded)
    {
        _mixerExpanded = expanded;
        MixerListHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        MixerChevron.Text = expanded ? "▴" : "▾";
        if (expanded) RefreshAppSessions();
    }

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

        if (_settingsProvider().ShowVuMeter)
            _vuTimer.Start();
    }

    public void RefreshIfVisible()
    {
        if (!IsVisible) return;
        // Never rebuild sliders out from under the user's pointer mid-drag
        if (Mouse.Captured is System.Windows.Controls.Slider) return;
        RefreshContent(forceRefresh: false);
        UpdateLayout();
        PositionNearAnchor();
    }

    private void RefreshContent(bool forceRefresh)
    {
        var settings = _settingsProvider();

        // Quick profiles strip
        var profiles = _profilesProvider();
        QuickProfilesList.ItemsSource = profiles;
        QuickProfilesList.Visibility = profiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Devices list
        var rows = _rowsProvider(_direction, forceRefresh);
        DevicesList.ItemsSource = rows;
        EmptyStateText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // VU Meter visibility
        VuMeterHost.Visibility = settings.ShowVuMeter ? Visibility.Visible : Visibility.Collapsed;
        if (!settings.ShowVuMeter) _vuTimer.Stop();

        // Per-App Volume Mixer (Outputs only)
        var showMixer = settings.ShowAppMixerInFlyout && _direction == AudioDirection.Output;
        AppMixerSection.Visibility = showMixer ? Visibility.Visible : Visibility.Collapsed;
        if (showMixer) RefreshAppSessions();

        RefreshVolumeBar(rows);
    }

    private void RefreshAppSessions()
    {
        _updatingSessions = true;
        try
        {
            var list = _sessions.GetActiveSessions();
            MixerCountText.Text = list.Count.ToString();
            AppSessionsList.ItemsSource = list;
            EmptySessionsText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updatingSessions = false;
        }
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

    private void UpdateVuMeter()
    {
        if (!IsVisible || string.IsNullOrWhiteSpace(_activeDeviceId))
        {
            _vuTimer.Stop();
            return;
        }

        var raw = _audio.GetDevicePeakLevel(_activeDeviceId);
        // Smooth rise + natural decay for pleasing Apple-style audio signal bar
        _smoothedPeak = raw > _smoothedPeak ? raw : (_smoothedPeak * 0.72 + raw * 0.28);
        var hostWidth = VuMeterHost.ActualWidth;
        if (hostWidth > 10)
            VuMeterBar.Width = Math.Clamp(_smoothedPeak, 0, 1) * hostWidth;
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

    private void QuickProfileClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ProfileRow prof) return;
        _applyProfile(prof.Id);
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

    private void ToggleMixerClick(object sender, MouseButtonEventArgs e)
    {
        _mixerExpanded = !_mixerExpanded;
        MixerListHost.Visibility = _mixerExpanded ? Visibility.Visible : Visibility.Collapsed;
        MixerChevron.Text = _mixerExpanded ? "▴" : "▾";
        if (_mixerExpanded) RefreshAppSessions();
        UpdateLayout();
        PositionNearAnchor();
    }

    private void AppSessionVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSessions || !IsLoaded) return;
        if ((sender as FrameworkElement)?.DataContext is not AppAudioSessionRow row) return;
        var pct = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        if (row.VolumePercent == pct && !row.IsMuted) return;
        row.VolumePercent = pct;
        if (pct > 0 && row.IsMuted) row.IsMuted = false;
        _sessions.QueueSessionVolume(row.SessionKey, pct / 100f);
    }

    private void AppSessionMuteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AppAudioSessionRow row) return;
        row.IsMuted = _sessions.ToggleSessionMute(row.SessionKey);
    }

    private void VolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolume || !IsLoaded) return;
        var pct = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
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
        var step = Math.Clamp(_settingsProvider().VolumeStepPercent, 1, 20);
        var delta = e.Delta > 0 ? step : -step;

        // If cursor is over an app-mixer slider, adjust that specific app's volume smoothly
        if (FindAncestorSlider(e.OriginalSource as DependencyObject) is { DataContext: AppAudioSessionRow appRow } appSlider)
        {
            var next = Math.Clamp(appRow.VolumePercent + delta, 0, 100);
            if (next != appRow.VolumePercent || (next > 0 && appRow.IsMuted))
            {
                appRow.VolumePercent = next;
                if (next > 0 && appRow.IsMuted) appRow.IsMuted = false;
                appSlider.SetCurrentValue(System.Windows.Controls.Primitives.RangeBase.ValueProperty, (double)next);
                _sessions.QueueSessionVolume(appRow.SessionKey, next / 100f);
            }
            e.Handled = true;
            return;
        }

        if (!VolumeSlider.IsEnabled) return;
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + delta, 0, 100);
        e.Handled = true;
    }

    private static System.Windows.Controls.Slider? FindAncestorSlider(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is System.Windows.Controls.Slider slider) return slider;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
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
        _vuTimer.Stop();
        _smoothedPeak = 0;
        VuMeterBar.Width = 0;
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
