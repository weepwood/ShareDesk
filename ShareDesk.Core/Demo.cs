namespace ShareDesk.Core;

// A separate, memory-only provider. No Windows share or registry calls.
public sealed class Demo : IShareProvider, IVault, IFolderLock
{
    public const string ReadAcl = "D:(A;;0x1200a9;;;BU)(A;;FA;;;BA)";
    public List<Live> Shares { get; } = [];
    public List<Snapshot> Snapshots { get; } = [];
    public List<string> Audit { get; } = [];
    public string Id { get; set; } = "DEMO-ID";
    public bool FailSave { get; set; }
    public bool FailRemove { get; set; }
    public bool FailAfterRemove { get; set; }
    public bool AlterCreation { get; set; }
    public ShareManager Manager(bool writable = true) => new(this, this, _ => this, writable, true);
    public static ShareManager Example()
    {
        var d = new Demo();
        d.Shares.Add(new(new("产品资料", @"D:\团队\产品资料", ReadAcl, "产品说明书、图纸与版本归档")));
        d.Shares.Add(new(new("设计素材", @"D:\设计\素材库", ReadAcl, "设计组的共享素材", false), Users: 2));
        d.Shares.Add(new(new("项目交付", @"E:\交付\项目交付", ReadAcl, "对内交付目录")));
        d.Shares.Add(new(new("会议记录", @"D:\团队\会议记录", ReadAcl, EncryptData: false)));
        d.Shares.Add(new(new("ADMIN$", @"C:\Windows", ReadAcl), Special: true));
        d.Shares.Add(new(new("C$", @"C:\", ReadAcl), Special: true));
        d.Save(new(new("旧版归档", @"E:\归档\2025", ReadAcl), d.Id, Stage.Stopped, DateTimeOffset.Now.AddDays(-2)));
        d.Log("关闭", "旧版归档", "已验证");
        return d.Manager();
    }
    public IReadOnlyList<Live> List() => Shares.ToList();
    public void Create(Settings spec) => Shares.Add(new(AlterCreation ? spec with { Sddl = "D:(A;;FA;;;WD)" } : spec));
    private ClosePlan[] plans = [];
    public ClosePlan[] Plans() => plans.ToArray();
    public void SavePlans(ClosePlan[] value) => plans = value;
    public void Edit(Settings before, string descriptor)
    {
        int i = Shares.FindIndex(x => x.Spec == before);
        Shares[i] = Shares[i] with { Spec = before with { Sddl = descriptor } };
    }
    public void Remove(Settings spec)
    {
        if (FailRemove) throw new IOException("模拟操作被阻止");
        Shares.RemoveAll(x => x.Spec == spec);
        if (FailAfterRemove) throw new IOException("模拟进程中断");
    }
    public IReadOnlyList<Snapshot> Read() => Snapshots.ToList();
    public void Save(Snapshot entry)
    {
        if (FailSave) throw new IOException("模拟备份写入失败");
        Snapshots.RemoveAll(x => Rules.Same(x.Spec.Name, entry.Spec.Name));
        Snapshots.Add(entry);
    }
    public void Log(string action, string name, string result) =>
        Audit.Insert(0, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}    演示    {action}   {name}    {result}");
    public IReadOnlyList<string> History() => Audit.ToList();
    public void Dispose() { }
}
