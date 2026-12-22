using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Terminus.Core;
using Terminus.Services;
using Terminus.Views;

namespace Terminus.ViewModels;

public enum RowKind { Section, Process, Service }

/// <summary>Une ligne de la liste : en-tête de section, processus (ou groupe d'applis), ou service hébergé.</summary>
public sealed class RowItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public RowKind Kind { get; init; }
    public string Key { get; init; } = "";
    private int _depth;
    public int Depth { get => _depth; set => Set(ref _depth, value); }
    public RowItem? Section { get; set; }

    /// <summary>Processus représentatif (racine du groupe). Null pour les sections et les services.</summary>
    public ProcessSample? Sample { get; set; }
    /// <summary>Tous les processus concernés par une action sur cette ligne (le groupe entier).</summary>
    public List<ProcessSample> Members { get; set; } = new();
    public ServiceEntry? Service { get; set; }
    /// <summary>A search hides a part of this group: <see cref="Members"/> holds only the matches.</summary>
    public bool IsPartial { get; set; }
    /// <summary>What the details panel says about this program (reasons included when it is flagged).</summary>
    public string Advice { get; set; } = "";

    public bool CanExpand { get; set; }
    public bool IsExpanded { get; set; }
    public bool IsGroup => Members.Count > 1;

    // ----- Valeurs numériques pour le tri -----
    public double Cpu, Gpu, DiskBps;
    public long Ram;
    public int NetConnections;
    public Safety Level;

    // ----- Texte affiché (avec notification de changement) -----
    private string _name = "", _secondary = "", _cpuText = "", _gpuText = "", _ramText = "", _diskText = "", _netText = "", _pidText = "";
    private string _publisher = "", _signature = "", _started = "", _path = "", _badge = "", _chevron = "";
    private ImageSource? _icon;
    private Brush _cpuHeat = Brushes.Transparent, _gpuHeat = Brushes.Transparent, _ramHeat = Brushes.Transparent, _diskHeat = Brushes.Transparent, _netHeat = Brushes.Transparent;
    private Brush _badgeBg = Brushes.Transparent, _badgeFg = Brushes.Transparent;
    private bool _anomalous, _protected, _suspect;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Secondary { get => _secondary; set => Set(ref _secondary, value); }
    public string CpuText { get => _cpuText; set => Set(ref _cpuText, value); }
    public string GpuText { get => _gpuText; set => Set(ref _gpuText, value); }
    private string? _gpuTip;
    /// <summary>Détail par moteur du GPU (infobulle de la cellule), ou null.</summary>
    public string? GpuTip { get => _gpuTip; set => Set(ref _gpuTip, value); }
    public string RamText { get => _ramText; set => Set(ref _ramText, value); }
    public string DiskText { get => _diskText; set => Set(ref _diskText, value); }
    public string NetText { get => _netText; set => Set(ref _netText, value); }
    public string PidText { get => _pidText; set => Set(ref _pidText, value); }
    public string PublisherText { get => _publisher; set => Set(ref _publisher, value); }
    public string SignatureText { get => _signature; set => Set(ref _signature, value); }
    public string StartedText { get => _started; set => Set(ref _started, value); }
    public string PathText { get => _path; set => Set(ref _path, value); }
    public string BadgeText { get => _badge; set => Set(ref _badge, value); }
    public string Chevron { get => _chevron; set => Set(ref _chevron, value); }
    public ImageSource? Icon { get => _icon; set => Set(ref _icon, value); }
    public Brush CpuHeat { get => _cpuHeat; set => Set(ref _cpuHeat, value); }
    public Brush GpuHeat { get => _gpuHeat; set => Set(ref _gpuHeat, value); }
    public Brush RamHeat { get => _ramHeat; set => Set(ref _ramHeat, value); }
    public Brush DiskHeat { get => _diskHeat; set => Set(ref _diskHeat, value); }
    public Brush NetHeat { get => _netHeat; set => Set(ref _netHeat, value); }
    public Brush BadgeBackground { get => _badgeBg; set => Set(ref _badgeBg, value); }
    public Brush BadgeForeground { get => _badgeFg; set => Set(ref _badgeFg, value); }
    public bool IsAnomalous { get => _anomalous; set => Set(ref _anomalous, value); }
    /// <summary>Indispensable à Windows : Terminus refuse de le fermer (cadenas + fond bleu).</summary>
    public bool IsProtected { get => _protected; set => Set(ref _protected, value); }
    /// <summary>Processus « chelou » à vérifier (bandeau violet + raisons dans l'infobulle).</summary>
    public bool IsSuspect { get => _suspect; set => Set(ref _suspect, value); }
    public string Tooltip { get; set; } = "";

    private void Set<T>(ref T field, T value, [CallerMemberName] string? prop = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    /// <summary>Force la mise à jour de l'icône quand elle vient d'être chargée en arrière-plan.</summary>
    public void RefreshIcon()
    {
        if (Sample != null) Icon = IconCache.Get(Sample.Path) ?? Icon;
    }

    /// <summary>Read aloud by screen readers for the whole row.</summary>
    public override string ToString() => Kind == RowKind.Service ? Name : $"{Name}, {Loc.T("col.cpu")} {CpuText}, {Loc.T("col.ram")} {RamText}";
}
