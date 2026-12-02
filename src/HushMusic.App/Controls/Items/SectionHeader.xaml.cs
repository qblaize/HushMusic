using System.Windows.Input;
using HushMusic.App.Services.Shell;

namespace HushMusic.App.Controls.Items;

/// <summary>
/// Shelf / section title: optional uppercase eyebrow above a Title3 heading, optional "See all" text action on the right.
/// In Hush Liquid the title itself is the action, with a chevron after it (as in Apple Music).
/// </summary>
public sealed partial class SectionHeader : UserControl
{
    public static readonly DependencyProperty EyebrowProperty = DependencyProperty.Register(
        nameof(Eyebrow), typeof(string), typeof(SectionHeader), new PropertyMetadata(null));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SectionHeader), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ActionTextProperty = DependencyProperty.Register(
        nameof(ActionText), typeof(string), typeof(SectionHeader), new PropertyMetadata(null, OnActionChanged));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(SectionHeader), new PropertyMetadata(null, OnActionChanged));

    public static readonly DependencyProperty TitleLinksProperty = DependencyProperty.Register(
        nameof(TitleLinks), typeof(bool), typeof(SectionHeader), new PropertyMetadata(false));

    public SectionHeader()
    {
        InitializeComponent();
    }

    public string? Eyebrow
    {
        get => (string?)GetValue(EyebrowProperty);
        set => SetValue(EyebrowProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Text of the action ("See all"); the action is hidden while this is empty.</summary>
    public string? ActionText
    {
        get => (string?)GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>The title is the action (Hush Liquid, when there is one).</summary>
    public bool TitleLinks
    {
        get => (bool)GetValue(TitleLinksProperty);
        private set => SetValue(TitleLinksProperty, value);
    }

    public static Visibility ActionVisibility(string? text, bool titleLinks) =>
        string.IsNullOrEmpty(text) || titleLinks ? Visibility.Collapsed : Visibility.Visible;

    private static void OnActionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var header = (SectionHeader)d;
        header.TitleLinks = DesignSystems.IsLiquidActive && header.Command is not null && !string.IsNullOrEmpty(header.ActionText);
    }
}
