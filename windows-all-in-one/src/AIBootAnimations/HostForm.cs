using System;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace AIBootAnimations
{
    // ───────────────────────── 一次播放 ─────────────────────────
    /// 浮层的外壳：系统自己的分层窗口，整窗透明度用 SetLayeredWindowAttributes 交给桌面合成器在显卡上混合；
    /// WPF 画面嵌在里面当子窗口，照常用显卡画。
    /// 不直接用 WPF 窗口：WPF 的窗口要半透明只能开逐像素透明（每帧把整块画面拷回内存、CPU 混合，#9 的 CPU 20%+ 就是它），
    /// 自己给 WPF 窗口加分层样式又会被 WPF 当场拿掉
    public class HostForm : WF.Form
    {
        public bool ClickThrough;

        public delegate IntPtr MsgHook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled);
        public MsgHook OnMsg;
        readonly Action<string> log;

        public HostForm(string title, Action<string> log)
        {
            this.log = log;
            FormBorderStyle = WF.FormBorderStyle.None;
            ShowInTaskbar = false;
            BackColor = SD.Color.Black;
            StartPosition = WF.FormStartPosition.Manual;
            Location = new SD.Point(-32000, -32000);
            Size = new SD.Size(10, 10);
            Text = title;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override WF.CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style = unchecked((int)0x80000000) | 0x02000000; // WS_POPUP | WS_CLIPCHILDREN
                cp.ExStyle = (cp.ExStyle | 0x80000 /*LAYERED*/ | 0x80 /*TOOLWINDOW*/ | 0x8000000 /*NOACTIVATE*/ | (ClickThrough ? 0x20 : 0)) & ~0x40000 /*APPWINDOW*/;
                return cp;
            }
        }

        protected override void WndProc(ref WF.Message m)
        {
            if (OnMsg != null)
            {
                bool handled = false;
                try
                {
                    OnMsg(m.HWnd, m.Msg, m.WParam, m.LParam, ref handled);
                }
                catch (Exception ex)
                {
                    log("浮层消息处理出错：" + ex.Message);
                }
            }

            base.WndProc(ref m);
        }
    }
}
