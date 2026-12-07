using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WolarinAudio.Services;
using AppLocalization = WolarinAudio.Services.Localization;
using WpfControls = System.Windows.Controls;

namespace WolarinAudio;

public partial class MainWindow : Window
{
    private readonly AudioDeviceService _audio;
    private readonly BluetoothBatteryService _battery;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly Action<AudioDirection, string> _quickSelect;
    private readonly Action<AudioDirection, string> _enableDevice;
    private readonly Action<string> _applyProfile;
    private readonly Func<string?> _getActiveProfileId;
    private readonly Action<string> _previewOsd;

    private bool _allowClose;
    private bool _initializing = true;
    private string _outputHotkeyValue = "";
    private string _inputHotkeyValue = "";
    private string _micMuteHotkeyValue = "";
    private string? _latestUpdateUrl;
    private System.Windows.Point _dragStartPoint;
    private DeviceRow? _dragSourceRow;

    public DeviceRows OutputRows { get; } = [];
    public DeviceRows InputRows { get; } = [];
    public ProfileRows ProfileRows { get; } = [];

    public event EventHandler? SettingsSaved;
    public event EventHandler? HideRequested;

    public MainWindow(
        AudioDeviceService audio,
        BluetoothBatteryService battery,
        SettingsStore store,
        AppSettings settings,
        Action<AudioDirection, string> quickSelect,
        Action<AudioDirection, string> enableDevice,
        Action<string> applyProfile,
        Func<string?> getActiveProfileId,
        Action<string> previewOsd)
    {
        InitializeComponent();
        DataContext = this;
        _audio = audio;
        _battery = battery;
        _store = store;
        _settings = settings;
        _quickSelect = quickSelect;
        _enableDevice = enableDevice;
        _applyProfile = applyProfile;
        _getActiveProfileId = getActiveProfileId;
        _previewOsd = previewOsd;

        SourceInitialized += (_, _) => ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: false, stripSystemMenu: true);
        Loaded += (_, _) => ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: false, stripSystemMenu: true);
        StateChanged += (_, _) => Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);

        LoadControls();
        UpdateIconPreviewStrip();
        _initializing = false;
    }

    private void LoadControls()
    {
        SelectByTag(LanguageComboBox, _settings.Language);
        SelectByTag(ThemeComboBox, _settings.Theme);
        SelectByTag(PreferredDarkThemeComboBox, _settings.PreferredDarkTheme);
        SelectByTag(IconStyleComboBox, _settings.TrayIconStyle);
        SelectByTag(OsdPositionComboBox, _settings.OsdPosition);
        SelectByTag(VolumeStepComboBox, _settings.VolumeStepPercent.ToString());
        UpdatePreferredDarkVisibility();

        StartMinimizedCheckBox.IsChecked = _settings.StartMinimized;
        StartWithWindowsCheckBox.IsChecked = _settings.StartWithWindows;
        ShowOfflineInTrayCheckBox.IsChecked = _settings.ShowOfflineDevicesInTray;
        SwitchCommunicationsCheckBox.IsChecked = _settings.SwitchCommunicationsRole;
        RememberVolumeCheckBox.IsChecked = _settings.RememberDeviceVolume;
        AutoSwitchEnabledCheckBox.IsChecked = _settings.AutoSwitchEnabled;
        AutoProfilesEnabledCheckBox.IsChecked = _settings.AutoProfilesEnabled;
        MiddleClickMuteCheckBox.IsChecked = _settings.MiddleClickMute;
        ShowBluetoothBatteryCheckBox.IsChecked = _settings.ShowBluetoothBattery;
        ShowVuMeterCheckBox.IsChecked = _settings.ShowVuMeter;
        ShowAppMixerCheckBox.IsChecked = _settings.ShowAppMixerInFlyout;
        NotificationsCheckBox.IsChecked = _settings.ShowNotifications;
        CheckUpdatesOnStartupCheckBox.IsChecked = _settings.CheckUpdatesOnStartup;

        // Microsoft Store manages MSIX updates & startup cleanly via Windows
        if (StartupService.IsPackagedApp)
        {
            UpdateDivider.Visibility = Visibility.Collapsed;
            CheckUpdatesOnStartupCheckBox.Visibility = Visibility.Collapsed;
            UpdateRowPanel.Visibility = Visibility.Collapsed;
            StartWithWindowsCheckBox.Click += (_, _) => StartupService.OpenWindowsStartupSettings();
        }

        OutputIconCheckBox.IsChecked = _settings.ShowOutputIcon;
        InputIconCheckBox.IsChecked = _settings.ShowInputIcon;
        UseDeviceColorsCheckBox.IsChecked = _settings.UseDeviceColors;

        _outputHotkeyValue = _settings.OutputHotkey ?? "";
        _inputHotkeyValue = _settings.InputHotkey ?? "";
        _micMuteHotkeyValue = _settings.MicMuteHotkey ?? "";
        RefreshHotkeyBoxDisplays();
    }

    public void RefreshDevices(bool forceRefresh = false)
    {
        if (forceRefresh) _battery.Invalidate();

        var includeInactiveOutputs = ShowInactiveOutputsCheck.IsChecked == true;
        var includeInactiveInputs = ShowInactiveInputsCheck.IsChecked == true;

        MergeRows(
            OutputRows,
            AudioDirection.Output,
            _audio.GetDevicesWithPreferences(AudioDirection.Output, _settings.OutputDevices, includeInactiveOutputs, forceRefresh),
            _settings.OutputDevices,
            forceRefresh);

        MergeRows(
            InputRows,
            AudioDirection.Input,
            _audio.GetDevicesWithPreferences(AudioDirection.Input, _settings.InputDevices, includeInactiveInputs, forceRefresh),
            _settings.InputDevices,
            forceRefresh);

        RefreshProfilesFromSettings();
        UpdateActiveHeaderPill();
    }

    public void RefreshProfilesFromSettings()
    {
        var activeProfileId = _getActiveProfileId();
        ProfileRows.Clear();
        foreach (var model in _settings.Profiles)
        {
            var row = new ProfileRow
            {
                Id = model.Id,
                Name = model.Name,
                ColorHex = model.ColorHex,
                OutputDeviceId = model.OutputDeviceId,
                OutputVolumePercent = model.OutputVolumePercent,
                InputDeviceId = model.InputDeviceId,
                InputVolumePercent = model.InputVolumePercent,
                MuteInput = model.MuteInput,
                Hotkey = model.Hotkey,
                TriggerProcesses = model.TriggerProcesses,
                AutoActivateOnProcess = model.AutoActivateOnProcess,
                IsActive = string.Equals(model.Id, activeProfileId, StringComparison.OrdinalIgnoreCase)
            };
            UpdateProfileSummary(row);
            ProfileRows.Add(row);
        }

        UpdateEmptyProfilesVisibility();
    }

    public void SyncActiveProfile(string? activeProfileId)
    {
        foreach (var row in ProfileRows)
            row.IsActive = string.Equals(row.Id, activeProfileId, StringComparison.OrdinalIgnoreCase);
    }

    public void ShowUpdateAvailable(UpdateCheckResult result)
    {
        if (!result.IsUpdateAvailable) return;
        _latestUpdateUrl = result.ReleaseUrl;
        var msg = string.Format(AppLocalization.T("UpdateAvailable"), result.LatestTag);
        UpdatePillText.Text = msg;
        UpdatePillButton.Visibility = Visibility.Visible;
        UpdateStatusText.Text = msg;
        UpdateStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
    }

    private void UpdateActiveHeaderPill()
    {
        var activeOut = OutputRows.FirstOrDefault(x => x.IsDefault);
        ActiveStatusPillText.Text = activeOut is not null
            ? $"{AppLocalization.T("Running")} · {activeOut.DisplayName}"
            : AppLocalization.T("Running");
    }

    private void MergeRows(
        DeviceRows rows,
        AudioDirection direction,
        IReadOnlyList<AudioDeviceInfo> devices,
        List<DevicePreference> preferences,
        bool forceBatteryRefresh)
    {
        var existingRows = rows.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var prefById = preferences.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);

        rows.Clear();
        for (var index = 0; index < devices.Count; index++)
        {
            var device = devices[index];
            prefById.TryGetValue(device.Id, out var pref);
            var battery = device.IsActive && _settings.ShowBluetoothBattery
                ? _battery.GetBatteryForDevice(device.Name, forceBatteryRefresh)
                : null;

            if (existingRows.TryGetValue(device.Id, out var row))
            {
                row.Name = device.Name;
                row.State = device.State;
                row.IsDefault = device.IsDefault;
                row.BatteryPercent = battery;
                if (pref?.SavedVolumePercent is int v)
                    row.SavedVolumePercent = v;
                rows.Add(row);
            }
            else
            {
                rows.Add(new DeviceRow
                {
                    Id = device.Id,
                    Direction = direction,
                    Name = device.Name,
                    Alias = pref?.Alias ?? "",
                    Enabled = pref?.Enabled ?? device.IsActive,
                    IsDefault = device.IsDefault,
                    State = device.State,
                    ColorHex = DeviceColorPalette.Normalize(pref?.ColorHex, DeviceColorPalette.ForIndex(index)),
                    IconGlyph = pref?.IconGlyph ?? nameof(DeviceGlyph.Auto),
                    DirectHotkey = pref?.DirectHotkey ?? "",
                    AutoSwitchOnConnect = pref?.AutoSwitchOnConnect ?? false,
                    SavedVolumePercent = pref?.SavedVolumePercent,
                    MaxVolumePercent = pref?.MaxVolumePercent,
                    LockedVolumePercent = pref?.LockedVolumePercent,
                    BatteryPercent = battery
                });
            }
        }
    }

    private void UpdateProfileSummary(ProfileRow row)
    {
        row.OutputSummary = FormatProfileEndpoint(row.OutputDeviceId, row.OutputVolumePercent, OutputRows, _settings.OutputDevices);
        row.InputSummary = FormatProfileEndpoint(row.InputDeviceId, row.InputVolumePercent, InputRows, _settings.InputDevices);
    }

    private static string FormatProfileEndpoint(
        string? deviceId,
        int? volumePercent,
        DeviceRows liveRows,
        List<DevicePreference> fallbackPrefs)
    {
        string? devName = null;
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            devName = liveRows.FirstOrDefault(x => string.Equals(x.Id, deviceId, StringComparison.OrdinalIgnoreCase))?.DisplayName
                ?? fallbackPrefs.FirstOrDefault(x => string.Equals(x.Id, deviceId, StringComparison.OrdinalIgnoreCase))?.DisplayName
                ?? AppLocalization.T("StatusOffline");
        }

        if (devName is not null && volumePercent is int v1)
            return $"{devName} ({v1}%)";
        if (devName is not null)
            return devName;
        if (volumePercent is int v2)
            return $"{v2}%";
        return AppLocalization.T("ProfileDontChange");
    }

    private void UpdateEmptyProfilesVisibility() =>
        EmptyProfilesCard.Visibility = ProfileRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void PersistProfilesImmediate()
    {
        _settings.Profiles = ProfileRows.Select(p => p.ToModel()).ToList();
        _store.Save(_settings);
        SettingsSaved?.Invoke(this, EventArgs.Empty);
        UpdateEmptyProfilesVisibility();
        SaveStatusText.Text = AppLocalization.T("SettingsSaved");
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (OutputIconCheckBox.IsChecked != true && InputIconCheckBox.IsChecked != true)
        {
            System.Windows.MessageBox.Show(this, AppLocalization.T("AtLeastOneIcon"),
                "Wolarin Audio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _settings.Language = SelectedTag(LanguageComboBox, "en");
        _settings.Theme = SelectedTag(ThemeComboBox, "dark");
        _settings.PreferredDarkTheme = SelectedTag(PreferredDarkThemeComboBox, "dark");
        _settings.TrayIconStyle = SelectedTag(IconStyleComboBox, nameof(TrayIconStyle.WolarinGlass));
        _settings.OsdPosition = SelectedTag(OsdPositionComboBox, "Bottom");
        _settings.VolumeStepPercent = int.TryParse(SelectedTag(VolumeStepComboBox, "4"), out var step)
            ? Math.Clamp(step, 1, 20)
            : 4;

        AppLocalization.Apply(_settings.Language);
        ThemeManager.Apply(_settings.Theme, _settings.PreferredDarkTheme, this);

        _settings.StartMinimized = StartMinimizedCheckBox.IsChecked == true;
        _settings.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
        _settings.ShowOfflineDevicesInTray = ShowOfflineInTrayCheckBox.IsChecked == true;
        _settings.SwitchCommunicationsRole = SwitchCommunicationsCheckBox.IsChecked == true;
        _settings.RememberDeviceVolume = RememberVolumeCheckBox.IsChecked == true;
        _settings.AutoSwitchEnabled = AutoSwitchEnabledCheckBox.IsChecked == true;
        _settings.AutoProfilesEnabled = AutoProfilesEnabledCheckBox.IsChecked == true;
        _settings.MiddleClickMute = MiddleClickMuteCheckBox.IsChecked == true;
        _settings.ShowBluetoothBattery = ShowBluetoothBatteryCheckBox.IsChecked == true;
        _settings.ShowVuMeter = ShowVuMeterCheckBox.IsChecked == true;
        _settings.ShowAppMixerInFlyout = ShowAppMixerCheckBox.IsChecked == true;
        _settings.ShowNotifications = NotificationsCheckBox.IsChecked == true;
        _settings.CheckUpdatesOnStartup = CheckUpdatesOnStartupCheckBox.IsChecked == true;
        _settings.UseGlassOsd = true;

        _settings.ShowOutputIcon = OutputIconCheckBox.IsChecked == true;
        _settings.ShowInputIcon = InputIconCheckBox.IsChecked == true;
        _settings.UseDeviceColors = UseDeviceColorsCheckBox.IsChecked == true;

        _settings.OutputHotkey = _outputHotkeyValue.Trim();
        _settings.InputHotkey = _inputHotkeyValue.Trim();
        _settings.MicMuteHotkey = _micMuteHotkeyValue.Trim();

        _settings.OutputDevices = OutputRows.Select(ToPreference).ToList();
        _settings.InputDevices = InputRows.Select(ToPreference).ToList();
        _settings.Profiles = ProfileRows.Select(p => p.ToModel()).ToList();

        _store.Save(_settings);
        SettingsSaved?.Invoke(this, EventArgs.Empty);
        RefreshDevices(forceRefresh: false);
        SaveStatusText.Text = AppLocalization.T("SettingsSaved");
    }

    private static DevicePreference ToPreference(DeviceRow row) => new()
    {
        Id = row.Id,
        Name = row.Name,
        Alias = row.Alias,
        Enabled = row.Enabled,
        ColorHex = row.ColorHex,
        IconGlyph = row.IconGlyph,
        DirectHotkey = row.DirectHotkey,
        AutoSwitchOnConnect = row.AutoSwitchOnConnect,
        SavedVolumePercent = row.SavedVolumePercent,
        MaxVolumePercent = row.MaxVolumePercent,
        LockedVolumePercent = row.LockedVolumePercent
    };

    public void SelectNavTab(int index)
    {
        NavOutputs.IsChecked = index == 0;
        NavInputs.IsChecked = index == 1;
        NavProfiles.IsChecked = index == 2;
        NavSettings.IsChecked = index == 3;
        OutputsPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        InputsPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        ProfilesPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NavChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        OutputsPanel.Visibility = NavOutputs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        InputsPanel.Visibility = NavInputs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ProfilesPanel.Visibility = NavProfiles.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LanguageSelectionChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        AppLocalization.Apply(SelectedTag(LanguageComboBox, "en"));
        RefreshLocalization();
        SaveStatusText.Text = AppLocalization.T("PreviewChanged");
    }

    private void ThemeSelectionChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdatePreferredDarkVisibility();
        ThemeManager.Apply(SelectedTag(ThemeComboBox, "dark"), SelectedTag(PreferredDarkThemeComboBox, "dark"), this);
        RefreshLocalization();
        SaveStatusText.Text = AppLocalization.T("PreviewChanged");
    }

    private void UpdatePreferredDarkVisibility()
    {
        var isAuto = string.Equals(SelectedTag(ThemeComboBox, "dark"), "auto", StringComparison.OrdinalIgnoreCase);
        var vis = isAuto ? Visibility.Visible : Visibility.Collapsed;
        PreferredDarkLabel.Visibility = vis;
        PreferredDarkThemeComboBox.Visibility = vis;
    }

    private void IconStyleSelectionChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdateIconPreviewStrip();
        SaveStatusText.Text = AppLocalization.T("PreviewChanged");
    }

    private void UpdateIconPreviewStrip()
    {
        var styleTag = SelectedTag(IconStyleComboBox, nameof(TrayIconStyle.WolarinGlass));
        var style = Enum.TryParse<TrayIconStyle>(styleTag, true, out var parsed)
            ? parsed
            : TrayIconStyle.WolarinGlass;

        PreviewIconSpeaker.Source = RenderPreviewSource(DeviceGlyph.Speakers, "#7F8EC9", style, muted: false);
        PreviewIconEarbuds.Source = RenderPreviewSource(DeviceGlyph.Earbuds, "#8B78FF", style, muted: false);
        PreviewIconDac.Source = RenderPreviewSource(DeviceGlyph.UsbDac, "#5BE3C2", style, muted: false);
        PreviewIconMuted.Source = RenderPreviewSource(DeviceGlyph.Headphones, "#FF6B8A", style, muted: true);
    }

    private static BitmapImage RenderPreviewSource(DeviceGlyph glyph, string hex, TrayIconStyle style, bool muted)
    {
        using var bmp = TrayIconFactory.CreatePreviewBitmap(64, glyph, ColorTranslator.FromHtml(hex), style, muted);
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;

        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    // ── Drag-and-Drop Card Reordering ──────────────────────────────────────────

    private void DeviceCardPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideInteractiveControl(e.OriginalSource as DependencyObject))
        {
            _dragSourceRow = null;
            return;
        }

        _dragStartPoint = e.GetPosition(this);
        _dragSourceRow = (sender as FrameworkElement)?.DataContext as DeviceRow;
    }

    private void DeviceCardMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragSourceRow is null) return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var dragged = _dragSourceRow;
        _dragSourceRow = null;
        if (sender is DependencyObject dep)
        {
            var data = new System.Windows.DataObject("WolarinDeviceRow", dragged);
            DragDrop.DoDragDrop(dep, data, System.Windows.DragDropEffects.Move);
        }
    }

    private void DeviceCardDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent("WolarinDeviceRow") &&
            e.Data.GetData("WolarinDeviceRow") is DeviceRow src &&
            (sender as FrameworkElement)?.DataContext is DeviceRow dst &&
            src.Direction == dst.Direction)
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void DeviceCardDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("WolarinDeviceRow") ||
            e.Data.GetData("WolarinDeviceRow") is not DeviceRow src ||
            (sender as FrameworkElement)?.DataContext is not DeviceRow dst ||
            ReferenceEquals(src, dst) ||
            src.Direction != dst.Direction)
            return;

        var rows = src.Direction == AudioDirection.Output ? OutputRows : InputRows;
        var oldIdx = rows.IndexOf(src);
        var newIdx = rows.IndexOf(dst);
        if (oldIdx >= 0 && newIdx >= 0 && oldIdx != newIdx)
        {
            rows.Move(oldIdx, newIdx);
            SaveStatusText.Text = AppLocalization.T("ColorChanged");
        }
        e.Handled = true;
    }

    private static bool IsInsideInteractiveControl(DependencyObject? dep)
    {
        while (dep is not null)
        {
            if (dep is System.Windows.Controls.Primitives.ButtonBase or WpfControls.TextBox or WpfControls.ComboBox or WpfControls.Slider)
                return true;
            dep = VisualTreeHelper.GetParent(dep);
        }
        return false;
    }

    // ── Device Actions ─────────────────────────────────────────────────────────

    private void EditDeviceClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        var dialog = new DeviceEditWindow(row) { Owner = this };
        if (dialog.ShowDialog() == true)
            SaveStatusText.Text = AppLocalization.T("ColorChanged");
    }

    private void QuickSelectClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        _quickSelect(row.Direction, row.Id);
    }

    private void EnableDeviceClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        _enableDevice(row.Direction, row.Id);
    }

    private void RemoveDeviceClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        var collection = row.Direction == AudioDirection.Output ? OutputRows : InputRows;
        collection.Remove(row);
        SaveStatusText.Text = AppLocalization.T("ColorChanged");
    }

    private void MoveUpClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        Move(row.Direction == AudioDirection.Output ? OutputRows : InputRows, row, -1);
    }

    private void MoveDownClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DeviceRow row) return;
        Move(row.Direction == AudioDirection.Output ? OutputRows : InputRows, row, 1);
    }

    private void CycleToggledClick(object sender, RoutedEventArgs e) =>
        SaveStatusText.Text = AppLocalization.T("ColorChanged");

    private void Move(DeviceRows rows, DeviceRow row, int delta)
    {
        var oldIndex = rows.IndexOf(row);
        var newIndex = oldIndex + delta;
        if (oldIndex < 0 || newIndex < 0 || newIndex >= rows.Count) return;
        rows.Move(oldIndex, newIndex);
        SaveStatusText.Text = AppLocalization.T("ColorChanged");
    }

    // ── Profile Actions ────────────────────────────────────────────────────────

    private void AddProfileClick(object sender, RoutedEventArgs e)
    {
        var draft = new ProfileRow
        {
            ColorHex = DeviceColorPalette.ForIndex(ProfileRows.Count + 1)
        };
        var dialog = new ProfileEditWindow(draft, OutputRows.ToList(), InputRows.ToList()) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            UpdateProfileSummary(draft);
            ProfileRows.Add(draft);
            PersistProfilesImmediate();
        }
    }

    private void EditProfileClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ProfileRow row) return;
        var dialog = new ProfileEditWindow(row, OutputRows.ToList(), InputRows.ToList()) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            UpdateProfileSummary(row);
            PersistProfilesImmediate();
        }
    }

    private void DeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ProfileRow row) return;
        ProfileRows.Remove(row);
        PersistProfilesImmediate();
    }

    private void ApplyProfileClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ProfileRow row) return;
        _applyProfile(row.Id);
        SyncActiveProfile(_getActiveProfileId());
    }

    // ── Updates & Links ────────────────────────────────────────────────────────

    private async void CheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
        UpdateStatusText.Text = AppLocalization.T("UpdateChecking");
        try
        {
            var result = await UpdateService.CheckLatestAsync();
            if (!result.Success)
            {
                UpdateStatusText.Text = AppLocalization.T("UpdateCheckFailed");
                UpdateStatusText.Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush");
            }
            else if (result.IsUpdateAvailable)
            {
                ShowUpdateAvailable(result);
            }
            else
            {
                UpdateStatusText.Text = string.Format(AppLocalization.T("UpdateUpToDate"), result.CurrentVersion);
                UpdateStatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private void OpenUpdateReleaseClick(object sender, RoutedEventArgs e)
    {
        OpenUrl(_latestUpdateUrl ?? "https://github.com/WolarinAI/wolarin_audio/releases");
    }

    private void OpenWolarinSiteClick(object sender, RoutedEventArgs e) => OpenUrl("https://wolarin.com");

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    // ── Misc Window Controls ───────────────────────────────────────────────────

    private void ShowInactiveChanged(object sender, RoutedEventArgs e) => RefreshDevices(forceRefresh: true);
    private void RefreshClick(object sender, RoutedEventArgs e) => RefreshDevices(forceRefresh: true);
    private void HideClick(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this, EventArgs.Empty);
    private void MinimizeWindowClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void TestOsdClick(object sender, RoutedEventArgs e) => _previewOsd(SelectedTag(OsdPositionComboBox, "Bottom"));

    // ── Global Hotkey Recording ────────────────────────────────────────────────

    private void GlobalHotkeyGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is WpfControls.TextBox tb)
            tb.Text = AppLocalization.T("HotkeyPressPrompt");
    }

    private void GlobalHotkeyLostFocus(object sender, RoutedEventArgs e) => RefreshHotkeyBoxDisplays();

    private void GlobalHotkeyKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not WpfControls.TextBox tb) return;
        e.Handled = true;

        if (e.Key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        if (e.Key == Key.Back || e.Key == Key.Delete)
        {
            SetHotkeyValue(tb, "");
            RefreshHotkeyBoxDisplays();
            SaveStatusText.Text = AppLocalization.T("ColorChanged");
            Keyboard.ClearFocus();
            return;
        }

        if (HotkeyService.TryFormatKeyEvent(e, out var formatted))
        {
            SetHotkeyValue(tb, formatted);
            RefreshHotkeyBoxDisplays();
            SaveStatusText.Text = AppLocalization.T("ColorChanged");
            Keyboard.ClearFocus();
        }
    }

    private void SetHotkeyValue(WpfControls.TextBox tb, string value)
    {
        if (ReferenceEquals(tb, OutputHotkeyTextBox)) _outputHotkeyValue = value;
        else if (ReferenceEquals(tb, InputHotkeyTextBox)) _inputHotkeyValue = value;
        else if (ReferenceEquals(tb, MicMuteHotkeyTextBox)) _micMuteHotkeyValue = value;
    }

    private void ClearGlobalHotkeyClick(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag?.ToString();
        if (string.Equals(tag, "Output", StringComparison.OrdinalIgnoreCase))
            _outputHotkeyValue = "";
        else if (string.Equals(tag, "Input", StringComparison.OrdinalIgnoreCase))
            _inputHotkeyValue = "";
        else if (string.Equals(tag, "MicMute", StringComparison.OrdinalIgnoreCase))
            _micMuteHotkeyValue = "";

        RefreshHotkeyBoxDisplays();
        SaveStatusText.Text = AppLocalization.T("ColorChanged");
    }

    private void RefreshHotkeyBoxDisplays()
    {
        OutputHotkeyTextBox.Text = string.IsNullOrWhiteSpace(_outputHotkeyValue)
            ? AppLocalization.T("HotkeyNone")
            : _outputHotkeyValue;
        InputHotkeyTextBox.Text = string.IsNullOrWhiteSpace(_inputHotkeyValue)
            ? AppLocalization.T("HotkeyNone")
            : _inputHotkeyValue;
        MicMuteHotkeyTextBox.Text = string.IsNullOrWhiteSpace(_micMuteHotkeyValue)
            ? AppLocalization.T("HotkeyNone")
            : _micMuteHotkeyValue;
    }

    public void SetHotkeyStatus(IReadOnlyList<string> failures) =>
        HotkeyStatusText.Text = failures.Count == 0 ? "" : string.Join(Environment.NewLine, failures);

    public void RefreshLocalization()
    {
        foreach (var row in OutputRows) row.RefreshLocalization();
        foreach (var row in InputRows) row.RefreshLocalization();
        foreach (var prof in ProfileRows) UpdateProfileSummary(prof);
        RefreshHotkeyBoxDisplays();
        UpdateActiveHeaderPill();
    }

    private static void SelectByTag(WpfControls.ComboBox comboBox, string? tag)
    {
        foreach (var item in comboBox.Items.OfType<WpfControls.ComboBoxItem>())
        {
            if (!string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase)) continue;
            comboBox.SelectedItem = item;
            return;
        }
        if (comboBox.Items.Count > 0)
            comboBox.SelectedIndex = 0;
    }

    private static string SelectedTag(WpfControls.ComboBox comboBox, string fallback) =>
        (comboBox.SelectedItem as WpfControls.ComboBoxItem)?.Tag?.ToString() ?? fallback;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    public void AllowClose() => _allowClose = true;
}
