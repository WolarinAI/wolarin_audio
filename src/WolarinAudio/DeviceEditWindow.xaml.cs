using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WolarinAudio.Services;
using AppLocalization = WolarinAudio.Services.Localization;

namespace WolarinAudio;

public partial class DeviceEditWindow : Window
{
    private readonly DeviceRow _row;
    private string _selectedColor;
    private string _selectedGlyph;
    private string _capturedHotkey;
    private int? _savedVolume;
    private bool _initializing = true;

    public DeviceEditWindow(DeviceRow row)
    {
        InitializeComponent();
        _row = row;
        _selectedColor = row.ColorHex;
        _selectedGlyph = row.IconGlyph;
        _capturedHotkey = row.DirectHotkey;
        _savedVolume = row.SavedVolumePercent;

        SourceInitialized += (_, _) => ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: false, stripSystemMenu: true);
        Loaded += (_, _) => ThemeManager.ApplyGlassBackdrop(this, preferAcrylic: false, stripSystemMenu: true);

        OriginalNameText.Text = row.Name;
        AliasTextBox.Text = row.Alias;
        HexTextBox.Text = _selectedColor;
        AutoSwitchCheckBox.IsChecked = row.AutoSwitchOnConnect;

        // Volume Cap for Outputs, Mic Lock for Inputs
        var isOutput = row.Direction == AudioDirection.Output;
        GuardTitleText.Text = AppLocalization.T(isOutput ? "GuardMaxLabel" : "GuardLockLabel");
        GuardHintText.Text = AppLocalization.T(isOutput ? "GuardMaxHint" : "GuardLockHint");
        GuardSlider.Value = isOutput ? (row.MaxVolumePercent ?? 0) : (row.LockedVolumePercent ?? 0);
        UpdateGuardValueText();

        UpdateHotkeyDisplay();
        UpdateSavedVolumeDisplay();
        BuildGlyphGrid();
        BuildSwatches();
        UpdatePreview();
        _initializing = false;
    }

    private void GuardSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        UpdateGuardValueText();
    }

    private void UpdateGuardValueText()
    {
        var v = (int)Math.Round(GuardSlider.Value);
        GuardValueText.Text = v <= 0 ? AppLocalization.T("GuardOff") : $"{v}%";
    }

    private void BuildGlyphGrid()
    {
        GlyphGrid.Children.Clear();
        foreach (var glyph in GlyphCatalog.All)
        {
            var resolved = glyph == DeviceGlyph.Auto
                ? GlyphCatalog.Detect(_row.Name, _row.Direction)
                : glyph;

            var tile = new System.Windows.Controls.Button
            {
                Tag = glyph.ToString(),
                Margin = new Thickness(3),
                Padding = new Thickness(6, 7, 6, 7),
                Content = new StackPanel
                {
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    Children =
                    {
                        new Viewbox
                        {
                            Width = 18, Height = 18, Margin = new Thickness(0, 0, 0, 4),
                            Child = new Path
                            {
                                Width = 24, Height = 24, Stretch = Stretch.Uniform,
                                Fill = (System.Windows.Media.Brush)FindResource("TextBrush"),
                                Data = Geometry.Parse(GlyphCatalog.GetWpfPath(resolved))
                            }
                        },
                        new TextBlock
                        {
                            Text = GlyphCatalog.GetLabel(glyph),
                            FontSize = 11,
                            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
                        }
                    }
                }
            };
            tile.Click += (_, _) =>
            {
                _selectedGlyph = glyph.ToString();
                RefreshGlyphSelection();
                UpdatePreview();
            };
            GlyphGrid.Children.Add(tile);
        }

        RefreshGlyphSelection();
    }

    private void RefreshGlyphSelection()
    {
        var accent = (System.Windows.Media.Brush)FindResource("ChipBgBrush");
        var accentBorder = (System.Windows.Media.Brush)FindResource("ChipBorderBrush");
        var normal = (System.Windows.Media.Brush)FindResource("ControlGlassBrush");
        var normalBorder = (System.Windows.Media.Brush)FindResource("ControlBorderBrush");

        foreach (var btn in GlyphGrid.Children.OfType<System.Windows.Controls.Button>())
        {
            var selected = string.Equals(btn.Tag?.ToString(), _selectedGlyph, StringComparison.OrdinalIgnoreCase);
            btn.Background = selected ? accent : normal;
            btn.BorderBrush = selected ? accentBorder : normalBorder;
        }
    }

    private void BuildSwatches()
    {
        SwatchPanel.Children.Clear();
        foreach (var hex in DeviceColorPalette.Colors)
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            var ring = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(0, 0, 7, 7),
                Padding = new Thickness(2),
                Tag = hex,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(color),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(120, 255, 255, 255)),
                    BorderThickness = new Thickness(1)
                }
            };
            ring.MouseLeftButtonUp += (_, _) =>
            {
                _selectedColor = hex;
                _initializing = true;
                HexTextBox.Text = hex;
                _initializing = false;
                RefreshSwatchSelection();
                UpdatePreview();
            };
            SwatchPanel.Children.Add(ring);
        }

        RefreshSwatchSelection();
    }

    private void RefreshSwatchSelection()
    {
        var ringBrush = (System.Windows.Media.Brush)FindResource("TextBrush");
        foreach (var border in SwatchPanel.Children.OfType<Border>())
        {
            var selected = string.Equals(border.Tag?.ToString(), _selectedColor, StringComparison.OrdinalIgnoreCase);
            border.BorderThickness = selected ? new Thickness(2) : new Thickness(0);
            border.BorderBrush = selected ? ringBrush : System.Windows.Media.Brushes.Transparent;
        }
    }

    private void UpdatePreview()
    {
        var alias = AliasTextBox.Text.Trim();
        PreviewTitleText.Text = string.IsNullOrWhiteSpace(alias) ? _row.Name : alias;

        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_selectedColor);
        PreviewTile.Background = new SolidColorBrush(color);

        var resolved = GlyphCatalog.Resolve(_selectedGlyph, _row.Name, _row.Direction);
        PreviewGlyphPath.Data = Geometry.Parse(GlyphCatalog.GetWpfPath(resolved));
    }

    private void AliasChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initializing) UpdatePreview();
    }

    private void HexChanged(object sender, TextChangedEventArgs e)
    {
        if (_initializing) return;
        var candidate = HexTextBox.Text.Trim();
        if (candidate.Length == 7 && candidate[0] == '#')
        {
            var normalized = DeviceColorPalette.Normalize(candidate, "");
            if (!string.IsNullOrEmpty(normalized))
            {
                _selectedColor = normalized;
                RefreshSwatchSelection();
                UpdatePreview();
            }
        }
    }

    private void HotkeyBoxGotFocus(object sender, RoutedEventArgs e) =>
        DirectHotkeyBox.Text = AppLocalization.T("HotkeyPressPrompt");

    private void HotkeyBoxLostFocus(object sender, RoutedEventArgs e) => UpdateHotkeyDisplay();

    private void HotkeyBoxKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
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

    private void ClearDirectHotkeyClick(object sender, RoutedEventArgs e)
    {
        _capturedHotkey = "";
        UpdateHotkeyDisplay();
    }

    private void UpdateHotkeyDisplay() =>
        DirectHotkeyBox.Text = string.IsNullOrWhiteSpace(_capturedHotkey)
            ? AppLocalization.T("HotkeyNone")
            : _capturedHotkey;

    private void ResetVolumeClick(object sender, RoutedEventArgs e)
    {
        _savedVolume = null;
        UpdateSavedVolumeDisplay();
    }

    private void UpdateSavedVolumeDisplay()
    {
        SavedVolumeText.Text = _savedVolume is int v ? $"{v}%" : AppLocalization.T("VolumeNotSaved");
        ResetVolumeButton.IsEnabled = _savedVolume.HasValue;
    }

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        _row.Alias = AliasTextBox.Text.Trim();
        _row.IconGlyph = _selectedGlyph;
        _row.ColorHex = _selectedColor;
        _row.DirectHotkey = _capturedHotkey;
        _row.AutoSwitchOnConnect = AutoSwitchCheckBox.IsChecked == true;
        _row.SavedVolumePercent = _savedVolume;

        var guardVal = (int)Math.Round(GuardSlider.Value);
        if (_row.Direction == AudioDirection.Output)
            _row.MaxVolumePercent = guardVal is > 0 and < 100 ? guardVal : null;
        else
            _row.LockedVolumePercent = guardVal is > 0 and <= 100 ? guardVal : null;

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
        if (e.Key == Key.Escape && !DirectHotkeyBox.IsKeyboardFocused)
        {
            CancelClick(sender, e);
            e.Handled = true;
        }
    }
}
