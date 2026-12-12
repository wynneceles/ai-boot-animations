using System.Collections.Generic;

namespace AIBootAnimations.Settings
{
    /// 每个应用自己的部分：开关，以及和动画本身绑定的参数（字段名和原版 config.json 一样）
    public class AppSettings
    {
        public bool Enabled = true;
        public double FadeStartSeconds;
        public double FadeDurationSeconds = 1.2;
        public bool ShowSubtitles;
        public double SubtitleFadeSeconds = 0.5;
        public double SubtitleWidthRatio = 0.6;
        public List<Subtitle> Subtitles;
        // 托盘二级菜单里单独给这个应用调的值；null = 跟着「启动设置」里的总设置走
        public bool? PlayIntro;
        public bool? LoopBackground;
        public bool? StaticBackground;
        public double? ResidualAlpha;
        public double? IntroVolume;

        public AppSettings(Profile p)
        {
            FadeStartSeconds = p.FadeStartSeconds;
            ShowSubtitles = p.ShowSubtitles;
            Subtitles = p.MakeSubtitles();
        }
    }
}
