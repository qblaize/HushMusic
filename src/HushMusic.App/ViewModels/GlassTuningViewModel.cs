using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HushMusic.App.Helpers;
using HushMusic.App.Services;
using HushMusic.App.Services.Shell;
using HushMusic.Core.Abstractions;

namespace HushMusic.App.ViewModels;

/// <summary>
/// Settings → Appearance → Customize the glass (Hush Liquid): a slider per optical setting of the refracting glass, for
/// the theme on screen. Changes apply live (<see cref="LiquidGlassTuning"/>) and are saved a moment after the last one.
/// UI thread only; <see cref="Attach"/> while the Settings page is shown.
/// </summary>
public sealed partial class GlassTuningViewModel : ObservableObject
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(600);

    private readonly ISettingsService _settings;
    private readonly IThemeService _theme;
    private readonly IUiDispatcher _dispatcher;
    private Dictionary<string, double> _values = [];
    private CancellationTokenSource? _pendingSave;
    private bool _light;
    private bool _loading;

    public GlassTuningViewModel(ISettingsService settings, IThemeService theme, IUiDispatcher dispatcher)
    {
        _settings = settings;
        _theme = theme;
        _dispatcher = dispatcher;
        Load();
    }

    public ObservableCollection<GlassParameterItem> Items { get; } = [];

    /// <summary>The sliders are shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    public partial bool IsOpen { get; set; }

    public string ToggleText => IsOpen ? "Done" : "Customize";

    [ObservableProperty]
    public partial string Heading { get; private set; } = string.Empty;

    public void Attach() => _theme.ThemeChanged += OnThemeChanged;

    public void Detach() => _theme.ThemeChanged -= OnThemeChanged;

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    /// <summary>Back to the design's values for the theme on screen.</summary>
    [RelayCommand]
    private void Reset()
    {
        _values = [];
        LiquidGlassTuning.SetTheme(_light, _values);
        SaveSoon();
        Load();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => _dispatcher.Run(Load);

    private void Load()
    {
        _loading = true;
        _light = _theme.ActualTheme == ElementTheme.Light;
        var saved = _light ? _settings.Current.LiquidGlassLight : _settings.Current.LiquidGlassDark;
        _values = new Dictionary<string, double>(saved ?? [], StringComparer.Ordinal);
        Heading = _light
            ? "These are for the light theme. Switch to dark to tune that one."
            : "These are for the dark theme. Switch to light to tune that one.";
        Items.Clear();
        string? group = null;
        foreach (var parameter in LiquidGlassTuning.Parameters)
        {
            var value = _values.TryGetValue(parameter.Key, out var tuned) ? tuned : LiquidGlassTuning.DesignedValue(parameter.Key, _light);
            if (double.IsNaN(value))
            {
                continue;
            }

            Items.Add(new GlassParameterItem(parameter, value, parameter.Group != group, OnItemChanged));
            group = parameter.Group;
        }

        _loading = false;
    }

    private void OnItemChanged(GlassParameterItem item)
    {
        if (_loading)
        {
            return;
        }

        _values[item.Key] = item.Value;
        LiquidGlassTuning.SetTheme(_light, new Dictionary<string, double>(_values, StringComparer.Ordinal));
        SaveSoon();
    }

    // A slider drag changes values many times a second: the settings file is written once it settles.
    private void SaveSoon()
    {
        _pendingSave?.Cancel();
        var cts = _pendingSave = new CancellationTokenSource();
        var light = _light;
        var values = new Dictionary<string, double>(_values, StringComparer.Ordinal);
        _ = SaveAfterDelayAsync(light, values, cts.Token);
    }

    private async Task SaveAfterDelayAsync(bool light, Dictionary<string, double> values, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SaveDelay, cancellationToken);
            await _settings.UpdateAsync(s =>
            {
                if (light)
                {
                    s.LiquidGlassLight = values;
                }
                else
                {
                    s.LiquidGlassDark = values;
                }
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
            // The next change saves again.
        }
    }
}

/// <summary>One slider of <see cref="GlassTuningViewModel"/>.</summary>
public sealed partial class GlassParameterItem : ObservableObject
{
    private readonly GlassParameter _parameter;
    private readonly Action<GlassParameterItem> _changed;

    public GlassParameterItem(GlassParameter parameter, double value, bool startsGroup, Action<GlassParameterItem> changed)
    {
        _parameter = parameter;
        _changed = changed;
        StartsGroup = startsGroup;
        Value = Math.Clamp(value, parameter.Minimum, parameter.Maximum);
    }

    public string Key => _parameter.Key;

    public string Label => _parameter.Label;

    public string Group => _parameter.Group;

    /// <summary>The first slider of its group: its heading shows above it.</summary>
    public bool StartsGroup { get; }

    public double Minimum => _parameter.Minimum;

    public double Maximum => _parameter.Maximum;

    public double Step => _parameter.Step;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueText))]
    public partial double Value { get; set; }

    public string ValueText => Key == "SurfaceProfile"
        ? LiquidGlassTuning.SurfaceProfiles[Math.Clamp((int)Math.Round(Value), 0, LiquidGlassTuning.SurfaceProfiles.Count - 1)]
        : Value.ToString(Step >= 1 ? "0" : Step >= 0.1 ? "0.0" : "0.00", CultureInfo.CurrentCulture);

    partial void OnValueChanged(double value) => _changed(this);
}
