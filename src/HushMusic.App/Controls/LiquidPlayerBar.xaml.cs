using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using HushMusic.App.Controls.RadioMatch;
using HushMusic.App.ViewModels.NowPlaying;
using HushMusic.App.ViewModels.Shell;

namespace HushMusic.App.Controls;

/// <summary>
/// Hush Liquid's player bar (Standard layout): a compact glass pill, as in Music on macOS Tahoe. The same view models as
/// <see cref="PlayerBar"/> (which Hush and Windows use); this tracks seek drags, accepts dropped tracks and opens
/// "On YouTube Music" from a live station's song title.
/// </summary>
public sealed partial class LiquidPlayerBar : UserControl
{
    public LiquidPlayerBar()
    {
        InitializeComponent();

        // Slider marks pointer events handled, so listen with handledEventsToo to know when a drag starts and ends.
        SeekSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnSeekPointerPressed), handledEventsToo: true);
        SeekSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnSeekPointerReleased), handledEventsToo: true);
    }

    public PlayerViewModel ViewModel { get; } = App.GetService<PlayerViewModel>();

    public NowPlayingViewModel NowPlaying { get; } = App.GetService<NowPlayingViewModel>();

    private void OnTitleClick(object sender, RoutedEventArgs e)
    {
        if (!RadioMatchFlyout.TryShowOnAir(TitleButton, ViewModel, FlyoutPlacementMode.TopEdgeAlignedLeft))
        {
            NowPlaying.ToggleCommand.Execute(null);
        }
    }

    // More > Sleep timer: the sleep timer menu, opened from More once the More menu has closed.
    private void OnSleepTimerMenuClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(() => SleepButton.Flyout?.ShowAt(MoreButton));

    private void OnSeekPointerPressed(object sender, PointerRoutedEventArgs e) => ViewModel.BeginSeek();

    private void OnSeekPointerReleased(object sender, PointerRoutedEventArgs e) => ViewModel.EndSeek();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (PlayerBar.AcceptTrackDrag(e))
        {
            DropHighlight.Visibility = Visibility.Visible;
        }
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropHighlight.Visibility = Visibility.Collapsed;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropHighlight.Visibility = Visibility.Collapsed;
        await PlayerBar.AddDroppedTracksAsync(e, NowPlaying);
    }
}
