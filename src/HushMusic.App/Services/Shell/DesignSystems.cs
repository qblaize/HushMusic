using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Core;
using HushMusic.Core.Services;

namespace HushMusic.App.Services.Shell;

/// <summary>
/// The three looks of the app: Hush's own design, the stock Windows 11 (Fluent) one, or Hush Liquid (Hush with
/// translucent floating glass). The choice is stored in <see cref="Core.Abstractions.AppSettings.DesignSystem"/>
/// (values: <see cref="DesignSystemSetting"/>) and applied once at startup, before the window is created.
/// </summary>
public static class DesignSystems
{
    public const string Hush = DesignSystemSetting.Hush;

    public const string Windows = DesignSystemSetting.Windows;

    public const string Liquid = DesignSystemSetting.Liquid;

    /// <summary>A restarted copy gets <c>--restart-after &lt;process id&gt;</c> and waits for that process to exit.</summary>
    public const string RestartArgument = "--restart-after";

    private static readonly TimeSpan RestartWait = TimeSpan.FromSeconds(15);

    // The dictionaries App.xaml merges that a design may redefine (Resources/<folder>/ holds one file per name).
    private static readonly HashSet<string> Overridable = new(StringComparer.OrdinalIgnoreCase)
    {
        "ms-appx:///Resources/Theme.xaml",
        "ms-appx:///Resources/Styles.xaml",
        "ms-appx:///Resources/ShellResources.xaml",
        "ms-appx:///Resources/PageResources.xaml",
    };

    // Theme.xaml gives stock controls Hush's violet. These are system resources, not entries of the stock dictionary.
    private static readonly HashSet<string> SystemAccentKeys =
    [
        "SystemAccentColor",
        "SystemAccentColorLight1",
        "SystemAccentColorLight2",
        "SystemAccentColorLight3",
        "SystemAccentColorDark1",
        "SystemAccentColorDark2",
        "SystemAccentColorDark3",
    ];

    /// <summary>The design the running app was started with.</summary>
    public static string Active { get; set; } = Hush;

    public static bool IsWindowsActive => IsWindows(Active);

    /// <summary>Hush Liquid is running. The one switch for code that must differ in that design.</summary>
    public static bool IsLiquidActive => DesignSystemSetting.IsLiquid(Active);

    /// <summary>Hush or Windows is running (for XAML that loads an element only outside Hush Liquid).</summary>
    public static bool IsNotLiquidActive => !IsLiquidActive;

    public static bool IsWindows(string? value) => DesignSystemSetting.IsWindows(value);

    public static bool IsLiquid(string? value) => DesignSystemSetting.IsLiquid(value);

    public static string Normalize(string? value) => DesignSystemSetting.Normalize(value);

    /// <summary>
    /// Puts <paramref name="design"/>'s override dictionaries over the Hush dictionaries merged in App.xaml. Call once,
    /// before any window or page exists. Does nothing for Hush. Returns how many stock overrides were dropped from the
    /// Hush theme (Windows design only).
    /// </summary>
    /// <remarks>
    /// Resources/Fluent (Windows) and Resources/Liquid (Hush Liquid) each have one dictionary per Hush dictionary,
    /// redefining the keys that design changes. Each is merged right after the dictionary it overrides, and the Hush
    /// dictionaries after that are loaded again, so their StaticResource references (BasedOn styles, setter values) find
    /// the overrides whether XAML resolves them on load or on first use.
    /// The Hush theme also restyles stock keys (Fluent brushes, the type ramp, corner radii, the accent). The Windows
    /// design drops those entries, so stock controls get their own values and the Windows accent colour; Hush Liquid
    /// keeps them and builds on them.
    /// </remarks>
    public static int UseDesignResources(ResourceDictionary resources, string design)
    {
        if (DesignSystemSetting.OverrideFolder(design) is not { } folder)
        {
            return 0;
        }

        var merged = resources.MergedDictionaries;
        var first = -1;
        for (var i = 0; i < merged.Count && first < 0; i++)
        {
            if (Overridable.Contains(SourceOf(merged[i])))
            {
                first = i;
            }
        }

        if (first < 0)
        {
            return 0;
        }

        var original = merged.ToList();
        var dropped = DesignSystemSetting.UsesStockControls(design) ? DropStockOverrides(merged[first], original.Take(first).ToList()) : 0;
        try
        {
            while (merged.Count > first + 1)
            {
                merged.RemoveAt(merged.Count - 1);
            }

            merged.Add(Load(OverrideOf(SourceOf(original[first]), folder)));
            foreach (var dictionary in original.Skip(first + 1))
            {
                var source = SourceOf(dictionary);
                merged.Add(source.Length > 0 ? Load(source) : dictionary);
                if (Overridable.Contains(source))
                {
                    merged.Add(Load(OverrideOf(source, folder)));
                }
            }
        }
        catch
        {
            // Back to the dictionaries App.xaml loaded, so the app still starts in the Hush design. Entries dropped from
            // the Hush theme stay dropped (stock controls keep their stock look); everything else is Hush.
            merged.Clear();
            original.ForEach(merged.Add);
            throw;
        }

        return dropped;
    }

    /// <summary>
    /// Restarts the app (a design change needs a fresh start): starts a new copy that waits for this one to exit, then
    /// quits through the normal shutdown, which saves the queue and stops the features. Only returns when it failed.
    /// </summary>
    public static AppRestartFailureReason Restart()
    {
        if (Environment.ProcessPath is not { } executable || App.MainWindow is not { } window)
        {
            return AppRestartFailureReason.Other;
        }

        try
        {
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
            start.ArgumentList.Add(RestartArgument);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            using var replacement = Process.Start(start);
            if (replacement is null)
            {
                return AppRestartFailureReason.Other;
            }

            // The user just clicked in this window, so the new copy may take the foreground when its window opens.
            AllowSetForegroundWindow((uint)replacement.Id);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return AppRestartFailureReason.Other;
        }

        // Give up the single-instance key now: the new copy must never hand its launch to this one while it shuts down.
        AppInstance.GetCurrent().UnregisterKey();
        window.Modes.Quit();
        Environment.Exit(0);
        return AppRestartFailureReason.Other;
    }

    /// <summary>
    /// In a copy started by <see cref="Restart"/>: waits (up to 15 s) for the previous copy to finish its shutdown, which
    /// saves the queue this copy restores, so the two never run at once. Call before the single-instance check.
    /// </summary>
    public static void WaitForPreviousInstance(IReadOnlyList<string> arguments)
    {
        var index = -1;
        for (var i = 0; i < arguments.Count - 1 && index < 0; i++)
        {
            if (string.Equals(arguments[i], RestartArgument, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
            }
        }

        if (index < 0 || !int.TryParse(arguments[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var processId))
        {
            return;
        }

        try
        {
            using var previous = Process.GetProcessById(processId);
            using var current = Process.GetCurrentProcess();

            // A process started after this one only reuses the id; the copy that restarted us is older.
            if (previous.StartTime <= current.StartTime)
            {
                previous.WaitForExit(RestartWait);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Already gone (or not ours to inspect).
        }
    }

    private static int DropStockOverrides(ResourceDictionary theme, IReadOnlyList<ResourceDictionary> stock)
    {
        var dropped = 0;
        var dictionaries = theme.ThemeDictionaries.Values.OfType<ResourceDictionary>().Prepend(theme);
        foreach (var dictionary in dictionaries)
        {
            foreach (var key in dictionary.Keys.ToList())
            {
                if ((key is string name && SystemAccentKeys.Contains(name)) || stock.Any(s => Defines(s, key)))
                {
                    dictionary.Remove(key);
                    dropped++;
                }
            }
        }

        return dropped;
    }

    private static bool Defines(ResourceDictionary dictionary, object key) =>
        dictionary.ContainsKey(key)
        || dictionary.ThemeDictionaries.Values.OfType<ResourceDictionary>().Any(theme => theme.ContainsKey(key))
        || dictionary.MergedDictionaries.Any(merged => Defines(merged, key));

    private static ResourceDictionary Load(string source) => new() { Source = new Uri(source) };

    private static string OverrideOf(string source, string folder) =>
        DesignSystemSetting.OverrideSource(source, folder) ?? throw new InvalidOperationException($"No {folder} override for {source}");

    private static string SourceOf(ResourceDictionary dictionary) => dictionary.Source?.OriginalString ?? string.Empty;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}

/// <summary>Values of <see cref="Core.Abstractions.AppSettings.PlayerLayout"/>.</summary>
public static class PlayerLayouts
{
    public const string Standard = "Standard";

    public const string Minimal = "Minimal";

    public static bool IsMinimal(string? value) => string.Equals(value, Minimal, StringComparison.OrdinalIgnoreCase);
}
