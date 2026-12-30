param([switch]$Aio, [switch]$Prepare)
$ErrorActionPreference = 'Stop'
$dir = if ($Aio) { 'windows-all-in-one\assets\antigravity' } else { 'antigravity\windows\assets' }
if ($Prepare) {
  $env:Path += ";C:\ProgramData\chocolatey\bin"
  $src = 'antigravity\assets'
  $video = @('-c:v','libx264','-preset','veryfast','-crf','23','-pix_fmt','yuv420p')
  ffmpeg -v error -y -i "$src\intro_moon.mov" @video -c:a copy "$dir\intro_moon.mp4"
  if ($LASTEXITCODE) { throw 'moon intro failed' }
  ffmpeg -v error -y -i "$src\loop_moon.mp4" @video -an "$dir\loop_moon.mp4"
  if ($LASTEXITCODE) { throw 'moon loop failed' }
  ffmpeg -v error -y -stream_loop 1 -i "$src\loop_moon.mp4" @video -an "$dir\loop_moon-x2.mp4"
  if ($LASTEXITCODE) { throw 'moon double loop failed' }
  ffmpeg -v error -y -i "$dir\loop_moon.mp4" -frames:v 1 -update 1 "$dir\intro_moon-last.png"
  if ($LASTEXITCODE) { throw 'moon still failed' }
  if ($Aio) {
    $fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    & "$fw\csc.exe" /nologo /codepage:65001 /langversion:5 /out:LibraryChecks.exe windows-all-in-one\src\MediaLibrary.cs windows-all-in-one\tests\LibraryChecks.cs
    if ($LASTEXITCODE) { throw 'library checks compilation failed' }
    & .\LibraryChecks.exe
    if ($LASTEXITCODE) { throw 'library checks failed' }
  }
  return
}
$name = if ($Aio) { 'AIBootAnimations' } else { 'AntigravityBootAnimation' }
$exe = if ($Aio) { "$pwd\windows-all-in-one\$name.exe" } else { "$pwd\build\$name.exe" }
$opts = if ($Aio) { '--profile antigravity --switch-loop-at 10,15' } else { '' }
$log = "$env:LOCALAPPDATA\$name\log.txt"
$before = @(Get-Content $log -Encoding UTF8 -ErrorAction SilentlyContinue).Count
New-Item -ItemType Directory -Force -Path 'out\moon' | Out-Null
$np = Start-Process notepad -WindowStyle Maximized -PassThru
try {
  Start-Sleep 3
  $app = Start-Process $exe -PassThru -ArgumentList "--target-title Notepad $opts --play intro --anim moon --exit-after 21 --moon-shot `"$pwd\out\moon\blade.png`" --shot-at 2,6,7.5,12,18 --shot-dir `"$pwd\out\moon`""
  if (-not $app.WaitForExit(60000)) { $app.Kill(); throw 'moon timed out' }
  if ($app.ExitCode -ne 0) { throw "moon exited with $($app.ExitCode)" }
} finally { $np | Stop-Process -Force -ErrorAction SilentlyContinue }
$new = @(Get-Content $log -Encoding UTF8 | Select-Object -Skip $before)
# Fail even when the loop starts successfully but the foreground was lost.
foreach ($file in 'intro_moon.mp4','loop_moon-x2.mp4','[moon-alpha-start]','[moon-alpha-blade]','[moon-alpha-end]') {
  if (-not ($new | Where-Object { $_.Contains($file) })) { throw "missing $file in log" }
}
if (@(Get-ChildItem out\moon -Filter *.png).Count -ne 6) { throw 'moon screenshots missing' }
if ($Aio -and @($new | Where-Object { $_.Contains('[loop-fade-done]') }).Count -ne 2) { throw 'expected two moon crossfades' }
