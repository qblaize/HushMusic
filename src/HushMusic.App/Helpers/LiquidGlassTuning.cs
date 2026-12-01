using System.Runtime.CompilerServices;
using HushMusic.App.Services.Shell;
using WinUI.Composition.Hlsl;
using RefractingGlass = WinUI.Composition.Hlsl.LiquidGlassBrush;

namespace HushMusic.App.Helpers;

/// <summary>One tunable setting of Hush Liquid's refracting glass (a <see cref="RefractingGlass"/> property).</summary>
/// <param name="Key">The material property it sets, also the key it is saved under.</param>
/// <param name="Label">What Settings calls it.</param>
/// <param name="Group">The heading it is listed under.</param>
/// <param name="Minimum">Lowest value (within the material's own range).</param>
/// <param name="Maximum">Highest value (within the material's own range).</param>
/// <param name="Step">Slider step.</param>
public sealed record GlassParameter(string Key, string Label, string Group, double Minimum, double Maximum, double Step);

/// <summary>
/// Hush Liquid's glass settings, applied live to the refracting glass of the player bar and the sidebar: how frosted it
/// is (clear 0 to frosted 1: blur and extra tint), and each optical parameter the user tuned, separately for the dark and
/// the light theme. A parameter that was never tuned keeps the design's value. The brushes are the theme resources
/// themselves, so changes show at once and survive a theme switch.
/// </summary>
public static class LiquidGlassTuning
{
    /// <summary>The surface profiles, in the order of the material's enum.</summary>
    public static IReadOnlyList<string> SurfaceProfiles { get; } = ["Squircle", "Circle", "Concave", "Lip"];

    /// <summary>Everything Settings lets the user tune, in display order.</summary>
    public static IReadOnlyList<GlassParameter> Parameters { get; } =
    [
        new("RefractionStrength", "Refraction", "Bending", 0, 128, 1),
        new("BezelWidth", "Curved edge width", "Bending", 1, 64, 1),
        new("GlassThickness", "Thickness", "Bending", 0, 200, 1),
        new("RefractiveIndex", "Refractive index", "Bending", 1, 3.5, 0.05),
        new("SurfaceProfile", "Edge shape", "Bending", 0, 3, 1),
        new("ShapeRoundness", "Corner squareness", "Bending", 2, 8, 0.1),
        new("MagnificationStrength", "Edge magnification", "Bending", 0, 64, 1),
        new("Magnification", "Zoom", "Bending", 1, 2, 0.01),
        new("DispersionStrength", "Colour fringing", "Bending", 0, 16, 0.1),
        new("HighlightStrength", "Highlight", "Light", 0, 4, 0.05),
        new("HighlightSharpness", "Highlight sharpness", "Light", 0.25, 16, 0.25),
        new("LightAngle", "Light angle", "Light", -3.14, 3.14, 0.05),
        new("BorderThickness", "Rim width", "Light", 0, 8, 0.25),
        new("SpecularWidth", "Specular width", "Light", 0.25, 8, 0.25),
        new("SpecularSaturation", "Specular colour", "Light", 0, 20, 0.5),
        new("GlareFactor", "Glare", "Light", 0, 120, 1),
        new("RefFresnelFactor", "Fresnel rim", "Light", 0, 100, 1),
        new("InnerShadowStrength", "Inner shadow", "Light", 0, 1, 0.01),
        new("TintOpacity", "Tint", "Material", 0, 1, 0.01),
        new("Saturation", "Saturation", "Material", 0, 4, 0.05),
        new("Vibrance", "Vibrance", "Material", 0, 1, 0.01),
        new("Brightness", "Brightness", "Material", -1, 1, 0.01),
        new("Contrast", "Contrast", "Material", 0, 4, 0.05),
        new("Exposure", "Exposure", "Material", -4, 4, 0.05),
        new("EdgeSoftness", "Edge softness", "Material", 0.25, 4, 0.05),
        new("MaterialOpacity", "Opacity", "Material", 0, 1, 0.01),
    ];

    // Every refracting brush of the design and how the frost moves it: its blur from clear to frosted, the tint it gains,
    // and whether the tuned tint applies (glass with text on it keeps its own, for legibility).
    private static readonly Dictionary<string, (double MinBlur, double MaxBlur, double ExtraTint, bool TunedTint)> Tuned = new(StringComparer.Ordinal)
    {
        ["PlayerBarGlassBrush"] = (0.5, 22, 0.42, true),
        ["RailGlassBrush"] = (0.5, 24, 0.38, true),
        ["GlassBrush"] = (0.5, 20, 0.3, true),
        ["PillGlassBrush"] = (0.5, 16, 0.3, true),
        ["SegmentGlassBrush"] = (0.5, 16, 0.3, true),
        ["GlassStrongBrush"] = (12, 30, 0.2, false),
        ["GlassCircle32Brush"] = (0.5, 16, 0.3, true),
        ["GlassCircle36Brush"] = (0.5, 16, 0.3, true),
        ["GlassCircle40Brush"] = (0.5, 16, 0.3, true),
        ["GlassCircle48Brush"] = (0.5, 16, 0.3, true),
        ["NowPlayingTabsGlassBrush"] = (0.5, 16, 0.3, true),
        ["NowPlayingPanelGlassBrush"] = (8, 26, 0.25, false),
        ["MenuGlassBrush"] = (12, 30, 0.2, false),
    };

    // Each brush's own values from the design, read the first time it is tuned, so "Reset" can go back to them.
    private static readonly ConditionalWeakTable<RefractingGlass, Dictionary<string, double>> Designed = new();

    private static double s_frost;
    private static IReadOnlyDictionary<string, double> s_dark = new Dictionary<string, double>();
    private static IReadOnlyDictionary<string, double> s_light = new Dictionary<string, double>();

    /// <summary>The refracting brush <paramref name="key"/> of the light or the dark theme; null outside Hush Liquid.</summary>
    public static RefractingGlass? Find(string key, bool light) =>
        DesignSystems.IsLiquidActive ? Brushes(light).FirstOrDefault(b => KeyOf(b) == key) : null;

    /// <summary>The design's value of <paramref name="key"/> for a theme (what a reset returns to).</summary>
    public static double DesignedValue(string key, bool light) =>
        Brushes(light).Select(b => DesignedValues(b).GetValueOrDefault(key, double.NaN)).FirstOrDefault(v => !double.IsNaN(v), double.NaN);

    /// <summary>Sets everything at once (startup, or after a reset). Call on the UI thread.</summary>
    public static void Apply(double frost, IReadOnlyDictionary<string, double>? dark, IReadOnlyDictionary<string, double>? light)
    {
        s_frost = Math.Clamp(frost, 0, 1);
        s_dark = dark ?? new Dictionary<string, double>();
        s_light = light ?? new Dictionary<string, double>();
        ApplyAll();
    }

    /// <summary>How frosted the glass is, 0 (clear) to 1 (frosted). Call on the UI thread.</summary>
    public static void SetFrost(double frost)
    {
        s_frost = Math.Clamp(frost, 0, 1);
        ApplyAll();
    }

    /// <summary>The tuned values for one theme (replacing the earlier ones). Call on the UI thread.</summary>
    public static void SetTheme(bool light, IReadOnlyDictionary<string, double> values)
    {
        if (light)
        {
            s_light = values;
        }
        else
        {
            s_dark = values;
        }

        ApplyAll();
    }

    private static void ApplyAll()
    {
        if (!DesignSystems.IsLiquidActive || Application.Current?.Resources is null)
        {
            return;
        }

        foreach (var light in new[] { false, true })
        {
            var values = light ? s_light : s_dark;
            foreach (var brush in Brushes(light))
            {
                var designed = DesignedValues(brush);
                foreach (var parameter in Parameters)
                {
                    var recipe = Tuned[KeyOf(brush)];
                    var own = parameter.Key == "TintOpacity" && !recipe.TunedTint;
                    var value = !own && values.TryGetValue(parameter.Key, out var tuned) ? Math.Clamp(tuned, parameter.Minimum, parameter.Maximum) : designed[parameter.Key];
                    if (parameter.Key == "TintOpacity")
                    {
                        value = Math.Min(1, value + (s_frost * recipe.ExtraTint));
                    }

                    Set(brush, parameter.Key, value);
                }

                // A blur radius of exactly 0 makes the material fall back to its solid colour, so "clear" is a tiny blur.
                var (minBlur, maxBlur, _, _) = Tuned[KeyOf(brush)];
                var blur = Math.Max(minBlur, Math.Round(minBlur + (s_frost * (maxBlur - minBlur)), 1));
                if (brush.BlurRadius != blur)
                {
                    brush.BlurRadius = blur;
                }
            }
        }
    }

    private static Dictionary<string, double> DesignedValues(RefractingGlass brush) =>
        Designed.GetValue(brush, b => Parameters.ToDictionary(p => p.Key, p => Get(b, p.Key)));

    private static readonly ConditionalWeakTable<RefractingGlass, string> Keys = new();

    private static string KeyOf(RefractingGlass brush) => Keys.TryGetValue(brush, out var key) ? key : "PlayerBarGlassBrush";

    // The tuned brushes of one theme: the dark theme's are under "Default" or "Dark", the light theme's under "Light".
    private static IEnumerable<RefractingGlass> Brushes(bool light)
    {
        if (Application.Current?.Resources is not { } resources)
        {
            yield break;
        }

        foreach (var (key, brush) in Find(resources, light ? ["Light"] : ["Default", "Dark"], inTheme: false))
        {
            Keys.AddOrUpdate(brush, key);
            yield return brush;
        }
    }

    private static IEnumerable<(string Key, RefractingGlass Brush)> Find(ResourceDictionary dictionary, string[] themes, bool inTheme)
    {
        if (inTheme)
        {
            foreach (var (key, value) in dictionary)
            {
                if (key is string name && Tuned.ContainsKey(name) && value is RefractingGlass brush)
                {
                    yield return (name, brush);
                }
            }
        }

        foreach (var (key, value) in dictionary.ThemeDictionaries)
        {
            if (key is string theme && themes.Contains(theme) && value is ResourceDictionary themed)
            {
                foreach (var found in Find(themed, themes, inTheme: true))
                {
                    yield return found;
                }
            }
        }

        foreach (var merged in dictionary.MergedDictionaries)
        {
            foreach (var found in Find(merged, themes, inTheme))
            {
                yield return found;
            }
        }
    }

    private static double Get(RefractingGlass brush, string key) => key switch
    {
        "RefractionStrength" => brush.RefractionStrength,
        "BezelWidth" => brush.BezelWidth,
        "GlassThickness" => brush.GlassThickness,
        "RefractiveIndex" => brush.RefractiveIndex,
        "SurfaceProfile" => (double)(int)brush.SurfaceProfile,
        "ShapeRoundness" => brush.ShapeRoundness,
        "MagnificationStrength" => brush.MagnificationStrength,
        "Magnification" => brush.Magnification,
        "DispersionStrength" => brush.DispersionStrength,
        "HighlightStrength" => brush.HighlightStrength,
        "HighlightSharpness" => brush.HighlightSharpness,
        "LightAngle" => brush.LightAngle,
        "BorderThickness" => brush.BorderThickness,
        "SpecularWidth" => brush.SpecularWidth,
        "SpecularSaturation" => brush.SpecularSaturation,
        "GlareFactor" => brush.GlareFactor,
        "RefFresnelFactor" => brush.RefFresnelFactor,
        "InnerShadowStrength" => brush.InnerShadowStrength,
        "TintOpacity" => brush.TintOpacity,
        "Saturation" => brush.Saturation,
        "Vibrance" => brush.Vibrance,
        "Brightness" => brush.Brightness,
        "Contrast" => brush.Contrast,
        "Exposure" => brush.Exposure,
        "EdgeSoftness" => brush.EdgeSoftness,
        "MaterialOpacity" => brush.MaterialOpacity,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    // Only writes what changed: each write rebuilds a little of the material.
    private static void Set(RefractingGlass brush, string key, double value)
    {
        if (Get(brush, key) == value)
        {
            return;
        }

        switch (key)
        {
            case "RefractionStrength": brush.RefractionStrength = value; break;
            case "BezelWidth": brush.BezelWidth = value; break;
            case "GlassThickness": brush.GlassThickness = value; break;
            case "RefractiveIndex": brush.RefractiveIndex = value; break;
            case "SurfaceProfile": brush.SurfaceProfile = (LiquidGlassSurfaceProfile)(int)Math.Round(value); break;
            case "ShapeRoundness": brush.ShapeRoundness = value; break;
            case "MagnificationStrength": brush.MagnificationStrength = value; break;
            case "Magnification": brush.Magnification = value; break;
            case "DispersionStrength": brush.DispersionStrength = value; break;
            case "HighlightStrength": brush.HighlightStrength = value; break;
            case "HighlightSharpness": brush.HighlightSharpness = value; break;
            case "LightAngle": brush.LightAngle = value; break;
            case "BorderThickness": brush.BorderThickness = value; break;
            case "SpecularWidth": brush.SpecularWidth = value; break;
            case "SpecularSaturation": brush.SpecularSaturation = value; break;
            case "GlareFactor": brush.GlareFactor = value; break;
            case "RefFresnelFactor": brush.RefFresnelFactor = value; break;
            case "InnerShadowStrength": brush.InnerShadowStrength = value; break;
            case "TintOpacity": brush.TintOpacity = value; break;
            case "Saturation": brush.Saturation = value; break;
            case "Vibrance": brush.Vibrance = value; break;
            case "Brightness": brush.Brightness = value; break;
            case "Contrast": brush.Contrast = value; break;
            case "Exposure": brush.Exposure = value; break;
            case "EdgeSoftness": brush.EdgeSoftness = value; break;
            case "MaterialOpacity": brush.MaterialOpacity = value; break;
        }
    }
}
