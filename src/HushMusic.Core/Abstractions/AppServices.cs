namespace HushMusic.Core.Abstractions;

public enum NotificationSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

public sealed record AppNotification(NotificationSeverity Severity, string Title, string Message, Exception? Exception = null)
{
    /// <summary>An optional button on the notification (e.g. "Restart"). A notification with an action stays until it is used or closed.</summary>
    public NotificationAction? Action { get; init; }

    /// <summary>An optional second, quieter button next to <see cref="Action"/> (e.g. "Skip").</summary>
    public NotificationAction? SecondaryAction { get; init; }
}

/// <summary>A notification's button. <see cref="Invoke"/> runs on the UI thread.</summary>
public sealed record NotificationAction(string Label, Action Invoke);

/// <summary>User-visible messages. The shell shows each one as a toast (<see cref="Services.NotificationStack"/>). Thread-safe.</summary>
public interface INotificationService
{
    event EventHandler<AppNotification>? Raised;

    void Show(AppNotification notification);

    void ShowError(string title, Exception exception);

    void ShowInfo(string title, string message);
}

/// <summary>Persisted, non-secret user settings.</summary>
public sealed class AppSettings
{
    /// <summary>0.0 – 1.0.</summary>
    public double Volume { get; set; } = 0.8;

    /// <summary>Full path to yt-dlp.exe. Null uses the copy managed by the app in LocalAppData.</summary>
    public string? YtDlpPath { get; set; }

    public bool CheckYtDlpUpdatesOnStartup { get; set; } = true;

    /// <summary>An app version the user chose to skip: it isn't announced again (Settings still offers it).</summary>
    public string? SkippedUpdateVersion { get; set; }

    /// <summary>
    /// The JavaScript runtime yt-dlp uses to solve YouTube's playback challenges. "auto" (or empty): the app's own Deno,
    /// downloaded on first use, with Node.js from PATH standing in until it is ready. "node" / "deno": that runtime from
    /// PATH, or "auto" when it is not installed ("node" was the default before the app managed Deno, so a saved "node"
    /// keeps working without Node.js). Anything else, e.g. "node:C:\path\to\node.exe" or "deno:C:\path\to\deno.exe", goes to
    /// yt-dlp's <c>--js-runtimes</c> unchanged.
    /// </summary>
    public string YtDlpJsRuntime { get; set; } = "auto";

    /// <summary>
    /// Pass the signed-in cookies to yt-dlp when it finds nothing to play without them (age-restricted or account-only
    /// tracks). Off by default: yt-dlp warns that accounts used with it can get rate-limited or blocked, and anonymous
    /// resolution works for normal tracks.
    /// </summary>
    public bool UseAccountForStreams { get; set; }

    /// <summary>InnerTube "gl" country code (e.g. "RO"). Empty uses ytmusicapi's default.</summary>
    public string ContentLocation { get; set; } = string.Empty;

    public bool ReportPlaybackHistory { get; set; } = true;

    /// <summary>Serilog minimum level: Verbose, Debug, Information, Warning, Error.</summary>
    public string LogLevel { get; set; } = "Information";

    /// <summary>"Dark", "Light" or "System" (follow the Windows app mode).</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>"Artwork" (taken from the current album art) or a preset name: Crimson, Rose, Forest, Frost, Ember, Iris.</summary>
    public string AccentStyle { get; set; } = "Artwork";

    /// <summary>
    /// Hush Liquid has given the accent its own default once (Rose, a red like Apple Music's, in place of the album-art
    /// colour); a colour picked after that stays.
    /// </summary>
    public bool LiquidAccentSet { get; set; }

    /// <summary>
    /// Now Playing artwork: "CoverFlow" (the songs before and after the current one stacked beside it) or "Single"
    /// (just the current cover).
    /// </summary>
    public string NowPlayingArtStyle { get; set; } = "CoverFlow";

    /// <summary>Cover Flow mode only: the Up next / Lyrics / Related panel is hidden so the covers get the whole view.</summary>
    public bool NowPlayingPanelHidden { get; set; }

    /// <summary>
    /// Now Playing shows the music video in place of the cover when the playing item is one. Picture only (the sound
    /// still comes from the audio stream), fetched only while Now Playing is on screen.
    /// </summary>
    public bool NowPlayingVideo { get; set; }

    /// <summary>The blurred artwork behind Now Playing slowly drifts (Standard player layout). Off holds it still.</summary>
    public bool AnimateNowPlayingBackground { get; set; } = true;

    /// <summary>
    /// The Now Playing background and a glow behind the cover move with the music (Standard player layout). Off by
    /// default: it listens to the app's own audio while Now Playing is open, which costs a little CPU.
    /// </summary>
    public bool PulseToMusic { get; set; }

    /// <summary>
    /// Lyrics sources in the user's order, each switched on or off. Empty uses the default order; entries missing here
    /// are merged in by <see cref="Lyrics.ILyricsService.GetSourceOrder"/>.
    /// </summary>
    public List<Lyrics.LyricsSourceSetting> LyricsSources { get; set; } = [];

    /// <summary>Light up line-synced lyrics word by word, spreading each line's time over its words.</summary>
    public bool EstimateWordTiming { get; set; } = true;

    /// <summary>
    /// "Hush" (the app's own design), "Windows" (stock Windows 11 / Fluent look with Mica) or "Liquid" (Hush Liquid: Hush with
    /// translucent floating glass). Applied at startup; see <see cref="Services.DesignSystemSetting"/>.
    /// </summary>
    public string DesignSystem { get; set; } = "Hush";

    /// <summary>Hush Liquid's glass, from clear (0: content behind stays sharp and bends at the edges) to frosted (1).</summary>
    public double LiquidGlassFrost { get; set; }

    /// <summary>
    /// Hush Liquid glass settings the user tuned for the dark theme, by the refracting material's property name (see
    /// Settings → Customize the glass). Settings never tuned keep the design's values.
    /// </summary>
    public Dictionary<string, double> LiquidGlassDark { get; set; } = [];

    /// <summary>The same as <see cref="LiquidGlassDark"/>, for the light theme.</summary>
    public Dictionary<string, double> LiquidGlassLight { get; set; } = [];

    /// <summary>"Standard" or "Minimal" (a calmer, docked player bar and a plain Now Playing view).</summary>
    public string PlayerLayout { get; set; } = "Standard";

    /// <summary>Crossfade between songs in seconds: 0 (off: the next song is preloaded for a gapless start) to 12.</summary>
    public double CrossfadeSeconds { get; set; }

    /// <summary>Windows device id of the audio output to play on. Null follows the Windows default output.</summary>
    public string? AudioOutputDeviceId { get; set; }

    /// <summary>When an album or playlist ends, keep playing similar songs (a radio from the last track).</summary>
    public bool AutoplayWhenQueueEnds { get; set; } = true;

    /// <summary>
    /// Songs skipped in their first seconds three times stop being added automatically (radio, autoplay, the weekly mix);
    /// see <see cref="ISmartSkip"/>. Songs the user picks still play.
    /// </summary>
    public bool SmartSkip { get; set; } = true;

    /// <summary>A Windows notification with the cover when a new song starts (only while Hush isn't in front).</summary>
    public bool ShowTrackNotifications { get; set; }

    /// <summary>Where the taskbar player appears: "Primary", "All", or one display's device name (e.g. \\.\DISPLAY2).</summary>
    public string TaskbarWidgetDisplays { get; set; } = "Primary";

    /// <summary>System-wide keyboard shortcuts (work while Hush isn't focused). Off by default.</summary>
    public bool GlobalHotkeysEnabled { get; set; }

    /// <summary>Action name → key gesture ("Ctrl+Alt+Right"). Missing actions use the built-in defaults.</summary>
    public Dictionary<string, string> GlobalHotkeys { get; set; } = [];

    /// <summary>Evens out loudness between tracks using YouTube's per-track loudness (only ever turns loud tracks down).</summary>
    public bool NormalizeVolume { get; set; } = true;

    /// <summary>Restore the last queue, track and position (paused) when the app starts.</summary>
    public bool ResumeLastSession { get; set; } = true;

    /// <summary>Closing the window keeps the app (and the music) running in the notification area.</summary>
    public bool CloseToTray { get; set; }

    /// <summary>Start with Windows (minimized to the notification area). Mirrored to the HKCU Run key by the app.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>A small player in the empty space of the primary taskbar (Windows 11), with a flyout for the full controls.</summary>
    public bool ShowTaskbarWidget { get; set; }

    /// <summary>The mini player shows the lyrics of the song playing over its artwork (its lyrics button).</summary>
    public bool MiniPlayerLyrics { get; set; }

    /// <summary>The taskbar player's flyout shows lyrics in place of the next songs.</summary>
    public bool TaskbarFlyoutLyrics { get; set; }

    /// <summary>Most recent first, at most 8. Local only.</summary>
    public List<string> RecentSearches { get; set; } = [];

    /// <summary>Scrobble to Last.fm while a Last.fm account is connected.</summary>
    public bool LastFmScrobbling { get; set; } = true;

    /// <summary>Show the song as a "Listening to" status on the Discord desktop app (<see cref="IDiscordPresence"/>). Off by default.</summary>
    public bool ShowOnDiscord { get; set; }

    /// <summary>
    /// A notification when an artist the signed-in account subscribes to puts out an album or single
    /// (<see cref="INewReleaseAlerts"/>). Off by default.
    /// </summary>
    public bool NewReleaseAlerts { get; set; }
}

/// <summary>Small named secrets (API keys, session keys), encrypted for the current Windows user. Implemented in HushMusic.Auth.</summary>
public interface ISecretStore
{
    /// <summary>Returns null when the secret is missing or cannot be decrypted.</summary>
    Task<string?> ReadAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>A null value deletes the secret.</summary>
    Task WriteAsync(string name, string? value, CancellationToken cancellationToken = default);
}

public interface ISettingsService
{
    AppSettings Current { get; }

    event EventHandler? Changed;

    Task LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies <paramref name="update"/>, saves to disk and raises <see cref="Changed"/>.</summary>
    Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default);
}

/// <summary>Well-known folders under %LOCALAPPDATA%\HushMusic. All are created on first access.</summary>
public interface IAppPaths
{
    string Root { get; }

    string Logs { get; }

    string Cache { get; }

    string ImageCache { get; }

    /// <summary>Encrypted credential blobs.</summary>
    string Secure { get; }

    /// <summary>Managed tools such as yt-dlp.exe.</summary>
    string Tools { get; }

    string SettingsFile { get; }
}
