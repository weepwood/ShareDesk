using Microsoft.Win32;
using ShareDesk.Core;
using System.Windows;
using System.Windows.Controls;

namespace ShareDesk.App;

public partial class ReportWindow : Window
{
    private readonly ShareManager manager;
    private readonly string machine;
    private bool busy;
    public ReportWindow(ShareManager manager, string machine, string path)
    {
        InitializeComponent();
        this.manager = manager;
        this.machine = machine;
        Folder.Text = path;
        Browse.IsEnabled = !manager.Demo;
        if (manager.Demo) Title = "目录检查 · 演示模式";
        Folder.TextChanged += (_, _) => Reset();
        Reset();
        Loaded += async (_, _) => { if (path.Length != 0) await Query(); };
    }

    private void Reset()
    {
        Routes.ItemsSource = Files.ItemsSource = null;
        Copy.IsEnabled = false;
        RoutesTitle.Text = "关联共享";
        FilesTitle.Text = "SMB 文件占用";
        Note.Text = "输入本地目录后查询。仅按路径匹配普通共享，不检查目录是否存在或用户能否访问。";
    }

    private async void RunClick(object sender, RoutedEventArgs e) => await Query();
    private async void BrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择要检查的目录" };
        if (dialog.ShowDialog(this) != true) return;
        Folder.Text = dialog.FolderName;
        await Query();
    }

    private async Task Query()
    {
        if (busy) return;
        Reset();
        busy = true;
        Check.IsEnabled = Browse.IsEnabled = Folder.IsEnabled = false;
        Note.Text = "正在查询本机共享…";
        try
        {
            string path = FolderReport.Normalize(Folder.Text);
            var entries = await Task.Run(manager.List);
            var routes = FolderReport.Routes(entries, path, machine);
            Routes.ItemsSource = routes;
            Routes.SelectedIndex = routes.Length > 0 ? 0 : -1;
            RoutesTitle.Text = $"关联共享  ·  {routes.Length} 个入口（不含系统共享）";
            Note.Text = "上级共享显示通往所查目录的路径，子目录共享仅覆盖其自身范围。按目录匹配的打开项可能来自其他入口。无打开项也可能仍有连接。";
            if (!manager.CanWrite)
            {
                FilesTitle.Text = "查看文件占用需要管理员权限，请返回主窗口切换模式。";
                return;
            }
            FilesTitle.Text = "正在读取文件占用…";
            try
            {
                var files = manager.Demo ? Examples(path, entries) : await Task.Run(() => new WindowsShares().OpenFiles(path));
                Files.ItemsSource = files;
                FilesTitle.Text = $"SMB 文件占用  ·  {files.Length} 个打开项    {DateTime.Now:HH:mm:ss}";
            }
            catch (Exception ex) { FilesTitle.Text = "无法确定文件占用"; Note.Text = ex.Message; }
        }
        catch (Exception ex) { Note.Text = ex.Message; }
        finally
        {
            Check.IsEnabled = Folder.IsEnabled = true;
            Browse.IsEnabled = !manager.Demo;
            busy = false;
        }
    }

    private static OpenItem[] Examples(string folder, IReadOnlyList<Entry> entries) =>
        entries.Where(x => x.Current?.Users > 0)
            .Select(x => new OpenItem(System.IO.Path.Combine(x.Spec.Path, "海报.psd"), "DESIGN-01", @"STUDIO-PC\设计组"))
            .Where(f => FolderReport.Contains(folder, f.Path)).ToArray();

    private void RouteChanged(object sender, SelectionChangedEventArgs e) => Copy.IsEnabled = Routes.SelectedItem is ShareRoute;
    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (Routes.SelectedItem is not ShareRoute row) return;
        try { Clipboard.SetText(row.Network); Note.Text = "已复制网络路径  " + row.Network; }
        catch (Exception) { Note.Text = "无法使用剪贴板，请稍后重试。"; }
    }
}
