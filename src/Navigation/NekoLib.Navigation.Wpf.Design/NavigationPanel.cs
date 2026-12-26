using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NekoLib.Navigation.Wpf.Design;

/// <summary>A Grid to pass to the WPF adapter. Designer content never mounts a runtime.</summary>
public class NavigationPanel : Grid
{
    /// <summary>Identifies the <see cref="PreviewText"/> dependency property.</summary>
    public static readonly DependencyProperty PreviewTextProperty = DependencyProperty.Register(
        nameof(PreviewText), typeof(string), typeof(NavigationPanel),
        new FrameworkPropertyMetadata("Page preview", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Placeholder painted in the empty designer. Use d:PreviewText for sample values.</summary>
    [Category("Design")]
    public string PreviewText
    {
        get => (string)GetValue(PreviewTextProperty);
        set => SetValue(PreviewTextProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        if (DesignerProperties.GetIsInDesignMode(this))
            InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!DesignerProperties.GetIsInDesignMode(this) || Children.Count != 0 ||
            string.IsNullOrEmpty(PreviewText) || ActualWidth < 1 || ActualHeight < 1)
            return;

        var label = new FormattedText(PreviewText, CultureInfo.CurrentUICulture, FlowDirection,
            new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            SystemFonts.MessageFontSize, SystemColors.WindowTextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = ActualWidth,
            MaxTextHeight = ActualHeight,
            TextAlignment = TextAlignment.Center
        };
        dc.DrawText(label, new Point(0, Math.Max(0, (ActualHeight - label.Height) / 2)));
    }
}
