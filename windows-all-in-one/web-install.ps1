# One-line install (Windows 10/11):
#   irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/windows-all-in-one/web-install.ps1 | iex
# Installs to the non-system drive with the most free space (e.g. D:\AIBootAnimations\AIBootAnimations), C: only as a fallback.
# The program runs from that folder, so keep it. Pick a parent folder yourself:  $env:GBA_DIR = 'E:\Apps'; irm ... | iex
# The package already contains all four animations, nothing else is downloaded.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
# Shares the repo with the single editions and the Mac all-in-one, so pin the tag here. Bump it with every release.
$tag = 'aio-win-v1.0.0'
$url = "https://github.com/wynneceles/ai-boot-animations/releases/download/$tag/AIBootAnimations-Windows.zip"
if ($env:GBA_ZIP_URL) { $url = $env:GBA_ZIP_URL }
function Test-Writable([string]$p) {
  try { New-Item -ItemType Directory -Force -Path $p | Out-Null; $f = Join-Path $p ('.w' + [guid]::NewGuid().ToString('N')); [IO.File]::WriteAllText($f, ''); Remove-Item $f -Force; return $true } catch { return $false }
}
$dir = $env:GBA_DIR
if (-not $dir) {
  $disks = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' -ErrorAction SilentlyContinue | Where-Object { $_.DeviceID -ne $env:SystemDrive -and $_.FreeSpace -gt 1GB } | Sort-Object FreeSpace -Descending)
  foreach ($d in $disks) { $p = "$($d.DeviceID)\AIBootAnimations"; if (Test-Writable $p) { $dir = $p; break } }
  if (-not $dir) { $dir = "$env:LOCALAPPDATA\Programs" }
}
$app = Join-Path $dir 'AIBootAnimations'
# Download and unpack next to the install folder, not in C:\...\Temp
$tmp = Join-Path $dir ('.gba-' + [guid]::NewGuid().ToString('N'))
if (-not (Test-Writable $tmp)) { $tmp = Join-Path $env:TEMP ('gba-' + [guid]::NewGuid().ToString('N')); New-Item -ItemType Directory -Force -Path $tmp | Out-Null }
try {
  Write-Host "Downloading AI Boot Animations all-in-one (~190 MB) -> $app ..."
  Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile "$tmp\pkg.zip"
  Expand-Archive -Path "$tmp\pkg.zip" -DestinationPath "$tmp\pkg" -Force
  $src = "$tmp\pkg\AIBootAnimations-Windows"
  if (-not (Test-Path "$src\install.ps1")) { throw "install.ps1 not found in the package" }
  # Updating: stop the running copy first, its exe and videos are locked while it runs
  Get-Process AIBootAnimations -ErrorAction SilentlyContinue | Stop-Process -Force
  Get-Process AIBootAnimations -ErrorAction SilentlyContinue | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
  Start-Sleep -Milliseconds 300
  New-Item -ItemType Directory -Force -Path $app | Out-Null
  Copy-Item "$src\*" $app -Recurse -Force
  & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $app 'install.ps1')
  if ($LASTEXITCODE) { throw "install.ps1 failed (exit code $LASTEXITCODE)" }
} finally {
  Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
