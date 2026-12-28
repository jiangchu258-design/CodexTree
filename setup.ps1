param([ValidateSet('Install','Uninstall','Restore')][string]$Action='Install')
$ErrorActionPreference='Stop'
$dir=$PSScriptRoot
$exe=Join-Path $dir 'CodexTree.exe'
$state=Join-Path $dir 'state.json'
$link=Join-Path ([Environment]::GetFolderPath('Programs')) 'CodexTree - 会话树.lnk'
$startup=Join-Path ([Environment]::GetFolderPath('Startup')) 'CodexTree - 会话树.lnk'
$wsh=New-Object -ComObject WScript.Shell
function Stop-TreeWindow {
    $procs=Get-Process -Name CodexTree -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
    if(!$procs){return}
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class TreeWindow {
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(IntPtr cls,string title);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint msg,IntPtr p,IntPtr q);
}
"@
    $h=[TreeWindow]::FindWindow([IntPtr]::Zero,'CodexTree · 会话树')
    [uint32]$ownerId=0
    [void][TreeWindow]::GetWindowThreadProcessId($h,[ref]$ownerId)
    $p=$procs | Where-Object { $_.Id -eq $ownerId }
    if(!$p){throw '请从会话树菜单退出工具后重试。'}
    [void][TreeWindow]::PostMessage($h,0x8352,[IntPtr]::Zero,[IntPtr]::Zero)
    if(!$p.WaitForExit(6000)){throw '工具未退出，请稍后重试。'}
}
if($Action -eq 'Uninstall'){
    Stop-TreeWindow
    foreach($path in @($link,$startup)){
        if((Test-Path -LiteralPath $path) -and ($wsh.CreateShortcut($path).TargetPath -eq $exe)){
            Remove-Item -LiteralPath $path
        }
    }
    Write-Output '已退出并移除本用户的开始菜单和登录启动入口。源码、程序和状态保留在安装目录，可重新安装。'
    return
}
if(!(Test-Path -LiteralPath $exe)){throw '找不到 CodexTree.exe'}
if($Action -eq 'Restore'){
    if(!(Test-Path -LiteralPath "$state.bak")){throw '尚无备份。'}
    $backup=[IO.File]::ReadAllBytes("$state.bak")
    $null=Get-Content -LiteralPath "$state.bak" -Raw -Encoding UTF8 | ConvertFrom-Json
    Stop-TreeWindow
    if(Test-Path -LiteralPath $state){Copy-Item -LiteralPath $state -Destination "$state.before-restore" -Force}
    [IO.File]::WriteAllBytes($state,$backup)
}
foreach($path in @($link,$startup)){
    if((Test-Path -LiteralPath $path) -and ($wsh.CreateShortcut($path).TargetPath -ne $exe)){
        throw '存在其他同名快捷方式，已保留原文件。'
    }
}
if($Action -eq 'Install'){
    $auto=$wsh.CreateShortcut($startup)
    $auto.TargetPath=$exe
    $auto.Arguments='--startup'
    $auto.WorkingDirectory=$dir
    $auto.Description='用户登录后启动会话树和奶蛙'
    $auto.Save()
    Write-Output $startup
}
$shortcut=$wsh.CreateShortcut($link)
$shortcut.TargetPath=$exe
$shortcut.WorkingDirectory=$dir
$shortcut.Description='跟随本机 Codex 窗口的会话树'
$shortcut.Save()
if(!(Get-Process -Name CodexTree -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })){
    Start-Process -FilePath $link
}
Write-Output $link
