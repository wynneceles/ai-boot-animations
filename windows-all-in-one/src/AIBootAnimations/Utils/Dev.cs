namespace AIBootAnimations.Utils
{
    // ───────────────────────── 开发用参数（排查循环背景卡住）─────────────────────────
    public static class Dev
    {
        public static double LoopCutSec = 0; // --loop-cut 秒：循环段放到这里就提前换播放器，接缝次数成倍增加，几分钟跑完平时几小时的接缝
        public static double StallTestSec = 0; // --stall-test 秒：每隔这么久故意把正在放的播放器暂停，看自愈能不能接回来
        public static int StallMs = 3000; // 画面多久没动算卡住
        public static int StandbyFailEvery = 0; // --standby-fail-test N：每第 N 次换待命播放器时故意给个不存在的文件，测换失败时画面不受影响（#7）
        public static int RecycleEvery = 10; // --recycle-every 圈：每放这么多圈，把后台待命的播放器换成新的（0 = 不换）
        public static double HeartbeatSec = 600; // --heartbeat 秒：循环背景每隔多久往日志里报一次平安
        public static double PerfSec = 0; // --perf-log 秒：每隔这么久往日志里记一次 CPU / 内存（测性能用）
        // auto 依背景适配选择整窗或逐像素透明。--overlay-mode：浮层怎么做。hosted = 系统分层外壳窗口 + 里面嵌 WPF 画面（原样背景）；
        // perpixel = 老的 WPF 逐像素透明窗口（只为对比性能）；opaque = 完全不透明（只为测性能下限，画面不对）
        public static string OverlayMode = "auto";
    }
}
