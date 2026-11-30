using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.App.Views.Controls;

/// <summary>
/// A button as the website draws one: a pill, lit along its top edge, that
/// brightens, lifts and (for the primary action) glows under the pointer.
/// </summary>
/// <remarks>
/// <para>
/// A Button with a few more brushes, because the site's four tiers differ in
/// what they turn into under the pointer as much as in how they rest, and a
/// Style cannot hand a template a second background. The template fades a
/// hover layer in rather than swapping one brush for another, which is what
/// makes the change read as light arriving rather than a colour flipping.
/// </para>
/// <para>
/// The stock Button template, which these used to fall back on, painted its
/// own grey over every one of them on hover and press. Every state here is
/// drawn by Themes/Controls.xaml.
/// </para>
/// </remarks>
public partial class PillButton : Button
{
    public static readonly DependencyProperty HoverBackgroundProperty =
        DependencyProperty.Register(nameof(HoverBackground), typeof(Brush), typeof(PillButton), new PropertyMetadata(null));

    public static readonly DependencyProperty HoverBorderBrushProperty =
        DependencyProperty.Register(nameof(HoverBorderBrush), typeof(Brush), typeof(PillButton), new PropertyMetadata(null));

    public static readonly DependencyProperty HoverForegroundProperty =
        DependencyProperty.Register(nameof(HoverForeground), typeof(Brush), typeof(PillButton), new PropertyMetadata(null));

    public static readonly DependencyProperty GlowBrushProperty =
        DependencyProperty.Register(nameof(GlowBrush), typeof(Brush), typeof(PillButton), new PropertyMetadata(null));

    public static readonly DependencyProperty EdgeBrushProperty =
        DependencyProperty.Register(nameof(EdgeBrush), typeof(Brush), typeof(PillButton), new PropertyMetadata(null));

    public static readonly DependencyProperty IsBusyProperty =
        DependencyProperty.Register(nameof(IsBusy), typeof(bool), typeof(PillButton), new PropertyMetadata(false, OnBusyChanged));

    /// <summary>The fill faded in under the pointer.</summary>
    public Brush? HoverBackground
    {
        get => (Brush?)GetValue(HoverBackgroundProperty);
        set => SetValue(HoverBackgroundProperty, value);
    }

    /// <summary>The outline faded in under the pointer.</summary>
    public Brush? HoverBorderBrush
    {
        get => (Brush?)GetValue(HoverBorderBrushProperty);
        set => SetValue(HoverBorderBrushProperty, value);
    }

    /// <summary>The text colour under the pointer, for the quiet destructive
    /// button that turns red when it is about to be pressed. Null keeps the
    /// resting colour.</summary>
    public Brush? HoverForeground
    {
        get => (Brush?)GetValue(HoverForegroundProperty);
        set => SetValue(HoverForegroundProperty, value);
    }

    /// <summary>The pool of light under a primary button.</summary>
    public Brush? GlowBrush
    {
        get => (Brush?)GetValue(GlowBrushProperty);
        set => SetValue(GlowBrushProperty, value);
    }

    /// <summary>The lit top edge.</summary>
    public Brush? EdgeBrush
    {
        get => (Brush?)GetValue(EdgeBrushProperty);
        set => SetValue(EdgeBrushProperty, value);
    }

    /// <summary>Shows a spinner in place of the label, for an action that
    /// has been started and not yet answered. The button keeps its size so
    /// nothing around it moves.</summary>
    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    private ContentPresenter? _presenter;

    public PillButton()
    {
        DefaultStyleKey = typeof(PillButton);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _presenter = GetTemplateChild("ContentPresenter") as ContentPresenter;

        if (GetTemplateChild("CommonStates") is VisualStateGroup common)
        {
            common.CurrentStateChanged += (_, args) => PaintForeground(args.NewState?.Name);
        }

        VisualStateManager.GoToState(this, IsBusy ? "Busy" : "Idle", false);
    }

    /// <summary>
    /// The hover text colour.
    /// </summary>
    /// <remarks>
    /// Set from here rather than from the template's storyboards, because a
    /// storyboard cannot read a template binding and this colour belongs to
    /// the style, not to the template.
    /// </remarks>
    private void PaintForeground(string? state)
    {
        if (_presenter is null || HoverForeground is not { } hover) return;
        var hot = state is "PointerOver" or "Pressed";
        _presenter.Foreground = hot ? hover : Foreground;
    }

    private static void OnBusyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var button = (PillButton)sender;
        VisualStateManager.GoToState(button, (bool)args.NewValue ? "Busy" : "Idle", true);
    }
}
