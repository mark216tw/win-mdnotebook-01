using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Com.MdNotebook.App.Views.Controls;

public sealed class WrapPanel : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty =
        DependencyProperty.Register(
            nameof(HorizontalSpacing),
            typeof(double),
            typeof(WrapPanel),
            new PropertyMetadata(0d, OnLayoutPropertyChanged));

    public static readonly DependencyProperty VerticalSpacingProperty =
        DependencyProperty.Register(
            nameof(VerticalSpacing),
            typeof(double),
            typeof(WrapPanel),
            new PropertyMetadata(0d, OnLayoutPropertyChanged));

    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((WrapPanel)d).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxWidth = availableSize.Width;
        var horizontalSpacing = HorizontalSpacing;
        var verticalSpacing = VerticalSpacing;

        var lineWidth = 0d;
        var lineHeight = 0d;
        var totalWidth = 0d;
        var totalHeight = 0d;
        var hasItemsOnLine = false;

        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var desired = child.DesiredSize;

            var projectedWidth = hasItemsOnLine ? lineWidth + horizontalSpacing + desired.Width : desired.Width;
            if (hasItemsOnLine && !double.IsInfinity(maxWidth) && projectedWidth > maxWidth)
            {
                totalWidth = Math.Max(totalWidth, lineWidth);
                totalHeight += (totalHeight > 0 ? verticalSpacing : 0) + lineHeight;
                lineWidth = desired.Width;
                lineHeight = desired.Height;
            }
            else
            {
                lineWidth = projectedWidth;
                lineHeight = Math.Max(lineHeight, desired.Height);
            }

            hasItemsOnLine = true;
        }

        totalWidth = Math.Max(totalWidth, lineWidth);
        totalHeight += (totalHeight > 0 ? verticalSpacing : 0) + lineHeight;

        var width = double.IsInfinity(availableSize.Width) ? totalWidth : Math.Min(totalWidth, availableSize.Width);
        return new Size(width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var maxWidth = finalSize.Width;
        var horizontalSpacing = HorizontalSpacing;
        var verticalSpacing = VerticalSpacing;

        var x = 0d;
        var y = 0d;
        var lineHeight = 0d;
        var hasItemsOnLine = false;

        foreach (var child in Children)
        {
            var desired = child.DesiredSize;
            if (hasItemsOnLine && !double.IsInfinity(maxWidth) && x + horizontalSpacing + desired.Width > maxWidth)
            {
                x = 0;
                y += lineHeight + verticalSpacing;
                lineHeight = 0;
            }
            else if (hasItemsOnLine)
            {
                x += horizontalSpacing;
            }

            child.Arrange(new Rect(x, y, desired.Width, desired.Height));
            x += desired.Width;
            lineHeight = Math.Max(lineHeight, desired.Height);
            hasItemsOnLine = true;
        }

        return finalSize;
    }
}
