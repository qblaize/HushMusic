using Microsoft.UI.Dispatching;
using Microsoft.Windows.System.Power;
using Windows.UI.ViewManagement;

namespace HushMusic.App.Helpers;

/// <summary>
/// Whether glass (<see cref="LiquidGlassBrush"/>) may blur what is behind it: Windows "Transparency effects" are on,
/// energy saver is off, and Composition effects have worked so far. Otherwise glass shows its solid fallback colour, as
/// the stock acrylic does. Starts listening the first time glass is shown (Hush Liquid only); UI thread.
/// </summary>
internal static class GlassSupport
{
    private static UISettings? s_settings;
    private static DispatcherQueue? s_dispatcher;
    private static bool s_effectsFailed;

    /// <summary>Raised on the UI thread when <see cref="IsEnabled"/> changes.</summary>
    public static event EventHandler? Changed;

    public static bool IsEnabled { get; private set; } = true;

    /// <summary>Starts following the Windows settings (once). Call on the UI thread before reading <see cref="IsEnabled"/>.</summary>
    public static void EnsureStarted()
    {
        if (s_settings is not null)
        {
            return;
        }

        s_dispatcher = DispatcherQueue.GetForCurrentThread();
        s_settings = new UISettings();
        s_settings.AdvancedEffectsEnabledChanged += (_, _) => Post();
        try
        {
            PowerManager.EnergySaverStatusChanged += (_, _) => Post();
        }
        catch (Exception)
        {
            // No energy saver notifications on this system: glass just doesn't react to it.
        }

        IsEnabled = Compute();
    }

    /// <summary>
    /// A glass effect couldn't be made: every glass surface turns solid from now on. The change is announced later, never
    /// from inside the brush that failed.
    /// </summary>
    public static void ReportEffectFailure()
    {
        if (!s_effectsFailed)
        {
            s_effectsFailed = true;
            Post();
        }
    }

    // Both notifications come on background threads.
    private static void Post() => s_dispatcher?.TryEnqueue(Refresh);

    private static void Refresh()
    {
        var enabled = Compute();
        if (enabled != IsEnabled)
        {
            IsEnabled = enabled;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    private static bool Compute()
    {
        if (s_effectsFailed)
        {
            return false;
        }

        try
        {
            return s_settings?.AdvancedEffectsEnabled != false && PowerManager.EnergySaverStatus != EnergySaverStatus.On;
        }
        catch (Exception)
        {
            return s_settings?.AdvancedEffectsEnabled != false;
        }
    }
}
