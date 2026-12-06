# Windows 双屏实验播放器

Antigravity 和 Codex 共用这一套可选后端。它在目标窗口上方创建透明的 DirectComposition 浮层，由 WebView2 播放本地 MP4。目标窗口跨屏时更新浮层和控制器的尺寸，同一轮播放会一直使用同一个控制器。视频按窗口铺满，超出宽高比的部分居中裁切。

## 这是实验功能

- 默认构建和默认启动都不会用到它：不加 `-WebView2` 编译、或不带 `--overlay-mode webview2` 启动，走的都是原来的 WPF 播放器。
- WebView2 模式下，**「背景停在开屏最后一帧」（静态背景）和自动暂停（被挡住、没人操作时暂停）暂时不生效**，这次不补齐。
- WebView2 起不来（缺 `scene.dll`、没装或装坏了 WebView2 Runtime 等）且一帧都没放出来时，会自动改回 WPF 播放器，并在日志里写一行「WebView2 起不来（原因），改用原来的 WPF 播放器」。

## 从仓库根目录构建

在 64 位 Windows 10/11 上使用 PowerShell，PATH 中需要 x64 MinGW-w64 的 `g++.exe`。构建脚本从 NuGet 下载固定版本的 WebView2 SDK 并校验 SHA-256。运行实验后端需要 Microsoft Edge WebView2 Runtime。

```powershell
.\antigravity\windows\build.ps1 -WebView2 -Out .\out\antigravity
.\codex\windows\build.ps1 -WebView2 -Out .\out\codex
```

把对应 Windows 发行包的 `assets\intro.mp4` 和 `assets\loop.mp4` 放到各自输出目录的 `assets` 下。优先使用 H.264 素材。WebView2 直接循环 `loop.mp4`，只有缺少这个文件时才选用 `loop-x2.mp4`。对照原播放器时也可以把发行包的 `loop-x2.mp4` 一并复制过去。

## 复测跨屏播放

先打开一个标题容易识别的测试窗口。以下示例匹配标题含有“记事本”的窗口，可以换成自己的窗口标题。两条命令按顺序分别运行，等第一轮结束再开始第二轮。

```powershell
.\out\antigravity\AntigravityBootAnimation.exe --target-title "记事本" --play intro --exit-after 60
.\out\antigravity\AntigravityBootAnimation.exe --target-title "记事本" --play intro --exit-after 60 --overlay-mode webview2
```

Codex 对应的程序是 `.\out\codex\GPTBootAnimation.exe`。日常托盘模式使用 `--overlay-mode webview2` 启动，已运行的同款托盘实例需要先退出。省略该参数会选择默认 WPF 后端。仅构建默认版时省略 `-WebView2`。

1. 开屏进入循环后，将窗口在两块屏幕间来回移动。分别观察拖动中和松手后的画面、边缘对齐以及连续性。
2. 最小化后恢复窗口，检查是否继续循环，点击目标窗口确认鼠标穿透。
3. 用 `--test-skip 3` 重跑开屏，检查第 3 秒跳过后是否进入循环。仅比较循环时使用 `--play loop`。
4. 日志位于 `%LOCALAPPDATA%\AntigravityBootAnimation\log.txt` 或 `%LOCALAPPDATA%\GPTBootAnimation\log.txt`。记录两块屏幕的缩放比例、刷新率、GPU 和 WebView2 版本。看到 `D3D11VideoDecoder` 表示本次播放报告了该解码器；实际解码路径由运行时和驱动决定。
