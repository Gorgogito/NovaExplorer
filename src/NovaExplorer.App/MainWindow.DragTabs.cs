using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

// Arrastrar pestañas: reordenar en la barra, soltar en una etiqueta de grupo para agrupar o en un workspace para moverla.
public partial class MainWindow
{
    private const string TabFormat = "NovaExplorer.Tab";
    private Point _dragStart;
    private TabModel? _dragCandidate;

    private void TabStrip_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        // El botón de cerrar no inicia un arrastre.
        for (var d = e.OriginalSource as DependencyObject; d is not null and not ListBoxItem; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        _dragCandidate = FindTabFor((DependencyObject)e.OriginalSource);
        _dragStart = e.GetPosition(TabStrip);
    }

    private void TabStrip_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is not { } tab) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragCandidate = null; return; }
        var p = e.GetPosition(TabStrip);
        if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance * 2 && Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        _dragCandidate = null;
        try { DragDrop.DoDragDrop(TabStrip, new DataObject(TabFormat, tab), DragDropEffects.Move); }
        finally { DropMark.Visibility = Visibility.Collapsed; }
    }

    /// <summary>La pestaña que se arrastra, solo si es de esta ventana (una privada no se mezcla con las demás).</summary>
    private TabModel? Dragged(DragEventArgs e) =>
        e.Data.GetDataPresent(TabFormat) && e.Data.GetData(TabFormat) is TabModel t && _tabs.Contains(t) ? t : null;

    /// <summary>Hueco más cercano al puntero y su posición horizontal en la barra.</summary>
    private (int Slot, double X) SlotAt(Point p)
    {
        var x = 0.0;
        for (var i = 0; i < TabStrip.Items.Count; i++)
        {
            if (TabStrip.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
            var left = c.TranslatePoint(new Point(), TabStrip).X;
            if (p.X < left + c.ActualWidth / 2) return (i, left);
            x = left + c.ActualWidth;
        }
        return (TabStrip.Items.Count, x);
    }

    private void TabStrip_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = Dragged(e) is null ? DragDropEffects.None : DragDropEffects.Move;
        if (e.Effects == DragDropEffects.None) return;
        DropMark.Margin = new Thickness(Math.Clamp(SlotAt(e.GetPosition(TabStrip)).X - 1, 0, Math.Max(0, TabStrip.ActualWidth - 3)), 4, 0, 4);
        DropMark.Visibility = Visibility.Visible;
    }

    private void TabStrip_DragLeave(object sender, DragEventArgs e) => DropMark.Visibility = Visibility.Collapsed;

    private void TabStrip_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        DropMark.Visibility = Visibility.Collapsed;
        if (Dragged(e) is { } tab) DropTab(tab, SlotAt(e.GetPosition(TabStrip)).Slot);
    }

    private void DropTab(TabModel tab, int slot)
    {
        var visible = _tabView.Cast<TabModel>().ToList();
        var from = visible.IndexOf(tab);
        if (from < 0) return;
        var (to, group) = TabDrop.Resolve([.. visible.Select(t => (t.Pinned, t.GroupId))], from, slot);
        if (to == from && group == tab.GroupId) return;
        visible.Remove(tab);
        var old = _tabs.IndexOf(tab);
        // Delante de la que queda a su derecha: las pestañas ocultas de un grupo plegado siguen juntas.
        var target = to < visible.Count ? _tabs.IndexOf(visible[to]) : _tabs.IndexOf(visible[^1]) + 1;
        if (target > old) target--;
        if (target != old) _tabs.Move(old, target);
        if (group != tab.GroupId)
        {
            var previous = tab.GroupId;
            tab.GroupId = group;
            tab.GroupBrush = _groups.FirstOrDefault(g => g.Id == group)?.Brush ?? System.Windows.Media.Brushes.Transparent;
            if (previous is { } p) PruneGroup(p);
        }
        AfterGroupChange();
    }

    private void Target_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = Dragged(e) is null ? DragDropEffects.None : DragDropEffects.Move;
    }

    private void GroupChip_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (Dragged(e) is not { } tab || (sender as FrameworkElement)?.Tag is not GroupModel g || tab.GroupId == g.Id) return;
        SetGroup(tab, g.Id);
        AfterGroupChange();
    }

    private void AcceptTabs(Button workspaceButton, Workspace ws)
    {
        workspaceButton.AllowDrop = true;
        workspaceButton.DragOver += Target_DragOver;
        workspaceButton.Drop += (_, e) =>
        {
            e.Handled = true;
            if (Dragged(e) is { } tab && tab.WorkspaceId != ws.Id) MoveToWorkspace(tab, ws);
        };
    }
}
