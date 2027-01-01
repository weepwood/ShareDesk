using System.Security.Principal;
using System.Runtime.InteropServices;
using ShareDesk.Core;

internal static class HostedWindowsSmoke
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Resource
    {
        public uint Scope, Type, DisplayType, Usage;
        public string? Local, Remote, Comment, Provider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2W(ref Resource resource, IntPtr password, IntPtr username, uint flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2W(string name, int flags, bool force);

    private static void CheckLocalClient(ShareManager manager, string name, Func<Entry> find)
    {
        string unc = $@"\\localhost\{name}";
        // An implicit UNC session may stay connected after FileStream.Dispose().
        // Give this test its own nonpersistent drive so it can explicitly release the connection.
        string drive = "ZYXWVUTSRQPONMLK".Select(c => c + ":").First(letter =>
            !Environment.GetLogicalDrives().Contains(letter + "\\", StringComparer.OrdinalIgnoreCase));
        var resource = new Resource { Local = drive, Remote = unc, Type = 1 };
        int connected = WNetAddConnection2W(ref resource, IntPtr.Zero, IntPtr.Zero, 4);
        Rules.Require(connected == 0, $"Could not create temporary SMB mapping (Windows error {connected}).");
        string remote = Path.Combine(drive + "\\", "probe.txt");
        try
        {
            using var reader = new StreamReader(File.Open(remote, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            Rules.Require(reader.ReadToEnd() == "ShareDesk test", "The restored share is not readable.");
            try
            {
                using var write = File.Open(remote, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                throw new Exception("A read-only account received write access.");
            }
            catch (UnauthorizedAccessException) { }
            Console.WriteLine("PASS  Read test data over localhost SMB and verified write access was denied.");
            var current = find();
            var opened = new WindowsShares().OpenFiles(current.Spec.Path);
            Rules.Require(opened.Any(f => Rules.Same(f.Path, Path.Combine(current.Spec.Path, "probe.txt"))
                && f.Client.Length > 0 && f.Account.Length > 0), "Missing open file or client details.");
            Console.WriteLine("PASS  Verified per-folder open file, client and account reporting.");
            bool blocked = false;
            try { manager.Disable(current); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("连接") || ex.Message.Contains("打开的 SMB 文件"))
            {
                blocked = true;
            }
            Rules.Require(blocked && find().Current != null, "Closing while an SMB file is open must be blocked.");
            Console.WriteLine("PASS  A real open file prevented removal of the share.");
        }
        finally
        {
            // Release only our unique test mapping. Never force-close a connection.
            int result = WNetCancelConnection2W(drive, 0, false);
            for (int attempt = 0; result == 2401 && attempt < 10; attempt++)
            {
                Thread.Sleep(1000);
                result = WNetCancelConnection2W(drive, 0, false);
            }
            Rules.Require(result == 0, $"Could not release test mapping (Windows error {result}).");
            Console.WriteLine("PASS  Released the temporary test mapping.");
        }
    }

    // This test is intentionally separate from the default suite and from --read-only.
    // It uses a fresh, empty directory and never opens firewall ports or starts services.
    public static void Run()
    {
        Rules.Require(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
                      Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
                      Environment.GetEnvironmentVariable("GITHUB_REF") == "refs/heads/main" &&
                      Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") is "push" or "workflow_dispatch" &&
                      WindowsShares.Elevated, "The SMB integration test requires an elevated GitHub-hosted runner on main.");
        var manager = ShareManager.Local();
        var windows = new WindowsShares();
        var vault = new RegistryVault();
        Rules.Require(vault.Read().Count == 0 && vault.History().Count == 0, "Expected a clean VM.");
        using var user = WindowsIdentity.GetCurrent();
        string name = "ShareDesk_" + Guid.NewGuid().ToString("N")[..12];
        Rules.Require(!windows.List().Any(l => Rules.Same(l.Spec.Name, name)), "Unexpected name conflict.");
        var root = Directory.CreateTempSubdirectory("ShareDesk-");
        var folder = root.CreateSubdirectory("资料 ' & test");
        var acl = folder.GetAccessControl().GetSecurityDescriptorBinaryForm();
        var spec = Rules.NewShare(name, folder.FullName, user.Name, change: false, encrypt: true)
            with { Description = "测试 ' & data", ConcurrentUserLimit = 2 };
        Entry Find() => manager.List().Single(x => x.Spec.Name == name);

        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "probe.txt"), "ShareDesk test");
            manager.Create(spec);
            var live = Find();
            Rules.Require(live.Current != null && live.Allowed, "The test share is unavailable. " + live.Reason);
            Console.WriteLine("PASS  Created an encrypted share. Verified its account, description and limit.");
            manager.Disable(live);
            var offline = Find();
            Rules.Require(offline.Paused && offline.Backup?.Stage == Stage.Stopped, "Expected a verified stopped snapshot.");
            Console.WriteLine("PASS  Removed test share and verified HKLM snapshot.");
            ShareManager.Local().Restore(offline);
            var restored = Find();
            Rules.Require(restored.Current != null && restored.Backup?.Stage == Stage.Restored &&
                          Rules.Equivalent(live.Spec, restored.Spec), "Restored settings differ.");
            Rules.Require(acl.SequenceEqual(folder.GetAccessControl().GetSecurityDescriptorBinaryForm()), "NTFS ACL changed.");
            Rules.Require(manager.History().Count == 6, "Expected three pairs of audit entries.");
            Console.WriteLine("PASS  Restored share with identical SMB settings and NTFS ACL. Verified audit entries.");
            var archive = manager.Decode(manager.Backup([restored]));
            var changed = Permissions.Change(restored.Spec.Sddl, user.User!.Value, 2);
            manager.EditAccess(restored, changed);
            Rules.Require(Rules.Equivalent(restored.Spec with { Sddl = changed }, Find().Spec), "ACL edit failed.");
            manager.Import(archive.Shares.Single());
            Rules.Require(Rules.Equivalent(restored.Spec, Find().Spec), "ACL rollback failed.");
            Console.WriteLine("PASS  Real ACL edit and protected archive rollback.");
            var deadline = DateTimeOffset.UtcNow.AddMinutes(1);
            manager.Schedule(Find(), deadline);
            var timed = ShareManager.Local().RunDue(deadline);
            Rules.Require(timed.Single().Success && Find().Paused, "Scheduled close failed.");
            Rules.Require(manager.Batch([Find()], true).Single().Success, "Batch restore failed.");
            Console.WriteLine("PASS  HKLM schedule, timed close and batch restore.");
            CheckLocalClient(manager, name, Find);
        }
        finally
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                var test = windows.List().SingleOrDefault(s => s.Spec.Name == name && Rules.Same(s.Spec.Path, folder.FullName));
                if (test == null) break;
                if (Rules.Block(test) == "") { windows.Remove(test.Spec); break; }
                Console.WriteLine($"Waiting for the client disconnect. Connections: {test.Users}.");
                Thread.Sleep(1500);
            }
            Rules.Require(!windows.List().Any(x => x.Spec.Name == name), "Could not verify test share cleanup.");
            File.Delete(Path.Combine(folder.FullName, "probe.txt"));
            folder.Delete(recursive: false);
            root.Delete(recursive: false);
            Console.WriteLine("PASS  Cleaned up the temporary share and its empty folder.");
        }
    }
}
