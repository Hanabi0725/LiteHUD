using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LiteHUD
{
    internal static class Program
    {
        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                    SetProcessDPIAware();
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\LiteHUD_SingleInstance_v1", out createdNew))
            {
                if (!createdNew) return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                HudConfig cfg = HudConfig.Load();
                using (NvmlMonitor nvml = new NvmlMonitor())
                using (EtwFpsMonitor fps = new EtwFpsMonitor())
                {
                    SystemMonitor sys = new SystemMonitor();
                    fps.Start();
                    using (OverlayWindow win = new OverlayWindow(cfg, nvml, fps, sys))
                    {
                        Application.Run(win);
                    }
                }
            }
        }
    }
}
