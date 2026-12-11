// AI Wallpaper · macOS 动态桌面与屏保。
// Copyright (C) 2026 wynneceles · GPL-3.0
import AppKit
import AVFoundation

final class WallpaperWindow: NSWindow {
    let player: AVQueuePlayer
    var looper: AVPlayerLooper?
    let playerLayer: AVPlayerLayer
    private var readyWatch: NSKeyValueObservation?
    private var readyTimeout: DispatchWorkItem?
    var closeGeneration = 0   // 第几次关闭淡出把它收进去的；淡出回调只收自己那一批

    init(screen: NSScreen, url: URL) {
        player = AVQueuePlayer()
        playerLayer = AVPlayerLayer(player: player)
        super.init(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        setFrame(screen.frame, display: true)
        level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)))
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenNone]
        ignoresMouseEvents = true
        isOpaque = true
        backgroundColor = .black
        hasShadow = false
        isReleasedWhenClosed = false

        let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        view.wantsLayer = true
        let layer = playerLayer
        layer.videoGravity = .resizeAspectFill
        layer.frame = view.bounds
        layer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        view.layer?.addSublayer(layer)
        contentView = view

        player.isMuted = true
        player.preventsDisplaySleepDuringVideoPlayback = false
        looper = AVPlayerLooper(player: player, templateItem: AVPlayerItem(url: url))
    }

    // 首帧能画出来后回调一次；视频一直没就绪也会在超时后回调，免得切换卡住。
    // timeout 为 nil：一直等首帧（底下有旧画面垫着时用，解码再慢也不淡入黑窗口）
    func whenReady(timeout: TimeInterval? = 5, _ done: @escaping () -> Void) {
        var fired = false
        let fire = { [weak self] in
            guard !fired else { return }
            fired = true
            self?.readyWatch = nil
            self?.readyTimeout?.cancel()
            self?.readyTimeout = nil
            done()
        }
        if let timeout = timeout {
            let timeoutItem = DispatchWorkItem(block: fire)
            readyTimeout = timeoutItem
            DispatchQueue.main.asyncAfter(deadline: .now() + timeout, execute: timeoutItem)
        }
        // .initial：注册时已经就绪也会马上回调，不会漏掉检查和注册之间变成就绪的那一刻
        readyWatch = playerLayer.observe(\.isReadyForDisplay, options: [.initial]) { layer, _ in
            if layer.isReadyForDisplay { DispatchQueue.main.async(execute: fire) }
        }
    }

    func shutdown() {
        readyWatch = nil
        readyTimeout?.cancel()
        readyTimeout = nil
        player.pause()
        looper?.disableLooping()
        looper = nil
        player.removeAllItems()
        orderOut(nil)
    }
}

enum Animation: String, CaseIterable {
    case claude, gpt, gptSword = "gptsword", gemini, deepseek
    var title: String { ["claude": "Claude", "gpt": "GPT 塔罗", "gptsword": "GPT 拔剑", "gemini": "Gemini", "deepseek": "DeepSeek"][rawValue]! }
    var videoURL: URL? { Bundle.main.url(forResource: rawValue, withExtension: "mp4") }
    var frameURL: URL? { Bundle.main.url(forResource: rawValue, withExtension: "png") }
}

// 普通配置只改 Desktop / Idle 的 Choices。保存整项，以便原样放回。
// 旧版本只备份了 Choices，恢复这些记录时保留其余所有字段。
typealias Plist = [String: Any]
typealias Choices = [Plist]

struct Problem: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

enum Kind: String, CaseIterable {
    case desktop = "Desktop", idle = "Idle"
    var title: String { self == .desktop ? "壁纸" : "屏保" }
    var legacyKey: String { "original" + rawValue + "Choices" }
}

enum Store {
    static let domain = "io.github.celestewynne0506-pixel.ai-wallpaper"
    // App 内 bundle id 就是 domain，系统不接受用自己的 id 当 suite 名（会返回 nil），此时用 standard
    static let prefs: UserDefaults = {
        if Bundle.main.bundleIdentifier == domain { return .standard }
        guard let suite = UserDefaults(suiteName: domain) else {
            fputs("无法打开壁纸偏好域：\(domain)\n", stderr)
            exit(1)
        }
        return suite
    }()
    static let library = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library")
    static let url = library.appendingPathComponent("Application Support/com.apple.wallpaper/Store/Index.plist")
    static let frames = library.appendingPathComponent("Application Support/AI Wallpaper")
    static let saver = library.appendingPathComponent("Screen Savers/AI Wallpaper.saver")
    static let unsupported = "当前桌面设置不支持换静态壁纸/屏保"
    static let backupKey = "savedEntries"
    static let globalIdle = "/AllSpacesAndDisplays/Idle"
    private static var wallpaperReloadPending = false
    private static var dockRecolorPending = false

    #if WALLPAPER_OFFLINE_TESTS
    static func resetPendingReloads() {
        wallpaperReloadPending = false
        dockRecolorPending = false
    }
    #endif

    static func encode(_ value: Any) throws -> Data {
        try PropertyListSerialization.data(fromPropertyList: value, format: .binary, options: 0)
    }

    static func decode(_ data: Data) throws -> Any {
        try PropertyListSerialization.propertyList(from: data, format: nil)
    }

    static func choices(_ section: Plist) -> Choices? {
        (section["Content"] as? Plist)?["Choices"] as? Choices
    }

    // Configuration 是内嵌的 plist 数据。WallpaperAgent 重启后会重新编码，键序可能变化，
    // 按字节比较会误判为「被改过」，导致每次屏幕通知都重写并重启 WallpaperAgent（壁纸闪一下）。
    // 只有解码成字典的才按内容比；解码失败或顶层不是字典的保留原字节。
    // 解码结果包一层，原字节（Data）永远不会和解码结果相等。
    static func canonical(_ list: Choices) -> [Plist] {
        list.map { choice in
            var c = choice
            if let data = choice["Configuration"] as? Data, let inner = (try? decode(data)) as? Plist {
                c["Configuration"] = ["decodedConfiguration": inner]
            }
            return c
        }
    }

    static func sameChoices(_ a: Choices, _ b: Choices) -> Bool {
        (canonical(a) as NSArray).isEqual(to: canonical(b))
    }

    static func sameSection(_ a: Plist, _ b: Plist) -> Bool {
        guard let ca = choices(a), let cb = choices(b) else { return (a as NSDictionary).isEqual(to: b) }
        return sameChoices(ca, cb) && (replacing(a, with: []) as NSDictionary).isEqual(to: replacing(b, with: []))
    }

    static func replacing(_ section: Plist, with new: Choices) -> Plist {
        var result = section, content = section["Content"] as! Plist
        content["Choices"] = new
        result["Content"] = content
        return result
    }

    static func filePath(_ raw: String) -> String? {
        if raw.hasPrefix("/") { return URL(fileURLWithPath: raw).standardizedFileURL.path }
        guard let url = URL(string: raw), url.isFileURL, ["", "localhost"].contains(url.host ?? "") else { return nil }
        return url.standardizedFileURL.path
    }

    static func owned(_ path: String, _ kind: Kind) -> Bool {
        if kind == .idle {
            return ["AI Wallpaper", "壁纸", "小克壁纸"].contains {
                path == library.appendingPathComponent("Screen Savers/\($0).saver").path
            }
        }
        let file = URL(fileURLWithPath: path)
        return Animation.allCases.contains { file.lastPathComponent == $0.rawValue + ".png" } &&
            [frames.path, library.appendingPathComponent("Application Support/壁纸").path].contains(file.deletingLastPathComponent().path)
    }

    // 也用于只读检查 Linked、未识别的布局和内嵌的 Configuration plist。
    static func references(_ value: Any, _ kind: Kind) -> Bool {
        if let s = value as? String, let p = filePath(s) { return owned(p, kind) }
        if let d = value as? Data, let inner = try? decode(d) { return references(inner, kind) }
        if let d = value as? Plist { return d.values.contains { references($0, kind) } }
        if let a = value as? [Any] { return a.contains { references($0, kind) } }
        return false
    }

    // 混合轮播、其他 Provider 或配置其他字段中的引用仅报告，不替用户改写。
    static func singleOwnedChoice(_ section: Plist, _ kind: Kind, inTemplate: Bool = false) -> Bool {
        guard let list = choices(section), list.count == 1, let item = list.first,
              let data = item["Configuration"] as? Data, let config = try? decode(data) as? Plist else { return false }
        let desktop = kind == .desktop
        if inTemplate {
            guard item["Files"] == nil || (item["Files"] as? [Any])?.isEmpty == true,
                  Set(config.keys).isSubset(of: desktop ? ["url", "type"] : ["module"]),
                  config["type"] == nil || config["type"] as? String == "imageFile" else { return false }
        }
        guard item["Provider"] as? String == "com.apple.wallpaper.choice." + (desktop ? "image" : "screen-saver"),
              let location = config[desktop ? "url" : "module"] as? Plist,
              let raw = location["relative"] as? String, let path = filePath(raw) else { return false }
        return owned(path, kind) && !references(replacing(section, with: []), kind)
    }

    static func plainFrame(_ section: Plist, _ kind: Kind) -> Bool {
        guard kind == .desktop, singleOwnedChoice(section, kind, inTemplate: true),
              let data = choices(section)?.first?["Configuration"] as? Data,
              let config = (try? decode(data)) as? Plist else { return false }
        return config["type"] as? String == "imageFile"
    }

    static func readableChoice(_ choice: Plist) -> Bool {
        guard let provider = choice["Provider"] as? String, !provider.isEmpty,
              let data = choice["Configuration"] as? Data else { return false }
        switch provider {
        case "com.apple.wallpaper.choice.image", "com.apple.wallpaper.choice.screen-saver":
            return (try? decode(data)) is Plist
        default: return true
        }
    }

    static func validBackup(_ value: Any?, _ kind: Kind) -> Bool {
        guard let data = value as? Data, let item = try? decode(data),
              let list = (item as? Choices) ?? (item as? Plist).flatMap(choices),
              !list.isEmpty, list.allSatisfy(readableChoice) else { return false }
        return !references(item, kind)
    }

    static func restorablePath(_ path: String, _ kind: Kind) -> Bool {
        let keys = path.components(separatedBy: "/")
        guard keys.first == "", keys.last == kind.rawValue else { return false }
        let location = Array(keys.dropFirst().dropLast())
        if location == ["AllSpacesAndDisplays"] { return true }
        if location.count == 2, location[0] == "Displays" { return UUID(uuidString: location[1]) != nil }
        guard location.count >= 3, location[0] == "Spaces",
              location[1].isEmpty || UUID(uuidString: location[1]) != nil else { return false }
        return location.dropFirst(2) == ["Default"] ||
            (location.count == 4 && location[2] == "Displays" && UUID(uuidString: location[3]) != nil)
    }

    static func persist(_ value: Plist, key: String) throws {
        let previous = prefs.object(forKey: key)
        prefs.set(value, forKey: key)
        guard prefs.synchronize(), let stored = prefs.persistentDomain(forName: domain)?[key] as? NSDictionary,
              stored.isEqual(to: value) else {
            prefs.set(previous, forKey: key)
            throw Problem("无法持久化备份 \(key)")
        }
    }

    // 安装脚本在旧进程收到 TERM 之前也会走这里。旧版退出会删除 originalDesktopChoices。
    static func migratePreferences(prepareUpgrade: Bool = false, readOnly: Bool = false) throws {
        if !prepareUpgrade && prefs.bool(forKey: "importedEntryBackups") { return }
        let legacy = prefs.persistentDomain(forName: "local.xiaoke.wallpaper") ?? [:]
        let current = prefs.persistentDomain(forName: domain) ?? [:]
        var records = try backups()
        for kind in Kind.allCases {
            for source in [current, legacy] {
                for (path, value) in source[kind.legacyKey] as? Plist ?? [:]
                    where restorablePath(path, kind) && !validBackup(records[path], kind) && validBackup(value, kind) {
                    records[path] = value
                }
                if kind == .idle, !validBackup(records[globalIdle], kind),
                   let value = source["previousIdleChoices"], validBackup(value, kind) {
                    records[globalIdle] = value
                }
            }
        }
        if readOnly { return }   // 打包检查只走到第一次写偏好之前
        for key in ["animation", "saverAnimation"] where prefs.string(forKey: key) == nil {
            if let name = legacy[key] as? String, Animation(rawValue: name) != nil { prefs.set(name, forKey: key) }
        }
        try persist(records, key: backupKey)
        prefs.set(true, forKey: "importedEntryBackups")
        guard prefs.synchronize() else {
            prefs.set(false, forKey: "importedEntryBackups")
            throw Problem("无法保存迁移状态")
        }
    }

    static func backups() throws -> Plist {
        guard let value = prefs.object(forKey: backupKey) else { return [:] }
        guard let map = value as? Plist else { throw Problem("位置备份已损坏") }
        return map
    }

    // 逐层识别系统使用的位置。空间 ID 可以为空，位置字符串保留双斜杠。
    static func entries(_ root: Plist, includingSystemDefault: Bool = false,
                        inspect: (String, Any) -> Void = { _, _ in }) throws -> [String: Plist] {
        var result = [String: Plist]()
        func position(_ value: Any, _ path: String) {
            inspect(path, value)
            guard let node = value as? Plist, Set(node.keys).isSubset(of: ["Desktop", "Idle", "Type"]),
                  node["Type"] == nil || ["individual", "desktop", "idle"].contains(node["Type"] as? String ?? "") else { return }
            var sections = [String: Plist]()
            for kind in Kind.allCases where node[kind.rawValue] != nil {
                guard let section = node[kind.rawValue] as? Plist, let list = choices(section),
                      !list.isEmpty, list.allSatisfy(readableChoice) else { return }
                sections[path + "/" + kind.rawValue] = section
            }
            result.merge(sections) { _, new in new }
        }
        func displays(_ value: Any?, _ path: String) throws {
            guard let value else { return }
            guard let map = value as? Plist, map.keys.allSatisfy({ UUID(uuidString: $0) != nil }) else {
                throw Problem("\(unsupported)（\(path)）")
            }
            for (id, node) in map { position(node, path + "/" + id) }
        }
        guard let global = root["AllSpacesAndDisplays"],
              Set(root.keys).isSubset(of: ["AllSpacesAndDisplays", "SystemDefault", "Displays", "Spaces"]) else { throw Problem(unsupported) }
        position(global, "/AllSpacesAndDisplays")
        if includingSystemDefault, let template = root["SystemDefault"] { position(template, "/SystemDefault") }
        try displays(root["Displays"], "/Displays")
        if let value = root["Spaces"] {
            guard let spaces = value as? Plist else { throw Problem(unsupported) }
            for (id, value) in spaces {
                let path = "/Spaces/" + id
                guard id.isEmpty || UUID(uuidString: id) != nil, let space = value as? Plist,
                      Set(space.keys).isSubset(of: ["Default", "Displays"]) else { throw Problem("\(unsupported)（\(path)）") }
                if let node = space["Default"] { position(node, path + "/Default") }
                try displays(space["Displays"], path + "/Displays")
            }
        }
        return result
    }

    static func put(_ section: Plist, at keys: ArraySlice<Substring>, in node: inout Plist) {
        guard let first = keys.first else { node = section; return }
        let key = String(first)
        var child = node[key] as! Plist   // entries 已校验同一份快照里的整条路径
        put(section, at: keys.dropFirst(), in: &child)
        node[key] = child
    }

    enum Action {
        case apply(Choices), migrate(Choices), restore
        var restoring: Bool { if case .restore = self { return true }; return false }
    }

    static func restart(_ process: String) throws {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/killall")
        p.arguments = ["-u", NSUserName(), process]
        try p.run()
        p.waitUntilExit()
        guard p.terminationStatus == 0 else { throw Problem("\(process) 重载失败") }
    }

    // 13 没有 Index.plist 时只读系统选项，手动选中的本插件也须先换回。
    static func verifyOlderSystem(_ kinds: Set<Kind>) throws {
        if kinds.contains(.desktop) {
            guard !NSScreen.screens.isEmpty else { throw Problem("无法核对显示器壁纸") }
            for screen in NSScreen.screens {
                guard let image = NSWorkspace.shared.desktopImageURL(for: screen), !owned(image.path, .desktop) else {
                    throw Problem("\(screen.localizedName) 的壁纸无法确认已换回")
                }
            }
        }
        if kinds.contains(.idle) {
            for host in [kCFPreferencesCurrentHost, kCFPreferencesAnyHost] {
                if let module = CFPreferencesCopyValue("moduleDict" as CFString, "com.apple.screensaver" as CFString,
                                                       kCFPreferencesCurrentUser, host) {
                    guard let dict = module as? Plist, let raw = dict["path"] as? String,
                          let path = filePath(raw), !owned(path, .idle) else { throw Problem("系统屏保无法确认已换回") }
                }
            }
        }
    }

    static func templateSource(_ kind: Kind, in entries: [String: Plist], resolved: Set<String>) -> Choices? {
        let suffix = "/" + kind.rawValue
        var paths = ["/AllSpacesAndDisplays" + suffix]
        if kind == .desktop {
            let defaults = entries.keys.filter { $0.hasPrefix("/Spaces/") && $0.hasSuffix("/Default/Desktop") }.sorted()
            paths.append("/Spaces//Default/Desktop")
            if defaults.count == 1 { paths += defaults }
            paths += defaults.filter(resolved.contains)
            paths += resolved.filter { $0.hasSuffix(suffix) }.sorted()
        }
        for path in paths {
            if let entry = entries[path], Kind.allCases.allSatisfy({ !references(entry, $0) }) { return choices(entry) }
        }
        return nil
    }

    // 一次操作只提交一次，即使系统同时修改配置、写后核对失败，也不抢写第二遍。
    // recolorDock = false：菜单里开关壁纸时用，不重启 Dock（重启会放出最小化的窗口），菜单栏字色可能暂时不对。
    static func update(_ actions: [Kind: Action], uninstalling: Bool = false, recolorDock: Bool = true) throws {
        try migratePreferences()
        let records = try backups()
        let restoring = actions.values.allSatisfy(\.restoring)
        let pending = records.keys.filter { path in actions.keys.contains { path.hasSuffix("/" + $0.rawValue) } }
        guard records.keys.allSatisfy({ p in Kind.allCases.contains { p.hasSuffix("/" + $0.rawValue) } }) else {
            throw Problem("备份包含未知位置")
        }
        let before: Data
        do { before = try Data(contentsOf: url) }
        catch let error as NSError {
            // 13 上从不写系统配置。有旧数据时不能把文件消失当作已恢复。
            if restoring, pending.isEmpty, error.domain == NSCocoaErrorDomain,
               error.code == NSFileReadNoSuchFileError, ProcessInfo.processInfo.operatingSystemVersion.majorVersion == 13,
               [domain, "local.xiaoke.wallpaper"].allSatisfy({ name in
                   let domain = prefs.persistentDomain(forName: name) ?? [:]
                   return domain["previousIdleChoices"] == nil && domain["originalWallpapers"] == nil
               }) {
                try verifyOlderSystem(Set(actions.keys))
                return
            }
            throw Problem("\(unsupported)（Index.plist：\(error.localizedDescription)；待恢复 \(pending.joined(separator: "、"))）")
        }
        try updateIndex(actions, uninstalling: uninstalling, before: before, at: url, backups: records,
                        save: { try persist($0, key: backupKey) }, reload: restart, recolorDock: recolorDock)
    }

    static func updateIndex(_ actions: [Kind: Action], uninstalling: Bool, before: Data, at url: URL,
                            backups: Plist, save: (Plist) throws -> Void, reload: (String) throws -> Void,
                            recolorDock: Bool = true) throws {
        var records = backups
        guard var root = (try? decode(before)) as? Plist else { throw Problem(unsupported) }
        let positions = try entries(root)
        var expected = [String: (choices: Choices, kind: Kind)](), resolved = Set<String>(), failures = [String]()
        var changed = Set<Kind>(), needsSource = [String: Kind](), recolor = false
        // recolor：底图在「用户原图」和「本应用首帧」之间换了，才需要重启 Dock 刷新菜单栏配色。
        // 本应用几张首帧之间互换不重启 Dock，否则最小化的窗口会全部弹出来。
        func stage(_ next: Plist, at path: String, replacing section: Plist, kind: Kind, recolors: Bool = true) {
            expected[path] = (choices(next)!, kind)
            guard !sameSection(section, next) else { return }
            put(next, at: path.dropFirst().split(separator: "/", omittingEmptySubsequences: false)[...], in: &root)
            changed.insert(kind)
            if kind == .desktop && recolors { recolor = true }
        }
        for kind in Kind.allCases {
            guard let action = actions[kind] else { continue }
            if positions.isEmpty, case .apply = action { failures.append("\(kind.title)：\(unsupported)") }
            for (path, section) in positions where path.hasSuffix("/" + kind.rawValue) {
                let mine = references(section, kind)
                let backup = records[path]
                if case .migrate = action, !mine { continue }
                if mine && !singleOwnedChoice(section, kind) {
                    failures.append("\(path) 含有无法单独恢复的资源引用")
                    continue
                }
                if mine && !validBackup(backup, kind) {
                    if action.restoring && kind == .idle && path != globalIdle { needsSource[path] = kind }
                    else { failures.append("\(path) 缺少可恢复的备份") }
                    continue
                }
                let next: Plist
                switch action {
                case .restore:
                    guard let backup else { continue }
                    if mine {
                        let original = try decode(backup as! Data)
                        next = (original as? Plist) ?? replacing(section, with: original as! Choices)
                    } else { next = section }   // 保留用户在系统设置里新选的配置
                    resolved.insert(path)
                case .apply(let target), .migrate(let target):
                    if !mine {
                        if let backup {
                            guard validBackup(backup, kind), let data = backup as? Data,
                                  let original = try? decode(data),
                                  let oldChoices = (original as? Choices) ?? (original as? Plist).flatMap(choices),
                                  sameChoices(oldChoices, choices(section)!),
                                  (original as? Plist).map { sameSection($0, section) } != false else {
                                failures.append("\(path) 已变化，保留现场与备份"); continue
                            }
                            if original is Choices { records[path] = try encode(section) }
                        } else { records[path] = try encode(section) }
                    }
                    next = replacing(section, with: target)
                }
                // 只有新旧都是本应用的标准首帧图片（imageFile、无附带文件）才跳过 Dock 重启。
                let plainFrames = mine && plainFrame(section, kind) && plainFrame(next, kind)
                stage(next, at: path, replacing: section, kind: kind, recolors: action.restoring || !plainFrames)
            }
        }
        // 先完成逐位置恢复，再为无备份的模板和局部屏保选取来源。
        let restoring = actions.filter { $0.value.restoring }
        if !restoring.isEmpty {
            let restored = try entries(root, includingSystemDefault: true)
            for kind in restoring.keys {
                let path = "/SystemDefault/" + kind.rawValue
                guard let section = restored[path], singleOwnedChoice(section, kind, inTemplate: true) else { continue }
                needsSource[path] = kind
            }
            for (path, kind) in needsSource {
                guard let section = restored[path], let list = templateSource(kind, in: restored, resolved: resolved) else {
                    failures.append("\(path) 缺少可用的\(kind.title)恢复来源"); continue
                }
                stage(replacing(section, with: list), at: path, replacing: section, kind: kind)
                if positions[path] != nil, records[path] != nil { resolved.insert(path) }
            }
        }
        if !changed.isEmpty {
            let out = try encode(root)
            guard try Data(contentsOf: url) == before else { throw Problem("系统设置已变化，已中止写入") }
            try save(records)
            try out.write(to: url, options: .atomic)
            wallpaperReloadPending = true
            if recolor { dockRecolorPending = true }
        }
        // 写盘后重载失败，下次就算配置相同也要重试，直到重载成功。
        if wallpaperReloadPending && (!changed.isEmpty || failures.isEmpty) {
            try reload("WallpaperAgent")
            wallpaperReloadPending = false
            // 菜单操作（recolorDock = false）不消费：留给下次允许重启 Dock 的写入（启动、恢复/卸载）
            if dockRecolorPending && recolorDock {
                dockRecolorPending = false
                // macOS 26 浅色模式下 Dock 会沿用旧底图的菜单栏配色；配色刷新失败只记日志。
                if #available(macOS 26, *) {
                    do { try reload("Dock") } catch { fputs("Dock 重载失败（已忽略，只影响菜单栏配色）：\(error.localizedDescription)\n", stderr) }
                }
            }
        }
        guard let fresh = try decode(Data(contentsOf: url)) as? Plist else { throw Problem(unsupported) }
        func checkReferences(_ path: String, _ value: Any) {
            for kind in restoring.keys where references(value, kind) {
                failures.append("\(path) 仍有本应用的\(kind.title)资源引用")
            }
        }
        let checked = try entries(fresh, includingSystemDefault: !restoring.isEmpty, inspect: checkReferences)
        for (path, target) in expected {
            guard let actual = checked[path], let list = choices(actual), sameChoices(list, target.choices) else {
                throw Problem("\(path) 写后核对失败，已保留备份")
            }
            if resolved.contains(path), references(actual, target.kind) { resolved.remove(path) }
        }
        var orphans = [String]()
        if uninstalling && failures.isEmpty {
            orphans = records.keys.filter { path in
                actions.keys.contains { path.hasSuffix("/" + $0.rawValue) } &&
                path.dropFirst().split(separator: "/", omittingEmptySubsequences: false)
                    .reduce(fresh as Any?) { ($0 as? Plist)?[String($1)] } == nil
            }.sorted()
            resolved.formUnion(orphans)
        }
        if !resolved.isEmpty {
            for path in resolved { records.removeValue(forKey: path) }
            try save(records)
            for path in orphans { fputs("已删除孤儿备份：\(path)\n", stderr) }
        }
        if !failures.isEmpty { throw Problem(failures.sorted().joined(separator: "；")) }
    }

    static func choice(_ provider: String, _ config: Plist) throws -> Choices {
        [["Configuration": try encode(config), "Files": [Any](), "Provider": "com.apple.wallpaper.choice." + provider]]
    }
}

enum StillWallpaper {
    static func choice(_ anim: Animation) throws -> Choices {
        guard let src = anim.frameURL else { throw Problem("缺少动画首帧") }
        try FileManager.default.createDirectory(at: Store.frames, withIntermediateDirectories: true)
        let dst = Store.frames.appendingPathComponent(anim.rawValue + ".png")
        if !FileManager.default.contentsEqual(atPath: src.path, andPath: dst.path) {
            try Data(contentsOf: src).write(to: dst, options: .atomic)
        }
        return try Store.choice("image", ["type": "imageFile", "url": ["relative": dst.absoluteString]])
    }
}

enum ScreenSaverSwitch {
    static let selection = "Contents/Resources/animation.txt"
    static var installedAnimation: Animation? {
        guard let raw = try? String(contentsOf: Store.saver.appendingPathComponent(selection), encoding: .utf8) else { return nil }
        return Animation(rawValue: raw.trimmingCharacters(in: .whitespacesAndNewlines))
    }

    static func choice() throws -> Choices {
        guard FileManager.default.fileExists(atPath: Store.saver.path) else { throw Problem("找不到 AI Wallpaper.saver") }
        return try Store.choice("screen-saver", ["module": ["relative": Store.saver.absoluteString]])
    }

    static func status() throws -> NSControl.StateValue? {
        guard let root = try Store.decode(Data(contentsOf: Store.url)) as? Plist else { throw Problem(Store.unsupported) }
        var hasReference = false
        let entries = try Store.entries(root) { _, node in
            if Store.references(node, .idle) { hasReference = true }
        }
        let idle = entries.filter { $0.key.hasSuffix("/Idle") }
        let pending = try Store.backups().keys.contains { idle[$0] != nil }
        if idle.values.contains(where: { Store.references($0, .idle) }) { return .on }
        let templatePending = root["SystemDefault"].map { Store.references($0, .idle) } ?? false
        if pending || templatePending || (idle.isEmpty && hasReference) { return .mixed }
        guard !entries.isEmpty else { throw Problem(Store.unsupported) }
        return idle.isEmpty ? nil : .off
    }

    // 改视频和签名都在副本里完成。交换同卷两个目录只有一个提交点。
    static func syncVideo(_ anim: Animation) throws {
        guard let src = anim.videoURL else { throw Problem("缺少屏保视频") }
        let fm = FileManager.default, saver = Store.saver
        let video = "Contents/Resources/loop.mp4"
        if installedAnimation == anim && fm.contentsEqual(atPath: src.path, andPath: saver.appendingPathComponent(video).path) { return }
        let stage = saver.deletingLastPathComponent().appendingPathComponent(".AIWallpaper-\(UUID()).saver")
        defer { try? fm.removeItem(at: stage) }
        try fm.copyItem(at: saver, to: stage)
        let dest = stage.appendingPathComponent(video)
        try fm.removeItem(at: dest)
        try fm.copyItem(at: src, to: dest)
        try anim.rawValue.write(to: stage.appendingPathComponent(selection), atomically: true, encoding: .utf8)
        for args in [["--force", "--sign", "-"], ["--verify", "--deep", "--strict"]] {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/usr/bin/codesign")
            p.arguments = args + [stage.path]
            try p.run()
            p.waitUntilExit()
            guard p.terminationStatus == 0 else { throw Problem("屏保签名或验证失败") }
        }
        guard renameatx_np(AT_FDCWD, stage.path, AT_FDCWD, saver.path, UInt32(RENAME_SWAP)) == 0 else {
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    var windows: [WallpaperWindow] = []
    var fadingOut: [WallpaperWindow] = []   // 叠化中垫在底下的旧画面，等新视频完全显出后再关掉
    var closing: [WallpaperWindow] = []     // 关闭壁纸时正在淡出的窗口
    var closeGeneration = 0
    var commitPending = false               // 叠化还没写系统底图；写完后的 98% 停留期不算
    var switchToken = 0
    var statusItem: NSStatusItem!
    var enableItem: NSMenuItem!
    var pauseItem: NSMenuItem!
    var saverItem: NSMenuItem!
    // 「桌面动画：Claude ›」「屏保用动画：GPT 拔剑 ›」：选动画放在右侧子菜单里
    var desktopParent: NSMenuItem!
    var saverParent: NSMenuItem!
    var saverAnimItems: [Animation: NSMenuItem] = [:]
    var animItems: [Animation: NSMenuItem] = [:]
    let notice = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    var desktopError: String?
    var saverError: String?
    var videoError: String?
    var videoBusy = false
    var waitingToQuit = false
    var termSource: DispatchSourceSignal?
    var enabled = true
    var userPaused = false
    var screensAsleep = false
    var anim: Animation = Animation(rawValue: Store.prefs.string(forKey: "animation") ?? "") ?? .claude
    var saverAnim = ScreenSaverSwitch.installedAnimation

    func applicationDidFinishLaunching(_ n: Notification) {
        guard Animation.allCases.allSatisfy({ $0.videoURL != nil }) else {
            let a = NSAlert(); a.messageText = "app 里缺动画视频（claude/gpt/gemini/deepseek.mp4）"; a.runModal()
            NSApp.terminate(nil); return
        }
        setupStatusItem()
        let preferred = Store.prefs.string(forKey: "saverAnimation").flatMap(Animation.init(rawValue:)) ?? anim
        let hasSaver = FileManager.default.fileExists(atPath: Store.saver.path)
        if hasSaver { setSaverVideo(preferred) }
        refresh()
        applyDesktop(migrateSaver: hasSaver)

        NotificationCenter.default.addObserver(self, selector: #selector(screensChanged),
            name: NSApplication.didChangeScreenParametersNotification, object: nil)
        // 被 kill / 关机时也走正常退出，好把系统壁纸换回去
        signal(SIGTERM, SIG_IGN)
        termSource = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
        termSource?.setEventHandler { NSApp.terminate(nil) }
        termSource?.resume()

        let ws = NSWorkspace.shared.notificationCenter
        ws.addObserver(self, selector: #selector(sleep), name: NSWorkspace.screensDidSleepNotification, object: nil)
        ws.addObserver(self, selector: #selector(wake), name: NSWorkspace.screensDidWakeNotification, object: nil)
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        waitingToQuit = true
        switchToken += 1; commitPending = false   // 作废还没提交的叠化，免得退出前又写一次首帧
        return videoBusy ? .terminateLater : .terminateNow
    }

    func applicationWillTerminate(_ n: Notification) {
        do { try Store.update([.desktop: .restore]) }
        catch { fputs("壁纸恢复失败：\(error.localizedDescription)\n", stderr) }
    }

    func setupStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        statusItem.autosaveName = "AIWallpaper"
        statusItem.isVisible = true
        if let b = statusItem.button {
            b.image = NSImage(systemSymbolName: "sparkles", accessibilityDescription: "壁纸")
            b.imagePosition = .imageLeft
            b.title = "壁纸"
        }
        let menu = NSMenu()
        menu.autoenablesItems = false
        notice.isEnabled = false
        menu.addItem(notice)
        enableItem = NSMenuItem(title: "启用壁纸", action: #selector(toggleEnabled), keyEquivalent: "")
        pauseItem = NSMenuItem(title: "暂停", action: #selector(togglePause), keyEquivalent: "")
        saverItem = NSMenuItem(title: "屏保用动画", action: #selector(toggleSaver), keyEquivalent: "")
        menu.addItem(enableItem)
        menu.addItem(pauseItem)
        menu.addItem(.separator())
        desktopParent = NSMenuItem(title: "桌面动画", action: nil, keyEquivalent: "")
        let desktopSub = NSMenu(); desktopSub.autoenablesItems = false
        for a in Animation.allCases {
            let it = NSMenuItem(title: a.title, action: #selector(pickAnimation(_:)), keyEquivalent: "")
            it.representedObject = a.rawValue
            animItems[a] = it
            desktopSub.addItem(it)
        }
        desktopParent.submenu = desktopSub
        menu.addItem(desktopParent)
        menu.addItem(.separator())
        // 屏保：子菜单第一项是开关，下面选动画
        saverParent = NSMenuItem(title: "屏保用动画", action: nil, keyEquivalent: "")
        let saverSub = NSMenu(); saverSub.autoenablesItems = false
        saverSub.addItem(saverItem)
        saverSub.addItem(.separator())
        for a in Animation.allCases {
            let it = NSMenuItem(title: a.title, action: #selector(pickSaverAnimation(_:)), keyEquivalent: "")
            it.representedObject = a.rawValue
            saverAnimItems[a] = it
            saverSub.addItem(it)
        }
        saverParent.submenu = saverSub
        menu.addItem(saverParent)
        menu.addItem(.separator())
        menu.delegate = self
        menu.addItem(NSMenuItem(title: "彻底退出（菜单栏图标也会消失）", action: #selector(quit), keyEquivalent: "q"))
        statusItem.menu = menu
    }

    func buildWindows(_ screens: [NSScreen] = NSScreen.screens) {
        guard let url = anim.videoURL else { return }
        windowLayout = Self.layout(screens)
        windows = screens.map { WallpaperWindow(screen: $0, url: url) }
        windows.forEach { $0.orderBack(nil) }
    }

    func tearDown() {
        switchToken += 1
        (windows + fadingOut + closing).forEach { $0.shutdown() }
        windows = []; fadingOut = []; closing = []; windowLayout = nil; commitPending = false
    }

    // 换动画 / 开启壁纸：旧画面先垫在底下盖住桌面，新视频透明叠在上面，首帧就绪后淡入到 98%，
    // 关掉旧画面后才 commit（换系统底图），1.5 秒后补满并设回不透明。
    // 停在 98%：窗口完全不透明时系统不会按新底图刷新菜单栏字色；2% 透出的重载放大动画肉眼看不到。
    func crossfade(duration: TimeInterval = 0.5, then commit: (() -> Void)? = nil) {
        guard let url = anim.videoURL else { return }
        switchToken += 1
        let token = switchToken
        commitPending = commit != nil
        if !closing.isEmpty {
            // 关闭淡出途中又开启：把还在淡出的画面拉回来垫底
            // 用零时长动画盖掉还在进行的淡出动画，直接设 alphaValue 会被它覆盖回去
            // 先移出 closing 再盖动画：旧淡出的回调就算同步触发，也不会把它们收掉
            let rescued = closing
            closing = []; fadingOut += rescued
            NSAnimationContext.runAnimationGroup { ctx in
                ctx.duration = 0
                rescued.forEach { $0.animator().alphaValue = 0.98 }
            }
        }
        if fadingOut.isEmpty {
            // 已经显出来的画面作为这次垫底；还没开始淡入的（透明）直接作废
            windows.filter { $0.alphaValue <= 0 }.forEach { $0.shutdown() }
            fadingOut = windows.filter { $0.alphaValue > 0 }
        } else {
            // 上一次叠化还没完成：还没盖满的新窗口作废，原来垫底的旧画面继续垫着，桌面不会闪出来
            windows.forEach { $0.shutdown() }
        }
        let screens = NSScreen.screens
        windowLayout = Self.layout(screens)
        let fresh = screens.map { WallpaperWindow(screen: $0, url: url) }
        for w in fresh {
            w.isOpaque = false
            w.alphaValue = 0
            w.orderFrontRegardless()
        }
        windows = fresh
        let play = enabled && !userPaused && !screensAsleep
        fresh.forEach { play ? $0.player.play() : $0.player.pause() }

        var pending = fresh.count
        let start = { [weak self] in
            guard let self = self, token == self.switchToken else { return }
            NSAnimationContext.runAnimationGroup({ ctx in
                ctx.duration = duration
                ctx.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
                fresh.forEach { $0.animator().alphaValue = 0.98 }
            }, completionHandler: { [weak self] in
                guard let self = self, token == self.switchToken else { return }
                self.fadingOut.forEach { $0.shutdown() }
                self.fadingOut = []
                self.commitPending = false
                commit?()
                DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [weak self] in
                    guard let self = self, token == self.switchToken else { return }
                    fresh.forEach { $0.alphaValue = 1; $0.isOpaque = true }
                }
            })
        }
        if fresh.isEmpty { start(); return }
        // 有旧画面垫着：等到首帧真的出来再淡入；没有可垫的（从关闭打开、新接的屏）才 5 秒兜底
        let wait: TimeInterval? = fadingOut.isEmpty ? 5 : nil
        for w in fresh {
            w.whenReady(timeout: wait) { pending -= 1; if pending == 0 { start() } }
        }
    }

    func applyDesktop(migrateSaver: Bool = false, recolorDock: Bool = true) {
        do {
            var actions: [Kind: Store.Action] = [.desktop: .apply(try StillWallpaper.choice(anim))]
            if migrateSaver, let target = try? ScreenSaverSwitch.choice() {
                actions[.idle] = .migrate(target)
            }
            try Store.update(actions, recolorDock: recolorDock)
            desktopError = nil
        } catch { desktopError = error.localizedDescription }
    }

    func refresh() {
        if enabled && windows.isEmpty { buildWindows() }
        let play = enabled && !userPaused && !screensAsleep
        (windows + fadingOut).forEach { play ? $0.player.play() : $0.player.pause() }
        enableItem.title = enabled ? "关闭壁纸" : "启用壁纸"
        pauseItem.title = userPaused ? "继续播放" : "暂停"
        pauseItem.isHidden = !enabled
        for (a, it) in animItems { it.state = a == anim ? .on : .off }
        for (a, it) in saverAnimItems { it.state = a == saverAnim ? .on : .off }
        syncParents()
    }

    /// 一级菜单上直接看到当前选的是哪套，屏保开关的勾也显示在一级菜单上
    func syncParents() {
        desktopParent.title = "桌面动画：" + anim.title
        saverParent.title = (saverItem.state == .mixed ? "屏保用动画（待核对）：" : "屏保用动画：") + (saverAnim?.title ?? "未选")
        saverParent.state = saverItem.state
    }

    // 已经在运行时再双击 app：开关壁纸（菜单栏图标看不到时的保底办法）
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        toggleEnabled()
        return false
    }

    // 菜单里开关壁纸：关闭时视频淡出并换回原来的系统壁纸，开启时换成首帧再淡入。
    // 两个方向都不重启 Dock（重启会把最小化的窗口全放出来），浅色模式下菜单栏字色可能要等注销后才跟上。
    @objc func toggleEnabled() {
        enabled.toggle()
        if enabled {
            userPaused = false
            // 先让视频盖着原壁纸淡入，完全盖住后再换底图，系统重载壁纸的放大动画被挡在后面
            crossfade { [weak self] in self?.applyDesktop(recolorDock: false) }
        } else {
            // 换回原图前先让视频不再完全不透明，系统才会按原图重新给菜单栏取色；
            // 下一轮主循环再换，确保窗口属性已经交给系统
            // 立刻作废还没完成的叠化：免得它的回调先写首帧、或把窗口改回完全不透明
            switchToken += 1; commitPending = false
            let token = switchToken
            (windows + fadingOut).forEach { $0.isOpaque = false; $0.alphaValue = min($0.alphaValue, 0.98) }
            CATransaction.flush()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { [weak self] in
                // 这一瞬间又被打开、或已经在退出（退出时自己会恢复）：不再换回原图
                guard let self = self, token == self.switchToken, !self.waitingToQuit else { return }
                do { try Store.update([.desktop: .restore], recolorDock: false); self.desktopError = nil }
                catch { self.desktopError = error.localizedDescription }
                self.fadeOutAll()
            }
        }
        refresh()
    }

    func fadeOutAll(duration: TimeInterval = 0.5) {
        switchToken += 1; commitPending = false   // 作废还没完成的叠化和它的 commit
        let all = windows + fadingOut + closing
        // 从没显出来过的窗口直接收掉，免得重新开启时被拉回来先盖住旧画面
        all.filter { $0.alphaValue <= 0 }.forEach { $0.shutdown() }
        let going = all.filter { $0.alphaValue > 0 }
        closeGeneration += 1
        let generation = closeGeneration
        windows = []; fadingOut = []; closing = going; windowLayout = nil
        going.forEach { $0.isOpaque = false; $0.player.pause(); $0.closeGeneration = generation }
        NSAnimationContext.runAnimationGroup({ ctx in
            ctx.duration = duration
            ctx.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
            going.forEach { $0.animator().alphaValue = 0 }
        }, completionHandler: { [weak self] in
            // 淡出途中被重新开启拉回去垫底的窗口不归这里收
            guard let self = self else { going.forEach { $0.shutdown() }; return }
            let mine = going.filter { w in w.closeGeneration == generation && self.closing.contains { $0 === w } }
            mine.forEach { $0.shutdown() }
            self.closing.removeAll { w in mine.contains { $0 === w } }
        })
    }
    @objc func togglePause() { userPaused.toggle(); refresh() }

    @objc func pickAnimation(_ sender: NSMenuItem) {
        guard let raw = sender.representedObject as? String, let a = Animation(rawValue: raw), a != anim || !enabled else { return }
        anim = a
        Store.prefs.set(a.rawValue, forKey: "animation")
        if !enabled { enabled = true; userPaused = false }   // 已开着时保留用户的暂停
        // 和开启壁纸同一条路：新视频淡入盖住桌面后才换系统底图
        crossfade { [weak self] in self?.applyDesktop(recolorDock: false) }
        refresh()
    }

    // 复制和签名期间禁用屏保动画选项；正常退出等待这一次提交完成。
    func setSaverVideo(_ animation: Animation) {
        guard !videoBusy else { return }
        videoBusy = true
        saverAnimItems.values.forEach { $0.isEnabled = false }
        DispatchQueue.global(qos: .utility).async {
            let result = Result { try ScreenSaverSwitch.syncVideo(animation) }
            DispatchQueue.main.async {
                switch result {
                case .success:
                    self.videoError = nil
                    self.saverAnim = animation
                    Store.prefs.set(animation.rawValue, forKey: "saverAnimation")
                case .failure(let error): self.videoError = error.localizedDescription
                }
                self.videoBusy = false
                for (a, item) in self.saverAnimItems {
                    item.isEnabled = true
                    item.state = a == self.saverAnim ? .on : .off
                }
                self.syncParents()
                if self.waitingToQuit { NSApp.reply(toApplicationShouldTerminate: true) }
            }
        }
    }

    @objc func pickSaverAnimation(_ sender: NSMenuItem) {
        guard let raw = sender.representedObject as? String, let a = Animation(rawValue: raw) else { return }
        setSaverVideo(a)
    }

    func menuWillOpen(_ menu: NSMenu) {
        var warning = [desktopError, saverError, videoError].compactMap { $0 }.joined(separator: "；")
        do {
            let state = try ScreenSaverSwitch.status()
            saverItem.state = state ?? .off
            saverItem.title = saverItem.state == .mixed ? "屏保用动画（点此核对待恢复的位置）" : "屏保用动画"
            saverItem.isEnabled = state != nil
        } catch {
            saverItem.state = .off   // 读不到状态：别让一级菜单沿用旧的勾或「待核对」
            saverItem.title = "屏保用动画"
            saverItem.isEnabled = false
            if !warning.contains(Store.unsupported) { warning = [Store.unsupported, warning].filter { !$0.isEmpty }.joined(separator: "；") }
        }
        syncParents()
        notice.isHidden = warning.isEmpty
        notice.title = warning.contains(Store.unsupported) ? Store.unsupported : String(warning.prefix(80))
        notice.toolTip = warning
    }

    @objc func toggleSaver() {
        do {
            guard let state = try ScreenSaverSwitch.status() else { throw Problem(Store.unsupported) }
            let action: Store.Action = state == .off ? .apply(try ScreenSaverSwitch.choice()) : .restore
            try Store.update([.idle: action], recolorDock: false)   // 菜单操作不重启 Dock，也不消费开关壁纸留下的配色待办
            saverError = nil
        } catch {
            saverError = error.localizedDescription
            let alert = NSAlert()
            alert.messageText = "屏保没切换成功"
            alert.informativeText = error.localizedDescription
            alert.runModal()
        }
    }
    @objc func quit() { NSApp.terminate(nil) }
    // 关窗等操作也会发这个通知。底图每次都重新核对，内容没变时只读不写，有待重载才重启 WallpaperAgent。
    // 系统晚写入的新屏位置也能在下次通知时补上。
    // 显示器（编号、位置尺寸、缩放）没变时不重建窗口，免得视频从头播。
    struct ScreenKey: Equatable { let id: UInt32; let frame: NSRect; let scale: CGFloat }
    static func layout(_ screens: [NSScreen]) -> [ScreenKey] {
        screens.map {
            ScreenKey(id: ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0,
                      frame: $0.frame, scale: $0.backingScaleFactor)
        }
    }
    var windowLayout: [ScreenKey]?
    @objc func screensChanged() {
        guard !waitingToQuit, enabled else { return }
        let layout = Self.layout(NSScreen.screens)
        if windowLayout != layout {
            // 屏幕布局变了：按新布局叠化建窗，盖满后再写底图（同开启壁纸的顺序）
            crossfade { [weak self] in self?.applyDesktop(recolorDock: false) }
        } else if !commitPending {
            applyDesktop(recolorDock: false)
        }   // 叠化还没写底图：等它自己的 commit，不在旧画面完全不透明时提前写
    }
    @objc func sleep() { screensAsleep = true; refresh() }
    @objc func wake() { screensAsleep = false; refresh() }
}

#if WALLPAPER_OFFLINE_TESTS
try runRestoreTests()
#else
// 两个命令行入口都在 AppKit 事件循环之前退出。
let prepareUpgrade = CommandLine.arguments.contains("--prepare-upgrade")
let restoreAndQuit = CommandLine.arguments.contains("--restore-and-quit")
let readOnly = CommandLine.arguments.contains("--dry-run")
if readOnly && (!prepareUpgrade || restoreAndQuit) {
    fputs("--dry-run 仅适用于 --prepare-upgrade\n", stderr); exit(2)
}
if restoreAndQuit {
    do { try Store.update([.desktop: .restore, .idle: .restore], uninstalling: true); exit(0) }
    catch { fputs("壁纸 / 屏保恢复失败：\(error.localizedDescription)\n", stderr); exit(1) }
}
do {
    if readOnly && (Bundle.main.bundleIdentifier != Store.domain || Store.prefs !== UserDefaults.standard) {
        throw Problem("打包检查未使用应用自身的偏好域")
    }
    try Store.migratePreferences(prepareUpgrade: prepareUpgrade, readOnly: readOnly)
} catch {
    fputs("备份迁移失败：\(error.localizedDescription)\n", stderr)
    if prepareUpgrade { exit(1) }
}
if prepareUpgrade { exit(0) }

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
#endif
