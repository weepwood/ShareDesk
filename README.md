# ShareDesk

[![Windows 构建与测试](https://github.com/weepwood/ShareDesk/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/weepwood/ShareDesk/actions/workflows/windows.yml)

用一个中文桌面窗口管理本机的 Windows SMB 文件夹共享。搜索共享名称、本地目录或网络路径，查看连接数和权限，按需关闭共享，并从保存的配置中恢复。

**Windows x64 · C# · WPF · .NET 10**　　[设计与验收方案](docs/design.md)　·　[自动构建](https://github.com/weepwood/ShareDesk/actions/workflows/windows.yml)

![ShareDesk 主窗口，使用演示数据](docs/preview.png)

## 先试用

1. 准备 Windows 11 x64、[.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) 和 Windows 自带的 PowerShell 5.1 / SmbShare 模块。
2. 登录 GitHub，在 [Windows 工作流](https://github.com/weepwood/ShareDesk/actions/workflows/windows.yml) 中打开最近一次成功的 `main` 构建，下载 **Artifacts** 下的 `ShareDesk-win-x64` 并解压。也可以直接从源码编译。
3. 双击 `ShareDesk.exe` 进入本机视图。普通权限下只读。使用「试用演示」或运行 `.\ShareDesk.exe --demo`，即可在内存中体验开关和恢复流程。

当前可执行文件未签名。请核对来源后再运行，真实修改需要管理员权限。

## 日常使用

| 任务 | 操作 |
| --- | --- |
| 查看本机共享 | 用 `Ctrl+F` 搜索 `资料`、`D:\团队` 或 `\\PC\资料`。按 `F5` 刷新，或启用前台每 30 秒自动刷新 |
| 关闭一个入口 | 进入管理员模式，核对共享名称、目录和连接数。程序保存并回读配置后再移除共享，保留文件和 NTFS 权限 |
| 恢复原共享 | 在「已关闭」中选择记录。程序核对目录身份、同名冲突与原权限，恢复后再次检查 Windows 返回的配置 |
| 新建共享 | 选择本地文件夹和指定账户。默认只读、要求加密，支持更改权限 |
| 目录检查 | 在主窗口底部打开，输入目录后查询同名路径、上级和子目录的共享。管理员可查看该目录下的 SMB 打开项、客户端和账户 |
| 导出清单 | 保存当前分类及搜索结果为 UTF-8 CSV。包含本地和网络路径，不含账户、权限描述符、备注或快照 |

> [!IMPORTANT]
> 移除 SMB 共享可能断开客户端并造成未保存数据丢失。请先保存文件、退出程序并断开相关网络映射。应用会检查连接及打开文件，检查后仍可能有新连接进入。详见 [Microsoft 的移除共享说明](https://learn.microsoft.com/en-us/powershell/module/smbshare/remove-smbshare)。

每个共享名称对应一个入口。别名、上级目录和管理共享可能仍可提供访问。只有通过本工具关闭且保留了本机快照的共享，才可从「已关闭」恢复。系统管理共享只读。首版不管理远程主机、群集、临时共享或特殊策略。

## 共享管理窗口

点击顶部「共享管理」，按 Ctrl 或 Shift 多选，或使用「全选」。本机操作需要管理员模式，演示模式使用内存数据。确认前可核对目标，执行后可逐项查看结果。

- **批量开关**逐个检查连接和配置，跳过状态不符或正在使用的共享。批量开启需要有效关闭快照。某项失败不会回滚其他成功项。
- **定时关闭**按本地日期和 24 小时时间设定一次性计划，可替换或取消。管理员窗口每 10 秒检查一次，可最小化。退出、休眠、切换到演示或操作忙时暂停。恢复后逾期 5 分钟以内补执行，超过则跳过。占用、设置或目录身份变化时跳过且不重试。手动关闭或修改权限会取消相关计划。请在操作记录中核对结果。
- **共享权限**选中一个在线共享，选择或输入账户，添加、修改或移除显式允许项。支持只读、更改及完全控制。保留拒绝项和其他账户，不允许移除最后一个允许项。确认前比较修改前后的权限，通过 [Set-SmbShare](https://learn.microsoft.com/en-us/powershell/module/smbshare/set-smbshare) 更新并回读。
- **配置备份与恢复**把所选共享的路径、配置、共享权限、开关状态和目录标识写入 .sdbak 文件，使用 [Windows DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata) 加密。只支持同机、同一 Windows 用户、同一模式恢复，上限 16 MiB。导入时预览全部记录，重建缺失的在线共享，已关闭项保持关闭。已在线同名共享仅在其他设置一致时还原权限。目录身份或配置冲突时跳过。不含文件、NTFS 权限、定时计划和日志。

![共享管理](docs/management.png)

## 排查目录共享

选中共享后点击「目录检查」，也可手动指定其他本地目录。双重共享可能让同一文件通过多个入口访问。上级共享会显示指向所查目录的网络路径，子目录入口仅覆盖局部。目录检查按路径匹配，不代表实际可访问。占用列表仅供查看，涉及账户信息，请勿上传真实截图。

![目录检查演示](docs/report.png)

## 从源码构建

安装 [.NET 10 SDK x64](https://dotnet.microsoft.com/download/dotnet/10.0)，在源码根目录使用 PowerShell 运行以下命令。

```powershell
dotnet build .\ShareDesk.slnx -c Release
dotnet run --project .\ShareDesk.Tests -c Release
dotnet run --project .\ShareDesk.App -c Release -- --demo
```

生成依赖 .NET Desktop Runtime 的单文件程序。

```powershell
dotnet publish .\ShareDesk.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -o .\publish
```

## 测试与数据

- 默认测试使用内存共享和本地目录标识检查。加上 `-- --read-only` 可额外检查本机 Windows 查询和账户解析，不改动现有共享。
- [Windows 工作流](.github/workflows/windows.yml) 对主分支执行独立的 SMB 集成测试。它仅在一次性 GitHub 托管虚拟机内创建临时测试目录和加密共享。拉取请求运行构建与普通测试，跳过真实共享操作。
- 快照和最近 200 条操作记录保存在 `HKLM\SOFTWARE\ShareDesk.Local.v1`，仅允许本机管理员和 SYSTEM 访问。不应将快照、真实清单或含有账户及路径的截图上传至公共仓库。

详细的管理边界、存储结构、故障处理和隔离环境验收步骤见[完整方案](docs/design.md)。
