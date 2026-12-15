using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Terminus.Core;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>Fenêtre « Infos du processus » : nom, PID, chemin, éditeur, signature, RAM, CPU...</summary>
public partial class InfoWindow
{
    private readonly ProcessSample _p;
    private int _row;

    public InfoWindow(ProcessSample p)
    {
        InitializeComponent();
        _p = p;
        Title = Loc.T("info.title");
        CloseButton.Content = Loc.T("common.close");
        SearchButton.Content = Loc.T("info.searchonline");

        var meta = FileMetadata.GetNow(p.Path);
        string friendly = meta.Description.Length > 0 ? meta.Description : IdentityName(p.Name);
        NameText.Text = friendly;
        SubText.Text = UiMode.Expert ? $"{p.Name}  ·  PID {p.Pid}" : p.Name;
        IconImage.Source = IconCache.GetNow(p.Path);

        var (level, key) = ProcessAdvice.Evaluate(p.Name, p.Pid, p.IsCritical, p.HasWindow, p.InWindowsFolder, p.Path);
        BadgeBox.Background = Badges.Background(level);
        BadgeText.Foreground = Badges.Foreground(level);
        BadgeText.Text = Badges.Label(level) + " — " + Loc.T(key);

        AddRow(Loc.T("info.path"), p.Path.Length > 0 ? p.Path : Loc.T("info.unavailable"));
        string publisher = meta.Publisher.Length > 0 ? meta.Publisher : meta.Company;
        AddRow(Loc.T("info.publisher"), publisher.Length > 0 ? publisher : "—");
        AddRow(Loc.T("info.signature"), meta.Signature switch
        {
            SignatureState.Valid => Loc.T("sig.valid"),
            SignatureState.Invalid => Loc.T("sig.invalid"),
            SignatureState.Unsigned => Loc.T("sig.unsigned"),
            _ => "—",
        });
        AddRow(Loc.T("info.ram"), $"{Format.Bytes(p.WorkingSet)}  ({Loc.T("info.private")} {Format.Bytes(p.PrivateBytes)})");
        AddRow(Loc.T("info.cpu"), Format.Percent(p.Cpu));
        AddRow(Loc.T("info.started"), p.StartTimeUtc == default ? "—" : p.StartTimeUtc.ToLocalTime().ToString("g"));
        if (p.AccessDenied) AddRow(Loc.T("info.access"), Loc.T("info.accessdenied"));

        // Détails techniques : réservés au mode expert (jeton, ligne de commande lus en arrière-plan).
        if (!UiMode.Expert) return;
        AddRow(Loc.T("info.handles"), $"{p.Handles}  ·  {p.Threads} {Loc.T("info.threads")}");
        AddRow(Loc.T("info.priority"), PriorityText(ProcessActions.GetPriority(p.Pid)));
        var userBlock = AddRow(Loc.T("info.user"), "…");
        var integrityBlock = AddRow(Loc.T("info.integrity"), "…");
        var cmdBlock = AddRow(Loc.T("info.cmdline"), "…");
        Task.Run(() => ProcessDetailsReader.Read(p.Pid)).ContinueWith(t =>
        {
            var d = t.Result;
            userBlock.Text = d.User;
            integrityBlock.Text = d.Integrity + (d.Elevated ? " — " + Loc.T("info.elevated") : "");
            cmdBlock.Text = d.CommandLine.Length > 0 ? d.CommandLine : "—";
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static string IdentityName(string exe) => ProcessIdentity.NormalizeName(exe);

    public static string PriorityText(PriorityLevel p) => p switch
    {
        PriorityLevel.Idle => Loc.T("prio.idle"),
        PriorityLevel.BelowNormal => Loc.T("prio.below"),
        PriorityLevel.Normal => Loc.T("prio.normal"),
        PriorityLevel.AboveNormal => Loc.T("prio.above"),
        PriorityLevel.High => Loc.T("prio.high"),
        _ => "—",
    };

    private TextBlock AddRow(string label, string value)
    {
        Rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new TextBlock { Text = label, Foreground = Skin.Muted, Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Top };
        var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        Grid.SetRow(l, _row); Grid.SetColumn(l, 0);
        Grid.SetRow(v, _row); Grid.SetColumn(v, 1);
        Rows.Children.Add(l);
        Rows.Children.Add(v);
        _row++;
        return v;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Ouvre le navigateur uniquement sur clic de l'utilisateur, avec le seul nom du programme.</summary>
    private void OnSearch(object sender, RoutedEventArgs e)
    {
        try
        {
            string url = "https://duckduckgo.com/?q=" + Uri.EscapeDataString(_p.Name + " process");
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }
}
