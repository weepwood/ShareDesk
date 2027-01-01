namespace ShareDesk.Core;

public interface IShareProvider
{
    IReadOnlyList<Live> List();
    void Remove(Settings spec);
    void Create(Settings spec);
    void Edit(Settings before, string descriptor);
}
public interface IVault
{
    IReadOnlyList<Snapshot> Read();
    void Save(Snapshot entry);
    void Log(string action, string name, string result);
    IReadOnlyList<string> History();
    ClosePlan[] Plans();
    void SavePlans(ClosePlan[] plans);
}
public interface IFolderLock : IDisposable { string Id { get; } }

public sealed partial class ShareManager(IShareProvider provider, IVault vault, Func<string,IFolderLock> open,
                                 bool canWrite, bool demo = false)
{
    public bool CanWrite => canWrite;
    public bool Demo => demo;
    public static ShareManager Local() => new(new WindowsShares(), new RegistryVault(), FolderLock.Open, WindowsShares.Elevated);
    public IReadOnlyList<Entry> List() => Rules.Merge(provider.List(), canWrite ? vault.Read() : []);
    public IReadOnlyList<string> History() => canWrite ? vault.History() : [];

    private void Modify(string verb, Settings s, Action operation)
    {
        Rules.Require(canWrite, "请先进入管理员模式。");
        Rules.Valid(s);
        using var gate = new Mutex(false, demo ? @"Local\ShareDesk.Demo" : @"Global\ShareDesk.LocalWrite.v1");
        bool entered;
        try { entered = gate.WaitOne(0); } catch (AbandonedMutexException) { entered = true; }
        Rules.Require(entered, "另一个窗口正在操作，请稍后刷新。");
        try
        {
            vault.Log(verb, s.Name, "开始");
            operation();
            vault.Log(verb, s.Name, "已验证");
        }
        catch (Exception e)
        {
            try { vault.Log(verb, s.Name, "未完成或待核对 · " + e.Message); } catch (Exception) { }
            throw;
        }
        finally { gate.ReleaseMutex(); }
    }

    public void Disable(Entry selected) => Modify("关闭", selected.Spec, () => {
        Rules.Require(!selected.Paused, "该共享已关闭。");
        Rules.Require(selected.Allowed, selected.Reason);
        Stop(selected.Spec);
    });

    private void Stop(Settings s, string? expectedId = null)
    {
        var found = List().Where(x => Rules.Same(x.Spec.Name, s.Name)).ToList();
        Rules.Require(found.Count == 1 && found[0].Current != null && found[0].Spec == s,
                      "共享已变化，请刷新后重新确认。");
        Rules.Require(found[0].Allowed, found[0].Reason);
        using var folder = open(s.Path);
        Rules.Require(expectedId == null || expectedId == folder.Id, "目录身份变化，已跳过。");
        ClearPlan(s.Name);
        var backup = new Snapshot(s, folder.Id, Stage.Stopping, DateTimeOffset.UtcNow);
        vault.Save(backup);
        Rules.Require(vault.Read().Contains(backup), "备份回读不一致，已取消关闭。");
        provider.Remove(s);
        Rules.Require(!provider.List().Any(l => Rules.Same(l.Spec.Name, s.Name)), "仍检测到同名共享，请刷新核对。");
        vault.Save(backup with { Stage = Stage.Stopped });
    }

    public void Restore(Entry selected) => Modify("恢复", selected.Spec, () =>
    {
        var s = selected.Spec;
        var b = vault.Read().SingleOrDefault(x => Rules.Same(x.Spec.Name, s.Name));
        if (b == null || b != selected.Backup || b.Spec != s || !selected.Paused || b.Stage == Stage.Restored)
            throw new InvalidOperationException("恢复记录已变化，请刷新。");
        CheckFree(s.Name);
        using var folder = open(s.Path);
        Rules.Require(folder.Id == b.FolderId, "文件夹身份已变化，禁止按旧权限共享。请核对原目录和磁盘。");
        vault.Save(b with { Stage = Stage.Starting });
        PublishAndVerify(s);
        vault.Save(b with { Stage = Stage.Restored });
    });

    public void Create(Settings s) => Modify("新建", s, () =>
    {
        CheckFree(s.Name);
        Rules.Require(!vault.Read().Any(x => Rules.Same(x.Spec.Name, s.Name) && x.Stage != Stage.Restored),
                      "有同名的已关闭共享，请从已关闭列表中恢复，或换一个名字。");
        using var folder = open(s.Path);
        PublishAndVerify(s);
    });

    private void CheckFree(string name) =>
        Rules.Require(!provider.List().Any(x => Rules.Same(x.Spec.Name, name)), "存在同名共享，请刷新核对。");

    private void PublishAndVerify(Settings s)
    {
        provider.Create(s);
        var found = provider.List().Where(x => Rules.Same(x.Spec.Name, s.Name)).ToArray();
        Rules.Require(found.Length == 1 && found[0].State == "Online" && Rules.Equivalent(s, found[0].Spec),
            "Windows 可能已发布共享，但回读状态、权限或配置不一致。请立即核对共享详情，勿重复操作。");
    }
}
