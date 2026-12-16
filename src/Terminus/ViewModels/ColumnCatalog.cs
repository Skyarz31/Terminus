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
        new("cpu", "col.cpu", 132, true, nameof(RowItem.CpuText), nameof(RowItem.CpuHeat)),
        new("gpu", "col.gpu", 112, true, nameof(RowItem.GpuText), nameof(RowItem.GpuHeat)),
        new("ram", "col.ram", 112, true, nameof(RowItem.RamText), nameof(RowItem.RamHeat)),
        new("disk", "col.disk", 96, true, nameof(RowItem.DiskText), nameof(RowItem.DiskHeat)),
        new("net", "col.net", 84, true, nameof(RowItem.NetText), nameof(RowItem.NetHeat)),
        new("pid", "col.pid", 64, true, nameof(RowItem.PidText)),
        new("publisher", "col.publisher", 170, false, nameof(RowItem.PublisherText)),
        new("signature", "col.signature", 120, false, nameof(RowItem.SignatureText)),
        new("started", "col.started", 130, false, nameof(RowItem.StartedText)),
        new("path", "col.path", 280, false, nameof(RowItem.PathText)),
    };

    /// <summary>Colonnes affichées : en mode Simple seulement CPU, GPU et RAM (+ bouton Fermer ajouté par la vue).</summary>
    public static List<ColumnDef> Active(AppSettings settings)
    {
        if (settings.EffectiveSimple) return All.Where(c => c.Id is "cpu" or "gpu" or "ram").ToList();
        return All.Where(c => settings.Columns.Contains(c.Id)).ToList();
    }
}
