using System;
using System.Collections.Generic;

namespace Terminus.Core;

public enum Safety { Critical, Caution, Safe }

/// <summary>
/// Aide à la décision : badge « Système critique / Prudence / Sûr à fermer »
/// et clé de texte (dans Strings.tsv) expliquant le processus.
/// </summary>
public static class ProcessAdvice
{
    // nom (sans .exe) -> (niveau, clé de texte)
    private static readonly Dictionary<string, (Safety Level, string Key)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer"] = (Safety.Caution, "adv.explorer"),
        ["taskhostw"] = (Safety.Caution, "adv.taskhostw"),
        ["sihost"] = (Safety.Caution, "adv.sihost"),
        ["runtimebroker"] = (Safety.Caution, "adv.runtimebroker"),
        ["searchhost"] = (Safety.Caution, "adv.searchhost"),
        ["searchindexer"] = (Safety.Caution, "adv.searchindexer"),
        ["startmenuexperiencehost"] = (Safety.Caution, "adv.startmenu"),
        ["shellexperiencehost"] = (Safety.Caution, "adv.shellexp"),
        ["textinputhost"] = (Safety.Caution, "adv.textinput"),
        ["ctfmon"] = (Safety.Caution, "adv.ctfmon"),
        ["audiodg"] = (Safety.Caution, "adv.audiodg"),
        ["spoolsv"] = (Safety.Caution, "adv.spoolsv"),
        ["wudfhost"] = (Safety.Caution, "adv.wudfhost"),
        ["dllhost"] = (Safety.Caution, "adv.dllhost"),
        ["conhost"] = (Safety.Caution, "adv.conhost"),
        ["msmpeng"] = (Safety.Caution, "adv.msmpeng"),
        ["securityhealthservice"] = (Safety.Caution, "adv.securityhealth"),
        ["applicationframehost"] = (Safety.Caution, "adv.appframehost"),
        ["backgroundtaskhost"] = (Safety.Safe, "adv.backgroundtask"),
        ["widgets"] = (Safety.Safe, "adv.widgets"),
        ["onedrive"] = (Safety.Safe, "adv.onedrive"),
        ["msedgewebview2"] = (Safety.Safe, "adv.webview2"),
        ["phoneexperiencehost"] = (Safety.Safe, "adv.phone"),
        ["yourphone"] = (Safety.Safe, "adv.phone"),
        ["teams"] = (Safety.Safe, "adv.teams"),
        ["svchost"] = (Safety.Critical, "adv.svchost"),
        ["system"] = (Safety.Critical, "adv.system"),
        ["registry"] = (Safety.Critical, "adv.registry"),
        ["smss"] = (Safety.Critical, "adv.smss"),
        ["csrss"] = (Safety.Critical, "adv.csrss"),
        ["wininit"] = (Safety.Critical, "adv.wininit"),
        ["winlogon"] = (Safety.Critical, "adv.winlogon"),
        ["services"] = (Safety.Critical, "adv.services"),
        ["lsass"] = (Safety.Critical, "adv.lsass"),
        ["dwm"] = (Safety.Critical, "adv.dwm"),
        ["fontdrvhost"] = (Safety.Critical, "adv.fontdrvhost"),
        ["terminus"] = (Safety.Critical, "adv.terminus"),
        ["terminustaskmanager"] = (Safety.Critical, "adv.terminus"),
    };

    /// <summary>Évalue un processus. Retourne le niveau et la clé du texte explicatif.</summary>
    public static (Safety Level, string Key) Evaluate(string name, int pid, bool isCriticalFlag, bool hasWindow, bool inWindowsFolder, string? path = null)
    {
        if (ProtectedProcesses.IsProtected(name, pid, isCriticalFlag, path: path))
            return (Safety.Critical, Known.TryGetValue(ProcessIdentity.NormalizeName(name), out var k) ? k.Key : "adv.critical");

        // "Critical" but not protected: a namesake in the wrong place. The text about the real Windows process would vouch for a fake.
        if (Known.TryGetValue(ProcessIdentity.NormalizeName(name), out var known) && known.Level != Safety.Critical) return known;
        if (hasWindow) return (Safety.Safe, "adv.userapp");
        if (inWindowsFolder) return (Safety.Caution, "adv.windowsunknown");
        return (Safety.Caution, "adv.background");
    }
}
