param([string]$Output = (Join-Path (Split-Path -Parent $PSScriptRoot) '空庭'), [switch]$Installer)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $Output 'assets'
$version = '1.0.4402.50'
$sdk = Join-Path $env:LOCALAPPDATA "Kutei\Build\WebView2-$version"
$lib = Join-Path $sdk 'lib\net462'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath "$lib\Microsoft.Web.WebView2.WinForms.dll")) {
    [void](New-Item -ItemType Directory -Force -Path (Split-Path -Parent $sdk))
    $package = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg"
    Invoke-WebRequest -Uri $package -OutFile "$sdk.zip"
    Expand-Archive -LiteralPath "$sdk.zip" -DestinationPath $sdk -Force
}
[void](New-Item -ItemType Directory -Force -Path "$assets\wallpapers")
$barcodeVersion = '0.16.11'
$barcode = Join-Path $env:LOCALAPPDATA "Kutei\Build\ZXing.Net-$barcodeVersion"
$decoder = Join-Path $barcode 'lib\net48\zxing.dll'
$license = Join-Path $barcode 'ZXing.Net-LICENSE.txt'
if (!(Test-Path -LiteralPath $decoder)) {
    $package = "https://api.nuget.org/v3-flatcontainer/zxing.net/$barcodeVersion/zxing.net.$barcodeVersion.nupkg"
    Invoke-WebRequest -Uri $package -OutFile "$barcode.zip"
    if ((Get-FileHash -LiteralPath "$barcode.zip").Hash -ne '7D39234D668E558B3D374D18116ED57021D7C0DF482801F1E1DB4F1DB9314EC3') {
        throw '二维码组件校验失败。'
    }
    Expand-Archive -LiteralPath "$barcode.zip" -DestinationPath $barcode -Force
}
if (!(Test-Path -LiteralPath $license)) {
    Invoke-WebRequest -Uri 'https://www.apache.org/licenses/LICENSE-2.0.txt' -OutFile "$barcode\Apache-2.0.txt"
    @("ZXing.Net $barcodeVersion by Michael Jahn", 'https://github.com/micjahn/ZXing.Net', '',
        [IO.File]::ReadAllText("$barcode\Apache-2.0.txt")) | Set-Content -LiteralPath $license -Encoding UTF8
}
$refs = @("$lib\Microsoft.Web.WebView2.Core.dll", "$lib\Microsoft.Web.WebView2.WinForms.dll")
$exe = Join-Path $Output '空庭.exe'
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | Select-Object -ExpandProperty FullName
foreach ($shared in 'RepoCatalog','GitProcess','WorkspaceFilter','GitReader','RemoteCache') {
    $sources += Join-Path $root "review\$shared.cs"
}
$options = @("/win32icon:$PSScriptRoot\app.ico","/win32manifest:$PSScriptRoot\app.manifest","/reference:$($refs -join ',')","/out:$exe")
$interop = Join-Path $sdk 'Desktop.Automation.dll'
if (!(Test-Path -LiteralPath $interop)) {
    & $compiler /nologo /platform:x64 /codepage:65001 "/out:$sdk\Import.exe" "$PSScriptRoot\sdk\ImportAutomation.cs"
    if ($LASTEXITCODE -ne 0) { throw '无法构建系统接口导入工具' }
    & "$sdk\Import.exe" $interop
    if ($LASTEXITCODE -ne 0) { throw '无法导入系统媒体控件' }
}
$options += "/r:$interop", "/r:System.Management.dll", "/r:$decoder"
$fanFlags = @()
$fanFolder = Join-Path ${env:ProgramFiles(x86)} 'FanControl'
$fanList = Join-Path $PSScriptRoot 'FanControl.files.txt'
$fanFiles = Get-Content -LiteralPath $fanList -Encoding UTF8 | ForEach-Object { Join-Path $fanFolder $_ }
if (!($fanFiles | Where-Object { !(Test-Path -LiteralPath $_ -PathType Leaf) })) {
    $fanFlags = @('/define:FANCONTROL', "/reference:$($fanFiles -join ',')")
    $options += $fanFlags
    Copy-Item -LiteralPath "$PSScriptRoot\FanControl.config" -Destination "$exe.config"
    # 安装程序只携带清单，目标电脑从它自己的 FanControl 安装目录取库。
    if ($Installer) { Copy-Item -LiteralPath $fanList -Destination $Output }
    else { Copy-Item -LiteralPath $fanFiles -Destination $Output }
}
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.Security.dll /r:System.IO.Compression.dll @options @sources
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/out:$Output\Kutei.Restore.exe" `
    "$PSScriptRoot\Taskbar.cs" "$PSScriptRoot\guard\TaskbarGuard.cs"
if ($LASTEXITCODE -ne 0) { throw '编译任务栏恢复组件失败' }
Copy-Item -LiteralPath $refs -Destination $Output
Copy-Item -LiteralPath $interop -Destination $Output
Copy-Item -LiteralPath $decoder,$license -Destination $Output
Copy-Item -LiteralPath "$sdk\runtimes\win-x64\native\WebView2Loader.dll" -Destination $Output
Copy-Item -LiteralPath "$sdk\LICENSE.txt","$sdk\NOTICE.txt" -Destination $Output
Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Extension -in '.html','.js','.css' } | Copy-Item -Destination $assets
Copy-Item -LiteralPath "$root\wallpapers\steins.png","$root\wallpapers\stage.png","$root\wallpapers\pokemon.jpg" -Destination "$assets\wallpapers"
$review = Join-Path $root 'review'
$reviewAssets = Join-Path $Output 'review'
[void](New-Item -ItemType Directory -Force -Path $reviewAssets)
$reviewSources = Get-ChildItem -LiteralPath $review -File -Filter '*.cs' | Select-Object -ExpandProperty FullName
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /r:System.Web.Extensions.dll `
    "/win32icon:$PSScriptRoot\app.ico" "/win32manifest:$PSScriptRoot\app.manifest" `
    "/reference:$($refs -join ',')" "/out:$Output\空庭 Git 审阅.exe" @reviewSources
if ($LASTEXITCODE -ne 0) { throw 'Git 审阅编译失败' }
Get-ChildItem -LiteralPath $review -File | Where-Object { $_.Extension -in '.html','.js','.css' } | Copy-Item -Destination $reviewAssets
Write-Output $exe
