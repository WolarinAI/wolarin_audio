using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using WolarinAudio.Services;
using AppLocalization = WolarinAudio.Services.Localization;
using WpfControls = System.Windows.Controls;

namespace WolarinAudio;

public partial class MainWindow : Window
{
    private readonly AudioDeviceService _audio;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly Action<AudioDirection, string> _quickSelect;
    private readonly Action<AudioDirection, string> _enableDevice;
    private readonly Action<string> _previewOsd;

    private bool _allowClose;
    private bool _initializing = true;
    private string _outputHotkeyValue = "";
    private string _inputHotkeyValue = "";

    public DeviceRows OutputRows { get; } = [];
    public DeviceRows InputRows { get; } = [];

    public event EventHandler? SettingsSaved;
    public event EventHandler? HideRequested;

    public MainWindow(
        AudioDeviceService audio,
        SettingsStore store,
        AppSettings settings,
        Action<AudioDirection, string> quickSelect,
        Action<AudioDirection, string> enableDevice,
        Action<string> previewOsd)
    {
        InitializeComponent();
        DataContext = this;
        _audio = audio;
        _store = store;
        _settings = settings;
        _quickSelect = quickSelect;
        _enableDevice = enableDevice;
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
        SelectByTag(IconStyleComboBox, _settings.TrayIconStyle);
        SelectByTag(OsdPositionComboBox, _settings.OsdPosition);

        StartMinimizedCheckBox.IsChecked = _settings.StartMinimized;
        StartWithWindowsCheckBox.IsChecked = _settings.StartWithWindows;
        ShowOfflineInTrayCheckBox.IsChecked = _settings.ShowOfflineDevicesInTray;
        SwitchCommunicationsCheckBox.IsChecked = _settings.SwitchCommunicationsRole;
        RememberVolumeCheckBox.IsChecked = _settings.RememberDeviceVolume;
        AutoSwitchEnabledCheckBox.IsChecked = _settings.AutoSwitchEnabled;
        MiddleClickMuteCheckBox.IsChecked = _settings.MiddleClickMute;
        NotificationsCheckBox.IsChecked = _settings.ShowNotifications;
        OutputIconCheckBox.IsChecked = _settings.ShowOutputIcon;
        InputIconCheckBox.IsChecked = _settings.ShowInputIcon;
        UseDeviceColorsCheckBox.IsChecked = _settings.UseDeviceColors;

        _outputHotkeyValue = _settings.OutputHotkey ?? "";
        _inputHotkeyValue = _settings.InputHotkey ?? "";
        RefreshHotkeyBoxDisplays();
    }

    public void RefreshDevices(bool forceRefresh = false)
    {
        var includeInactiveOutputs = ShowInactiveOutputsCheck.IsChecked == true;
        var includeInactiveInputs = ShowInactiveInputsCheck.IsChecked == true;

        MergeRows(
            OutputRows,
            AudioDirection.Output,
            _audio.GetDevicesWithPreferences(AudioDirection.Output, _settings.OutputDevices, includeInactiveOutputs, forceRefresh),
            _settings.OutputDevices);

        MergeRows(
            InputRows,
            AudioDirection.Input,
            _audio.GetDevicesWithPreferences(AudioDirection.Input, _settings.InputDevices, includeInactiveInputs, forceRefresh),
            _settings.InputDevices);

        UpdateActiveHeaderPill();
    }

    private void UpdateActiveHeaderPill()
    {
        var activeOut = OutputRows.FirstOrDefault(x => x.IsDefault);
        ActiveStatusPillText.Text = activeOut is not null
            ? $"{AppLocalization.T("Running")} · {activeOut.DisplayName}"
            : AppLocalization.T("Running");
    }

    private static void MergeRows(
        DeviceRows rows,
        AudioDirection direction,
        IReadOnlyList<AudioDeviceInfo> devices,
        List<DevicePreference> preferences)
    {
        var existingRows = rows.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var prefById = preferences.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);

        rows.Clear();
        for (var index = 0; index < devices.Count; index++)
        {
            var device = devices[index];
            prefById.TryGetValue(device.Id, out var pref);

            if (existingRows.TryGetValue(device.Id, out var row))
            {
                row.Name = device.Name;
                row.State = device.State;
                row.IsDefault = device.IsDefault;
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
                    SavedVolumePercent = pref?.SavedVolumePercent
                });
            }
        }
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (OutputIconCheckBox.IsChecked != true && InputIconCheckBox.IsChecked != true)
        {
            System.Windows.MessageBox.Show(this, AppLocalization.T("AtLeastOneIcon"),
                "Wolarin Audio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _settings.Language = SelectedTag(LanguageComboBox, "ru");
        _settings.Theme = SelectedTag(ThemeComboBox, "dark");
        _settings.TrayIconStyle = SelectedTag(IconStyleComboBox, nameof(TrayIconStyle.WolarinGlass));
        _settings.OsdPosition = SelectedTag(OsdPositionComboBox, "Bottom");

        AppLocalization.Apply(_settings.Language);
        ThemeManager.Apply(_settings.Theme, this);

        _settings.StartMinimized = StartMinimizedCheckBox.IsChecked == true;
        _settings.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
        _settings.ShowOfflineDevicesInTray = ShowOfflineInTrayCheckBox.IsChecked == true;
        _settings.SwitchCommunicationsRole = SwitchCommunicationsCheckBox.IsChecked == true;
        _settings.RememberDeviceVolume = RememberVolumeCheckBox.IsChecked == true;
        _settings.AutoSwitchEnabled = AutoSwitchEnabledCheckBox.IsChecked == true;
        _settings.MiddleClickMute = MiddleClickMuteCheckBox.IsChecked == true;
        _settings.ShowNotifications = NotificationsCheckBox.IsChecked == true;
        _settings.UseGlassOsd = true;
        _settings.ShowOutputIcon = OutputIconCheckBox.IsChecked == true;
        _settings.ShowInputIcon = InputIconCheckBox.IsChecked == true;
        _settings.UseDeviceColors = UseDeviceColorsCheckBox.IsChecked == true;
        _settings.OutputHotkey = _outputHotkeyValue.Trim();
        _settings.InputHotkey = _inputHotkeyValue.Trim();

        _settings.OutputDevices = OutputRows.Select(ToPreference).ToList();
        _settings.InputDevices = InputRows.Select(ToPreference).ToList();

        _store.Save(_settings);
        SettingsSaved?.Invoke(this, EventArgs.Empty);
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
        SavedVolumePercent = row.SavedVolumePercent
    };

    public void SelectNavTab(int index)
    {
        NavOutputs.IsChecked = index == 0;
        NavInputs.IsChecked = index == 1;
        NavSettings.IsChecked = index == 2;
        OutputsPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        InputsPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NavChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        OutputsPanel.Visibility = NavOutputs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        InputsPanel.Visibility = NavInputs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LanguageSelectionChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        AppLocalization.Apply(SelectedTag(LanguageComboBox, "ru"));
        RefreshLocalization();
        SaveStatusText.Text = AppLocalization.T("PreviewChanged");
    }

    private void ThemeSelectionChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        ThemeManager.Apply(SelectedTag(ThemeComboBox, "dark"), this);
        RefreshLocalization();
        SaveStatusText.Text = AppLocalization.T("PreviewChanged");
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

    private void ShowInactiveChanged(object sender, RoutedEventArgs e) => RefreshDevices(forceRefresh: true);
    private void RefreshClick(object sender, RoutedEventArgs e) => RefreshDevices(forceRefresh: true);
    private void HideClick(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this, EventArgs.Empty);
    private void MinimizeWindowClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void TestOsdClick(object sender, RoutedEventArgs e) => _previewOsd(SelectedTag(OsdPositionComboBox, "Bottom"));

    private void OpenWolarinSiteClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://wolarin.com") { UseShellExecute = true });
        }
        catch { }
    }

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

        var isOutput = ReferenceEquals(tb, OutputHotkeyTextBox);
        if (e.Key == Key.Back || e.Key == Key.Delete)
        {
            if (isOutput) _outputHotkeyValue = "";
            else _inputHotkeyValue = "";
            RefreshHotkeyBoxDisplays();
            SaveStatusText.Text = AppLocalization.T("ColorChanged");
            Keyboard.ClearFocus();
            return;
        }

        if (HotkeyService.TryFormatKeyEvent(e, out var formatted))
        {
            if (isOutput) _outputHotkeyValue = formatted;
            else _inputHotkeyValue = formatted;
            RefreshHotkeyBoxDisplays();
            SaveStatusText.Text = AppLocalization.T("ColorChanged");
            Keyboard.ClearFocus();
        }
    }

    private void ClearGlobalHotkeyClick(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag?.ToString();
        if (string.Equals(tag, "Output", StringComparison.OrdinalIgnoreCase))
            _outputHotkeyValue = "";
        else
            _inputHotkeyValue = "";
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
    }

    public void SetHotkeyStatus(IReadOnlyList<string> failures) =>
        HotkeyStatusText.Text = failures.Count == 0 ? "" : string.Join(Environment.NewLine, failures);

    public void RefreshLocalization()
    {
        foreach (var row in OutputRows) row.RefreshLocalization();
        foreach (var row in InputRows) row.RefreshLocalization();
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
