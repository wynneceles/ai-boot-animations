using System;
using System.Diagnostics;
using System.Globalization;

namespace AIBootAnimations.Utils
{
    /// 本进程 CPU 占用：两次采样之间用掉的 CPU 时间 ÷ 经过的时间 ÷ 核数，跟任务管理器「CPU」那一列同一个算法
    public sealed class Perf
    {
        TimeSpan lastCpu;
        DateTime lastWall;

        public string Sample()
        {
            try
            {
                using (var p = Process.GetCurrentProcess())
                {
                    var cpu = p.TotalProcessorTime;
                    var now = DateTime.UtcNow;
                    string pct = "";
                    if (lastWall != DateTime.MinValue)
                    {
                        double wall = (now - lastWall).TotalMilliseconds;
                        if (wall > 0) pct = (100.0 * (cpu - lastCpu).TotalMilliseconds / wall / Environment.ProcessorCount).ToString("0.0", CultureInfo.InvariantCulture) + "%";
                    }

                    lastCpu = cpu;
                    lastWall = now;
                    return "CPU " + (pct == "" ? "（首次采样）" : pct)
                        + "，内存 " + (p.WorkingSet64 / 1048576) + "MB（私有 " + (p.PrivateMemorySize64 / 1048576) + "MB），句柄 " + p.HandleCount;
                }
            }
            catch (Exception ex)
            {
                return "性能采样失败：" + ex.Message;
            }
        }
    }
}
