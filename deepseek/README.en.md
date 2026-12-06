# DeepSeek Boot Animation for DeepSeek Harness

[中文](README.md) | English

> Part of the [ai-boot-animations](../README.en.md) collection and a sister edition to the [Claude Boot Animation](../claude/README.en.md), [GPT Boot Animation](../codex/README.en.md), and [Gemini Boot Animation](../antigravity/README.en.md).

Add a boot animation to DeepSeek's AI coding tool DeepSeek Harness (macOS / Windows): every time you open DeepSeek Harness, an intro featuring a deep-sea archer whale girl plays over the window, then fades out into a looping scene that gradually reveals the real DeepSeek Harness UI underneath a translucent animated background.

![Preview](docs/preview.jpg)

- 🎬 **Intro animation**: glowing line art → leaping out of the sea and drawing a bow toward the moon → arrow streaking past and vanishing in a trail of light → opening eyes beneath the moon, with sound effects, English voiceover, and subtitles
- 🔁 **Looping background**: plays translucently in a loop after the intro finishes; clicks pass straight through to DeepSeek Harness without getting in your way
- ⏭ **Skip**: a Skip (「跳过」) button appears in the top-right corner during the intro and fades straight into the loop background when clicked
- 🐟 **Live menu bar controls**: toggle intro, toggle loop background, adjust background opacity and intro volume—drag sliders for instant updates ([details](#what-the--menu-bar-icon-can-do))
- 🧼 **Never modifies DeepSeek Harness**: runs as a separate lightweight helper overlaid on the DeepSeek Harness window; DeepSeek Harness's auto-updates, code signature, and permissions remain untouched, and uninstalling leaves nothing behind
- 🤝 **Install alongside Claude, GPT, and Gemini Boot Animations**: each runs independently with its own menu bar icon (✨ for Claude, 🌙 for GPT, ✦ for Gemini, 🐟 for this edition)

> Unofficial fan project, not affiliated with DeepSeek. DeepSeek and DeepSeek Harness are trademarks of their respective owner.

## Installation

### macOS

Requires **macOS 13 or later** (both Apple Silicon and Intel are supported).

**One-line install (recommended)**: open Terminal, paste this line, and press Return:

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/deepseek/web-install.sh | zsh
```

This downloads the prebuilt app from this repository's [Releases](https://github.com/wynneceles/ai-boot-animations/releases) and installs it—no Xcode required.

**Build and install from source**: requires Xcode Command Line Tools (if you don't have them, run `xcode-select --install` first):

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/deepseek
./install.sh
```

Once installed, the settings window will open. It will play automatically next time you launch DeepSeek Harness, and the 🐟 icon will appear on the right side of the menu bar whenever DeepSeek Harness is open. To preview it right away, open DeepSeek Harness first, then click 🐟 → Play intro once (「播放一次开屏动画」).

Requires no Accessibility, Screen Recording, or other system permissions, and never modifies DeepSeek Harness itself.

### Windows

Requires **Windows 10 / 11**. Open PowerShell (search for PowerShell in the Start menu), paste this line, and press Enter:

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/deepseek/windows/web-install.ps1 | iex
```

If `raw.githubusercontent.com` is unreachable, replace the URL with `https://cdn.jsdelivr.net/gh/wynneceles/ai-boot-animations@main/deepseek/windows/web-install.ps1`.

It compiles locally with Windows' built-in compiler (no SDK needed), and installs to **the non-system drive with the most free space** (e.g. `D:\AIBootAnimations\DeepSeekBootAnimation`; it only falls back to C: if C: is the only drive. To pick a custom path, run `$env:AGBA_DIR='E:\SomeFolder'` first, then paste the install command). Once done, a deep-sea blue four-pointed star icon appears in the bottom-right system tray and the settings window opens. It plays automatically whenever DeepSeek Harness (`DeepSeek Harness.exe`) opens. Can be installed alongside the Claude, GPT, and Gemini editions. Uninstall: right-click the tray icon → Uninstall DeepSeek Boot Animation… (「卸载 DeepSeek 开机动画…」).

Config file: `%APPDATA%\DeepSeekBootAnimation\config.json`; log: `%LOCALAPPDATA%\DeepSeekBootAnimation\log.txt`.

## What the 🐟 Menu Bar Icon Can Do

While DeepSeek Harness is running, a little fish 🐟 appears on the right side of the menu bar; click it to adjust settings (when DeepSeek Harness is closed, the icon hides automatically—relaunch the "DeepSeek Boot Animation (「DeepSeek 开机动画」)" app to open the settings window). Every change **takes effect immediately as you drag**, updating any playing animation live without restarting DeepSeek Harness.

<p align="center">
  <img src="docs/menu.png" width="300" alt="Menu bar 🐟 menu">
  &nbsp;&nbsp;
  <img src="docs/settings.png" width="330" alt="Settings window">
</p>

Combine the two toggles freely to control what plays **when opening DeepSeek Harness**:

| Play intro animation (「播放开屏动画」) | Keep loop background (「保留循环背景」) | Behavior |
|:---:|:---:|---|
| ✅ | ✅ | Default: plays the intro, reveals the UI, and keeps the translucent animated background until you turn it off manually |
| ✅ | ❌ | Plays only the intro, then fades out completely as the UI appears |
| ❌ | ✅ | Skips the intro and shows the animated background as soon as DeepSeek Harness opens |
| ❌ | ❌ | Stock launch—plays nothing |

**Two sliders:**

- **Background opacity (「背景不透明度」)** (0–80%): how prominent the loop background is. Lower keeps text extra readable; higher adds more atmosphere. Default is 25%
- **Intro volume (「开屏音量」)**: volume of the intro sound effects and voiceover. Stays silent when your computer is muted; the loop background itself is silent
- **Freeze background on the last intro frame (「背景停在开屏最后一帧」)** (off by default): the intro plays as usual, then the background freezes on its last frame instead of decoding the loop video, which uses less CPU; turn it off to resume the loop right away

**Now, on the DeepSeek Harness window:** without restarting DeepSeek Harness, you can trigger Play intro once (「播放一次开屏动画」), Enable loop background (「开启循环背景」), Pause loop background (「暂停循环背景」), or Turn off animation / background (「关掉动画 / 背景」) directly on the current window.

**Other:**

- **Skip (「跳过」)**: appears in the top-right corner during the intro and fades into the loop background when clicked; disappears automatically once the loop starts
- **Settings window… (「设置窗口…」)**: opens the same controls in a standalone window. If you can't find 🐟, search for `DeepSeekBootAnimation` in Spotlight (`⌘ Space`) to open it
- **Open config file… (「打开设置文件…」)**: fine-grained options (see the table below)
- **Uninstall DeepSeek Boot Animation… (「卸载 DeepSeek 开机动画…」)**: removes everything cleanly after confirmation

### Config File

`~/Library/Application Support/DeepSeekBootAnimation/config.json` — save your edits and they take effect on the next playback:

| Key | Default | Description |
|---|---|---|
| `playIntro` / `loopBackground` | true / true | Same as the two toggles in the menu |
| `staticBackground` | false | Freeze the background on the last intro frame instead of playing the loop video (same as the menu toggle) |
| `residualAlpha` | 0.25 | Loop background opacity |
| `introVolume` | 1.0 | Intro volume (the loop background is silent) |
| `fadeStartSeconds` | 11.7 | Timestamp in the intro where the loop scene begins and the UI starts fading in |
| `fadeDurationSeconds` | 1.2 | Duration of the crossfade revealing the UI |
| `showSubtitles` | true | Whether the helper draws subtitles (the video in this edition has no baked-in subtitles; the helper renders them dynamically scaled to the window size) |
| `subtitles` | Two lines | Subtitle text with start and end timestamps in seconds |
| `subtitleFadeSeconds` | 0.5 | Subtitle fade-in/fade-out duration |
| `subtitleWidthRatio` | 0.6 | Subtitle size (approximate ratio of the first line to window width) |

## Use Your Own Animation

```bash
./build.sh your-intro.mp4 your-loop.mp4          # Package only
./install.sh                                  # Package and install (using the default assets in assets/)
```

To install custom videos, replace `assets/intro.mp4` and `assets/loop.mp4` with your own files and run `./install.sh`. Requirements:

- The last frame of the intro should match the first frame of the loop, and the loop should connect seamlessly from end to start
- H.264 or HEVC (`hvc1` tag) is recommended; place audio in the intro file—the loop file needs no audio (any audio in it is muted)
- If you change the intro length, remember to update `fadeStartSeconds` in the config file; if you don't want subtitles, turn off `showSubtitles`

## Uninstall

Click 🐟 in the menu bar → Uninstall DeepSeek Boot Animation… (「卸载 DeepSeek 开机动画…」), or run:

```bash
./uninstall.sh
```

This removes the helper app, login auto-start entry, settings, and logs. DeepSeek Harness itself is never modified, so it remains completely stock after uninstalling.

## How It Works

- The helper runs quietly in the background after login (`~/Library/LaunchAgents`) and watches for DeepSeek Harness launches (bundle identifier `com.deepseek.dsh`)
- Uses `CGWindowListCopyWindowInfo` to read only the position and size of DeepSeek Harness's main window (without reading titles or contents, so no permissions are needed), overlays a borderless window playing the animation directly above it, and follows window moves and resizes; when another app covers DeepSeek Harness's window, the animation drops beneath that window so it never covers other apps
- Reduces polling frequency when the window is stationary, ramps up only while dragging, and polls even less frequently when occluded or minimized, keeping idle loop background CPU usage around ~2% (window-tracking power optimizations from [PR #10](https://github.com/wynneceles/ai-boot-animations/pull/10) by yechu12138-sudo)
- Stitches the intro and loop in memory into a single timeline for seamless playback with no stutter at the boundary; jumps back to the start of the loop when reaching the end
- Once the loop begins, the overlay becomes translucent and click-through so you can use DeepSeek Harness normally

Log file: `~/Library/Logs/DeepSeekBootAnimation.log`

Developer flags: `--preview` (preview on the current DeepSeek Harness window), `--loop-only`, `--test-skip <seconds>`, `--repeats N`, `--render-subtitle <background.png> <output.png> <line-number>`, `--show-menu` (auto-open the menu for screenshots), `--settings`.

## License

- Code: [GPL-3.0](../LICENSE) — free to use, study, and modify; any modified version you distribute must also be open-sourced under GPL-3.0 with original author attribution
- Animation assets: [CC BY-NC-ND 4.0](assets/LICENSE.md) — free to install and share, no commercial use, no modified redistribution. Storyboarding and motion direction are by the author, and visuals were generated with Seedance. **The costume and headpiece are the author's original design, all rights reserved, and are not covered by the CC license**—they may not be used in other works, merchandise, or as AI image-generation references without permission; the character's face shape and whale-fin ears reference the fan-circulated DeepSeek personification
- Audio: ambient audio from the Seedance-generated video (background music removed), layered with two Freesound CC0 sound effects; voiceover credits in [CREDITS.md](CREDITS.md)
