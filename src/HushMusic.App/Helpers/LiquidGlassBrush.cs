using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Effects;
using Windows.UI;
using HushMusic.Core.Services;

namespace HushMusic.App.Helpers;

/// <summary>
/// The glass of Hush Liquid: what is behind the element, blurred, made more vivid, under a light tint and a soft
/// highlight across the top. Optionally, for a brush that paints a single element whose shape <see cref="LiquidGlass"/>
/// reports, a lens band along the edges (what is behind, magnified toward the centre and barely blurred, so it looks
/// bent by thick glass) and a bevel (a lit hairline and a soft inner glow). Falls back to
/// <see cref="XamlCompositionBrushBase.FallbackColor"/> while Windows transparency effects or energy saver say so
/// (<see cref="GlassSupport"/>), or where the effect can't be made.
/// </summary>
/// <remarks>
/// <para>
/// One Composition effect: in-app backdrop → Gaussian blur (<see cref="BlurAmount"/>) → colour matrix
/// (<see cref="Saturation"/>, <see cref="VibrancyMatrix"/>) → tint; then, when present, the lens band (the same backdrop
/// through a 2D transform, a light blur and the tint, masked to the edges), the sheen gradient and the bevel, drawn over
/// it. Nothing animates: the compositor redraws the glass only when what is behind it changes, and the lens mask and the
/// bevel (shape visuals rendered into surfaces) only when the element's size changes.
/// </para>
/// <para>
/// The effect factory depends only on the recipe (blur, saturation, sheen, lens, bevel), so one factory per recipe and
/// compositor serves every brush, in both themes. A brush instance is shared by every element that uses it (XAML
/// connects it once); theme dictionaries hold one instance per theme.
/// </para>
/// </remarks>
public sealed partial class LiquidGlassBrush : XamlCompositionBrushBase
{
    public static readonly DependencyProperty TintColorProperty = DependencyProperty.Register(
        nameof(TintColor), typeof(Color), typeof(LiquidGlassBrush), new PropertyMetadata(Color.FromArgb(0x99, 0x1C, 0x1C, 0x1E), OnRecipeChanged));

    public static readonly DependencyProperty BlurAmountProperty = DependencyProperty.Register(
        nameof(BlurAmount), typeof(double), typeof(LiquidGlassBrush), new PropertyMetadata(30.0, OnRecipeChanged));

    public static readonly DependencyProperty SaturationProperty = DependencyProperty.Register(
        nameof(Saturation), typeof(double), typeof(LiquidGlassBrush), new PropertyMetadata(1.8, OnRecipeChanged));

    public static readonly DependencyProperty SheenColorProperty = DependencyProperty.Register(
        nameof(SheenColor), typeof(Color), typeof(LiquidGlassBrush), new PropertyMetadata(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), OnRecipeChanged));

    public static readonly DependencyProperty SheenExtentProperty = DependencyProperty.Register(
        nameof(SheenExtent), typeof(double), typeof(LiquidGlassBrush), new PropertyMetadata(0.5, OnRecipeChanged));

    public static readonly DependencyProperty LensWidthProperty = DependencyProperty.Register(
        nameof(LensWidth), typeof(double), typeof(LiquidGlassBrush), new PropertyMetadata(0.0, OnRecipeChanged));

    public static readonly DependencyProperty LensDepthProperty = DependencyProperty.Register(
        nameof(LensDepth), typeof(double), typeof(LiquidGlassBrush), new PropertyMetadata(6.0, OnRecipeChanged));

    public static readonly DependencyProperty LensBlurProperty = DependencyProperty.Register(
        nameof(LensBlur), typeof(double), typeof(LiquidGlassBrush), new PropertyMetadata(1.5, OnRecipeChanged));

    public static readonly DependencyProperty RimColorProperty = DependencyProperty.Register(
        nameof(RimColor), typeof(Color), typeof(LiquidGlassBrush), new PropertyMetadata(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), OnRecipeChanged));

    public static readonly DependencyProperty RimLowColorProperty = DependencyProperty.Register(
        nameof(RimLowColor), typeof(Color), typeof(LiquidGlassBrush), new PropertyMetadata(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), OnRecipeChanged));

    public static readonly DependencyProperty GlowColorProperty = DependencyProperty.Register(
        nameof(GlowColor), typeof(Color), typeof(LiquidGlassBrush), new PropertyMetadata(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), OnRecipeChanged));

    public static readonly DependencyProperty OutlineColorProperty = DependencyProperty.Register(
        nameof(OutlineColor), typeof(Color), typeof(LiquidGlassBrush), new PropertyMetadata(Color.FromArgb(0, 0, 0, 0), OnRecipeChanged));

    // The lens transform is the one effect property set per brush, as the element's size changes.
    private const string LensMatrixProperty = "Lens.TransformMatrix";

    private static readonly Dictionary<(Compositor Compositor, float Blur, float Saturation, bool Sheen, float LensBlur, bool Rim), CompositionEffectFactory?> Factories = [];

    // The effect brush's inputs, disposed with it.
    private readonly List<CompositionObject> _parts = [];
    private DispatcherQueue? _dispatcher;
    private bool _connected;

    // The element the brush paints (from LiquidGlass.IsShaped), for the lens and the bevel; zero until known.
    private Vector2 _size;
    private float _radius;
    private CompositionEffectBrush? _effect;
    private ShapeVisual? _maskShapes;
    private CompositionVisualSurface? _maskSurface;
    private ShapeVisual? _rimShapes;
    private CompositionVisualSurface? _rimSurface;

    /// <summary>Drawn over the blurred backdrop; its alpha is how much of it covers the backdrop.</summary>
    public Color TintColor
    {
        get => (Color)GetValue(TintColorProperty);
        set => SetValue(TintColorProperty, value);
    }

    /// <summary>Standard deviation of the blur, in pixels.</summary>
    public double BlurAmount
    {
        get => (double)GetValue(BlurAmountProperty);
        set => SetValue(BlurAmountProperty, value);
    }

    /// <summary>1 keeps the backdrop's colours; above 1 makes them more vivid (vibrancy).</summary>
    public double Saturation
    {
        get => (double)GetValue(SaturationProperty);
        set => SetValue(SaturationProperty, value);
    }

    /// <summary>The highlight at the top edge; transparent for none. It fades out down to <see cref="SheenExtent"/>.</summary>
    public Color SheenColor
    {
        get => (Color)GetValue(SheenColorProperty);
        set => SetValue(SheenColorProperty, value);
    }

    /// <summary>How far down the highlight reaches, as a fraction of the element's height.</summary>
    public double SheenExtent
    {
        get => (double)GetValue(SheenExtentProperty);
        set => SetValue(SheenExtentProperty, value);
    }

    /// <summary>
    /// Width of the band along the edges where the glass bends what is behind it (0 for none). It needs the element's
    /// shape (<see cref="LiquidGlass"/>), so it is for a brush that paints a single element.
    /// </summary>
    public double LensWidth
    {
        get => (double)GetValue(LensWidthProperty);
        set => SetValue(LensWidthProperty, value);
    }

    /// <summary>How far, in pixels, content at the very edge is pulled inward by the lens.</summary>
    public double LensDepth
    {
        get => (double)GetValue(LensDepthProperty);
        set => SetValue(LensDepthProperty, value);
    }

    /// <summary>The lens band's own light blur, in pixels.</summary>
    public double LensBlur
    {
        get => (double)GetValue(LensBlurProperty);
        set => SetValue(LensBlurProperty, value);
    }

    /// <summary>The bevel's hairline at the top (it fades along the sides to <see cref="RimLowColor"/>); transparent for none.</summary>
    public Color RimColor
    {
        get => (Color)GetValue(RimColorProperty);
        set => SetValue(RimColorProperty, value);
    }

    /// <summary>The bevel's hairline at the bottom, where light leaves the glass.</summary>
    public Color RimLowColor
    {
        get => (Color)GetValue(RimLowColorProperty);
        set => SetValue(RimLowColorProperty, value);
    }

    /// <summary>The soft glow just inside the rim, as if the glass were thick.</summary>
    public Color GlowColor
    {
        get => (Color)GetValue(GlowColorProperty);
        set => SetValue(GlowColorProperty, value);
    }

    /// <summary>A hairline at the very edge, for contrast on light backgrounds; transparent for none.</summary>
    public Color OutlineColor
    {
        get => (Color)GetValue(OutlineColorProperty);
        set => SetValue(OutlineColorProperty, value);
    }

    private bool HasLens => LensWidth > 0 && LensDepth > 0;

    private bool HasRim => RimColor.A > 0 || RimLowColor.A > 0 || GlowColor.A > 0 || OutlineColor.A > 0;

    /// <summary>
    /// The size and corner radius of the element the brush paints (from <see cref="LiquidGlass"/>). The lens and the
    /// bevel follow it; nothing is redrawn until it changes.
    /// </summary>
    public void SetShape(Vector2 size, float cornerRadius)
    {
        var radius = Math.Clamp(cornerRadius, 0, Math.Max(0, Math.Min(size.X, size.Y) / 2));
        if (size == _size && radius == _radius)
        {
            return;
        }

        _size = size;
        _radius = radius;
        ApplyShape();
    }

    protected override void OnConnected()
    {
        if (_connected)
        {
            return;
        }

        _connected = true;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        GlassSupport.EnsureStarted();
        GlassSupport.Changed += OnSupportChanged;
        Build();
    }

    protected override void OnDisconnected()
    {
        if (!_connected)
        {
            return;
        }

        _connected = false;
        GlassSupport.Changed -= OnSupportChanged;
        Release();
    }

    private static void OnRecipeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var brush = (LiquidGlassBrush)d;
        if (brush._connected)
        {
            brush.Build();
        }
    }

    // Raised on the main UI thread; a brush shown in another thread's window rebuilds on its own thread.
    private void OnSupportChanged(object? sender, EventArgs e)
    {
        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            Rebuild();
        }
        else
        {
            _dispatcher.TryEnqueue(Rebuild);
        }
    }

    private void Rebuild()
    {
        if (_connected)
        {
            Build();
        }
    }

    private void Build()
    {
        Release();
        var compositor = Microsoft.UI.Xaml.Media.CompositionTarget.GetCompositorForCurrentThread();
        if (GlassSupport.IsEnabled && TryCreateGlass(compositor) is { } glass)
        {
            _parts.Add(glass);
            CompositionBrush = glass;
            return;
        }

        var fallback = compositor.CreateColorBrush(FallbackColor);
        _parts.Add(fallback);
        CompositionBrush = fallback;
    }

    private CompositionBrush? TryCreateGlass(Compositor compositor)
    {
        var sheen = SheenColor.A > 0 && SheenExtent > 0;
        var lensBlur = HasLens ? (float)Math.Max(0, LensBlur) : -1;
        var (factory, recipe) = Factory(compositor, (float)BlurAmount, (float)Saturation, sheen, lensBlur, HasRim);
        if (factory is null)
        {
            return null;
        }

        CompositionEffectBrush? brush = null;
        List<CompositionObject> inputs = [];
        try
        {
            brush = factory.CreateBrush();
            brush.SetSourceParameter("backdrop", Keep(inputs, compositor.CreateBackdropBrush()));
            brush.SetSourceParameter("tint", Keep(inputs, compositor.CreateColorBrush(TintColor)));
            if (recipe.Sheen)
            {
                brush.SetSourceParameter("sheen", Keep(inputs, Sheen(compositor)));
            }

            if (recipe.LensBlur >= 0)
            {
                _maskShapes = compositor.CreateShapeVisual();
                _maskSurface = compositor.CreateVisualSurface();
                _maskSurface.SourceVisual = _maskShapes;
                inputs.Add(_maskShapes);
                inputs.Add(_maskSurface);
                brush.SetSourceParameter("mask", Keep(inputs, Surface(compositor, _maskSurface)));
            }

            if (recipe.Rim)
            {
                _rimShapes = compositor.CreateShapeVisual();
                _rimSurface = compositor.CreateVisualSurface();
                _rimSurface.SourceVisual = _rimShapes;
                inputs.Add(_rimShapes);
                inputs.Add(_rimSurface);
                brush.SetSourceParameter("rim", Keep(inputs, Surface(compositor, _rimSurface)));
            }

            _parts.AddRange(inputs);
            _effect = brush;
            ApplyShape();
            return brush;
        }
        catch (Exception)
        {
            brush?.Dispose();
            inputs.ForEach(input => input.Dispose());
            _effect = null;
            _maskShapes = null;
            _maskSurface = null;
            _rimShapes = null;
            _rimSurface = null;
            GlassSupport.ReportEffectFailure();
            return null;
        }

        static CompositionBrush Keep(List<CompositionObject> inputs, CompositionBrush input)
        {
            inputs.Add(input);
            return input;
        }
    }

    // A visual surface drawn at the element's top-left corner, at its own size (no stretching).
    private static CompositionSurfaceBrush Surface(Compositor compositor, CompositionVisualSurface surface)
    {
        var brush = compositor.CreateSurfaceBrush(surface);
        brush.Stretch = CompositionStretch.None;
        brush.HorizontalAlignmentRatio = 0;
        brush.VerticalAlignmentRatio = 0;
        return brush;
    }

    // Redraws the lens mask and the bevel for the element's size, and centres the lens on it. Runs on a size change.
    private void ApplyShape()
    {
        if (_effect is null || _size.X < 1 || _size.Y < 1)
        {
            return;
        }

        var compositor = _effect.Compositor;
        if (_maskShapes is not null && _maskSurface is not null)
        {
            // Magnify about the centre so content at every edge is pulled in by LensDepth: a different scale per axis.
            var depth = (float)Math.Min(LensDepth, Math.Min(_size.X, _size.Y) / 4);
            var scaleX = _size.X / (_size.X - (2 * depth));
            var scaleY = _size.Y / (_size.Y - (2 * depth));
            var centre = _size / 2;
            _effect.Properties.InsertMatrix3x2(LensMatrixProperty, new Matrix3x2(scaleX, 0, 0, scaleY, centre.X * (1 - scaleX), centre.Y * (1 - scaleY)));

            // The band fades from the edge inward: concentric rings, more opaque outside.
            _maskShapes.Shapes.Clear();
            _maskShapes.Size = _size;
            _maskSurface.SourceSize = _size;
            var width = (float)Math.Min(LensWidth, Math.Min(_size.X, _size.Y) / 2);
            var rings = Math.Max(4, (int)Math.Ceiling(width / 1.5));
            var step = width / rings;
            for (var i = 0; i < rings; i++)
            {
                var t = (i + 0.5f) / rings;
                var alpha = (byte)Math.Round(255 * Math.Pow(1 - t, 1.4));
                _maskShapes.Shapes.Add(Ring(compositor, t * width, step + 0.6f, compositor.CreateColorBrush(Color.FromArgb(alpha, 255, 255, 255))));
            }
        }

        if (_rimShapes is not null && _rimSurface is not null)
        {
            _rimShapes.Shapes.Clear();
            _rimShapes.Size = _size;
            _rimSurface.SourceSize = _size;
            if (GlowColor.A > 0)
            {
                var glow = GlowColor;
                _rimShapes.Shapes.Add(Ring(compositor, 2.25f, 1.5f, compositor.CreateColorBrush(glow)));
                _rimShapes.Shapes.Add(Ring(compositor, 3.75f, 1.5f, compositor.CreateColorBrush(Color.FromArgb((byte)(glow.A / 2), glow.R, glow.G, glow.B))));
                _rimShapes.Shapes.Add(Ring(compositor, 5.25f, 1.5f, compositor.CreateColorBrush(Color.FromArgb((byte)(glow.A / 5), glow.R, glow.G, glow.B))));
            }

            if (OutlineColor.A > 0)
            {
                _rimShapes.Shapes.Add(Ring(compositor, 0.5f, 1, compositor.CreateColorBrush(OutlineColor)));
            }

            if (RimColor.A > 0 || RimLowColor.A > 0)
            {
                // Light catches the top edge, fades along the sides and comes back softer at the bottom.
                var rim = compositor.CreateLinearGradientBrush();
                rim.StartPoint = Vector2.Zero;
                rim.EndPoint = new Vector2(0, 1);
                var top = RimColor;
                rim.ColorStops.Add(compositor.CreateColorGradientStop(0, top));
                rim.ColorStops.Add(compositor.CreateColorGradientStop(0.5f, Color.FromArgb((byte)(top.A * 0.3), top.R, top.G, top.B)));
                rim.ColorStops.Add(compositor.CreateColorGradientStop(1, RimLowColor));
                _rimShapes.Shapes.Add(Ring(compositor, 1.1f, 1.2f, rim));
            }
        }
    }

    // A rounded-rectangle outline whose stroke is centred `inset` pixels inside the element's edge.
    private CompositionSpriteShape Ring(Compositor compositor, float inset, float thickness, CompositionBrush stroke)
    {
        var geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.Offset = new Vector2(inset);
        geometry.Size = Vector2.Max(Vector2.Zero, _size - new Vector2(2 * inset));
        geometry.CornerRadius = new Vector2(Math.Max(0, _radius - inset));
        var shape = compositor.CreateSpriteShape(geometry);
        shape.StrokeBrush = stroke;
        shape.StrokeThickness = thickness;
        return shape;
    }

    // Vertical, relative to the element: the sheen colour at the top edge, gone at SheenExtent of the height.
    private CompositionLinearGradientBrush Sheen(Compositor compositor)
    {
        var gradient = compositor.CreateLinearGradientBrush();
        gradient.StartPoint = Vector2.Zero;
        gradient.EndPoint = new Vector2(0, (float)Math.Clamp(SheenExtent, 0.01, 1));
        var color = SheenColor;
        gradient.ColorStops.Add(compositor.CreateColorGradientStop(0, color));
        gradient.ColorStops.Add(compositor.CreateColorGradientStop(0.45f, Color.FromArgb((byte)(color.A * 0.35), color.R, color.G, color.B)));
        gradient.ColorStops.Add(compositor.CreateColorGradientStop(1, Color.FromArgb(0, color.R, color.G, color.B)));
        return gradient;
    }

    // One description per recipe and compositor. A system that can't make it gets solid glass; the lens, the bevel and
    // the vivid step are optional (glass without them is still glass), so a failure tries simpler recipes. Returns the
    // recipe the factory was made for, which says which inputs it takes.
    private static (CompositionEffectFactory? Factory, Recipe Recipe) Factory(Compositor compositor, float blur, float saturation, bool sheen, float lensBlur, bool rim)
    {
        var key = (compositor, blur, saturation, sheen, lensBlur, rim);
        lock (Factories)
        {
            Recipe[] recipes =
            [
                new(blur, saturation, sheen, lensBlur, rim),
                new(blur, saturation, sheen, -1, rim),
                new(blur, saturation, sheen, -1, false),
                new(blur, 1, sheen, -1, false),
            ];
            foreach (var recipe in recipes.Distinct())
            {
                var recipeKey = (compositor, recipe.Blur, recipe.Saturation, recipe.Sheen, recipe.LensBlur, recipe.Rim);
                if (Factories.TryGetValue(recipeKey, out var cached))
                {
                    if (cached is not null)
                    {
                        return (cached, recipe);
                    }

                    continue;
                }

                var factory = TryFactory(compositor, recipe);
                Factories[recipeKey] = factory;
                if (factory is not null)
                {
                    return (factory, recipe);
                }
            }

            GlassSupport.ReportEffectFailure();
            Factories[key] = null;
            return (null, recipes[0]);
        }
    }

    private static CompositionEffectFactory? TryFactory(Compositor compositor, Recipe recipe)
    {
        try
        {
            var backdrop = new CompositionEffectSourceParameter("backdrop");
            var tint = new CompositionEffectSourceParameter("tint");
            var blurred = Direct2DEffect.GaussianBlur(backdrop, recipe.Blur);
            var vivid = recipe.Saturation == 1 ? blurred : Direct2DEffect.ColorMatrix(blurred, VibrancyMatrix.Saturation(recipe.Saturation));
            List<IGraphicsEffectSource> layers = [vivid, tint];
            if (recipe.LensBlur >= 0)
            {
                // The edge band: the backdrop magnified toward the centre (bent, as by thick glass), barely blurred,
                // under the same tint, kept only where the mask is, over the frosted middle.
                var bent = Direct2DEffect.Transform("Lens", backdrop);
                var soft = recipe.LensBlur > 0 ? Direct2DEffect.GaussianBlur(bent, recipe.LensBlur) : bent;
                var lens = recipe.Saturation == 1 ? soft : Direct2DEffect.ColorMatrix(soft, VibrancyMatrix.Saturation(recipe.Saturation));
                layers.Add(Direct2DEffect.Masked(Direct2DEffect.Composite(lens, tint), new CompositionEffectSourceParameter("mask")));
            }

            if (recipe.Sheen)
            {
                layers.Add(new CompositionEffectSourceParameter("sheen"));
            }

            if (recipe.Rim)
            {
                layers.Add(new CompositionEffectSourceParameter("rim"));
            }

            var glass = Direct2DEffect.Composite([.. layers]);
            var factory = recipe.LensBlur >= 0
                ? compositor.CreateEffectFactory(glass, [LensMatrixProperty])
                : compositor.CreateEffectFactory(glass);
            return factory.LoadStatus is CompositionEffectFactoryLoadStatus.Success or CompositionEffectFactoryLoadStatus.Pending ? factory : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Release()
    {
        CompositionBrush = null;
        _effect = null;
        _maskShapes = null;
        _maskSurface = null;
        _rimShapes = null;
        _rimSurface = null;
        foreach (var part in _parts)
        {
            part.Dispose();
        }

        _parts.Clear();
    }

    // lensBlur < 0: no lens.
    private readonly record struct Recipe(float Blur, float Saturation, bool Sheen, float LensBlur, bool Rim);
}
