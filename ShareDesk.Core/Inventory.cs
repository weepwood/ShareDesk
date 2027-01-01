using System.Globalization;
using System.Text;

namespace ShareDesk.Core;

public enum ShareView { Normal, Online, Paused, System }

public static class Inventory
{
    public static IEnumerable<Entry> Filter(IEnumerable<Entry> source, ShareView view, string query, string machine)
    {
        string text = query.Trim();
        return source.Where(e => view switch {
            ShareView.System => e.SystemShare,
            ShareView.Paused => !e.SystemShare && e.Paused,
            ShareView.Online => !e.SystemShare && e.Current?.State == "Online",
            _ => !e.SystemShare
        }).Where(e =>
            text.Length == 0 ||
            e.Spec.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            e.Spec.Path.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            (text.StartsWith(@"\\", StringComparison.Ordinal) && text.Length > 2 &&
             $@"\\{machine}\{e.Spec.Name}".StartsWith(text.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));
    }

    // The public inventory intentionally excludes ACLs, descriptions, users and recovery data.
    public static string ToCsv(IEnumerable<Entry> rows, string machine)
    {
        var csv = new StringBuilder();
        void Write(params string[] fields) => csv.AppendJoin(',', fields.Select(Quote)).Append("\r\n");
        Write("共享名称", "本地路径", "网络路径", "分类", "状态", "连接数", "连接上限", "共享加密", "目录枚举");
        foreach (var row in rows)
        {
            var s = row.Spec;
            Write(s.Name, s.Path, $@"\\{machine}\{s.Name}", row.SystemShare ? "系统" : "普通",
                row.Status, row.Current?.Users?.ToString(CultureInfo.InvariantCulture) ?? "",
                s.ConcurrentUserLimit == 0 ? "无限制" : s.ConcurrentUserLimit.ToString(CultureInfo.InvariantCulture),
                s.EncryptData ? "启用" : "未启用",
                s.FolderEnumerationMode switch { "AccessBased" => "按访问权限", "Unrestricted" => "不限制", _ => "未知" });
        }
        return csv.ToString();
    }

    private static string Quote(string value)
    {
        // Keep untrusted text in one field and prevent spreadsheet formula interpretation.
        string cell = value.ReplaceLineEndings(" ").Replace('\t', ' ').Replace("\0", "");
        int start = 0;
        while (start < cell.Length && (char.IsWhiteSpace(cell[start]) ||
               char.GetUnicodeCategory(cell[start]) is UnicodeCategory.Control or UnicodeCategory.Format)) start++;
        if (start < cell.Length && "=+-@＝＋－＠".Contains(cell[start])) cell = "'" + cell;
        return "\"" + cell.Replace("\"", "\"\"") + "\"";
    }
}
