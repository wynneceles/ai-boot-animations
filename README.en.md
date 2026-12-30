<div align="center">

# AI Boot Animations

[中文](README.md) | English

[![Code license: GPL-3.0](https://img.shields.io/badge/code-GPL--3.0-blue)](LICENSE) [![Animation assets: CC BY-NC-ND 4.0, no modified redistribution](https://img.shields.io/badge/animations-CC%20BY--NC--ND%204.0-red)](#rules)

[![Release](https://raw.githubusercontent.com/wynneceles/ai-boot-animations/badges/release.svg)](https://github.com/wynneceles/ai-boot-animations/releases/latest) ![macOS 13+](https://img.shields.io/badge/macOS-13%2B-black?logo=apple) ![Windows 10/11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4) ![Linux X11 / Wayland (beta)](https://img.shields.io/badge/Linux-X11%20%2F%20Wayland%20%C2%B7%20beta-FCC624?logo=linux&logoColor=white) [![Stars](https://img.shields.io/github/stars/wynneceles/ai-boot-animations?style=flat&color=yellow&logo=data:image/svg%2Bxml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCI+PHBhdGggZD0iTTEyIDIuOGwyLjcgNS42IDYuMS45LTQuNCA0LjMgMSA2LjFMMTIgMTYuOGwtNS40IDIuOSAxLTYuMS00LjQtNC4zIDYuMS0uOXoiIGZpbGw9Im5vbmUiIHN0cm9rZT0id2hpdGUiIHN0cm9rZS13aWR0aD0iMiIgc3Ryb2tlLWxpbmVqb2luPSJyb3VuZCIvPjwvc3ZnPg==)](https://github.com/wynneceles/ai-boot-animations/stargazers) [![Downloads](https://raw.githubusercontent.com/wynneceles/ai-boot-animations/badges/downloads.svg)](https://github.com/wynneceles/ai-boot-animations/releases)

</div>

<p align="center">
  <a href="#install-mac"><img src="docs/buttons/mac.en.svg" alt="Install on macOS" height="40"></a>
  &nbsp;&nbsp;
  <a href="#install-windows"><img src="docs/buttons/windows.en.svg" alt="Install on Windows" height="40"></a>
  &nbsp;&nbsp;
  <a href="#install-linux"><img src="docs/buttons/linux.en.svg" alt="Install on Linux" height="40"></a>
</p>

Add boot animations to AI desktop apps on macOS, Windows, and Linux (Linux currently has the Gemini edition only): whenever you open an app, an intro animation plays over its window, then fades out to reveal the real UI underneath, leaving a translucent animated background. Each animation is a standalone lightweight helper that **never modifies the app itself** and can be uninstalled in one click at any time.

<a id="rules"></a>
## Usage & License

> [!NOTE]
> Code and animation assets are licensed separately: **you may freely modify the code, while the videos and audio may only be shared unmodified (no redistribution of modified versions).**

- **Animation assets** (videos, audio, preview images): [CC BY-NC-ND 4.0](https://creativecommons.org/licenses/by-nc-nd/4.0/)
  - ✅ Personal download and use, and unmodified sharing with attribution
  - ❌ No commercial use (sales, paid distribution, commercial promotion, etc.)
  - ❌ No redistribution of modified versions (including frame-interpolated, recolored, re-edited, or re-scored ones); please contact the author for permission before publishing derivatives
- **Code**: [GPL-3.0](LICENSE), free to use and modify; distributed modifications must remain open-source under the same license with attribution
- **Characters and costumes**: additional rights apply, see `assets/LICENSE.md` in each folder

## Animations

| App | Animation | Install |
|---|---|---|
| **Claude** Desktop | Swordswoman under the moonlight: line art → color → sword slash, phoenix, and fireworks, with sound effects and English subtitles; adjustable via the ✨ menu bar icon (background opacity, intro volume, or loop background only) | [claude/](claude/README.en.md) |
| **ChatGPT** Desktop (including Codex) | Starry tarot dragon girl: glowing line art → spreading wings, seven tarot cards lighting up → swirling ribbons of light → light gathering into a card in her palm → flicking a card over her lips, with sound effects, English voiceover, and subtitles; adjustable via the 🌙 menu bar icon, can be installed alongside the Claude edition; available for macOS and Windows | [codex/](codex/README.en.md) |
| **Antigravity** (Google's AI coding tool) | Twin-blade Gemini girl: glowing line art → starlight at the blade tips → twin blades clashing, with sound effects, English voiceover, and subtitles; adjustable via the ✦ menu bar icon, can be installed alongside the Claude and GPT editions; available for macOS, Windows, and Linux | [antigravity/](antigravity/README.en.md) |
| **DeepSeek Harness** (DeepSeek's AI coding tool) | Deep-sea archer whale girl: glowing line art → leaping out of the sea and drawing a bow at the moon → arrow streaking past with a trail of light → opening eyes beneath the moon, with sound effects, English voiceover, and subtitles; adjustable via the 🐟 menu bar icon, can be installed alongside the Claude, GPT, and Gemini editions; available for macOS and Windows | [deepseek/](deepseek/README.en.md) |
| **macOS All-in-One** | Combines all animation menu bar controls under a single ✨ icon; migrates settings from standalone editions during install and asks whether to uninstall them | [mac-all-in-one/](mac-all-in-one/README.en.md) |
| **Windows All-in-One** | One tray icon runs all four animations (Claude, ChatGPT, Antigravity, DeepSeek Harness); migrates settings from standalone editions during install and asks whether to uninstall them; one-line install in [Install](#install-windows) below | [windows-all-in-one/](windows-all-in-one/) |
| **AI Wallpaper** (macOS only) | Turns the loop segments of all four boot animations into a live desktop wallpaper with a companion screen saver plugin (desktop and screen saver selectable independently); one-line install in [Install](#install-mac) below | [wallpaper/](wallpaper/README.en.md) |

More animations coming soon.

<p align="center">
  <a href="claude/README.en.md"><img src="claude/docs/preview.jpg" width="32%" alt="Claude · Moonlit Blade" title="Claude · Moonlit Blade"></a>
  <a href="codex/README.en.md"><img src="codex/docs/preview.jpg" width="32%" alt="GPT · Starry Tarot" title="GPT · Starry Tarot"></a>
  <a href="antigravity/README.en.md"><img src="antigravity/docs/preview.jpg" width="32%" alt="Gemini · Twin Blades" title="Gemini · Twin Blades"></a>
  <br>
  <a href="deepseek/README.en.md"><img src="deepseek/docs/preview.jpg" width="32%" alt="DeepSeek · Deep-Sea Archer" title="DeepSeek · Deep-Sea Archer"></a>
  <a href="codex/README.en.md"><img src="codex/docs/preview-sword.jpg" width="32%" alt="GPT · Dragon Girl Drawing Her Sword" title="GPT · Dragon Girl Drawing Her Sword"></a>
  <a href="antigravity/README.en.md"><img src="antigravity/docs/preview-moon.jpg" width="32%" alt="Gemini · Moonlit Sword Dance" title="Gemini · Moonlit Sword Dance"></a>
</p>

## Install

<a id="install-mac"></a>
### macOS

Requires macOS 13 or later (both Apple Silicon and Intel are supported). Open Terminal, paste this line, and press Return:

<details open>
<summary>Claude</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/claude/web-install.sh | zsh
```

It installs in seconds, adds ✨ to the right side of your menu bar (to the left of the battery icon), and opens the settings window. No Xcode installation required.

</details>

<details>
<summary>ChatGPT/Codex</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/codex/web-install.sh | zsh
```

</details>

<details>
<summary>Antigravity (Gemini)</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/web-install.sh | zsh
```

</details>

<details>
<summary>DeepSeek Harness</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/deepseek/web-install.sh | zsh
```

</details>

<details>
<summary>macOS All-in-One</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/mac-all-in-one/web-install.sh | zsh
```

</details>

<details>
<summary>AI Wallpaper</summary>

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/wallpaper/web-install.sh | zsh
```

</details>

<details>
<summary>Want to build from source?</summary>

Requires Xcode Command Line Tools (if you don't have them, run `xcode-select --install` first):

```bash
git clone https://github.com/wynneceles/ai-boot-animations.git
cd ai-boot-animations/claude
./install.sh
```

</details>

<a id="install-windows"></a>
### Windows 10 / 11

Open PowerShell (search for PowerShell in the Start menu), paste this line, and press Enter:

<details open>
<summary>Claude</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/claude/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>ChatGPT/Codex</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/codex/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>Antigravity (Gemini)</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>DeepSeek Harness</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/deepseek/windows/web-install.ps1 | iex
```

</details>

<details>
<summary>Windows All-in-One</summary>

```powershell
[Net.ServicePointManager]::SecurityProtocol='Tls12'; irm https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/windows-all-in-one/web-install.ps1 | iex
```

</details>

If `raw.githubusercontent.com` is unreachable (taking Claude as an example), replace the URL with `https://cdn.jsdelivr.net/gh/wynneceles/ai-boot-animations@main/claude/windows/web-install.ps1`.

Using Claude as an example: it downloads about 48 MB, compiles locally with Windows' built-in compiler (no SDK needed), and installs to **the non-system drive with the most free space** (e.g. `D:\AIBootAnimations\ClaudeBootAnimation`; it only falls back to C: if C: is the only drive. To pick a custom path, run `$env:CBA_DIR='E:\SomeFolder'` first, then paste the install command). Once done, ✨ appears in the bottom-right system tray and the settings window opens.

<a id="install-linux"></a>
### Linux

Currently available for Antigravity (Gemini). Open a terminal, paste this line, and press Enter:

```bash
curl -fsSL https://raw.githubusercontent.com/wynneceles/ai-boot-animations/main/antigravity/linux/web-install.sh | bash
```

## What the ✨ Menu Bar Icon Can Do

Once installed, a small star ✨ stays in the menu bar (or the bottom-right system tray on Windows). Click it to adjust everything—**changes take effect immediately as you drag**:

- **When opening Claude**: toggle whether to play the intro animation and whether to keep the loop background (turning both off = stock Claude)
- **Background opacity (「背景不透明度」)**: how prominent the loop background is, from 0% to 60%
- **Freeze background on the last intro frame (「背景停在开屏最后一帧」)**: after the intro, the background freezes into a still image instead of playing the loop video, saving power (off by default)
- **Intro volume (「开屏音量」)**: scales proportionally with system volume, and automatically mutes when the system is muted
- **Now, on the Claude window (「现在，在 Claude 窗口上」)**: immediately play the intro once / turn on loop background / turn off
- **Rendering GPU (「渲染显卡」)** (Windows dual-GPU machines only): Let Windows decide (「让 Windows 决定」, default) / Power saving (iGPU) (「省电（核显）」) / High performance (dGPU) (「高性能（独显）」). Which is more power-efficient or smoother varies by machine; the helper restarts automatically after you select an option
- **Settings window, config file, uninstall**

<p align="center">
  <img src="claude/docs/menu.png" width="300" alt="Menu bar ✨ menu">
  &nbsp;&nbsp;
  <img src="claude/docs/settings.png" width="330" alt="Settings window">
</p>

For detailed instructions, config options, and uninstall steps, see [claude/README.en.md](claude/README.en.md).

> Unofficial fan project, not affiliated with the developers of the respective AI apps. Claude is a trademark of Anthropic, ChatGPT and Codex are trademarks of OpenAI, Gemini and Antigravity are trademarks of Google, and DeepSeek is a trademark of its respective owner.
