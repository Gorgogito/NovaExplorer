namespace NovaExplorer.Core.Services;

/// <summary>Reglas al soltar una pestaña arrastrada en la barra.</summary>
public static class TabDrop
{
    /// <summary>
    /// <paramref name="slot"/> es el hueco donde se suelta (0 = antes de la primera visible). Devuelve la posición final entre las
    /// visibles y el grupo resultante: las fijadas no se mezclan con las demás; entre dos del mismo grupo entra en él; junto a su
    /// grupo se queda; lejos de él, sale.
    /// </summary>
    public static (int Index, long? Group) Resolve(IReadOnlyList<(bool Pinned, long? Group)> tabs, int from, int slot)
    {
        var me = tabs[from];
        var pinned = tabs.Count(t => t.Pinned);
        slot = me.Pinned ? Math.Clamp(slot, 0, pinned) : Math.Clamp(slot, pinned, tabs.Count);
        var to = slot > from ? slot - 1 : slot;
        if (to == from || me.Pinned) return (to, me.Group);
        var others = tabs.Where((_, i) => i != from).ToList();
        var left = to > 0 ? others[to - 1].Group : null;
        var right = to < others.Count ? others[to].Group : null;
        if (left is not null && left == right) return (to, left);
        return (to, me.Group is not null && (me.Group == left || me.Group == right) ? me.Group : null);
    }
}
