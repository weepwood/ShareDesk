using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Text;
using Microsoft.Win32;
using ShareDesk.Core;

namespace ShareDesk.App;

public partial class MainWindow : Window
{
    private sealed record Row(Entry Item)
    {
        public string Name => Item.Spec.Name;
        public string Path => Item.Spec.Path;
        public string Status => Item.Status;
        public string Users => Item.Current?.Users?.ToString() ?? "—";
        public string Tint => Item.Paused ? "#EEF1F5" : Item.Status == "已开启" ? "#E4F7EF" : "#FFF0DD";
        public string Color => Item.Paused ? "#57687C" : Item.Status == "已开启" ? "#087452" : "#98540C";
        public string IconBackground => Item.Paused || Item.SystemShare ? "#EDF1F6" : "#E1ECFF";
        public string IconColor => Item.Paused || Item.SystemShare ? "#657790" : "#2C66CE";
    }

    private ShareManager manager = Environment.GetCommandLineArgs().Contains("--demo") ? Demo.Example() : ShareManager.Local();
    private IReadOnlyList<Entry> entries = [];
    private bool started, busy, failed, loadingRights;
    private int selection;
    private ManageWindow? management;
    private readonly DispatcherTimer scheduler = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private Row? Selected => Rows.SelectedItem as Row;
    private string Computer => manager.Demo ? "STUDIO-PC" : Environment.MachineName;

    public MainWindow()
    {
        InitializeComponent();
        scheduler.Tick += CheckPlans;
        scheduler.Start();
        timer.Tick += RefreshTick;
        Closed += (_, _) => { timer.Stop(); timer.Tick -= RefreshTick; scheduler.Stop(); scheduler.Tick -= CheckPlans; };
        var desk = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, Math.Max(510, desk.Height));
        Height = Math.Min(Height, desk.Height);
        Width = Math.Min(Width, desk.Width);
        PreviewKeyDown += async (_, e) => {
            if (e.Key == Key.F5 && !busy) { e.Handled = true; await LoadShares(); }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Query.Focus(); Query.SelectAll(); e.Handled = true; }
        };
    }

    private async void OnLoad(object sender, RoutedEventArgs e)
    {
        started = true;
        await LoadShares();
    }

    private void AutoRefreshChanged(object sender, RoutedEventArgs e) =>
        timer.IsEnabled = AutoRefresh.IsChecked == true;

    private async void RefreshTick(object? sender, EventArgs e)
    {
        if (!started || busy || !IsActive || !IsEnabled || WindowState == WindowState.Minimized ||
            Mouse.LeftButton == MouseButtonState.Pressed || !timer.IsEnabled) return;
        await LoadShares(automatic: true);
    }

    private async void ManageClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (!manager.CanWrite) { Elevate(); return; }
        management = new ManageWindow(manager, Selected?.Name);
        management.ShowDialog();
        management = null;
        if (!busy) await LoadShares();
    }

    private async void CheckPlans(object? sender, EventArgs e)
    {
        if (busy || !manager.CanWrite || management?.Processing == true) return;
        try
        {
            var plans = manager.Plans();
            if (plans.Length == 0) { Manage.Content = "共享管理"; return; }
            Manage.Content = $"共享管理 · {plans.Length}";
            var now = DateTimeOffset.Now;
            if (!plans.Any(x => x.Due <= now)) return;
            SetBusy(true, "正在核对定时关闭计划…");
            var dialog = management;
            if (dialog != null) dialog.IsEnabled = false;
            try
            {
                var results = await Task.Run(() => manager.RunDue(now));
                string message = $"定时关闭 {results.Count(x => x.Success)} 项，跳过或失败 {results.Count(x => !x.Success)} 项。详见操作记录。";
                if (dialog?.IsVisible == true) await dialog.RefreshRows(message: message);
                await LoadShares(outcome: message);
            }
            finally { if (dialog != null) dialog.IsEnabled = true; }
        }
        catch (Exception ex) { SetBusy(false, "计划检查失败：" + ex.Message); }
    }

    private bool ConfirmPause()
    {
        try
        {
            if (manager.Plans().Length == 0) return true;
            return MessageBox.Show(this, manager.Demo ? "退出演示将丢弃所有演示计划，确认退出？" :
                "仍有定时计划。离开管理员模式后本窗口将停止检查。重新打开时，逾期 5 分钟内仍会执行。是否继续？",
                "定时计划",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        catch (Exception) { return true; }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!busy && !ConfirmPause()) { e.Cancel = true; return; }
        if (busy) { e.Cancel = true; Status.Text = "正在完成 SMB 请求，请稍后关闭窗口。"; }
    }
    private void SetBusy(bool value, string message)
    {
        busy = value;
        Add.IsEnabled = !busy && !failed;
        Export.IsEnabled = !busy && !failed && Rows.Items.Count > 0;
        Admin.IsEnabled = !busy && !manager.CanWrite;
        Manage.IsEnabled = Inspect.IsEnabled = Mode.IsEnabled = Refresh.IsEnabled = History.IsEnabled = !busy;
        Change.IsEnabled = !busy && !loadingRights && Selected?.Item.Allowed == true && !failed;
        Status.Text = message;
        Status.ToolTip = message;
    }

    private async Task LoadShares(string? name = null, string? outcome = null, bool automatic = false)
    {
        SetBusy(true, "正在读取共享配置…");
        Machine.Text = Computer;
        Mode.Content = manager.Demo ? "返回本机" : "试用演示";
        AdminText.Text = manager.Demo ? "演示模式" : manager.CanWrite ? "管理员模式" : "进入管理员模式";
        History.Visibility = manager.CanWrite ? Visibility.Visible : Visibility.Collapsed;
        Subtitle.Text = manager.Demo ? "演示模式  ·  共享操作仅在内存中模拟，不会修改本机共享。" :
            manager.CanWrite ? "管理本机发布的共享，或恢复通过本工具关闭的共享。" :
            "当前为只读模式。进入管理员模式可查看已关闭的共享并进行更改。";
        Subtitle.Foreground = (Brush)FindResource(manager.Demo ? "Blue" : "Muted");
        try
        {
            var latest = await Task.Run(manager.List);
            bool unchanged = automatic && !failed && entries.SequenceEqual(latest);
            entries = latest;
            failed = false;
            string message = outcome ?? $"已刷新   {DateTime.Now:HH:mm:ss}";
            var regular = entries.Where(x => !x.SystemShare).ToList();
            message += $"     ·     普通共享 {regular.Count}     ·     系统共享 {entries.Count - regular.Count}";
            SetBusy(false, message);
            if (unchanged) return;
            if (name != null) { Query.Clear(); All.IsChecked = true; }
            ApplyFilter(name, automatic);
        }
        catch (Exception ex)
        {
            entries = [];
            failed = true;
            SetBusy(false, "读取失败，请检查 Windows Server 服务和 SMB 管理权限后刷新。");
            ApplyFilter();
            Empty.Text = "无法读取共享列表\n\n" + ex.Message;
        }
    }

    private void FilterChanged(object sender, RoutedEventArgs e) { if (started) ApplyFilter(); }

    private void ApplyFilter(string? name = null, bool automatic = false)
    {
        if (!started) return;
        name ??= Selected?.Name;
        var normal = entries.Where(x => !x.SystemShare).ToList();
        All.Content = $"普通共享  {normal.Count}";
        On.Content = $"已开启  {normal.Count(x => x.Status == "已开启")}";
        Off.Content = manager.CanWrite ? $"已关闭  {normal.Count(x => x.Paused)}" : "已关闭";
        SystemTab.Content = $"系统  {entries.Count - normal.Count}";
        var query = Query.Text.Trim();
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var view = SystemTab.IsChecked == true ? ShareView.System : Off.IsChecked == true ? ShareView.Paused :
            On.IsChecked == true ? ShareView.Online : ShareView.Normal;
        var filtered = Inventory.Filter(entries, view, query, Computer).Select(x => new Row(x)).ToList();
        var previous = Selected?.Item;
        Rows.ItemsSource = filtered;
        Export.IsEnabled = !busy && !failed && filtered.Count > 0;
        Export.ToolTip = $"导出当前筛选的 {filtered.Count} 项（含本地路径和网络路径）";
        Empty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!failed) Empty.Text = Off.IsChecked == true && !manager.CanWrite ? "进入管理员模式后，可查看本机保存的恢复记录。" :
            query.Length > 0 ? "没有匹配的共享，请更换关键词。" : Off.IsChecked == true ? "还没有通过 ShareDesk 关闭的共享。" : "此分类暂无共享。";
        // A background change must not silently switch the action button to another target.
        Rows.SelectedItem = automatic
            ? filtered.FirstOrDefault(x => previous != null && x.Name == name && x.Path == previous.Spec.Path && x.Item.Paused == previous.Paused)
            : filtered.FirstOrDefault(x => x.Name == name) ?? filtered.FirstOrDefault();
        if (Selected != null) Rows.ScrollIntoView(Selected);
        else { Detail.Visibility = Visibility.Collapsed; Nothing.Visibility = Visibility.Visible; }
    }

    private string Overlap(Settings s)
    {
        var related = entries.Where(x => !x.SystemShare && !x.Paused && !Rules.Same(x.Spec.Name, s.Name)
            && Rules.Related(x.Spec.Path, s.Path)).Select(x => x.Spec.Name).Distinct().ToList();
        return related.Count == 0 ? "" : "同目录或上下级目录另有共享【" + string.Join("、", related.Take(3)) +
               (related.Count > 3 ? "等" : "") + "】，部分内容可能仍可访问。";
    }

    private async void RowChanged(object sender, SelectionChangedEventArgs e)
    {
        int ticket = ++selection;
        if (Selected is not Row row) return;
        var it = row.Item;
        var s = it.Spec;
        Nothing.Visibility = Visibility.Collapsed;
        Detail.Visibility = Visibility.Visible;
        Kind.Text = it.SystemShare ? "系统保护" : it.Paused ? "已关闭" : s.Name.EndsWith('$') ? "隐藏共享" : "普通共享";
        TitleName.Text = row.Name;
        Local.Text = row.Path;
        Unc.Text = $@"\\{Computer}\{row.Name}";
        Encryption.Text = s.EncryptData ? "已启用" : "未启用";
        Usage.Text = row.Users + "  /  " + (s.ConcurrentUserLimit == 0 ? "无限制" : s.ConcurrentUserLimit.ToString());
        Enumeration.Text = s.FolderEnumerationMode == "AccessBased" ? "按访问权限" : s.FolderEnumerationMode == "Unrestricted" ? "不限制" : "未知";
        string note = it.Paused && it.Backup != null ? $"保存于 {it.Backup.Time.LocalDateTime:yyyy-MM-dd HH:mm}  ·  " : "";
        Description.Text = (note + s.Description).Trim(' ', '·');
        string warning = Overlap(s);
        Tip.Text = !it.Allowed ? it.Reason : warning.Length > 0 ? warning : it.Paused
            ? "恢复原网络路径和共享权限。实际访问还需符合文件系统权限。"
            : "仅移除此共享入口，文件与 NTFS 权限保持不变。";
        Change.Content = !it.Allowed ? "仅供查看" : it.Paused ? "恢复共享" : "关闭共享";
        loadingRights = it.Paused;
        Change.IsEnabled = !busy && !loadingRights && it.Allowed;
        Change.Background = (Brush)FindResource("Blue");
        Change.BorderBrush = Change.Background;
        Change.Foreground = Brushes.White;
        if (it.Allowed && !it.Paused)
        {
            Change.Background = new SolidColorBrush(Color.FromRgb(255, 246, 245));
            Change.BorderBrush = new SolidColorBrush(Color.FromRgb(242, 192, 190));
            Change.Foreground = new SolidColorBrush(Color.FromRgb(171, 45, 43));
        }
        if (it.Allowed && !manager.CanWrite) Change.Content = "进入管理员模式以关闭共享";
        Access.Text = "正在读取权限…";
        var rights = await Task.Run(() => Rules.Rights(s.Sddl));
        if (ticket == selection)
        {
            Access.Text = rights;
            loadingRights = false;
            Change.IsEnabled = !busy && !failed && it.Allowed;
        }
    }

    private void AdminClick(object sender, RoutedEventArgs e) => Elevate();
    private void Elevate()
    {
        if (busy || manager.Demo || manager.CanWrite) return;
        try
        {
            var exe = Environment.ProcessPath!;
            var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory };
            if (System.IO.Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
            if (Process.Start(info) != null) Close();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Status.Text = "已取消提权，仍为只读模式。"; }
        catch (Exception ex) { Warn(ex.Message); }
    }

    private async void ModeClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (!ConfirmPause()) return;
        Manage.Content = "共享管理";
        manager = manager.Demo ? ShareManager.Local() : Demo.Example();
        await LoadShares("");
    }
    private async void RefreshClick(object sender, RoutedEventArgs e) { if (!busy) await LoadShares(); }
    private void Warn(string text) => MessageBox.Show(this, text, "ShareDesk", MessageBoxButton.OK, MessageBoxImage.Warning);

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (busy || failed || Rows.Items.Count == 0) return;
        var items = Rows.Items.Cast<Row>().Select(row => row.Item).ToArray();
        string computer = Computer;
        var save = new SaveFileDialog {
            Title = $"导出当前 {items.Length} 项，包含本地路径和网络路径，请妥善保管",
            Filter = "CSV 文件 (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true,
            FileName = $"ShareDesk-{(manager.Demo ? "Demo" : "Shares")}-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            OverwritePrompt = true
        };
        if (save.ShowDialog(this) != true) return;
        if (!string.Equals(Path.GetExtension(save.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            Warn("请使用 .csv 文件扩展名。");
            return;
        }
        SetBusy(true, "正在导出选中的清单…");
        try
        {
            await File.WriteAllTextAsync(save.FileName, Inventory.ToCsv(items, computer), new UTF8Encoding(true));
            SetBusy(false, $"已导出 {items.Length} 项    ·    {Path.GetFileName(save.FileName)}");
        }
        catch (Exception ex)
        {
            SetBusy(false, "导出清单失败。");
            Warn(ex.Message);
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Unc.Text); Status.Text = "已复制网络路径  " + Unc.Text; }
        catch (Exception) { Warn("剪贴板暂不可用，请稍后重试。"); }
    }

    private async Task Execute(string verb, Settings s, Action op)
    {
        SetBusy(true, $"正在{verb}共享并核对配置，请稍候…");
        try
        {
            await Task.Run(op);
            await LoadShares(s.Name, $"{verb}成功   {s.Name}");
        }
        catch (Exception ex)
        {
            await LoadShares(s.Name, "未能验证操作结果，请核对列表和操作记录。");
            Warn(ex.Message + "\n\n操作未完成或结果待核对。请先查看共享状态，再决定是否重试。");
        }
    }

    private bool Confirm(string verb, Settings s, string detail)
    {
        string mode = manager.Demo ? "演示 · " : "";
        return MessageBox.Show(this, $@"{mode}确认{verb}共享「{s.Name}」？

本地路径    {s.Path}
网络路径    \\{Computer}\{s.Name}

{detail}
{Overlap(s)}".Trim(), mode + verb + "共享", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private async void ChangeClick(object sender, RoutedEventArgs e)
    {
        if (busy || loadingRights || Selected is not Row row || !row.Item.Allowed) return;
        if (!manager.CanWrite) { Elevate(); return; }
        var entry = row.Item;
        string verb = entry.Paused ? "恢复" : "关闭";
        string note = entry.Paused ? "将按保存的共享权限重新发布。请先确认账户仍应拥有访问权。\n" + Access.Text :
            "将保存配置并移除这个共享入口，保留文件和 NTFS 权限。\n请确保客户端已保存文件并断开。检查后新接入的连接仍可能中断，未写入的数据可能丢失。";
        if (!Confirm(verb, entry.Spec, note)) return;
        await Execute(verb, entry.Spec, () => { if (entry.Paused) manager.Restore(entry); else manager.Disable(entry); });
    }

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (!manager.CanWrite) { Elevate(); return; }
        var dialog = new AddWindow(manager.Demo) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not Settings s) return;
        string detail = "网络权限    " + dialog.Permissions + "\n共享加密    " + (s.EncryptData ? "启用" : "未启用") +
            "\n请确认目录及其子目录都适合共享。不会调整 NTFS 权限或防火墙。";
        if (Confirm("新建", s, detail)) await Execute("新建", s, () => manager.Create(s));
    }

    private void InspectClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var path = Selected is { Item.SystemShare: false } selected ? selected.Path : "";
        new ReportWindow(manager, Computer, path) { Owner = this }.ShowDialog();
    }

    private void HistoryClick(object sender, RoutedEventArgs e)
    {
        if (busy || !manager.CanWrite) return;
        try
        {
            var log = manager.History();
            new Window {
                Owner = this, Title = "操作记录  ·  最近 200 条", Width = 790, Height = 480,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, FontSize = 14,
                Content = new TextBox { Text = log.Count > 0 ? string.Join("\r\n\r\n", log) : "暂无操作记录。",
                    IsReadOnly = true, Padding = new Thickness(20), TextWrapping = TextWrapping.Wrap,
                    VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            }.ShowDialog();
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    private void HelpClick(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, "普通共享按共享名列出，同一路径可有多个入口。系统共享仅供查看。\n\n" +
            "进入管理员模式后，可以关闭、恢复或新建共享。仅能恢复通过本工具关闭且保留配置的共享。请先核对本地路径、共享权限与连接数。\n\n" +
            "关闭会移除单个网络入口，其他重叠入口和管理员共享不受影响。实际访问还取决于文件系统权限、网络和防火墙。\n\n" +
            "顶部「共享管理」支持批量开关、定时关闭、编辑共享权限与配置备份恢复。定时计划需保持管理员窗口运行。\n\n" +
            "自动刷新仅在前台空闲时运行。导出清单会保存当前筛选结果中的本地路径和网络路径，不含账户、权限或快照。\n\n" +
            "F5 刷新列表     Ctrl+F 搜索     试用演示不更改本机共享", "使用说明");
}
