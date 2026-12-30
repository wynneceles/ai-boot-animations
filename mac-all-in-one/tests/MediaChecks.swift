
// Appended to main.swift by media.zsh in place of the normal entry point.
let app = NSApplication.shared
let root = URL(fileURLWithPath: CommandLine.arguments[1])
let opening = URL(fileURLWithPath: CommandLine.arguments[2])
let background = URL(fileURLWithPath: CommandLine.arguments[3])
precondition(Config.dir.path.hasPrefix(root.path + "/") && MediaLibrary.folder.path.hasPrefix(root.path + "/"))
let delegate = AppDelegate()
let gpt = Controller(Profile.all[1], app: delegate), claude = Controller(Profile.all[0], app: delegate)
delegate.controllers = [gpt, claude] + Profile.all.dropFirst(2).map { Controller($0, app: delegate) }
let library = delegate.library
let window = SettingsWindow(app: delegate)
window.shown = [gpt, claude]
window.picker.removeAllItems(); window.picker.addItems(withTitles: ["GPT", "Claude"])
window.select(gpt)
delegate.settings = window
let fm = FileManager.default
var checks = 0
func check(_ ok: Bool, _ name: String) {
    if !ok { print("FAIL", name); exit(1) }
    checks += 1
}
let menu = delegate.makeMenu()
let imp = delegate.imports.root
let pos = menu.index(of: imp)
check(pos >= 0 && menu.items[pos + 1] === delegate.imports.removal && menu.items[pos + 2].title == "设置窗口…", "root order")
check(imp.title == "自定义导入…" && imp.submenu == nil && imp.isEnabled, "direct import")
check(imp.target === delegate.imports && imp.action.map { delegate.imports.responds(to: $0) } == true, "import action")
check(delegate.imports.removal.isHidden, "hide deletion when empty")
check(!gpt.submenu.items.contains { $0.title.contains("导入") }, "one entry")
check(claude.introItem?.submenu == nil && claude.loopItem?.submenu == nil, "single choice")
_ = Config.load(gpt.p) // restore profile defaults after initializing Claude
let legacy = try JSONDecoder().decode(Config.self, from: Data(#"{"animation":"sword"}"#.utf8))
check(legacy.loopAnimation == "sword", "legacy settings")
let bad = root.appendingPathComponent("bad.mp4")
try Data("not a movie".utf8).write(to: bad)
check((try? ImportSource(bad)) == nil, "bad movie")
check(buildTimeline(intro: bad, loop: background, repeats: 1) == nil, "bad timeline")
let link = root.appendingPathComponent("link.mp4")
try fm.createSymbolicLink(at: link, withDestinationURL: opening)
check((try? ImportSource(link)) == nil, "symlink")
try fm.createDirectory(at: MediaLibrary.folder, withIntermediateDirectories: true)
func add(_ url: URL) throws -> LibraryItem {
    let source = try ImportSource(url)
    let item = library.newItem(source)
    try source.save(to: item.url, crop: Crop16(size: source.size))
    try delegate.changeLibrary { try library.add(item) }
    delegate.imports.refresh()
    return item
}
let first = try add(opening)
check(imp.submenu == nil && imp.isEnabled && imp.action != nil, "direct import with existing media")
let removal = delegate.imports.removal
check(!removal.isHidden && removal.submenu?.items.first?.representedObject as? UUID == first.id, "delete by id")
check(first.url != opening, "private copy")
for controller in delegate.controllers {
    for slot in [false, true] {
        let sub = slot ? controller.loopItem?.submenu : controller.introItem?.submenu
        check(sub?.item(withTitle: first.title) != nil && controller.selected(slot) == nil, "available without switching " + controller.p.key)
    }
}
check(window.loopAnimPicker.itemTitles.contains("循环：" + first.title), "settings updated on import")
gpt.chooseAnimation(first.id.uuidString, loop: false)
claude.chooseAnimation(first.id.uuidString, loop: false)
gpt.chooseAnimation(first.id.uuidString, loop: true)
check(gpt.introURL == first.url && claude.introURL == first.url && gpt.loopURL == first.url, "shared across apps and slots")
check(buildTimeline(intro: first.url, loop: first.url, repeats: 2, muteLoop: true) != nil, "same video timeline")
let second = try add(opening), loop = try add(background)
check(first.title != second.title && first.id != second.id, "duplicate titles")
check(gpt.selected(true)?.id == first.id && gpt.selected(false)?.id == first.id, "import leaves choices alone")
gpt.chooseAnimation(second.id.uuidString, loop: false)
gpt.chooseAnimation(loop.id.uuidString, loop: true)
check(gpt.options(loop: false).map(\.title) == ["龙娘塔罗", "龙娘拔剑", loop.title, second.title, first.title], "multiple intros")
check(gpt.selected(false)?.id == second.id && gpt.selected(true)?.id == loop.id, "independent slots")
check(claude.selected(false)?.id == first.id && claude.selected(true) == nil, "other app unchanged")
gpt.chooseAnimation("sword", loop: false)
check(gpt.selected(false) == nil && gpt.selected(true)?.id == loop.id && first.available && second.available, "built-in keeps files")
let entry = gpt.animItems.first { ($0.representedObject as? String) == "intro:" + first.id.uuidString }!
gpt.pickAnimation(entry)
check(gpt.introURL == first.url && entry.state == .on && gpt.loopURL == loop.url, "native menu mix")
check(window.animPicker.titleOfSelectedItem == "开屏：" + first.title, "settings synchronized")
let restored = MediaLibrary()
check(restored.current("gpt", loop: true)?.id == loop.id && restored.current("gpt", loop: false)?.id == first.id, "persist")
claude.chooseAnimation("tarot", loop: false)
check(claude.selected(false) == nil && claude.introItem?.submenu != nil && gpt.selected(false)?.id == first.id, "switch one app back")
let tl = buildTimeline(intro: first.url, loop: loop.url, repeats: 2, muteLoop: true)!
let gen = AVAssetImageGenerator(asset: tl.asset)
for t in [0.4, tl.loopStart.seconds + 0.4] {
    check((try? gen.copyCGImage(at: CMTime(seconds: t, preferredTimescale: 600), actualTime: nil)) != nil, "decode timeline")
}
check((tl.asset.tracks(withMediaType: .audio).first?.timeRange.end.seconds ?? 0) <= tl.loopStart.seconds + 0.01, "silent loop")
var wide = Crop16(size: CGSize(width: 2400, height: 900))
wide.drag(CGPoint(x: 10000, y: 0), frameWidth: 576)
check(wide.rect.minX == 0 && wide.rect.width == 1600, "left edge")
wide.drag(CGPoint(x: -10000, y: 0), frameWidth: 576)
check(wide.rect.maxX == 2400, "right edge")
wide.zoom = 2; wide.clamp()
check(wide.rect.width == 800 && wide.rect.height == 450, "zoom")
check(!Crop16(size: CGSize(width: 1920,height:1080)).needsCrop, "16:9 bypass")
let context = CGContext(data: nil, width: 320, height: 480, bitsPerComponent: 8, bytesPerRow: 0,
                        space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
context.setFillColor(NSColor.red.cgColor); context.fill(CGRect(x: 0, y: 240, width: 320, height: 240))
context.setFillColor(NSColor.blue.cgColor); context.fill(CGRect(x: 0, y: 0, width: 320, height: 240))
let png = root.appendingPathComponent("测试.png")
try NSBitmapImageRep(cgImage: context.makeImage()!).representation(using: .png, properties: [:])!.write(to: png)
let photo = try add(png)
check(!library.choices(loop: false).contains { $0.id == photo.id }, "still only in backgrounds")
gpt.chooseAnimation(photo.id.uuidString, loop: true)
check(gpt.playbackConfig.staticBackground && !gpt.staticItem.isEnabled, "image as background")
gpt.chooseAnimation(loop.id.uuidString, loop:true)
check(!gpt.playbackConfig.staticBackground && gpt.loopURL == loop.url, "return to movie")
check(photo.available, "previous photo kept")
for filename in ["测试.png","portrait.mp4","rotated.mp4"] {
    let url = root.appendingPathComponent(filename)
    if !fm.fileExists(atPath: url.path) { print("Skipped fixture", filename); continue }
    let source = try ImportSource(url)
    let dialog = CropDialog(source)
    check(dialog.canvas.aperture.width * 9 == dialog.canvas.aperture.height * 16, "mask ratio")
    var crop = Crop16(size: source.size)
    check(crop.needsCrop, "crop required")
    if filename == "rotated.mp4" { check(source.size.width == 480, "orientation") }
    for top in [true, false] {
        crop.drag(CGPoint(x: 0, y: top ? 2000 : -2000), frameWidth: 576)
        let out = root.appendingPathComponent(UUID().uuidString + (source.isImage ? ".png" : ".mp4"))
        try source.save(to: out, crop: crop)
        let result = try ImportSource(out)
        check(!Crop16(size: result.size).needsCrop, "export ratio")
        if let video = result.video { check(!video.tracks(withMediaType:.audio).isEmpty, "retain audio") }
        if filename != "rotated.mp4" {
            let b = NSBitmapImageRep(cgImage: result.preview)
            let color = b.colorAt(x: b.pixelsWide/2, y:b.pixelsHigh/2)!.usingColorSpace(.deviceRGB)!
            check(top ? color.redComponent > 0.8 : color.blueComponent > 0.8, "crop position " + filename)
        }
    }
}
let dialog = DeleteMediaDialog(first)
check(dialog.confirm.frame.minX > dialog.cancel.frame.maxX && dialog.confirm.frame.maxY < 50, "bottom right")
check(dialog.confirm.keyEquivalent.isEmpty && dialog.cancel.keyEquivalent == "\u{1b}", "no default deletion")
try library.remove(first.id, confirmed:false, playing:[])
check(first.available && library.current("gpt",loop:false)?.id == first.id, "cancel safe")
try delegate.changeLibrary { try library.remove(first.id,confirmed:true,playing:[first.url]) }
check(gpt.selected(false) == nil && gpt.config.animation == "sword" && first.available, "fallback while still playing")
try library.collect(playing: [])
check(!first.available && second.available && photo.available && loop.available, "only removed chosen copy")
check(fm.fileExists(atPath: opening.path) && fm.fileExists(atPath: background.path), "source untouched")
let oldRecords = [second, loop].enumerated().map { n, item -> [String: Any] in
    ["id": item.id.uuidString, "title": "同名", "loop": n == 1, "image": false, "apps": ["gpt"], "selected": ["gpt"]]
}
try JSONSerialization.data(withJSONObject: oldRecords).write(to: MediaLibrary.index)
let migrated = MediaLibrary()
check(migrated.current("gpt", loop: false)?.id == second.id && migrated.current("gpt", loop: true)?.id == loop.id, "legacy selections")
check(Set(migrated.choices(loop: false).map(\.title)).count == 2, "legacy titles disambiguated")
try migrated.select(second.id, for: "claude", loop: true)
check(MediaLibrary().current("claude", loop: true)?.id == second.id && MediaLibrary().current("gpt", loop: false)?.id == second.id, "legacy save and reload")
try Data("broken".utf8).write(to: MediaLibrary.index)
let broken = MediaLibrary()
check(broken.unreadable && (try? broken.add(second)) == nil && second.available, "fail closed on bad catalog")
// 临时状态栏图标，模拟已经查到新版和检查途中关闭自动检查。
delegate.statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
delegate.statusItem.isVisible = false
let star = NSImage(systemSymbolName: "sparkles", accessibilityDescription: nil)!
delegate.statusItem.button!.image = star
delegate.autoCheckUpdates = true
delegate.refreshUpdateItems()
check(delegate.statusItem.button!.image === star, "no update, plain star")
let newer = Release(tag: "aio-v9.0", version: [9,0], assetURL: opening, assetSize: 0, sha256: "")
delegate.availableRelease = newer
delegate.refreshUpdateItems()
check(delegate.statusItem.button!.image != nil && delegate.statusItem.button!.image !== star, "update dot")
delegate.toggleAutoCheck()
check(delegate.statusItem.button!.image === star, "turning off removes dot")
check(delegate.checkUpdateItem.title == "更新到 9.0…" && delegate.checkUpdateItem.isEnabled, "manual update remains")
delegate.availableRelease = nil
delegate.refreshUpdateItems()
delegate.availableRelease = newer
delegate.refreshUpdateItems()
check(delegate.statusItem.button!.image === star, "late result while disabled")
delegate.autoCheckUpdates = true
delegate.refreshUpdateItems()
check(delegate.statusItem.button!.image !== star, "turning on restores dot")
NSStatusBar.system.removeStatusItem(delegate.statusItem)
let agy = delegate.controllers.first { $0.p.key == "antigravity" }!
check(agy.options(loop:false).contains { $0.key == "moon" } && !agy.options(loop:true).contains { $0.key == "moon" }, "moon only offered as intro")
agy.chooseAnimation("moon",loop:false)
check(agy.introURL.lastPathComponent == "intro_moon.mov" && hasAlphaChannel(agy.introURL), "bundled moon alpha")
check(Config.load(agy.p).animation == "moon" && agy.config.loopAnimation != "moon", "moon persistence")
agy.buildSubmenu()
agy.refreshMenu()
check(agy.introItem?.title == "播放开屏动画：月下舞剑", "built-in moon active label")
for c in [agy, delegate.controllers.first(where: { $0.p.key == "gemini" })!] {
    c.buildSubmenu()
    let originalIntro = c.introURL
    check(c.options(loop:true).filter { $0.title == "月下舞剑" }.map(\.key) == ["moon-loop"], "one moon background")
    check(c.options(loop:false).filter { $0.title == "月下舞剑" }.map(\.key) == ["moon"], "one moon intro")
    c.chooseAnimation("moon-loop",loop:true)
    check(c.loopURL.lastPathComponent == "loop_moon.mp4" && c.introURL == originalIntro, "moon background only")
    check(c.loopItem?.title == "保留循环背景：月下舞剑", "moon background menu label")
    check(Config.load(c.p).loopAnimation == "moon-loop", "moon background persists")
    c.chooseAnimation("moon", loop:true)
    c.chooseAnimation("moon-loop", loop:false)
    check(c.loopURL == c.p.moonLoop && c.introURL == originalIntro, "reject reversed slots")
    var corrupt = c.config
    corrupt.animation = "moon-loop"; corrupt.loopAnimation = "moon"
    try corrupt.write(c.p.key)
    let clean = Config.load(c.p)
    check(clean.animation == "tarot" && clean.loopAnimation == "tarot", "reject reversed keys after reload")
    c.chooseAnimation("tarot",loop:true)
    check(c.loopURL.lastPathComponent == "loop.mp4" && c.introURL == originalIntro, "restore twin swords independently")
}
let dance = LibraryItem(id:UUID(), title:"月下舞剑", image:false, introApps:["antigravity"],
                        backgroundApps:["antigravity"], alphaMovie:true, introOnly:true)
try Data([1]).write(to:dance.url)
try library.add(dance)
check(agy.options(loop:false).contains { $0.title == "月下舞剑（导入）" }, "distinguish imported moon from built-in")
let twinURL = root.appendingPathComponent("双剑.mp4")
try fm.copyItem(at: background, to: twinURL)
let twinSource = try ImportSource(twinURL)
check(library.newItem(twinSource).title != "双剑", "reserve built-in name")
agy.buildSubmenu()
agy.refreshMenu()
check(agy.options(loop:false).first?.title == "双剑", "Antigravity original title")
check(agy.introItem?.title == "播放开屏动画：月下舞剑（导入）", "imported moon active label")
check(agy.selected(true)?.id != dance.id, "ignore stale intro-only loop")
check(!agy.options(loop:true).contains { $0.key == dance.id.uuidString }, "no intro in loop options")
check(!agy.animItems.contains { $0.representedObject as? String == "loop:" + dance.id.uuidString }, "no intro in background menu")
do {
    try library.select(dance.id,for:"antigravity",loop:true)
    check(false,"reject intro as loop")
} catch ImportFailure.file { check(true,"reject intro as loop") }
agy.chooseAnimation("tarot",loop:false)
check(agy.introItem?.title == "播放开屏动画：双剑", "Antigravity original active label")
check(library.choices(loop:true).contains { $0.id == loop.id }, "normal videos still allowed")
let gemini = delegate.controllers.first { $0.p.key == "gemini" }!
check(gemini.p.menuTitle == "Gemini" && agy.p.menuTitle == "Antigravity", "distinct app names")
check(gemini.p.bundleID == "com.google.GeminiMacOS" && gemini.p.legacyDir == nil, "Gemini fresh configuration")
check(Set(delegate.controllers.map { $0.session.key }).count == 5, "independent background sessions")
check(gemini.introURL == agy.introURL && gemini.loopURL == agy.loopURL, "shared original assets")
gemini.buildSubmenu()
gemini.chooseAnimation("moon", loop:false)
gemini.refreshMenu()
check(gemini.introItem?.title == "播放开屏动画：月下舞剑", "Gemini moon menu")
check(gemini.introURL == agy.p.moonIntro && hasAlphaChannel(gemini.introURL), "Gemini alpha intro")
check(Config.load(gemini.p).animation == "moon" && Config.load(agy.p).animation == "tarot", "independent persistence")
check(!gemini.options(loop:true).contains { $0.key == "moon" }, "Gemini moon intro only")
gemini.chooseAnimation("tarot", loop:false)
check(gemini.introURL.lastPathComponent == "intro.mp4" && gemini.originalTitle == "双剑", "Gemini back to original")

// CGWindowList 使用屏幕坐标。用真正的 AppKit 子窗检查跟随、星标和弹窗避让。
let host = NSWindow(contentRect: NSRect(x:80,y:80,width:760,height:480), styleMask:.borderless, backing:.buffered, defer:false)
host.ignoresMouseEvents = true
host.alphaValue = 0.02
host.orderFrontRegardless()
func panel(_ width: CGFloat, _ height: CGFloat, _ offset: CGFloat) -> NSWindow {
    let rect = NSRect(x:host.frame.midX-width/2, y:host.frame.maxY-height-offset, width:width, height:height)
    let w = NSWindow(contentRect:rect, styleMask:.borderless, backing:.buffered, defer:false)
    w.ignoresMouseEvents = true
    host.addChildWindow(w, ordered:.above)
    return w
}
func dialog(_ p: Profile) -> Bool? {
    RunLoop.main.run(until:Date().addingTimeInterval(0.1))
    return findTargetWindow(pid:getpid(), preferred:host.windowNumber, allowSwitch:false, exactTarget:true, profile:p)?.ownDialogAbove
}
func dismiss(_ w:NSWindow) { host.removeChildWindow(w); w.orderOut(nil) }
let glowPanel = panel(166,118,0), starPanel = panel(92,69,0)
check(dialog(gemini.p) == false, "Gemini star and glow")
check(dialog(agy.p) == true, "no exception for Antigravity")
for (w,h,y) in [(200,140,150),(200,140,0),(166,118,170),(92,69,170),(420,260,0)] {
    let popup = panel(CGFloat(w),CGFloat(h),CGFloat(y))
    check(dialog(gemini.p) == true, "protect popup \(w)x\(h) offset \(y)")
    dismiss(popup)
}
dismiss(starPanel); dismiss(glowPanel); host.orderOut(nil)
// 双层合成容器与透明开屏通道检测
let pv = PlayerView(frame: NSRect(x: 0, y: 0, width: 320, height: 180), radius: 17)
check(pv.backgroundLayer.allowsGroupOpacity, "background container group opacity")
check(pv.backgroundLayer.superlayer === pv.layer && pv.playerLayer.superlayer === pv.backgroundLayer, "playerLayer inside backgroundLayer")
check(!hasAlphaChannel(opening) && !hasAlphaChannel(dance.url), "non-alpha videos rejected")
// 直接验证发行包使用的 HEVC 透明素材，不依赖测试机器具备透明视频编码器。
let alphaMov = agy.p.moonIntro!
do {
    check(hasAlphaChannel(alphaMov), "detect hevcWithAlpha mov")
    let loopOnly = buildTimeline(intro: nil, loop: background, repeats: 1, muteLoop: true)!
    var alphaCfg = Config()
    alphaCfg.loopBackground = true
    alphaCfg.residualAlpha = 0.35
    let target = TargetWindow(number: 999_999, cocoaFrame: NSRect(x: 0, y: 0, width: 320, height: 180),
                              coveredByOtherApp: false, fullyCovered: false, overlayNeedsOrdering: false,
                              ownDialogAbove: false, ownDialogNumber: nil, lowestCoverNumber: nil, overlayFrame: nil)
    let show = Show(pid: getpid(), target: target, initiallyOnScreen: false, config: alphaCfg, withIntro: true,
                    timeline: loopOnly, introURL: alphaMov, customIntro: true, cornerRadius: 17) { _ in }
    let sublayers = show.playerView.layer?.sublayers ?? []
    let bgIdx = sublayers.firstIndex { $0 === show.playerView.backgroundLayer } ?? -1
    let introIdx = sublayers.firstIndex { $0 === show.introLayer } ?? -1
    check(show.alphaIntro && show.introPlayer != nil && show.introLayer != nil, "alphaIntro dual player created")
    check(bgIdx >= 0 && introIdx > bgIdx, "introLayer ordered above backgroundLayer")
    check(show.overlay.alphaValue == 1 && show.playerView.backgroundLayer.opacity == 0, "hidden bg until intro ready")
    check(show.player.volume == 0 && show.timeline.loopStart == .zero, "loop player muted and loop-only timeline")
    show.teardown()
    check(show.introLayer == nil && show.introPlayer == nil && show.phase == .done, "alphaIntro teardown cleans up")
}
print("Media checks passed", checks)
