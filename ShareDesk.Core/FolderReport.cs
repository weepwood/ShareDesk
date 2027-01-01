namespace ShareDesk.Core;

public sealed record ShareRoute(string Relation, string Name, string Path, string Network, string Status);
public sealed record OpenItem(string Path, string Client, string Account);

public static class FolderReport
{
    public static string Normalize(string input)
    {
        var path = input.Trim().Replace('/', '\\');
        Rules.Require(path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1..3] == @":\" &&
            path[3..].IndexOfAny([':', '*', '?', '"', '<', '>', '|']) < 0 &&
            !path.Split('\\').Any(p => p.EndsWith(' ') || p.EndsWith('.')),
            @"请输入本地绝对路径，例如 D:\团队\资料。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static bool Contains(string root, string path) =>
        path.TrimEnd('\\').Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    public static ShareRoute[] Routes(IEnumerable<Entry> entries, string folder, string machine)
    {
        string target = Normalize(folder);
        var result = new List<ShareRoute>();
        foreach (var entry in entries.Where(x => !x.Paused && !x.SystemShare))
        {
            var spec = entry.Spec;
            if (string.IsNullOrWhiteSpace(spec.Path) || !Rules.Related(target, spec.Path)) continue;
            string root = spec.Path.TrimEnd('\\');
            bool same = Rules.Same(root, target.TrimEnd('\\'));
            bool parent = !same && Contains(root, target);
            var unc = $@"\\{machine}\{spec.Name}" + (parent ? target[root.Length..] : "");
            result.Add(new(same ? "本目录" : parent ? "上级目录" : "子目录", spec.Name, spec.Path, unc, entry.Status));
        }
        return result.OrderBy(x => x.Relation switch { "本目录" => 0, "上级目录" => 1, _ => 2 })
                     .ThenBy(x => x.Name).ToArray();
    }
}
