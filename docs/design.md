# ShareDesk · Windows 文件夹共享管理方案

在一张列表里查看本机发布的 SMB 文件夹，按共享名关闭、恢复或新建网络入口。程序保留本地文件和 NTFS 权限。首版面向一台 Windows 电脑的管理员，普通用户可以先在只读模式下查看。

> **使用前请留意**　关闭会撤销一个网络入口。请先让客户端保存文件并断开连接。恢复依赖本机保存的原配置和原文件夹。首次真实操作建议在隔离环境里用空目录验收。

![ShareDesk 主界面，使用演示数据](preview.png)

## 01　从查看到恢复

**启动**　打开 `ShareDesk.exe`。在普通权限下启动时，程序读取本机 SMB 列表。顶栏显示计算机名和当前模式。点击「试用演示」可在内存里走一遍关闭、新建和恢复流程，切回本机或退出后演示数据清空。需要直接进入演示时，可运行 `.\ShareDesk.exe --demo`。

| 想做的事 | 操作 | 怎么确认 |
|---|---|---|
| 找到共享目录 | 打开「普通共享」，用 Ctrl+F 搜索共享名、本地路径或 UNC 路径，F5 刷新 | 右侧显示本地路径、可复制的 UNC 路径、加密、连接数、枚举策略和共享权限 |
| 关闭一个共享 | 点击「进入管理员模式」，通过 UAC 后重新选中目标，核对路径、连接数和关联共享，再点「关闭共享」 | 在「已关闭」中找到原名称。文件仍保留在磁盘上 |
| 重新启动共享 | 管理员在「已关闭」选中记录，核对账户和权限后点击「恢复共享」 | 原名称重新上线，核对权限，再用授权账户从客户端验证 |
| 首次共享一个目录 | 「新建共享」选目录，填写共享名和本机或域账户，选择只读或更改，核对后确认 | 共享已发布。客户端还需通过网络、身份验证和文件系统权限检查 |
| 保持列表更新 | 勾选左下角「自动刷新（30 秒）」 | 前台空闲时更新，跳过正在操作或弹窗确认的时段。目标消失或目录改变时取消选中，避免误操作另一项 |
| 查询目录和文件占用 | 点击底栏「目录检查」，选取或填写本地目录，按「查询」 | 列出直接、上级、子目录的普通共享及可复制的网络路径。管理员可查看路径范围内的 SMB 打开项、客户端和账户。查询结果为即时快照，请重新查询以更新，不提供强制断开 |
| 导出当前清单 | 选择分类并输入搜索条件，点击「导出清单」 | 保存带 UTF-8 BOM 的 CSV，包含路径、状态、加密和连接信息。排除账户、ACL、备注与快照。请妥善保管清单 |
| 查看操作结果 | 管理员点击底栏「操作记录」 | 获取本机最近 200 条开始、已验证和异常记录。只看到「开始」时应先刷新核实 |

普通权限下点击需要写入的按钮会请求提权。取消 UAC 后仍保持只读。提权打开新窗口后需要再次选择目标和确认，程序不会自动继续此前的更改。

### 为什么按共享名管理

例如 `D:\团队\图纸` 同时通过 `\\PC\图纸` 和 `\\PC\工程资料` 提供访问，且父级 `D:\团队` 也可能被发布。关闭「图纸」只撤销第一个入口。列表保留每个名称，详情会提醒同一目录及父子目录的其他普通共享。路径比较无法穷尽所有别名、管理员共享和其他网络协议。

「已开启」表示 Windows 报告共享在线，客户端是否能访问还取决于网络、账户、共享 ACL 和 NTFS 权限。「已关闭」仅收录本工具保存过、当前没有同名在线配置的待恢复项。工具无法推断过去被手动删除的共享及其原始权限。系统查询失败会显示错误，避免把故障误报为全部关闭。

## 02　首版范围与部署

| 项目 | 设计选择 |
|---|---|
| 技术栈 | C#、WPF、.NET 10 LTS、Windows PowerShell 5.1 自带的 SmbShare 模块。应用无第三方运行时库、常驻服务或额外数据库 |
| 目标环境 | Windows 11 x64，已安装 .NET 10 Desktop Runtime x64。其他带桌面体验的 Windows 版本需单独验收。编译源码需要 .NET 10 SDK |
| 管理边界 | 本机默认 SMB 实例、非群集的持久目录共享。只操作固定磁盘 NTFS 或 ReFS 上的本地非根目录 |
| 系统保护 | 管理共享只读，保护盘符共享、ADMIN$、SYSVOL、NETLOGON 等。IPC$、打印机等非目录对象不进入列表 |
| 特殊配置 | 群集、临时、作用域、持续可用、影子副本和无法识别或完整还原的已检测策略限制为只读。部分限制会在最终操作检查时提示 |
| 保持原状 | 不删除文件，不改 NTFS 权限，不启停 LanmanServer，不开启 SMB 1，不修改防火墙、发现策略或系统管理共享 |
| 暂不提供 | 远程主机、强制踢出连接、自动定时恢复、复杂拒绝项编辑、DFS 拓扑识别和跨机器迁移 |

**部署建议**　单文件程序依赖 .NET Desktop Runtime，当前构建未进行代码签名。仅从可信来源部署到非管理员无法替换的目录。若公司策略禁止脚本或提权，交由管理员审核签名与策略。不要通过降低执行策略或关闭安全防护来运行。程序只在本机管理 SMB，无需为它开放额外网络端口。

## 03　关闭、恢复与新建

### 共享管理窗口

点击顶部「共享管理」，按 Ctrl 或 Shift 多选，或使用「全选」。本机操作需要管理员模式，演示模式使用内存数据。确认前可核对目标，执行后可逐项查看结果。

- **批量开关**逐个检查连接和配置，跳过状态不符或正在使用的共享。批量开启需要有效关闭快照。某项失败不会回滚其他成功项。
- **定时关闭**按本地日期和 24 小时时间设定一次性计划，可替换或取消。管理员窗口每 10 秒检查一次，可最小化。退出、休眠、切换到演示或操作忙时暂停。恢复后逾期 5 分钟以内补执行，超过则跳过。占用、设置或目录身份变化时跳过且不重试。手动关闭或修改权限会取消相关计划。请在操作记录中核对结果。
- **共享权限**选中一个在线共享，选择或输入账户，添加、修改或移除显式允许项。支持只读、更改及完全控制。保留拒绝项和其他账户，不允许移除最后一个允许项。确认前比较修改前后的权限，通过 [Set-SmbShare](https://learn.microsoft.com/en-us/powershell/module/smbshare/set-smbshare) 更新并回读。
- **配置备份与恢复**把所选共享的路径、配置、共享权限、开关状态和目录标识写入 .sdbak 文件，使用 [Windows DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata) 加密。只支持同机、同一 Windows 用户、同一模式恢复，上限 16 MiB。导入时预览全部记录，重建缺失的在线共享，已关闭项保持关闭。已在线同名共享仅在其他设置一致时还原权限。目录身份或配置冲突时跳过。不含文件、NTFS 权限、定时计划和日志。

### 关闭时先保存，再移除

1. 管理员确认具体共享名、目录、UNC 路径及影响。应用获取跨进程互斥锁，重新读取实际配置，拒绝重名、权限变化、非在线、受保护或连接数未知及非零的对象。
2. 打开目录及其父级的句柄，拒绝重解析点、受保护路径和不支持的磁盘，记录卷序列号及 128 位文件 ID。操作期间不允许通过这些句柄共享删除访问。
3. 将设置写成 `Stopping` 快照，刷新注册表并回读比较。备份失败立即停止。调用系统前核对可用参数，使用 `Get-SmbOpenFile` 检查相关打开文件，重新核对连接和各设置。
4. 仅向 `Remove-SmbShare` 传入唯一匹配的 CIM 对象。重新枚举，确认名称已消失后保存 `Stopped` 并写入结果。命令的免确认参数由应用内确认替代，程序不提供绕过连接检查的按钮。

> **仍有时间差**　检查和 Windows 移除共享分属两次操作，期间新接入的客户端仍可能被断开。未写入磁盘的数据可能丢失。重要目录请安排维护窗口，并让客户端先结束使用。

### 恢复时防止误共享

1. 重新读取快照，确认仍是刚才查看的记录。检查所有共享中是否已有同名对象，并重新打开目录，比较卷与目录 ID。路径不存在、指向链接或目录已被替换时终止。文件 ID 用于降低误认风险，不能替代对目录内容、ACL 与账户现状的人工复核。
2. 保存 `Starting`，把原共享名、路径、原始 SDDL 权限及支持的配置在同一次 `New-SmbShare` 调用中提交。无有效访问控制列表时拒绝恢复，禁止退回通用权限。
3. 回读在线状态、权限和配置。验证通过后将快照标记为 `Restored`，不再显示为待恢复。回读不一致或超时时，共享可能已上线。程序显示告警，保留记录，避免自动删除可能被外部管理员创建的对象。

### 新建共享的默认值

默认填入当前管理员身份，支持显式指定可解析的本机或域账户、组。默认只授予共享读取权限，启用 SMB 加密和基于访问权限的目录枚举。「更改」包含删除能力，需要单独选择。程序拒绝 Everyone 等通用主体。组可能包含多名成员，提交前仍需核对组范围。启用加密时，不支持加密的客户端无法连接。

共享权限决定网络入口允许的操作，文件系统权限仍然生效。程序从安全描述符显示账户或 SID 和允许或拒绝项。列表不计算嵌套组、继承规则及 NTFS 共同决定的最终权限。恢复原配置可能恢复原有的宽泛授权，需先审查。

## 04　C# 工程与数据设计

`ShareDesk.slnx` 包含界面、业务核心和测试三个项目。UI 使用后台任务调用业务层，所有写入由同一个管理器串行处理。界面只发出明确的本机操作请求。

| 文件或接口 | 职责 |
|---|---|
| `ShareDesk.App/MainWindow.xaml` 和配套 C# | 列表、筛选、权限详情、操作确认、UAC、状态与记录。`AddWindow` 负责新建表单 |
| `ShareDesk.Core/Model.cs` | `Settings`、`Live`、`Snapshot`、`Entry` 和规则。按不区分大小写的共享名合并系统记录与快照 |
| `FolderReport.cs`、`ReportWindow.xaml` | 按目录边界匹配共享入口，按需查询 SMB 打开项。占用信息不写入日志或导出清单。没有打开项不等于没有连接 |
| `Management.cs`、`ManageWindow.xaml` | 批量执行、关闭计划、权限与加密备份恢复 |
| `Inventory.cs` | 按分类、名称、本地路径和 UNC 搜索。导出时处理逗号、双引号、换行和可能被表格软件当成公式的字段 |
| `ShareManager.cs` | `List / Disable / Restore / Create`。校验、互斥、备份、回读、结果记录，防止提交过期选择 |
| `WindowsShares.cs`、`SmbBridge.ps1` | `IShareProvider` 的 Windows 实现。使用固定系统 PowerShell 路径和嵌入资源，输入为标准输入 JSON，名称、路径和权限不拼入命令文本。单次子进程等待上限 45 秒 |
| `FolderLock.cs` | Windows 目录句柄、卷和文件 ID、磁盘类型、目录链与重解析点检查 |
| `RegistryVault.cs` | `IVault` 实现。保存机器级恢复配置和最近操作，核对管理员和 SYSTEM 专用 ACL |
| `Demo.cs`、`ShareDesk.Tests` | 内存后端和控制台测试，支持注入故障。演示无真实 SMB 写入和注册表写入 |

### 持久化与恢复状态

管理员写入使用 64 位注册表位置 `HKEY_LOCAL_MACHINE\SOFTWARE\ShareDesk.Local.v1`。每个共享保存一个 `share.共享名` 的 JSON 值。`recent` 保存最近 200 条事件，含时间、执行身份、动作、名称和结果。此处为受 Windows 权限控制的本地数据，未另行加密。管理员可修改记录，不能用作防篡改审计。

| 数据组 | 保存内容 |
|---|---|
| 识别与状态 | Version、Name、Path、FolderId、Time、Stage。每次关闭前更新该名称的快照，保留最近一次配置 |
| 权限与发布 | Sddl、Description、EncryptData、ConcurrentUserLimit、CachingMode、FolderEnumerationMode |
| 可选设置 | CompressData、LeasingMode、DirectoryHandleLeasing、IsolatedTransport。取决于 Windows 提供的属性与参数 |
| 实时数据 | 当前连接数、共享状态和特殊标记来自 Windows。恢复共享不会恢复原客户端会话 |

`Stopping → Stopped → Starting → Restored` 是一次关闭和恢复的状态顺序。系统共享状态与注册表之间没有共同事务。程序重启时优先查询 Windows，再合并未完成的快照。仍有同名共享时以实际配置为准，遇到配置冲突阻止覆盖。没有同名共享且有待恢复快照时提供人工恢复。应用不会在启动时自动修改 SMB。

**备份与卸载**　删除程序不会改变现有共享。需恢复的目录应先完成恢复，或由管理员按组织策略备份上述注册表项并限制备份访问。重装系统或丢失该项后，程序无法找回原共享权限。不得将快照直接导入其他机器。目录内容和文件系统权限需另行备份。

## 05　故障处理与验收

| 遇到的情况 | 处理方法 |
|---|---|
| 读取失败或权限不足 | 检查 Server 服务、Windows PowerShell 与 SmbShare 模块、当前权限和组织策略。恢复查询后刷新，避免重复提交 |
| 客户端正在使用 | 让用户保存、关闭文件并断开相关网络映射，然后刷新。只关闭文件后 Windows 仍可能保留连接。程序不会强行关闭客户端文件 |
| 名称冲突或目录身份变化 | 对照原 UNC、路径、备份和当前访问范围，确认磁盘或目录是否更换。禁止直接覆盖同名共享 |
| 新建或恢复后核对失败 | 先用系统工具核查实际权限和在线情况。若已出现非预期授权，立即由管理员按现场流程限制访问并复查。避免盲目重试 |
| 明明关闭却仍能访问 | 检查同路径别名、父子目录共享、管理员共享及客户端缓存。撤销一个入口不会自动清理所有其他入口 |
| 恢复成功却访问被拒绝 | 核对 UNC、登录身份、组成员、共享 ACL 与 NTFS 权限，再检查客户端 SMB 加密支持、网络与防火墙策略 |

### 已完成的验证

- Release 构建通过，0 个错误、0 个警告。已启动单文件演示程序并检查 WPF 列表、已关闭筛选、搜索、系统保护、创建对话框和切回本机只读模式。
- 37 项自动测试通过，包含备份失败、配置漂移、共享权限、目录标识、操作中断、同名冲突、存储 ACL 策略、重启恢复逻辑、多个别名、UNC 搜索与 CSV 导出。
- 开发机以普通权限读取共享目录和账户信息，未使用管理员权限改动真实共享。界面截图全部使用示例数据。
- 在 GitHub 托管的 Windows Server 2025 隔离虚拟机上，测试账户通过真实 SMB 接口创建、关闭和恢复加密共享，核对 HKLM 快照、共享设置、NTFS ACL 和操作记录。客户端测试使用同一台虚拟机上的回环连接，验证读取成功、写入被拒和打开文件时阻止关闭。可查看 [Windows 工作流记录](https://github.com/weepwood/ShareDesk/actions/workflows/windows.yml)。
- **仍需现场验收。** 不同物理主机之间的访问、域策略、UAC 交互、ReFS 及不同 Windows 版本兼容性未在目标网络中实测。

### 建议在隔离测试机验收

1. 准备空目录和单独的本机测试账户，核对文件夹权限。使用「新建共享」创建唯一名称 `ShareDesk_Test`，只授予读取，要求加密。用已授权和未授权账户分别验证读写边界。
2. 从另一台授权客户端打开测试文件。刷新后尝试关闭，预期被阻止。断开测试连接后记录完整共享配置及共享 ACL。
3. 关闭该入口，确认系统已找不到该共享名、本地文件及 NTFS 权限不变。退出并重开管理员模式，验证「已关闭」仍有记录。
4. 用独立测试目录模拟同名冲突及目录替换，确认两种情况均被拒绝。还原原目录后恢复共享，逐项比较原名称、路径、ACL、加密、缓存和枚举方式。复测客户端访问。
5. 核对操作记录与失败提示。完成后清理隔离测试环境。任何一次回读不一致都应暂停上线，保留原配置并由管理员核查。

以下 PowerShell 命令只查询测试共享和 NTFS 权限。请在关闭前与恢复后分别执行，便于逐项比较。

```powershell
$testName = 'ShareDesk_Test'
$share = Get-SmbShare -Name $testName -ErrorAction Stop
$share | Format-List Name,Path,ShareState,CurrentUsers,SecurityDescriptor,
    EncryptData,ConcurrentUserLimit,CachingMode,FolderEnumerationMode,
    CompressData,LeasingMode,DirectoryHandleLeasing,IsolatedTransport
Get-SmbShareAccess -Name $testName
(Get-Acl -LiteralPath $share.Path).Sddl
```

## 06　构建与技术依据

在源码根目录使用 .NET 10 SDK，运行以下命令。控制台测试默认使用内存共享和本地目录身份检查。附加 `-- --read-only` 后会额外查询真实的本机共享和账户。

```powershell
dotnet build .\ShareDesk.slnx -c Release
dotnet run --project .\ShareDesk.Tests -c Release
dotnet run --project .\ShareDesk.App -c Release -- --demo
dotnet publish .\ShareDesk.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -o .\publish
```

### 微软接口参考

- [Get-SmbShare](https://learn.microsoft.com/en-us/powershell/module/smbshare/get-smbshare) 与 [MSFT_SmbShare](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/smb/msft-smbshare) 说明共享枚举、类型、状态和连接数字段。
- [Remove-SmbShare](https://learn.microsoft.com/en-us/powershell/module/smbshare/remove-smbshare) 说明断开连接及未提交数据丢失的风险。[Get-SmbOpenFile](https://learn.microsoft.com/en-us/powershell/module/smbshare/get-smbopenfile) 提供客户端打开文件列表。
- [New-SmbShare](https://learn.microsoft.com/en-us/powershell/module/smbshare/new-smbshare) 说明安全描述符、加密和缓存参数。[Get-SmbShareAccess](https://learn.microsoft.com/en-us/powershell/module/smbshare/get-smbshareaccess) 用于独立核对共享权限。
- [Windows 管理共享](https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/remove-administrative-shares) 说明系统管理共享的用途。[FILE_ID_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_info) 说明卷标识与文件标识。
- [.NET 支持周期](https://learn.microsoft.com/en-us/dotnet/articles/core/versions/lts-current) 和 [.NET 10 下载](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) 可用于核对运行环境。
