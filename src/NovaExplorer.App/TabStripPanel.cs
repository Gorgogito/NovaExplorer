using System.Windows;
using System.Windows.Controls;

namespace NovaExplorer.App;

/// <summary>
/// Panel horizontal de pestañas: las normales se encogen (de 210 a 48 px) para que quepan todas;
/// las fijadas mantienen 40 px. Así nunca quedan pestañas fuera de la vista.
/// </summary>
public sealed class TabStripPanel : Panel
{
    private const double MaxTab = 210, MinTab = 48, PinnedWidth = 40, Gap = 2;

    private static bool IsPinned(UIElement e) => e is FrameworkElement { DataContext: TabModel { Pinned: true } };

    private double NormalWidth(double available)
    {
        int pinned = 0, normal = 0;
        foreach (UIElement c in InternalChildren) { if (IsPinned(c)) pinned++; else normal++; }
        if (normal == 0) return MaxTab;
        double free = available - pinned * (PinnedWidth + Gap) - normal * Gap;
        return Math.Clamp(free / normal, MinTab, MaxTab);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double viewport = ItemsControl.GetItemsOwner(this) is { ActualWidth: > 0 } owner ? owner.ActualWidth : availableSize.Width;
        double w = NormalWidth(double.IsInfinity(viewport) ? 1200 : viewport);
        double total = 0, h = 0;
        foreach (UIElement c in InternalChildren)
        {
            double cw = IsPinned(c) ? PinnedWidth : w;
            c.Measure(new Size(cw, availableSize.Height));
            total += cw + Gap;
            h = Math.Max(h, c.DesiredSize.Height);
        }
        return new Size(total, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double viewport = ItemsControl.GetItemsOwner(this) is { ActualWidth: > 0 } owner ? owner.ActualWidth : finalSize.Width;
        double w = NormalWidth(viewport), x = 0;
        foreach (UIElement c in InternalChildren)
        {
            double cw = IsPinned(c) ? PinnedWidth : w;
            c.Arrange(new Rect(x, 0, cw, finalSize.Height));
            x += cw + Gap;
        }
        return finalSize;
    }
}
