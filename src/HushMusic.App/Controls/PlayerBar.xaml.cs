using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using HushMusic.App.Controls.RadioMatch;
using HushMusic.App.Helpers;
using HushMusic.App.Services.Shell;
using HushMusic.App.ViewModels.NowPlaying;
using HushMusic.App.ViewModels.Shell;

namespace HushMusic.App.Controls;

/// <summary>
/// Floating glass player bar (Standard layout). Logic lives in <see cref="PlayerViewModel"/> and
/// <see cref="NowPlayingViewModel"/>; this tracks seek drags, accepts tracks dropped from pages (added to the queue) and
/// opens "On YouTube Music" from a live station's song title.
/// </summary>
public sealed partial class PlayerBar : UserControl
{
    public PlayerBar()
    {
        InitializeComponent();

        // Slider marks pointer events handled, so listen with handledEventsToo to know when a drag starts and ends.
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnSeekPointerPressed), handledEventsToo: true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);

        // Hush Liquid keeps the bar as short as Apple's: shuffle, repeat, the sleep timer and the mini player move into
        // the More menu.
        if (DesignSystems.IsLiquidActive)
        {
            ShuffleButton.Visibility = Visibility.Collapsed;
            RepeatButton.Visibility = Visibility.Collapsed;
            MiniPlayerButton.Visibility = Visibility.Collapsed;
            MoreButton.Visibility = Visibility.Visible;
        }
    }

    /// <summary>The sleep timer button: always in Hush and Windows; in Hush Liquid only while a timer runs.</summary>
    public static Visibility SleepTimerVisibility(bool isActive) =>
        !DesignSystems.IsLiquidActive || isActive ? Visibility.Visible : Visibility.Collapsed;

    // More > Sleep timer: the sleep timer menu, opened from More once the More menu has closed.
    private void OnSleepTimerMenuClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(() => SleepButton.Flyout?.ShowAt(MoreButton));

    public PlayerViewModel ViewModel { get; } = App.GetService<PlayerViewModel>();

    public NowPlayingViewModel NowPlaying { get; } = App.GetService<NowPlayingViewModel>();

    /// <summary>Accepts tracks dragged over a player bar. Returns false for anything else.</summary>
    internal static bool AcceptTrackDrag(DragEventArgs e)
    {
        if (!TrackDragData.Has(e.DataView))
        {
            return false;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add to queue";
        e.DragUIOverride.IsGlyphVisible = false;
        return true;
    }

    /// <summary>Adds the tracks dropped on a player bar to the queue.</summary>
    internal static async Task AddDroppedTracksAsync(DragEventArgs e, NowPlayingViewModel nowPlaying)
    {
        if (!TrackDragData.Has(e.DataView))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            if (await TrackDragData.TryGetAsync(e.DataView) is { Count: > 0 } tracks)
            {
                nowPlaying.Queue.AddToQueue(tracks);
            }
        }
        catch (Exception)
        {
            // The package expired or came from elsewhere: nothing to add.
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnTitleClick(object sender, RoutedEventArgs e)
    {
        if (!RadioMatchFlyout.TryShowOnAir(TitleButton, ViewModel, FlyoutPlacementMode.TopEdgeAlignedLeft))
        {
            NowPlaying.ToggleCommand.Execute(null);
        }
    }

    private void OnSeekPointerPressed(object sender, PointerRoutedEventArgs e) => ViewModel.BeginSeek();

    private void OnSeekPointerReleased(object sender, PointerRoutedEventArgs e) => ViewModel.EndSeek();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (AcceptTrackDrag(e))
        {
            DropHighlight.Visibility = Visibility.Visible;
        }
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropHighlight.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropHighlight.Visibility = Visibility.Collapsed;
        await AddDroppedTracksAsync(e, NowPlaying);
    }
}
