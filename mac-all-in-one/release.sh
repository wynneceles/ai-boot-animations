#!/bin/zsh
# 维护者用：打包 Mac 四合一通用版 build/AIBootAnimations.zip，供上传到 GitHub Releases
# 用法：./release.sh            只打包
#       ./release.sh --publish  打包并用 gh 发布 VERSION 对应的版本（aio-v<VERSION>）
#       ./release.sh aio-v1.0.0 打包并发布（会校验参数与 VERSION 一致）
set -e
cd "${0:A:h}"

[[ -f VERSION ]] || { echo "找不到 VERSION 文件"; exit 1; }
VERSION=$(tr -d '[:space:]' < VERSION)
[[ -n "$VERSION" ]] || { echo "VERSION 文件为空"; exit 1; }
TAG="aio-v${VERSION}"

if (( $# > 1 )); then
  echo "用法：./release.sh [--publish | $TAG]"
  exit 1
fi

PUBLISH=0
if [[ -n "$1" ]]; then
  if [[ "$1" == "--publish" || "$1" == "$TAG" ]]; then
    PUBLISH=1
  else
    echo "参数 $1 与 VERSION 对应的标签 $TAG 不一致"
    exit 1
  fi
fi

if (( PUBLISH )); then
  WEB_TAG=$(sed -nE "s/^TAG=['\"]([^'\"]+)['\"].*/\1/p" web-install.sh | head -n 1)
  if [[ "$WEB_TAG" != "$TAG" ]]; then
    echo "web-install.sh 里的 TAG（${WEB_TAG:-未找到}）与 VERSION 对应的标签 $TAG 不一致，请先更新 web-install.sh"
    exit 1
  fi
fi

./build.sh
OUT=build/release/AIBootAnimations
rm -rf build/release build/AIBootAnimations.zip; mkdir -p "$OUT"
ditto build/AIBootAnimations.app "$OUT/AIBootAnimations.app"
cp install.sh uninstall.sh ../LICENSE "$OUT/"
# 四段动画各自的素材授权都要带上
cp ../claude/assets/LICENSE.md "$OUT/ASSETS-LICENSE-Claude.md"
cp ../codex/assets/LICENSE.md "$OUT/ASSETS-LICENSE-GPT.md"
cp ../antigravity/assets/LICENSE.md "$OUT/ASSETS-LICENSE-Gemini.md"
cp ../deepseek/assets/LICENSE.md "$OUT/ASSETS-LICENSE-DeepSeek.md"
ditto -c -k --norsrc --noextattr --keepParent "$OUT" build/AIBootAnimations.zip
echo "压缩包：build/AIBootAnimations.zip（$(du -h build/AIBootAnimations.zip | cut -f1)）"

# 和 Claude 版共用一个仓库，所以：版本号用 aio- 开头，并且标成「不是最新」，
# 免得抢走 Claude 版一行安装要用的 releases/latest。发版前上面已检查 web-install.sh 里的 TAG 与 VERSION 一致。
if (( PUBLISH )); then
  gh release create "$TAG" build/AIBootAnimations.zip --latest=false --title "AI 开机动画 Mac 四合一 $TAG" \
    --notes "${NOTES:-macOS 13+（Apple 芯片 / Intel）。一个菜单栏图标管 Claude / GPT / Gemini / DeepSeek 四个开机动画。一行命令安装见 mac-all-in-one/README.md。}"
fi
