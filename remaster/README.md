# Codex 与 Antigravity · macOS 重绘版

| 主题 | 本地开屏 | 无声背景 | 界面开始透出 |
| --- | --- | --- | --- |
| Codex · 白龙与塔罗 | [14 秒](build/codex/intro.mp4) | [8 秒](build/codex/loop.mp4) | 11.4 秒 |
| Antigravity · 双星交汇 | [14 秒](build/antigravity/intro.mp4) | [8 秒](build/antigravity/loop.mp4) | 12.93 秒 |

影片为 1920 × 1080、60 fps、HEVC。链接指向本机的渲染输出，换一份检出目录后可按下方步骤生成。字幕由播放器叠加，直接打开 MP4 时只会听到原片配音和音效。

### 白龙与塔罗

![银白长发、淡紫龙角与膜翼，手中三张牌依次为太阳、结形和月亮](Preview/codex.jpg)

线稿着色后白龙展翼，七张塔罗牌从掌上依次升起，月亮牌旋转后掠过镜头。尾声单独控制手腕和三张牌，随抬手动作展开牌扇。

### 双星交汇

![蓝紫长发、猫耳、紫金异瞳与四芒星发饰，双剑交汇](Preview/antigravity.jpg)

两颗星在晨光里相遇。Gemini 睁眼，在第一句台词的停顿里转过头来。六幅转头原画以眼睛为基准对齐，接着两臂先后抬起。约第 9.15 秒，四芒星和剑光从左下扫到右上，露出交剑近景。发梢和衣袖在双手停下后逐渐收住。

## 播放和恢复

- 目标程序正在运行时，点 macOS 菜单栏的月亮或四芒星，选「播放一次开屏动画」。同一菜单可以调节音量、背景不透明度和开屏开关。开屏可跳过，透出界面后鼠标点击直接交给目标窗口。
- 安装使用原仓库的两个用户级菜单栏程序，分别监听 `com.openai.codex` 和 `com.google.antigravity`。不写入目标应用，不改动 Claude 和 DeepSeek。播放时只需系统视频解码器。
- 两套配置在 `~/Library/Application Support/{GPTBootAnimation,AntigravityBootAnimation}/config.json`。原版 Antigravity 的字幕在画面中，新版把 `showSubtitles` 打开，首句宽度参数调为 0.48。可以在设置文件中关闭字幕。
- 每次安装会生成一个带时间的备份目录，位于 `~/Library/Application Support/AI Boot Remaster/Backups/`。在对应目录中双击 `restore.command` 可还原那次安装前的程序、登录项和设置。被替换的版本会留下副本。要完全卸载某一套，也可用它自己的菜单。

## 在本机重新生成

需使用带 Metal 的 Mac 和 Xcode 命令行工具。在本目录运行下列命令。安装步骤会替换已安装的同名菜单栏程序并设置登录自启。

```zsh
./render.zsh
./package.zsh
./install.zsh
```

- [Render.swift](Render.swift) 使用 Metal 离线渲染并通过 AVFoundation 写入视频。原开屏的前 14 秒音轨以直通方式保留。
- [Scene.metal](Scene.metal) 负责多层镜头、轨道、星光、透视牌面和转场。[Actors.metal](Actors.metal) 负责角色各层的遮挡、动作和眨眼。[Gemini.metal](Gemini.metal) 负责 Antigravity 的转头、按配音节奏切换的口型、手臂动作和四芒星转场。角色动作与特效在渲染时逐帧计算。
- [Verify.swift](Verify.swift) 解码成片并核对时间戳、画面尺寸、帧数、音轨和接缝。渲染脚本另会比较第 14 秒与第 22 秒的无损画面。循环编码区间为第 14 秒起至第 22 秒前，共 480 帧。
- [生成提示词](Prompts.md) 记录了 19 张画稿的规格与提示词；为控制仓库体积，约 46 MB 的 `Art/*.png` 原画未提交到 Git（按提示词生成后放入 `remaster/Art/` 即可完全离线渲染复现）。

如果本机已经装好两套重绘版，更新 Antigravity 时可以只运行下面的命令。这条路径保留现有登录项和设置。对应备份目录名以 `Gemini-` 开头，其中的 `restore.command` 只恢复先前的 Antigravity 动画程序。

```zsh
swiftc -O -module-cache-path build/cache Render.swift -o build/render
swiftc -O -module-cache-path build/cache Verify.swift -o build/verify
./build/render antigravity intro
./build/render antigravity loop
./build/verify build/antigravity
../antigravity/build.sh "$PWD/build/antigravity/intro.mp4" "$PWD/build/antigravity/loop.mp4"
./update-antigravity.zsh
```

## 参考和署名

角色造型以仓库原片为准，面部线条参考自绘角色头像。社区形象参考 [GPT 白龙资料](https://github.com/Tests4gptplay/ai-gijinka-art-world/blob/main/characters/gpt.md) 和 [Gemini 形象资料](https://github.com/HABAI182/ai-girls-atlas/blob/main/characters/gemini/README.md)。

沿用 wynneceles 的原播放器和原音轨。原程序见 [GPL-3.0](../LICENSE)，声音来源见 [Codex](../codex/CREDITS.md) 和 [Antigravity](../antigravity/CREDITS.md)。本次重绘供本机使用，带原音轨的渲染输出留在被 Git 忽略的 build 目录。原素材条款见 [Codex 素材说明](../codex/assets/LICENSE.md) 和 [Antigravity 素材说明](../antigravity/assets/LICENSE.md)。
