using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace ShareDesk.Core;

public sealed class WindowsShares : IShareProvider
{
    public static bool Elevated
    {
        get
        {
            using var user = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public IReadOnlyList<Live> List() => Call("list", null).Items!;
    public void Edit(Settings before, string descriptor) => Call("edit", before, descriptor: descriptor);
    public void Remove(Settings spec) => Call("remove", spec);
    public void Create(Settings spec) => Call("create", spec);

    public OpenItem[] OpenFiles(string path)
    {
        string folder = FolderReport.Normalize(path);
        var reply = Call("openFiles", null, folder);
        return (reply.Files ?? throw new InvalidOperationException("未收到文件占用信息。"))
            .Where(f => FolderReport.Contains(folder, f.Path)).ToArray();
    }

    private sealed record Reply(Live[]? Items, string? Error, OpenItem[]? Files);
    private static Reply Call(string action, Settings? spec, string? folder = null, string? descriptor = null)
    {
        if (action != "list")
        {
            Rules.Require(Elevated, "请使用管理员模式。");
            if (action != "openFiles") Rules.Valid(spec!);
        }
        using var resource = typeof(WindowsShares).Assembly.GetManifestResourceStream("ShareDesk.Core.SmbBridge.ps1")
            ?? throw new InvalidOperationException("缺少内置 SMB 适配器。");
        using var reader = new StreamReader(resource);
        string home = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0");
        var utf8 = new UTF8Encoding(false);
        var psi = new ProcessStartInfo(Path.Combine(home, "powershell.exe")) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8
        };
        psi.Environment["PSModulePath"] = Path.Combine(home, "Modules");
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", reader.ReadToEnd() })
            psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Windows PowerShell。");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(JsonSerializer.Serialize(new { Action = action, Spec = spec, Folder = folder, Descriptor = descriptor }));
        process.StandardInput.Close();
        if (!process.WaitForExit(45000))
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception) { }
            throw new TimeoutException("Windows SMB 请求超时。结果未知，请刷新核对后再操作。");
        }
        var text = output.GetAwaiter().GetResult().Trim();
        var err = error.GetAwaiter().GetResult();
        if (text.Length == 0) throw new InvalidOperationException("Windows PowerShell 未返回数据。" + err[..Math.Min(err.Length, 400)]);
        var reply = JsonSerializer.Deserialize<Reply>(text) ?? throw new InvalidOperationException("SMB 返回格式错误。");
        if (reply.Error != null || process.ExitCode != 0 || reply.Items == null)
            throw new InvalidOperationException(reply.Error ?? "SMB 操作失败，请刷新核对。");
        return reply;
    }
}
