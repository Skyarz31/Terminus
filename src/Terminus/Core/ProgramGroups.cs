using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Terminus.Core;

/// <summary>One process of a set about to be closed (just what the grouping rules need).</summary>
public sealed record GroupMember(int Pid, int ParentPid, string Name, string Path, bool HasWindow, DateTime StartUtc = default);

/// <summary>
/// "Closing this row also closes other programs": a group of the list holds the program and everything it started.
/// Browser helpers are part of the browser; a terminal, a game or an editor started from it is another program,
/// and must be announced before it is closed. Pure logic, no Windows access.
/// </summary>
public static class ProgramGroups
{
    // Windows helpers that come with any program and mean nothing to the user.
    private static readonly HashSet<string> Plumbing = new(StringComparer.OrdinalIgnoreCase)
    {
        "conhost", "openconsole", "werfault", "crashpad_handler", "msedgewebview2", "crashhelper",
    };

    /// <summary>Names (as shown in Windows) with their number of processes, the most numerous first.</summary>
    public static List<(string Name, int Count)> Summary(IEnumerable<string> names) =>
        names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Select(g => (g.First(), g.Count()))
            .OrderByDescending(g => g.Item2).ThenBy(g => g.Item1, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>True when the set holds a program that is not a simple part of the one that started it.</summary>
    public static bool HasOtherPrograms(IReadOnlyCollection<GroupMember> set)
    {
        var byPid = new Dictionary<int, GroupMember>();
        foreach (var m in set) byPid[m.Pid] = m;
        return set.Any(m => IsOtherProgram(m, RootOf(m, byPid)));
    }

    /// <summary>The topmost ancestor inside the set. The process itself when nothing in the set started it.</summary>
    private static GroupMember RootOf(GroupMember m, Dictionary<int, GroupMember> byPid)
    {
        for (int guard = 0; guard < 64; guard++)
        {
            if (!byPid.TryGetValue(m.ParentPid, out var parent) || parent.Pid == m.Pid) break;
            // A reused parent PID: a child cannot be older than its parent.
            if (parent.StartUtc != default && m.StartUtc != default && m.StartUtc < parent.StartUtc) break;
            m = parent;
        }
        return m;
    }

    internal static bool IsOtherProgram(GroupMember m, GroupMember root)
    {
        if (m.Pid == root.Pid) return false;
        string name = ProcessIdentity.NormalizeName(m.Name), main = ProcessIdentity.NormalizeName(root.Name);
        if (name.Equals(main, StringComparison.OrdinalIgnoreCase) || Plumbing.Contains(name)) return false;
        // steam → steamwebhelper, Discord → DiscordHelper: same family.
        if (SameFamily(name, main)) return false;
        // A background helper installed with the program is part of it; the same thing with its own window is not (a game under Steam's folder).
        return m.HasWindow || !SameFolder(m.Path, root.Path);
    }

    private static bool SameFamily(string a, string b)
    {
        string shorter = a.Length <= b.Length ? a : b, longer = a.Length <= b.Length ? b : a;
        return shorter.Length >= 4 && longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameFolder(string path, string rootPath)
    {
        if (path.Length == 0 || rootPath.Length == 0) return false;
        string? folder = Path.GetDirectoryName(rootPath);
        // Windows\System32 is everybody's folder, not one program's.
        if (string.IsNullOrEmpty(folder) || folder.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase)
            || folder.EndsWith(@"\Windows", StringComparison.OrdinalIgnoreCase)) return false;
        return path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
