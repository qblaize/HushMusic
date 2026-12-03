using Microsoft.UI.Xaml.Media;

namespace HushMusic.App.Helpers;

/// <summary>The icon font of the running design, for icons made in code (XAML icons name SymbolThemeFontFamily).</summary>
public static class Symbols
{
    private static FontFamily? s_font;

    /// <summary>
    /// SymbolThemeFontFamily: Segoe Fluent Icons in Hush and Windows, the rounded symbol font in Hush Liquid. A FontIcon's
    /// own default is Segoe Fluent Icons whatever the design, so icons name this font themselves.
    /// </summary>
    public static FontFamily Font =>
        s_font ??= Application.Current.Resources.TryGetValue("SymbolThemeFontFamily", out var value) && value is FontFamily font
            ? font
            : new FontFamily("Segoe Fluent Icons");
}
