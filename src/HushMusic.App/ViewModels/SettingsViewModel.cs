using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Serilog.Core;
using Serilog.Events;
using Windows.UI;
using HushMusic.App.Controls.Settings;
using HushMusic.App.Services.Hotkeys;
using HushMusic.App.Services.Shell;
using HushMusic.App.Services.Updates;
using HushMusic.App.Services.Windowing.TaskbarWidget;
using HushMusic.App.ViewModels.NowPlaying;
using HushMusic.App.ViewModels.Shell;
using HushMusic.Core.Abstractions;
using HushMusic.Core.Lyrics;
using HushMusic.Core.Services;
using HushMusic.Playback;
using HushMusic.Playback.Pulse;

namespace HushMusic.App.ViewModels;

public sealed partial class SettingsViewModel : ViewModelBase, INavigationAware
{
    private static readonly Uri LastFmApiAccountPage = new("https://www.last.fm/api/account/create");

    private readonly ISettingsService _settings;
    private readonly IAppPaths _paths;
    private readonly IStreamResolver _streamResolver;
    private readonly LoggingLevelSwitch _levelSwitch;
    private readonly IThemeService _theme;
    private readonly ILastFmService _lastFm;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUpdateService _appUpdates;
    private readonly IGlobalHotkeyService _hotkeys;
    private readonly IMusicPulse _pulse;
    private readonly ILyricsService _lyrics;
    private readonly ILogger<SettingsViewModel> _logger;
    private CancellationTokenSource? _updateCts;
    private CancellationTokenSource? _lastFmCts;
    private Uri? _lastFmApprovalPage;
    private bool _loading;
    private bool _subscribed;

    // The output list, watched while the page is open.
    private AudioOutputWatcher? _audioOutputs;
    private CancellationTokenSource? _audioOutputCts;
    private string? _audioOutput; // the chosen output; null = the system default
    private int _audioOutputRefresh;

    public SettingsViewModel(
        ISettingsService settings,
        IAppPaths paths,
        IStreamResolver streamResolver,
        AccountViewModel account,
        LoggingLevelSwitch levelSwitch,
        IThemeService theme,
        ILastFmService lastFm,
        IUiDispatcher dispatcher,
        IUpdateService appUpdates,
        IGlobalHotkeyService hotkeys,
        IMusicPulse pulse,
        ILyricsService lyrics,
        SmartSkipSettingsViewModel smartSkip,
        BlockedArtistsSettingsViewModel blockedArtists,
        GlassTuningViewModel glassTuning,
        INotificationService notifications,
        ILogger<SettingsViewModel> logger)
        : base(notifications)
    {
        _settings = settings;
        _paths = paths;
        _streamResolver = streamResolver;
        _levelSwitch = levelSwitch;
        _theme = theme;
        _lastFm = lastFm;
        _dispatcher = dispatcher;
        _appUpdates = appUpdates;
        _hotkeys = hotkeys;
        _pulse = pulse;
        _lyrics = lyrics;
        _logger = logger;
        Account = account;
        SmartSkip = smartSkip;
        GlassTuning = glassTuning;
        BlockedArtists = blockedArtists;
        AccentSwatches = BuildAccentSwatches();
        Hotkeys = [.. GlobalHotkeyMap.Actions.Select(a => new HotkeySettingViewModel(a, OnHotkeyEdited, hotkeys.Pause))];
    }

    public AccountViewModel Account { get; }

    /// <summary>Playback: smart skip and the songs it leaves out.</summary>
    public SmartSkipSettingsViewModel SmartSkip { get; }

    /// <summary>Settings → Appearance → Customize the glass (Hush Liquid).</summary>
    public GlassTuningViewModel GlassTuning { get; }

    /// <summary>Playback: the artists whose songs radio, autoplay and the weekly mix leave out.</summary>
    public BlockedArtistsSettingsViewModel BlockedArtists { get; }

    public IReadOnlyList<string> LogLevels { get; } = ["Verbose", "Debug", "Information", "Warning", "Error"];

    public IReadOnlyList<SettingsChoice> ThemeOptions { get; } =
    [
        new("Light", "Light"),
        new("Dark", "Dark"),
        new("System", "Auto"),
    ];

    /// <summary>Hush, Windows, Hush Liquid (Settings → Appearance → Design).</summary>
    public IReadOnlyList<SettingsChoice> DesignSystemOptions { get; } =
        [.. DesignSystemSetting.All.Select(design => new SettingsChoice(design, DesignSystemSetting.Label(design)))];

    public IReadOnlyList<SettingsChoice> PlayerLayoutOptions { get; } =
    [
        new(PlayerLayouts.Standard, "Standard"),
        new(PlayerLayouts.Minimal, "Minimal"),
    ];

    public IReadOnlyList<SettingsChoice> NowPlayingArtStyleOptions { get; } =
    [
        new(CoverFlowViewModel.SingleStyle, "Single"),
        new(CoverFlowViewModel.CoverFlowStyle, "Cover Flow"),
    ];

    public string LogFolder => _paths.Logs;

    public string AppVersion => $"Version {_appUpdates.CurrentVersion}";

    // ===== Appearance =====

    [ObservableProperty]
    public partial string Theme { get; set; } = "Dark";

    [ObservableProperty]
    public partial string AccentStyle { get; set; } = AccentPresets.Artwork;

    [ObservableProperty]
    public partial string NowPlayingArtStyle { get; set; } = CoverFlowViewModel.CoverFlowStyle;

    [ObservableProperty]
    public partial bool AnimateNowPlayingBackground { get; set; } = true;

    [ObservableProperty]
    public partial bool PulseToMusic { get; set; }

    /// <summary>"Pulse to the music" works in the Standard layout, where Windows lets the app capture its own audio.</summary>
    public bool IsPulseAvailable => IsArtStyleAvailable && _pulse.Availability == MusicPulseAvailability.Available;

    public string PulseDescription => _pulse.Availability switch
    {
        MusicPulseAvailability.NeedsNewerWindows => "Needs Windows 11: earlier versions can't capture one app's sound.",
        MusicPulseAvailability.Failed => "Not available: Windows didn't let Hush listen to its own sound.",
        _ => "The background and cover glow move with the beat. Uses more power.",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDesignRestartPending), nameof(DesignSystemIndex))]
    public partial string DesignSystem { get; set; } = DesignSystems.Hush;

    /// <summary>Index of <see cref="DesignSystem"/> in <see cref="DesignSystemOptions"/> (the Design drop-down's SelectedIndex).</summary>
    public int DesignSystemIndex
    {
        get
        {
            for (var i = 0; i < DesignSystemOptions.Count; i++)
            {
                if (DesignSystemOptions[i].Value == DesignSystem)
                {
                    return i;
                }
            }

            return -1;
        }

        set
        {
            if (value >= 0 && value < DesignSystemOptions.Count)
            {
                DesignSystem = DesignSystemOptions[value].Value;
            }
        }
    }

    /// <summary>The chosen design differs from the one the app started with.</summary>
    public bool IsDesignRestartPending => DesignSystem != DesignSystems.Active;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsArtStyleAvailable), nameof(ArtStyleDescription), nameof(IsPulseAvailable))]
    public partial string PlayerLayout { get; set; } = PlayerLayouts.Standard;

    /// <summary>The Minimal layout always shows the single cover.</summary>
    public bool IsArtStyleAvailable => !PlayerLayouts.IsMinimal(PlayerLayout);

    public string ArtStyleDescription => IsArtStyleAvailable
        ? "Show just the current cover, or the songs before and after it as a Cover Flow."
        : "The Minimal player layout always shows just the current cover.";

    /// <summary>"Album art" first, then the Windows accent and the presets, coloured for the theme on screen.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AccentSwatch> AccentSwatches { get; set; } = [];

    // ===== Playback / window =====

    /// <summary>"System default", then each connected audio output by name (and a chosen one that isn't connected).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SettingsChoice> AudioOutputOptions { get; set; } = [];

    /// <summary>Index into <see cref="AudioOutputOptions"/> (a ComboBox's SelectedIndex).</summary>
    [ObservableProperty]
    public partial int AudioOutputIndex { get; set; } = -1;

    /// <summary>Shown under the output row while the chosen output isn't connected.</summary>
    [ObservableProperty]
    public partial string? AudioOutputProblem { get; set; }

    [ObservableProperty]
    public partial bool ReportPlaybackHistory { get; set; }

    [ObservableProperty]
    public partial bool UseAccountForStreams { get; set; }

    [ObservableProperty]
    public partial bool NormalizeVolume { get; set; }

    /// <summary>0 = off; the slider shows whole seconds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CrossfadeLabel))]
    public partial double CrossfadeSeconds { get; set; }

    /// <summary>Hush Liquid's glass, 0 (clear) to 100 (frosted); applied live.</summary>
    [ObservableProperty]
    public partial double GlassFrostPercent { get; set; }

    /// <summary>The app runs Hush Liquid: its glass setting shows.</summary>
    public bool IsLiquidDesign => HushMusic.App.Services.Shell.DesignSystems.IsLiquidActive;

    public string CrossfadeLabel => CrossfadeSeconds < 0.5 ? "Off" : $"{CrossfadeSeconds:0} s";

    [ObservableProperty]
    public partial bool AutoplayWhenQueueEnds { get; set; }

    [ObservableProperty]
    public partial bool ShowTrackNotifications { get; set; }

    [ObservableProperty]
    public partial bool NewReleaseAlerts { get; set; }

    [ObservableProperty]
    public partial bool ShowOnDiscord { get; set; }

    [ObservableProperty]
    public partial bool ResumeLastSession { get; set; }

    [ObservableProperty]
    public partial bool CloseToTray { get; set; }

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    public partial bool ShowTaskbarWidget { get; set; }

    /// <summary>"Main display", "All displays", then each connected display (and a chosen one that isn't connected).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SettingsChoice> TaskbarDisplayOptions { get; set; } = [];

    /// <summary>Index into <see cref="TaskbarDisplayOptions"/> (a ComboBox's SelectedIndex).</summary>
    [ObservableProperty]
    public partial int TaskbarDisplayIndex { get; set; }

    // ===== Lyrics =====

    /// <summary>The lyrics sources in the user's order (a song shows the first enabled one that has its lyrics).</summary>
    public ObservableCollection<LyricsSourceItem> LyricsSources { get; } = [];

    [ObservableProperty]
    public partial bool EstimateWordTiming { get; set; } = true;

    // ===== Global shortcuts =====

    [ObservableProperty]
    public partial bool GlobalHotkeysEnabled { get; set; }

    /// <summary>One row per action, in a fixed order.</summary>
    public IReadOnlyList<HotkeySettingViewModel> Hotkeys { get; }

    // ===== Content / stream resolver / diagnostics =====

    [ObservableProperty]
    public partial bool CheckYtDlpUpdatesOnStartup { get; set; }

    [ObservableProperty]
    public partial string? YtDlpPath { get; set; }

    [ObservableProperty]
    public partial string YtDlpJsRuntime { get; set; } = "auto";

    [ObservableProperty]
    public partial string ContentLocation { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LogLevel { get; set; } = "Information";

    [ObservableProperty]
    public partial string YtDlpVersion { get; set; } = "Checking…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheckForUpdate))]
    public partial bool IsCheckingForUpdate { get; set; }

    [ObservableProperty]
    public partial bool IsUpdateResultOpen { get; set; }

    [ObservableProperty]
    public partial string UpdateResultTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UpdateResultMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateResultNotificationSeverity), nameof(UpdateResultGlyph))]
    public partial InfoBarSeverity UpdateResultSeverity { get; set; }

    /// <summary>Colour of the inline update result (the shell maps it to a brush).</summary>
    public NotificationSeverity UpdateResultNotificationSeverity => UpdateResultSeverity switch
    {
        InfoBarSeverity.Error => NotificationSeverity.Error,
        InfoBarSeverity.Warning => NotificationSeverity.Warning,
        InfoBarSeverity.Success => NotificationSeverity.Success,
        _ => NotificationSeverity.Informational,
    };

    public string UpdateResultGlyph => UpdateResultSeverity switch
    {
        InfoBarSeverity.Error => "",
        InfoBarSeverity.Warning => "",
        InfoBarSeverity.Success => "",
        _ => "",
    };

    public bool CanCheckForUpdate => !IsCheckingForUpdate;

    // ===== About: app updates =====

    [ObservableProperty]
    public partial string AppUpdateStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAppUpdateBusy { get; set; }

    [ObservableProperty]
    public partial bool IsAppUpdateReady { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadAppUpdateCommand))]
    public partial bool IsAppUpdateAvailable { get; set; }

    /// <summary>"Check for updates" is shown in installed builds that have an update source, until an update is ready.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForAppUpdateCommand))]
    public partial bool ShowCheckForAppUpdate { get; set; }

    // ===== Last.fm =====

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsLastFmDisconnected),
        nameof(IsLastFmAwaitingApproval),
        nameof(IsLastFmConnected),
        nameof(LastFmStatusTitle),
        nameof(LastFmStatusDetail))]
    public partial LastFmState LastFmState { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastFmStatusTitle))]
    public partial string? LastFmUserName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastFmStatusDetail))]
    public partial int LastFmPendingScrobbles { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectLastFmCommand))]
    public partial string LastFmApiKey { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectLastFmCommand))]
    public partial string LastFmSharedSecret { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool LastFmScrobbling { get; set; }

    /// <summary>A short inline note under the Last.fm status, e.g. "not approved yet".</summary>
    [ObservableProperty]
    public partial string? LastFmHint { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(
        nameof(ConnectLastFmCommand),
        nameof(CompleteLastFmConnectCommand),
        nameof(CancelLastFmConnectCommand),
        nameof(DisconnectLastFmCommand))]
    public partial bool IsLastFmWorking { get; set; }

    public bool IsLastFmDisconnected => LastFmState == LastFmState.Disconnected;

    public bool IsLastFmAwaitingApproval => LastFmState == LastFmState.AwaitingApproval;

    public bool IsLastFmConnected => LastFmState == LastFmState.Connected;

    public string LastFmStatusTitle => LastFmState switch
    {
        LastFmState.Connected => $"Connected as {LastFmUserName}",
        LastFmState.AwaitingApproval => "Waiting for you to approve in the browser…",
        _ => "Not connected",
    };

    public string LastFmStatusDetail => LastFmState switch
    {
        LastFmState.Connected when LastFmPendingScrobbles == 1 => "1 scrobble is waiting to be sent.",
        LastFmState.Connected when LastFmPendingScrobbles > 1 => $"{LastFmPendingScrobbles:N0} scrobbles are waiting to be sent.",
        LastFmState.Connected => "Songs you listen to are added to your Last.fm profile.",
        LastFmState.AwaitingApproval => "Select \"Yes, allow access\" on last.fm, then come back here.",
        _ => "Add the songs you play here to your Last.fm profile.",
    };

    public async Task OnNavigatedToAsync(object? parameter)
    {
        _loading = true;
        var current = _settings.Current;
        Theme = current.Theme;
        AccentStyle = AccentPresets.Normalize(current.AccentStyle);
        NowPlayingArtStyle = CoverFlowViewModel.IsCoverFlow(current.NowPlayingArtStyle) ? CoverFlowViewModel.CoverFlowStyle : CoverFlowViewModel.SingleStyle;
        AnimateNowPlayingBackground = current.AnimateNowPlayingBackground;
        PulseToMusic = current.PulseToMusic;
        DesignSystem = DesignSystems.Normalize(current.DesignSystem);
        PlayerLayout = PlayerLayouts.IsMinimal(current.PlayerLayout) ? PlayerLayouts.Minimal : PlayerLayouts.Standard;
        ReportPlaybackHistory = current.ReportPlaybackHistory;
        UseAccountForStreams = current.UseAccountForStreams;
        NormalizeVolume = current.NormalizeVolume;
        CrossfadeSeconds = Math.Clamp(Math.Round(current.CrossfadeSeconds), 0, 12);
        GlassFrostPercent = Math.Round(Math.Clamp(current.LiquidGlassFrost, 0, 1) * 100);
        _audioOutput = AudioOutputChoice.Normalize(current.AudioOutputDeviceId);
        ShowAudioOutputs(null);
        AutoplayWhenQueueEnds = current.AutoplayWhenQueueEnds;
        ShowTrackNotifications = current.ShowTrackNotifications;
        NewReleaseAlerts = current.NewReleaseAlerts;
        ShowOnDiscord = current.ShowOnDiscord;
        ResumeLastSession = current.ResumeLastSession;
        CloseToTray = current.CloseToTray;
        StartWithWindows = current.StartWithWindows;
        ShowTaskbarWidget = current.ShowTaskbarWidget;
        RefreshTaskbarDisplays();
        EstimateWordTiming = current.EstimateWordTiming;
        RefreshLyricsSources();
        GlobalHotkeysEnabled = current.GlobalHotkeysEnabled;
        LastFmScrobbling = current.LastFmScrobbling;
        CheckYtDlpUpdatesOnStartup = current.CheckYtDlpUpdatesOnStartup;
        YtDlpPath = current.YtDlpPath;
        YtDlpJsRuntime = current.YtDlpJsRuntime;
        ContentLocation = current.ContentLocation;
        LogLevel = current.LogLevel;
        _loading = false;

        if (!_subscribed)
        {
            _subscribed = true;
            _theme.ThemeChanged += OnAppThemeChanged;
            GlassTuning.Attach();
            SystemAccent.Changed += OnSystemAccentChanged;
            _lastFm.StateChanged += OnLastFmStateChanged;
            _settings.Changed += OnSettingsChanged;
            _appUpdates.StateChanged += OnAppUpdateStateChanged;
            _hotkeys.StatusChanged += OnHotkeyStatusChanged;
            _lyrics.SourceOrderChanged += OnLyricsSourceOrderChanged;
        }

        AccentSwatches = BuildAccentSwatches();
        RefreshHotkeys();
        RefreshLastFm();
        RefreshAppUpdate();
        StartAudioOutputs();

        await RunAsync(
            async ct => YtDlpVersion = await _streamResolver.GetBackendVersionAsync(ct) ?? "Not installed",
            "Could not read the yt-dlp version");
    }

    public void OnNavigatedFrom()
    {
        if (_subscribed)
        {
            _subscribed = false;
            _theme.ThemeChanged -= OnAppThemeChanged;
            GlassTuning.Detach();
            SystemAccent.Changed -= OnSystemAccentChanged;
            _lastFm.StateChanged -= OnLastFmStateChanged;
            _settings.Changed -= OnSettingsChanged;
            _appUpdates.StateChanged -= OnAppUpdateStateChanged;
            _hotkeys.StatusChanged -= OnHotkeyStatusChanged;
            _lyrics.SourceOrderChanged -= OnLyricsSourceOrderChanged;
        }

        foreach (var hotkey in Hotkeys)
        {
            hotkey.EndCapture();
        }

        StopAudioOutputs();
        CancelPendingWork();
        _updateCts?.Cancel();
        _lastFmCts?.Cancel();
    }

    [RelayCommand]
    private void DismissUpdateResult() => IsUpdateResultOpen = false;

    [RelayCommand]
    private async Task OpenLogFolderAsync() =>
        await Windows.System.Launcher.LaunchFolderPathAsync(_paths.Logs);

    [RelayCommand]
    private async Task CheckForYtDlpUpdateAsync()
    {
        if (IsCheckingForUpdate)
        {
            return;
        }

        _updateCts?.Cancel();
        var cts = new CancellationTokenSource();
        _updateCts = cts;
        IsCheckingForUpdate = true;
        IsUpdateResultOpen = false;
        try
        {
            var updated = await _streamResolver.UpdateBackendAsync(cts.Token);
            var version = await _streamResolver.GetBackendVersionAsync(cts.Token);
            YtDlpVersion = version ?? "Not installed";
            ShowUpdateResult(
                InfoBarSeverity.Success,
                updated ? "yt-dlp updated" : "yt-dlp is up to date",
                version is null ? string.Empty : $"Version {version}");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowUpdateResult(InfoBarSeverity.Error, "yt-dlp update failed", ex.Message);
            Notifications.ShowError("yt-dlp update failed", ex);
        }
        finally
        {
            if (ReferenceEquals(_updateCts, cts))
            {
                IsCheckingForUpdate = false;
            }
        }
    }

    // Not tied to this page's lifetime: leaving Settings doesn't stop a download.
    [RelayCommand(CanExecute = nameof(CanCheckForAppUpdate))]
    private async Task CheckForAppUpdateAsync()
    {
        try
        {
            if (await _appUpdates.CheckAsync() == UpdateState.Failed)
            {
                Notifications.Show(new AppNotification(NotificationSeverity.Error, "Couldn't update Hush", _appUpdates.ErrorMessage ?? string.Empty));
            }
        }
        catch (OperationCanceledException)
        {
            // The app is shutting down.
        }
    }

    // Like the check: leaving Settings doesn't stop the download.
    [RelayCommand(CanExecute = nameof(IsAppUpdateAvailable))]
    private async Task DownloadAppUpdateAsync()
    {
        try
        {
            if (await _appUpdates.DownloadAsync() == UpdateState.Failed)
            {
                Notifications.Show(new AppNotification(NotificationSeverity.Error, "Couldn't download the update", _appUpdates.ErrorMessage ?? string.Empty));
            }
        }
        catch (OperationCanceledException)
        {
            // The app is shutting down.
        }
    }

    [RelayCommand]
    private void RestartToUpdate() => _appUpdates.RestartToUpdate();

    // Missing actions use the defaults, so an empty map is "all defaults".
    [RelayCommand]
    private void ResetHotkeys() => Save(s => s.GlobalHotkeys = []);

    /// <summary>Moves a lyrics source up (-1) or down (+1) in the order (its context menu).</summary>
    public void MoveLyricsSource(LyricsSourceItem item, int delta)
    {
        var from = LyricsSources.IndexOf(item);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= LyricsSources.Count)
        {
            return;
        }

        LyricsSources.Move(from, to);
        CommitLyricsSourceOrder();
    }

    /// <summary>The list was reordered (dragged, or moved from a menu) or a switch changed: saves it.</summary>
    public void CommitLyricsSourceOrder()
    {
        UpdateLyricsSourcePositions();
        var order = CurrentLyricsSourceOrder();
        if (!_loading && !SameOrder(order, _lyrics.GetSourceOrder()))
        {
            _ = SaveLyricsSourcesAsync(order);
        }
    }

    // Back to the default order; the switches stay as they are.
    [RelayCommand]
    private void ResetLyricsSourceOrder()
    {
        var defaults = _lyrics.Sources.Select((s, i) => (s.Key, i)).ToDictionary(p => p.Key, p => p.i, StringComparer.Ordinal);
        var sorted = LyricsSources.OrderBy(item => defaults.GetValueOrDefault(item.Key, int.MaxValue)).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            var from = LyricsSources.IndexOf(sorted[i]);
            if (from != i)
            {
                LyricsSources.Move(from, i);
            }
        }

        CommitLyricsSourceOrder();
    }

    [RelayCommand]
    private async Task OpenLastFmApiAccountPageAsync() => await LaunchAsync(LastFmApiAccountPage);

    [RelayCommand(CanExecute = nameof(CanConnectLastFm))]
    private async Task ConnectLastFmAsync() => await RunLastFmAsync("Couldn't connect to Last.fm", async ct =>
    {
        var page = await _lastFm.BeginConnectAsync(LastFmApiKey, LastFmSharedSecret, ct);
        _lastFmApprovalPage = page;
        LastFmApiKey = string.Empty;
        LastFmSharedSecret = string.Empty;
        await LaunchAsync(page);
    });

    [RelayCommand(CanExecute = nameof(CanUseLastFm))]
    private async Task CompleteLastFmConnectAsync() => await RunLastFmAsync("Couldn't connect to Last.fm", async ct =>
    {
        if (!await _lastFm.CompleteConnectAsync(ct))
        {
            LastFmHint = "Last.fm hasn't received your approval yet. Allow access in the browser, then try again.";
        }
    });

    [RelayCommand]
    private async Task ReopenLastFmApprovalPageAsync()
    {
        if (_lastFmApprovalPage is { } page)
        {
            await LaunchAsync(page);
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseLastFm))]
    private async Task CancelLastFmConnectAsync() =>
        await RunLastFmAsync("Couldn't cancel the Last.fm connection", ct => _lastFm.DisconnectAsync(ct));

    [RelayCommand(CanExecute = nameof(CanUseLastFm))]
    private async Task DisconnectLastFmAsync() =>
        await RunLastFmAsync("Couldn't disconnect Last.fm", ct => _lastFm.DisconnectAsync(ct));

    private bool CanCheckForAppUpdate() => ShowCheckForAppUpdate && !IsAppUpdateBusy;

    private bool CanUseLastFm() => !IsLastFmWorking;

    private bool CanConnectLastFm() =>
        !IsLastFmWorking && !string.IsNullOrWhiteSpace(LastFmApiKey) && !string.IsNullOrWhiteSpace(LastFmSharedSecret);

    partial void OnThemeChanged(string value)
    {
        if (ThemeOptions.Any(o => o.Value == value))
        {
            Save(s => s.Theme = value);
        }
    }

    partial void OnAccentStyleChanged(string value) => Save(s => s.AccentStyle = value);

    partial void OnDesignSystemChanged(string value)
    {
        if (!DesignSystemOptions.Any(o => o.Value == value))
        {
            return;
        }

        Save(s => s.DesignSystem = value);
        if (_loading)
        {
            return;
        }

        // The automatic accent that fits each design: the Windows colour for Windows, the album art for Hush.
        // An explicitly chosen preset stays as it is.
        if (DesignSystems.IsWindows(value) && AccentStyle == AccentPresets.Artwork)
        {
            AccentStyle = AccentPresets.System;
        }
        else if (!DesignSystems.IsWindows(value) && AccentStyle == AccentPresets.System)
        {
            AccentStyle = AccentPresets.Artwork;
        }
    }

    partial void OnPlayerLayoutChanged(string value)
    {
        if (PlayerLayoutOptions.Any(o => o.Value == value))
        {
            Save(s => s.PlayerLayout = value);
        }
    }

    [RelayCommand]
    private void RestartForDesign()
    {
        var reason = DesignSystems.Restart();
        Notifications.ShowInfo("Couldn't restart Hush", $"Close and reopen Hush to apply the new design ({reason}).");
    }

    partial void OnNowPlayingArtStyleChanged(string value)
    {
        if (NowPlayingArtStyleOptions.Any(o => o.Value == value))
        {
            Save(s => s.NowPlayingArtStyle = value);
        }
    }

    partial void OnAnimateNowPlayingBackgroundChanged(bool value) => Save(s => s.AnimateNowPlayingBackground = value);

    partial void OnPulseToMusicChanged(bool value) => Save(s => s.PulseToMusic = value);

    partial void OnReportPlaybackHistoryChanged(bool value) => Save(s => s.ReportPlaybackHistory = value);

    partial void OnUseAccountForStreamsChanged(bool value) => Save(s => s.UseAccountForStreams = value);

    partial void OnNormalizeVolumeChanged(bool value) => Save(s => s.NormalizeVolume = value);

    partial void OnCrossfadeSecondsChanged(double value) => Save(s => s.CrossfadeSeconds = Math.Clamp(Math.Round(value), 0, 12));

    partial void OnGlassFrostPercentChanged(double value)
    {
        var frost = Math.Clamp(value, 0, 100) / 100;
        HushMusic.App.Helpers.LiquidGlassTuning.SetFrost(frost);
        Save(s => s.LiquidGlassFrost = frost);
    }

    partial void OnAudioOutputIndexChanged(int value)
    {
        if (_loading || value < 0 || value >= AudioOutputOptions.Count)
        {
            return;
        }

        var choice = AudioOutputChoice.Normalize(AudioOutputOptions[value].Value);
        if (AudioOutputChoice.SameDevice(choice, _audioOutput))
        {
            return;
        }

        _audioOutput = choice;
        Save(s => s.AudioOutputDeviceId = choice);

        // A chosen output that isn't connected leaves the list once something else is chosen. Not while the ComboBox
        // is still handling the selection.
        if (_audioOutputs is { IsEnumerated: true } outputs)
        {
            _ = RefreshAudioOutputsAsync(outputs, yieldFirst: true);
        }
    }

    partial void OnAutoplayWhenQueueEndsChanged(bool value) => Save(s => s.AutoplayWhenQueueEnds = value);

    partial void OnShowTrackNotificationsChanged(bool value) => Save(s => s.ShowTrackNotifications = value);

    partial void OnNewReleaseAlertsChanged(bool value) => Save(s => s.NewReleaseAlerts = value);

    partial void OnShowOnDiscordChanged(bool value) => Save(s => s.ShowOnDiscord = value);

    partial void OnResumeLastSessionChanged(bool value) => Save(s => s.ResumeLastSession = value);

    partial void OnCloseToTrayChanged(bool value) => Save(s => s.CloseToTray = value);

    partial void OnStartWithWindowsChanged(bool value) => Save(s => s.StartWithWindows = value);

    partial void OnShowTaskbarWidgetChanged(bool value) => Save(s => s.ShowTaskbarWidget = value);

    partial void OnTaskbarDisplayIndexChanged(int value)
    {
        if (value >= 0 && value < TaskbarDisplayOptions.Count)
        {
            var choice = TaskbarDisplayOptions[value].Value;
            Save(s => s.TaskbarWidgetDisplays = choice);
        }
    }

    partial void OnGlobalHotkeysEnabledChanged(bool value) => Save(s => s.GlobalHotkeysEnabled = value);

    partial void OnEstimateWordTimingChanged(bool value) => Save(s => s.EstimateWordTiming = value);

    partial void OnLastFmScrobblingChanged(bool value) => Save(s => s.LastFmScrobbling = value);

    partial void OnCheckYtDlpUpdatesOnStartupChanged(bool value) => Save(s => s.CheckYtDlpUpdatesOnStartup = value);

    partial void OnYtDlpPathChanged(string? value) => Save(s => s.YtDlpPath = string.IsNullOrWhiteSpace(value) ? null : value.Trim());

    partial void OnYtDlpJsRuntimeChanged(string value) =>
        Save(s => s.YtDlpJsRuntime = string.IsNullOrWhiteSpace(value) ? "auto" : value.Trim());

    partial void OnContentLocationChanged(string value) =>
        Save(s => s.ContentLocation = (value ?? string.Empty).Trim().ToUpperInvariant());

    partial void OnLogLevelChanged(string value)
    {
        if (Enum.TryParse<LogEventLevel>(value, out var level))
        {
            _levelSwitch.MinimumLevel = level;
        }

        Save(s => s.LogLevel = value);
    }

    private static double Hue(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var chroma = max - Math.Min(r, Math.Min(g, b));
        if (chroma <= 0)
        {
            return 0;
        }

        var hue = max == r ? ((g - b) / chroma) % 6 : max == g ? ((b - r) / chroma) + 2 : ((r - g) / chroma) + 4;
        return (hue * 60 + 360) % 360;
    }

    private IReadOnlyList<AccentSwatch> BuildAccentSwatches()
    {
        var light = _theme.ActualTheme == Microsoft.UI.Xaml.ElementTheme.Light;
        var presets = AccentPresets.All.Select(p => (Preset: p, Color: light ? p.Light : p.Dark)).ToList();

        // "Album art" shows the presets as one hue-ordered gradient: it can be any of them.
        List<AccentSwatch> swatches =
        [
            new(AccentPresets.Artwork, "Album art", "Follows the cover of what's playing", [.. presets.Select(p => p.Color).OrderBy(Hue)], IsArtwork: true),
        ];

        // Left out on the rare system that doesn't report an accent colour.
        if (SystemAccent.Read() is { } system)
        {
            swatches.Add(new(AccentPresets.System, "Windows accent color", string.Empty, [AccentPalette.ForSystem(system, light)]));
        }

        swatches.AddRange(presets.Select(p => new AccentSwatch(p.Preset.Name, p.Preset.Name, p.Preset.Description, [p.Color])));
        return swatches;
    }

    // ThemeChanged is raised on the UI thread.
    private void OnAppThemeChanged(object? sender, EventArgs e) => AccentSwatches = BuildAccentSwatches();

    // The Windows accent colour changed while the page is open. Arrives on a background thread.
    private void OnSystemAccentChanged(object? sender, EventArgs e) => _dispatcher.Run(() => AccentSwatches = BuildAccentSwatches());

    // The taskbar player can turn itself off from its menu while this page is open, and shortcut edits come back
    // through here. Arrives on a background thread.
    private void OnSettingsChanged(object? sender, EventArgs e) => _dispatcher.Run(() =>
    {
        if (ShowTaskbarWidget != _settings.Current.ShowTaskbarWidget)
        {
            _loading = true;
            ShowTaskbarWidget = _settings.Current.ShowTaskbarWidget;
            _loading = false;
        }

        RefreshHotkeys();
    });

    // Raised on the UI thread.
    private void OnHotkeyStatusChanged(object? sender, EventArgs e) => RefreshHotkeys();

    private static bool SameOrder(IReadOnlyList<LyricsSourceSetting> a, IReadOnlyList<LyricsSourceSetting> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => pair.First == pair.Second);

    // Our own saves come back through here too (then nothing changed). May arrive on a background thread.
    private void OnLyricsSourceOrderChanged(object? sender, EventArgs e) => _dispatcher.Run(RefreshLyricsSources);

    private void RefreshLyricsSources()
    {
        var order = _lyrics.GetSourceOrder();
        if (SameOrder(order, CurrentLyricsSourceOrder()))
        {
            return;
        }

        var sources = _lyrics.Sources.ToDictionary(s => s.Key, StringComparer.Ordinal);
        LyricsSources.Clear();
        foreach (var setting in order)
        {
            if (sources.TryGetValue(setting.Key, out var source))
            {
                LyricsSources.Add(new LyricsSourceItem(source, setting.Enabled, OnLyricsSourceToggled));
            }
        }

        UpdateLyricsSourcePositions();
    }

    private void OnLyricsSourceToggled(LyricsSourceItem item) => CommitLyricsSourceOrder();

    private List<LyricsSourceSetting> CurrentLyricsSourceOrder() =>
        [.. LyricsSources.Select(item => new LyricsSourceSetting(item.Key, item.IsEnabled))];

    private void UpdateLyricsSourcePositions()
    {
        for (var i = 0; i < LyricsSources.Count; i++)
        {
            LyricsSources[i].SetPosition(i, LyricsSources.Count);
        }
    }

    private async Task SaveLyricsSourcesAsync(IReadOnlyList<LyricsSourceSetting> order)
    {
        try
        {
            await _lyrics.SetSourceOrderAsync(order);
        }
        catch (Exception ex)
        {
            Notifications.ShowError("Could not save the lyrics sources", ex);
        }
    }

    private void RefreshHotkeys()
    {
        var saved = _settings.Current.GlobalHotkeys;
        var enabled = _settings.Current.GlobalHotkeysEnabled;
        var status = _hotkeys.Status;
        foreach (var hotkey in Hotkeys)
        {
            if (!hotkey.IsCapturing)
            {
                hotkey.Sync(GlobalHotkeyMap.Resolve(saved, hotkey.Action), status.GetValueOrDefault(hotkey.Action), enabled);
            }
        }
    }

    // A capture box recorded new keys (or Backspace removed them). A new map, so nothing reads one being changed.
    private void OnHotkeyEdited(HotkeySettingViewModel hotkey)
    {
        var action = hotkey.Action.ToString();
        var gesture = hotkey.Gesture;
        Save(s => s.GlobalHotkeys = new Dictionary<string, string>(s.GlobalHotkeys, StringComparer.OrdinalIgnoreCase) { [action] = gesture });
    }

    private void RefreshTaskbarDisplays()
    {
        var saved = TaskbarDisplayChoice.Normalize(_settings.Current.TaskbarWidgetDisplays);
        List<SettingsChoice> options =
        [
            new(TaskbarDisplayChoice.Primary, "Main display"),
            new(TaskbarDisplayChoice.All, "All displays"),
        ];

        try
        {
            options.AddRange(TaskbarPlayerService.Displays().Select(d => new SettingsChoice(d.DeviceName, TaskbarDisplayChoice.Label(d))));
        }
        catch (Exception ex)
        {
            // Without the list, the main and all-displays choices still work.
            Notifications.ShowError("Couldn't list the displays", ex);
        }

        if (!options.Any(o => TaskbarDisplayChoice.SameDevice(o.Value, saved)))
        {
            options.Add(new SettingsChoice(saved, TaskbarDisplayChoice.ShortName(saved) + " (not connected)"));
        }

        TaskbarDisplayOptions = options;
        TaskbarDisplayIndex = options.FindIndex(o => TaskbarDisplayChoice.SameDevice(o.Value, saved));
    }

    private void StartAudioOutputs()
    {
        StopAudioOutputs();
        var outputs = new AudioOutputWatcher(_logger);
        outputs.Changed += OnAudioOutputsChanged;
        _audioOutputs = outputs;
        _audioOutputCts = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            try
            {
                outputs.Start();
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
            {
                // Without the list, "System default" (and the chosen output) still work.
                _dispatcher.Run(() => Notifications.ShowError("Couldn't list the audio outputs", ex));
            }
        });
    }

    private void StopAudioOutputs()
    {
        _audioOutputCts?.Cancel();
        _audioOutputCts = null;
        if (_audioOutputs is { } outputs)
        {
            _audioOutputs = null;
            outputs.Changed -= OnAudioOutputsChanged;
            _ = Task.Run(outputs.Dispose);
        }
    }

    // Raised on a background thread: once the first full list is in, then on every change while the page is open.
    private void OnAudioOutputsChanged(object? sender, EventArgs e)
    {
        if (sender is AudioOutputWatcher { IsEnumerated: true } outputs)
        {
            _dispatcher.Run(() => _ = RefreshAudioOutputsAsync(outputs, yieldFirst: false));
        }
    }

    private async Task RefreshAudioOutputsAsync(AudioOutputWatcher outputs, bool yieldFirst)
    {
        if (yieldFirst)
        {
            await Task.Yield();
        }

        if (!ReferenceEquals(outputs, _audioOutputs) || _audioOutputCts is not { } cts)
        {
            return; // the page was left
        }

        var refresh = ++_audioOutputRefresh;
        var chosen = _audioOutput;
        var devices = outputs.Devices;
        string? chosenName = null;
        if (chosen is not null && AudioOutputChoice.Effective(chosen, devices.Select(d => d.Id)) is null)
        {
            // Not connected: its name from this session, or from Windows, which remembers outputs it has seen.
            chosenName = outputs.NameOf(chosen);
            if (chosenName is null)
            {
                try
                {
                    chosenName = await Task.Run(() => AudioOutputWatcher.FindNameAsync(chosen, cts.Token), cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        // Skipped when a newer list is on its way or the page was left meanwhile.
        if (refresh == _audioOutputRefresh && !cts.IsCancellationRequested)
        {
            ShowAudioOutputs(AudioOutputChoice.ForPicker(devices, chosen, chosenName));
        }
    }

    // Null while the outputs are still being listed: just "System default", selected only when it is the choice.
    private void ShowAudioOutputs(IReadOnlyList<AudioOutputDevice>? outputs)
    {
        List<SettingsChoice> options = [new(string.Empty, "System default")];
        if (outputs is not null)
        {
            options.AddRange(outputs.Select(d => new SettingsChoice(
                d.Id,
                d.IsConnected ? d.Name : $"{(d.Name.Length > 0 ? d.Name : "Unknown device")} (not connected)")));
        }

        var loading = _loading;
        _loading = true;
        if (!options.SequenceEqual(AudioOutputOptions))
        {
            // Cleared first: a new list resets the ComboBox's selection, and the index must be set after that.
            AudioOutputIndex = -1;
            AudioOutputOptions = options;
        }

        AudioOutputIndex = options.FindIndex(o => AudioOutputChoice.SameDevice(o.Value, _audioOutput));
        _loading = loading;

        // The label says so too, but a long name can hide it in the closed ComboBox.
        AudioOutputProblem = outputs?.Any(d => !d.IsConnected && AudioOutputChoice.SameDevice(d.Id, _audioOutput)) == true
            ? "Not connected. Hush plays on the system default until it's back."
            : null;
    }

    // Last.fm events arrive on background threads.
    private void OnLastFmStateChanged(object? sender, EventArgs e) => _dispatcher.Run(RefreshLastFm);

    // Update events arrive on background threads.
    private void OnAppUpdateStateChanged(object? sender, EventArgs e) => _dispatcher.Run(RefreshAppUpdate);

    private void RefreshAppUpdate()
    {
        var state = _appUpdates.State;
        var version = _appUpdates.AvailableVersion;
        AppUpdateStatus = state switch
        {
            UpdateState.NotInstalled => "Updates are available in installed builds.",
            UpdateState.Disabled => "This build doesn't check for updates.",
            UpdateState.Checking => "Checking for updates…",
            UpdateState.UpToDate => "Hush is up to date.",
            UpdateState.Available => $"Version {version} is available.",
            UpdateState.Downloading when _appUpdates.DownloadProgress > 0 => $"Downloading version {version}… {_appUpdates.DownloadProgress}%",
            UpdateState.Downloading => $"Downloading version {version}…",
            UpdateState.ReadyToRestart => $"Version {version} is ready. Restart to update.",
            UpdateState.Failed when version is not null => $"Couldn't download version {version}. {_appUpdates.ErrorMessage}".TrimEnd(),
            UpdateState.Failed => $"Couldn't check for updates. {_appUpdates.ErrorMessage}".TrimEnd(),
            _ => "Hush checks for updates shortly after it starts.",
        };
        IsAppUpdateBusy = state is UpdateState.Checking or UpdateState.Downloading;
        IsAppUpdateReady = state == UpdateState.ReadyToRestart;
        IsAppUpdateAvailable = state == UpdateState.Available;
        ShowCheckForAppUpdate = _appUpdates.CanCheck && state is not (UpdateState.ReadyToRestart or UpdateState.Available);
        CheckForAppUpdateCommand.NotifyCanExecuteChanged();
    }

    private void RefreshLastFm()
    {
        var state = _lastFm.State;
        if (state != LastFmState)
        {
            LastFmHint = null;
        }

        LastFmUserName = _lastFm.UserName;
        LastFmPendingScrobbles = _lastFm.PendingScrobbles;
        LastFmState = state;
    }

    private async Task RunLastFmAsync(string errorTitle, Func<CancellationToken, Task> work)
    {
        _lastFmCts?.Cancel();
        var cts = new CancellationTokenSource();
        _lastFmCts = cts;
        IsLastFmWorking = true;
        LastFmHint = null;
        try
        {
            await work(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Notifications.ShowError(errorTitle, ex);
        }
        finally
        {
            if (ReferenceEquals(_lastFmCts, cts))
            {
                IsLastFmWorking = false;
            }

            RefreshLastFm();
        }
    }

    private async Task LaunchAsync(Uri uri)
    {
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(uri))
            {
                LastFmHint = $"Couldn't open the browser. Go to {uri} yourself.";
            }
        }
        catch (Exception ex)
        {
            Notifications.ShowError("Couldn't open the browser", ex);
        }
    }

    private void ShowUpdateResult(InfoBarSeverity severity, string title, string message)
    {
        UpdateResultSeverity = severity;
        UpdateResultTitle = title;
        UpdateResultMessage = message;
        IsUpdateResultOpen = true;
    }

    private void Save(Action<AppSettings> update)
    {
        if (!_loading)
        {
            _ = SaveAsync(update);
        }
    }

    // Not routed through RunAsync: that cancels the previous run, and two quick toggles would drop a save.
    private async Task SaveAsync(Action<AppSettings> update)
    {
        try
        {
            await _settings.UpdateAsync(update);
        }
        catch (Exception ex)
        {
            Notifications.ShowError("Could not save settings", ex);
        }
    }
}

/// <summary>One lyrics source in Settings: its name, how precisely it is timed, and its switch.</summary>
public sealed partial class LyricsSourceItem : ObservableObject
{
    private readonly Action<LyricsSourceItem>? _toggled;

    internal LyricsSourceItem(LyricsSourceInfo source, bool enabled, Action<LyricsSourceItem> toggled)
    {
        Key = source.Key;
        ProviderName = source.ProviderName;
        SyncLabel = LyricsViewModel.SyncLabel(source.Sync);
        IsEnabled = enabled;
        _toggled = toggled;
    }

    public string Key { get; }

    public string ProviderName { get; }

    /// <summary>"Syllable", "Word", "Line" or "Unsynced".</summary>
    public string SyncLabel { get; }

    /// <summary>"LRCLIB, Line": the row and its switch for screen readers.</summary>
    public string AutomationName => $"{ProviderName}, {SyncLabel}";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    /// <summary>The row has a hairline above it (every row but the first).</summary>
    [ObservableProperty]
    public partial bool HasSeparator { get; set; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    internal void SetPosition(int index, int count)
    {
        HasSeparator = index > 0;
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
    }

    partial void OnIsEnabledChanged(bool value) => _toggled?.Invoke(this);
}
