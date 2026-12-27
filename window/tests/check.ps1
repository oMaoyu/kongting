$ErrorActionPreference = 'Stop'
$window = Split-Path -Parent $PSScriptRoot
$check = Join-Path $env:LOCALAPPDATA ('Kutei\Build\check-' + [Guid]::NewGuid().ToString('N'))
$testPackage = Join-Path $check 'package'
$testFile = Join-Path $PSScriptRoot 'Verify.cs'
. "$window\build.ps1" -Output $testPackage
if ($fanFlags.Count) {
    Copy-Item -LiteralPath "$window\FanControl.config" -Destination "$testPackage\Verify.exe.config"
}
& $compiler /nologo /target:exe /main:Verify /platform:x64 /codepage:65001 /optimize+ /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.Security.dll /r:System.Management.dll /r:System.IO.Compression.dll `
    "/win32manifest:$window\app.manifest" "/out:$testPackage\Verify.exe" "/reference:$($refs -join ',')" "/r:$interop" "/r:$decoder" @fanFlags @sources $testFile
if ($LASTEXITCODE -ne 0) { throw '工作台测试编译失败' }
& "$testPackage\Verify.exe" "$check\profile"
if ($LASTEXITCODE -ne 0) { throw '工作台测试失败' }
Write-Output "$check\profile"
