using System.Security.Principal;
using System.Windows;
using Microsoft.Win32;
using ShareDesk.Core;
namespace ShareDesk.App;

public partial class AddWindow : Window
{
    private readonly bool demo;
    public Settings? Result { get; private set; }
    public string Permissions { get; private set; } = "";
    public AddWindow(bool demo)
    {
        InitializeComponent();
        this.demo = demo;
        if (demo)
        {
            Info.Text = "演示模式  ·  使用虚拟文件夹和示例账户。";
            Folder.Text = @"D:\团队\新资料";
            ShareName.Text = "新资料";
            Account.Text = @"STUDIO-PC\演示用户";
            Account.IsReadOnly = true;
            Browse.IsEnabled = false;
        }
        else { using var user = WindowsIdentity.GetCurrent(); Account.Text = user.Name; }
    }
    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择本地共享文件夹" };
        if (dialog.ShowDialog(this) != true) return;
        Folder.Text = dialog.FolderName;
        if (string.IsNullOrWhiteSpace(ShareName.Text)) ShareName.Text = dialog.SafeFolderName;
    }
    private async void NextClick(object sender, RoutedEventArgs e)
    {
        string name = ShareName.Text.Trim(), folder = Folder.Text.Trim().TrimEnd('\\'), account = Account.Text.Trim();
        bool change = Modify.IsChecked == true, encrypt = Encryption.IsChecked == true;
        try
        {
            IsEnabled = false;
            Result = demo ? new Settings(name, folder, change ? "D:(A;;0x1301bf;;;BU)" : "D:(A;;0x1200a9;;;BU)", EncryptData: encrypt) :
                await Task.Run(() => Rules.NewShare(name, folder, account, change, encrypt));
            Rules.Valid(Result);
            Permissions = account + (change ? "  ·  更改（含删除）" : "  ·  只读");
            if (IsVisible) DialogResult = true;
        }
        catch (Exception ex) { if (IsVisible) MessageBox.Show(this, ex.Message, "请核对共享配置"); }
        finally { IsEnabled = true; }
    }
}
