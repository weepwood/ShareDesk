using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace ShareDesk.Core;

public sealed record ClosePlan(Settings Spec, string FolderId, DateTimeOffset Due);
public sealed record SavedShare(Settings Spec, string FolderId, bool Paused);
public sealed record Archive(int Version, string Computer, bool Demo, DateTimeOffset Created, SavedShare[] Shares);
public sealed record Result(string Name, string Message, bool Success);

public static class Permissions
{
    public static string Change(string original, string account, int level)
    {
        Rules.Require(level is >= 0 and <= 3, "请选择权限。");
        var sid = account.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
            ? new SecurityIdentifier(account)
            : (SecurityIdentifier)new NTAccount(account.Trim()).Translate(typeof(SecurityIdentifier));
        var sd = new RawSecurityDescriptor(original);
        var acl = sd.DiscretionaryAcl ?? throw new InvalidOperationException("缺少 ACL。");
        bool found = false;
        for (int i = acl.Count - 1; i >= 0; i--)
        {
            if (acl[i] is not QualifiedAce ace || ace.SecurityIdentifier != sid) continue;
            if (ace.AceQualifier == AceQualifier.AccessDenied) continue;
            Rules.Require(ace is CommonAce && !ace.IsCallback && ace.AceFlags == AceFlags.None &&
                ace.AceQualifier == AceQualifier.AccessAllowed, "此账户包含复杂权限，请通过系统工具管理。");
            acl.RemoveAce(i);
            found = true;
        }
        if (level > 0)
        {
            Rules.Require(found || sid.Value.StartsWith("S-1-5-21-", StringComparison.Ordinal),
                "新增授权仅允许本机或域账户和组。");
            int mask = level switch { 1 => 0x1200a9, 2 => 0x1301bf, _ => 0x1f01ff };
            int index = 0;
            while (index < acl.Count && !acl[index].IsInherited) index++;
            acl.InsertAce(index, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, mask, sid, false, null));
        }
        else Rules.Require(found, "没有该账户的显式允许项。");
        Rules.Require(acl.OfType<QualifiedAce>().Any(a => a.AceQualifier == AceQualifier.AccessAllowed),
            "不能移除最后一条允许权限。");
        return sd.GetSddlForm(AccessControlSections.All);
    }
}

public sealed partial class ShareManager
{
    public static Result[] Each<T>(IEnumerable<T> selection, Func<T,string> name, Action<T> action)
    {
        var results = new List<Result>();
        foreach (var row in selection)
        {
            try { action(row); results.Add(new(name(row), "完成", true)); }
            catch (Exception ex) { results.Add(new(name(row), ex.Message, false)); }
        }
        return results.ToArray();
    }

    public Result[] Batch(IEnumerable<Entry> entries, bool restore) =>
        Each(entries, e => e.Spec.Name, e => {
            Rules.Require(e.Paused == restore, "状态不适用，跳过。");
            Rules.Require(e.Allowed, e.Reason);
            if (restore) Restore(e); else Disable(e);
        });

    private Entry Current(Settings s)
    {
        var matches = List().Where(x => Rules.Same(x.Spec.Name, s.Name)).ToArray();
        Rules.Require(matches.Length == 1 && !matches[0].Paused && matches[0].Spec == s, "共享已变化，请刷新。");
        Rules.Require(matches[0].Allowed, matches[0].Reason);
        return matches[0];
    }

    public void EditAccess(Entry entry, string descriptor) => Modify("修改权限", entry.Spec, () => {
        Rules.Require(!entry.Paused, "请先恢复共享。");
        UpdateAcl(entry.Spec, descriptor);
    });

    private void UpdateAcl(Settings before, string descriptor)
    {
        var expected = before with { Sddl = descriptor };
        Rules.Valid(expected);
        var live = Current(before);
        Rules.Require(live.Backup == null || live.Backup.Stage == Stage.Restored, "存在未完成的恢复记录，请先核对。");
        ClearPlan(before.Name);
        provider.Edit(before, descriptor);
        var actual = provider.List().Single(x => Rules.Same(x.Spec.Name, before.Name));
        Rules.Require(Rules.Equivalent(expected, actual.Spec), "权限已提交但回读不一致，请立即核对。");
    }

    public ClosePlan[] Plans() => canWrite ? vault.Plans() : [];
    private void ClearPlan(string name)
    {
        var plans = vault.Plans();
        var keep = plans.Where(p => !Rules.Same(p.Spec.Name, name)).ToArray();
        if (keep.Length != plans.Length) vault.SavePlans(keep);
    }

    public void Schedule(Entry entry, DateTimeOffset due) => Modify("定时关闭 " + due.ToLocalTime().ToString("g"), entry.Spec, () => {
        Rules.Require(!entry.Paused && due > DateTimeOffset.Now, "仅可为已开启共享设置未来时间。");
        Current(entry.Spec);
        using var folder = open(entry.Spec.Path);
        var keep = vault.Plans().Where(p => !Rules.Same(p.Spec.Name, entry.Spec.Name));
        vault.SavePlans(keep.Append(new ClosePlan(entry.Spec, folder.Id, due)).ToArray());
    });

    public void Cancel(ClosePlan plan) => Modify("取消定时", plan.Spec, () => {
        Rules.Require(vault.Plans().Contains(plan), "计划已变化。");
        ClearPlan(plan.Spec.Name);
    });

    public Result[] RunDue(DateTimeOffset now) =>
        Each(Plans().Where(p => p.Due <= now), p => p.Spec.Name, p =>
            Modify("定时关闭", p.Spec, () => {
                Rules.Require(vault.Plans().Contains(p), "计划已取消或执行。");
                ClearPlan(p.Spec.Name);
                Rules.Require(now - p.Due <= TimeSpan.FromMinutes(5), "逾期超过 5 分钟，已跳过。");
                Stop(p.Spec, p.FolderId);
            }));

    public byte[] Backup(IEnumerable<Entry> selection)
    {
        Rules.Require(canWrite, "需要管理员权限。");
        var current = List();
        var saved = new List<SavedShare>();
        foreach (var row in selection)
        {
            var s = row.Spec;
            Rules.Valid(s);
            var actual = current.Single(x => Rules.Same(x.Spec.Name, s.Name));
            Rules.Require(actual.Spec == s && actual.Paused == row.Paused && !actual.SystemShare &&
                (actual.Current == null || (actual.Current.Restriction.Length == 0 && actual.Current.State == "Online")),
                s.Name + " 已变化或不支持备份。");
            using var folder = open(s.Path);
            Rules.Require(!row.Paused || actual.Backup?.FolderId == folder.Id, "原目录身份变化。");
            saved.Add(new(s, folder.Id, row.Paused));
        }
        Rules.Require(saved.Count > 0, "未选择共享。");
        var data = new Archive(1, Environment.MachineName, demo, DateTimeOffset.UtcNow, saved.ToArray());
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(data), "ShareDesk-v1"u8.ToArray(), DataProtectionScope.CurrentUser);
        Rules.Require(bytes.Length <= 16777216, "备份超过 16 MiB，请分批备份。");
        return bytes;
    }

    public Archive Decode(byte[] bytes)
    {
        Rules.Require(canWrite && bytes.Length is > 0 and <= 16777216, "无权限或备份大小不正确。");
        var raw = ProtectedData.Unprotect(bytes, "ShareDesk-v1"u8.ToArray(), DataProtectionScope.CurrentUser);
        var data = JsonSerializer.Deserialize<Archive>(raw) ?? throw new InvalidDataException("备份为空。");
        Rules.Require(data.Version == 1 && data.Computer == Environment.MachineName && data.Demo == demo &&
            data.Shares.Length > 0 && data.Shares.DistinctBy(x => x.Spec.Name, StringComparer.OrdinalIgnoreCase).Count() == data.Shares.Length,
            "备份版本、计算机、模式或共享名不匹配。");
        foreach (var item in data.Shares) Rules.Valid(item.Spec);
        return data;
    }

    public void Import(SavedShare item) => Modify("还原备份", item.Spec, () => {
        var s = item.Spec;
        using var folder = open(s.Path);
        Rules.Require(folder.Id == item.FolderId, "目录身份已变化。");
        var actual = List().SingleOrDefault(e => Rules.Same(e.Spec.Name, s.Name));
        if (actual != null && !actual.Paused)
        {
            Rules.Require(!item.Paused && !actual.SystemShare && actual.Spec with { Sddl = s.Sddl } == s,
                "在线同名共享冲突，未覆盖。");
            if (!Rules.Equivalent(s, actual.Spec)) UpdateAcl(actual.Spec, s.Sddl);
            return;
        }
        Rules.Require(actual == null || (actual.Backup?.FolderId == folder.Id && actual.Spec == s),
            "已关闭的同名快照冲突，未覆盖。");
        var snapshot = new Snapshot(s, folder.Id, Stage.Stopped, DateTimeOffset.UtcNow);
        vault.Save(snapshot);
        if (item.Paused) return;
        PublishAndVerify(s);
        vault.Save(snapshot with { Stage = Stage.Restored });
    });
}
