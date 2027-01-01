using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace ShareDesk.Core;

public sealed record Settings(
    string Name, string Path, string Sddl, string Description = "",
    bool EncryptData = true, string CachingMode = "Manual",
    string FolderEnumerationMode = "AccessBased", uint ConcurrentUserLimit = 0,
    bool? CompressData = null, string? LeasingMode = null,
    bool? DirectoryHandleLeasing = null, bool? IsolatedTransport = null);

public sealed record Live(Settings Spec, string State = "Online", uint? Users = 0,
                          bool Special = false, string Restriction = "");
public enum Stage { Stopping, Stopped, Starting, Restored }
public sealed record Snapshot(Settings Spec, string FolderId, Stage Stage, DateTimeOffset Time, int Version = 1);
public sealed record Entry(Settings Spec, Live? Current, Snapshot? Backup, string Reason)
{
    public bool Paused => Current is null;
    public bool SystemShare => Current?.Special == true || Rules.Reserved(Spec.Name);
    public string Status => Paused ? "已关闭" : Current?.State == "Online" ? "已开启" : "异常";
    public bool Allowed => Reason.Length == 0;
}

public static class Rules
{
    public static bool Same(string a, string b) => StringComparer.OrdinalIgnoreCase.Equals(a, b);
    public static bool Reserved(string name) =>
        Regex.IsMatch(name, @"^(?:[a-z]\$|ADMIN\$|IPC\$|PRINT\$|FAX\$|NETLOGON|SYSVOL|CLUSTERSTORAGE\$|VSS\$)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static string Invalid(Settings s)
    {
        if (Reserved(s.Name)) return "Windows 保留共享，仅供查看。";
        if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 80 ||
            s.Name.Trim() != s.Name || s.Name.EndsWith('.') || s.Name.Any(char.IsControl) ||
            s.Name.IndexOfAny("\"/\\[]:|<>+=;,?*".ToCharArray()) >= 0)
            return "共享名应为 1–80 个字符，不含路径分隔符、通配符、首尾空格或末尾的点。";
        if (!Regex.IsMatch(s.Path, @"^[a-zA-Z]:\\[^\\]") || s.Path.Contains('/') ||
            s.Path[2..].Contains(':') || s.Path.Split('\\').Any(x => x is "." or ".." || x.EndsWith('.') || x.EndsWith(' ')))
            return "只管理本机盘符下的文件夹，拒绝根目录和路径别名。";
        if (s.CachingMode is not ("None" or "Manual" or "Documents" or "Programs" or "BranchCache") ||
            s.FolderEnumerationMode is not ("AccessBased" or "Unrestricted") ||
            s.LeasingMode is not (null or "Full" or "Shared" or "None") || s.Description.Length > 256)
            return "共享选项无法完整还原，已限制为只读。";
        try
        {
            var sd = new RawSecurityDescriptor(s.Sddl);
            if (sd.DiscretionaryAcl is null || !sd.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclPresent))
                return "共享缺少明确的访问控制列表，无法安全恢复。";
        }
        catch (Exception) { return "无法读取有效的共享权限，请使用管理员模式重新检查。"; }
        return "";
    }

    public static void Valid(Settings s)
    {
        var reason = Invalid(s);
        Require(reason.Length == 0, reason);
    }

    public static string Block(Live share)
    {
        if (share.Special || Reserved(share.Spec.Name)) return "Windows 管理共享受保护，仅供查看。";
        if (share.Restriction.Length != 0) return share.Restriction;
        if (share.State != "Online") return "系统报告此共享不在线，暂不可操作。";
        if (share.Users is null) return "无法确认连接数，已阻止关闭。";
        if (share.Users > 0) return $"当前有 {share.Users} 个连接。请保存文件并断开网络映射后刷新。仅关闭文件可能仍保留连接。";
        return Invalid(share.Spec);
    }

    public static string Rights(string sddl)
    {
        try
        {
            var dacl = new RawSecurityDescriptor(sddl).DiscretionaryAcl;
            if (dacl is null) return "权限信息不可用";
            var lines = new List<string>();
            foreach (GenericAce ace in dacl)
            {
                if (ace is not QualifiedAce q) { lines.Add(ace.AceType.ToString()); continue; }
                var user = q.SecurityIdentifier.Value;
                try { user = q.SecurityIdentifier.Translate(typeof(NTAccount)).Value; } catch (Exception) { }
                var permission = q.AccessMask switch {
                    0x1f01ff => "完全控制", 0x1301bf => "更改", 0x1200a9 => "读取", _ => $"0x{q.AccessMask:X}" };
                string type = q.AceQualifier switch { AceQualifier.AccessDenied => "拒绝", AceQualifier.AccessAllowed => "允许", _ => q.AceQualifier.ToString() };
                lines.Add($"{user}    {type} · {permission}");
            }
            return lines.Count == 0 ? "访问控制列表为空" : string.Join(Environment.NewLine, lines);
        }
        catch (Exception) { return "无法读取共享权限"; }
    }

    public static Settings NewShare(string name, string folder, string account, bool change, bool encrypt)
    {
        Require(!string.IsNullOrWhiteSpace(account) && account.Contains('\\'), @"请输入 计算机名\用户 或 域\用户。");
        SecurityIdentifier sid;
        try { sid = (SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier)); }
        catch (Exception) { throw new InvalidOperationException("Windows 无法解析此账户，请检查账户名和域连接。"); }
        Require(sid.IsAccountSid() && sid.Value.StartsWith("S-1-5-21-", StringComparison.Ordinal),
                "请选择本机或域账户，不允许 Everyone 等通用主体。");
        var acl = $"D:(A;;{(change ? "0x1301bf" : "0x1200a9")};;;{sid.Value})";
        var spec = new Settings(name, folder, acl, EncryptData: encrypt);
        Valid(spec);
        return spec;
    }

    public static bool Equivalent(Settings expected, Settings actual)
    {
        // Newly created shares use OS defaults for optional settings that were not specified.
        var normalized = actual with {
            Sddl = expected.Sddl, Path = expected.Path, Name = expected.Name,
            CompressData = expected.CompressData is null ? null : actual.CompressData,
            LeasingMode = expected.LeasingMode is null ? null : actual.LeasingMode,
            DirectoryHandleLeasing = expected.DirectoryHandleLeasing is null ? null : actual.DirectoryHandleLeasing,
            IsolatedTransport = expected.IsolatedTransport is null ? null : actual.IsolatedTransport
        };
        if (!Same(expected.Path.TrimEnd('\\'), actual.Path.TrimEnd('\\')) ||
            !Same(expected.Name, actual.Name) || normalized != expected) return false;
        if (expected.Sddl == actual.Sddl) return true;
        try
        {
            var a = new RawSecurityDescriptor(expected.Sddl);
            var b = new RawSecurityDescriptor(actual.Sddl);
            return a.GetSddlForm(AccessControlSections.Access) == b.GetSddlForm(AccessControlSections.Access)
                && (a.Owner is null || a.Owner == b.Owner) && (a.Group is null || a.Group == b.Group)
                && a.GetSddlForm(AccessControlSections.Audit) == b.GetSddlForm(AccessControlSections.Audit);
        }
        catch (Exception) { return false; }
    }

    public static IReadOnlyList<Entry> Merge(IReadOnlyList<Live> live, IReadOnlyList<Snapshot> backups)
    {
        var result = new List<Entry>();
        var records = backups.ToDictionary(b => b.Spec.Name, StringComparer.OrdinalIgnoreCase);
        var groups = live.ToLookup(l => l.Spec.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var l in live)
        {
            records.TryGetValue(l.Spec.Name, out var b);
            var reason = Block(l);
            if (groups[l.Spec.Name].Count() > 1) reason = "多个作用域中存在同名共享，仅供查看。";
            if (b is { Stage: not Stage.Restored } && !Equivalent(b.Spec, l.Spec))
                reason = "当前共享和已保存的同名配置冲突，请由管理员核对，程序不会覆盖。";
            result.Add(new(l.Spec, l, b, reason));
        }
        foreach (var b in backups.Where(b => b.Stage != Stage.Restored && !groups.Contains(b.Spec.Name)))
            result.Add(new(b.Spec, null, b, Invalid(b.Spec)));
        return result.OrderBy(x => x.SystemShare).ThenBy(x => x.Paused).ThenBy(x => x.Spec.Name).ToList();
    }

    public static bool Related(string a, string b)
    {
        var x = a.TrimEnd('\\') + "\\";
        var y = b.TrimEnd('\\') + "\\";
        return x.StartsWith(y, StringComparison.OrdinalIgnoreCase) || y.StartsWith(x, StringComparison.OrdinalIgnoreCase);
    }
}
