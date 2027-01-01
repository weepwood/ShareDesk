# Compiled as a resource. Standard input contains JSON data, never executable text.
$ErrorActionPreference = 'Stop'
$WarningPreference = 'SilentlyContinue'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
try {
    Import-Module (Join-Path $PSHOME 'Modules\SmbShare\SmbShare.psd1') -ErrorAction Stop
    $q = ConvertFrom-Json -InputObject ([Console]::In.ReadToEnd())

    function Read-Folders {
        @(Get-SmbShare -IncludeHidden -ErrorAction Stop) | Where-Object { [string]$_.ShareType -eq 'FileSystemDirectory' }
    }
    function Describe($i) {
        $reason = ''
        if ($i.Scoped -or $i.ScopeName -ne '*' -or [string]$i.AvailabilityType -ne 'NonClustered' -or
            [string]$i.SmbInstance -ne 'Default' -or $i.Temporary -or $i.ContinuouslyAvailable -or
            $i.Infrastructure -or $i.ShadowCopy -or $i.IdentityRemoting -or $i.CATimeout -or
            ($i.QoSPolicyId -and ([guid]$i.QoSPolicyId -ne [guid]::Empty)) -or
            ($null -ne $i.QoSFlowScope -and [string]$i.QoSFlowScope -ne 'File')) {
            $reason = '此共享有群集、临时或特殊策略，仅供查看。'
        }
        $spec = [ordered]@{
            Name = [string]$i.Name
            Path = [string]$i.Path
            Sddl = [string]$i.SecurityDescriptor
            Description = [string]$i.Description
            EncryptData = [bool]$i.EncryptData
            CachingMode = [string]$i.CachingMode
            FolderEnumerationMode = [string]$i.FolderEnumerationMode
            ConcurrentUserLimit = [uint32]$i.ConcurrentUserLimit
            CompressData = $i.CompressData
            LeasingMode = $(if ($null -ne $i.LeasingMode) { [string]$i.LeasingMode } else { $null })
            DirectoryHandleLeasing = $i.DirectoryHandleLeasing
            IsolatedTransport = $i.IsolatedTransport
        }
        [ordered]@{ Spec = $spec; Users = $i.CurrentUsers; State = [string]$i.ShareState
                    Special = [bool]$i.Special; Restriction = $reason }
    }
    function ParametersFor($s) {
        $p = @{ Name = $s.Name; Path = $s.Path; SecurityDescriptor = $s.Sddl
                EncryptData = $s.EncryptData; CachingMode = $s.CachingMode
                FolderEnumerationMode = $s.FolderEnumerationMode
                ConcurrentUserLimit = [uint32]$s.ConcurrentUserLimit }
        if ($s.Description) { $p.Description = $s.Description }
        $available = (Get-Command SmbShare\New-SmbShare).Parameters
        foreach ($k in @('CompressData','LeasingMode','DirectoryHandleLeasing','IsolatedTransport')) {
            if ($null -ne $s.$k) {
                if (!$available.ContainsKey($k)) { throw "此系统无法恢复参数 $k。" }
                $p[$k] = $s.$k
            }
        }
        return $p
    }
    $result = @()
    $files = @()
    if ($q.Action -eq 'list') {
        $result = @(Read-Folders | ForEach-Object { Describe $_ })
    } else {
        $user = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
        if (!$user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw '需要管理员权限。' }
        if ($q.Action -eq 'openFiles') {
            $dir = ([string]$q.Folder).TrimEnd('\')
            if (!$dir) { throw '请指定目录。' }
            $files = @(Get-SmbOpenFile -IncludeHidden -ErrorAction Stop | ForEach-Object {
                $path = [string]$_.Path
                if ($path -eq $dir -or $path.StartsWith(($dir + '\'), [StringComparison]::OrdinalIgnoreCase)) {
                    [ordered]@{ Path = $path; Client = [string]$_.ClientComputerName; Account = [string]$_.ClientUserName }
                }
            })
        } else {
        $s = $q.Spec
        $params = ParametersFor $s
        if ($q.Action -in @('remove','edit')) {
            $root = $s.Path.TrimEnd('\')
            foreach ($file in @(Get-SmbOpenFile -IncludeHidden -ErrorAction Stop)) {
                $path = [string]$file.Path
                if (!$path -or $path -eq $root -or $path.StartsWith(($root + '\'), [StringComparison]::OrdinalIgnoreCase)) {
                    throw '存在打开的 SMB 文件或无法确认其位置，请等待用户断开后再试。'
                }
            }
            $matchesByName = @(Read-Folders | Where-Object { $_.Name -eq $s.Name })
            if ($matchesByName.Count -ne 1) { throw '共享已变化，请刷新。' }
            $before = Describe $matchesByName[0]
            if ($before.Special -or $before.Restriction -or $before.State -ne 'Online' -or
                $null -eq $before.Users -or $before.Users -ne 0) { throw '共享受保护或有活动连接，关闭已取消。' }
            foreach ($k in $before.Spec.Keys) {
                if (($null -eq $before.Spec[$k]) -ne ($null -eq $s.$k) -or
                    ![string]::Equals([string]$before.Spec[$k], [string]$s.$k, [StringComparison]::Ordinal)) {
                    throw "共享配置已变化 ($k)，关闭已取消。"
                }
            }
            if ($q.Action -eq 'edit') {
                if (!$q.Descriptor) { throw '缺少权限配置。' }
                Set-SmbShare -InputObject $matchesByName[0] -SecurityDescriptor $q.Descriptor -Force -Confirm:$false -ErrorAction Stop | Out-Null
            } else {
                Remove-SmbShare -InputObject $matchesByName[0] -Force -Confirm:$false -ErrorAction Stop | Out-Null
            }
        } elseif ($q.Action -eq 'create') {
            if (@(Get-SmbShare -IncludeHidden | Where-Object { $_.Name -eq $s.Name }).Count) { throw '已存在同名共享。' }
            New-SmbShare @params -Confirm:$false -ErrorAction Stop | Out-Null
        } else { throw '不支持该操作。' }
        }
    }
    [Console]::Out.Write((ConvertTo-Json -InputObject @{ Items = $result; Files = $files } -Compress -Depth 6))
} catch {
    [Console]::Out.Write((ConvertTo-Json -InputObject @{ Error = $_.Exception.Message } -Compress))
    exit 1
}
