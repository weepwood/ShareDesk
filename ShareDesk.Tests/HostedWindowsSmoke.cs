using System.Security.Principal;
using ShareDesk.Core;

internal static class HostedWindowsSmoke
{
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
        }
        finally
        {
            var test = windows.List().SingleOrDefault(s => s.Spec.Name == name && Rules.Same(s.Spec.Path, folder.FullName));
            if (test != null && Rules.Block(test) == "") windows.Remove(test.Spec);
            Rules.Require(!windows.List().Any(x => x.Spec.Name == name), "Could not verify test share cleanup.");
            folder.Delete(recursive: false);
            root.Delete(recursive: false);
            Console.WriteLine("PASS  Cleaned up the temporary share and its empty folder.");
        }
    }
}
