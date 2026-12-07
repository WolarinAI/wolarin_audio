using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WolarinAudio.Services;

/// <summary>
/// Makes WPF Sliders respond to click-and-drag from ANY pixel along the track
/// (instead of requiring the user to hit the tiny Thumb or fighting RepeatButton jumps).
/// </summary>
public static class WolarinSliderBehavior
{
    public static readonly DependencyProperty EnableDirectDragProperty =
        DependencyProperty.RegisterAttached(
            "EnableDirectDrag",
            typeof(bool),
            typeof(WolarinSliderBehavior),
            new PropertyMetadata(false, OnEnableDirectDragChanged));

    public static bool GetEnableDirectDrag(DependencyObject obj) => (bool)obj.GetValue(EnableDirectDragProperty);
    public static void SetEnableDirectDrag(DependencyObject obj, bool value) => obj.SetValue(EnableDirectDragProperty, value);

    private static void OnEnableDirectDragChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider) return;

        slider.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
        slider.PreviewMouseMove -= OnPreviewMouseMove;
        slider.PreviewMouseLeftButtonUp -= OnPreviewMouseLeftButtonUp;
        slider.LostMouseCapture -= OnLostMouseCapture;

        if (e.NewValue is true)
        {
            slider.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            slider.PreviewMouseMove += OnPreviewMouseMove;
            slider.PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
            slider.LostMouseCapture += OnLostMouseCapture;
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider || !slider.IsEnabled) return;

        slider.Focus();
        slider.CaptureMouse();
        UpdateSliderFromMouse(slider, e);
        e.Handled = true;
    }

    private static void OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Slider slider || !slider.IsMouseCaptured) return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            slider.ReleaseMouseCapture();
            return;
        }

        UpdateSliderFromMouse(slider, e);
        e.Handled = true;
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider || !slider.IsMouseCaptured) return;

        UpdateSliderFromMouse(slider, e);
        slider.ReleaseMouseCapture();
        e.Handled = true;
    }

    private static void OnLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // Hook reserved for clean state release; nothing extra required because IsMouseCaptured resets automatically.
    }

    private static void UpdateSliderFromMouse(Slider slider, System.Windows.Input.MouseEventArgs e)
    {
        var width = slider.ActualWidth;
        if (width <= 2.0) return;

        // Match visual capsule end-caps so 0% and 100% are effortless to reach cleanly
        const double edgePad = 6.0;
        var usable = Math.Max(1.0, width - edgePad * 2.0);
        var x = e.GetPosition(slider).X;
        var ratio = Math.Clamp((x - edgePad) / usable, 0.0, 1.0);

        var range = slider.Maximum - slider.Minimum;
        var target = slider.Minimum + ratio * range;

        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
        {
            target = slider.Minimum + Math.Round((target - slider.Minimum) / slider.TickFrequency) * slider.TickFrequency;
        }
        else if (range >= 10.0)
        {
            target = Math.Round(target);
        }

        target = Math.Clamp(target, slider.Minimum, slider.Maximum);
        if (Math.Abs(slider.Value - target) > 0.0001)
            slider.SetCurrentValue(System.Windows.Controls.Primitives.RangeBase.ValueProperty, target);
    }
}
