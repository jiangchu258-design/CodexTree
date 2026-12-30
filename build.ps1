$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
# GDI+ has no WebP decoder. Package the original pixels using Windows Imaging Component.
Add-Type -AssemblyName PresentationCore
$frame=[Windows.Media.Imaging.BitmapDecoder]::Create([Uri](Join-Path $PSScriptRoot 'frog.webp'),0,1).Frames[0]
$png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
$png.Frames.Add($frame)
$out=[IO.File]::Create((Join-Path $PSScriptRoot 'frog.res.png'))
try {$png.Save($out)} finally {$out.Dispose()}
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:CodexTree.exe /r:System.Web.Extensions.dll "/r:$fx\WPF\UIAutomationClient.dll" "/r:$fx\WPF\UIAutomationTypes.dll" "/r:$fx\WPF\WindowsBase.dll" "/resource:frog.res.png,frog.png" Projects.cs Desktop.cs Frog.cs Dock.cs Canvas.cs Sizing.cs Editing.cs Theme.cs ProjectLayout.cs DailyPlan.cs Completion.cs PlanEditor.cs Workspace.cs Pulse.cs QuickPanel.cs Navigation.cs SideChats.cs NativePair.cs
if ($LASTEXITCODE -ne 0) {throw 'Build failed'}
