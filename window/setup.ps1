param([string]$Output = (Join-Path (Split-Path -Parent $PSScriptRoot) '空庭安装.exe'), [switch]$Verify)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$build = Join-Path $env:LOCALAPPDATA 'Kutei\Build'
$work = Join-Path $build ('setup-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $work 'app'
$setup = Join-Path $PSScriptRoot 'setup'
$flags = @('/nologo','/codepage:65001','/platform:anycpu','/optimize+','/r:Microsoft.CSharp.dll',
    "/win32icon:$PSScriptRoot\app.ico","/win32manifest:$PSScriptRoot\app.manifest")

# 只打包干净构建，避免把使用中的目录或本机配置带入安装程序。
& "$PSScriptRoot\build.ps1" -Output $app -Installer | Out-Host
$fanList = Join-Path $app 'FanControl.files.txt'
if (Test-Path -LiteralPath $fanList) { $flags += "/resource:$fanList,fanfiles" }
$files = Get-ChildItem -LiteralPath $app -Recurse -File | ForEach-Object { $_.FullName.Substring($app.Length + 1) }
[IO.File]::WriteAllLines("$work\files.txt", [string[]]$files)
& $compiler /target:winexe @flags "/resource:$work\files.txt,files" "/out:$app\卸载空庭.exe" "$setup\Installation.cs" "$setup\Uninstall.cs"
if ($LASTEXITCODE -ne 0) { throw '无法编译卸载程序。' }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, "$work\package.zip")
$flags += @('/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll',"/resource:$work\package.zip,package",
    "$setup\Installation.cs","$setup\EnvironmentCheck.cs","$setup\Setup.cs")
if ($Verify) {
    & $compiler /target:exe /main:Check "/out:$work\Check.exe" @flags "$setup\Check.cs"
    if ($LASTEXITCODE -ne 0) { throw '无法编译安装测试。' }
    & "$work\Check.exe" $work
    if ($LASTEXITCODE -ne 0) { throw '安装测试未通过。' }
}
& $compiler /target:winexe "/out:$Output" @flags
if ($LASTEXITCODE -ne 0) { throw '无法编译安装程序。' }
if ((Resolve-Path -LiteralPath $work).Path -eq $work -and (Split-Path -Parent $work) -eq $build) {
    Remove-Item -LiteralPath $work -Recurse -Force
}
Write-Output $Output
