using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ShareDesk.Core;

namespace ShareDesk.App;

public partial class ManageWindow : Window
{
    private sealed record Row(Entry? Item, ClosePlan? Plan)
    {
        public string Name => (Item?.Spec ?? Plan!.Spec).Name;
        public string Path => (Item?.Spec ?? Plan!.Spec).Path;
        public string State => Item?.Status ?? "已失效";
        public string Users => Item?.Current?.Users?.ToString() ?? "—";
        public string Due => Plan?.Due.LocalDateTime.ToString("yyyy-MM-dd HH:mm") ?? "—";
    }

    private readonly ShareManager manager;
    private Row[] Rows => Table.SelectedItems.Cast<Row>().ToArray();
    private Result[] last = [];
    private int version;
    public bool Processing { get; private set; }

    public ManageWindow(ShareManager manager, string? name)
    {
        InitializeComponent();
        this.manager = manager;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        if (manager.Demo) Heading.Text = "共享管理 · 演示";
        SetTime(60);
        Loaded += async (_, _) => await RefreshRows(name);
        Closing += (_, args) => args.Cancel = Processing;
    }

    private void SetTime(int minutes)
    {
        var due = DateTime.Now.AddMinutes(minutes);
        Day.SelectedDate = due.Date;
        Time.Text = due.ToString("HH:mm");
    }
    private void Preset(object sender, RoutedEventArgs e) => SetTime(int.Parse((string)((Button)sender).Tag));
    private void SelectClick(object sender, RoutedEventArgs e) => Table.SelectAll();
    private async void ReloadClick(object sender, RoutedEventArgs e) => await RefreshRows();
    private void Lock(bool active)
    {
        Processing = active;
        Table.IsEnabled = Tools.IsEnabled = Reload.IsEnabled = SelectAll.IsEnabled = !active;
    }
    public async Task RefreshRows(string? focus = null, string message = "")
    {
        var names = Rows.Select(r => r.Name).ToArray();
        Lock(true);
        Status.Text = "正在更新列表…";
        try
        {
            var entries = await Task.Run(manager.List);
            var plans = manager.Plans().ToDictionary(p => p.Spec.Name, StringComparer.OrdinalIgnoreCase);
            PlansInfo.Text = $"共有 {plans.Count} 项计划。手动关闭或编辑权限会取消对应计划。";
            var rows = entries.Where(x => !x.SystemShare).Select(x =>
            {
                plans.Remove(x.Spec.Name, out var p);
                return new Row(x,p);
            }).ToList();
            rows.AddRange(plans.Values.Select(p => new Row(null,p)));
            Table.ItemsSource = rows;
            foreach (var row in rows.Where(r => focus != null ? r.Name == focus : names.Contains(r.Name)))
                Table.SelectedItems.Add(row);
            if (Table.SelectedItems.Count == 0 && rows.Count > 0 && focus != null) Table.SelectedIndex = 0;
            if (Table.SelectedItem != null) Table.ScrollIntoView(Table.SelectedItem);
            UpdateSelection();
            Status.Text = message.Length == 0 ? "按 Ctrl 或 Shift 多选。确认前请核对共享名和路径。" : message;
        }
        catch (Exception ex) { Table.ItemsSource = null; Status.Text = "刷新失败：" + ex.Message; }
        finally { Lock(false); }
    }

    private void Selected(object sender, SelectionChangedEventArgs args) => UpdateSelection();
    private async void UpdateSelection()
    {
        int ticket = ++version;
        var rows = Rows;
        Counter.Text = $"已选 {rows.Length} / {Table.Items.Count}    ·    Ctrl / Shift 多选";
        Account.ItemsSource = null;
        Account.Text = "";
        Level.SelectedIndex = 1;
        if (rows.Length != 1 || rows[0].Item is not Entry item || item.Paused)
        {
            Acl.Text = "请选择一个已开启的普通共享。";
            return;
        }
        Acl.Text = "正在读取权限…";
        try
        {
            var data = await Task.Run(() => {
                var acl = new RawSecurityDescriptor(item.Spec.Sddl).DiscretionaryAcl!;
                var users = acl.OfType<QualifiedAce>().Where(x => x.AceQualifier == AceQualifier.AccessAllowed)
                    .Select(x => {
                        try { return x.SecurityIdentifier.Translate(typeof(NTAccount)).Value; }
                        catch { return x.SecurityIdentifier.Value; }
                    }).Distinct().ToArray();
                return (users, text: Rules.Rights(item.Spec.Sddl));
            });
            if (ticket != version) return;
            Acl.Text = data.text;
            Account.ItemsSource = data.users;
        }
        catch { if (ticket == version) Acl.Text = "无法读取权限。"; }
    }

    private bool Review(string title, string text, bool confirm = true)
    {
        var win = new Window { Title = (manager.Demo ? "演示 · " : "") + title, Owner = this, Width = 680,
            Height = Math.Min(500, SystemParameters.WorkArea.Height), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = FontFamily, FontSize = 14, Background = Background };
        var box = new DockPanel { Margin = new Thickness(20) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,12,0,0) };
        buttons.Children.Add(new Button { Content = confirm ? "取消" : "关闭", IsCancel = true, IsDefault = true });
        if (confirm)
        {
            var yes = new Button { Content = "确认" + title, Style = (Style)FindResource("Primary"), Margin = new Thickness(10,0,0,0) };
            yes.Click += (_, _) => win.DialogResult = true;
            buttons.Children.Add(yes);
        }
        DockPanel.SetDock(buttons, Dock.Bottom);
        box.Children.Add(buttons);
        box.Children.Add(new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(14),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top });
        win.Content = box;
        return win.ShowDialog() == true;
    }
    private void DetailsClick(object sender, RoutedEventArgs e) => Review("执行结果", string.Join("\n\n",
        last.Select(x => $"{(x.Success ? "完成" : "跳过或失败")}    {x.Name}\n{x.Message}")), false);

    private async Task Work(Func<Task> op)
    {
        if (Processing) return;
        Lock(true);
        Status.Text = "正在处理，请稍候…";
        try { await op(); }
        catch (Exception ex) { Status.Text = "操作未完成，请刷新核对。"; MessageBox.Show(this, ex.Message, "共享管理"); }
        finally { Lock(false); }
    }

    private async Task Execute(string action, string body, Func<Result[]> run)
    {
        if (!Review(action, body)) { Status.Text = "已取消。"; return; }
        Status.Text = $"正在{action}，请勿退出…";
        last = await Task.Run(run);
        Details.IsEnabled = true;
        int ok = last.Count(x => x.Success);
        await RefreshRows(message: $"{action}完成    成功 {ok} 项    跳过或失败 {last.Length - ok} 项");
        if (ok != last.Length) DetailsClick(this, new RoutedEventArgs());
    }
    private Entry[] Selection()
    {
        var entries = Rows.Select(r => r.Item ?? throw new InvalidOperationException("失效记录仅可取消计划。")).ToArray();
        Rules.Require(entries.Length > 0, "请选择共享。");
        return entries;
    }
    private static string Describe(Entry[] entries) => string.Join("\n\n", entries.Select(e =>
        $"{e.Spec.Name}    {e.Status}    {e.Spec.Path}\n{e.Reason}"));
    private async Task Batch(bool restore)
    {
        var items = Selection();
        string info = restore ? "按保存的权限重新发布以下已关闭共享，请检查授权范围。" :
            "即将移除以下在线入口。请先保存文件并断开连接，检查后新接入的客户端仍可能丢失未写入数据。其他共享入口不受影响。";
        var text = Describe(items);
        if (restore) text += await Task.Run(() => string.Concat(items.Where(e => e.Paused).Select(e => "\n\n" + e.Spec.Name + "\n" + Rules.Rights(e.Spec.Sddl))));
        await Execute(restore ? "批量开启" : "批量关闭", info + "\n逐项执行，失败不影响其他项目。\n\n" + text, () => manager.Batch(items,restore));
    }
    private async void DisableClick(object s, RoutedEventArgs e) => await Work(() => Batch(false));
    private async void RestoreClick(object s, RoutedEventArgs e) => await Work(() => Batch(true));
    private async void ScheduleClick(object s, RoutedEventArgs e) => await Work(async () => {
        var items = Selection();
        var day = Day.SelectedDate ?? throw new InvalidOperationException("请选择日期。");
        var time = TimeOnly.ParseExact(Time.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture);
        var local = DateTime.SpecifyKind(day.Date + time.ToTimeSpan(), DateTimeKind.Unspecified);
        Rules.Require(!TimeZoneInfo.Local.IsInvalidTime(local) && !TimeZoneInfo.Local.IsAmbiguousTime(local) && local > DateTime.Now, "请选择未来且无夏令时歧义的时间。");
        var due = new DateTimeOffset(local);
        await Execute("定时关闭", $"本地时间 {due:yyyy-MM-dd HH:mm zzz}，替换原计划。请保持管理员窗口运行并提前保存文件。到时若有连接则跳过，最后检查后新接入仍有断开风险。\n\n" + Describe(items),
            () => ShareManager.Each(items, x => x.Spec.Name, x => manager.Schedule(x,due)));
    });
    private async void CancelClick(object s, RoutedEventArgs e) => await Work(async () => {
        var plans = Rows.Select(x => x.Plan).OfType<ClosePlan>().ToArray();
        Rules.Require(plans.Length > 0, "请选择有定时计划的记录。");
        await Execute("取消计划", string.Join("\n", plans.Select(x => $"{x.Spec.Name}    {x.Due.LocalDateTime:g}")),
            () => ShareManager.Each(plans,x => x.Spec.Name,manager.Cancel));
    });
    private async void EditClick(object s, RoutedEventArgs e) => await Work(async () => {
        var items = Selection();
        Rules.Require(items.Length == 1 && !items[0].Paused, "请选择一个已开启的共享。");
        var row = items[0];
        var account = Account.Text.Trim();
        Rules.Require(account.Length > 0, "请选择或输入账户。");
        int level = Level.SelectedIndex;
        string acl = await Task.Run(() => Permissions.Change(row.Spec.Sddl, account, level));
        var preview = await Task.Run(() => $"修改前\n{Rules.Rights(row.Spec.Sddl)}\n\n修改后\n{Rules.Rights(acl)}");
        await Execute("修改权限", $"{row.Spec.Name}    {row.Spec.Path}\n只修改 SMB 允许项，保留拒绝项及 NTFS 权限。将取消该共享的关闭计划。\n\n" + preview,
            () => ShareManager.Each(items,x => x.Spec.Name,x => manager.EditAccess(x,acl)));
    });
    private async void BackupClick(object s, RoutedEventArgs e) => await Work(async () => {
        var items = Selection();
        var save = new SaveFileDialog { FileName = $"ShareDesk-{DateTime.Now:yyyyMMdd-HHmmss}.sdbak", Filter = "ShareDesk 备份|*.sdbak", DefaultExt = ".sdbak" };
        if (save.ShowDialog(this) != true) { Status.Text = "已取消。"; return; }
        Rules.Require(Path.GetExtension(save.FileName).Equals(".sdbak",StringComparison.OrdinalIgnoreCase), "请使用 .sdbak 后缀。");
        var bytes = await Task.Run(() => manager.Backup(items));
        var temp = save.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes);
            manager.Decode(await File.ReadAllBytesAsync(temp));
            File.Move(temp, save.FileName, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Status.Text = $"已加密备份 {items.Length} 项并验证可读取。";
    });
    private async void ImportClick(object s, RoutedEventArgs e) => await Work(async () => {
        var dlg = new OpenFileDialog { Filter = "ShareDesk 备份|*.sdbak" };
        if (dlg.ShowDialog(this) != true) { Status.Text = "已取消。"; return; }
        Rules.Require(new FileInfo(dlg.FileName).Length <= 16777216, "备份文件过大。");
        var data = manager.Decode(await File.ReadAllBytesAsync(dlg.FileName));
        var info = await Task.Run(() => string.Join("\n\n", data.Shares.Select(x =>
            $"{x.Spec.Name}    {x.Spec.Path}    {(x.Paused ? "保留关闭状态" : "开启或还原权限")}\n{Rules.Rights(x.Spec.Sddl)}")));
        await Execute("恢复备份", $"备份于 {data.Created.LocalDateTime:g}，共 {data.Shares.Length} 项。\n缺失的在线共享将重新发布。同名且其他选项一致时将覆盖共享权限并取消相关计划。请逐项审阅。\n\n{info}",
            () => ShareManager.Each(data.Shares, x => x.Spec.Name,manager.Import));
    });
}
