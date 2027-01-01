using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ShareDesk.Core;

public sealed class FolderLock : IFolderLock
{
    private readonly List<SafeFileHandle> handles = [];
    public string Id { get; private set; } = "";
    private FolderLock() { }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId { public ulong Volume, A, B; }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint read, uint share, IntPtr sa, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, out FileId data, uint size);

    public static FolderLock Open(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string root = Path.GetPathRoot(full)!;
        var drive = new DriveInfo(root);
        Rules.Require(drive.DriveType == DriveType.Fixed && drive.DriveFormat is "NTFS" or "ReFS" && full.Length > root.Length,
                    "只支持本机 NTFS 或 ReFS 固定磁盘上的非根目录。");
        foreach (var known in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
                   Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData })
        {
            string system = Environment.GetFolderPath(known);
            Rules.Require(system.Length == 0 || !Rules.Related(system, full), "系统、应用和公共配置目录受保护。");
        }

        var lease = new FolderLock();
        try
        {
            string part = root;
            foreach (var segment in full[root.Length..].Split('\\'))
            {
                part = Path.Combine(part, segment);
                // OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT. Deny rename/delete.
                var h = CreateFileW(part, 0x80, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
                lease.handles.Add(h);
                if (h.IsInvalid) throw new IOException("无法锁定目录，请确认路径存在、具备权限且未被占用。", new Win32Exception());
                var attr = File.GetAttributes(part);
                Rules.Require(attr.HasFlag(FileAttributes.Directory) && !attr.HasFlag(FileAttributes.ReparsePoint),
                              "路径包含链接、挂载点或非文件夹，已阻止操作。");
            }
            if (!GetFileInformationByHandleEx(lease.handles[^1], 18, out var id, 24))
                throw new IOException("无法读取目录标识，已阻止操作。", new Win32Exception());
            lease.Id = $"{id.Volume:X16}-{id.A:X16}{id.B:X16}";
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }
    public void Dispose() { foreach (var h in handles) h.Dispose(); }
}
