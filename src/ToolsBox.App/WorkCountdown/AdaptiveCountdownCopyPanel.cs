using System.Windows;
using System.Windows.Controls;

namespace ToolsBox.App.WorkCountdown;

/// <summary>Centers the visible copy rows and tightens their rhythm as wrapped content grows.</summary>
public sealed class AdaptiveCountdownCopyPanel : Panel
{
    private const double MinimumSpacing = 2;
    private const double MaximumSpacing = 18;
    private const double VerticalInset = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));

        UIElement[] rows = ParticipatingRows();
        if (rows.Length == 0) return new Size();
        return new Size(rows.Max(child => child.DesiredSize.Width),
            rows.Sum(child => child.DesiredSize.Height) + MinimumSpacing * (rows.Length - 1) + 2 * VerticalInset);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        UIElement[] rows = ParticipatingRows();
        foreach (UIElement child in InternalChildren)
            if (child.Visibility == Visibility.Collapsed) child.Arrange(new Rect());
        if (rows.Length == 0) return finalSize;

        double contentHeight = rows.Sum(child => child.DesiredSize.Height);
        double remaining = Math.Max(0, finalSize.Height - contentHeight);
        int gaps = rows.Length - 1;
        double spacing = gaps == 0 ? 0 : Math.Min(
            Math.Clamp((remaining - 2 * VerticalInset) / gaps, MinimumSpacing, MaximumSpacing), remaining / gaps);
        double y = Math.Max(0, (finalSize.Height - contentHeight - spacing * gaps) / 2);
        foreach (UIElement row in rows)
        {
            row.Arrange(new Rect(0, y, finalSize.Width, row.DesiredSize.Height));
            y += row.DesiredSize.Height + spacing;
        }
        return finalSize;
    }

    private UIElement[] ParticipatingRows() => InternalChildren.Cast<UIElement>()
        .Where(child => child.Visibility != Visibility.Collapsed).ToArray();
}
