using System.Collections.Generic;

namespace AIBootAnimations.Settings
{
    /// 一场播放实际用到的参数：由四个应用共用的设置 + 这个应用自己的动画参数拼出来
    public class Config
    {
        public bool PlayIntro = true;
        public bool LoopBackground = true;
        public bool StaticBackground; // 静态背景：开屏放完后停在开屏最后一帧，不放循环视频（播放器全关，不解码）
        public double FadeStartSeconds;
        public double FadeDurationSeconds = 1.2;
        public double ResidualAlpha = 0.1;
        public double IntroVolume = 0;
        public bool ShowSubtitles;
        public double SubtitleFadeSeconds = 0.5;
        public double SubtitleWidthRatio = 0.6;
        public List<Subtitle> Subtitles = new List<Subtitle>();
        public bool ContrastOn = true; // 循环背景去背景 + 调色；false = 原版的普通半透明
        public bool ContrastLight = true; // true 按浅色界面调色，false 按深色界面调色
    }
}
