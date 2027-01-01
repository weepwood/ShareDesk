using Microsoft.Win32;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace ShareDesk.Core;

public sealed class RegistryVault : IVault
{
    private const string Root = @"SOFTWARE\ShareDesk.Local.v1";
    private static RegistryKey Writable()
    {
        var acl = new RegistrySecurity();
        acl.SetSecurityDescriptorSddlForm("D:P(A;;KA;;;SY)(A;;KA;;;BA)", AccessControlSections.Access);
        using var root = Registry.LocalMachine.CreateSubKey(Root, RegistryKeyPermissionCheck.ReadWriteSubTree,
                                                             RegistryOptions.None, acl);
        CheckAccess(root);
        return Registry.LocalMachine.OpenSubKey(Root, true) ?? throw new IOException("无法打开机器级配置。");
    }

    private static void CheckAccess(RegistryKey root)
    {
        var acl = root.GetAccessControl(AccessControlSections.Access);
        ValidatePermissions(acl);
    }

    internal static void ValidatePermissions(RegistrySecurity acl)
    {
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<RegistryAccessRule>().ToList();
        Rules.Require(acl.AreAccessRulesProtected && rules.Count == 2 &&
            rules.All(r => r.AccessControlType == AccessControlType.Allow && r.RegistryRights == RegistryRights.FullControl) &&
            rules.Any(r => r.IdentityReference.Value == "S-1-5-18") &&
            rules.Any(r => r.IdentityReference.Value == "S-1-5-32-544"), "配置存储权限不符合要求，请管理员核对注册表 ACL。");
    }

    public IReadOnlyList<Snapshot> Read()
    {
        using var root = Registry.LocalMachine.OpenSubKey(Root);
        if (root is null) return [];
        CheckAccess(root);
        var list = new List<Snapshot>();
        foreach (string key in root.GetValueNames().Where(k => k.StartsWith("share.", StringComparison.Ordinal)))
        {
            var data = root.GetValue(key) as string ?? "";
            var item = JsonSerializer.Deserialize<Snapshot>(data);
            if (item is not { Version: 1 } || item.Spec == null || !Rules.Same(key, "share." + item.Spec.Name)
                || string.IsNullOrWhiteSpace(item.FolderId) || !Enum.IsDefined(item.Stage))
                throw new InvalidDataException("恢复记录版本或内容无效，已停止操作。");
            list.Add(item);
        }
        return list;
    }

    public ClosePlan[] Plans()
    {
        using var root = Registry.LocalMachine.OpenSubKey(Root);
        if (root == null) return [];
        CheckAccess(root);
        return JsonSerializer.Deserialize<ClosePlan[]>((string?)root.GetValue("timers") ?? "[]")
            ?? throw new InvalidDataException("关闭计划无效。");
    }

    public void SavePlans(ClosePlan[] plans)
    {
        using var root = Writable();
        root.SetValue("timers", JsonSerializer.Serialize(plans), RegistryValueKind.String);
        root.Flush();
    }

    public void Save(Snapshot entry)
    {
        using var root = Writable();
        root.SetValue("share." + entry.Spec.Name, JsonSerializer.Serialize(entry), RegistryValueKind.String);
        root.Flush();
    }

    public void Log(string action, string name, string result)
    {
        using var root = Writable();
        using var identity = WindowsIdentity.GetCurrent();
        string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}    {identity.Name}    {action}   {name}    {result}";
        string[] prior = root.GetValue("recent") as string[] ?? [];
        root.SetValue("recent", prior.Prepend(line.ReplaceLineEndings(" ")).Take(200).ToArray(), RegistryValueKind.MultiString);
        root.Flush();
    }

    public IReadOnlyList<string> History()
    {
        using var root = Registry.LocalMachine.OpenSubKey(Root);
        return root?.GetValue("recent") as string[] ?? [];
    }
}
