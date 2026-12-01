# Architecture

Hush is a WinUI 3 app on .NET 10, split into five projects so that everything depending on YouTube's private API, and
everything Windows-specific, stays in its own place.

```
src/
  HushMusic.Core/       models, interfaces, queue, playback actions, radio, Last.fm, features
  HushMusic.InnerTube/  YouTube Music's InnerTube API: HTTP client (Http/), API classes (Api/), parsers (Parsing/)
  HushMusic.Auth/       cookie sign-in, DPAPI session and secret storage, SAPISIDHASH signing, yt-dlp cookie file
  HushMusic.Playback/   yt-dlp and Deno management, stream resolution, MediaPlayer, SMTC (media keys and flyout)
  HushMusic.App/        WinUI 3 shell, pages, view models, mini player, tray icon, taskbar player, updates
tests/
  HushMusic.InnerTube.Tests/  parser tests on saved real responses (Fixtures/) and HTTP request tests
  HushMusic.Core.Tests/       queue, playback actions, features, radio, Last.fm, lyrics
  HushMusic.Playback.Tests/   yt-dlp output parsing, Deno installer, JavaScript runtime choice
```

| Project | Target | Depends on |
|---|---|---|
| Core | `net10.0` (no Windows UI) | Microsoft.Extensions abstractions only |
| InnerTube | `net10.0` | Core |
| Auth | `net10.0-windows` | Core (DPAPI through `Windows.Security.Cryptography`) |
| Playback | `net10.0-windows` | Core (`Windows.Media.Playback`) |
| App | `net10.0-windows`, WinUI 3 | all of the above |

Everything is wired with `Microsoft.Extensions.Hosting` and dependency injection. Each project has a
`ServiceCollectionExtensions` that registers its services; the App composes them in `Hosting/AppHost.cs`.

## Isolating the unofficial parts

There is no official YouTube Music API. Three boundaries keep the unofficial pieces contained, so that when YouTube
changes something the fix lives in one project:

| Concern | Interfaces (in Core) | Only implementation |
|---|---|---|
| YouTube Music's private API | `IBrowseApi`, `IExploreApi`, `ISearchApi`, `ILibraryApi`, `IWatchApi`, `IAccountApi`, `ICaptionLyricsApi` | `HushMusic.InnerTube` |
| Finding a playable stream | `IStreamResolver` | `HushMusic.Playback` (yt-dlp); live radio uses its own resolver in Core, never yt-dlp |
| Signing in and signing requests | `IAuthService`, `IRequestAuthenticator` | `HushMusic.Auth` |

Rules that follow from this:

- Every InnerTube request and parser follows [ytmusicapi](https://github.com/sigma67/ytmusicapi). Endpoints, bodies,
  headers and response paths are not invented; where Hush deviates, the docs say so and why
  ([innertube-requests.md](innertube-requests.md), [parsers-spec.md](parsers-spec.md)).
- Responses are UI render trees. There is one parser per page type, and it maps the tree to clean models (`Track`,
  `Album`, `Artist`, `Playlist`, `Shelf`, ...).
- Parsers are null-safe: a missing field logs a warning and skips that item; it never fails the page.
- Every parser is tested against saved real responses in `tests/HushMusic.InnerTube.Tests/Fixtures`, with the
  expected values (produced by ytmusicapi itself on the same files) in `Fixtures/EXPECTED.md`.
- Every network call takes a `CancellationToken`, and nothing blocks the UI thread.

## Playback

1. A track is resolved lazily, right before it plays. `YtDlpStreamResolver` runs the app-managed yt-dlp
   (`-f "bestaudio[ext=webm]/bestaudio[acodec=opus]/bestaudio/best" -j --no-playlist`, with Deno as the JavaScript
   runtime) and parses its JSON. The next track in the queue and the track under the pointer are resolved ahead of
   time. `AudioFormats` checks the selection against the full format list (WebM audio, then the progressive MP4,
   never YouTube's fragmented M4A) and chains the best format of each other kind as `ResolvedStream.Fallback`, which
   the player opens when Windows can't decode the first.
2. Stream links expire after about 6 hours. They are cached in memory and on disk until shortly before then. On HTTP
   403 the resolver re-resolves once and retries. yt-dlp first runs with only its visionOS client
   (`player_client=visionos`, never with the account): no player JavaScript, and its links work at once. Only when that
   finds nothing does it run with its default clients (and the account, if allowed). The TV client's links only work a
   few seconds after the resolve (yt-dlp's `available_at`, the pre-roll ad the web player would show; googlevideo
   answers 403 until then), so the resolver waits for that before handing them out. A track YouTube age-restricts is
   remembered for the session: the player skips it with a message, and a signed-in queue's Song / Video counterpart is
   tried first.
3. `MediaPlayerService` wraps `Windows.Media.Playback.MediaPlayer` and `SmtcController` drives the system media
   controls.
4. The queue lives in Core (`QueueService`), not in `MediaPlaybackList`, so features can read and change it. Shuffle
   uses `ShuffleOrder`, which spreads each artist's songs over the queue.
5. Crossfade and gapless playback use two `MediaPlayer`s that swap roles. The next item is resolved and opened, paused,
   on the spare player ahead of time (`TransitionPlanner` decides when). With a crossfade the spare starts that many
   seconds before the end and the two blend on equal-power curves; without one it starts the moment the current song
   ends. When the fade starts, the queue advances: `TrackCompleted` fires for the outgoing song, then `TrackChanged` and
   `TrackStarted` for the incoming one. Live radio, repeat-one, the sleep timer's end-of-track pause and short songs are
   never faded. The system media controls stay bound to one player's session.
6. Video mode (Now Playing, off by default) shows a playing music video in place of the cover. `MusicVideoPlayer` plays
   the picture on a third, muted `MediaPlayer` and keeps it in step with the sound (`VideoSync`: a seek aims ahead of
   the sound by the measured seek time and waits for it; small drift is evened out by up to ±12% speed). The picture
   is a video-only VP9/WebM stream (`IStreamResolver.ResolveVideoAsync`), picked from the format list the audio's
   yt-dlp run already returned and sized to the cover (720p cap, never above 1080p). YouTube's MP4 video is fragmented
   like its M4A audio and doesn't play over HTTP. Nothing is fetched or decoded unless Now Playing is on screen. A
   song keeps its cover: its music video (`Track.VideoVersion`, the watch playlist's Song / Video counterpart, signed
   in only) is another recording, so it is offered as an item of its own, never synced to the song.

## Lyrics

`ILyricsService` (Core, `Lyrics/`) gets lyrics from several sources, in an order the user can change and with each
entry switched on or off (Settings → Lyrics). The entries, best first by default:

| Key | Source | Timing |
|---|---|---|
| `youtube-synced` | YouTube Music's own lyrics (`IWatchApi.GetLyricsAsync`, timed through the mobile client) | line |
| `ytcaptions-synced` | the video's own caption track, for music videos with lyric captions (`ICaptionLyricsApi`) | line |
| `lrclib-word` | [LRCLIB](https://lrclib.net), enhanced LRC word tags | word |
| `lrclib-synced` | LRCLIB, LRC | line |
| `youtube-plain` | YouTube Music, plain text | none |
| `lrclib-plain` | LRCLIB, plain text | none |

- The first enabled entry that has lyrics for the track wins; `GetLyricsAsync(track, key)` asks one entry directly
  (the "switch source" button). One request to a source fills all of its entries.
- Sources are only asked when lyrics are on screen, never for the rest of the queue, and never for live radio. Episodes
  only go to YouTube Music.
- Every source's answer is cached per track: the last 50 tracks in memory, and one small JSON file per track in
  `%LOCALAPPDATA%\HushMusic\cache\lyrics\` (lyrics for 7 days, "no lyrics" for an hour; at most 1,000 files). Two
  callers asking at once share one request, and a track change doesn't cancel it, so its answer is still cached.
- LRCLIB is a free, open lyrics database with no key (`LrcLibClient`, in Core like the other open-web clients). The
  app asks `/api/get` for an exact match on title, first artist, album and length (LRCLIB allows ±2 s) and falls back
  to `/api/search` when that finds nothing, a placeholder entry, or plain lyrics only; a search result must be within
  3 s of the track's length, have the same artist and a similar title. Titles are cleaned first ("(Official Video)",
  "[Lyrics]", "feat." parts, an "Artist - " prefix). Requests carry the User-Agent LRCLIB asks for:
  `Hush/<version> (https://github.com/qblaize/HushMusic)`.
- Captions are beyond ytmusicapi; [innertube-requests.md](innertube-requests.md#65c-captions-as-lyrics-player--timedtext-not-in-ytmusicapi)
  has the requests.
- Every source goes through `LyricsCleanup`: lines in time order with end times (the next line's start when the source
  has none), no empty, credit or section-header lines, caption noise ("♪", "[Music]", all capitals) removed, a caption
  repeated while still showing merged. `LrcParser` reads LRC, including several timestamps on a line, `[offset:]` and
  enhanced word tags.
- The order is stored in `AppSettings.LyricsSources` and merged with the built-in list, so sources added later show up
  in their default place (as Better Lyrics' `mergePreferredProviders` does).

yt-dlp and Deno are installed by the app into `%LOCALAPPDATA%\HushMusic\tools\<tool>\<version>\` from their official
GitHub releases, checked against the published SHA-256, and replaced side by side when a new version comes out (a
version folder that a running process still uses is cleaned up later).

## Extending Hush

Features are ordinary `IHostedService`s that use Core services and subscribe to their events. The built-in ones are the
templates to copy:

- [`PlayHistoryReporter`](../src/HushMusic.Core/Features/PlayHistoryReporter.cs) reports each started track to the
  YouTube Music history.
- [`QueueAutoExtender`](../src/HushMusic.Core/Features/QueueAutoExtender.cs) keeps radio and up-next queues topped up.
- `PlaybackSessionKeeper` (resume where you left off), `VolumeNormalizer`, `SleepTimer` and `LastFmService` show
  larger examples.

Hooks available to a feature:

| Service | What you get |
|---|---|
| `IPlayer` | `StatusChanged`, `TrackChanged`, `TrackStarted`, `TrackCompleted`, `PositionChanged`, `PlaybackFailed`; play, pause, seek, next, previous, volume, shuffle, repeat, `PauseAtEndOfTrack`, `FadeOutAndPauseAsync`, `IsLive` |
| `IQueueService` | the whole queue (read, insert, move, remove, shuffle, repeat), `Changed`, `CurrentChanged`, `GetSnapshot` / `Restore` |
| `IPlaybackActions` | play a track with up-next, start radio, play an album or playlist, add to queue, play next |
| `IAccountActionsService` | like and unlike; create, edit and delete playlists; add and remove items; raises `TrackRated` and `PlaylistChanged` |
| `IBrowseApi` / `IExploreApi` / `ISearchApi` / `ILibraryApi` / `IWatchApi` | read-only YouTube Music data |
| `IQueueAutoplay` | similar songs appended when a finite queue (album, playlist) ends |
| `IRadioTrackMatcher` | finds the YouTube Music song for a radio station's on-air title |
| `IAuthService` | sign-in state and `StatusChanged` |
| `ISleepTimer` | start, end of track, cancel; `Changed` |
| `ILastFmService` | Last.fm connection state, user name, pending scrobbles |
| `IRadioNowPlaying` | the song on air for live radio (ICY metadata) |
| `ILyricsService` | lyrics of a track from the best enabled source, or from a chosen one; the user's source order (`SourceOrderChanged`) |
| `INotificationService` | show a toast (an in-app message; errors stay until closed) |
| `IThemeService`, `IAccentColorService`, `IWindowModeService` (App) | theme and accent changes; mini player; show the window; whether it is shown, minimized or hidden in the notification area (`VisibilityChanged`) |

Events are raised on background threads; marshal to the UI with `IUiDispatcher` in the App. Register a feature with
`services.AddHostedService<MyFeature>()`, in `AddHushCore()` or in an extension method of its own.

## Design system

Hush uses its own flat, minimal design (Light, Dark and Auto) instead of the stock Windows look: no Mica, no stock
`TitleBar` or `NavigationView`. It has a custom title band, a 72 px icon rail with instant labels, a search modal over
a blurred backdrop, a floating glass player bar and a full-window Now Playing view.

- `src/HushMusic.App/Resources/Theme.xaml` holds the tokens: palette (in `ThemeDictionaries`, Dark and Light), the Inter
  type ramp, spacing, radii, glass (in-app acrylic) and the accent brushes.
- `Resources/Styles.xaml` holds the shared component styles: icon buttons, pill buttons, the toggle switch, tooltips.
- `Resources/ShellResources.xaml` and `Resources/PageResources.xaml` hold the shell's and the pages' templates.
- Use the keys rather than hard-coded values:
  - palette and glass through `{ThemeResource}`, because they switch live with the theme;
  - accent fills (buttons, selected chips, the toggle track) use `AccentBrush` with `AccentForegroundBrush` on top,
    through `{StaticResource}`, because they are recoloured in place;
  - accent text, glyphs, thin strokes and selection washes use `AccentTextBrush` and `AccentTintBrush` through
    `{ThemeResource}`: there is one per theme, each tuned to be legible on that theme's surfaces (so accent text inside
    an always-dark view stays readable when the app is light);
  - a subtree that sits on album art (Now Playing, mini player) sets `RequestedTheme="Dark"`.
- `IThemeService` applies Light, Dark or Auto. `IAccentColorService` takes the accent from the current album art, a
  preset (`AccentPresets`: Crimson, Forest, Frost, Ember, Iris) or the Windows accent colour, tuned per theme for
  legibility.
- `AppSettings.DesignSystem` picks one of three designs (values in `DesignSystemSetting`): Hush, Windows (stock
  Windows 11 controls, Mica) and Liquid (Hush Liquid: Hush with floating glass chrome). Windows and Liquid redefine Hush
  keys in `Resources/Fluent` and `Resources/Liquid`, one file per Hush dictionary, which `DesignSystems` merges after
  each Hush dictionary at startup (a change needs a restart). Liquid's glass is `LiquidGlassBrush` (in-app backdrop,
  blur, `VibrancyMatrix` saturation, tint and a top sheen, described to Composition by `Direct2DEffect` without Win2D)
  with `GlassRimBrush` as its edge; its springs are `LiquidMotion`, attached by its styles. Code that must differ in
  Liquid checks `DesignSystems.IsLiquidActive`.
- `AppSettings.PlayerLayout` switches between the Standard player (floating glass bar, Cover Flow) and Minimal (a docked
  bar with the essentials and a "…" menu; Now Playing shows the single cover). It applies live.
- The typeface is [Inter](https://github.com/rsms/inter) (bundled, SIL OFL 1.1). Icons are Segoe Fluent Icons from
  Windows.
- A page opens with one motion: the frame's slide, then a fade (`Reveal`) when the content replaces the skeleton. Page
  ListViews and GridViews set `items:ItemMotion.Mode="None"` (or `"Reorder"` where rows can be dragged), so their items
  don't slide in a second time.
- Toasts (`INotificationService`) appear bottom right. `NotificationStack` (Core) decides when each one goes: in the
  order they came, errors and toasts with a button only when closed, the same message again merged into a "×2", the
  newest three on screen with older ones waiting for room, and nothing going while the pointer rests on them.

## Windows integration

- **Single instance.** `Program.Main` (with `DISABLE_XAML_GENERATED_MAIN`) redirects a second launch of the same
  install to the running copy.
- **Tray and close-to-tray.** `TrayIcon` (Shell_NotifyIcon with a native menu).
- **Taskbar thumbnail buttons and progress.** `TaskbarButtons` and `TaskbarList` (ITaskbarList3).
- **Taskbar player.** A layered Win32 window on its own thread, parented into `Shell_TrayWnd` and drawn with GDI+,
  plus a WinUI flyout window. Windows has no API for this, so it is opt-in and documented as fragile.
- **Taskbar player displays.** One widget window (and thread) per chosen taskbar: `Shell_TrayWnd` and the
  `Shell_SecondaryTrayWnd`s of other displays.
- **Global shortcuts.** `GlobalHotkeyService` registers the configured gestures with `RegisterHotKey` on a message-only
  window; gesture parsing lives in Core (`GlobalHotkeys`). A gesture another app already holds is reported in Settings.
- **Song notifications.** `TrackNotificationService` shows a silent Windows notification (the payload is built in Core
  by `TrackNotificationContent`) when a new song starts while the window isn't in front. Notifications go through the
  system toast API (`WindowsToasts`), not the Windows App SDK's `AppNotificationManager`, which needs the Windows App
  Runtime's Singleton package that a self-contained install doesn't have. The app ID is the one Velopack gives the
  Start menu shortcut (`velopack.HushMusic.App`), also registered under `HKCU\Software\Classes\AppUserModelId`.
- **Updates.** Velopack (`Services/Updates`), with GitHub Releases as the feed. Checks 20 s after start, then every
  5 minutes, but never downloads on its own: a new version is announced once per session (in-app notice and Windows
  notification, through `TrackNotificationService`, whatever the song setting) with Download and Skip. A skipped
  version (`AppSettings.SkippedUpdateVersion`) isn't announced again but stays in Settings. A finished download asks
  for a restart the same way.
