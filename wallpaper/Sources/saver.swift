// AI Wallpaper 屏保。插件随宿主启动、停止，也可在同一个视图里再次开始播放。
import ScreenSaver
import AVFoundation

@objc(AIWallpaperSaverView)
final class AIWallpaperSaverView: ScreenSaverView {
    private var player: AVQueuePlayer?
    private var looper: AVPlayerLooper?
    private var playerLayer: AVPlayerLayer?

    override init?(frame: NSRect, isPreview: Bool) {
        super.init(frame: frame, isPreview: isPreview)
        wantsLayer = true
        layer?.backgroundColor = NSColor.black.cgColor
        animationTimeInterval = 1.0

        // 新系统的屏保宿主有时不会好好结束旧实例，收到「屏保要停了」就自己收摊，免得后台偷偷播放费电
        DistributedNotificationCenter.default().addObserver(
            self, selector: #selector(willStop),
            name: NSNotification.Name("com.apple.screensaver.willstop"), object: nil)
    }

    required init?(coder: NSCoder) { super.init(coder: coder) }

    override func startAnimation() {
        super.startAnimation()
        if player == nil { preparePlayer() }
        player?.play()
    }

    override func stopAnimation() {
        super.stopAnimation()
        releasePlayer()
    }

    override func animateOneFrame() {}

    private func preparePlayer() {
        let bundle = Bundle(for: AIWallpaperSaverView.self)
        if let url = bundle.url(forResource: "loop", withExtension: "mp4") {
            let p = AVQueuePlayer()
            p.isMuted = true
            looper = AVPlayerLooper(player: p, templateItem: AVPlayerItem(url: url))
            let l = AVPlayerLayer(player: p)
            l.videoGravity = .resizeAspectFill
            l.frame = bounds
            l.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
            layer?.addSublayer(l)
            player = p
            playerLayer = l
        }
    }

    @objc private func willStop() { stopAnimation() }

    private func releasePlayer() {
        player?.pause()
        looper?.disableLooping()
        looper = nil
        player?.removeAllItems()
        playerLayer?.removeFromSuperlayer()
        playerLayer = nil
        player = nil
    }

    deinit { DistributedNotificationCenter.default().removeObserver(self) }

    override var hasConfigureSheet: Bool { false }
    override var configureSheet: NSWindow? { nil }
}
