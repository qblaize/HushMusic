using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using HushMusic.App.Controls.Items;

namespace HushMusic.App.Helpers;

/// <summary>
/// The springs of Hush Liquid, attached by its styles only (Resources/Liquid): a control dips on pointer-down and springs
/// back on release (<see cref="PressScaleProperty"/>), a slider's thumb grows a little while it is held
/// (<see cref="ThumbPressScaleProperty"/>), and the selected segment of a segmented control slides over from the one
/// selected before (<see cref="SlidesSelectionProperty"/>).
/// </summary>
/// <remarks>
/// Composition springs, critically damped (no overshoot), started by input and finished in a few hundred milliseconds:
/// nothing runs at rest. With Windows "Animation effects" off nothing moves (the styles' own state changes still show).
/// </remarks>
public static class LiquidMotion
{
    public static readonly DependencyProperty PressScaleProperty = DependencyProperty.RegisterAttached(
        "PressScale", typeof(double), typeof(LiquidMotion), new PropertyMetadata(1.0, OnPressScaleChanged));

    public static readonly DependencyProperty ThumbPressScaleProperty = DependencyProperty.RegisterAttached(
        "ThumbPressScale", typeof(double), typeof(LiquidMotion), new PropertyMetadata(1.0, OnThumbPressScaleChanged));

    public static readonly DependencyProperty SlidesSelectionProperty = DependencyProperty.RegisterAttached(
        "SlidesSelection", typeof(bool), typeof(LiquidMotion), new PropertyMetadata(false, OnSlidesSelectionChanged));

    // Apple's default spring: critically damped, about a third of a second; a press answers faster.
    private const float Damping = 1f;
    private static readonly TimeSpan PressPeriod = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan SettlePeriod = TimeSpan.FromMilliseconds(350);

    // Name of the selection fill in the Liquid segment templates.
    private const string PillName = "Pill";

    private static readonly PointerEventHandler PressedHandler = OnPressed;
    private static readonly PointerEventHandler ReleasedHandler = OnReleased;
    private static readonly PointerEventHandler ThumbPressedHandler = OnThumbPressed;
    private static readonly PointerEventHandler ThumbReleasedHandler = OnThumbReleased;
    private static readonly ConditionalWeakTable<Panel, ToggleButton> Selected = new();

    public static double GetPressScale(DependencyObject element) => (double)element.GetValue(PressScaleProperty);

    /// <summary>The scale while pressed, e.g. 0.97; 1 (the default) for none.</summary>
    public static void SetPressScale(DependencyObject element, double value) => element.SetValue(PressScaleProperty, value);

    public static double GetThumbPressScale(DependencyObject element) => (double)element.GetValue(ThumbPressScaleProperty);

    /// <summary>On a Slider: the scale of its thumb while the slider is pressed or dragged; 1 (the default) for none.</summary>
    public static void SetThumbPressScale(DependencyObject element, double value) => element.SetValue(ThumbPressScaleProperty, value);

    public static bool GetSlidesSelection(DependencyObject element) => (bool)element.GetValue(SlidesSelectionProperty);

    /// <summary>
    /// On a segment (a ToggleButton among ToggleButtons in one panel) whose template has a "Pill" for its selected fill.
    /// </summary>
    public static void SetSlidesSelection(DependencyObject element, bool value) => element.SetValue(SlidesSelectionProperty, value);

    private static bool AnimationsEnabled => Skeleton.AnimationsEnabled;

    private static void OnPressScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        element.RemoveHandler(UIElement.PointerPressedEvent, PressedHandler);
        element.RemoveHandler(UIElement.PointerReleasedEvent, ReleasedHandler);
        element.RemoveHandler(UIElement.PointerCaptureLostEvent, ReleasedHandler);
        element.RemoveHandler(UIElement.PointerCanceledEvent, ReleasedHandler);
        element.RemoveHandler(UIElement.PointerExitedEvent, ReleasedHandler);
        if (e.NewValue is double scale && scale != 1)
        {
            // Controls handle their pointer events themselves, so listen to handled ones too.
            element.AddHandler(UIElement.PointerPressedEvent, PressedHandler, true);
            element.AddHandler(UIElement.PointerReleasedEvent, ReleasedHandler, true);
            element.AddHandler(UIElement.PointerCaptureLostEvent, ReleasedHandler, true);
            element.AddHandler(UIElement.PointerCanceledEvent, ReleasedHandler, true);
            element.AddHandler(UIElement.PointerExitedEvent, ReleasedHandler, true);
        }
    }

    private static void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement element && (element is not Control control || control.IsEnabled))
        {
            var scale = (float)GetPressScale(element);
            SpringScale(element, new Vector3(scale, scale, 1), PressPeriod);
        }
    }

    private static void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement element)
        {
            SpringScale(element, Vector3.One, SettlePeriod);
        }
    }

    // Around the element's centre.
    private static void SpringScale(UIElement element, Vector3 to, TimeSpan period)
    {
        if (!AnimationsEnabled)
        {
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var size = element.ActualSize;
            visual.CenterPoint = new Vector3(size.X / 2, size.Y / 2, 0);
            visual.StartAnimation(nameof(Visual.Scale), Spring(visual.Compositor, to, period));
        }
        catch (Exception)
        {
            // An element whose scale XAML drives: no press motion.
        }
    }

    private static void OnThumbPressScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider)
        {
            return;
        }

        slider.RemoveHandler(UIElement.PointerPressedEvent, ThumbPressedHandler);
        slider.RemoveHandler(UIElement.PointerReleasedEvent, ThumbReleasedHandler);
        slider.RemoveHandler(UIElement.PointerCaptureLostEvent, ThumbReleasedHandler);
        slider.RemoveHandler(UIElement.PointerCanceledEvent, ThumbReleasedHandler);
        if (e.NewValue is double scale && scale != 1)
        {
            // Pressing the track moves the thumb there and drags it, so the slider's own press counts too.
            slider.AddHandler(UIElement.PointerPressedEvent, ThumbPressedHandler, true);
            slider.AddHandler(UIElement.PointerReleasedEvent, ThumbReleasedHandler, true);
            slider.AddHandler(UIElement.PointerCaptureLostEvent, ThumbReleasedHandler, true);
            slider.AddHandler(UIElement.PointerCanceledEvent, ThumbReleasedHandler, true);
        }
    }

    private static void OnThumbPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Slider { IsEnabled: true } slider && ThumbOf(slider) is { } thumb)
        {
            var scale = (float)GetThumbPressScale(slider);
            SpringScale(thumb, new Vector3(scale, scale, 1), PressPeriod);
        }
    }

    private static void OnThumbReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Slider slider && ThumbOf(slider) is { } thumb)
        {
            SpringScale(thumb, Vector3.One, SettlePeriod);
        }
    }

    // The stock Slider template's thumb parts.
    private static FrameworkElement? ThumbOf(Slider slider) =>
        FindNamed(slider, slider.Orientation == Orientation.Vertical ? "VerticalThumb" : "HorizontalThumb");

    private static void OnSlidesSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToggleButton toggle)
        {
            return;
        }

        toggle.Checked -= OnSegmentChecked;
        if (e.NewValue is true)
        {
            toggle.Checked += OnSegmentChecked;
        }
    }

    // The new segment's pill starts where the previous segment is, at its width, and springs into place. The selected
    // segment is drawn below its siblings meanwhile, so the moving pill never covers their labels.
    private static void OnSegmentChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle || VisualTreeHelper.GetParent(toggle) is not Panel panel)
        {
            return;
        }

        Selected.TryGetValue(panel, out var previous);
        Selected.AddOrUpdate(panel, toggle);
        if (previous is not null && !ReferenceEquals(previous, toggle))
        {
            Canvas.SetZIndex(previous, 0);
        }

        Canvas.SetZIndex(toggle, -1);
        if (!AnimationsEnabled
            || previous is null
            || ReferenceEquals(previous, toggle)
            || !toggle.IsLoaded
            || !previous.IsLoaded
            || toggle.ActualWidth <= 0
            || FindNamed(toggle, PillName) is not { } pill)
        {
            return;
        }

        try
        {
            var from = previous.TransformToVisual(toggle).TransformPoint(default);
            var visual = ElementCompositionPreview.GetElementVisual(pill);
            ElementCompositionPreview.SetIsTranslationEnabled(pill, true);
            visual.CenterPoint = new Vector3(0, (float)pill.ActualHeight / 2, 0);
            visual.Properties.InsertVector3("Translation", new Vector3((float)from.X, 0, 0));
            visual.Scale = new Vector3((float)(previous.ActualWidth / toggle.ActualWidth), 1, 1);
            visual.StartAnimation("Translation", Spring(visual.Compositor, Vector3.Zero, SettlePeriod));
            visual.StartAnimation(nameof(Visual.Scale), Spring(visual.Compositor, Vector3.One, SettlePeriod));
        }
        catch (Exception)
        {
            // Not laid out yet, or the pill is driven by XAML: the selection just switches.
        }
    }

    private static FrameworkElement? FindNamed(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element && element.Name == name)
            {
                return element;
            }

            if (FindNamed(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static SpringVector3NaturalMotionAnimation Spring(Compositor compositor, Vector3 to, TimeSpan period)
    {
        var spring = compositor.CreateSpringVector3Animation();
        spring.DampingRatio = Damping;
        spring.Period = period;
        spring.FinalValue = to;
        return spring;
    }
}
