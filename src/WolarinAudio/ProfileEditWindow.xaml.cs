using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WolarinAudio.Services;
using AppLocalization = WolarinAudio.Services.Localization;
using WpfControls = System.Windows.Controls;

namespace WolarinAudio;

public partial class ProfileEditWindow : Window
{
    private readonly ProfileRow _profile;
    private string _selectedColor;
    private string _capturedHotkey;
    private bool _initializing = true;

    public ProfileEditWindow(ProfileRow profile, IReadOnlyList<DeviceRow> outputs, IReadOnlyList<DeviceRow> inputs)
    {
        InitializeComponent();
        _profile = profile;
        _selectedColor = profile.ColorHex;
        _capturedHotkey = profile.Hotkey;

        SourceInitialized += (_, _) => ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: false, stripSystemMenu: true);
        Loaded += (_, _) => ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: false, stripSystemMenu: true);

        NameTextBox.Text = profile.Name;
        BuildSwatches();
        PopulateDeviceCombo(OutputComboBox, outputs, profile.OutputDeviceId);
        PopulateDeviceCombo(InputComboBox, inputs, profile.InputDeviceId);

        SetOutputVolCheck.IsChecked = profile.OutputVolumePercent.HasValue;
        OutputVolSlider.Value = profile.OutputVolumePercent ?? 70;
        SetInputVolCheck.IsChecked = profile.InputVolumePercent.HasValue;
        InputVolSlider.Value = profile.InputVolumePercent ?? 85;
        SyncVolControls();

        var micTag = profile.MuteInput switch
        {
            true => "mute",
            false => "unmute",
            _ => "none"
        };
        SelectComboTag(MicMuteComboBox, micTag);

        AutoProcessCheckBox.IsChecked = profile.AutoActivateOnProcess;
        ProcessesTextBox.Text = profile.TriggerProcesses;
        UpdateHotkeyDisplay();
        UpdateDotPreview();
        _initializing = false;
    }

    private static void PopulateDeviceCombo(WpfControls.ComboBox combo, IReadOnlyList<DeviceRow> rows, string? selectedId)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Tag = "", Content = AppLocalization.T("ProfileDontChange") });
        foreach (var row in rows)
            combo.Items.Add(new ComboBoxItem { Tag = row.Id, Content = row.DisplayName });
        SelectComboTag(combo, selectedId ?? "");
    }

    private static void SelectComboTag(WpfControls.ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string SelectedTag(WpfControls.ComboBox combo) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";

    private void BuildSwatches()
    {
        SwatchPanel.Children.Clear();
        foreach (var hex in DeviceColorPalette.Colors.Take(10))
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            var ring = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Margin = new Thickness(0, 0, 7, 4),
                Padding = new Thickness(2),
                Tag = hex,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    Background = new SolidColorBrush(color),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(120, 255, 255, 255)),
                    BorderThickness = new Thickness(1)
                }
            };
            ring.MouseLeftButtonUp += (_, _) =>
            {
                _selectedColor = hex;
                RefreshSwatchSelection();
                UpdateDotPreview();
            };
            SwatchPanel.Children.Add(ring);
        }
        RefreshSwatchSelection();
    }

    private void RefreshSwatchSelection()
    {
        var ringBrush = (System.Windows.Media.Brush)FindResource("TextBrush");
        foreach (var b in SwatchPanel.Children.OfType<Border>())
        {
            var sel = string.Equals(b.Tag?.ToString(), _selectedColor, StringComparison.OrdinalIgnoreCase);
            b.BorderThickness = sel ? new Thickness(2) : new Thickness(0);
            b.BorderBrush = sel ? ringBrush : System.Windows.Media.Brushes.Transparent;
        }
    }

    private void UpdateDotPreview()
    {
        var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_selectedColor);
        ProfileDot.Background = new SolidColorBrush(c);
    }

    private void VolCheckChanged(object sender, RoutedEventArgs e) => SyncVolControls();

    private void VolSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        SyncVolControls();
    }

    private void SyncVolControls()
    {
        var outOn = SetOutputVolCheck.IsChecked == true;
        OutputVolSlider.IsEnabled = outOn;
        OutputVolText.Text = outOn ? $"{(int)Math.Round(OutputVolSlider.Value)}%" : "—";

        var inOn = SetInputVolCheck.IsChecked == true;
        InputVolSlider.IsEnabled = inOn;
        InputVolText.Text = inOn ? $"{(int)Math.Round(InputVolSlider.Value)}%" : "—";
    }

    private void PickRunningProcessClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        var running = ProfileAutomationService.GetRunningAppProcessNames();
        var menu = new ContextMenu();
        foreach (var name in running.Take(24))
        {
            var mi = new MenuItem { Header = name };
            mi.Click += (_, _) =>
            {
                var current = ProcessesTextBox.Text.Trim();
                var list = current.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                if (!list.Contains(name, StringComparer.OrdinalIgnoreCase))
                    list.Add(name);
                ProcessesTextBox.Text = string.Join(", ", list);
                AutoProcessCheckBox.IsChecked = true;
            };
            menu.Items.Add(mi);
        }

        if (menu.Items.Count == 0) return;
        menu.PlacementTarget = btn;
        menu.IsOpen = true;
    }

    private void HotkeyGotFocus(object sender, RoutedEventArgs e) =>
        HotkeyBox.Text = AppLocalization.T("HotkeyPressPrompt");

    private void HotkeyLostFocus(object sender, RoutedEventArgs e) => UpdateHotkeyDisplay();

    private void HotkeyKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Escape) { Keyboard.ClearFocus(); return; }
        if (e.Key is Key.Back or Key.Delete)
        {
            _capturedHotkey = "";
            UpdateHotkeyDisplay();
            Keyboard.ClearFocus();
            return;
        }
        if (HotkeyService.TryFormatKeyEvent(e, out var formatted))
        {
            _capturedHotkey = formatted;
            UpdateHotkeyDisplay();
            Keyboard.ClearFocus();
        }
    }

    private void ClearHotkeyClick(object sender, RoutedEventArgs e)
    {
        _capturedHotkey = "";
        UpdateHotkeyDisplay();
    }

    private void UpdateHotkeyDisplay() =>
        HotkeyBox.Text = string.IsNullOrWhiteSpace(_capturedHotkey)
            ? AppLocalization.T("HotkeyNone")
            : _capturedHotkey;

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        var name = NameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            NameTextBox.Focus();
            return;
        }

        _profile.Name = name;
        _profile.ColorHex = _selectedColor;

        var outTag = SelectedTag(OutputComboBox);
        _profile.OutputDeviceId = string.IsNullOrWhiteSpace(outTag) ? null : outTag;
        _profile.OutputVolumePercent = SetOutputVolCheck.IsChecked == true ? (int)Math.Round(OutputVolSlider.Value) : null;

        var inTag = SelectedTag(InputComboBox);
        _profile.InputDeviceId = string.IsNullOrWhiteSpace(inTag) ? null : inTag;
        _profile.InputVolumePercent = SetInputVolCheck.IsChecked == true ? (int)Math.Round(InputVolSlider.Value) : null;

        _profile.MuteInput = SelectedTag(MicMuteComboBox) switch
        {
            "mute" => true,
            "unmute" => false,
            _ => null
        };

        _profile.Hotkey = _capturedHotkey;
        _profile.AutoActivateOnProcess = AutoProcessCheckBox.IsChecked == true;
        _profile.TriggerProcesses = ProcessesTextBox.Text.Trim();

        DialogResult = true;
        Close();
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void WindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !HotkeyBox.IsKeyboardFocused)
        {
            CancelClick(sender, e);
            e.Handled = true;
        }
    }
}
