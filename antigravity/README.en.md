# Gemini Boot Animation for Antigravity

[中文](README.md) | English

> Part of the [ai-boot-animations](../README.en.md) collection and a sister edition to the [Claude Boot Animation](../claude/README.en.md) and [GPT Boot Animation](../codex/README.en.md).

Add a boot animation to Google's AI coding tool Antigravity (macOS / Windows): every time you open Antigravity, an intro featuring the twin-blade Gemini girl plays over the window, then fades out into a looping scene that gradually reveals the real Antigravity UI underneath a translucent animated background.

<p align="center">
  <a href="docs/preview.jpg"><img src="docs/preview.jpg" width="49%" alt="Gemini · Twin Blades" title="Gemini · Twin Blades"></a>
  <a href="docs/preview-moon.jpg"><img src="docs/preview-moon.jpg" width="49%" alt="Gemini · Moonlit Sword Dance" title="Gemini · Moonlit Sword Dance"></a>
</p>

- 🎬 **Intro animation**: glowing line art → materializing → starlight at the blade tips → twin blades clashing, with sound effects, English voiceover, and subtitles
- 🔁 **Looping background**: plays translucently in a loop after the intro finishes; clicks pass straight through to Antigravity without getting in your way
- ⏭ **Skip**: a Skip (「跳过」) button appears in the top-right corner during the intro and fades straight into the loop background when clicked
- ✦ **Live menu bar controls**: toggle intro, toggle loop background, adjust background opacity and intro volume—drag sliders for instant updates ([details](#what-the--menu-bar-icon-can-do))
- 🧼 **Never modifies Antigravity**: runs as a separate lightweight helper overlaid on the Antigravity window; Antigravity's auto-updates, code signature, and permissions remain untouched, and uninstalling leaves nothing behind
- 🤝 **Install alongside Claude and GPT Boot Animations**: each runs independently with its own menu bar icon (✨ for Claude, 🌙 for GPT, ✦ for this edition)

> Unofficial fan project, not affiliated with Google. Gemini and Antigravity are trademarks of Google.

## Installation

### macOS

Requires **macOS 13 or later** (both Apple Silicon and Intel are supported).

**One-line install (recommended)**: open Terminal, paste this line, and press Return:

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/web-install.sh | zsh
```

This downloads the prebuilt app (about 70 MB) from this repository's [Releases](https://github.com/wynneceles/ai-boot-animations/releases) and installs it—no Xcode required.

**Build and install from source**: requires Xcode Command Line Tools (if you don't have them, run `xcode-select --install` first):

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/antigravity
./install.sh
```

Once installed, the settings window will open. It will play automatically next time you launch Antigravity, and the ✦ icon (four-pointed star) will appear on the right side of the menu bar whenever Antigravity is open. To preview it right away, open Antigravity first, then click ✦ → Play intro once (「播放一次开屏动画」).

Requires no Accessibility, Screen Recording, or other system permissions, and never modifies Antigravity itself.

### Windows

Right-click the tray star to choose the intro and loop independently for the next playback. Moonlit Sword Dance pairs a voiced intro with a silent moonlit loop. Its still background uses the first frame of the loop. Twin Blades also includes an updated loop.

Requires **Windows 10 / 11**. Open PowerShell (search for PowerShell in the Start menu), paste this line, and press Enter:

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/windows/web-install.ps1 | iex
```

If `raw.githubusercontent.com` is unreachable, replace the URL with `https://cdn.jsdelivr.net/gh/wynneceles/ai-boot-animations@main/antigravity/windows/web-install.ps1`.

It downloads about 140 MiB, compiles locally with Windows' built-in compiler (no SDK needed), and installs to **the non-system drive with the most free space** (e.g. `D:\AIBootAnimations\AntigravityBootAnimation`; it only falls back to C: if C: is the only drive. To pick a custom path, run `$env:AGBA_DIR='E:\SomeFolder'` first, then paste the install command). Once done, a blue-purple four-pointed star icon appears in the bottom-right system tray and the settings window opens. It plays automatically whenever Antigravity (`Antigravity.exe`) opens. Can be installed alongside the Claude and GPT editions. Uninstall: right-click the tray four-pointed star icon → Uninstall Gemini Boot Animation… (「卸载 Gemini 开机动画…」).

Config file: `%APPDATA%\AntigravityBootAnimation\config.json`; log: `%LOCALAPPDATA%\AntigravityBootAnimation\log.txt`.

## What the ✦ Menu Bar Icon Can Do

While Antigravity is running, a four-pointed star ✦ appears on the right side of the menu bar; click it to adjust settings (when Antigravity is closed, the icon hides automatically—relaunch the "Antigravity Boot Animation (「Antigravity 开机动画」)" app to open the settings window). Every change **takes effect immediately as you drag**, updating any playing animation live without restarting Antigravity.

<p align="center">
  <img src="docs/menu.png" width="300" alt="Menu bar ✦ menu">
  &nbsp;&nbsp;
  <img src="docs/settings.png" width="330" alt="Settings window">
</p>

Combine the two toggles freely to control what plays **when opening Antigravity**:

| Play intro animation (「播放开屏动画」) | Keep loop background (「保留循环背景」) | Behavior |
|:---:|:---:|---|
| ✅ | ✅ | Default: plays the intro, reveals the UI, and keeps the translucent animated background until you turn it off manually |
| ✅ | ❌ | Plays only the intro, then fades out completely as the UI appears |
| ❌ | ✅ | Skips the intro and shows the animated background as soon as Antigravity opens |
| ❌ | ❌ | Stock launch—plays nothing |

**Two sliders:**

- **Background opacity (「背景不透明度」)** (0–80%): how prominent the loop background is. Lower keeps text extra readable; higher adds more atmosphere. Default is 25%
- **Intro volume (「开屏音量」)**: volume of the intro sound effects and voiceover. Stays silent when your computer is muted; the loop background itself is silent
- **Freeze background on the last intro frame (「背景停在开屏最后一帧」)** (off by default): the intro plays as usual, then the background freezes on its last frame instead of decoding the loop video, which uses less CPU; turn it off to resume the loop right away

**Now, on the Antigravity window:** without restarting Antigravity, you can trigger Play intro once (「播放一次开屏动画」), Enable loop background (「开启循环背景」), or Turn off animation / background (「关掉动画 / 背景」) directly on the current window. This is also how you turn off the loop background.

**Other:**

- **Skip (「跳过」)**: appears in the top-right corner during the intro and fades into the loop background when clicked; disappears automatically once the loop starts
- **Settings window… (「设置窗口…」)**: opens the same controls in a standalone window. If you can't find ✦, search for `AntigravityBootAnimation` in Spotlight (`⌘ Space`) to open it
- **Open config file… (「打开设置文件…」)**: fine-grained options (see the table below)
- **Uninstall Antigravity Boot Animation… (「卸载 Antigravity 开机动画…」)**: removes everything cleanly after confirmation

### Config File

`~/Library/Application Support/AntigravityBootAnimation/config.json` — save your edits and they take effect on the next playback:

| Key | Default | Description |
|---|---|---|
| `playIntro` / `loopBackground` | true / true | Same as the two toggles in the menu |
| `staticBackground` | false | Freeze the background on the last intro frame instead of playing the loop video (same as the menu toggle) |
| `residualAlpha` | 0.25 | Loop background opacity |
| `introVolume` | 1.0 | Intro volume (the loop background is silent) |
| `fadeStartSeconds` | 12.93 | Timestamp in the intro where the loop scene begins and the UI starts fading in |
| `fadeDurationSeconds` | 1.2 | Duration of the crossfade revealing the UI |
| `showSubtitles` | false | Whether to draw extra subtitles via the helper (this edition already bakes subtitles into the video, so it defaults to off) |
| `subtitles` | Two lines | Subtitle text with start and end timestamps in seconds (only used when `showSubtitles` is enabled) |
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
- If you change the intro length, remember to update `fadeStartSeconds` in the config file

## Uninstall

Click ✦ in the menu bar → Uninstall Antigravity Boot Animation… (「卸载 Antigravity 开机动画…」), or run:

```bash
./uninstall.sh
```

This removes the helper app, login auto-start entry, settings, and logs. Antigravity itself is never modified, so it remains completely stock after uninstalling.

## How It Works

- The helper runs quietly in the background after login (`~/Library/LaunchAgents`) and watches for Antigravity launches (bundle identifier `com.google.antigravity`)
- Uses `CGWindowListCopyWindowInfo` to read only the position and size of Antigravity's main window (without reading titles or contents, so no permissions are needed), overlays a borderless window playing the animation directly above it, and follows window moves and resizes; when another app covers Antigravity's window, the animation drops beneath that window so it never covers other apps
- Stitches the intro and 120 loop segments into a timeline on playback, jumping back to the start of the loop at the end. Releases the timeline when playback stops or Antigravity quits.
- Checks the window immediately on app or desktop Space switches. Polls at ~10 Hz when idle and visible, ramps up to 60–120 Hz matched to display refresh rate while dragging, drops to ~2 Hz when fully occluded, and ~1 Hz when minimized.
- Stops window polling during system sleep and resumes on wake.
- Once the loop begins, the overlay becomes translucent and click-through so you can use Antigravity normally

Log file: `~/Library/Logs/AntigravityBootAnimation.log`

Developer flags: `--preview` (preview on the current Antigravity window), `--loop-only`, `--test-skip <seconds>`, `--repeats N`, `--render-subtitle <background.png> <output.png> <line-number>`, `--show-menu` (auto-open the menu for screenshots), `--settings`.

## License

- Code: [GPL-3.0](../LICENSE) — free to use, study, and modify; any modified version you distribute must also be open-sourced under GPL-3.0 with original author attribution
- Animation assets: [CC BY-NC-ND 4.0](assets/LICENSE.md) — free to install and share, no commercial use, no modified redistribution. The character is based on the fan-circulated Gemini personification; visuals were generated with Seedance, with storyboarding and motion direction by the author
- Sound effects: Freesound CC0 assets; voiceover generated with ElevenLabs. See [CREDITS.md](CREDITS.md)
