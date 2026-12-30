$ErrorActionPreference = 'Stop'
$base = $PSScriptRoot
$version = '0.4.0'
$name = "CodexTree-v$version-windows-x64"
$destination = Join-Path $base 'dist'
$null = New-Item -ItemType Directory -Force -Path $destination
$zip = Join-Path $destination "$name.zip"
$files = @(
    'CodexTree.exe','worker.py','activity.py','rpc.py','changes.py','project_archive.py',
    'Install.cmd','Restore.cmd','Uninstall.cmd','setup.ps1',
    'README.md','docs/guide.md','docs/canvas.png','docs/side-chats.png','docs/night.png',
    'docs/workspace.png','docs/busy.png','docs/approval.png','docs/popup.png'
)
Push-Location $base
try {
    & (Join-Path $base 'build.ps1')
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $out = [IO.File]::Open($zip, [IO.FileMode]::Create, [IO.FileAccess]::Write)
    try {
        $archive = [IO.Compression.ZipArchive]::new($out, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($item in $files) {
                $path = Join-Path $base $item
                if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing required release file $item" }
                $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $path, "CodexTree/$item")
            }
        } finally { $archive.Dispose() }
    } finally { $out.Dispose() }
    $digest = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256", "$digest  $name.zip" + [Environment]::NewLine, [Text.Encoding]::ASCII)
    Write-Output $zip
} finally { Pop-Location }
