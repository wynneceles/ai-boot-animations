#!/bin/zsh
# Windows 的 MediaElement 读取 H.264，扫光透明度由播放器按视频时间恢复。
set -eu
src="${0:A:h}/../assets"
dst="$1"
encode=(-c:v libx264 -preset slow -crf 20 -pix_fmt yuv420p -movflags +faststart)
ffmpeg -v error -y -i "$src/intro_moon.mov" "${encode[@]}" -c:a copy "$dst/intro_moon.mp4"
ffmpeg -v error -y -i "$src/loop_moon.mp4" "${encode[@]}" -an "$dst/loop_moon.mp4"
ffmpeg -v error -y -stream_loop 1 -i "$src/loop_moon.mp4" "${encode[@]}" -an "$dst/loop_moon-x2.mp4"
# 最后一帧全透明，静态背景使用赏月循环首帧。
ffmpeg -v error -y -i "$dst/loop_moon.mp4" -frames:v 1 -update 1 "$dst/intro_moon-last.png"
