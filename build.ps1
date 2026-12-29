#requires -Version 7.0
param(
    [string]$Csc,
    [string]$FfmpegArchive
)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    #桌面组件面向 Windows 自带的 .NET Framework。
    $pf86 = [Environment]::GetFolderPath('ProgramFilesX86')
    $refs = Join-Path $pf86 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
    if (!$Csc) {
        $finder = Join-Path $pf86 'Microsoft Visual Studio\Installer\vswhere.exe'
        if (Test-Path -LiteralPath $finder) {
            $Csc = & $finder -latest -products '*' -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
        }
    }
    if (!$Csc -or !(Test-Path -LiteralPath $Csc)) { throw '请通过 -Csc 指定 Visual Studio 的 Roslyn\csc.exe。' }
    if (!(Test-Path -LiteralPath "$refs\PresentationCore.dll")) { throw '缺少 .NET Framework 4.8 Targeting Pack。' }

    $bundle = Join-Path $PSScriptRoot 'target\QingFrame'
    $bin = Join-Path $bundle 'bin'
    $notice = Join-Path $bundle 'licenses'
    New-Item -ItemType Directory -Force -Path $bin,$notice | Out-Null

    cargo build --release --locked --target x86_64-pc-windows-gnullvm --target-dir target
    if ($LASTEXITCODE) { throw 'Rust 组件编译失败。' }
    #使用系统自带的 WinRT 识别组件，不另带 OCR 模型。
    $meta = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
    $sdk = Get-ChildItem -LiteralPath "$meta\References" -Directory | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    $contracts = Get-ChildItem -Path "$sdk\Windows.Foundation.FoundationContract","$sdk\Windows.Foundation.UniversalApiContract" -Recurse -Filter '*.winmd'
    $winrt = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll'
    $references = @(
        "$refs\PresentationCore.dll","$refs\PresentationFramework.dll","$refs\WindowsBase.dll","$refs\System.Xaml.dll",
        "$refs\Facades\System.Runtime.dll","$refs\Facades\System.Runtime.InteropServices.WindowsRuntime.dll",
        "$refs\System.Net.Http.dll","$refs\System.Web.Extensions.dll","$refs\System.Security.dll",$winrt,
        "$meta\UnionMetadata\Facade\Windows.winmd"
        $contracts.FullName
    ) | ForEach-Object { "/r:$_" }
    & $Csc /nologo /target:winexe /platform:x64 /win32manifest:assets\app.manifest /win32icon:assets\app.ico /codepage:65001 /langversion:latest /optimize+ /deterministic+ "/out:$bin\FrameUI.exe" @references /r:System.Drawing.dll 'ui\*.cs'
    if ($LASTEXITCODE) { throw '界面组件编译失败。' }
    Copy-Item -LiteralPath 'target\x86_64-pc-windows-gnullvm\release\QingFrame.exe' -Destination $bundle
    Copy-Item -LiteralPath 'README.md' -Destination $bundle
    Get-ChildItem -LiteralPath 'licenses' -File | Copy-Item -Destination $notice

    #固定采集组件版本，使用前验证官方发布包。
    $version = '2026-12-28-git-d65878e7c9'
    $package = "ffmpeg-$version-essentials_build.7z"
    if (!$FfmpegArchive) {
        $FfmpegArchive = Join-Path $PSScriptRoot "target\$package"
        if (!(Test-Path -LiteralPath $FfmpegArchive)) {
            Invoke-WebRequest -Uri "https://github.com/GyanD/codexffmpeg/releases/download/$version/$package" -OutFile $FfmpegArchive
        }
    }
    $sha = '28E83D3867347E9CC2E004147AD679089F4C517244057FC5A789B0F0D204E464'
    if ((Get-FileHash -LiteralPath $FfmpegArchive -Algorithm SHA256).Hash -ne $sha) { throw 'FFmpeg 压缩包校验不符。' }
    $seven = Join-Path $env:ProgramFiles '7-Zip\7z.exe'
    if (!(Test-Path -LiteralPath $seven)) { throw '请安装 7-Zip。' }
    $media = Join-Path $PSScriptRoot 'target\media'
    & $seven e $FfmpegArchive "-o$media" -y -r ffmpeg.exe LICENSE README.txt
    if ($LASTEXITCODE) { throw '提取 FFmpeg 失败。' }
    Copy-Item -LiteralPath "$media\ffmpeg.exe" -Destination $bin
    Copy-Item -LiteralPath "$media\LICENSE" -Destination "$notice\FFmpeg-GPLv3.txt"
    Copy-Item -LiteralPath "$media\README.txt" -Destination "$notice\FFmpeg-build.txt"
    Write-Host "构建完成  $bundle"
}
finally {
    Pop-Location
}
