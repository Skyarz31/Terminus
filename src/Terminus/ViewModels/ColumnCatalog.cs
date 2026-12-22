using System.Collections.Generic;
using System.Linq;
using Terminus.Core;

namespace Terminus.ViewModels;

/// <summary>Une colonne de la liste. TextPath / HeatPath sont des noms de propriétés de RowItem.</summary>
public sealed record ColumnDef(string Id, string HeaderKey, double Width, bool RightAlign, string TextPath, string? HeatPath = null);

/// <summary>Les colonnes disponibles ; l'utilisateur choisit lesquelles afficher (mode Détaillé).</summary>
public static class ColumnCatalog
{
    public static readonly ColumnDef[] All =
    {
        new("badge", "col.status", 112, false, nameof(RowItem.BadgeText)),
        new("cpu", "col.cpu", 108, true, nameof(RowItem.CpuText), nameof(RowItem.CpuHeat)),
        new("gpu", "col.gpu", 100, true, nameof(RowItem.GpuText), nameof(RowItem.GpuHeat)),
        new("ram", "col.ram", 108, true, nameof(RowItem.RamText), nameof(RowItem.RamHeat)),
        new("disk", "col.disk", 92, true, nameof(RowItem.DiskText), nameof(RowItem.DiskHeat)),
        new("net", "col.net", 72, true, nameof(RowItem.NetText), nameof(RowItem.NetHeat)),
        new("pid", "col.pid", 58, true, nameof(RowItem.PidText)),
        new("publisher", "col.publisher", 160, false, nameof(RowItem.PublisherText)),
        new("signature", "col.signature", 120, false, nameof(RowItem.SignatureText)),
        new("started", "col.started", 130, false, nameof(RowItem.StartedText)),
        new("path", "col.path", 280, false, nameof(RowItem.PathText)),
    };

    /// <summary>Colonnes affichées : en mode Simple seulement CPU, GPU et RAM (+ bouton Fermer ajouté par la vue).</summary>
    /// <param name="width">Width available for the list. Columns that do not fit are left out, the least useful first, instead of being cut.</param>
    public static List<ColumnDef> Active(AppSettings settings, double width = double.PositiveInfinity)
    {
        var chosen = Chosen(settings);
        foreach (string id in DropOrder)
        {
            if (NameMinWidth + chosen.Sum(c => c.Width) <= width) break;
            if (!settings.EffectiveSimple) chosen.RemoveAll(c => c.Id == id);
        }
        return chosen;
    }

    /// <summary>The name keeps at least this width.</summary>
    public const double NameMinWidth = 200;
    private static readonly string[] DropOrder = { "path", "signature", "started", "publisher", "badge", "pid", "net", "disk", "gpu" };

    private static List<ColumnDef> Chosen(AppSettings settings)
    {
        if (settings.EffectiveSimple) return All.Where(c => c.Id is "cpu" or "gpu" or "ram").ToList();
        return All.Where(c => settings.Columns.Contains(c.Id)).ToList();
    }
}
