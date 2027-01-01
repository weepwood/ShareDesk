using ShareDesk.Core;
using System.Text.Json;

if (args is ["--hosted-smb-smoke"])
{
    HostedWindowsSmoke.Run();
    return;
}

var original = new Settings("资料 ' $ &", @"D:\Shared\资料", "D:(D;;FA;;;BG)(A;;0x1200a9;;;BU)(A;;FA;;;BA)",
                            "配置回读", true, "Documents", "AccessBased", 10, true, "Full", true, false);
int count = 0;
void Check(bool ok) { if (!ok) throw new Exception("Assertion failed"); }
void Reject(Action test)
{
    try { test(); } catch (InvalidOperationException) { return; } catch (IOException) { return; }
    throw new Exception("Action should have been rejected");
}
void Case(string name, Action<Demo, ShareManager, Entry> test)
{
    var d = new Demo();
    d.Create(original);
    var m = d.Manager();
    test(d, m, m.List().Single());
    Console.WriteLine($"PASS  {++count}  {name}");
}
Case("disable, restart, restore ACL and all settings", (d,m,r) => {
    m.Disable(r);
    Check(d.Shares.Count == 0 && m.List().Single().Paused);
    d.Manager().Restore(m.List().Single());
    Check(d.List().Single().Spec == original && d.Snapshots.Single().Stage == Stage.Restored);
});
Case("system shares", (d,m,r) => {
    foreach(var n in new[] { "C$", "IPC$", "ADMIN$", "SYSVOL", "NetLogon", "print$" })
        Reject(() => m.Create(original with { Name = n }));
    d.Shares[0] = d.Shares[0] with { Special = true };
    Reject(() => m.Disable(r));
});
Case("active or unknown users", (d,m,r) => {
    foreach (uint? users in new uint?[]{ 3, null }) {
        d.Shares[0] = d.Shares[0] with { Users = users }; Reject(() => m.Disable(r));
    }
    Check(!d.Snapshots.Any());
});
Case("write failure prevents removal", (d,m,r) => {
    d.FailSave = true; Reject(() => m.Disable(r)); Check(d.Shares.Count == 1);
});
Case("failed removal stays live", (d,m,r) => {
    d.FailRemove = true; Reject(() => m.Disable(r)); Check(!m.List().Single().Paused);
});
Case("interrupted removal recoverable", (d,m,r) => {
    d.FailAfterRemove = true; Reject(() => m.Disable(r)); m.Restore(m.List().Single()); Check(d.Shares.Count == 1);
});
Case("changed folder blocked", (d,m,r) => {
    m.Disable(r); d.Id="different"; Reject(() => m.Restore(m.List().Single())); Check(d.Shares.Count == 0);
});
Case("same name conflict and external changes", (d,m,r) => {
    m.Disable(r); var paused = m.List().Single(); d.Create(original with { Path = @"D:\Other" });
    Reject(() => m.Restore(paused)); Check(!m.List().Single().Allowed);
});
Case("new share never overwrites recovery record", (d,m,r) => {
    m.Disable(r); Reject(() => m.Create(original)); Check(d.Shares.Count == 0);
});
Case("stale permissions", (d,m,r) => {
    d.Shares[0] = new(original with { Sddl = Demo.ReadAcl }); Reject(() => m.Disable(r));
});
Case("permission verification after restore", (d,m,r) => {
    m.Disable(r); d.AlterCreation = true; Reject(() => m.Restore(m.List().Single()));
    Check(!m.List().Single().Allowed && d.Snapshots[0].Stage == Stage.Starting);
});
Case("no elevation", (d,m,r) => {
    Reject(() => d.Manager(false).Disable(r)); Check(d.Audit.Count == 0);
});
Case("unsafe paths, names and ACL", (d,m,r) => {
    foreach (var folder in new[] { @"D:\", @"\\host\folder", @"C:\..\test", @"C:\file:stream" })
        Reject(() => Rules.Valid(original with { Path = folder }));
    Reject(() => Rules.Valid(original with { Name = "test*" }));
    Reject(() => Rules.Valid(original with { Sddl = "O:BA" }));
    Reject(() => Rules.Valid(original with { Sddl = "invalid" }));
});
Case("multiple names for a folder", (d,m,r) => {
    m.Create(original with { Name = "Alias" }); m.Disable(r);
    Check(d.Shares.Single().Spec.Name == "Alias" && m.List().Count == 2);
    Check(Rules.Related(@"D:\test", @"D:\test\data") && !Rules.Related(@"D:\test", @"D:\test2"));
});
Case("registry serialization", (d,m,r) => {
    m.Disable(r); var b = d.Snapshots.Single();
    Check(JsonSerializer.Deserialize<Snapshot>(JsonSerializer.Serialize(b)) == b);
});
Case("unsupported policies", (d,m,r) => {
    d.Shares[0] = new(original, Restriction: "policy"); Reject(() => m.Disable(r));
});
Case("directory ID stable between opens", (d,m,r) => {
    using var a = FolderLock.Open(Environment.CurrentDirectory);
    using var b = FolderLock.Open(Environment.CurrentDirectory); Check(a.Id == b.Id);
});
Case("machine storage ACL allows only Administrators and SYSTEM", (d,m,r) => {
    var acl = new System.Security.AccessControl.RegistrySecurity();
    acl.SetSecurityDescriptorSddlForm("D:P(A;;KA;;;SY)(A;;KA;;;BA)");
    RegistryVault.ValidatePermissions(acl);
    acl.SetSecurityDescriptorSddlForm("D:P(A;;KA;;;SY)(A;;KA;;;BA)(A;;KR;;;BU)");
    Reject(() => RegistryVault.ValidatePermissions(acl));
});
Case("no group or owner fallback for missing DACL", (d,m,r) => {
    Check(!Rules.Equivalent(original, original with { Sddl = "O:BAG:BA" }));
    Check(Rules.Equivalent(original, original with { Sddl = "O:BAG:BA" + original.Sddl }));
    Check(!Rules.Equivalent(original, original with { EncryptData = false }));
});
Case("empty list never implies lost shares are off", (d,m,r) => {
    d.Shares.Clear();
    Check(!m.List().Any());
    d.Create(r.Spec); m.Disable(r); m.Restore(m.List().Single()); d.Shares.Clear();
    Check(!m.List().Any());
});
Case("inventory groups exclude administrative folders", (d,m,r) => {
    var all = Demo.Example().List();
    Check(Inventory.Filter(all, ShareView.Normal, "", "PC").Count() == 5);
    Check(Inventory.Filter(all, ShareView.Online, "", "PC").Count() == 4);
    Check(Inventory.Filter(all, ShareView.Paused, "", "PC").Count() == 1);
    Check(Inventory.Filter(all, ShareView.System, "", "PC").Count() == 2);
});
Case("case insensitive search for local and UNC paths", (d,m,r) => {
    Check(Inventory.Filter(m.List(), ShareView.Normal, @"d:\SHARED", "Desk").Single() == r);
    Check(Inventory.Filter(m.List(), ShareView.Normal, @"\\desk\资料", "Desk").Single() == r);
    Check(!Inventory.Filter(m.List(), ShareView.Normal, @"\\other\资料", "Desk").Any());
});
Case("export contains just filtered rows and no ACL or snapshot data", (d,m,r) => {
    m.Disable(r);
    m.Create(original with { Name = "NeverExport" });
    string csv = Inventory.ToCsv(Inventory.Filter(m.List(), ShareView.Paused, "", "PC"), "PC");
    Check(csv.Contains("已关闭") && csv.Contains($@"\\PC\{original.Name}"));
    Check(!csv.Contains(original.Sddl) && !csv.Contains(original.Description) && !csv.Contains("NeverExport"));
    Check(!csv.Contains(d.Id) && csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length == 2);
});
Case("CSV quotes punctuation and prevents extra records", (d,m,r) => {
    var row = r with { Spec = original with { Name = "A,\"B\"\nC" } };
    string csv = Inventory.ToCsv([row], "PC");
    Check(csv.Contains("\"A,\"\"B\"\" C\"") && csv.Count(c => c == '\n') == 2);
});
Case("CSV neutralizes spreadsheet formulas", (d,m,r) => {
    foreach (var text in new[] { "=3+2", "+1234", "-4", "@A1", "\t=5", "\uFEFF＝1", " \u200B＋1" })
    {
        var row = r with { Spec = original with { Name = text } };
        string csv = Inventory.ToCsv([row], "PC");
        Check(csv.Split("\r\n")[1].StartsWith("\"'", StringComparison.Ordinal));
    }
});
Case("folder report preserves aliases and maps ancestors", (d,m,r) => {
    d.Create(original with { Name = "Alias" });
    d.Create(original with { Name = "Parent", Path = @"D:\Shared" });
    d.Create(original with { Name = "Child", Path = original.Path + @"\Child" });
    var routes = FolderReport.Routes(m.List(), original.Path, "PC");
    Check(routes.Length == 4 && routes.Count(x => x.Relation == "本目录") == 2);
    Check(routes.Single(x => x.Name == "Parent").Network == @"\\PC\Parent\资料");
    Check(routes.Single(x => x.Name == "Child").Network == @"\\PC\Child");
});
Case("folder report excludes paused and administrative shares", (d,m,r) => {
    m.Disable(r);
    d.Shares.Add(new(original with { Name = "D$", Path = @"D:\" }, Special: true));
    Check(FolderReport.Routes(m.List(), original.Path, "PC").Length == 0);
});
Case("folder report respects directory boundaries", (d,m,r) => {
    Check(!FolderReport.Contains(@"D:\资料", @"D:\资料备份\a"));
    Check(FolderReport.Contains(@"D:\Team\", @"d:\team\File"));
    Check(FolderReport.Contains(@"D:\", original.Path));
    Check(FolderReport.Routes(m.List(), @"D:\Shared\资料备份", "PC").Length == 0);
});
Case("folder report rejects nonlocal or ambiguous input", (d,m,r) => {
    foreach(var input in new[] { @"\\remote\data", "A:folder", @"C:\..\foo", @"D:\test*", "" })
        Reject(() => FolderReport.Normalize(input));
});
Case("batch continues after busy share", (d,m,r) => {
    d.Shares.Add(new(original with { Name = "Busy" }, Users: 1));
    var result = m.Batch(m.List(), false);
    Check(result.Count(x => x.Success) == 1 && m.List().Single(x => !x.Paused).Spec.Name == "Busy");
    Check(m.Batch(m.List(), true).Count(x => x.Success) == 1 && d.Shares.Count == 2);
});
Case("one-shot plan across restart", (d,m,r) => {
    var due = DateTimeOffset.UtcNow.AddHours(1);
    m.Schedule(r, due);
    Check(!m.RunDue(due.AddSeconds(-1)).Any());
    Check(d.Manager().RunDue(due).Single().Success && m.List().Single().Paused);
    Check(!m.RunDue(due).Any());
});
Case("cancel and expire", (d,m,r) => {
    var due = DateTimeOffset.UtcNow.AddHours(1);
    m.Schedule(r, due); m.Cancel(m.Plans().Single()); Check(!m.RunDue(due).Any());
    m.Schedule(r, due); Check(!m.RunDue(due.AddHours(1)).Single().Success && d.Shares.Count == 1);
});
Case("timed close rejects changes and active users", (d,m,r) => {
    var due = DateTimeOffset.UtcNow.AddHours(1);
    m.Schedule(r, due); d.Id = "new";
    Check(!m.RunDue(due).Single().Success);
    m.Schedule(r, due); d.Shares[0] = d.Shares[0] with { Users = 1 };
    Check(!m.RunDue(due).Single().Success && d.Shares.Count == 1);
});
Case("edit ACL preserves deny ACE and unrelated allows", (d,m,r) => {
    var acl = Permissions.Change(original.Sddl,"S-1-5-32-545",2);
    m.EditAccess(r, acl);
    Check(acl.Contains("(D;;FA;;;BG)") && acl.Contains("(A;;FA;;;BA)") && d.Shares.Single().Spec.Sddl == acl);
    Reject(() => m.EditAccess(r, original.Sddl));
});
Case("no last allow removal or new Everyone grant", (d,m,r) => {
    Reject(() => Permissions.Change("D:(A;;FA;;;BA)", "S-1-5-32-544", 0));
    Reject(() => Permissions.Change(original.Sddl, "S-1-1-0", 3));
});
Case("protected archive restores online and paused states", (d,m,r) => {
    d.Create(original with { Name = "Second" });
    m.Disable(r);
    var data = m.Backup(m.List());
    var target = new Demo().Manager();
    foreach (var item in target.Decode(data).Shares) target.Import(item);
    Check(target.List().Count == 2 && target.List().Count(x => x.Paused) == 1);
    data[^1] ^= 1;
    try { m.Decode(data); throw new Exception("Tamper accepted"); }
    catch (System.Security.Cryptography.CryptographicException) { }
});
Case("restore ACL without overwriting a different path", (d,m,r) => {
    var saved = m.Decode(m.Backup([r])).Shares.Single();
    m.EditAccess(r, Demo.ReadAcl); m.Import(saved);
    Check(d.Shares.Single().Spec == original);
    d.Shares[0] = new(original with { Path = @"C:\Other" });
    Reject(() => m.Import(saved));
});
if (args.Contains("--read-only"))
{
    using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
    if (identity.User?.Value.StartsWith("S-1-5-21-") == true) {
        var readOnly = Rules.NewShare("只读", @"D:\Test", identity.Name, false, true);
        Check(readOnly.Sddl.Contains(identity.User.Value) && readOnly.Sddl.Contains("1200a9"));
        Console.WriteLine("PASS  READ-ONLY  account resolution and read ACL");
    }
    var live = new WindowsShares().List();
    Console.WriteLine($"PASS  READ-ONLY  folders={live.Count} system={live.Count(s=>s.Special)} validSettings={live.Count(s=>Rules.Invalid(s.Spec)=="")}");
}
Console.WriteLine($"All {count} tests passed.");
