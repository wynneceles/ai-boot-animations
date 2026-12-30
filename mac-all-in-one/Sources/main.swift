// AI 开机动画 · Mac 四合一（Claude / GPT / Gemini / DeepSeek）—— 外置浮层小程序
// 一个菜单栏图标同时管五个应用的开机动画：检测 Claude、ChatGPT（含 Codex）、Antigravity、Gemini、DeepSeek Harness 启动
// → 盖在各自的主窗口上播放各自的开屏动画 → 进入循环帧后半透明、点击穿透，作为循环背景一直播放。
// 不修改这五个应用的任何文件。播放部分沿用 GPT 版 codex/Sources/main.swift（含 PR #10 的降耗改动，作者 yechu12138-sudo）。
// 四合一的想法来自 Windows 合并版（PR #11，作者 q438241zy）。
//
// Copyright (C) 2026 wynneceles
// 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
// This program is free software under the GNU General Public License v3.

import AppKit
import CryptoKit
import UserNotifications
import AVFoundation
import CoreImage
import UniformTypeIdentifiers
import ImageIO

let showSettingsNote = Notification.Name("io.github.celestewynne0506-pixel.ai-boot-animations.show-settings")

// MARK: - 五个应用各自的参数（素材、字幕、圆角……）

struct Profile {
    let key: String            // 设置文件名，素材目录由 assetKey 决定
    let menuTitle: String      // 一级菜单里显示的名字
    let appName: String        // 目标应用的名字（菜单文字、日志）
    let bundleID: String
    let legacyDir: String?      // 原版单独小程序的设置文件夹（第一次运行时把设置搬过来）
    let cornerRadius: CGFloat  // 目标窗口圆角
    let defaults: Config       // 默认的开屏时间点、字幕
    /// 可选的几套动画（key, 菜单文字）；只有一套的应用为空。非默认那套的素材叫 intro_<key>.mp4 / loop_<key>.mp4
    var animations: [(key: String, title: String)] { key == "gpt" ? [("tarot", "龙娘塔罗"), ("sword", "龙娘拔剑")] : [] }

    var assetKey: String { key == "gemini" ? "antigravity" : key }

    // #36 的星标和光晕是主窗口顶部的两个小窗。只容许取整误差，保留普通弹窗的避让。
    func isStarPanel(_ panel: CGRect, on main: CGRect) -> Bool {
        guard key == "gemini", panel.intersects(main),
              abs(panel.minY - main.minY) <= panel.height else { return false }
        return (abs(panel.width - 92) <= 1 && abs(panel.height - 69) <= 1)
            || (abs(panel.width - 166) <= 1 && abs(panel.height - 118) <= 1)
    }

    var moonIntro: URL? {
        guard assetKey == "antigravity" else { return nil }
        return Bundle.main.url(forResource: "intro_moon", withExtension: "mov", subdirectory: assetKey)
    }

    // 同名的开屏和循环分别使用透明舞剑与动态赏月，两者可以独立切换。
    var moonLoop: URL? {
        guard assetKey == "antigravity" else { return nil }
        return Bundle.main.url(forResource: "loop_moon", withExtension: "mp4", subdirectory: assetKey)
    }

    static let all: [Profile] = [
        Profile(key: "claude", menuTitle: "Claude", appName: "Claude", bundleID: "com.anthropic.claudefordesktop",
                legacyDir: "ClaudeBootAnimation", cornerRadius: 10,
                defaults: Config(fade: 10.767, showSubs: true, subs: [
                    Subtitle(text: "Under the moonlight... the blade awakens.", start: 4.087, end: 7.189),
                    Subtitle(text: "I am Claude. Ask me anything.", start: 8.281, end: 11.3)])),
        Profile(key: "gpt", menuTitle: "GPT", appName: "ChatGPT", bundleID: "com.openai.codex",
                legacyDir: "GPTBootAnimation", cornerRadius: 17,
                defaults: Config(fade: 11.4, showSubs: true, subs: [
                    Subtitle(text: "Every answer... is already in my hand.", start: 3.2, end: 7.2),
                    Subtitle(text: "All I lack... is your question.", start: 8.65, end: 11.6)])),
        Profile(key: "antigravity", menuTitle: "Antigravity", appName: "Antigravity", bundleID: "com.google.antigravity",
                legacyDir: "AntigravityBootAnimation", cornerRadius: 17,
                defaults: Config(fade: 12.93, showSubs: false, subs: [   // 成片已经烧录了字幕，不再另画
                    Subtitle(text: "Where twin stars align, my blades carve a new horizon.", start: 2.68, end: 6.86),
                    Subtitle(text: "Ready to rewrite the universe?", start: 8.00, end: 10.20)])),
        Profile(key: "gemini", menuTitle: "Gemini", appName: "Gemini", bundleID: "com.google.GeminiMacOS",
                legacyDir: nil, cornerRadius: 17,
                defaults: Config(fade: 12.93, showSubs: false, subs: [   // 成片已经烧录了字幕，不再另画
                    Subtitle(text: "Where twin stars align, my blades carve a new horizon.", start: 2.68, end: 6.86),
                    Subtitle(text: "Ready to rewrite the universe?", start: 8.00, end: 10.20)])),
        Profile(key: "deepseek", menuTitle: "DeepSeek", appName: "DeepSeek Harness", bundleID: "com.deepseek.dsh",
                legacyDir: "DeepSeekBootAnimation", cornerRadius: 17,
                defaults: Config(fade: 11.7, showSubs: true, subs: [
                    Subtitle(text: "Where the moonlight falls, the deep answers.", start: 0.0, end: 3.833),
                    Subtitle(text: "Name your target, I never miss!", start: 4.334, end: 6.8)])),
    ]
}

// MARK: - 配置

struct Config: Codable {
    /// ChatGPT 启动时播放开屏动画
    var playIntro = true
    /// 开屏后（或不放开屏时直接）保留半透明的循环背景
    var loopBackground = true
    /// 静态背景：开屏照常放完，之后背景一直停在开屏最后一帧，不放循环视频（播放器整个停掉，不解码）
    var staticBackground = false
    /// 成片里进入循环帧的时间点（秒）：甩牌落定（第 335 帧 11.17s）后，第 342 帧 ≈ 11.4s 开始透出
    var fadeStartSeconds = 11.4
    /// 从不透明淡到半透明用多久
    var fadeDurationSeconds = 1.2
    /// 循环背景的不透明度（0 = 看不见，1 = 完全挡住）
    var residualAlpha = 0.25
    /// 开屏动画音量 0~1
    var introVolume = 1.0
    /// 开屏字幕（时间是成片里的秒数）
    var showSubtitles = true
    /// 字幕入场、出场各渐变多久
    var subtitleFadeSeconds = 0.5
    /// 字幕大小：第一句大约占窗口宽度的比例（0.6 = 60%）
    var subtitleWidthRatio = 0.6
    var subtitles: [Subtitle] = [
        Subtitle(text: "Every answer... is already in my hand.", start: 3.2, end: 7.2),
        Subtitle(text: "All I lack... is your question.", start: 8.65, end: 11.6),
    ]
    /// 播哪一套动画（目前只有 GPT 有两套）："tarot" = 龙娘塔罗（原版），"sword" = 龙娘拔剑（番外）
    var animation = "tarot"
    /// 循环背景用哪一套，和开屏分开选（混搭时接缝处有一下跳，那时浮层已经半透明）
    var loopAnimation = "tarot"
    /// 拔剑版：最后 1 秒反光从剑格扫到剑尖（9.4–10.35s），浮层跟着反光一起淡出、露出界面
    var swordFadeStartSeconds = 9.4
    var swordFadeDurationSeconds = 0.95
    var swordSubtitles: [Subtitle] = [
        Subtitle(text: "The storm has passed...", start: 5.1, end: 6.6),
        Subtitle(text: "Now, I'm listening.", start: 7.0, end: 8.3),
    ]
    // 包里没有拔剑素材（比如用 build.sh 换了自己的动画）就整套按塔罗来：素材、字幕、淡出时间一起退回
    var isSword: Bool { animation == "sword" && Bundle.main.url(forResource: "intro_sword", withExtension: "mp4", subdirectory: "gpt") != nil }
    var isSwordLoop: Bool { loopAnimation == "sword" && Bundle.main.url(forResource: "loop_sword", withExtension: "mp4", subdirectory: "gpt") != nil }
    /// 当前这套动画实际用的透出时间和字幕
    var activeFadeStart: Double { isSword ? swordFadeStartSeconds : fadeStartSeconds }
    var activeFadeDuration: Double { isSword ? swordFadeDurationSeconds : fadeDurationSeconds }
    var activeSubtitles: [Subtitle] { isSword ? swordSubtitles : subtitles }

    init() {}
    init(fade: Double, showSubs: Bool, subs: [Subtitle]) {
        fadeStartSeconds = fade; showSubtitles = showSubs; subtitles = subs
    }
    /// 读设置文件时缺字段用哪个应用的默认值补（load 时先设好）
    static var decodingDefault = Config()
    /// 这个应用能选哪几套动画（只有 GPT 有拔剑）；别的应用设置里写了 sword 也按默认来
    static var decodingAnimationKeys: Set<String> = ["tarot"]
    static var decodingLoopKeys: Set<String> = ["tarot"]
    // 老版本的设置文件缺字段时，用默认值补上，不会整个作废
    init(from d: Decoder) throws {
        let c = try d.container(keyedBy: CodingKeys.self)
        let def = Config.decodingDefault
        func get<T: Decodable>(_ k: CodingKeys, _ fallback: T) -> T {
            ((try? c.decodeIfPresent(T.self, forKey: k)) ?? nil) ?? fallback
        }
        let legacyEnabled = ((try? d.container(keyedBy: Legacy.self).decodeIfPresent(Bool.self, forKey: .enabled)) ?? nil)
        playIntro = get(.playIntro, legacyEnabled ?? def.playIntro)
        loopBackground = get(.loopBackground, def.loopBackground)
        staticBackground = get(.staticBackground, def.staticBackground)
        fadeStartSeconds = get(.fadeStartSeconds, def.fadeStartSeconds)
        fadeDurationSeconds = get(.fadeDurationSeconds, def.fadeDurationSeconds)
        residualAlpha = get(.residualAlpha, def.residualAlpha)
        introVolume = get(.introVolume, def.introVolume)
        showSubtitles = get(.showSubtitles, def.showSubtitles)
        subtitleFadeSeconds = get(.subtitleFadeSeconds, def.subtitleFadeSeconds)
        subtitleWidthRatio = get(.subtitleWidthRatio, def.subtitleWidthRatio)
        subtitles = get(.subtitles, def.subtitles)
        animation = get(.animation, def.animation)
        let valid: Set<String> = Config.decodingAnimationKeys
        if !valid.contains(animation) { animation = def.animation }
        // 老设置没有这一项：跟开屏选的一样；有这一项但不是合法的字符串（数字、null 之类）：回落默认
        if c.contains(.loopAnimation) {
            loopAnimation = get(.loopAnimation, def.loopAnimation)
            if !Config.decodingLoopKeys.contains(loopAnimation) { loopAnimation = def.loopAnimation }
        } else { loopAnimation = animation == "moon" ? def.loopAnimation : animation }
        swordFadeStartSeconds = get(.swordFadeStartSeconds, def.swordFadeStartSeconds)
        swordFadeDurationSeconds = get(.swordFadeDurationSeconds, def.swordFadeDurationSeconds)
        swordSubtitles = get(.swordSubtitles, def.swordSubtitles)
        // 1.0.0 的第二句是 "Now tell me yours."（8.9–11.3s），1.1.0 换了台词和配音；没被用户改过的就跟着换
        if def.subtitles.count > 1, let i = subtitles.firstIndex(where: { $0.text == "Now tell me yours." && $0.start == 8.9 && $0.end == 11.3 }) {
            subtitles[i] = def.subtitles[1]
        }
    }
    private enum Legacy: String, CodingKey { case enabled }

    static var dir: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/AIBootAnimations")
    }
    static func file(_ key: String) -> URL { dir.appendingPathComponent("\(key).json") }

    /// 读某个应用的设置；第一次运行时把原版单独小程序的设置搬过来
    static func load(_ p: Profile) -> Config {
        decodingDefault = p.defaults
        decodingAnimationKeys = Set(p.animations.map { $0.key } + ["tarot"])
        decodingLoopKeys = decodingAnimationKeys
        if p.moonIntro != nil { decodingAnimationKeys.insert("moon") }
        if p.moonLoop != nil { decodingLoopKeys.insert("moon-loop") }
        let f = file(p.key)
        if !FileManager.default.fileExists(atPath: f.path), let legacyDir = p.legacyDir {
            let legacy = FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent("Library/Application Support/\(legacyDir)/config.json")
            if let data = try? Data(contentsOf: legacy), let c = try? JSONDecoder().decode(Config.self, from: data) {
                log("[\(p.menuTitle)] 已把原版的设置搬过来")
                c.save(p.key); return c
            }
        }
        guard let data = try? Data(contentsOf: f),
              let c = try? JSONDecoder().decode(Config.self, from: data) else {
            let c = p.defaults; c.save(p.key); return c
        }
        c.save(p.key)   // 补齐新字段
        return c
    }
    func save(_ key: String) { try? write(key) }
    func write(_ key: String) throws {
        try FileManager.default.createDirectory(at: Config.dir, withIntermediateDirectories: true)
        let enc = JSONEncoder(); enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        try enc.encode(self).write(to: Config.file(key), options: .atomic)
    }
}

struct Subtitle: Codable { var text: String; var start: Double; var end: Double }

// MARK: - 日志

let logURL = FileManager.default.homeDirectoryForCurrentUser
    .appendingPathComponent("Library/Logs/AIBootAnimations.log")

func log(_ msg: String) {
    let f = DateFormatter(); f.dateFormat = "yyyy-MM-dd HH:mm:ss.SSS"
    let line = "\(f.string(from: Date())) \(msg)\n"
    if let h = try? FileHandle(forWritingTo: logURL) {
        h.seekToEndOfFile(); h.write(line.data(using: .utf8)!); try? h.close()
    } else {
        try? line.data(using: .utf8)!.write(to: logURL)
    }
}

// MARK: - 找 ChatGPT 的主窗口（只读位置、PID、层级，不读标题，不需要任何授权）

struct TargetWindow {
    let number: Int
    let cocoaFrame: NSRect
    let coveredByOtherApp: Bool
    let fullyCovered: Bool
    let overlayNeedsOrdering: Bool
    /// 目标 App 自己的选文件面板、sheet、对话框排在主窗口前面并压着它：浮层要让到这些小窗下面
    let ownDialogAbove: Bool
    /// 最靠近主窗口（最下面）那个压着主窗口的同 App 小窗的窗口号
    let ownDialogNumber: Int?
    /// 所有压着主窗口的遮挡窗（同 App 对话框或别的重叠窗口）里最靠近主窗口（最下面）的窗口号
    let lowestCoverNumber: Int?
    let overlayFrame: NSRect?   // 浮层在同一份窗口列表里的位置（Cocoa 坐标）；和目标窗口从同一份列表取，切桌面滑动中才不会各取到不同的一帧
}

private let minimumMainWindowSize = CGSize(width: 300, height: 200)

private func isMainWindowSized(_ bounds: CGRect) -> Bool {
    bounds.width >= minimumMainWindowSize.width && bounds.height >= minimumMainWindowSize.height
}

private func windowBounds(_ info: [String: Any]) -> CGRect? {
    guard let bounds = info[kCGWindowBounds as String] as? [String: CGFloat] else { return nil }
    return CGRect(x: bounds["X"] ?? 0, y: bounds["Y"] ?? 0,
                  width: bounds["Width"] ?? 0, height: bounds["Height"] ?? 0)
}

private let tiledEdgeTolerance: CGFloat = 1  // 容许 1 点的窗口坐标取整误差

/// 相邻的同屏主窗可以一起显示。正在激活的 App 有任何窗口压到目标窗时，仍需让出浮层。
private func isTiledNeighbor(pid: pid_t, of targetNumber: Int) -> Bool {
    guard targetNumber > 0,
          let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                               kCGNullWindowID) as? [[String: Any]],
          let targetInfo = list.first(where: { ($0[kCGWindowNumber as String] as? Int) == targetNumber }),
          let target = windowBounds(targetInfo),
          let primary = NSScreen.screens.first else { return false }
    func center(_ rect: CGRect) -> CGPoint {
        CGPoint(x: rect.midX, y: primary.frame.height - rect.midY)
    }
    guard let screen = NSScreen.screens.first(where: { $0.frame.contains(center(target)) }) else { return false }

    // Dock 可让两窗的边长不同，按较短的边计算，排除只在角落附近相接的窗口。
    let minimumSharedEdgeFraction: CGFloat = 0.7
    var sharesEdge = false
    for info in list {
        guard (info[kCGWindowOwnerPID as String] as? pid_t) == pid,
              (info[kCGWindowLayer as String] as? Int) == 0,
              (info[kCGWindowAlpha as String] as? Double ?? 1) > 0,
              let bounds = windowBounds(info) else { continue }

        let xOverlap = min(target.maxX, bounds.maxX) - max(target.minX, bounds.minX)
        let yOverlap = min(target.maxY, bounds.maxY) - max(target.minY, bounds.minY)
        if xOverlap > 0 && yOverlap > 0 { return false }
        guard isMainWindowSized(bounds), screen.frame.contains(center(bounds)) else { continue }

        let sideBySide = abs(xOverlap) <= tiledEdgeTolerance &&
            yOverlap >= min(target.height, bounds.height) * minimumSharedEdgeFraction
        let stacked = abs(yOverlap) <= tiledEdgeTolerance &&
            xOverlap >= min(target.width, bounds.width) * minimumSharedEdgeFraction
        sharesEdge = sharesEdge || sideBySide || stacked
    }
    return sharesEdge
}

/// WindowManager 的分屏把手跨在窗口边上，出现或消失不代表窗口被盖住。
private func isTilingDivider(_ bounds: CGRect, atEdgeOf target: CGRect, owner: pid_t) -> Bool {
    // 实测把手为 12 × 52 点，给系统尺寸和坐标的取整留一点余量。
    let maximumThickness: CGFloat = 16
    let maximumLength: CGFloat = 64
    let vertical = bounds.width < bounds.height &&
        bounds.width <= maximumThickness && bounds.height <= maximumLength &&
        min(abs(bounds.midX - target.minX), abs(bounds.midX - target.maxX)) <= tiledEdgeTolerance
    let horizontal = bounds.height < bounds.width &&
        bounds.height <= maximumThickness && bounds.width <= maximumLength &&
        min(abs(bounds.midY - target.minY), abs(bounds.midY - target.maxY)) <= tiledEdgeTolerance
    return (vertical || horizontal) &&
        NSRunningApplication(processIdentifier: owner)?.bundleIdentifier == "com.apple.WindowManager"
}

/// preferred：上次跟随的窗口号。它还在屏上就继续跟它，不因为弹出更大的同 App 窗口（选文件面板等）就换目标
/// ignoredNumbers：动画自己的浮层窗口号（overlay、字幕窗、跳过按钮窗），只跳过它们，不跳过设置窗口等本进程其它窗口
func findTargetWindow(pid: pid_t, overlayNumber: Int? = nil, ignoredNumbers: Set<Int> = [], preferred: Int? = nil, allowSwitch: Bool = true, exactTarget: Bool = false, profile: Profile? = nil) -> TargetWindow? {
    guard let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                                kCGNullWindowID) as? [[String: Any]] else { return nil }
    var best: (Int, CGRect)?
    for w in list {
        guard (w[kCGWindowOwnerPID as String] as? Int32) == pid,
              (w[kCGWindowLayer as String] as? Int) == 0,
              let num = w[kCGWindowNumber as String] as? Int,
              let r = windowBounds(w) else { continue }
        if let a = w[kCGWindowAlpha as String] as? Double, a <= 0 { continue }
        guard isMainWindowSized(r) else { continue }
        if num == preferred { best = (num, r); break }
        if exactTarget { continue }
        if best == nil || r.width * r.height > best!.1.width * best!.1.height { best = (num, r) }
    }
    guard let (num, r) = best, let primary = NSScreen.screens.first else { return nil }
    // 列表由前到后排；排在目标窗口前面、又和它重叠的别家窗口（以及本程序的设置窗口），代表目标窗口被盖住了
    var covered = false
    var fullyCovered = false
    var overlayAboveTarget = false
    var coveringWindowBelowOverlay = false
    var ownDialog = false
    var frontMain: Int?   // 排在当前目标前面、又压着它的同 App 大窗：用户点了另一个主窗口
    var dialogNumber: Int?
    var lowestCoverNumber: Int?
    for w in list {
        let number = w[kCGWindowNumber as String] as? Int
        if number == num { break }
        if let overlayNumber, number == overlayNumber { overlayAboveTarget = true; continue }
        if let number, ignoredNumbers.contains(number) { continue }
        guard let owner = w[kCGWindowOwnerPID as String] as? Int32,
              (w[kCGWindowLayer as String] as? Int) == 0,
              let bounds = windowBounds(w) else { continue }
        if let a = w[kCGWindowAlpha as String] as? Double, a <= 0 { continue }
        if owner == pid {
            if profile?.isStarPanel(bounds, on: r) == true { continue }
            // 同 App 的小窗（选文件面板、sheet、对话框）排在主窗口前面且真压着它；太小的辅助窗口不算
            let overlap = bounds.intersection(r)
            // 透明度掉到 0.98 以下 = 对话框正在收回/淡出：当它已经关了，浮层马上回来，不等收回动画走完（等完再回来就会先看到一下黑底）
            let dialogAlpha = w[kCGWindowAlpha as String] as? Double ?? 1
            // 像对话框的才让：sheet（水平居中、顶边挂在主窗口顶上）或比主窗口小一圈的独立面板。
            // 两样都不像、又大到能当主窗口 = 用户把同 App 的另一个主窗口提到了前面，改跟它，别把它当对话框
            let sheetLike = abs(bounds.midX - r.midX) <= 4 && bounds.minY >= r.minY - 2 && bounds.minY <= r.minY + 80
            let smallPanel = bounds.width <= r.width && bounds.height <= r.height && bounds.width * bounds.height <= r.width * r.height * 0.7
            if !sheetLike && !smallPanel && dialogAlpha >= 0.98 && isMainWindowSized(bounds) && overlap.width >= 20 && overlap.height >= 20 {
                if frontMain == nil { frontMain = number }
                continue
            }
            if dialogAlpha >= 0.98, bounds.width >= 80, bounds.height >= 40, overlap.width >= 20, overlap.height >= 20 {
                ownDialog = true
                // 多个重叠遮挡窗同时存在时，取最靠近主窗口（列表里最后一个、最下面）的那个，避免浮层夹在遮挡窗中间
                if let number { dialogNumber = number; lowestCoverNumber = number }
                if overlayAboveTarget { coveringWindowBelowOverlay = true }
            }
            continue
        }
        if bounds.intersects(r) && !isTilingDivider(bounds, atEdgeOf: r, owner: owner) {
            covered = true
            if let number { lowestCoverNumber = number }
            if overlayAboveTarget { coveringWindowBelowOverlay = true }
            if bounds.contains(r), (w[kCGWindowAlpha as String] as? Double ?? 1) >= 1 { fullyCovered = true }
        }
    }
    if allowSwitch && !exactTarget, let frontMain { return findTargetWindow(pid: pid, overlayNumber: overlayNumber, ignoredNumbers: ignoredNumbers, preferred: frontMain, allowSwitch: false, profile: profile) }   // 只换一次，不来回递归
    // CG 坐标原点在主屏左上角，Cocoa 在主屏左下角
    func cocoa(_ r: CGRect) -> NSRect { NSRect(x: r.origin.x, y: primary.frame.height - r.origin.y - r.height, width: r.width, height: r.height) }
    var overlayFrame: NSRect?
    if let overlayNumber, let w = list.first(where: { ($0[kCGWindowNumber as String] as? Int) == overlayNumber }),
       let bounds = windowBounds(w) {
        overlayFrame = cocoa(bounds)
    }
    return TargetWindow(number: num, cocoaFrame: cocoa(r),
                        coveredByOtherApp: covered, fullyCovered: fullyCovered,
                        overlayNeedsOrdering: !overlayAboveTarget || coveringWindowBelowOverlay,
                        ownDialogAbove: ownDialog, ownDialogNumber: dialogNumber, lowestCoverNumber: lowestCoverNumber,
                        overlayFrame: overlayFrame)
}

/// 原窗口号是否仍然存在（含最小化或在别的桌面；窗口已关或进程已退时返回 false）
func windowExists(pid: pid_t, number: Int) -> Bool {
    guard let list = CGWindowListCopyWindowInfo([.excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] else { return false }
    return list.contains {
        ($0[kCGWindowOwnerPID as String] as? Int32) == pid && ($0[kCGWindowNumber as String] as? Int) == number
    }
}

// MARK: - 把开屏和循环拼成一条时间线，放到末尾后跳回循环开始处

struct Timeline { let asset: AVAsset; let loopStart: CMTime }

func buildTimeline(intro: URL?, loop: URL, repeats: Int, muteLoop: Bool = false) -> Timeline? {
    let comp = AVMutableComposition()
    let video = comp.addMutableTrack(withMediaType: .video, preferredTrackID: kCMPersistentTrackID_Invalid)!
    let audio = comp.addMutableTrack(withMediaType: .audio, preferredTrackID: kCMPersistentTrackID_Invalid)!
    var cursor = CMTime.zero

    func append(_ url: URL, count: Int, withAudio: Bool) -> Bool {
        let asset = AVURLAsset(url: url, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        guard let sourceVideo = asset.tracks(withMediaType: .video).first else { return false }
        let videoRange = sourceVideo.timeRange
        guard videoRange.duration.seconds.isFinite, videoRange.duration.seconds > 0 else { return false }
        let sourceAudio = withAudio ? asset.tracks(withMediaType: .audio).first : nil
        let audioRange = sourceAudio.map { CMTimeRangeGetIntersection($0.timeRange, otherRange: videoRange) }
        video.preferredTransform = sourceVideo.preferredTransform
        for _ in 0..<count {
            do { try video.insertTimeRange(videoRange, of: sourceVideo, at: cursor) }
            catch { return false }
            if let sourceAudio, let audioRange, audioRange.isValid, !audioRange.isEmpty {
                try? audio.insertTimeRange(audioRange, of: sourceAudio, at: cursor + (audioRange.start - videoRange.start))
            }
            cursor = cursor + videoRange.duration
        }
        return true
    }

    if let intro, !append(intro, count: 1, withAudio: true) { return nil }
    let loopStart = cursor
    guard append(loop, count: repeats, withAudio: !muteLoop) else { return nil }
    return Timeline(asset: comp.copy() as! AVComposition, loopStart: loopStart)
}

/// 静态背景用：取开屏视频的最后一帧。开屏片尾就是平常进循环时的画面，停在这一帧不会跳。
/// 运行时现取（不另外打包图片）：用户用 build.sh 换了自己的动画也能对上；前后容差都是 0，拿到的就是最后那一帧本身
func lastFrameImage(of url: URL) -> CGImage? {
    let asset = AVURLAsset(url: url, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
    guard let track = asset.tracks(withMediaType: .video).first else { return nil }
    let gen = AVAssetImageGenerator(asset: asset)
    gen.appliesPreferredTrackTransform = true
    gen.requestedTimeToleranceBefore = .zero
    gen.requestedTimeToleranceAfter = .zero
    // 取「结尾前 1 毫秒」那一刻正在显示的画面 = 最后一帧，跟帧率无关（正好取结尾那一刻常常会失败）
    let t = track.timeRange.end - CMTime(value: 1, timescale: 1000)
    return try? gen.copyCGImage(at: t, actualTime: nil)
}

func hasAlphaChannel(_ url: URL) -> Bool {
    url.pathExtension.lowercased() == "mov" &&
        AVURLAsset(url: url).tracks(withMediaType: .video).first?.hasMediaCharacteristic(.containsAlphaChannel) == true
}

// MARK: - 视图

final class PlayerView: NSView {
    let backgroundLayer = CALayer()
    var playerLayer = AVPlayerLayer()   // 换循环样式叠化完会换成新视频的画面层
    init(frame: NSRect, radius: CGFloat) {
        super.init(frame: frame)
        wantsLayer = true
        layer = CALayer()
        layer!.backgroundColor = NSColor.black.cgColor
        layer!.cornerRadius = radius      // 跟目标窗口圆角对齐（Claude 10pt，其他三个 macOS 26 上实测约 17pt）
        layer!.masksToBounds = true
        backgroundLayer.frame = bounds
        backgroundLayer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        backgroundLayer.allowsGroupOpacity = true
        layer!.addSublayer(backgroundLayer)
        playerLayer.videoGravity = .resizeAspectFill
        playerLayer.frame = backgroundLayer.bounds
        playerLayer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        backgroundLayer.addSublayer(playerLayer)
    }
    required init?(coder: NSCoder) { fatalError() }
}

final class SkipButtonView: NSView {
    var onClick: (() -> Void)?
    private let label = NSTextField(labelWithString: "跳过 ›")
    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layer!.cornerRadius = frame.height / 2
        layer!.backgroundColor = NSColor(white: 0, alpha: 0.45).cgColor
        layer!.borderColor = NSColor(white: 1, alpha: 0.35).cgColor
        layer!.borderWidth = 1
        label.font = .systemFont(ofSize: 13, weight: .medium)
        label.textColor = .white
        label.alignment = .center
        label.frame = NSRect(x: 0, y: (frame.height - 17) / 2, width: frame.width, height: 17)
        addSubview(label)
    }
    required init?(coder: NSCoder) { fatalError() }
    override func mouseDown(with event: NSEvent) { onClick?() }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .pointingHand) }
}

/// 英文花体字幕：Bodoni 72 Book Italic（macOS 自带），白字 + 细黑描边 + 柔和阴影，背景再亮也看得清
final class SubtitleView: NSView {
    /// 两层叠起来：底层只画黑色描边 + 柔和阴影，上层是纯白字。黑边只露在字外圈一点点，白字不会被吃成灰色
    let outline = NSTextField(labelWithString: "")
    let fill = NSTextField(labelWithString: "")
    /// 外部统一用它控制渐显渐隐
    let label = NSView()
    var widthRatio = 0.6
    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        label.wantsLayer = true
        label.alphaValue = 0
        for f in [outline, fill] { f.alignment = .center; label.addSubview(f) }
        addSubview(label)
    }
    required init?(coder: NSCoder) { fatalError() }

    func setText(_ text: String) {
        // 字号按窗口宽度算，比例在设置文件 subtitleWidthRatio 里改；窗口特别扁时再按高度限一下
        // 实测 Bodoni 72 斜体下，第一句宽度 ≈ 字号 × 15.5，所以 字号 = 窗口宽 × 比例 ÷ 15.5
        let size = max(18, min(bounds.width * widthRatio / 15.5, bounds.height * 0.09))
        let font = NSFont(name: "BodoniSvtyTwoITCTT-BookIta", size: size)
            ?? NSFontManager.shared.convert(NSFont(name: "Georgia", size: size) ?? .systemFont(ofSize: size), toHaveTrait: .italicFontMask)
        let para = NSMutableParagraphStyle(); para.alignment = .center
        let shadow = NSShadow()
        shadow.shadowColor = NSColor(white: 0, alpha: 0.75)
        shadow.shadowBlurRadius = size * 0.25
        shadow.shadowOffset = .zero
        outline.attributedStringValue = NSAttributedString(string: text, attributes: [
            .font: font, .paragraphStyle: para, .foregroundColor: NSColor.clear,
            .strokeColor: NSColor(white: 0, alpha: 0.9), .strokeWidth: 5.0,   // 正数 = 只描边
            .shadow: shadow,
        ])
        fill.attributedStringValue = NSAttributedString(string: text, attributes: [
            .font: font, .paragraphStyle: para, .foregroundColor: NSColor.white,
        ])
        layoutLabel()
    }
    func layoutLabel() {
        fill.sizeToFit()
        let w = min(fill.frame.width + 24, bounds.width - 40), h = fill.frame.height + 12
        label.frame = NSRect(x: (bounds.width - w) / 2, y: bounds.height * 0.15 - h / 2, width: w, height: h)   // 字的中线在离底边 15% 处
        outline.frame = label.bounds; fill.frame = label.bounds
    }
    override func layout() { super.layout(); layoutLabel() }
}

func makeBorderlessWindow(_ frame: NSRect) -> NSWindow {
    let w = NSWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
    w.isOpaque = false
    w.backgroundColor = .clear
    w.hasShadow = false
    w.isReleasedWhenClosed = false
    w.level = .normal
    // 让 AppKit 在调度中心暂时隐藏浮层，避免它和目标窗口被分开排列。
    // 只待在目标窗口所在的桌面：切桌面时不会被带到别的桌面闪一下；每次重新显示时搬到当前桌面
    w.collectionBehavior = [.moveToActiveSpace, .transient, .fullScreenAuxiliary, .ignoresCycle]
    return w
}

// MARK: - 一次播放

final class Show {
    enum Phase { case intro, revealed, ending, done }

    let pid: pid_t
    let profile: Profile?
    private let targetApp: NSRunningApplication?
    var config: Config
    let withIntro: Bool
    let onDone: (Show) -> Void
    var phase = Phase.intro

    let overlay: NSWindow
    let skipWin: NSWindow
    let subWin: NSWindow
    let subView: SubtitleView
    let playerView: PlayerView
    var player = AVPlayer()      // 换循环样式时换成新的播放器
    var timeline: Timeline
    var item: AVPlayerItem
    var subObserver: Any?
    var currentSub = -1
    var tick: Timer?
    var rampTimer: Timer?
    var timeObserver: Any?
    var volObserver: Any?
    var readyObs: NSKeyValueObservation?
    var itemStatusObs: NSKeyValueObservation?
    var fadeInFallbackTimer: Timer?
    private static let pendingFadeInTimeout: TimeInterval = 3.0
    private var workspaceObservers: [NSObjectProtocol] = []
    private var mouseMonitor: Any?
    private var dragTrackingUntil: TimeInterval = 0
    private static let dragReleaseGrace: TimeInterval = 0.06
    private static let offListSlideLimit: TimeInterval = 1   // 切桌面的滑动不到 1 秒；浮层不在窗口列表里超过这么久就不再当成切桌面
    private static let dialogOrderSettleWait: TimeInterval = 0.05
    private static let dialogOrderSnapshotTimeout: TimeInterval = 0.25
    private var sleeping = false
    var inLoopAudio = false
    var endObserver: NSObjectProtocol?
    var lastTarget = -1
    var lastDialogKey = ""       // 「主窗口号/对话框号/实际锚点号」，没对话框时为空
    var dialogSince = Date()     // 这个遮挡组合什么时候出现的
    var dialogOrderTries = 0     // 已经试过几次把浮层排到锚点下面
    var dialogOrderPendingAt: TimeInterval?   // 上次执行 order(.below) 待快照确认的时间；nil 表示没有待确认请求
    var hiddenForDialog = false  // 确认排不进去（sheet 挂在主窗口上）：当前遮挡组合期间先把浮层藏起来
    private(set) var waitingToStart = false   // 首次重取快照为空：原窗口暂时不可见，等它重新可见并定位排序后再开始播放/音频/淡入
    var lastFrame = NSRect.zero
    var sysAnim = false          // 窗口在做系统动画（最小化、还原、缩放、分屏）时浮层先藏起来
    var stableSince = Date()
    enum SpaceState { case none, sliding, away }
    var spaceState = SpaceState.none   // 浮层正跟着桌面一起滑（sliding），或 ChatGPT 已经随桌面滑走、浮层留在它的桌面上（away）
    var offListSince: TimeInterval?   // 目标窗口开始被挪动、浮层又不在窗口列表里的起始时间
    var lastKeepNormal = false   // 上一次跟随时是否需要保持普通层级（被别的 App 压着，或有本 App 对话框）：切桌面期间拿不到新的窗口列表时用它决定层级
    private(set) var paused = false   // 菜单「暂停循环背景」：画面停在当前这一帧，背景照样盖着
    // 静态背景：开屏放完后盖一张开屏最后一帧的静态图，播放器整个停掉（换成空的，不再解码）
    let introURL: URL
    let alphaIntro: Bool
    var introPlayer: AVPlayer?
    var introLayer: AVPlayerLayer?
    var introItem: AVPlayerItem?
    var introTimeObserver: Any?
    var introSubObserver: Any?
    var introReadyObs: NSKeyValueObservation?
    var introStatusObs: NSKeyValueObservation?
    var introEndObserver: NSObjectProtocol?
    var alphaBackgroundVisible = false
    private var audioPlayer: AVPlayer { introPlayer ?? player }
    let customIntro: Bool
    var stillURL: URL?
    var mediaUsed: Set<URL> = []
    private var imageGeneration = 0
    let stillLayer = CALayer()
    var stillImage: CGImage?
    var stillTried = false, stillLoading = false
    var holdingForStill = false      // 直接开背景 + 静态背景：先不放视频，等最后一帧取出来直接盖上
    var pendingFadeIn = false        // 直接开静态背景时先不淡入，等静态图挂上或回退视频出第一帧再淡入
    private(set) var isStatic = false
    var staticToken = 0
    var introDone = false            // 开屏已经放完（或点了跳过、或这次根本没放开屏）
    var introDoneObserver: Any?
    // 换循环样式的叠化：新视频的播放器和画面层，盖满后接替 player / playerView.playerLayer
    var playingLoopURL: URL?         // 正式播放器上放的是哪个循环文件
    var pendingLoopURL: URL?         // 换了样式但还不能马上换（开屏没放完、背景没淡入），记下等时机
    var loopRepeats = 1000
    var swapPlayer: AVPlayer?
    var swapLayer: AVPlayerLayer?
    var swapURL: URL?
    var swapReadyObs: NSKeyValueObservation?
    var swapStatusObs: NSKeyValueObservation?
    var swapToken = 0
    var swapFading = false
    var swapStale = false            // 等了 3 秒还没出画面
    var timelineLoopURL: URL?        // 静态背景期间记下、还没真正显示出来的循环样式

    init(pid: pid_t, target: TargetWindow, initiallyOnScreen: Bool = true, config: Config, withIntro: Bool,
         timeline: Timeline, introURL: URL, customIntro: Bool = false, stillURL: URL? = nil,
         cornerRadius: CGFloat, profile: Profile? = nil, startPaused: Bool = false, onDone: @escaping (Show) -> Void) {
        alphaIntro = withIntro && hasAlphaChannel(introURL)
        self.customIntro = customIntro; self.stillURL = stillURL
        if customIntro { mediaUsed.insert(introURL) }
        if let stillURL { mediaUsed.insert(stillURL) }
        self.pid = pid; self.profile = profile; self.config = config; self.withIntro = withIntro; self.onDone = onDone
        targetApp = NSRunningApplication(processIdentifier: pid)
        paused = startPaused && !withIntro && !config.staticBackground
        self.timeline = timeline; self.introURL = introURL
        lastTarget = target.number   // 从一开始就粘住这个窗口
        item = AVPlayerItem(asset: timeline.asset)
        player.automaticallyWaitsToMinimizeStalling = false

        overlay = makeBorderlessWindow(target.cocoaFrame)
        playerView = PlayerView(frame: NSRect(origin: .zero, size: target.cocoaFrame.size), radius: cornerRadius)
        playerView.autoresizingMask = [.width, .height]
        overlay.contentView = playerView

        let frame = target.cocoaFrame
        skipWin = makeBorderlessWindow(NSRect(x: frame.maxX - 90, y: frame.maxY - 72, width: 72, height: 28))
        let btn = SkipButtonView(frame: NSRect(x: 0, y: 0, width: 72, height: 28))
        skipWin.contentView = btn

        subWin = makeBorderlessWindow(target.cocoaFrame)
        subWin.ignoresMouseEvents = true
        subView = SubtitleView(frame: NSRect(origin: .zero, size: target.cocoaFrame.size))
        subView.autoresizingMask = [.width, .height]
        subWin.contentView = subView
        btn.onClick = { [weak self] in self?.skipIntro() }

        playerView.playerLayer.player = player
        let shownAt = Date()
        readyObs = playerView.playerLayer.observe(\.isReadyForDisplay) { [weak self] l, _ in
            if l.isReadyForDisplay {
                DispatchQueue.main.async {
                    guard let self, self.phase != .done, !self.waitingToStart else { return }
                    log(self.alphaIntro
                        ? "底层循环背景首帧就绪，用时 \(Int(Date().timeIntervalSince(shownAt) * 1000))ms"
                        : "第一帧出画面，用时 \(Int(Date().timeIntervalSince(shownAt) * 1000))ms")
                    if self.paused && !self.isStatic { self.player.pause() }
                    if self.pendingFadeIn && !self.holdingForStill {
                        self.startFadeIn()
                    }
                }
            }
        }
        player.actionAtItemEnd = .none

        if alphaIntro {
            overlay.ignoresMouseEvents = false   // 开屏阶段拦住点击
            playerView.layer?.backgroundColor = NSColor.clear.cgColor
            setBackgroundOpacity(0)
            player.volume = 0
            if config.loopBackground && !config.staticBackground && timeline.loopStart == .zero {
                observeStatus(of: item)
                observeEnd(of: item)
                player.replaceCurrentItem(with: item)
            }
            let introAsset = AVURLAsset(url: introURL, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
            let ip = AVPlayer()
            ip.automaticallyWaitsToMinimizeStalling = false
            ip.actionAtItemEnd = .none
            let ii = AVPlayerItem(asset: introAsset)
            let il = AVPlayerLayer(player: ip)
            il.videoGravity = .resizeAspectFill
            il.isOpaque = false
            il.frame = playerView.bounds
            il.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
            playerView.layer!.insertSublayer(il, above: playerView.backgroundLayer)
            introPlayer = ip; introItem = ii; introLayer = il
            introStatusObs = ii.observe(\.status, options: [.new]) { [weak self] it, _ in
                guard it.status == .failed else { return }
                DispatchQueue.main.async {
                    guard let self, self.phase != .done, self.introPlayer?.currentItem === it else { return }
                    log("透明开屏加载失败：\(it.error?.localizedDescription ?? "未知错误")")
                    if self.phase == .intro { self.teardown() }
                }
            }
            introReadyObs = il.observe(\.isReadyForDisplay, options: [.initial, .new]) { [weak self] l, _ in
                guard l.isReadyForDisplay else { return }
                DispatchQueue.main.async {
                    guard let self, self.phase != .done else { return }
                    self.introReadyObs?.invalidate(); self.introReadyObs = nil
                    log("第一帧出画面，用时 \(Int(Date().timeIntervalSince(shownAt) * 1000))ms")
                    guard !self.waitingToStart else { return }
                    self.prepareAlphaBackground()
                }
            }
            introEndObserver = NotificationCenter.default.addObserver(
                forName: .AVPlayerItemDidPlayToEndTime, object: ii, queue: .main) { [weak self] _ in
                self?.finishAlphaIntro()
            }
            ip.replaceCurrentItem(with: ii)
            let introSeconds = introAsset.tracks(withMediaType: .video).first?.timeRange.duration.seconds ?? introAsset.duration.seconds
            let fadeStart = max(0.01, introSeconds - 0.5)
            let fadeAt = CMTime(seconds: fadeStart, preferredTimescale: 600)
            introTimeObserver = ip.addBoundaryTimeObserver(forTimes: [NSValue(time: fadeAt)], queue: .main) { [weak self] in
                self?.reveal()
            }
            if !customIntro && config.showSubtitles && !config.activeSubtitles.isEmpty {
                introSubObserver = ip.addPeriodicTimeObserver(forInterval: CMTime(value: 1, timescale: 30), queue: .main) { [weak self] t in
                    self?.updateSubtitle(at: t.seconds)
                }
            }
            log(config.loopBackground
                ? "透明开屏：底层背景随光带同步透出"
                : "透明开屏：按视频逐帧蒙版透出目标窗口")
        } else {
            observeStatus(of: item)
            player.replaceCurrentItem(with: item)
            observeEnd(of: item)

            if withIntro {
                overlay.ignoresMouseEvents = false   // 开屏阶段拦住点击
                let fadeStart = customIntro ? max(0.1, timeline.loopStart.seconds - 0.8) : config.activeFadeStart
                let fadeAt = CMTimeMinimum(CMTime(seconds: fadeStart, preferredTimescale: 600), timeline.loopStart)
                timeObserver = player.addBoundaryTimeObserver(forTimes: [NSValue(time: fadeAt)], queue: .main) { [weak self] in
                    self?.reveal()
                }
                if !customIntro && config.showSubtitles && !config.activeSubtitles.isEmpty {
                    subObserver = player.addPeriodicTimeObserver(forInterval: CMTime(value: 1, timescale: 30), queue: .main) { [weak self] t in
                        self?.updateSubtitle(at: t.seconds)
                    }
                }
                // 开屏音轨放完（成片结束、进入循环文件）时，音量换成循环背景音量
                volObserver = player.addBoundaryTimeObserver(forTimes: [NSValue(time: timeline.loopStart)], queue: .main) { [weak self] in
                    guard let self, self.phase == .revealed, !self.inLoopAudio else { return }
                    self.hideSubtitles()
                    self.inLoopAudio = true
                    self.rampVolume(to: 0, over: 1.5)   // 循环段只是风声，静音
                }
                // 开屏放完的那一刻：开着静态背景就在这里盖上最后一帧、停掉播放器（正好接在开屏片尾，不会跳）
                introDoneObserver = player.addBoundaryTimeObserver(forTimes: [NSValue(time: timeline.loopStart)], queue: .main) { [weak self] in
                    guard let self, !self.introDone else { return }
                    self.introDone = true
                    self.updateStatic(fade: 0)
                }
            } else {
                phase = .revealed
                introDone = true
                inLoopAudio = true
                overlay.ignoresMouseEvents = true
                playerView.layer?.backgroundColor = NSColor.clear.cgColor
                overlay.alphaValue = 0
                player.volume = 0
            }
        }

        let initialInterval: TimeInterval
        if initiallyOnScreen {
            initialInterval = beginPlayback(for: target)
        } else {
            waitingToStart = true
            log("目标窗口 \(target.number) 暂时不可见，等它重新可见后再启动播放")
            initialInterval = 0.1
        }

        scheduleFollow(every: initialInterval)
        mouseMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .leftMouseUp]) { [weak self] event in
            guard let self, !self.sleeping, self.phase != .done else { return }
            let now = ProcessInfo.processInfo.systemUptime
            if event.type == .leftMouseDown {
                guard self.overlay.isVisible,
                      self.lastFrame.insetBy(dx: -8, dy: -8).contains(NSEvent.mouseLocation) else { return }
            } else {
                guard now <= self.dragTrackingUntil else { return }
            }
            // 先捕获按下，避免等到低频定时器才发现拖动；松手后再跟几帧。
            self.dragTrackingUntil = now + Self.dragReleaseGrace
            self.refreshTracking()
        }
        let workspace = NSWorkspace.shared.notificationCenter
        workspaceObservers.append(workspace.addObserver(
            forName: NSWorkspace.activeSpaceDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
                self?.refreshTracking()
            })
        workspaceObservers.append(workspace.addObserver(
            forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { [weak self] _ in
                guard let self, self.phase != .done else { return }
                self.sleeping = true
                self.dragTrackingUntil = 0
                self.tick?.invalidate()
            })
        workspaceObservers.append(workspace.addObserver(
            forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
                self?.sleeping = false
                self?.refreshTracking()
            })
        workspaceObservers.append(workspace.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] n in
            let app = n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            if let self, let app, app.processIdentifier != self.pid {
                self.noteOtherActivation(pid: app.processIdentifier)
            }
            self?.refreshTracking()
        })
    }
    var lastOtherActivation = Date.distantPast

    private func noteOtherActivation(pid activatedPID: pid_t) {
        let followingCurrentSpace = spaceState == .none && overlay.isOnActiveSpace
        // 分屏另一侧的窗口只是贴边，无需为它预先降层。刷新窗口列表时仍照常处理真正的遮挡。
        if followingCurrentSpace && isTiledNeighbor(pid: activatedPID, of: lastTarget) {
            lastOtherActivation = .distantPast
            return
        }

        // 普通 App 刚到前台时可能要盖住目标窗，窗口列表稍后才会反映出来。
        lastOtherActivation = Date()
        // 切桌面时改层级或重新排序，可能让浮层掉到主窗下面或跟到另一个桌面。
        guard followingCurrentSpace, overlay.isVisible, overlay.level != .normal else { return }
        for window in [overlay, subWin, skipWin] { window.level = .normal }
        if lastTarget >= 0 { overlay.order(.above, relativeTo: lastTarget) }
    }

    private func scheduleFollow(every interval: TimeInterval) {
        if let tick, tick.isValid, tick.timeInterval == interval { return }
        tick?.invalidate()
        // 固定节拍，避免把每次查询耗时额外加到下一帧的等待时间。
        let timer = Timer(timeInterval: interval, repeats: true) { [weak self] _ in
            self?.refreshTracking()
        }
        timer.tolerance = interval >= 0.1 ? interval / 10 : 0
        tick = timer
        RunLoop.main.add(timer, forMode: .common)
    }

    var ownWindowNumbers: Set<Int> {
        Set([overlay.windowNumber, subWin.windowNumber, skipWin.windowNumber].filter { $0 > 0 })
    }

    func refreshTracking() {
        guard !sleeping, phase != .done else { return }
        let interval = follow()
        if phase != .done { scheduleFollow(every: interval) }
    }

    func place(_ t: TargetWindow) {
        let frame = t.cocoaFrame
        guard frame != lastFrame else { return }
        if overlay.frame.size != frame.size {
            overlay.setFrame(frame, display: true)
            if subWin.parent === overlay { subWin.setFrame(frame, display: true) }
            if skipWin.parent === overlay {
                skipWin.setFrameOrigin(NSPoint(x: frame.maxX - 90, y: frame.maxY - 72))
            }
        } else if overlay.frame.origin != frame.origin {
            // 子窗口会随父窗口一起移动。
            overlay.setFrameOrigin(frame.origin)
        }
        lastFrame = frame
    }

    /// 确认原窗口可见并定位排序后再启动播放、音频和外层淡入
    private func beginPlayback(for target: TargetWindow) -> TimeInterval {
        waitingToStart = false
        place(target)
        if withIntro {
            overlay.addChildWindow(subWin, ordered: .above)    // 字幕单独一层，不跟着背景变半透明
            overlay.addChildWindow(skipWin, ordered: .above)   // 「跳过」只用来跳过开屏；循环背景在菜单栏关
            audioPlayer.volume = Float(config.introVolume)
        }
        let initialInterval = applyOrdering(for: target) ?? 0.1
        if config.staticBackground { loadStill() }   // 趁开屏还在放先把最后一帧取好
        if alphaIntro {
            introPlayer?.play()
            if introLayer?.isReadyForDisplay == true { prepareAlphaBackground() }
        } else if !withIntro && config.staticBackground {
            holdingForStill = true   // 直接开背景：不放循环，等最后一帧就绪再淡入
            pendingFadeIn = true
            scheduleFadeInFallback()
        } else if !paused || !playerView.playerLayer.isReadyForDisplay {
            player.play()
        }
        log(withIntro ? "开始播放开屏动画，目标窗口 \(target.number) \(target.cocoaFrame)"
                      : "直接开启循环背景，目标窗口 \(target.number)")
        if !withIntro && !pendingFadeIn {
            NSAnimationContext.runAnimationGroup { ctx in
                ctx.duration = config.fadeDurationSeconds
                overlay.animator().alphaValue = config.residualAlpha
            }
        }
        applyPendingLoop()   // 等窗口可见期间换过循环样式：开始播放后补上
        return initialInterval
    }

    /// 切桌面那一刻，新桌面上的 App 可能已经到前台、把浮层降成了普通层级（那时 isOnActiveSpace 可能还没更新）。
    /// 没被遮挡时恢复成浮动层级；被别的 App 压着或开着本 App 对话框时降回普通层级。
    /// 只改层级、不重新排序，不会被带到别的桌面。
    private func syncLevelWhileSwitchingSpace(keepNormal: Bool) {
        let targetLevel: NSWindow.Level = keepNormal ? .normal : .floating
        guard overlay.level != targetLevel else { return }
        for w in [overlay, subWin, skipWin] { w.level = targetLevel }
    }

    /// 跟着 ChatGPT 窗口移动/缩放，并保持正好压在它上面（不会盖到别的 App 的窗口）
    private func follow() -> TimeInterval {
        if waitingToStart {
            guard let t = findTargetWindow(pid: pid, overlayNumber: overlay.windowNumber,
                                           ignoredNumbers: delegate.overlayWindowNumbers.union(ownWindowNumbers),
                                           preferred: lastTarget, allowSwitch: false, exactTarget: true, profile: profile) else {
                if !windowExists(pid: pid, number: lastTarget) {
                    log("等待启动期间目标窗口 \(lastTarget) 已消失，取消这次开屏")
                    teardown()
                }
                return 0.1
            }
            return beginPlayback(for: t)
        }
        guard let t = findTargetWindow(pid: pid, overlayNumber: overlay.windowNumber,
                                       ignoredNumbers: delegate.overlayWindowNumbers.union(ownWindowNumbers),
                                       preferred: lastTarget >= 0 ? lastTarget : nil, profile: profile) else {
            // 刚才正跟着桌面滑，或浮层不在当前桌面 = 用户切到别的桌面了：浮层留在 ChatGPT 那个桌面上，切回来时跟着桌面一起滑进来，不用等。
            // 滑走的那一刻 isOnActiveSpace 可能还没更新，不能单靠它
            // 已经回到浮层所在的桌面、看得到浮层，却还是找不到目标窗口 = 窗口在别的桌面时被关掉了，照下面藏起来
            let backWithoutTarget = spaceState == .away && overlay.isOnActiveSpace && overlay.occlusionState.contains(.visible)
            if overlay.isVisible && !backWithoutTarget && (spaceState != .none || !overlay.isOnActiveSpace) {
                if spaceState != .away { spaceState = .away; log("目标 App 在别的桌面，浮层留在它的桌面上") }
                syncLevelWhileSwitchingSpace(keepNormal: lastKeepNormal)
                offListSince = nil
            } else {
                if backWithoutTarget { spaceState = .none; log("回到桌面后找不到目标窗口，浮层藏起来") }
                if overlay.isVisible { overlay.orderOut(nil) }
                sysAnim = true; stableSince = Date()   // 再出现时多半是从 Dock 还原的动画，等停稳再露面
                hiddenForDialog = false; lastDialogKey = ""; dialogOrderTries = 0; dialogOrderPendingAt = nil   // 目标真正离屏隐藏：对话框状态清掉，回来时重新判断
            }
            // 唤醒时窗口和应用列表都可能暂时为空。只在确认原进程退出后才结束播放。
            if targetApp?.isTerminated == true || (kill(pid, 0) == -1 && errno == ESRCH) {
                log("目标应用进程已退出，结束窗口跟随")
                finish(fast: true)
            }
            return 0.1   // 最小化期间查窗口列表很便宜，0.1 秒一查，还原时背景能马上回来
        }
        let now = ProcessInfo.processInfo.systemUptime
        let frameChanged = t.cocoaFrame != lastFrame && t.number == lastTarget   // 换跟另一个主窗口不算系统动画，直接跳过去
        let mouseDown = NSEvent.pressedMouseButtons & 1 != 0
        if mouseDown && (frameChanged || now <= dragTrackingUntil) {
            dragTrackingUntil = now + Self.dragReleaseGrace
        }
        let trackingDrag = now <= dragTrackingUntil
        // 大小没变、没在拖动，而且浮层被挪离了 place() 放的位置、挪的距离和 ChatGPT 窗口一样 = 系统正在平移整个桌面（切桌面，含滑到一半停住）：
        // 浮层和 ChatGPT 窗口会被一起平移，不藏也不动它；滑动中回报的位置不能拿来 place，否则会被移两次。
        // 浮层明明显示着、却不在屏幕上的窗口列表里 = 它所在的桌面已经滑出画面，ChatGPT 窗口这时还可能以偏移一整屏的位置留在列表里，一样当成切桌面。
        // 两边挪得不一样多（例如拔掉外接显示器、改分辨率，系统各自挪窗口）就不是切桌面，照下面原本的做法藏起来、停稳再贴回去
        let movedWithDesktop: Bool
        if let o = t.overlayFrame {
            offListSince = nil
            movedWithDesktop = (abs(o.minX - lastFrame.minX) >= 1 || abs(o.minY - lastFrame.minY) >= 1)
                && abs(o.minX - t.cocoaFrame.minX) < 1 && abs(o.minY - t.cocoaFrame.minY) < 1
        } else {
            // 从窗口开始被挪动算起，超过 offListSlideLimit 还不在列表里就不是切桌面（例如拔掉外接显示器后窗口停在新位置），照下面藏起来、停稳再贴回去
            if !frameChanged { offListSince = nil } else if offListSince == nil { offListSince = now }
            movedWithDesktop = now - (offListSince ?? now) < Self.offListSlideLimit
        }
        if frameChanged && !sysAnim && overlay.isVisible && !trackingDrag
            && abs(t.cocoaFrame.width - lastFrame.width) < 1 && abs(t.cocoaFrame.height - lastFrame.height) < 1
            && movedWithDesktop {
            if spaceState != .sliding { spaceState = .sliding; log("切桌面：浮层跟着桌面一起平移，不藏也不动它") }
            let needNormal = t.coveredByOtherApp || t.ownDialogAbove
            if needNormal { lastKeepNormal = true }
            let wasFloating = overlay.level != .normal
            syncLevelWhileSwitchingSpace(keepNormal: lastKeepNormal)
            // 滑动中首次发现遮挡/对话框（刚从浮动降下）或当前排序不安全：不在这里相对排序（会把浮层带到别的桌面），先藏起来等稳定后再排
            if needNormal && (wasFloating || t.overlayNeedsOrdering) {
                overlay.orderOut(nil)
                spaceState = .none
                sysAnim = true; stableSince = Date(); lastFrame = t.cocoaFrame
                log("切桌面中出现遮挡，无法确认安全位置，浮层先藏起来")
            }
            return 0.1
        }
        let wasFollowingSpace = spaceState != .none
        spaceState = .none
        if frameChanged {
            // 最小化、分屏等系统动画期间先隐藏浮层，拖动结束的最后几帧继续跟随。
            if !trackingDrag && !sysAnim && overlay.isVisible { log("窗口在做系统动画，浮层先藏起来"); sysAnim = true }
            if sysAnim { stableSince = Date(); lastFrame = t.cocoaFrame }
        }
        if sysAnim {
            if overlay.isVisible { overlay.orderOut(nil) }
            if Date().timeIntervalSince(stableSince) < 0.18 { return 0.1 }   // 停稳 0.18 秒再回来
            sysAnim = false
            lastFrame = .zero   // 让 place 一定按最新位置重设一次
            log("窗口停稳，浮层回来")
        }
        place(t)
        // 目标窗口被挪到别的桌面：重新显示一次，浮层才会跟过去。刚跟着桌面滑回来时 isOnActiveSpace 可能还没更新，不能当成被挪走
        if !wasFollowingSpace && overlay.isVisible && !overlay.isOnActiveSpace { overlay.orderOut(nil) }
        if let dialogInterval = applyOrdering(for: t) { return dialogInterval }
        if t.fullyCovered { return 0.5 }
        guard trackingDrag else { return 0.1 }
        let refreshRate = overlay.screen?.maximumFramesPerSecond ?? 60
        return 1.0 / Double(min(120, max(60, refreshRate)))
    }

    /// 按目标窗口此刻的遮挡和对话框状态定好层级并排到对应位置；返回非 nil 表示需要立刻按该间隔轮询（如对话框开着）
    private func applyOrdering(for t: TargetWindow) -> TimeInterval? {
        // 目标窗口没被别的 App 压着（不管它在不在前台）：浮层放到浮动层级，点目标 App 时它把自己窗口提上来也盖不过浮层
        //   （以前只在目标 App 在前台时才升，别的 App 最小化后再点目标 App，目标 App 会先盖过浮层一两帧，看着就是闪黑）
        // 被别的 App 压着：降回普通层级，紧贴在目标窗口上方，不会盖住别的 App（这种情况点目标 App 仍可能轻微闪一下：目标 App 提窗口比外部程序快，抢不过）
        let frontPID = NSWorkspace.shared.frontmostApplication?.processIdentifier ?? -1
        // 别的 App 刚到前台的 0.3 秒内先不升（它的窗口可能正要盖上来，窗口列表还没反映）；目标 App 自己在前台不受限
        let otherJustActivated = frontPID != pid && Date().timeIntervalSince(lastOtherActivation) < 0.3
        lastKeepNormal = t.coveredByOtherApp || t.ownDialogAbove
        // App 自己弹出选文件面板、对话框时也降回普通层级、排到最靠近主窗口的遮挡窗下面，让这些窗口露在浮层上面；关掉后恢复
        let dialogKey = t.ownDialogAbove ? "\(t.number)/\(t.ownDialogNumber ?? -1)/\(t.lowestCoverNumber ?? -1)" : ""
        if dialogKey != lastDialogKey {
            // 对话框、主窗口或实际遮挡锚点变了：隐藏状态和重试次数都从头来，允许重新尝试
            let wasEmpty = lastDialogKey.isEmpty
            lastDialogKey = dialogKey; dialogOrderTries = 0; dialogOrderPendingAt = nil; dialogSince = Date()
            hiddenForDialog = false
            if !t.ownDialogAbove { log("对话框关了，浮层恢复") }
            else if wasEmpty { log("App 弹出对话框，浮层让到它下面") }
            else { log("遮挡关系变化，重新尝试排到对话框下面") }
        }
        if t.ownDialogAbove, let anchor = t.lowestCoverNumber {
            // 对话框开着：每 1/60 秒查一次，关掉时马上恢复浮动层级（慢了 App 先把主窗口提上来会闪黑）
            // 浮层已经藏了：刚弹出的 1 秒内保持快，之后约 15 次/秒（关对话框时晚几十毫秒露面不会闪黑）
            if hiddenForDialog { return Date().timeIntervalSince(dialogSince) < 1 ? 1.0 / 60 : 1.0 / 15 }
            if overlay.level != .normal || t.overlayNeedsOrdering || !overlay.isVisible {
                let now = ProcessInfo.processInfo.systemUptime
                if let pendingAt = dialogOrderPendingAt {
                    let elapsed = now - pendingAt
                    // 刚调完 order(.below)，快照可能还没反映排序结果（或刚显示的浮层还没进窗口列表）：先等有效快照，不误判失败
                    if elapsed < Self.dialogOrderSettleWait || (t.overlayFrame == nil && elapsed < Self.dialogOrderSnapshotTimeout) {
                        if t.number != lastTarget { lastTarget = t.number; log("跟随窗口 \(t.number)") }
                        return 1.0 / 60
                    }
                    dialogOrderPendingAt = nil
                }
                if dialogOrderTries >= 2 {
                    // 多次有效快照仍排不到主窗口之上、所有遮挡窗之下（如 sheet 和主窗口是一组）：当前遮挡组合期间保持隐藏，避免每轮闪现
                    hiddenForDialog = true; overlay.orderOut(nil); log("对话框是挂在主窗口上的，浮层先藏起来")
                    return 1.0 / 60
                }
                dialogOrderTries += 1
                dialogOrderPendingAt = now
                for w in [overlay, subWin, skipWin] where w.level != .normal { w.level = .normal }
                overlay.order(.below, relativeTo: anchor)
            } else {
                dialogOrderTries = 0
                dialogOrderPendingAt = nil
            }
            if t.number != lastTarget { lastTarget = t.number; log("跟随窗口 \(t.number)") }
            return 1.0 / 60
        }
        let level: NSWindow.Level = !t.coveredByOtherApp && !t.ownDialogAbove && !otherJustActivated ? .floating : .normal
        // 先把层级定好再显示，直接排到最终位置，不经过「先到最前面、再退回目标窗口上方」的中间状态
        let levelChanged = overlay.level != level
        if levelChanged {
            for w in [overlay, subWin, skipWin] { w.level = level }
        }
        let wasVisible = overlay.isVisible
        if level == .normal {
            if !wasVisible || levelChanged || t.overlayNeedsOrdering {
                overlay.order(.above, relativeTo: t.number)
            }
        } else if !wasVisible { overlay.orderFront(nil) }
        if t.number != lastTarget { lastTarget = t.number; log("跟随窗口 \(t.number)") }
        return nil
    }

    private func setBackgroundOpacity(_ opacity: Float) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        playerView.backgroundLayer.opacity = opacity
        CATransaction.commit()
    }

    private func ensureAlphaLoopPlaying() {
        guard timeline.loopStart == .zero else { return }
        if player.currentItem == nil {
            observeStatus(of: item)
            observeEnd(of: item)
            player.replaceCurrentItem(with: item)
        }
        player.volume = 0
        if !paused { player.play() }
    }

    /// 透明开屏首帧盖住全屏后，提前把底层背景按 residualAlpha 启动在开屏层下面，
    /// 扫光揭幕时透明左侧就会立刻显现那一部分的动态或静态背景。
    private func prepareAlphaBackground(force: Bool = false) {
        guard alphaIntro, phase != .ending && phase != .done, !waitingToStart else { return }
        guard force || introDone || introLayer?.isReadyForDisplay == true else { return }
        guard config.loopBackground else {
            alphaBackgroundVisible = false
            setBackgroundOpacity(0)
            if !isStatic { player.pause() }
            return
        }
        alphaBackgroundVisible = true
        setBackgroundOpacity(Float(config.residualAlpha))
        if config.staticBackground {
            if let img = stillImage {
                if !isStatic { enterStatic(img, fade: 0, stopAfter: 0) }
            } else if stillTried {
                ensureAlphaLoopPlaying()
            } else {
                loadStill()
            }
        } else if isStatic {
            leaveStatic()
        } else {
            ensureAlphaLoopPlaying()
        }
    }

    private func teardownAlphaIntro() {
        introReadyObs?.invalidate(); introReadyObs = nil
        introStatusObs?.invalidate(); introStatusObs = nil
        if let o = introEndObserver { NotificationCenter.default.removeObserver(o); introEndObserver = nil }
        if let ip = introPlayer {
            if let o = introTimeObserver { ip.removeTimeObserver(o); introTimeObserver = nil }
            if let o = introSubObserver { ip.removeTimeObserver(o); introSubObserver = nil }
            ip.pause()
            ip.replaceCurrentItem(with: nil)
        }
        introTimeObserver = nil; introSubObserver = nil
        introLayer?.removeFromSuperlayer()
        introLayer?.player = nil
        introLayer = nil
        introPlayer = nil
        introItem = nil
    }

    private func finishAlphaIntro() {
        guard alphaIntro, phase != .ending && phase != .done, !introDone else { return }
        if phase == .intro { reveal() }
        introDone = true
        inLoopAudio = true
        hideSubtitles()
        teardownAlphaIntro()
        guard config.loopBackground else { teardown(); return }
        prepareAlphaBackground(force: true)
        updateStatic(fade: 0)
    }

    /// 点「跳过」：跳过开屏。开着循环背景就直接跳到循环段并透出界面，否则整个关掉
    func skipIntro() {
        guard phase == .intro, !waitingToStart else { return }
        log("点了跳过开屏")
        guard config.loopBackground else { finish(fast: true); return }
        hideSubtitles()
        introDone = true
        if alphaIntro {
            inLoopAudio = true
            if let o = introTimeObserver, let ip = introPlayer { ip.removeTimeObserver(o); introTimeObserver = nil }
            if let o = introEndObserver { NotificationCenter.default.removeObserver(o); introEndObserver = nil }
            prepareAlphaBackground(force: true)
            if let layer = introLayer {
                CATransaction.begin()
                CATransaction.setAnimationDuration(0.9)
                CATransaction.setAnimationTimingFunction(CAMediaTimingFunction(name: .easeInEaseOut))
                CATransaction.setCompletionBlock { [weak self] in
                    guard let self, self.introLayer === layer else { return }
                    self.teardownAlphaIntro()
                }
                layer.opacity = 0
                CATransaction.commit()
            } else {
                teardownAlphaIntro()
            }
            rampVolume(to: 0, over: 0.9)
            reveal(quick: true)
            return
        }
        if config.staticBackground, let img = stillImage {
            // 静态背景：不跳到循环段了。最后一帧垫在下面，当前画面截图盖在上面淡出；开屏音效淡完再停播放器
            let snap = CALayer()
            if let cur = currentFrameImage() {
                snap.contents = cur
                snap.contentsGravity = .resizeAspectFill
                snap.frame = playerView.backgroundLayer.bounds
                snap.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
                playerView.backgroundLayer.addSublayer(snap)
            }
            enterStatic(img, fade: 0, stopAfter: 0.9)
            CATransaction.begin()
            CATransaction.setAnimationDuration(0.9)
            CATransaction.setAnimationTimingFunction(CAMediaTimingFunction(name: .easeInEaseOut))
            CATransaction.setCompletionBlock { snap.removeFromSuperlayer() }
            snap.opacity = 0
            CATransaction.commit()
            inLoopAudio = true
            rampVolume(to: 0, over: 0.9)
            reveal(quick: true)
            return
        }
        // 先把当前这一帧截下来盖在上面，跳到循环段后再让它慢慢淡出，不会硬切
        let snap = CALayer()
        if let img = currentFrameImage() {
            snap.contents = img
            snap.contentsGravity = .resizeAspectFill
            snap.frame = playerView.backgroundLayer.bounds
            snap.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
            playerView.backgroundLayer.addSublayer(snap)
        }
        player.seek(to: timeline.loopStart, toleranceBefore: .zero, toleranceAfter: .zero) { _ in
            DispatchQueue.main.async {
                CATransaction.begin()
                CATransaction.setAnimationDuration(0.9)
                CATransaction.setAnimationTimingFunction(CAMediaTimingFunction(name: .easeInEaseOut))
                CATransaction.setCompletionBlock { snap.removeFromSuperlayer() }
                snap.opacity = 0
                CATransaction.commit()
            }
        }
        inLoopAudio = true
        rampVolume(to: 0, over: 0.9)   // 开屏音效随画面一起淡出，循环背景静音
        reveal(quick: true)
    }

    func currentFrameImage() -> CGImage? {
        let t = item.currentTime()
        func grab(_ asset: AVAsset, tolerance: Double) -> CGImage? {
            let gen = AVAssetImageGenerator(asset: asset)
            gen.appliesPreferredTrackTransform = true
            gen.requestedTimeToleranceBefore = CMTime(seconds: tolerance, preferredTimescale: 600)
            gen.requestedTimeToleranceAfter = CMTime(seconds: tolerance, preferredTimescale: 600)
            return try? gen.copyCGImage(at: t, actualTime: nil)
        }
        // 开屏在时间线最前面，时间与 intro.mp4 一致；优先直接从开屏文件抓帧，
        // 避免解析 1000 段 AVComposition 的额外开销以及个别关键帧前的 -11832 失败重试（PR #12，作者 Zbcc0826）
        if t < timeline.loopStart {
            let asset = AVURLAsset(url: introURL)
            if let img = grab(asset, tolerance: 0.05) ?? grab(asset, tolerance: 0.2) { return img }
        }
        if let img = grab(timeline.asset, tolerance: 0.05) { return img }
        log("跳过时没抓到当前帧，直接切换")
        return nil
    }

    // 字幕：按播放时间算透明度，入场、出场按 subtitleFadeSeconds 渐显渐隐（默认 0.5 秒）
    func updateSubtitle(at t: Double) {
        guard phase == .intro || phase == .revealed, config.showSubtitles else { return }
        let fade = config.subtitleFadeSeconds
        guard let i = config.activeSubtitles.firstIndex(where: { t >= $0.start && t <= $0.end }) else {
            if currentSub >= 0 && subView.label.alphaValue > 0 { log(String(format: "字幕 %d 消失，视频时间 %.3fs", currentSub + 1, t)) }
            subView.label.alphaValue = 0; return
        }
        let sub = config.activeSubtitles[i]
        if i != currentSub { currentSub = i; subView.widthRatio = config.subtitleWidthRatio; subView.setText(sub.text); log(String(format: "字幕 %d 出现，视频时间 %.3fs", i + 1, t)) }
        let a = min(1, (t - sub.start) / fade, (sub.end - t) / fade)
        subView.label.alphaValue = CGFloat(max(0, a))
    }

    func hideSubtitles() {
        if let o = subObserver { player.removeTimeObserver(o); subObserver = nil }
        if let o = introSubObserver, let ip = introPlayer { ip.removeTimeObserver(o); introSubObserver = nil }
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = 0.4
            subView.label.animator().alphaValue = 0
        }
    }

    func reveal(quick: Bool = false) {
        guard phase == .intro else { return }
        phase = .revealed
        overlay.ignoresMouseEvents = true   // 透出后点击直接落到 ChatGPT 上
        playerView.layer?.backgroundColor = NSColor.clear.cgColor   // 万一视频层某帧没画出来，露出的是 ChatGPT 而不是黑块
        overlay.removeChildWindow(skipWin); skipWin.orderOut(nil)   // 进入循环背景后不再显示「跳过」
        if alphaIntro {
            if !quick {
                // 视频自带预乘透明度，底层背景已在 backgroundLayer 按 residualAlpha 运行。
                // 窗口保持不透明度 1，光带右侧维持实心开屏，左侧随透明区域同步透出背景与桌面。
                hideSubtitles()
                prepareAlphaBackground(force: true)
                log(config.loopBackground ? "按光带揭幕，底层背景同步透出，保留原声至片尾" : "按光带揭幕，保留原声至片尾")
            } else {
                updateStatic(fade: 0.5)
            }
            return
        }
        // 拔剑版跟着剑光淡出：先慢后快（ease-in 三次曲线），不是匀速
        let swordEase = !customIntro && config.isSword && !quick ? CAMediaTimingFunction(controlPoints: 0.55, 0.055, 0.675, 0.19) : nil
        let fadeDuration = customIntro ? 0.8 : config.activeFadeDuration
        if !config.loopBackground {
            log("进入循环帧，循环背景已关，淡出")
            finish(fast: false, duration: (customIntro || config.isSword) && !quick ? fadeDuration : nil, timing: swordEase); return
        }
        log("进入循环帧，透出界面")
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = quick ? 0.9 : fadeDuration
            if let swordEase { ctx.timingFunction = swordEase }
            overlay.animator().alphaValue = config.residualAlpha
        }
        // 开屏音效（冲击声、闪光）照常放完，等进入循环文件再换音量
        updateStatic(fade: 0.5)   // 跳过开屏、还没取到最后一帧时，取到后再淡入
    }

    // MARK: 静态背景

    /// 放完一整条后跳回循环开头继续（换了新的播放项目时要重新挂）
    func observeEnd(of it: AVPlayerItem) {
        if let o = endObserver { NotificationCenter.default.removeObserver(o) }
        // 放完后跳回循环开头，避免重播开屏。
        endObserver = NotificationCenter.default.addObserver(
            forName: .AVPlayerItemDidPlayToEndTime, object: it, queue: .main) { [weak self] _ in
            guard let self, self.phase != .done, !self.paused, !self.isStatic else { return }
            if self.alphaIntro && self.introDone && !self.config.loopBackground { self.teardown(); return }
            log("时间线放到头，跳回循环开头继续")
            self.player.seek(to: self.timeline.loopStart, toleranceBefore: .zero, toleranceAfter: .zero)
            self.player.play()
        }
    }

    // MARK: 换循环样式

    /// 菜单里换了循环样式：正在放循环背景就马上换。新视频叠在旧视频上面 0.5 秒淡入，盖满后撤掉旧的（同 AI Wallpaper 换动画的叠化）。
    /// 开屏还没放完、背景还没淡入时先记下，进了循环段再换；静态背景盖着时直接换（看不见视频，关掉静态背景后放的就是新样式）
    func changeBackground(video: URL, image: URL?, key: String, config next: Config, repeats: Int) {
        if image != stillURL {
            imageGeneration += 1
            stillLoading = false; stillTried = false; stillImage = nil
            stillURL = image
        }
        if let image {
            mediaUsed.insert(image)
            apply(next)
        } else {
            // 静态图盖着时先换好时间线，再揭开静态图。
            switchLoop(to: video, key: key, repeats: repeats)
            if config.staticBackground != next.staticBackground { apply(next) }
        }
    }

    func switchLoop(to url: URL, key: String, repeats: Int) {
        mediaUsed.insert(url)
        config.loopAnimation = key
        loopRepeats = repeats
        guard phase != .ending && phase != .done else { return }
        pendingLoopURL = url
        applyPendingLoop()
    }

    func applyPendingLoop() {
        guard let url = pendingLoopURL, phase == .revealed, introDone, !waitingToStart,
              !pendingFadeIn, !holdingForStill else { return }
        pendingLoopURL = nil
        let t0 = Date()
        if isStatic {
            // 静态图盖着（或正在淡入）：只记下新样式的时间线，当前画面和开屏音效照旧，关掉静态背景时 leaveStatic 按它重建。
            // 等它真的出了画面（unveilStill）才算换成，失败了菜单里再点同一个样式还能重试
            cancelSwap(fade: 0.2)
            guard let next = buildTimeline(intro: nil, loop: url, repeats: loopRepeats) else { return }
            timeline = next
            timelineLoopURL = url
            log("静态背景盖着，循环样式记成 \(url.lastPathComponent)，关掉静态背景后生效（时间线 \(Int(Date().timeIntervalSince(t0) * 1000))ms）")
            return
        }
        if url == playingLoopURL {   // 叠化途中又点回原来的样式：把还没盖满的新视频淡掉
            cancelSwap(fade: 0.2); return
        }
        if url == swapURL && !swapStale { return }   // 正在叠化成这个；等了 3 秒还没出画面的话允许重来
        guard let tl = buildTimeline(intro: nil, loop: url, repeats: loopRepeats) else { return }
        let ms = Int(Date().timeIntervalSince(t0) * 1000)
        cancelSwap(fade: 0.2)   // 上一次叠化还没盖满：让它快速淡掉，旧画面继续垫底
        let np = AVPlayer()
        np.automaticallyWaitsToMinimizeStalling = false
        np.actionAtItemEnd = .none
        np.volume = 0   // 循环段静音
        let it = AVPlayerItem(asset: tl.asset)
        swapToken += 1
        let token = swapToken
        // 新素材加载失败：放弃这次，旧画面接着放；菜单里再点一次同一个样式会重试。先挂监听再放进播放器，免得漏掉
        swapStatusObs = it.observe(\.status, options: [.initial, .new]) { [weak self] it, _ in
            guard it.status == .failed else { return }
            DispatchQueue.main.async {
                guard let self, token == self.swapToken else { return }
                log("新循环样式加载失败：\(it.error?.localizedDescription ?? "未知错误")，继续放原来的")
                self.cancelSwap()
            }
        }
        np.replaceCurrentItem(with: it)
        let layer = AVPlayerLayer(player: np)
        layer.videoGravity = .resizeAspectFill
        CATransaction.begin(); CATransaction.setDisableActions(true)
        layer.frame = playerView.backgroundLayer.bounds
        layer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        layer.opacity = 0
        playerView.backgroundLayer.insertSublayer(layer, above: playerView.playerLayer)
        CATransaction.commit()
        swapPlayer = np; swapLayer = layer; swapURL = url; swapFading = false; swapStale = false
        np.play()
        log("换循环样式 → \(url.lastPathComponent)（时间线 \(ms)ms），等新视频出第一帧")
        swapReadyObs = layer.observe(\.isReadyForDisplay, options: [.initial, .new]) { [weak self] l, _ in
            guard l.isReadyForDisplay else { return }
            DispatchQueue.main.async { self?.fadeInSwap(token, timeline: tl, item: it, url: url, since: t0) }
        }
        // 3 秒还没出画面（窗口最小化、在别的桌面等）：旧画面留着，继续等新视频出画面再叠化，不硬换
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak self] in
            guard let self, token == self.swapToken, !self.swapFading else { return }
            self.swapStale = true   // 菜单里再点同一个样式会重新建
            log("新循环样式 3 秒还没出画面，旧画面先留着，继续等")
        }
    }

    private func fadeInSwap(_ token: Int, timeline tl: Timeline, item it: AVPlayerItem, url: URL, since t0: Date) {
        guard token == swapToken, !swapFading, let layer = swapLayer, let np = swapPlayer, phase == .revealed else { return }
        swapFading = true
        swapReadyObs?.invalidate(); swapReadyObs = nil
        if paused { np.pause() }
        log("新循环样式出画面（\(Int(Date().timeIntervalSince(t0) * 1000))ms），0.5 秒叠化")
        CATransaction.begin()
        CATransaction.setAnimationDuration(0.5)
        CATransaction.setAnimationTimingFunction(CAMediaTimingFunction(name: .easeInEaseOut))
        CATransaction.setCompletionBlock { [weak self] in self?.completeSwap(token, timeline: tl, item: it, url: url) }
        layer.opacity = 1
        CATransaction.commit()
    }

    /// 新视频已经盖满：它接替成正式的播放器，旧播放器和它的画面层撤掉
    private func completeSwap(_ token: Int, timeline tl: Timeline, item it: AVPlayerItem, url: URL) {
        guard token == swapToken, let layer = swapLayer, let np = swapPlayer, phase == .revealed else { return }
        if it.status == .failed {   // 失败回调还排在后面：不接替，旧画面留着
            log("新循环样式加载失败：\(it.error?.localizedDescription ?? "未知错误")，继续放原来的")
            cancelSwap(); return
        }
        let old = player, oldLayer = playerView.playerLayer
        // 开屏阶段挂在旧播放器上的时间监听：开屏早放完了用不上，跟旧播放器一起拿掉（留着的话 teardown 会拿去新播放器上移除而崩溃）
        dropIntroObservers()
        rampTimer?.invalidate()
        readyObs?.invalidate(); readyObs = nil
        swapToken += 1   // 这次叠化已完成：作废它的 3 秒超时检查
        swapStatusObs?.invalidate(); swapStatusObs = nil
        swapLayer = nil; swapPlayer = nil; swapURL = nil; swapFading = false
        player = np; timeline = tl; item = it; playingLoopURL = url; timelineLoopURL = nil
        inLoopAudio = true; np.volume = 0
        playerView.playerLayer = layer
        observeEnd(of: it); observeStatus(of: it)
        CATransaction.begin(); CATransaction.setDisableActions(true)
        oldLayer.removeFromSuperlayer()
        CATransaction.commit()
        oldLayer.player = nil
        old.pause(); old.replaceCurrentItem(with: nil)
        log("循环样式已换成 \(url.lastPathComponent)")
    }

    /// 开屏阶段挂在 player 上的时间监听（透出、换音量、开屏放完、字幕）。换了新样式的时间线后时间对不上，要拆掉，
    /// 否则新循环从 0 秒放起会在 3 秒左右又冒出开屏字幕
    func dropIntroObservers() {
        if let o = timeObserver { player.removeTimeObserver(o); timeObserver = nil }
        if let o = volObserver { player.removeTimeObserver(o); volObserver = nil }
        if let o = introDoneObserver { player.removeTimeObserver(o); introDoneObserver = nil }
        if let o = subObserver { player.removeTimeObserver(o); subObserver = nil }
    }

    /// 作废还没完成的叠化；fade > 0 时新视频从当前透明度淡掉再撤
    func cancelSwap(fade: Double = 0) {
        guard let layer = swapLayer, let np = swapPlayer else { return }
        swapToken += 1   // 先作废，下面拿掉动画时触发的完成回调不会再接替
        swapReadyObs?.invalidate(); swapReadyObs = nil
        swapStatusObs?.invalidate(); swapStatusObs = nil
        swapLayer = nil; swapPlayer = nil; swapURL = nil; swapFading = false; swapStale = false
        let drop = { layer.removeFromSuperlayer(); layer.player = nil; np.pause(); np.replaceCurrentItem(with: nil) }
        let cur = layer.presentation()?.opacity ?? layer.opacity
        CATransaction.begin(); CATransaction.setDisableActions(true)
        layer.removeAllAnimations()
        layer.opacity = cur
        if !(fade > 0 && cur > 0) { drop() }
        CATransaction.commit()
        guard fade > 0 && cur > 0 else { return }
        CATransaction.begin()
        CATransaction.setAnimationDuration(fade)
        CATransaction.setCompletionBlock { drop() }
        layer.opacity = 0
        CATransaction.commit()
    }

    func observeStatus(of it: AVPlayerItem) {
        itemStatusObs?.invalidate()
        itemStatusObs = it.observe(\.status, options: [.new]) { [weak self] it, _ in
            guard it.status == .failed else { return }
            DispatchQueue.main.async {
                guard let self, self.phase != .done, self.player.currentItem === it else { return }
                log("播放器加载失败：\(it.error?.localizedDescription ?? "未知错误")")
                if self.phase == .intro && !self.alphaIntro { self.teardown(); return }
                if self.pendingFadeIn && !self.holdingForStill && !self.isStatic && !self.waitingToStart {
                    self.fadeInFallbackTimer?.invalidate(); self.fadeInFallbackTimer = nil
                    self.teardown()
                }
            }
        }
    }

    /// 后台取开屏最后一帧，只取一次；取到后按当前设置决定要不要盖上
    func loadStill() {
        guard !stillTried, !stillLoading else { return }
        stillLoading = true
        // 透明开屏的末帧为全透明。原版静帧取自双剑视频。
        let fallback = Bundle.main.url(forResource:"intro",withExtension:"mp4",subdirectory:"antigravity")
        let url = alphaIntro && profile?.assetKey == "antigravity" ? (fallback ?? introURL) : introURL
        let imageURL = stillURL, t0 = Date(), generation = imageGeneration
        DispatchQueue.global(qos: .userInitiated).async {
            let img = imageURL.flatMap(ImportSource.image) ?? lastFrameImage(of: url)
            DispatchQueue.main.async { [weak self] in
                guard let self, self.phase != .done, self.imageGeneration == generation else { return }
                self.stillImage = img; self.stillTried = true; self.stillLoading = false
                log(img == nil ? "取不到开屏最后一帧，静态背景用不了，照常放循环"
                               : "静态背景准备好（\(img!.width)×\(img!.height)，\(Int(Date().timeIntervalSince(t0) * 1000))ms）")
                if self.isStatic, self.config.staticBackground, let img {
                    self.enterStatic(img, fade: 0, stopAfter: 0)
                }
                let wasHolding = self.holdingForStill
                if wasHolding && (img == nil || !self.config.staticBackground) {
                    self.releaseHoldingForStill()
                }
                if self.alphaIntro && self.alphaBackgroundVisible && self.config.loopBackground && self.config.staticBackground && img == nil {
                    self.ensureAlphaLoopPlaying()
                }
                self.updateStatic(fade: (wasHolding || (self.alphaIntro && !self.introDone)) ? 0 : 0.5)
            }
        }
    }

    private func scheduleFadeInFallback() {
        fadeInFallbackTimer?.invalidate()
        let timer = Timer(timeInterval: Self.pendingFadeInTimeout, repeats: false) { [weak self] _ in
            guard let self, self.phase == .revealed, self.pendingFadeIn, !self.waitingToStart else { return }
            self.fadeInFallbackTimer = nil
            if self.holdingForStill {
                log("等待开屏最后一帧超时（\(Int(Self.pendingFadeInTimeout)) 秒），改用循环视频回退")
                self.releaseHoldingForStill()
                return
            }
            if self.player.currentItem?.status != .failed && self.playerView.playerLayer.isReadyForDisplay {
                if self.paused { self.player.pause() }
                self.startFadeIn()
            } else {
                log("等待循环背景首帧超时（\(Int(Self.pendingFadeInTimeout)) 秒），结束本次显示")
                self.teardown()
            }
        }
        fadeInFallbackTimer = timer
        RunLoop.main.add(timer, forMode: .common)
    }

    /// 退出「等待开屏尾帧」：先让循环视频解出首帧再淡入/执行暂停，避免无画面淡入或永远透明
    private func releaseHoldingForStill() {
        guard holdingForStill else { return }
        holdingForStill = false
        if player.currentItem?.status == .failed {
            log("循环背景播放器已失败，结束本次显示")
            fadeInFallbackTimer?.invalidate(); fadeInFallbackTimer = nil
            teardown()
            return
        }
        if playerView.playerLayer.isReadyForDisplay {
            if paused { player.pause() } else { player.play() }
            startFadeIn()
        } else {
            // 即使已请求暂停，也先放一下解出首帧；isReadyForDisplay 回调里立刻停住再淡入
            player.play()
            scheduleFadeInFallback()
        }
    }

    private func startFadeIn() {
        guard pendingFadeIn, phase == .revealed else { return }
        fadeInFallbackTimer?.invalidate(); fadeInFallbackTimer = nil
        pendingFadeIn = false
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = config.fadeDurationSeconds
            overlay.animator().alphaValue = config.residualAlpha
        }
        applyPendingLoop()
    }

    /// 按设置切换：开着静态背景且开屏已放完 → 盖上最后一帧；关掉 → 恢复循环。重复调用没关系
    func updateStatic(fade: Double) {
        guard phase != .ending && phase != .done, !waitingToStart else { return }
        defer { applyPendingLoop() }   // 开屏放完、静态背景开关后，补上之前记下的循环样式
        if config.staticBackground && stillImage == nil { loadStill() }
        if !config.staticBackground && holdingForStill {
            releaseHoldingForStill()
        }
        let canPrepareBehindAlpha = alphaIntro && alphaBackgroundVisible && config.loopBackground
        guard phase == .revealed || canPrepareBehindAlpha else { return }
        if config.staticBackground {
            guard !isStatic else { return }
            // 开屏尾巴还在放：等它放完自然定格。被「暂停」停在半路的话等不到放完，直接定格到最后一帧
            guard introDone || paused || canPrepareBehindAlpha else { return }
            guard let img = stillImage else { loadStill(); return }
            if !introDone && !canPrepareBehindAlpha { introDone = true; hideSubtitles() }
            holdingForStill = false
            let f = (pendingFadeIn || (alphaIntro && !introDone)) ? 0 : fade
            enterStatic(img, fade: f, stopAfter: f)
            if pendingFadeIn { startFadeIn() }
        } else if isStatic {
            leaveStatic()
        }
    }

    /// 盖上最后一帧；fade 秒淡入，stopAfter 秒后停掉播放器（换成空的，真正不再解码）
    func enterStatic(_ img: CGImage, fade: Double, stopAfter: Double) {
        if let u = swapURL { cancelSwap(fade: 0.2); pendingLoopURL = u }   // 叠化到一半盖静态图：新视频 0.2 秒淡掉，样式记下，关静态背景后生效
        isStatic = true
        staticToken += 1
        let token = staticToken
        if paused { paused = false }   // 静态背景本来就不动，「暂停」用不上；关掉静态背景后循环照常放
        // 静态图还在（刚关掉又马上打开，它正盖着或正在淡出）：从它现在的透明度接着淡入，不从 0 重来
        let cur: Float = stillLayer.superlayer != nil ? (stillLayer.presentation()?.opacity ?? stillLayer.opacity) : 0
        stillLayer.removeAllAnimations()
        CATransaction.begin(); CATransaction.setDisableActions(true)
        stillLayer.contents = img
        stillLayer.contentsGravity = .resizeAspectFill   // 跟视频层一样铺满裁切
        stillLayer.frame = playerView.backgroundLayer.bounds
        stillLayer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        if stillLayer.superlayer == nil { playerView.backgroundLayer.insertSublayer(stillLayer, above: playerView.playerLayer) }
        stillLayer.opacity = fade > 0 ? cur : 1
        CATransaction.commit()
        if fade > 0 {
            CATransaction.begin()
            CATransaction.setAnimationDuration(fade)
            stillLayer.opacity = 1
            CATransaction.commit()
        }
        let stop = { [weak self] in
            guard let self, self.isStatic, self.staticToken == token, self.phase != .done else { return }
            if !self.alphaIntro || self.introDone { self.rampTimer?.invalidate() }
            self.player.pause()
            self.player.replaceCurrentItem(with: nil)   // 不只是暂停：播放项目整个拿掉，解码器释放
            self.itemStatusObs?.invalidate(); self.itemStatusObs = nil
            log("静态背景：停在开屏最后一帧，循环视频已停掉")
        }
        if stopAfter > 0 { DispatchQueue.main.asyncAfter(deadline: .now() + stopAfter) { stop() } } else { stop() }
    }

    /// 关掉静态背景：重新挂上时间线从循环开头放，确认循环真的出了画面再把最后一帧淡掉（循环片头接的就是开屏片尾）
    func leaveStatic() {
        isStatic = false
        staticToken += 1
        let token = staticToken
        log("静态背景关掉，恢复循环背景")
        if !alphaIntro || introDone {
            rampTimer?.invalidate()
            inLoopAudio = true
        }
        player.volume = 0   // 循环段静音（从开屏尾巴直接跳过来时也一样）
        if alphaIntro && timeline.loopStart != .zero { return }
        if player.currentItem == nil || player.currentItem?.asset !== timeline.asset {
            // 播放器已停，或盖静态图期间换过循环样式：按当前时间线重建
            if timeline.loopStart == .zero { dropIntroObservers() }   // 只有循环段的新时间线，开屏时间监听全都对不上
            let it = AVPlayerItem(asset: timeline.asset)
            item = it
            observeEnd(of: it); observeStatus(of: it)
            player.replaceCurrentItem(with: it)
            player.seek(to: timeline.loopStart, toleranceBefore: .zero, toleranceAfter: .zero)
        } else {
            // 播放器没来得及停（淡入那半秒里又关掉）：可能还停在开屏尾巴上，也可能刚好放到头没跳回去，统一跳到循环开头（静态图盖着看不见）
            player.seek(to: timeline.loopStart, toleranceBefore: .zero, toleranceAfter: .zero)
        }
        // 还在淡入、播放器没来得及停的话它本来就在走；不管哪种，都等下面确认出画面再撤图
        if !paused { player.play() }
        // 每 0.05 秒看一眼：播放项目就绪、画面层可显示、进度到了循环段并且往前走了，才撤静态图。
        // 没出画面就一直盖着静态图（总比露空白好），一直查到出画面、又切回静态、或浮层关掉为止
        let t0 = Date()
        var lastT = CMTime.invalid
        var warned = false
        let timer = Timer(timeInterval: 0.05, repeats: true) { [weak self] timer in
            guard let self, !self.isStatic, self.staticToken == token, self.phase != .done else { timer.invalidate(); return }
            let now = self.player.currentTime()
            let moving = lastT.isValid && now > lastT
            lastT = now
            if self.player.currentItem?.status == .readyToPlay, self.playerView.playerLayer.isReadyForDisplay,
               now >= self.timeline.loopStart, moving || self.paused {
                timer.invalidate(); self.unveilStill(token)
            } else if !warned && Date().timeIntervalSince(t0) > 5 {
                warned = true; log("恢复循环 5 秒还没出画面，静态图先盖着，继续等")
            }
        }
        RunLoop.main.add(timer, forMode: .common)
    }

    func unveilStill(_ token: Int) {
        guard !isStatic, staticToken == token, phase != .done else { return }
        if let u = timelineLoopURL { playingLoopURL = u; timelineLoopURL = nil; log("循环样式已换成 \(u.lastPathComponent)") }
        CATransaction.begin()
        CATransaction.setAnimationDuration(0.3)
        CATransaction.setCompletionBlock { [weak self] in
            guard let self, !self.isStatic, self.staticToken == token else { return }
            self.stillLayer.removeFromSuperlayer()
        }
        stillLayer.opacity = 0
        CATransaction.commit()
    }

    /// 暂停 / 继续循环背景。只在循环背景阶段有用；开屏还在放时不让暂停
    func setPaused(_ p: Bool) {
        guard phase == .revealed, !waitingToStart, p != paused, !isStatic else { return }   // 静态背景时没有在放的视频
        paused = p
        if p {
            // 还在等回退视频首帧时先让它解出第一帧，isReadyForDisplay / 超时兜底里会立刻停住再淡入
            if !holdingForStill && (!pendingFadeIn || playerView.playerLayer.isReadyForDisplay) { player.pause() }
        } else {
            if !holdingForStill { player.play() }
        }
        if swapFading { p ? swapPlayer?.pause() : swapPlayer?.play() }
        log(p ? "暂停循环背景" : "继续播放循环背景")
        if p { updateStatic(fade: 0.5) }   // 开着静态背景、开屏尾巴还没放完就点了暂停：等不到放完，直接定格到最后一帧
    }

    /// 菜单里拖滑块时实时生效
    func apply(_ c: Config) {
        // 正在放的这一场素材已定，动画选择和它的字幕、透出时间不跟着换，下次开场才换
        var c = c; c.animation = config.animation; c.loopAnimation = config.loopAnimation
        config = c
        guard phase != .ending && phase != .done, !waitingToStart else { return }
        if alphaIntro {
            if !c.loopBackground {
                alphaBackgroundVisible = false
                setBackgroundOpacity(0)
                if !isStatic { player.pause() }
            } else if alphaBackgroundVisible || introDone {
                setBackgroundOpacity(Float(c.residualAlpha))
                if !c.staticBackground && !isStatic { ensureAlphaLoopPlaying() }
            } else if introLayer?.isReadyForDisplay == true {
                prepareAlphaBackground()
            }
        } else if phase == .revealed && !pendingFadeIn {
            overlay.alphaValue = c.residualAlpha
        }
        rampTimer?.invalidate()
        audioPlayer.volume = inLoopAudio ? 0 : Float(c.introVolume)
        updateStatic(fade: (alphaIntro && !introDone) ? 0 : 0.5)   // 菜单里开关静态背景时马上切换（滑块拖动时这里什么都不做）
    }

    func rampVolume(to target: Float, over seconds: Double, then: (() -> Void)? = nil) {
        rampTimer?.invalidate()
        let active = audioPlayer
        let start = active.volume, t0 = Date()
        rampTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 30, repeats: true) { [weak self] timer in
            guard let self else { timer.invalidate(); return }
            let k = min(1, Date().timeIntervalSince(t0) / max(seconds, 0.01))
            self.audioPlayer.volume = start + (target - start) * Float(k)
            if k >= 1 { timer.invalidate(); then?() }
        }
    }

    func finish(fast: Bool, duration: Double? = nil, timing: CAMediaTimingFunction? = nil) {
        guard phase != .ending && phase != .done else { return }
        if waitingToStart { teardown(); return }
        phase = .ending
        // 叠化不再接替：已经叠上去的画面跟着整体淡出，teardown 时一起撤
        swapToken += 1; swapReadyObs?.invalidate(); swapReadyObs = nil; swapStatusObs?.invalidate(); swapStatusObs = nil
        pendingLoopURL = nil
        overlay.ignoresMouseEvents = true
        let d = duration ?? (fast ? 0.4 : 1.2)
        log(fast ? "关闭（跳过）" : "淡出")
        skipWin.orderOut(nil)
        hideSubtitles()
        rampVolume(to: 0, over: d)
        NSAnimationContext.runAnimationGroup({ ctx in
            ctx.duration = d
            if let timing { ctx.timingFunction = timing }
            overlay.animator().alphaValue = 0
        }, completionHandler: { [weak self] in self?.teardown() })
    }

    func teardown() {
        guard phase != .done else { return }
        phase = .done
        tick?.invalidate(); rampTimer?.invalidate(); fadeInFallbackTimer?.invalidate(); fadeInFallbackTimer = nil
        readyObs?.invalidate(); readyObs = nil
        itemStatusObs?.invalidate(); itemStatusObs = nil
        if let mouseMonitor { NSEvent.removeMonitor(mouseMonitor) }
        teardownAlphaIntro()
        if let o = timeObserver { player.removeTimeObserver(o); timeObserver = nil }
        if let o = volObserver { player.removeTimeObserver(o); volObserver = nil }
        if let o = introDoneObserver { player.removeTimeObserver(o); introDoneObserver = nil }
        stillLayer.removeFromSuperlayer(); stillLayer.contents = nil; stillImage = nil   // 放掉最后一帧那张图
        if let o = subObserver { player.removeTimeObserver(o); subObserver = nil }
        if let o = endObserver { NotificationCenter.default.removeObserver(o); endObserver = nil }
        let workspace = NSWorkspace.shared.notificationCenter
        workspaceObservers.forEach { workspace.removeObserver($0) }
        cancelSwap()
        player.pause(); player.replaceCurrentItem(with: nil)
        if skipWin.parent === overlay { overlay.removeChildWindow(skipWin) }
        if subWin.parent === overlay { overlay.removeChildWindow(subWin) }
        skipWin.orderOut(nil); subWin.orderOut(nil); overlay.orderOut(nil)
        log("播放结束")
        onDone(self)
    }
}

// MARK: - 菜单里的滑块

final class SliderRow: NSView {
    let slider: NSSlider
    let valueLabel = NSTextField(labelWithString: "")
    var onChange: ((Double) -> Void)?

    init(title: String, value: Double, max: Double) {
        slider = NSSlider(value: value, minValue: 0, maxValue: max, target: nil, action: nil)
        super.init(frame: NSRect(x: 0, y: 0, width: 260, height: 46))
        let t = NSTextField(labelWithString: title)
        t.font = .menuFont(ofSize: 13)
        t.frame = NSRect(x: 20, y: 24, width: 170, height: 17)
        valueLabel.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        valueLabel.textColor = .secondaryLabelColor
        valueLabel.alignment = .right
        valueLabel.frame = NSRect(x: 190, y: 24, width: 50, height: 17)
        slider.frame = NSRect(x: 18, y: 4, width: 224, height: 20)
        slider.isContinuous = true
        slider.target = self; slider.action = #selector(changed)
        addSubview(t); addSubview(valueLabel); addSubview(slider)
        refreshLabel()
    }
    required init?(coder: NSCoder) { fatalError() }
    func refreshLabel() { valueLabel.stringValue = "\(Int((slider.doubleValue * 100).rounded()))%" }
    @objc func changed() { refreshLabel(); onChange?(slider.doubleValue) }
}

// MARK: - 设置窗口（菜单栏图标被系统藏起来时也能调）

/// Controller 里有自己的 log（带应用名前缀），它用这个调到全局的 log
func globalLog(_ m: String) { log(m) }

// MARK: - 设置窗口（菜单栏图标被系统藏起来时也能调）：最上面先选应用，下面是这个应用自己的设置

final class SettingsWindow: NSWindowController {
    let picker = NSPopUpButton(frame: .zero, pullsDown: false)
    let animPicker = NSPopUpButton(frame: .zero, pullsDown: false)       // 开屏用哪套；这个应用有几套动画时才显示
    let loopAnimPicker = NSPopUpButton(frame: .zero, pullsDown: false)   // 循环背景用哪套
    let intro = NSButton(checkboxWithTitle: "", target: nil, action: nil)
    let loop = NSButton(checkboxWithTitle: "保留循环背景", target: nil, action: nil)
    let still = NSButton(checkboxWithTitle: "背景停在开屏最后一帧（不放循环，省电）", target: nil, action: nil)
    var rows: [SliderRow] = []
    weak var app: AppDelegate?
    var shown: [Controller] = []   // 下拉框里列出的（这台 Mac 上装了的）应用
    var current: Controller? { picker.indexOfSelectedItem >= 0 && picker.indexOfSelectedItem < shown.count ? shown[picker.indexOfSelectedItem] : nil }

    init(app: AppDelegate) {
        self.app = app
        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 300, height: 470),
                         styleMask: [.titled, .closable], backing: .buffered, defer: false)
        w.title = "AI 开机动画"
        w.isReleasedWhenClosed = false
        super.init(window: w)
        reloadPicker()
        picker.target = self; picker.action = #selector(picked)
        animPicker.target = self; animPicker.action = #selector(pickedAnimation)
        loopAnimPicker.target = self; loopAnimPicker.action = #selector(pickedLoopAnimation)
        intro.target = self; intro.action = #selector(toggled)
        loop.target = self; loop.action = #selector(toggled)
        still.target = self; still.action = #selector(toggled)
        let r1 = SliderRow(title: "背景不透明度", value: 0.25, max: 0.8)
        r1.onChange = { [weak self] v in self?.current?.update { $0.residualAlpha = v } }
        let r2 = SliderRow(title: "开屏音量", value: 1, max: 1)
        r2.onChange = { [weak self] v in self?.current?.update { $0.introVolume = v } }
        rows = [r1, r2]
        let b1 = NSButton(title: "播放一次开屏动画", target: self, action: #selector(previewIntro))
        let b2 = NSButton(title: "开启循环背景", target: self, action: #selector(previewLoop))
        let b3 = NSButton(title: "关掉动画 / 背景", target: self, action: #selector(stopShow))
        let tip = NSTextField(wrappingLabelWithString: "以后想打开这个窗口：在聚焦搜索（⌘空格）里搜 AIBootAnimations 打开。")
        tip.font = .systemFont(ofSize: 11); tip.textColor = .secondaryLabelColor
        for r in rows { r.widthAnchor.constraint(equalToConstant: 260).isActive = true
                        r.heightAnchor.constraint(equalToConstant: 46).isActive = true }
        let stack = NSStackView(views: [picker, animPicker, loopAnimPicker, intro, loop, still] + rows + [b1, b2, b3, tip])
        stack.orientation = .vertical; stack.alignment = .leading; stack.spacing = 10
        stack.edgeInsets = NSEdgeInsets(top: 18, left: 20, bottom: 18, right: 20)
        stack.setCustomSpacing(16, after: picker); stack.setCustomSpacing(16, after: still); stack.setCustomSpacing(16, after: r2)
        tip.preferredMaxLayoutWidth = 260
        w.contentView = stack
        refresh()
    }
    required init?(coder: NSCoder) { fatalError() }

    func reloadPicker() {
        let keep = current
        shown = app?.controllers.filter { $0.installed } ?? []
        if shown.isEmpty { shown = app?.controllers ?? [] }   // 一个都没装：全列出来，至少能看设置
        picker.removeAllItems()
        picker.addItems(withTitles: shown.map { $0.p.menuTitle })
        if let k = keep, let i = shown.firstIndex(where: { $0 === k }) {
            picker.selectItem(at: i)
        } else if let i = shown.firstIndex(where: { $0.targetRunning }) {
            picker.selectItem(at: i)
        } else if !shown.isEmpty {
            picker.selectItem(at: 0)
        }
    }
    func select(_ c: Controller) {
        if let i = shown.firstIndex(where: { $0 === c }) { picker.selectItem(at: i) }
        refresh()
    }
    func refresh() {
        guard let c = current else { return }
        for (picker, isLoop) in [(animPicker, false), (loopAnimPicker, true)] {
            let options = c.options(loop: isLoop)
            picker.removeAllItems()
            for option in options {
                picker.addItem(withTitle: (isLoop ? "循环：" : "开屏：") + option.title)
                picker.lastItem?.representedObject = option.key
            }
            picker.selectItem(at: options.firstIndex { $0.key == c.activeKey(loop: isLoop) } ?? 0)
            picker.isHidden = options.count <= 1
        }
        still.isEnabled = c.selected(true)?.image != true
        still.title = still.isEnabled ? "背景停在开屏最后一帧（不放循环，省电）" : "使用已选的静态图片"
        intro.title = "打开 \(c.p.appName) 时播放开屏动画"
        intro.state = c.config.playIntro ? .on : .off
        loop.state = c.config.loopBackground ? .on : .off
        still.state = c.playbackConfig.staticBackground ? .on : .off
        rows[0].slider.doubleValue = c.config.residualAlpha
        rows[1].slider.doubleValue = c.config.introVolume
        rows.forEach { $0.refreshLabel() }
    }
    @objc func picked() { refresh() }
    @objc func pickedAnimation() {
        if let key = animPicker.selectedItem?.representedObject as? String { current?.chooseAnimation(key, loop: false) }
    }
    @objc func pickedLoopAnimation() {
        if let key = loopAnimPicker.selectedItem?.representedObject as? String { current?.chooseAnimation(key, loop: true) }
    }
    @objc func toggled() {
        current?.update { $0.playIntro = intro.state == .on; $0.loopBackground = loop.state == .on
                          if still.isEnabled { $0.staticBackground = still.state == .on } }
        current?.refreshMenu()
    }
    @objc func previewIntro() { current?.previewIntro() }
    @objc func previewLoop() { current?.previewLoop() }
    @objc func stopShow() { current?.stopShow() }
}

// MARK: - 一个应用的控制器：它自己的设置、正在放的那一场、二级菜单

/// 只记录目标应用本次运行中应该保留的背景。常驻程序重启后也不能把手动关掉的背景重新打开。
struct LoopSession {
    private let defaults = UserDefaults.standard
    let key: String

    // 直接启动可执行文件时 AppKit 可能没有 launchDate。进程启动时间还能防止 PID 复用。
    private func started(_ app: NSRunningApplication) -> Date? {
        var info = proc_bsdinfo()
        let size = Int32(MemoryLayout<proc_bsdinfo>.size)
        guard proc_pidinfo(app.processIdentifier, PROC_PIDTBSDINFO, 0, &info, size) == size else {
            return app.launchDate
        }
        return Date(timeIntervalSince1970: Double(info.pbi_start_tvsec) + Double(info.pbi_start_tvusec) / 1_000_000)
    }

    func clear() { defaults.removeObject(forKey: key) }
    func remember(_ app: NSRunningApplication, paused: Bool = false) {
        guard let date = started(app) else { clear(); return }
        defaults.set(["pid": Int(app.processIdentifier), "launch": date, "paused": paused], forKey: key)
    }
    func pauseState(for app: NSRunningApplication) -> Bool? {
        guard !app.isTerminated, let date = started(app),
              let saved = defaults.dictionary(forKey: key),
              saved["pid"] as? Int == Int(app.processIdentifier),
              saved["launch"] as? Date == date else { return nil }
        return saved["paused"] as? Bool
    }
}

final class Controller: NSObject {
    let p: Profile
    weak var app: AppDelegate?
    var config: Config
    var show: Show?
    var waiting: Timer?
    let session: LoopSession
    let submenu = NSMenu()
    var introItem: NSMenuItem?
    var loopItem: NSMenuItem?
    var staticItem: NSMenuItem!
    // 有几套动画的应用（GPT）：「播放开屏动画：拔剑 ▸」，右边子菜单里是开关和素材
    // （Mac 菜单行里嵌的下拉框、分段按钮点不了，所以用系统子菜单）
    var introToggle: NSMenuItem?
    var loopToggle: NSMenuItem?
    var animItems: [NSMenuItem] = []
    var loopNowItem: NSMenuItem!   // 开着背景时是「关掉循环背景」，没开时是「开启循环背景」
    var pauseItem: NSMenuItem!
    var alphaRow: SliderRow!
    var introVolRow: SliderRow!

    init(_ p: Profile, app: AppDelegate) {
        session = LoopSession(key: "activeLoop." + p.key)
        self.p = p; self.app = app
        config = Config.load(p)
        super.init()
        buildSubmenu()
    }

    var targetRunning: Bool { !NSRunningApplication.runningApplications(withBundleIdentifier: p.bundleID).isEmpty }
    /// 这台 Mac 上装了这个应用（或者它正开着 / 正在放动画）才在菜单和设置窗口里出现
    var installed: Bool {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: p.bundleID) != nil || targetRunning || show != nil
    }
    // 选了非默认那套动画时用 intro_<key>.mp4 / loop_<key>.mp4；包里没有就退回默认那套
    func animURL(_ base: String, sword: Bool) -> URL {
        if sword, let u = Bundle.main.url(forResource: base + "_sword", withExtension: "mp4", subdirectory: p.assetKey) { return u }
        return Bundle.main.url(forResource: base, withExtension: "mp4", subdirectory: p.assetKey)!
    }
    func selected(_ loop: Bool) -> LibraryItem? { app?.library.current(p.key, loop: loop) }
    var introURL: URL {
        if let item = selected(false) { return item.url }
        if config.animation == "moon", let moon = p.moonIntro { return moon }
        return animURL("intro", sword: config.isSword)
    }
    var loopURL: URL {
        if let item = selected(true), !item.image { return item.url }
        if config.loopAnimation == "moon-loop", let moon = p.moonLoop { return moon }
        return animURL("loop", sword: config.isSwordLoop)
    }
    var playbackConfig: Config {
        var c = config
        if selected(true)?.image == true { c.staticBackground = true }
        return c
    }
    var originalTitle: String { p.assetKey == "antigravity" ? "双剑" : "原版" }
    // 旧素材库可能已经有与内置动画同名的视频。
    private func displayTitle(_ item: LibraryItem, loop: Bool) -> String {
        let duplicate = item.title == originalTitle || ((loop ? p.moonLoop : p.moonIntro) != nil && item.title == "月下舞剑")
        return duplicate ? item.title + "（导入）" : item.title
    }
    func options(loop: Bool) -> [(key: String, title: String)] {
        var list = p.animations
        if list.isEmpty { list.append(("tarot", originalTitle)) }
        if (loop ? p.moonLoop : p.moonIntro) != nil {
            list.append((loop ? "moon-loop" : "moon", "月下舞剑"))
        }
        for item in app?.library.choices(loop: loop) ?? [] {
            let title = displayTitle(item, loop: loop)
            list.append((item.id.uuidString, title))
        }
        return list
    }
    func activeKey(loop: Bool) -> String {
        selected(loop)?.id.uuidString ?? (loop ? config.loopAnimation : config.animation)
    }
    func syncBackground() {
        guard let show else { return }
        let item = selected(true)
        if playbackConfig.staticBackground, config.loopBackground,
           let target = NSRunningApplication(processIdentifier: show.pid) {
            session.remember(target)
        }
        show.changeBackground(video: loopURL, image: item?.image == true ? item?.url : nil,
                              key: activeKey(loop: true), config: playbackConfig, repeats: loopRepeats)
    }
    func log(_ msg: String) { globalLog("[\(p.menuTitle)] \(msg)") }

    /// 二级菜单：就是原来单独版的那一整套
    func buildSubmenu() {
        let m = submenu
        m.removeAllItems()
        animItems.removeAll()
        introToggle = nil; loopToggle = nil
        m.autoenablesItems = false   // 「暂停」在没开背景时要变灰，由 refreshMenu 自己定
        let h1 = NSMenuItem(title: "打开 \(p.appName) 时", action: nil, keyEquivalent: ""); h1.isEnabled = false
        m.addItem(h1)
        if options(loop: false).count > 1 {
            (introItem, introToggle) = choiceItem("播放开屏动画", #selector(toggleIntro), part: "intro")
        } else { introItem = item("播放开屏动画", #selector(toggleIntro)) }
        if options(loop: true).count > 1 {
            (loopItem, loopToggle) = choiceItem("保留循环背景", #selector(toggleLoop), part: "loop")
        } else { loopItem = item("保留循环背景", #selector(toggleLoop)) }
        staticItem = item("背景停在开屏最后一帧", #selector(toggleStatic))
        m.addItem(.separator())
        alphaRow = SliderRow(title: "背景不透明度", value: config.residualAlpha, max: 0.8)
        alphaRow.onChange = { [weak self] v in self?.update { $0.residualAlpha = v } }
        addView(alphaRow)
        introVolRow = SliderRow(title: "开屏音量", value: config.introVolume, max: 1)
        introVolRow.onChange = { [weak self] v in self?.update { $0.introVolume = v } }
        addView(introVolRow)
        m.addItem(.separator())
        let h2 = NSMenuItem(title: "现在，在 \(p.appName) 窗口上", action: nil, keyEquivalent: ""); h2.isEnabled = false
        m.addItem(h2)
        item("播放一次开屏动画", #selector(previewIntro))
        loopNowItem = item("开启循环背景", #selector(toggleLoopNow))
        pauseItem = item("暂停循环背景", #selector(togglePause))
        m.addItem(.separator())
        item("在设置窗口里调…", #selector(openSettingsHere))
    }
    @discardableResult
    func item(_ title: String, _ sel: Selector) -> NSMenuItem {
        let i = NSMenuItem(title: title, action: sel, keyEquivalent: ""); i.target = self; submenu.addItem(i); return i
    }
    /// 带右侧子菜单的一项：子菜单第一项是开关，下面是可选的动画素材
    func choiceItem(_ title: String, _ toggle: Selector, part: String) -> (NSMenuItem, NSMenuItem) {
        let parent = NSMenuItem(title: title, action: nil, keyEquivalent: "")
        let sub = NSMenu()
        let t = NSMenuItem(title: title, action: toggle, keyEquivalent: ""); t.target = self; sub.addItem(t)
        sub.addItem(.separator())
        for a in options(loop: part == "loop") {
            let i = NSMenuItem(title: a.title, action: #selector(pickAnimation(_:)), keyEquivalent: "")
            i.target = self; i.representedObject = part + ":" + a.key; sub.addItem(i); animItems.append(i)
        }
        parent.submenu = sub; submenu.addItem(parent)
        return (parent, t)
    }
    @objc func pickAnimation(_ sender: NSMenuItem) {
        guard let r = sender.representedObject as? String, let c = r.firstIndex(of: ":") else { return }
        chooseAnimation(String(r[r.index(after: c)...]), loop: r.hasPrefix("loop:"))
    }
    func addView(_ v: NSView) { let i = NSMenuItem(); i.view = v; submenu.addItem(i) }

    func refreshMenu() {
        app?.settings?.refresh()
        introItem?.state = config.playIntro ? .on : .off
        loopItem?.state = config.loopBackground ? .on : .off
        introToggle?.state = config.playIntro ? .on : .off
        loopToggle?.state = config.loopBackground ? .on : .off
        func short(_ loop: Bool) -> String {
            if let item = selected(loop) {
                let title = displayTitle(item, loop: loop)
                return String(title.prefix(18)) + (title.count > 18 ? "…" : "")
            }
            if loop && config.loopAnimation == "moon-loop" && p.moonLoop != nil { return "月下舞剑" }
            if !loop && config.animation == "moon" && p.moonIntro != nil { return "月下舞剑" }
            guard let a = p.animations.first(where: { $0.key == activeKey(loop: loop) }) else { return originalTitle }
            return String(a.title.dropFirst(2))
        }
        if introToggle != nil { introItem?.title = "播放开屏动画：" + short(false) }
        if loopToggle != nil { loopItem?.title = "保留循环背景：" + short(true) }
        let opening = "intro:" + activeKey(loop: false), background = "loop:" + activeKey(loop: true)
        for i in animItems {
            let r = i.representedObject as? String
            i.state = r == opening || r == background ? .on : .off
        }
        staticItem.isEnabled = selected(true)?.image != true
        staticItem.title = staticItem.isEnabled ? "背景停在开屏最后一帧" : "使用已选的静态图片"
        staticItem.state = playbackConfig.staticBackground ? .on : .off
        let s = show.flatMap { $0.phase == .intro || $0.phase == .revealed ? $0 : nil }
        loopNowItem.title = s == nil ? "开启循环背景" : (s!.phase == .intro ? "关掉开屏动画" : "关掉循环背景")
        loopNowItem.isEnabled = s != nil || targetRunning
        pauseItem.title = s?.paused == true ? "继续播放循环背景" : "暂停循环背景"
        pauseItem.isEnabled = s?.phase == .revealed && s?.isStatic != true && s?.waitingToStart != true   // 静态背景或等待启动时不用暂停
        alphaRow.slider.doubleValue = config.residualAlpha; alphaRow.refreshLabel()
        introVolRow.slider.doubleValue = config.introVolume; introVolRow.refreshLabel()
    }

    func update(_ change: (inout Config) -> Void) {
        let oldLoop = config.loopBackground, oldStatic = config.staticBackground
        change(&config); config.save(p.key); show?.apply(playbackConfig)
        guard oldLoop != config.loopBackground || oldStatic != config.staticBackground else { return }
        if !config.loopBackground { session.clear() }
        else if let s = show, s.phase == .intro || s.phase == .revealed,
                let app = NSRunningApplication(processIdentifier: s.pid) {
            session.remember(app, paused: s.paused && !playbackConfig.staticBackground)
        }
    }

    /// 换动画：开屏的：正在放的那一场照旧放完，下次开场才换；循环的：正在放的循环背景马上叠化换成新样式（0.5 秒）
    func chooseAnimation(_ key: String, loop: Bool) {
        guard let app, options(loop: loop).contains(where: { $0.key == key }) else { refreshMenu(); return }
        let id = UUID(uuidString: key)
        var next = config
        if id == nil {
            if loop { next.loopAnimation = key } else { next.animation = key }
        }
        if loop && (selected(true)?.image == true || id != nil) { next.staticBackground = false }
        do {
            try next.write(p.key)
            do { try app.library.select(id, for: p.key, loop: loop) }
            catch { try config.write(p.key); throw error }
            config = next
            if loop { syncBackground() }
        } catch { NSAlert(error: error).runModal() }
        refreshMenu()
    }
    @objc func toggleIntro() { update { $0.playIntro.toggle() }; refreshMenu(); log("开屏动画 → \(config.playIntro)") }
    @objc func toggleStatic() { update { $0.staticBackground.toggle() }; refreshMenu(); log("静态背景 → \(config.staticBackground)") }
    @objc func toggleLoop() { update { $0.loopBackground.toggle() }; refreshMenu(); log("循环背景 → \(config.loopBackground)") }
    @objc func previewIntro() { cancelWaiting(); show?.teardown(); _ = startOnCurrentWindow(withIntro: true, exitWhenDone: false) }
    @objc func previewLoop() { cancelWaiting(); show?.teardown(); _ = startOnCurrentWindow(withIntro: false, exitWhenDone: false) }
    @objc func stopShow() { session.clear(); cancelWaiting(); show?.finish(fast: true) }
    /// 手动开始/关掉动画时，取消「等主窗口出现」：否则等到窗口后会再建一场，盖掉手动开的那场（旧的没走 teardown，定时器和监听都漏掉）
    func cancelWaiting() { waiting?.invalidate(); waiting = nil }
    @objc func toggleLoopNow() {
        if let s = show, s.phase == .intro || s.phase == .revealed { stopShow() } else { previewLoop() }
    }
    @objc func togglePause() {
        guard let s = show, s.phase == .revealed, !s.isStatic, !s.waitingToStart else { return }
        s.setPaused(!s.paused)
        if config.loopBackground, let app = NSRunningApplication(processIdentifier: s.pid) {
            session.remember(app, paused: s.paused)
        }
    }
    @objc func openSettingsHere() { app?.openSettings(); app?.settings?.select(self) }

    @discardableResult
    func startOnCurrentWindow(withIntro: Bool, exitWhenDone: Bool) -> Bool {
        guard show == nil,
              let a = NSRunningApplication.runningApplications(withBundleIdentifier: p.bundleID).first,
              let t = findTargetWindow(pid: a.processIdentifier, ignoredNumbers: app?.overlayWindowNumbers ?? [], profile: p) else { return false }
        if !exitWhenDone {
            cancelWaiting()
            if playbackConfig.loopBackground { session.remember(a) } else { session.clear() }
        }
        start(pid: a.processIdentifier, target: t, withIntro: withIntro, exitWhenDone: exitWhenDone)
        return true
    }

    func reconnect(_ activated: NSRunningApplication? = nil) {
        guard show == nil, waiting == nil, playbackConfig.loopBackground,
              let a = activated ?? NSRunningApplication.runningApplications(withBundleIdentifier: p.bundleID).first,
              a.bundleIdentifier == p.bundleID, session.pauseState(for: a) != nil else { return }
        log("准备接回本次运行的背景")
        waitForWindow(a, withIntro: false, restoring: true)
    }

    func launched(_ a: NSRunningApplication) {
        config = Config.load(p)
        log("检测到 \(p.appName) 启动 pid=\(a.processIdentifier)，开屏=\(config.playIntro) 循环背景=\(config.loopBackground)")
        cancelWaiting()
        show?.teardown()
        if playbackConfig.loopBackground { session.remember(a) } else { session.clear() }
        guard config.playIntro || playbackConfig.loopBackground else { return }
        waitForWindow(a, withIntro: config.playIntro)
    }

    private func waitForWindow(_ a: NSRunningApplication, withIntro: Bool, restoring: Bool = false) {
        let pid = a.processIdentifier, deadline = Date().addingTimeInterval(30)
        waiting?.invalidate()
        // Gemini 冷启动时主窗会放大入场。等相邻两次采样稳定再开播，避免首帧出现后立即隐退。
        var firstSeen: TimeInterval?
        var previous: TargetWindow?
        let t = Timer(timeInterval: 0.1, repeats: true) { [weak self] timer in
            guard let self else { timer.invalidate(); return }
            let paused = restoring ? self.session.pauseState(for: a) : false
            if self.show != nil || a.isTerminated || paused == nil {
                timer.invalidate(); self.waiting = nil; return
            }
            if let t = findTargetWindow(pid: pid, ignoredNumbers: self.app?.overlayWindowNumbers ?? [], profile: self.p) {
                if self.p.key == "gemini" && !restoring {
                    let now = ProcessInfo.processInfo.systemUptime
                    let elapsed = now - (firstSeen ?? now)
                    if firstSeen == nil { firstSeen = now }
                    let stable = previous?.number == t.number && previous?.cocoaFrame == t.cocoaFrame
                    previous = t
                    // 拖动或连续缩放时也不能无限推迟。
                    if elapsed < 0.5 && (elapsed < 0.15 || !stable) { return }
                }
                timer.invalidate()
                self.waiting = nil
                self.start(pid: pid, target: t, withIntro: withIntro, exitWhenDone: false, startPaused: paused == true)
            } else if Date() > deadline {
                timer.invalidate()
                self.waiting = nil
                self.log("等不到 \(self.p.appName) 主窗口，放弃这次")
            }
        }
        RunLoop.main.add(t, forMode: .common)   // 弹窗开着时也要继续等窗口
        waiting = t
    }

    func terminated(_ a: NSRunningApplication) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in
            guard let self, !self.targetRunning, a.isTerminated else { return }
            self.session.clear()
            self.waiting?.invalidate()
            self.waiting = nil
            self.show?.teardown()
            self.app?.syncIcon()
        }
    }

    var loopRepeats: Int {
        let args = CommandLine.arguments
        let testRepeats = args.firstIndex(of: "--repeats").flatMap { i in i + 1 < args.count ? Int(args[i + 1]) : nil }
        return min(1000, max(1, testRepeats ?? 1000))
    }

    func start(pid: pid_t, target: TargetWindow, withIntro: Bool, exitWhenDone: Bool, startPaused: Bool = false) {
        let t0 = Date()
        let args = CommandLine.arguments
        var opening = introURL, background = loopURL
        // 月下舞剑自带字幕和透明揭幕，沿用透明导入片的播放路径。
        var importedIntro = selected(false) != nil || opening == p.moonIntro
        // 透明开屏单独用 introLayer 盖在 backgroundLayer 上面，这里只拼纯循环时间线，
        // 扫光揭幕时左侧透明区域就能立刻透出底下同步播着的循环背景。
        let alpha = withIntro && hasAlphaChannel(opening)
        var result: Timeline?
        if alpha {
            result = buildTimeline(intro: nil, loop: background, repeats: loopRepeats, muteLoop: true)
            if result == nil && !playbackConfig.loopBackground {
                let asset = AVURLAsset(url: opening)
                result = Timeline(asset: asset, loopStart: asset.duration)
            }
        } else {
            result = buildTimeline(intro: withIntro ? opening : nil, loop: background, repeats: loopRepeats,
                                   muteLoop: selected(true) != nil)
        }
        if result == nil && (importedIntro || selected(true) != nil) {
            if alpha && selected(true) != nil {
                log("自定义背景视频无法读取，本次改用内置循环背景")
                background = animURL("loop", sword: config.isSwordLoop)
                result = buildTimeline(intro: nil, loop: background, repeats: loopRepeats, muteLoop: true)
            }
            if result == nil {
                log("自定义视频无法组合，本次使用内置视频")
                opening = animURL("intro", sword: config.isSword)
                background = animURL("loop", sword: config.isSwordLoop)
                importedIntro = false
                result = buildTimeline(intro: withIntro ? opening : nil, loop: background, repeats: loopRepeats)
            }
        }
        guard let timeline = result else {
            log("无法读取视频，取消本次播放")
            if exitWhenDone { DispatchQueue.main.async { exit(1) } }
            return
        }
        let fresh = findTargetWindow(pid: pid, ignoredNumbers: app?.overlayWindowNumbers ?? [], preferred: target.number, allowSwitch: false, exactTarget: true, profile: p)
        if fresh == nil && !windowExists(pid: pid, number: target.number) {
            log("构建时间线期间目标窗口 \(target.number) 已消失，取消这次开屏")
            if exitWhenDone { DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { exit(0) } }
            return
        }
        let initialTarget = fresh ?? target
        let s = Show(pid: pid, target: initialTarget, initiallyOnScreen: fresh != nil, config: playbackConfig, withIntro: withIntro, timeline: timeline,
                     introURL: opening, customIntro: importedIntro, stillURL: selected(true)?.image == true ? selected(true)?.url : nil,
                     cornerRadius: p.cornerRadius, profile: p, startPaused: startPaused) { [weak self] finished in
            if self?.show === finished {
                self?.show = nil
            }
            self?.app?.collectMedia()
            if self?.app?.statusItem != nil { self?.refreshMenu(); self?.app?.syncIcon() }
            if exitWhenDone { DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { exit(0) } }
        }
        s.playingLoopURL = background; s.mediaUsed.insert(background); s.loopRepeats = loopRepeats
        show = s
        if let i = args.firstIndex(of: "--test-skip"), i + 1 < args.count, let sec = Double(args[i + 1]) {
            DispatchQueue.main.asyncAfter(deadline: .now() + sec) { [weak s] in s?.skipIntro() }   // 测试用：N 秒后模拟点「跳过」
        }
        log("从点击到浮层出现 \(Int(Date().timeIntervalSince(t0) * 1000))ms")
    }
}

// MARK: - 检查更新（看 GitHub Releases 上四合一版的最新版本）

enum UpdateError: LocalizedError {
    case http(Int)
    case noRelease
    case noDigest(String)
    case untrustedURL(String)
    case badPackage(String)
    case notInstalled
    case tool(String, Int32, String)
    var errorDescription: String? {
        switch self {
        case .http(let code): return "GitHub 返回 HTTP \(code)"
        case .noRelease: return "仓库里找不到带 Mac 安装包的四合一版正式发布"
        case .noDigest(let tag): return "\(tag) 的 \(Updater.assetName) 没有 sha256，没法核对"
        case .untrustedURL(let url): return "下载地址不是 GitHub：\(url)"
        case .badPackage(let why): return "下载的安装包有问题：\(why)"
        case .notInstalled: return "现在运行的不是装好的 .app，没法替换"
        case .tool(let tool, let code, let err): return "\(tool) 失败（\(code)）：\(err)"
        }
    }
}

struct Release {
    let tag: String
    let version: [Int]
    let assetURL: URL
    let assetSize: Int
    let sha256: String
    /// 从这个版本往前、同一产品各个正式发布的 Mac 更新说明（新的在前）；弹确认框时只列比现在版本新的
    var notes: [ReleaseNote] = []
    /// 给用户看的版本号：只要数字（1.4.0），不带 gpt-v / gemini-v / aio-v 这类内部 tag 前缀
    var display: String { version.map(String.init).joined(separator: ".") }
}

struct ReleaseNote {
    let version: [Int]
    let lines: [String]   // 每条一行，已经去掉 Markdown 记号
    let macRelevant: Bool  // 这一版有没有 Mac 的改动：只写了 Windows / Linux 段的是 false
    var display: String { version.map(String.init).joined(separator: ".") }
}

struct GitHubRelease: Decodable {
    let tagName: String
    let draft: Bool
    let prerelease: Bool
    let body: String?
    let assets: [GitHubAsset]
}
struct GitHubAsset: Decodable {
    let name: String
    let browserDownloadUrl: URL
    let size: Int
    let digest: String?
}

enum Updater {
    static let repo = "wynneceles/ai-boot-animations"
    static let appName = "AIBootAnimations"
    static let tagPrefix = "aio-v"   // 四合一版的 tag 是 aio-v1.0.0；单独版是 v1.3.0、gpt-v1.3.0 这类，不算
    static let assetName = appName + ".zip"
    static let launchLabel = AppDelegate.label
    static let lastCheckKey = "lastUpdateCheckAt"
    static let resumeLoopKey = "resumeLoopAfterUpdate"   // 更新重启前有背景正在显示的时间，重启后直接接回循环背景
    static let resumeProfilesKey = "resumeLoopProfilesAfterUpdate"
    static let autoCheckKey = "autoCheckUpdates"
    static let resumeLoopValidFor: TimeInterval = 60   // 只认这么久以内的标记，免得残留的标记在下次登录时冒出背景
    static let updatedToKey = "updatedToRelease"
    static let notifiedKey = "notifiedUpdateVersion"   // 已经发过通知的新版本，同一个版本只主动提醒一次
    static let checkInterval: TimeInterval = 24 * 3600
    static let pollInterval: TimeInterval = 3600
    static let pageSize = 100
    static let maxPages = 10
    static let workDirPrefix = "." + appName + "-update-"

    static var installedApp: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications/\(appName).app")
    }
    static var launchAgent: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/LaunchAgents/\(launchLabel).plist")
    }
    /// 只有 install.sh 装好的那一份（~/Applications 里、有登录项）才更新：别处的副本替换了也用不上，launchd 也重启不了它
    static var isInstalledCopy: Bool {
        Bundle.main.bundleURL.standardizedFileURL.path == installedApp.standardizedFileURL.path
            && FileManager.default.fileExists(atPath: launchAgent.path)
    }

    /// 上次更新到一半被结束（注销、关机、强制退出）时留下的解压目录
    static func removeLeftoverWorkDirs() {
        let fm = FileManager.default
        let dir = installedApp.deletingLastPathComponent()
        guard let names = try? fm.contentsOfDirectory(atPath: dir.path) else { return }
        for name in names where name.hasPrefix(workDirPrefix) {
            do {
                try fm.removeItem(at: dir.appendingPathComponent(name))
                log("清掉上次没装完的更新目录 \(name)")
            } catch {
                log("清不掉上次没装完的更新目录 \(name)：\(error.localizedDescription)")
            }
        }
    }

    /// 读磁盘上的 Info.plist，不用 Bundle.main 启动时缓存的那份：更新后万一没能重启，这里也已经是新版本，不会再提示同一个版本
    static var installedVersionString: String? {
        NSDictionary(contentsOf: Bundle.main.bundleURL.appendingPathComponent("Contents/Info.plist"))?["CFBundleShortVersionString"] as? String
    }

    /// "1.3.0" → [1, 3, 0]；每段只能是数字、不带正负号和前导零，不是三段就是 nil
    static func parseVersion(_ s: String) -> [Int]? {
        let parts = s.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 3,
              parts.allSatisfy({ p in !p.isEmpty && p.allSatisfy { ("0"..."9").contains($0) } && (p == "0" || p.first != "0") })
        else { return nil }
        let numbers = parts.compactMap { Int($0) }
        return numbers.count == 3 ? numbers : nil
    }
    static func releaseVersion(tag: String) -> [Int]? {
        guard tag.hasPrefix(tagPrefix) else { return nil }
        return parseVersion(String(tag.dropFirst(tagPrefix.count)))
    }
    static func isNewer(_ a: [Int], than b: [Int]) -> Bool { b.lexicographicallyPrecedes(a) }

    static func isTrustedDownloadURL(_ url: URL) -> Bool {
        guard url.scheme?.lowercased() == "https", let host = url.host?.lowercased() else { return false }
        return host == "github.com" || host.hasSuffix(".githubusercontent.com")
    }

    /// GitHub 的 digest 是 "sha256:<64 位十六进制>"
    static func sha256Hex(fromDigest digest: String?) -> String? {
        guard let digest, digest.hasPrefix("sha256:") else { return nil }
        let hex = digest.dropFirst("sha256:".count).lowercased()
        guard hex.count == 64, hex.allSatisfy({ "0123456789abcdef".contains($0) }) else { return nil }
        return hex
    }

    static func sha256Hex(of file: URL) throws -> String {
        let h = try FileHandle(forReadingFrom: file)
        defer { try? h.close() }
        var hasher = SHA256()
        while let chunk = try h.read(upToCount: 1 << 20), !chunk.isEmpty { hasher.update(data: chunk) }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    /// 只在带本版 Mac 安装包的正式发布里挑版本号最大的：不看草稿、预发布、别的产品，也不看没带 Mac 包的发布
    static func pickLatest(_ releases: [GitHubRelease]) throws -> Release {
        let candidates = releases
            .filter { !$0.draft && !$0.prerelease }
            .compactMap { r -> (GitHubRelease, GitHubAsset, [Int])? in
                guard let v = releaseVersion(tag: r.tagName), let a = r.assets.first(where: { $0.name == assetName }) else { return nil }
                return (r, a, v)
            }
        guard let (r, asset, version) = candidates.max(by: { $0.2.lexicographicallyPrecedes($1.2) }) else { throw UpdateError.noRelease }
        guard let sha = sha256Hex(fromDigest: asset.digest) else { throw UpdateError.noDigest(r.tagName) }
        guard isTrustedDownloadURL(asset.browserDownloadUrl) else { throw UpdateError.untrustedURL(asset.browserDownloadUrl.absoluteString) }
        var rel = Release(tag: r.tagName, version: version, assetURL: asset.browserDownloadUrl, assetSize: asset.size, sha256: sha)
        rel.notes = candidates
            .filter { !version.lexicographicallyPrecedes($0.2) }   // 不比要装的这一版新
            .sorted { $1.2.lexicographicallyPrecedes($0.2) }
            .map { r -> ReleaseNote in let m = macNotes(r.0.body); return ReleaseNote(version: r.2, lines: m.lines, macRelevant: m.relevant) }
        return rel
    }

    /// 从发布说明里取 Mac 相关的条目：第一个平台段（「**macOS**」「**Windows**」「**Linux**」这类粗体标题行）之前的通用条目，加上 macOS 段的条目；
    /// 只认「- 」「* 」开头的条目，代码块、安装命令、说明段落都不要；去掉 **、`、末尾的（PR #…，作者 @…）。
    /// relevant：有 Mac 改动。有 macOS 段（写成段落也算）、不分平台段、或开头有通用条目都算；只有 Windows / Linux 段的不算
    static func macNotes(_ body: String?) -> (lines: [String], relevant: Bool) {
        guard var body, !body.isEmpty else { return ([], true) }
        if body.count > 100_000 { body = String(body.prefix(100_000)) }   // 只防极端情况，正常发布说明远小于这个
        var lines: [String] = []
        var inCode = false
        for raw in body.components(separatedBy: .newlines) {
            let t = raw.trimmingCharacters(in: .whitespaces)
            if t.hasPrefix("```") { inCode.toggle(); continue }
            if !inCode { lines.append(t) }
        }
        // 平台标题：整行是「**macOS**」「**Windows：**」这类粗体，去掉空格和中英文冒号后是平台名才算；别的粗体行（如「**修复**」）不算分段
        let platforms = ["macos", "mac", "windows", "linux"]
        func header(_ t: String) -> String? {
            guard t.hasPrefix("**"), t.count > 4 else { return nil }
            var x = t.trimmingCharacters(in: CharacterSet(charactersIn: " :：*"))
            x = x.replacingOccurrences(of: " ", with: "").lowercased()
            let tail = t.replacingOccurrences(of: " ", with: "")
            guard tail.hasSuffix("**") || tail.hasSuffix("**:") || tail.hasSuffix("**：") else { return nil }
            return platforms.contains(x) ? x : nil
        }
        let headers = lines.enumerated().compactMap { i, t in header(t).map { (i, $0) } }
        // 取哪些行：第一个平台段之前的通用部分，加上 macOS 段（有的话）
        var picked = Array(lines[0..<(headers.first?.0 ?? lines.count)])
        let mac = headers.firstIndex(where: { $0.1 == "macos" || $0.1 == "mac" })
        if let mac {
            let end = mac + 1 < headers.count ? headers[mac + 1].0 : lines.count
            picked += lines[(headers[mac].0 + 1)..<end]
        }
        let items = picked.compactMap { t -> String? in
            guard t.hasPrefix("- ") || t.hasPrefix("* ") else { return nil }
            var x = String(t.dropFirst(2))
            x = x.replacingOccurrences(of: "**", with: "").replacingOccurrences(of: "`", with: "")
            x = x.replacingOccurrences(of: "[（(]PR #[0-9]+[，,] *作者 *@[^）)]+[）)]\\s*$", with: "", options: .regularExpression)
            x = x.trimmingCharacters(in: .whitespaces)
            if x.count > 300 { x = String(x.prefix(300)) + "…" }   // 网上来的内容，单条太长就截断
            return x.isEmpty ? nil : x
        }
        // 有 macOS 段（哪怕写的是一段话、不是条目）、或者根本不分平台、或者开头有通用条目，都算有 Mac 改动
        return (items, mac != nil || headers.isEmpty || !items.isEmpty)
    }

    static func latestRelease(pageSize: Int = pageSize) async throws -> Release {
        try pickLatest(try await allReleases(pageSize: pageSize, fetch: fetchReleasePage))
    }

    /// 一页一页拿，直到某页不满一页
    static func allReleases(pageSize: Int, fetch: (_ page: Int, _ pageSize: Int) async throws -> [GitHubRelease]) async throws -> [GitHubRelease] {
        var all: [GitHubRelease] = []
        for page in 1...maxPages {
            let batch = try await fetch(page, pageSize)
            all += batch
            if batch.count < pageSize { break }
        }
        return all
    }

    static func fetchReleasePage(_ page: Int, _ pageSize: Int) async throws -> [GitHubRelease] {
        var req = URLRequest(url: URL(string: "https://api.github.com/repos/\(repo)/releases?per_page=\(pageSize)&page=\(page)")!)
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        req.setValue(appName, forHTTPHeaderField: "User-Agent")
        req.cachePolicy = .reloadIgnoringLocalCacheData   // GitHub 回应带 max-age=60，不跳过缓存的话刚发布的版本要等一分钟才看得到
        req.timeoutInterval = 30
        let (data, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? -1
        guard code == 200 else { throw UpdateError.http(code) }
        let dec = JSONDecoder(); dec.keyDecodingStrategy = .convertFromSnakeCase
        return try dec.decode([GitHubRelease].self, from: data)
    }

    /// 解压前先看压缩包里的路径：不准有绝对路径或 ..
    static func checkZipEntries(_ zip: URL) throws {
        let names = try run("/usr/bin/zipinfo", ["-1", zip.path]).split(separator: "\n")
        for n in names where n.hasPrefix("/") || n.split(separator: "/").contains("..") {
            throw UpdateError.badPackage("压缩包里有越界路径 \(n)")
        }
    }

    static func isInside(_ url: URL, _ root: URL) -> Bool {
        url.resolvingSymlinksInPath().path.hasPrefix(root.resolvingSymlinksInPath().path + "/")
    }
    /// 读不到属性就报错（当成检查失败、不安装），不能当成「不是符号链接」放行
    static func isSymlink(_ url: URL) throws -> Bool {
        guard let v = try url.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink else {
            throw UpdateError.badPackage("读不了 \(url.lastPathComponent) 的属性")
        }
        return v
    }

    /// 解压出来的 .app 本身不能是符号链接、要在解压目录里；里面的符号链接也不能指到 .app 外面
    static func checkExtractedApp(_ app: URL, in work: URL) throws {
        guard try !isSymlink(app) else { throw UpdateError.badPackage("\(app.lastPathComponent) 是符号链接") }
        guard isInside(app, work) else { throw UpdateError.badPackage("\(app.lastPathComponent) 不在解压目录里") }
        var walkError: Error?
        guard let items = FileManager.default.enumerator(at: app, includingPropertiesForKeys: [.isSymbolicLinkKey], options: [],
                                                         errorHandler: { _, e in walkError = e; return false }) else {
            throw UpdateError.badPackage("读不了 \(app.lastPathComponent) 的内容")
        }
        for case let item as URL in items {
            if try isSymlink(item), !isInside(item, app) {
                throw UpdateError.badPackage("\(item.path.dropFirst(app.path.count)) 指到 .app 外面")
            }
        }
        // 中途有子目录读不了，枚举会提前停：没检查完就不装
        if let walkError { throw UpdateError.badPackage("读不了 \(app.lastPathComponent) 的内容：\(walkError.localizedDescription)") }
    }
    static func checkExecutable(_ exe: URL, in app: URL) throws {
        guard try !isSymlink(exe) else { throw UpdateError.badPackage("可执行文件是符号链接") }
        guard isInside(exe, app) else { throw UpdateError.badPackage("可执行文件不在 .app 里") }
        guard FileManager.default.isExecutableFile(atPath: exe.path) else { throw UpdateError.badPackage("缺少可执行文件") }
    }

    /// 下载、核对 sha256、解压、检查，再整个换掉正在用的 .app。正在运行的这一份不受影响，重新启动后才是新版本
    static func install(_ release: Release, onProgress: @escaping (Double) -> Void) async throws {
        guard isInstalledCopy else { throw UpdateError.notInstalled }
        guard isTrustedDownloadURL(release.assetURL) else { throw UpdateError.untrustedURL(release.assetURL.absoluteString) }
        let dest = installedApp
        let fm = FileManager.default
        // 解压到 .app 旁边：和目标在同一个磁盘上，最后一步才能原子替换
        let work = dest.deletingLastPathComponent().appendingPathComponent(workDirPrefix + UUID().uuidString)
        try fm.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: work) }
        let zip = work.appendingPathComponent(assetName)
        try await AssetDownloader(destination: zip, onProgress: onProgress).download(release.assetURL)
        await MainActor.run { onProgress(1) }
        let got = try sha256Hex(of: zip)
        guard got == release.sha256 else { throw UpdateError.badPackage("sha256 是 \(got)，和发布里的 \(release.sha256) 对不上") }
        try checkZipEntries(zip)
        try run("/usr/bin/ditto", ["-x", "-k", zip.path, work.path])
        let newApp = work.appendingPathComponent("\(appName)/\(appName).app")
        try checkExtractedApp(newApp, in: work)
        guard let bundle = Bundle(url: newApp), let info = bundle.infoDictionary,
              let v = info["CFBundleShortVersionString"] as? String else {
            throw UpdateError.badPackage("找不到 \(appName).app")
        }
        guard parseVersion(v) == release.version else { throw UpdateError.badPackage("里面的版本是 \(v)，和 \(release.tag) 对不上") }
        guard bundle.bundleIdentifier == Bundle.main.bundleIdentifier else {
            throw UpdateError.badPackage("bundle id 是 \(bundle.bundleIdentifier ?? "空的")，不是这个小程序")
        }
        guard let exe = bundle.executableURL else { throw UpdateError.badPackage("缺少可执行文件") }
        try checkExecutable(exe, in: newApp)
        try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", newApp.path])
        _ = try fm.replaceItemAt(dest, withItemAt: newApp)
    }

    /// 交给 launchd 重新启动：它会先结束现在这一份，再按登录项启动新装的版本
    static func restart() throws {
        try run("/bin/launchctl", ["kickstart", "-k", "gui/\(getuid())/\(launchLabel)"])
    }

    /// 菜单栏图标右上角加一个点：有新版本可以更新
    static func badged(_ base: NSImage) -> NSImage {
        let img = NSImage(size: base.size, flipped: false) { r in
            base.draw(in: r)
            let d = r.width * 0.38
            let dot = NSRect(x: r.maxX - d, y: r.maxY - d, width: d, height: d)
            NSGraphicsContext.current?.compositingOperation = .clear
            NSBezierPath(ovalIn: dot.insetBy(dx: -1.5, dy: -1.5)).fill()
            NSGraphicsContext.current?.compositingOperation = .sourceOver
            NSColor.black.setFill()
            NSBezierPath(ovalIn: dot).fill()
            return true
        }
        img.isTemplate = true
        return img
    }

    @discardableResult
    private static func run(_ tool: String, _ args: [String]) throws -> String {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: tool)
        p.arguments = args
        let out = Pipe(), err = Pipe()
        p.standardOutput = out
        p.standardError = err
        try p.run()
        // 两个管道同时读完再等结束：任何一个塞满时对方都会卡住
        var outData = Data()
        let reading = DispatchGroup()
        reading.enter()
        DispatchQueue.global().async { outData = out.fileHandleForReading.readDataToEndOfFile(); reading.leave() }
        let errData = err.fileHandleForReading.readDataToEndOfFile()
        reading.wait()
        p.waitUntilExit()
        guard p.terminationStatus == 0 else {
            let msg = String(data: errData, encoding: .utf8) ?? ""
            throw UpdateError.tool(tool, p.terminationStatus, msg.trimmingCharacters(in: .whitespacesAndNewlines))
        }
        return String(decoding: outData, as: UTF8.self)
    }
}

/// 下载安装包：每次跳转都要还是 GitHub 的地址，边下载边回报进度
final class AssetDownloader: NSObject, URLSessionDownloadDelegate {
    private let destination: URL
    private let onProgress: (Double) -> Void
    private var continuation: CheckedContinuation<Void, Error>?
    private var failure: Error?
    private var saved = false

    init(destination: URL, onProgress: @escaping (Double) -> Void) {
        self.destination = destination
        self.onProgress = onProgress
    }

    func download(_ url: URL) async throws {
        let session = URLSession(configuration: .ephemeral, delegate: self, delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }
        var req = URLRequest(url: url)
        req.timeoutInterval = 120
        try await withCheckedThrowingContinuation { (c: CheckedContinuation<Void, Error>) in
            continuation = c
            session.downloadTask(with: req).resume()
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        guard let url = request.url, Updater.isTrustedDownloadURL(url) else {
            failure = UpdateError.untrustedURL(request.url?.absoluteString ?? "空地址")
            completionHandler(nil)
            task.cancel()
            return
        }
        completionHandler(request)
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData bytesWritten: Int64,
                    totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
        guard totalBytesExpectedToWrite > 0 else { return }
        let fraction = Double(totalBytesWritten) / Double(totalBytesExpectedToWrite)
        DispatchQueue.main.async { [onProgress] in onProgress(fraction) }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        guard failure == nil else { return }
        let code = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? -1
        guard code == 200 else { failure = UpdateError.http(code); return }
        guard let final = downloadTask.response?.url, Updater.isTrustedDownloadURL(final) else {
            failure = UpdateError.untrustedURL(downloadTask.response?.url?.absoluteString ?? "空地址")
            return
        }
        do {
            try FileManager.default.moveItem(at: location, to: destination)
            saved = true
        } catch {
            failure = error
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if let e = failure ?? error {
            continuation?.resume(throwing: e)
        } else if !saved {
            continuation?.resume(throwing: UpdateError.badPackage("下载没有完成"))
        } else {
            continuation?.resume()
        }
        continuation = nil
    }
}

/// 系统通知：有新版本、更新完成。点「有新版本」那条会回到小程序弹出确认
final class UpdateNotifier: NSObject, UNUserNotificationCenterDelegate {
    static let availableID = "update-available"
    static let updatedID = "update-finished"
    var onOpenUpdate: (() -> Void)?

    func start() { UNUserNotificationCenter.current().delegate = self }

    /// 第一次会由系统问用户要不要允许通知；没被允许就只记日志
    /// ask = false：后台发的，只在已经有通知权限时发，不弹系统授权框（用户手动检查或确认更新时才申请权限）
    func post(id: String, ask: Bool = true, title: String, body: String, onSent: (() -> Void)? = nil) {
        let center = UNUserNotificationCenter.current()
        guard ask else {
            center.getNotificationSettings { st in
                guard st.authorizationStatus == .authorized || st.authorizationStatus == .provisional else {
                    log("还没有通知权限，后台不申请，只在菜单里标记：\(title)"); return
                }
                self.deliver(center, id: id, title: title, body: body, onSent: onSent)
            }
            return
        }
        center.requestAuthorization(options: [.alert, .sound]) { granted, error in
            if let error { log("通知权限出错：\(error.localizedDescription)"); return }
            guard granted else { log("通知没被允许，没发出：\(title)"); return }
            self.deliver(center, id: id, title: title, body: body, onSent: onSent)
        }
    }
    private func deliver(_ center: UNUserNotificationCenter, id: String, title: String, body: String, onSent: (() -> Void)?) {
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        center.add(UNNotificationRequest(identifier: id, content: content, trigger: nil)) { error in
            if let error { log("发通知失败：\(error.localizedDescription)"); return }
            onSent?()
        }
    }
    func requestPermission() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { _, error in
            if let error { log("通知权限出错：\(error.localizedDescription)") }
        }
    }
    func remove(_ id: String) { UNUserNotificationCenter.current().removeDeliveredNotifications(withIdentifiers: [id]) }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification,
                                withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void) {
        completionHandler([.banner, .list])
    }
    func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse,
                                withCompletionHandler completionHandler: @escaping () -> Void) {
        if response.notification.request.identifier == Self.availableID {
            DispatchQueue.main.async { [weak self] in self?.onOpenUpdate?() }
        }
        completionHandler()
    }
}

// MARK: - App：一个菜单栏图标（Claude 的 ✨），一级菜单选应用，二级菜单是那个应用的设置

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    let library = MediaLibrary()
    lazy var imports = ImportMenu(self)
    var activeMedia: Set<URL> { controllers.reduce(into: Set<URL>()) { $0.formUnion($1.show?.mediaUsed ?? []) } }
    func collectMedia() {
        do { try library.collect(playing: activeMedia) } catch { log("无法清理已删除的素材副本") }
    }
    func changeLibrary(_ change: () throws -> Void) throws {
        let prior = controllers.map { $0.selected(true)?.id }
        defer {
            for (c, before) in zip(controllers, prior) {
                if c.selected(true)?.id != before {
                    if c.selected(true) != nil && c.config.staticBackground {
                        c.config.staticBackground = false; c.config.save(c.p.key)
                    }
                    c.syncBackground()
                }
                c.buildSubmenu(); c.refreshMenu()
            }
        }
        try change()
    }
    var controllers: [Controller] = []
    var statusItem: NSStatusItem!
    var settings: SettingsWindow?
    var topItems: [NSMenuItem] = []
    /// 所有正在播放的动画自己的浮层窗口号（overlay、字幕窗、跳过按钮窗）
    var overlayWindowNumbers: Set<Int> { Set(controllers.compactMap(\.show).flatMap(\.ownWindowNumbers)) }
    var autoCheckItem: NSMenuItem!
    var checkUpdateItem: NSMenuItem!
    var updateTimer: Timer?
    var updating = false   // 正在检查或下载更新，不重复开始
    var availableRelease: Release?
    var downloadProgress: Double?
    var versionItem: NSMenuItem!
    var statusIcon: NSImage?
    let notifier = UpdateNotifier()
    /// 五个应用各有自己的设置文件，这个是整个小程序共用的，放在 UserDefaults
    var autoCheckUpdates: Bool {
        get { UserDefaults.standard.bool(forKey: Updater.autoCheckKey) }
        set { UserDefaults.standard.set(newValue, forKey: Updater.autoCheckKey) }
    }

    /// 菜单栏图标只在五个应用里至少有一个开着（或正在放动画）时出现
    func syncIcon() {
        let v = controllers.contains { $0.targetRunning || $0.show != nil }
        guard let si = statusItem, si.isVisible != v else { return }
        log("菜单栏图标 → \(v ? "显示" : "隐藏")")
        // macOS 在图标隐藏时会把记住的位置删掉，再显示就被排到最左边（刘海后面）。所以隐藏前先把位置抄一份，显示前再写回去。
        let d = UserDefaults.standard
        if !v, let pos = d.object(forKey: Self.posKey) { d.set(pos, forKey: Self.savedPosKey) }
        if v { d.set(d.object(forKey: Self.savedPosKey) ?? Self.defaultPos, forKey: Self.posKey) }
        si.isVisible = v
    }
    static let posKey = "NSStatusItem Preferred Position main"
    static let savedPosKey = "iconPosition"   // 我们自己存的副本，系统不会删
    static let defaultPos = 230               // 原 Claude 版的位置（装四合一时原版会被卸掉，不抢位置）
    static let label = "io.github.celestewynne0506-pixel.ai-boot-animations"

    func controller(for bundleID: String?) -> Controller? { controllers.first { $0.p.bundleID == bundleID } }

    func applicationDidFinishLaunching(_ n: Notification) {
        UserDefaults.standard.register(defaults: [Updater.autoCheckKey: true])
        controllers = Profile.all.map { Controller($0, app: self) }
        let args = CommandLine.arguments
        // 测试用：--preview / --loop-only 配 --profile claude|gpt|antigravity|gemini|deepseek，对着已经开着的窗口放一场就退出
        if args.contains("--preview") || args.contains("--loop-only") {
            let key = args.firstIndex(of: "--profile").flatMap { i in i + 1 < args.count ? args[i + 1] : nil } ?? "claude"
            guard let c = controllers.first(where: { $0.p.key == key }),
                  c.startOnCurrentWindow(withIntro: !args.contains("--loop-only"), exitWhenDone: true) else {
                log("预览：没找到正在运行的 \(key) 窗口"); exit(1)
            }
            return
        }
        // 只留一个常驻：用文件锁判断，抢不到锁说明已经有一个在跑，通知它弹设置窗口后退出
        try? FileManager.default.createDirectory(at: Config.dir, withIntermediateDirectories: true)
        let lockFD = open(Config.dir.appendingPathComponent(".lock").path, O_CREAT | O_RDWR, 0o644)
        if lockFD < 0 || flock(lockFD, LOCK_EX | LOCK_NB) != 0 {
            log("已经有一个在运行，通知它弹出设置窗口后退出")
            DistributedNotificationCenter.default().postNotificationName(showSettingsNote, object: nil, userInfo: nil, deliverImmediately: true)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { exit(0) }
            return
        }
        DistributedNotificationCenter.default().addObserver(forName: showSettingsNote, object: nil, queue: .main) { [weak self] _ in
            self?.openSettings()
        }
        setupMenu()
        let ws = NSWorkspace.shared.notificationCenter
        ws.addObserver(self, selector: #selector(appLaunched(_:)), name: NSWorkspace.didLaunchApplicationNotification, object: nil)
        ws.addObserver(self, selector: #selector(appTerminated(_:)), name: NSWorkspace.didTerminateApplicationNotification, object: nil)
        for name in [NSWorkspace.didActivateApplicationNotification, NSWorkspace.didWakeNotification,
                     NSWorkspace.screensDidWakeNotification, NSWorkspace.activeSpaceDidChangeNotification] {
            ws.addObserver(self, selector: #selector(reconnect(_:)), name: name, object: nil)
        }
        syncIcon()
        log("常驻启动，版本 \(Updater.installedVersionString ?? "未知")，自动检查更新=\(autoCheckUpdates)：" + controllers.map { "\($0.p.menuTitle) 开屏=\($0.config.playIntro) 背景=\($0.config.loopBackground) 静态=\($0.config.staticBackground)" }.joined(separator: "；"))
        startUpdateTimer()
        resumeLoopsAfterUpdate()
        controllers.forEach { $0.reconnect() }
        if args.contains("--settings") { openSettings() }
        if args.contains("--show-menu") {   // 测试/截图用：自动弹出菜单
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [weak self] in self?.statusItem.button?.performClick(nil) }
        }
    }

    func setupMenu() {
        // 带刘海的 MacBook 上，新图标默认会被排到刘海后面看不见：第一次启动时把位置固定到电池图标左边
        let d = UserDefaults.standard
        if CommandLine.arguments.contains("--reset-icon") { d.removeObject(forKey: Self.savedPosKey) }
        if d.object(forKey: Self.savedPosKey) == nil { d.set(d.object(forKey: Self.posKey) ?? Self.defaultPos, forKey: Self.savedPosKey) }
        d.set(d.object(forKey: Self.savedPosKey)!, forKey: Self.posKey)
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        statusItem.autosaveName = "main"
        statusItem.behavior = []   // 不允许被拖出菜单栏删掉
        statusItem.isVisible = false
        statusItem.button?.image = NSImage(systemSymbolName: "sparkles", accessibilityDescription: "AI 开机动画")   // 沿用 Claude 版的 ✨
        statusItem.menu = makeMenu()
    }

    func makeMenu() -> NSMenu {
        let m = NSMenu(); m.delegate = self
        m.autoenablesItems = false
        // 一级菜单：先选要调哪个应用的动画
        for c in controllers {
            let i = NSMenuItem(title: c.p.menuTitle, action: nil, keyEquivalent: "")
            i.submenu = c.submenu
            m.addItem(i); topItems.append(i)
        }
        m.addItem(.separator())
        func add(_ t: String, _ s: Selector) { let i = NSMenuItem(title: t, action: s, keyEquivalent: ""); i.target = self; m.addItem(i) }
        versionItem = NSMenuItem(title: "", action: nil, keyEquivalent: ""); versionItem.isEnabled = false
        m.addItem(versionItem)
        autoCheckItem = NSMenuItem(title: "自动检查更新", action: #selector(toggleAutoCheck), keyEquivalent: "")
        autoCheckItem.target = self; m.addItem(autoCheckItem)
        checkUpdateItem = NSMenuItem(title: "检查更新…", action: #selector(checkForUpdateNow), keyEquivalent: "")
        checkUpdateItem.target = self; m.addItem(checkUpdateItem)
        m.addItem(.separator())
        m.addItem(imports.root)
        m.addItem(imports.removal)
        add("设置窗口…", #selector(openSettings))
        add("打开设置文件夹…", #selector(openConfig))
        add("卸载 AI 开机动画…", #selector(uninstall))
        return m
    }

    func menuWillOpen(_ menu: NSMenu) {
        imports.refresh()
        for (c, i) in zip(controllers, topItems) {
            c.config = Config.load(c.p); c.refreshMenu()
            i.isHidden = !c.installed   // 装了几个应用就显示几个入口
            // 应用开着的后面标个点，一眼看出现在能调哪个
            i.title = c.p.menuTitle + (c.targetRunning ? "  ●" : "")
        }
        refreshUpdateItems()
    }


    @objc func openConfig() { NSWorkspace.shared.open(Config.dir) }

    @objc func toggleAutoCheck() {
        autoCheckUpdates.toggle(); refreshUpdateItems(); log("自动检查更新提示 → \(autoCheckUpdates)")
        autoCheckForUpdate()
    }
    @objc func checkForUpdateNow() {
        notifier.requestPermission()   // 用户自己点的，这时才问通知权限
        if availableRelease != nil { openAvailableUpdate() } else { checkForUpdate(manual: true) }
    }

    func refreshUpdateItems() {
        autoCheckItem.state = autoCheckUpdates ? .on : .off
        checkUpdateItem.title = updateMenuTitle
        checkUpdateItem.isEnabled = !updating
        versionItem.title = "版本 \(Updater.installedVersionString ?? "未知")"
        if statusIcon == nil { statusIcon = statusItem.button?.image }
        if let base = statusIcon {
            let showDot = autoCheckUpdates && availableRelease != nil
            statusItem.button?.image = showDot ? Updater.badged(base) : base
        }
    }
    var updateMenuTitle: String {
        if let p = downloadProgress { return p < 1 ? "正在下载更新… \(Int(p * 100))%" : "正在安装更新…" }
        if updating { return "正在检查更新…" }
        if let r = availableRelease { return "更新到 \(r.display)…" }
        return "检查更新…"
    }

    /// 每小时看一次：开着自动检查、而且离上次检查满 24 小时才真的去查。启动 10 秒后先看一次
    func startUpdateTimer() {
        notifier.onOpenUpdate = { [weak self] in self?.openAvailableUpdate() }
        notifier.start()
        announceUpdatedVersion()
        if Updater.isInstalledCopy { Updater.removeLeftoverWorkDirs() }
        let t = Timer(timeInterval: Updater.pollInterval, repeats: true) { [weak self] _ in self?.autoCheckForUpdate() }
        RunLoop.main.add(t, forMode: .common)
        updateTimer = t
        // 开机后第一次检查错开 10–60 秒：同时装了几个版本时别一起去查、一起发通知
        DispatchQueue.main.asyncAfter(deadline: .now() + 10 + Double.random(in: 0...50)) { [weak self] in self?.autoCheckForUpdate() }
    }

    /// 更新后第一次启动：发通知说已经换成新版本
    func announceUpdatedVersion() {
        let d = UserDefaults.standard
        guard let tag = d.string(forKey: Updater.updatedToKey) else { return }
        d.removeObject(forKey: Updater.updatedToKey)
        guard let v = Updater.installedVersionString, Updater.parseVersion(v) == Updater.releaseVersion(tag: tag) else {
            log("更新标记是 \(tag)，但现在的版本是 \(Updater.installedVersionString ?? "未知")，不提示")
            return
        }
        log("已更新到 \(v)")
        notifier.post(id: UpdateNotifier.updatedID, ask: false, title: "AI 开机动画已更新到 \(v)", body: "新版本已经在运行了。")
    }

    func autoCheckForUpdate() {
        guard autoCheckUpdates else { return }
        if let last = UserDefaults.standard.object(forKey: Updater.lastCheckKey) as? Date,
           Date().timeIntervalSince(last) < Updater.checkInterval { return }
        checkForUpdate(manual: false)
    }

    /// 手动检查：结果（包括失败）都弹窗告诉用户。自动检查：不弹窗，查到新版本只标记菜单栏图标、发通知；失败只记日志、不算查过，下个小时再试
    func checkForUpdate(manual: Bool) {
        guard !updating else { return }
        guard Updater.isInstalledCopy else {
            log("检查更新：现在运行的不是 ~/Applications 里装好的那一份，跳过")
            if manual { showAlert("没法在这里更新", "现在运行的不是用安装命令装好的那一份（\(Bundle.main.bundleURL.path)）。请用 README 里的一行安装命令安装或更新。") }
            return
        }
        guard let current = Updater.installedVersionString, let currentVersion = Updater.parseVersion(current) else {
            log("检查更新：读不到自己的版本号")
            if manual { showAlert("没法检查更新", "读不到这个小程序自己的版本号。") }
            return
        }
        updating = true; refreshUpdateItems()
        Task { @MainActor in
            defer { self.updating = false; self.downloadProgress = nil; self.refreshUpdateItems() }
            let release: Release
            do {
                release = try await Updater.latestRelease()
            } catch {
                log("检查更新失败：\(error.localizedDescription)")
                if manual { self.showAlert("检查更新失败", "这次没能查到新版本的信息，可能是网络不好或 GitHub 暂时访问不了，过一会儿再试试。") }
                return
            }
            UserDefaults.standard.set(Date(), forKey: Updater.lastCheckKey)
            guard Updater.isNewer(release.version, than: currentVersion) else {
                self.availableRelease = nil
                log("检查更新：已经是最新版本 \(current)（最新发布 \(release.tag)）")
                if manual { self.showAlert("已经是最新版本", "当前版本 \(current)。") }
                return
            }
            // 和 Windows 版共用发布：比当前新的这几版要是都只改了 Windows / Linux，Mac 就不用下载
            guard release.notes.contains(where: { $0.macRelevant && Updater.isNewer($0.version, than: currentVersion) }) else {
                self.availableRelease = nil
                self.notifier.remove(UpdateNotifier.availableID)
                log("检查更新：最新发布 \(release.tag) 比 \(current) 新，但这期间只有别的平台的改动，Mac 不用更新")
                if manual { self.showAlert("已经是最新版本", "当前版本 \(current)。新发布的 \(release.display) 只更新了 Windows / Linux 版，Mac 版不用更新。") }
                return
            }
            log("检查更新：有新版本 \(release.tag)，现在是 \(current)")
            if manual {
                await self.installIfConfirmed(release, current: current, offerNoMorePrompts: false)
            } else {
                self.availableRelease = release
                guard UserDefaults.standard.string(forKey: Updater.notifiedKey) != release.display else { return }
                self.notifier.post(id: UpdateNotifier.availableID, ask: false, title: "AI 开机动画有新版本 \(release.display)",
                                   body: "点这里更新。") {
                                       // 系统真的收下这条通知才记账：没权限、发送失败的，下次还会再提醒
                                       UserDefaults.standard.set(release.display, forKey: Updater.notifiedKey)
                                   }
            }
        }
    }

    /// 从通知或菜单点进来：用户这时正看着，才弹确认框
    func openAvailableUpdate() {
        guard !updating else { return }
        guard let release = availableRelease else { checkForUpdate(manual: true); return }
        guard let current = Updater.installedVersionString else {
            log("检查更新：读不到自己的版本号")
            showAlert("没法更新", "读不到这个小程序自己的版本号。")
            return
        }
        updating = true; refreshUpdateItems()
        Task { @MainActor in
            defer { self.updating = false; self.downloadProgress = nil; self.refreshUpdateItems() }
            await self.installIfConfirmed(release, current: current, offerNoMorePrompts: true)
        }
    }

    @MainActor func installIfConfirmed(_ release: Release, current: String, offerNoMorePrompts: Bool) async {
        notifier.remove(UpdateNotifier.availableID)
        guard askToUpdate(release, current: current, offerNoMorePrompts: offerNoMorePrompts) else {
            availableRelease = release   // 以后再说：保留菜单里的「更新到 …」，想更新时直接点
            return
        }
        notifier.requestPermission()
        downloadProgress = 0; refreshUpdateItems()
        do {
            try await Updater.install(release) { [weak self] p in
                // 下载完已经切到「正在安装更新…」后，晚到的进度回调不再改回百分比
                guard let self, self.downloadProgress != 1, Int(p * 100) != Int((self.downloadProgress ?? 0) * 100) else { return }
                self.downloadProgress = p; self.refreshUpdateItems()
            }
        } catch {
            log("更新失败：\(error.localizedDescription)")
            showAlert("更新失败", "没能下载或装好新版本，当前版本没有被改动，过一会儿再试试。")
            return
        }
        availableRelease = nil
        restartAfterUpdate(release)
    }

    /// 确认框里的更新说明：比现在版本新、不比要装的版本新的各个发布，新的在前；没写 Mac 说明的版本跳过，全都没写就不显示。
    /// 只跨一个版本时不再重复写版本号（标题里已经有了）。说明区有底色和边框，太长时在框里滚动
    static func notesView(_ release: Release, after current: [Int]?) -> NSView? {
        let notes = release.notes
            .filter { n in current.map { $0.lexicographicallyPrecedes(n.version) } ?? (n.version == release.version) }
            .filter { !$0.lines.isEmpty }
        guard !notes.isEmpty else { return nil }
        let text = NSMutableAttributedString()
        let body = NSFont.systemFont(ofSize: NSFont.systemFontSize)
        let bold = NSFont.boldSystemFont(ofSize: NSFont.systemFontSize)
        let para = NSMutableParagraphStyle(); para.headIndent = 10; para.paragraphSpacing = 3
        func add(_ s: String, _ f: NSFont, _ c: NSColor = .labelColor, _ p: NSParagraphStyle? = nil) {
            var attrs: [NSAttributedString.Key: Any] = [.font: f, .foregroundColor: c]
            if let p { attrs[.paragraphStyle] = p }
            text.append(NSAttributedString(string: s, attributes: attrs))
        }
        let shown = notes.prefix(20)
        for (i, n) in shown.enumerated() {
            // 只有一份、而且就是要装的这一版时才省掉版本号；只剩更早某一版的说明时照样标出是哪一版
            if !(notes.count == 1 && n.version == release.version) { add((i == 0 ? "" : "\n") + n.display + "\n", bold) }
            for l in n.lines { add("· " + l + "\n", body, .labelColor, para) }
        }
        if notes.count > shown.count { add("\n另有 \(notes.count - shown.count) 个更早的版本没有列出\n", body, .secondaryLabelColor) }
        let width: CGFloat = 380, inset: CGFloat = 0
        let tv = NSTextView(frame: NSRect(x: 0, y: 0, width: width, height: 10))
        tv.isEditable = false; tv.isSelectable = true; tv.drawsBackground = false
        tv.textContainerInset = NSSize(width: inset, height: inset)
        tv.textContainer?.widthTracksTextView = true
        tv.textStorage?.setAttributedString(text)
        tv.layoutManager?.ensureLayout(for: tv.textContainer!)
        let h = (tv.layoutManager?.usedRect(for: tv.textContainer!).height ?? 100) + inset * 2
        tv.frame.size.height = h
        let sv = NSScrollView(frame: NSRect(x: 0, y: 0, width: width, height: min(h, 220)))
        sv.hasVerticalScroller = h > 220; sv.autohidesScrollers = false
        sv.drawsBackground = false; sv.borderType = .noBorder   // 纤云不要白底和边框；内容超高时滚动条常显
        sv.documentView = tv
        return sv
    }

    func askToUpdate(_ release: Release, current: String, offerNoMorePrompts: Bool) -> Bool {
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.icon = alertIcon
        a.messageText = "AI 开机动画有新版本 \(release.display)"
        a.informativeText = "当前版本 \(current)。更新会下载约 \(ByteCountFormatter.string(fromByteCount: Int64(release.assetSize), countStyle: .file))，装好后马上重新启动这个小程序：不影响 Claude、ChatGPT 这些应用，正在显示的背景会直接回来，不会再放开屏动画。"
        a.addButton(withTitle: "更新"); a.addButton(withTitle: "以后再说")
        if let view = Self.notesView(release, after: Updater.parseVersion(current)) {
            a.accessoryView = view
            a.informativeText += "\n\n本次更新包括："
        }
        if offerNoMorePrompts {
            a.showsSuppressionButton = true
            a.suppressionButton?.title = "不再自动检查更新"
        }
        let ok = a.runModal() == .alertFirstButtonReturn
        if !ok, a.suppressionButton?.state == .on {
            autoCheckUpdates = false; refreshUpdateItems()
            log("用户勾了不再自动检查更新：关掉自动检查更新")
        }
        log(ok ? "用户选择更新到 \(release.tag)" : "用户选择以后再说")
        return ok
    }

    /// 装好后马上重启，不用问：只重启这个小程序，不影响那五个应用；有背景正在显示的话，重启后直接接回循环背景、不放开屏
    func restartAfterUpdate(_ release: Release) {
        // 循环背景正在显示才接回；开屏正在放时，照那个应用的「保留循环背景」设定决定
        let showingControllers = controllers.filter { c in c.show.map { $0.phase == .revealed || ($0.phase == .intro && c.config.loopBackground) } ?? false }
        let showing = showingControllers.map { $0.p.key }
        let d = UserDefaults.standard
        if showing.isEmpty {
            d.removeObject(forKey: Updater.resumeLoopKey); d.removeObject(forKey: Updater.resumeProfilesKey)
        } else {
            d.set(Date(), forKey: Updater.resumeLoopKey); d.set(showing, forKey: Updater.resumeProfilesKey)
        }
        d.set(release.tag, forKey: Updater.updatedToKey)
        d.synchronize()   // 马上就会被 launchd 结束，先确保写进去
        log("已更新到 \(release.tag)，马上重新启动\(showing.isEmpty ? "" : "，重启后接回 \(showingControllers.map { $0.p.menuTitle }.joined(separator: "、")) 的循环背景")")
        do {
            try Updater.restart()
        } catch {
            d.removeObject(forKey: Updater.resumeLoopKey); d.removeObject(forKey: Updater.resumeProfilesKey)
            log("重新启动失败：\(error.localizedDescription)")
            showAlert("重新启动没成功", "新版本已经装好，下次登录时会自动用上。")
        }
    }

    var alertIcon: NSImage? {
        (statusIcon ?? statusItem.button?.image)?.withSymbolConfiguration(NSImage.SymbolConfiguration(pointSize: 48, weight: .regular))
    }

    func showAlert(_ title: String, _ text: String) {
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.icon = alertIcon
        a.messageText = title; a.informativeText = text
        a.addButton(withTitle: "好")
        a.runModal()
    }

    func resumeLoopsAfterUpdate() {
        let d = UserDefaults.standard
        let at = d.object(forKey: Updater.resumeLoopKey) as? Date
        let keys = d.stringArray(forKey: Updater.resumeProfilesKey) ?? []
        d.removeObject(forKey: Updater.resumeLoopKey); d.removeObject(forKey: Updater.resumeProfilesKey)
        guard let at else { return }
        guard Date().timeIntervalSince(at) < Updater.resumeLoopValidFor else {
            log("更新后接回背景的标记已经过期（\(at)），不接回"); return
        }
        for c in controllers where keys.contains(c.p.key) {
            let resumed = c.startOnCurrentWindow(withIntro: false, exitWhenDone: false)
            c.log(resumed ? "更新后重新启动：直接接回循环背景" : "更新后重新启动：找不到 \(c.p.appName) 窗口，没有接回循环背景")
        }
        syncIcon()
    }


    func applicationWillTerminate(_ notification: Notification) {
        controllers.forEach { $0.show?.teardown() }
    }

    /// 彻底卸载：删登录项、小程序、设置、日志，然后退出。五个应用本身从来没被改过，不用还原。
    @objc func uninstall() {
        if updating { showAlert("正在检查或下载更新", "等它完成后再卸载。"); return }
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.messageText = "卸载 AI 开机动画？"
        a.informativeText = "会删除这个小程序、开机自启、设置、导入的素材副本和日志。你的原文件和五个应用不受影响。"
        a.addButton(withTitle: "卸载"); a.addButton(withTitle: "取消")
        a.buttons[0].hasDestructiveAction = true
        guard a.runModal() == .alertFirstButtonReturn else { return }
        controllers.forEach { $0.show?.teardown() }
        let fm = FileManager.default, home = fm.homeDirectoryForCurrentUser
        try? fm.removeItem(at: home.appendingPathComponent("Library/LaunchAgents/\(Self.label).plist"))
        try? fm.removeItem(at: Config.dir)
        try? fm.removeItem(at: logURL)
        try? fm.removeItem(at: home.appendingPathComponent("Library/Preferences/\(Self.label).plist"))
        let bundle = Bundle.main.bundleURL
        if bundle.pathExtension == "app" { try? fm.removeItem(at: bundle) }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/launchctl")
        p.arguments = ["bootout", "gui/\(getuid())/\(Self.label)"]
        try? p.run()
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { exit(0) }
    }
    @objc func openSettings() {
        controllers.forEach { $0.config = Config.load($0.p) }
        if settings == nil { settings = SettingsWindow(app: self) } else { settings!.reloadPicker() }
        settings!.refresh()
        settings!.window?.center()
        NSApp.activate(ignoringOtherApps: true)
        settings!.showWindow(nil)
        settings!.window?.makeKeyAndOrderFront(nil)
        controllers.forEach { $0.show?.refreshTracking() }
    }
    /// 已经在后台运行时再次打开 App（启动台 / 聚焦搜索 / 双击）→ 弹出设置窗口
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        openSettings(); return false
    }

    @objc func reconnect(_ n: Notification) {
        if n.name == NSWorkspace.didActivateApplicationNotification {
            guard let a = n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication else { return }
            controller(for: a.bundleIdentifier)?.reconnect(a)
        } else {
            controllers.forEach { $0.reconnect() }
        }
    }

    @objc func appLaunched(_ n: Notification) {
        guard let a = n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication,
              let c = controller(for: a.bundleIdentifier) else { return }
        syncIcon()
        c.launched(a)
    }
    @objc func appTerminated(_ n: Notification) {
        guard let a = n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication,
              let c = controller(for: a.bundleIdentifier) else { return }
        c.terminated(a)
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
