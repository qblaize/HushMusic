using HushMusic.App.Services.Shell;

namespace HushMusic.App.Services;

public interface IDialogService
{
    /// <summary>Shows a ContentDialog on the main window. Dialogs are serialized (WinUI allows one at a time).</summary>
    Task<ContentDialogResult> ShowAsync(ContentDialog dialog);
}

public sealed class DialogService(IThemeService theme) : IDialogService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        await _gate.WaitAsync();
        try
        {
            var root = App.MainWindow?.Content?.XamlRoot ?? throw new InvalidOperationException("Main window is not ready.");
            dialog.XamlRoot = root;
            dialog.Style ??= (Style)Application.Current.Resources["DefaultContentDialogStyle"];

            // The dialog lives in the popup layer, outside the themed window content: give it the shown theme explicitly.
            // Its controls' templates still look their text colours up against the app's theme (always Dark), which
            // left typed text white in a light dialog: the dialog carries those colours for the shown theme too.
            void FollowTheme(object? sender, EventArgs e)
            {
                dialog.RequestedTheme = theme.ActualTheme;
                UseTextColors(dialog, theme.ActualTheme);
            }

            FollowTheme(null, EventArgs.Empty);
            theme.ThemeChanged += FollowTheme;
            try
            {
                return await dialog.ShowAsync();
            }
            finally
            {
                theme.ThemeChanged -= FollowTheme;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    // Stock text-control keys and the palette brush each takes.
    private static readonly (string Key, string Brush)[] TextColors =
    [
        ("ContentDialogForeground", "TextPrimaryBrush"),
        ("TextControlForeground", "TextPrimaryBrush"),
        ("TextControlForegroundPointerOver", "TextPrimaryBrush"),
        ("TextControlForegroundFocused", "TextPrimaryBrush"),
        ("TextControlPlaceholderForeground", "TextTertiaryBrush"),
        ("TextControlPlaceholderForegroundPointerOver", "TextTertiaryBrush"),
        ("TextControlPlaceholderForegroundFocused", "TextTertiaryBrush"),
        ("TextControlHeaderForeground", "TextSecondaryBrush"),
        ("TextControlButtonForeground", "TextSecondaryBrush"),
        ("TextControlButtonForegroundPointerOver", "TextPrimaryBrush"),
        ("TextControlButtonForegroundPressed", "TextPrimaryBrush"),
        ("ComboBoxForeground", "TextPrimaryBrush"),
        ("ComboBoxForegroundPointerOver", "TextPrimaryBrush"),
        ("ComboBoxForegroundPressed", "TextPrimaryBrush"),
        ("ComboBoxForegroundFocused", "TextPrimaryBrush"),
        ("ComboBoxHeaderForeground", "TextSecondaryBrush"),
    ];

    private static void UseTextColors(ContentDialog dialog, ElementTheme theme)
    {
        foreach (var (key, brush) in TextColors)
        {
            if (ThemeResources.Get<Microsoft.UI.Xaml.Media.Brush>(brush, theme) is { } value)
            {
                dialog.Resources[key] = value;
            }
        }
    }
}
