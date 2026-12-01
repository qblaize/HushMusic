namespace HushMusic.Core.Services;

/// <summary>
/// The values of <see cref="Abstractions.AppSettings.DesignSystem"/> and what each design loads. Pure logic: the App
/// merges the dictionaries and restarts.
/// </summary>
/// <remarks>
/// Hush is the app's own design. Windows is the stock Windows 11 look. Liquid ("Hush Liquid") is Hush with translucent,
/// floating glass chrome. Windows and Liquid each redefine Hush's keys in a folder of override dictionaries, one per
/// dictionary App.xaml merges.
/// </remarks>
public static class DesignSystemSetting
{
    public const string Hush = "Hush";

    public const string Windows = "Windows";

    public const string Liquid = "Liquid";

    /// <summary>Every design, in the order Settings lists them.</summary>
    public static IReadOnlyList<string> All { get; } = [Hush, Windows, Liquid];

    public static bool IsWindows(string? value) => Matches(value, Windows);

    /// <summary>"Liquid", or its shown name "Hush Liquid".</summary>
    public static bool IsLiquid(string? value) => Matches(value, Liquid) || Matches(value, "Hush Liquid");

    /// <summary>The stored value as one of <see cref="All"/>: case and spaces don't matter, anything unknown is Hush.</summary>
    public static string Normalize(string? value) =>
        IsWindows(value) ? Windows
        : IsLiquid(value) ? Liquid
        : Hush;

    /// <summary>The name Settings shows.</summary>
    public static string Label(string? value) => Normalize(value) switch
    {
        Windows => "Windows",
        Liquid => "Hush Liquid",
        _ => "Hush",
    };

    /// <summary>The folder under Resources holding the design's override dictionaries; null for Hush (nothing to merge).</summary>
    public static string? OverrideFolder(string? value) => Normalize(value) switch
    {
        Windows => "Fluent",
        Liquid => "Liquid",
        _ => null,
    };

    /// <summary>
    /// The Windows design replaces Hush's restyling of stock controls (Fluent brushes, type ramp, corner radii, accent)
    /// with the stock values; Liquid builds on Hush's and keeps it.
    /// </summary>
    public static bool UsesStockControls(string? value) => IsWindows(value);

    /// <summary>
    /// The override of a Hush dictionary: <c>ms-appx:///Resources/Theme.xaml</c> with folder <c>Liquid</c> is
    /// <c>ms-appx:///Resources/Liquid/Theme.xaml</c>. Null when <paramref name="source"/> isn't a top-level Resources dictionary.
    /// </summary>
    public static string? OverrideSource(string? source, string folder)
    {
        const string Prefix = "ms-appx:///Resources/";
        if (string.IsNullOrEmpty(source)
            || string.IsNullOrEmpty(folder)
            || !source.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            || !source.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var file = source[Prefix.Length..];
        return file.Contains('/', StringComparison.Ordinal) ? null : $"{Prefix}{folder}/{file}";
    }

    private static bool Matches(string? value, string design) =>
        string.Equals(value?.Trim(), design, StringComparison.OrdinalIgnoreCase);
}
