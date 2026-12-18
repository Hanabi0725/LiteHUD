using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LiteHUD
{
    public sealed class OverlayWindow : Form
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const int WM_HOTKEY = 0x0312;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;

        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_NOREPEAT = 0x4000;

        private const int HOTKEY_TOGGLE_VISIBLE = 9001;
        private const int HOTKEY_TOGGLE_LAYOUT = 9002;
        private const int HOTKEY_TOGGLE_LOCK = 9003;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;
        private const uint ULW_ALPHA = 0x02;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
            public POINT(int x, int y) { this.x = x; this.y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly HudConfig _cfg;
        private readonly NvmlMonitor _nvml;
        private readonly EtwFpsMonitor _fps;
        private readonly SystemMonitor _sys;
        private readonly OverlayRenderer _renderer;
        private readonly Timer _sampleTimer;
        private readonly Timer _topmostTimer;

        private NotifyIcon _trayIcon;
        private Icon _generatedIcon;
        private IntPtr _generatedIconHandle;

        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartForm;
        private HudSnapshot _lastSnap;

        private ToolStripMenuItem _miVisible;
        private ToolStripMenuItem _miLock;
        private ToolStripMenuItem _miVertical;
        private ToolStripMenuItem _miHorizontal;
        private ToolStripMenuItem _miGraph;
        private ToolStripMenuItem _miGpuDetails;
        private ToolStripMenuItem _miCpuRam;
        private ToolStripMenuItem _miProcName;
        private ToolStripMenuItem _miRateMenu;
        private ToolStripMenuItem _miAutostart;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                if (_cfg != null && _cfg.ClickThrough)
                    cp.ExStyle |= WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public OverlayWindow(HudConfig cfg, NvmlMonitor nvml, EtwFpsMonitor fps, SystemMonitor sys)
        {
            _cfg = cfg;
            _nvml = nvml;
            _fps = fps;
            _sys = sys;
            _renderer = new OverlayRenderer();

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Location = new Point(_cfg.PosX, _cfg.PosY);
            Size = new Size(280, 96);

            MouseDown += OnOverlayMouseDown;
            MouseMove += OnOverlayMouseMove;
            MouseUp += OnOverlayMouseUp;
            DoubleClick += OnOverlayDoubleClick;

            InitTrayIcon();

            _sampleTimer = new Timer();
            _sampleTimer.Interval = _cfg.RefreshMs;
            _sampleTimer.Tick += OnSampleTick;

            _topmostTimer = new Timer();
            _topmostTimer.Interval = 1500;
            _topmostTimer.Tick += OnTopmostTick;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyClickThroughStyle();
            RegisterHotKey(Handle, HOTKEY_TOGGLE_VISIBLE, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.O);
            RegisterHotKey(Handle, HOTKEY_TOGGLE_LAYOUT, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.L);
            RegisterHotKey(Handle, HOTKEY_TOGGLE_LOCK, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.M);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_cfg.Visible) Hide();
            RefreshNow();
            _sampleTimer.Start();
            _topmostTimer.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_TOGGLE_VISIBLE) ToggleVisible();
                else if (id == HOTKEY_TOGGLE_LAYOUT) ToggleLayout();
                else if (id == HOTKEY_TOGGLE_LOCK) ToggleLock();
                return;
            }
            base.WndProc(ref m);
        }

        private void OnSampleTick(object sender, EventArgs e)
        {
            if (_cfg.Visible) RefreshNow();
        }

        private void OnTopmostTick(object sender, EventArgs e)
        {
            if (_cfg.Visible && IsHandleCreated)
            {
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        private float GetDpiScale()
        {
            try
            {
                uint dpi = GetDpiForWindow(Handle);
                if (dpi >= 96 && dpi <= 384) return dpi / 96.0f;
            }
            catch
            {
            }
            return 1.0f;
        }

        private void RefreshNow()
        {
            _lastSnap.Fps = _fps.Sample();
            _lastSnap.Gpu = _nvml.Sample();
            if (_cfg.ShowCpuRam) _lastSnap.Sys = _sys.Sample();
            RedrawFromLastSnapshot();
        }

        private void RedrawFromLastSnapshot()
        {
            if (!IsHandleCreated) return;
            using (Bitmap bmp = _renderer.Render(_lastSnap, _cfg, GetDpiScale()))
            {
                ApplyBitmapToLayeredWindow(bmp);
            }
        }

        private void ApplyBitmapToLayeredWindow(Bitmap bmp)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                SIZE size = new SIZE(bmp.Width, bmp.Height);
                POINT pointSource = new POINT(0, 0);
                POINT topPos = new POINT(_cfg.PosX, _cfg.PosY);

                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = AC_SRC_ALPHA;

                UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memDc, ref pointSource, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ApplyClickThroughStyle()
        {
            if (!IsHandleCreated) return;
            int ex = GetWindowLong(Handle, GWL_EXSTYLE);
            ex |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if (_cfg.ClickThrough) ex |= WS_EX_TRANSPARENT;
            else ex &= ~WS_EX_TRANSPARENT;
            SetWindowLong(Handle, GWL_EXSTYLE, ex);
            Cursor = _cfg.ClickThrough ? Cursors.Default : Cursors.SizeAll;
        }

        private void OnOverlayMouseDown(object sender, MouseEventArgs e)
        {
            if (_cfg.ClickThrough || e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragStartMouse = Cursor.Position;
            _dragStartForm = new Point(_cfg.PosX, _cfg.PosY);
        }

        private void OnOverlayMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Point cur = Cursor.Position;
            _cfg.PosX = _dragStartForm.X + (cur.X - _dragStartMouse.X);
            _cfg.PosY = _dragStartForm.Y + (cur.Y - _dragStartMouse.Y);
            Location = new Point(_cfg.PosX, _cfg.PosY);
            RedrawFromLastSnapshot();
        }

        private void OnOverlayMouseUp(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                _cfg.Save();
            }
        }

        private void OnOverlayDoubleClick(object sender, EventArgs e)
        {
            if (!_cfg.ClickThrough) ToggleLock();
        }

        private void InitTrayIcon()
        {
            _generatedIcon = CreateTrayIcon();
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _generatedIcon;
            _trayIcon.Text = "LiteHUD";
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { ToggleVisible(); };

            ContextMenuStrip menu = new ContextMenuStrip();

            _miVisible = new ToolStripMenuItem("显示悬浮窗  (Ctrl+Shift+O)");
            _miVisible.Click += delegate { ToggleVisible(); };
            menu.Items.Add(_miVisible);

            _miLock = new ToolStripMenuItem("锁定鼠标穿透  (Ctrl+Shift+M)");
            _miLock.Click += delegate { ToggleLock(); };
            menu.Items.Add(_miLock);

            menu.Items.Add(new ToolStripSeparator());

            // Functional layout switch
            ToolStripMenuItem miLayout = new ToolStripMenuItem("排列方式  (Ctrl+Shift+L)");
            _miVertical = new ToolStripMenuItem("左上角竖排");
            _miVertical.Click += delegate { SetLayout(LayoutMode.Vertical); };
            _miHorizontal = new ToolStripMenuItem("顶部单行横排");
            _miHorizontal.Click += delegate { SetLayout(LayoutMode.Horizontal); };
            miLayout.DropDownItems.Add(_miVertical);
            miLayout.DropDownItems.Add(_miHorizontal);
            menu.Items.Add(miLayout);

            // Functional metric toggles
            ToolStripMenuItem miDisplay = new ToolStripMenuItem("监控数据项");
            _miGpuDetails = new ToolStripMenuItem("GPU 功耗 / 频率 / 风扇");
            _miGpuDetails.Click += delegate { _cfg.ShowGpuDetails = !_cfg.ShowGpuDetails; SaveAndSync(); };
            _miCpuRam = new ToolStripMenuItem("CPU 占用 / 内存占用");
            _miCpuRam.Click += delegate { _cfg.ShowCpuRam = !_cfg.ShowCpuRam; SaveAndSync(); };
            _miGraph = new ToolStripMenuItem("帧时间曲线");
            _miGraph.Click += delegate { _cfg.ShowGraph = !_cfg.ShowGraph; SaveAndSync(); };
            _miProcName = new ToolStripMenuItem("当前监控进程名");
            _miProcName.Click += delegate { _cfg.ShowProcessName = !_cfg.ShowProcessName; SaveAndSync(); };
            miDisplay.DropDownItems.Add(_miGpuDetails);
            miDisplay.DropDownItems.Add(_miCpuRam);
            miDisplay.DropDownItems.Add(_miGraph);
            miDisplay.DropDownItems.Add(_miProcName);
            menu.Items.Add(miDisplay);

            // Refresh rate
            _miRateMenu = new ToolStripMenuItem("刷新频率");
            AddRateChoice(_miRateMenu, "250 ms（极速）", 250);
            AddRateChoice(_miRateMenu, "500 ms（均衡）", 500);
            AddRateChoice(_miRateMenu, "1000 ms（省电）", 1000);
            menu.Items.Add(_miRateMenu);

            ToolStripMenuItem miResetPos = new ToolStripMenuItem("重置位置到左上角");
            miResetPos.Click += delegate
            {
                _cfg.PosX = 16;
                _cfg.PosY = 14;
                Location = new Point(_cfg.PosX, _cfg.PosY);
                SaveAndSync();
            };
            menu.Items.Add(miResetPos);

            menu.Items.Add(new ToolStripSeparator());

            _miAutostart = new ToolStripMenuItem("开机自动启动");
            _miAutostart.Click += delegate { ToggleAutostart(); };
            menu.Items.Add(_miAutostart);

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { Close(); };
            menu.Items.Add(miExit);

            menu.Opening += delegate { SyncMenu(); };
            _trayIcon.ContextMenuStrip = menu;
            SyncMenu();
        }

        private void AddRateChoice(ToolStripMenuItem parent, string label, int ms)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Tag = ms;
            item.Click += delegate
            {
                _cfg.RefreshMs = ms;
                _sampleTimer.Interval = ms;
                SaveAndSync();
            };
            parent.DropDownItems.Add(item);
        }

        private void SyncMenu()
        {
            _miVisible.Checked = _cfg.Visible;
            _miLock.Checked = _cfg.ClickThrough;
            _miVertical.Checked = (_cfg.Layout == LayoutMode.Vertical);
            _miHorizontal.Checked = (_cfg.Layout == LayoutMode.Horizontal);
            _miGpuDetails.Checked = _cfg.ShowGpuDetails;
            _miCpuRam.Checked = _cfg.ShowCpuRam;
            _miGraph.Checked = _cfg.ShowGraph;
            _miProcName.Checked = _cfg.ShowProcessName;
            _miAutostart.Checked = IsAutostartEnabled();

            for (int i = 0; i < _miRateMenu.DropDownItems.Count; i++)
            {
                ToolStripMenuItem ri = _miRateMenu.DropDownItems[i] as ToolStripMenuItem;
                if (ri != null && ri.Tag is int) ri.Checked = ((int)ri.Tag == _cfg.RefreshMs);
            }
        }

        private void ToggleVisible()
        {
            _cfg.Visible = !_cfg.Visible;
            if (_cfg.Visible)
            {
                Show();
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                RefreshNow();
            }
            else
            {
                Hide();
            }
            _cfg.Save();
            SyncMenu();
        }

        private void ToggleLayout()
        {
            SetLayout(_cfg.Layout == LayoutMode.Vertical ? LayoutMode.Horizontal : LayoutMode.Vertical);
        }

        private void SetLayout(LayoutMode mode)
        {
            _cfg.Layout = mode;
            SaveAndSync();
        }

        private void ToggleLock()
        {
            _cfg.ClickThrough = !_cfg.ClickThrough;
            ApplyClickThroughStyle();
            SaveAndSync();
        }

        private void SaveAndSync()
        {
            _cfg.Save();
            SyncMenu();
            if (_cfg.Visible) RefreshNow();
        }

        private bool IsAutostartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    return key != null && key.GetValue("LiteHUD") != null;
                }
            }
            catch
            {
                return false;
            }
        }

        private void ToggleAutostart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (key.GetValue("LiteHUD") != null)
                        key.DeleteValue("LiteHUD", false);
                    else
                        key.SetValue("LiteHUD", "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch
            {
            }
            SyncMenu();
        }

        private Icon CreateTrayIcon()
        {
            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) return exeIcon;
            }
            catch
            {
            }

            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(245, 24, 24, 26)))
                using (Pen border = new Pen(Color.FromArgb(230, 210, 210, 215), 2.0f))
                {
                    g.FillEllipse(bg, 2, 2, 28, 28);
                    g.DrawEllipse(border, 2, 2, 28, 28);
                }

                PointF[] wave = new PointF[]
                {
                    new PointF(6, 18),
                    new PointF(11, 18),
                    new PointF(14, 10),
                    new PointF(18, 22),
                    new PointF(21, 15),
                    new PointF(26, 15)
                };
                using (Pen wp = new Pen(Color.FromArgb(255, 250, 250, 252), 2.1f))
                {
                    wp.LineJoin = LineJoin.Round;
                    wp.StartCap = LineCap.Round;
                    wp.EndCap = LineCap.Round;
                    g.DrawLines(wp, wave);
                }

                _generatedIconHandle = bmp.GetHicon();
                return Icon.FromHandle(_generatedIconHandle);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_sampleTimer != null) { _sampleTimer.Stop(); _sampleTimer.Dispose(); }
                if (_topmostTimer != null) { _topmostTimer.Stop(); _topmostTimer.Dispose(); }
                if (IsHandleCreated)
                {
                    UnregisterHotKey(Handle, HOTKEY_TOGGLE_VISIBLE);
                    UnregisterHotKey(Handle, HOTKEY_TOGGLE_LAYOUT);
                    UnregisterHotKey(Handle, HOTKEY_TOGGLE_LOCK);
                }
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
                if (_generatedIcon != null) _generatedIcon.Dispose();
                if (_generatedIconHandle != IntPtr.Zero)
                {
                    DestroyIcon(_generatedIconHandle);
                    _generatedIconHandle = IntPtr.Zero;
                }
            }
            base.Dispose(disposing);
        }
    }
}
