#!/bin/zsh
# 维护者用：打包 Windows 四合一 build/AIBootAnimations-Windows.zip（源码 + 脚本 + 四个应用的 H.264 视频和开屏最后一帧），供上传到 GitHub Releases
# 包里自带全部素材：一行安装不用再去单独版的 Release 下载，「背景停在开屏最后一帧」也直接能用
# 用法：./release.sh                 只打包
#       ./release.sh aio-win-v1.0.0  打包并用 gh 发布这个版本（标成「不是最新」）
set -e
cd "${0:A:h}"
# 发版时核对源码里的版本号（src/AIBootAnimations.cs 的 AppInfo.Version）和 tag 一致：托盘「检查更新」拿它判断要不要更新，
# 还会核对新包编出来的 exe 版本号和 tag 一样，对不上就装不上
if [[ -n "$1" ]]; then
  WVER=$(sed -nE 's/.*public const string Version = "([0-9]+\.[0-9]+\.[0-9]+)".*/\1/p' src/AIBootAnimations.cs | head -1)
  [[ "$1" == "aio-win-v$WVER" ]] || { echo "源码里的版本号是 ${WVER:-（没找到）}，和 $1 对不上：先改 src/AIBootAnimations.cs 里的 AppInfo.Version"; exit 1; }
fi
ROOT=..
OUT=build/release/AIBootAnimations-Windows
rm -rf build/release build/AIBootAnimations-Windows.zip; mkdir -p "$OUT/assets"
cp -R src build.ps1 install.ps1 uninstall.ps1 update.ps1 README.md "$OUT/"
cp "$ROOT/LICENSE" "$OUT/"
cp -R assets/fonts "$OUT/assets/"
# 合并版的应用名 → 仓库里单独版的目录（素材原件在 <目录>/assets/）
typeset -A SRC=(claude claude gpt codex antigravity antigravity deepseek deepseek)
for k in claude gpt antigravity deepseek; do
  s="$ROOT/${SRC[$k]}/assets"; d="$OUT/assets/$k"
  mkdir -p "$d"; cp "assets/$k/CREDITS.md" "assets/$k/LICENSE.md" "$d/"
  # 转码参数和单独版 release.sh 一样（很多 Windows 播不了 HEVC）
  ffmpeg -v error -y -i "$s/intro.mp4" -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -c:a aac -b:a 160k "$d/intro.mp4"
  # 开屏最后一帧：按视频轨自己的长度定位到最后 1 秒，-update 1 留下最后一帧
  VDUR=$(ffprobe -v error -select_streams v:0 -show_entries stream=duration -of csv=p=0 "$d/intro.mp4")
  ffmpeg -v error -y -ss "$(awk -v d="$VDUR" 'BEGIN { print (d > 1 ? d - 1 : 0) }')" -i "$d/intro.mp4" -map 0:v:0 -update 1 "$d/intro-last.png"
  [[ -s "$d/intro-last.png" ]] || { echo "抽 $k 的开屏最后一帧失败"; exit 1; }
  ffmpeg -v error -y -i "$s/loop.mp4" -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -an "$d/loop.mp4"
  ffmpeg -v error -y -stream_loop 1 -i "$s/loop.mp4" -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -an "$d/loop-x2.mp4"
  # 程序按修改时间判断：intro-last.png 不能比 intro.mp4 旧、loop-x2.mp4 不能比 loop.mp4 旧。
  # 压缩包里的时间只精确到 2 秒，所以明确拉开 1 分钟
  touch -t "$(date -v-1M +%Y%m%d%H%M.%S)" "$d/intro.mp4" "$d/loop.mp4"
  touch "$d/intro-last.png" "$d/loop-x2.mp4"
  # GPT 还有第二套「龙娘拔剑」：intro_sword / loop_sword，同样转码、抽最后一帧、做连放两遍
  if [[ $k == gpt ]]; then
    for f in intro_sword.mp4 loop_sword.mp4; do [[ -s "$s/$f" ]] || { echo "缺 $s/$f"; exit 1; }; done
    ffmpeg -v error -y -i "$s/intro_sword.mp4" -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -c:a aac -b:a 160k "$d/intro_sword.mp4"
    VDUR=$(ffprobe -v error -select_streams v:0 -show_entries stream=duration -of csv=p=0 "$d/intro_sword.mp4")
    ffmpeg -v error -y -ss "$(awk -v d="$VDUR" 'BEGIN { print (d > 1 ? d - 1 : 0) }')" -i "$d/intro_sword.mp4" -map 0:v:0 -update 1 "$d/intro_sword-last.png"
    [[ -s "$d/intro_sword-last.png" ]] || { echo "抽拔剑开屏最后一帧失败"; exit 1; }
    ffmpeg -v error -y -i "$s/loop_sword.mp4" -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -an "$d/loop_sword.mp4"
    ffmpeg -v error -y -stream_loop 1 -i "$s/loop_sword.mp4" -c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart -an "$d/loop_sword-x2.mp4"
    touch -t "$(date -v-1M +%Y%m%d%H%M.%S)" "$d/intro_sword.mp4" "$d/loop_sword.mp4"
    touch "$d/intro_sword-last.png" "$d/loop_sword-x2.mp4"
  fi
  if [[ $k == antigravity ]]; then zsh "$ROOT/antigravity/windows/moon.sh" "$d"; fi
  echo "$k 素材好了"
done
ditto -c -k --norsrc --noextattr --keepParent "$OUT" build/AIBootAnimations-Windows.zip
echo "压缩包：build/AIBootAnimations-Windows.zip（$(du -h build/AIBootAnimations-Windows.zip | cut -f1)）"
shasum -a 256 build/AIBootAnimations-Windows.zip

# 和单独版、Mac 四合一共用一个仓库：版本号用 aio-win- 开头（Mac 四合一的检查更新只认 aio-v），并且标成「不是最新」。
# 发完记得把 web-install.ps1 里的 $tag 改成新版本号。
if [[ -n "$1" ]]; then
  [[ "$1" == aio-win-* ]] || { echo "版本号要以 aio-win- 开头，例如 aio-win-v1.0.0"; exit 1; }
  gh release create "$1" build/AIBootAnimations-Windows.zip --latest=false ${TARGET:+--target "$TARGET"} --title "Windows 四合一 $1" \
    --notes "${NOTES:-Claude / ChatGPT / Antigravity / DeepSeek 四合一开机动画，Windows 10/11。一行命令安装见 windows-all-in-one/README.md。}"
fi
