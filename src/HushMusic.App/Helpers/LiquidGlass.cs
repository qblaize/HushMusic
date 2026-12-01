using System.Numerics;
using Microsoft.UI.Xaml.Media;

namespace HushMusic.App.Helpers;

/// <summary>
/// Shape helpers for Hush Liquid, set from its styles:
/// <list type="bullet">
/// <item><c>IsCapsule</c>: the corner radius is half the shorter side, kept as the element resizes. A fixed huge radius
/// doesn't make a capsule in XAML: the corners turn elliptical and a wide pill ends in points.</item>
/// <item><c>IsShaped</c>: tells the element's <see cref="LiquidGlassBrush"/> background its size and corner radius, for
/// the lens band and the bevel. Updated on size and theme changes only.</item>
/// </list>
/// Works on a Border, a Panel (Grid) or a Control.
/// </summary>
public static class LiquidGlass
{
    public static readonly DependencyProperty IsCapsuleProperty = DependencyProperty.RegisterAttached(
        "IsCapsule", typeof(bool), typeof(LiquidGlass), new PropertyMetadata(false, OnIsCapsuleChanged));

    public static readonly DependencyProperty IsShapedProperty = DependencyProperty.RegisterAttached(
        "IsShaped", typeof(bool), typeof(LiquidGlass), new PropertyMetadata(false, OnIsShapedChanged));

    /// <summary>
    /// The key of a refracting glass brush of Hush Liquid (e.g. "GlassCircle40Brush"): in Hush Liquid the element gets
    /// that glass as its background, in the theme it shows, and is told its shape; in the other designs nothing happens.
    /// </summary>
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.RegisterAttached(
        "Surface", typeof(string), typeof(LiquidGlass), new PropertyMetadata(null, OnSurfaceChanged));

    public static bool GetIsCapsule(DependencyObject element) => (bool)element.GetValue(IsCapsuleProperty);

    public static void SetIsCapsule(DependencyObject element, bool value) => element.SetValue(IsCapsuleProperty, value);

    public static bool GetIsShaped(DependencyObject element) => (bool)element.GetValue(IsShapedProperty);

    public static string? GetSurface(DependencyObject element) => (string?)element.GetValue(SurfaceProperty);

    public static void SetSurface(DependencyObject element, string? value) => element.SetValue(SurfaceProperty, value);

    public static void SetIsShaped(DependencyObject element, bool value) => element.SetValue(IsShapedProperty, value);

    private static void OnSurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || !Services.Shell.DesignSystems.IsLiquidActive)
        {
            return;
        }

        element.ActualThemeChanged -= OnSurfaceThemeChanged;
        if (e.NewValue is string { Length: > 0 })
        {
            element.ActualThemeChanged += OnSurfaceThemeChanged;
            ApplySurface(element);
            SetIsShaped(element, true);
        }
    }

    private static void OnSurfaceThemeChanged(FrameworkElement sender, object args) => ApplySurface(sender);

    private static void ApplySurface(FrameworkElement element)
    {
        if (GetSurface(element) is not { Length: > 0 } key
            || LiquidGlassTuning.Find(key, element.ActualTheme == ElementTheme.Light) is not { } glass)
        {
            return;
        }

        switch (element)
        {
            case Border border:
                border.Background = glass;
                break;
            case Panel panel:
                panel.Background = glass;
                break;
            case Control control:
                control.Background = glass;
                break;
        }
    }

    private static void OnIsCapsuleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.SizeChanged -= OnCapsuleSizeChanged;
        if (e.NewValue is true)
        {
            element.SizeChanged += OnCapsuleSizeChanged;
            Round(element);
        }
    }

    private static void OnCapsuleSizeChanged(object sender, SizeChangedEventArgs e) => Round((FrameworkElement)sender);

    private static void Round(FrameworkElement element)
    {
        var size = Math.Min(element.ActualWidth, element.ActualHeight);
        if (size <= 0)
        {
            return;
        }

        var radius = new CornerRadius(size / 2);
        switch (element)
        {
            case Border border when border.CornerRadius != radius:
                border.CornerRadius = radius;
                break;
            case Grid grid when grid.CornerRadius != radius:
                grid.CornerRadius = radius;
                break;
            case Control control when control.CornerRadius != radius:
                control.CornerRadius = radius;
                break;
        }
    }

    private static void OnIsShapedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.SizeChanged -= OnShapedSizeChanged;
        element.Loaded -= OnShapedLoaded;
        element.ActualThemeChanged -= OnShapedThemeChanged;
        if (e.NewValue is true)
        {
            element.SizeChanged += OnShapedSizeChanged;
            element.Loaded += OnShapedLoaded;
            element.ActualThemeChanged += OnShapedThemeChanged;
            Report(element);
        }
    }

    private static void OnShapedSizeChanged(object sender, SizeChangedEventArgs e) => Report((FrameworkElement)sender);

    // Also follows the window to a display with another scale.
    private static void OnShapedLoaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (element.XamlRoot is { } root)
        {
            root.Changed += (_, _) => Report(element);
        }

        Report(element);
    }

    // The background resolves to the other theme's brush after this event: report once that has happened.
    private static void OnShapedThemeChanged(FrameworkElement sender, object args) =>
        sender.DispatcherQueue.TryEnqueue(() => Report(sender));

    private static void Report(FrameworkElement element)
    {
        var background = element switch
        {
            Border border => border.Background,
            Panel panel => panel.Background,
            Control control => control.Background,
            _ => null,
        };
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return;
        }

        var size = new Vector2((float)element.ActualWidth, (float)element.ActualHeight);
        var radius = GetIsCapsule(element) ? Math.Min(size.X, size.Y) / 2 : (float)CornerOf(element);
        switch (background)
        {
            case LiquidGlassBrush glass:
                glass.SetShape(size, radius);
                break;

            // The refracting glass sizes itself from the bitmap it samples, but works in physical pixels: it needs the
            // display scale, and the element's corner radius for its optical edge.
            case WinUI.Composition.Hlsl.LiquidGlassBrush refracting:
                var scale = element.XamlRoot?.RasterizationScale ?? 1;
                if (refracting.RasterizationScale != scale)
                {
                    refracting.RasterizationScale = scale;
                }

                if (refracting.CornerRadius != radius)
                {
                    refracting.CornerRadius = radius;
                }

                break;
        }
    }

    private static double CornerOf(FrameworkElement element) => element switch
    {
        Border border => border.CornerRadius.TopLeft,
        Grid grid => grid.CornerRadius.TopLeft,
        Control control => control.CornerRadius.TopLeft,
        _ => 0,
    };
}
