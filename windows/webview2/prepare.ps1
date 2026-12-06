# WebView2 实验播放器的依赖准备：下载固定版本的 WebView2 SDK 并校验 SHA-256，编译 scene.dll
# Copyright (C) 2026 shadowdrop122
# 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
# This program is free software under the GNU General Public License v3.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$compiler = Get-Command g++.exe -ErrorAction Stop
if ((& $compiler.Source -dumpmachine) -notlike 'x86_64-w64-mingw32*') {
    throw 'The optional WebView2 build requires x64 MinGW-w64 g++ on PATH.'
}
& $compiler.Source -shared -static -O2 -s "$PSScriptRoot\scene.cpp" -o "$Out\scene.dll" -ldcomp -lole32 -luuid
if ($LASTEXITCODE -ne 0) { throw 'Could not build the DirectComposition bridge.' }

$version = '1.0.4370.26'
$hash = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
$package = [IO.Path]::GetTempFileName()
try {
    $url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg"
    Invoke-WebRequest -UseBasicParsing $url -OutFile $package
    if ((Get-FileHash -Algorithm SHA256 $package).Hash -ne $hash) { throw 'Unexpected WebView2 SDK checksum.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $files = @{
            'lib/net462/Microsoft.Web.WebView2.Core.dll' = 'Microsoft.Web.WebView2.Core.dll'
            'build/native/x64/WebView2Loader.dll' = 'WebView2Loader.dll'
            'LICENSE.txt' = 'WebView2-LICENSE.txt'
            'NOTICE.txt' = 'WebView2-NOTICE.txt'
        }
        foreach ($item in $files.GetEnumerator()) {
            $destination = Join-Path (Resolve-Path $Out).Path $item.Value
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($item.Key), $destination, $true)
        }
    } finally { $archive.Dispose() }
} finally { Remove-Item -LiteralPath $package }
Copy-Item -LiteralPath "$PSScriptRoot\playback.html" -Destination $Out -Force
