using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml.Media;

namespace HushMusic.App.Helpers;

/// <summary>
/// Hush Liquid's window backdrop: the desktop, blurred (acrylic), behind the transparent parts of the window (the
/// sidebar's column). Unlike the stock <see cref="DesktopAcrylicBackdrop"/> it stays see-through while the window is
/// not focused, as a Mac sidebar does, and follows the theme the app shows (set on the window content), not the
/// Windows theme. Windows still turns it solid when transparency effects are off or energy saver is on.
/// </summary>
public sealed partial class SeeThroughBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _configuration;
    private FrameworkElement? _content;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        _configuration = new SystemBackdropConfiguration { IsInputActive = true };
        _content = xamlRoot.Content as FrameworkElement;
        if (_content is not null)
        {
            _content.ActualThemeChanged += OnThemeChanged;
        }

        UpdateTheme();
        _controller = new DesktopAcrylicController();
        _controller.SetSystemBackdropConfiguration(_configuration);
        _controller.AddSystemBackdropTarget(connectedTarget);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (_content is not null)
        {
            _content.ActualThemeChanged -= OnThemeChanged;
            _content = null;
        }

        _controller?.RemoveSystemBackdropTarget(disconnectedTarget);
        _controller?.Dispose();
        _controller = null;
    }

    // This backdrop keeps its own configuration (always active, the app's theme): the default one, which follows window
    // activation, is not used. The base implementation would apply it and fails for a backdrop that manages its target.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
    }

    private void OnThemeChanged(FrameworkElement sender, object args) => UpdateTheme();

    private void UpdateTheme()
    {
        if (_configuration is not null)
        {
            _configuration.Theme = _content?.ActualTheme == ElementTheme.Light ? SystemBackdropTheme.Light : SystemBackdropTheme.Dark;
        }
    }
}
