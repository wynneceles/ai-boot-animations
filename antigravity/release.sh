#!/bin/zsh
# 维护者用：打包 Mac 通用版 build/AntigravityBootAnimation.zip 和 Windows 版 build/AntigravityBootAnimation-Windows.zip，供上传到 GitHub Releases
# 用法：./release.sh                 只打包
#       ./release.sh gemini-v1.0.0   打包并用 gh 发布这个版本
set -e
cd "${0:A:h}"
# 发版时核对 Windows 版源码里的版本号（windows/src/*BootAnimation.cs 的 AppInfo.Version）和 tag 一致：
# 托盘「检查更新」拿它判断要不要更新，还会核对新包编出来的 exe 版本号和 tag 一样，对不上就装不上。
# 每次发版都要改（哪怕只改了 Mac）：只改 Mac 的发布说明里不写 Windows 段，Windows 用户不会被提示更新
if [[ -n "$1" ]]; then
  WVER=$(sed -nE 's/.*public const string Version = "([0-9]+\.[0-9]+\.[0-9]+)".*/\1/p' windows/src/*BootAnimation.cs | head -1)
  [[ "$1" == "gemini-v$WVER" ]] || { echo "Windows 版源码里的版本号是 ${WVER:-（没找到）}，和 $1 对不上：先改 windows/src/ 里的 AppInfo.Version"; exit 1; }
fi
./build.sh
OUT=build/release/AntigravityBootAnimation
rm -rf build/release build/AntigravityBootAnimation.zip; mkdir -p "$OUT"
ditto build/AntigravityBootAnimation.app "$OUT/AntigravityBootAnimation.app"
cp install.sh uninstall.sh ../LICENSE CREDITS.md "$OUT/"
cp assets/LICENSE.md "$OUT/ASSETS-LICENSE.md"
ditto -c -k --norsrc --noextattr --keepParent "$OUT" build/AntigravityBootAnimation.zip
echo "压缩包：build/AntigravityBootAnimation.zip（$(du -h build/AntigravityBootAnimation.zip | cut -f1)）"

# Windows 版：源码 + 脚本 + H.264 视频（很多 Windows 播不了 HEVC），用户电脑上用系统自带编译器现场编译
WOUT=build/release/AntigravityBootAnimation-Windows
rm -f build/AntigravityBootAnimation-Windows.zip; mkdir -p "$WOUT/assets"
cp -R windows/src windows/build.ps1 windows/install.ps1 windows/uninstall.ps1 windows/update.ps1 "$WOUT/"
cp windows/assets/LibreBodoni-Italic.ttf windows/assets/LibreBodoni-OFL.txt "$WOUT/assets/"
cp ../LICENSE CREDITS.md "$WOUT/"; cp assets/LICENSE.md "$WOUT/ASSETS-LICENSE.md"
ffmpeg -v error -y -i assets/intro.mp4 -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -c:a aac -b:a 160k "$WOUT/assets/intro.mp4"
# 开屏最后一帧存成图片，给「背景停在开屏最后一帧」（静态背景）用；从转好的 H.264 版抽，和 Windows 上播出来的一致（要比 intro.mp4 后生成，程序按修改时间判断图片是否过期）
# 按视频轨自己的长度定位到最后 1 秒（音轨比画面长也不会抽空），只看视频轨；-update 1 让图片一直被覆盖，留下的就是最后一帧
VDUR=$(ffprobe -v error -select_streams v:0 -show_entries stream=duration -of csv=p=0 "$WOUT/assets/intro.mp4")
ffmpeg -v error -y -ss "$(awk -v d="$VDUR" 'BEGIN { print (d > 1 ? d - 1 : 0) }')" -i "$WOUT/assets/intro.mp4" -map 0:v:0 -update 1 "$WOUT/assets/intro-last.png"
[[ -s "$WOUT/assets/intro-last.png" ]] || { echo "抽开屏最后一帧失败"; exit 1; }
ffmpeg -v error -y -i assets/loop.mp4 -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -an "$WOUT/assets/loop.mp4"
# 循环段连放两遍编成一个文件：Windows 版靠两半画面相同做「重叠交接」，接缝不闪（要比 loop.mp4 后生成，程序按修改时间判断用哪个）
ffmpeg -v error -y -stream_loop 1 -i assets/loop.mp4 -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -an "$WOUT/assets/loop-x2.mp4"
zsh windows/moon.sh "$WOUT/assets"
ditto -c -k --norsrc --noextattr --keepParent "$WOUT" build/AntigravityBootAnimation-Windows.zip
echo "压缩包：build/AntigravityBootAnimation-Windows.zip（$(du -h build/AntigravityBootAnimation-Windows.zip | cut -f1)）"

# 和 Claude 版共用一个仓库，所以：版本号用 gemini- 开头，并且标成「不是最新」，
# 免得抢走 Claude 版一行安装要用的 releases/latest。发完记得把 web-install.sh 和 windows/web-install.ps1 里的 TAG 改成新版本号。
if [[ -n "$1" ]]; then
  [[ "$1" == gemini-* ]] || { echo "版本号要以 gemini- 开头，例如 gemini-v1.0.0"; exit 1; }
  gh release create "$1" build/AntigravityBootAnimation.zip build/AntigravityBootAnimation-Windows.zip --latest=false --title "Gemini 开机动画 $1" \
    --notes "${NOTES:-Antigravity 开机动画（Gemini 双剑少女），macOS 13+（Apple 芯片 / Intel）与 Windows 10/11。一行命令安装见 antigravity/README.md。}"
fi
