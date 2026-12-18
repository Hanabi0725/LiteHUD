using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace LiteHUD
{
    public struct HudSnapshot
    {
        public FpsMetrics Fps;
        public GpuMetrics Gpu;
        public SystemMetrics Sys;
    }

    public sealed class OverlayRenderer
    {
        // Fixed Apple monochrome palette + 1px delicate hairline dark outline (transparent background)
        private static readonly Color ColHero = Color.FromArgb(255, 255, 255, 255);
        private static readonly Color ColPrimary = Color.FromArgb(255, 242, 242, 245);
        private static readonly Color ColSecondary = Color.FromArgb(255, 214, 214, 218);
        private static readonly Color ColLabel = Color.FromArgb(255, 166, 166, 172);
        private static readonly Color ColEdge = Color.FromArgb(155, 0, 0, 0);
        private static readonly Color ColEdgeDiag = Color.FromArgb(105, 0, 0, 0);
        private static readonly Color ColShadowCore = Color.FromArgb(200, 0, 0, 0);

        private const string FONT_NAME = "Bahnschrift SemiBold";

        private static Font CreateFont(float sizePx)
        {
            try { return new Font(FONT_NAME, sizePx, FontStyle.Regular, GraphicsUnit.Pixel); }
            catch { return new Font("Segoe UI", sizePx, FontStyle.Bold, GraphicsUnit.Pixel); }
        }

        public Bitmap Render(HudSnapshot snap, HudConfig cfg, float dpiScale)
        {
            if (cfg.Layout == LayoutMode.Horizontal)
                return RenderHorizontal(snap, cfg, dpiScale);
            return RenderVertical(snap, cfg, dpiScale);
        }

        private Bitmap RenderVertical(HudSnapshot snap, HudConfig cfg, float s)
        {
            float szFps = 22.0f * s;
            float szVal = 17.5f * s;
            float szLabel = 14.5f * s;
            float szTiny = 12.5f * s;

            float padX = 5 * s;
            float padY = 4 * s;
            float fpsRowH = 28 * s;
            float rowGap = 24 * s;
            float colTagW = 42 * s;
            float gap = 12 * s;
            float kvGap = 5 * s;

            string fpsVal = snap.Fps.HasFrames
                ? Math.Round(snap.Fps.CurrentFps).ToString("0", CultureInfo.InvariantCulture)
                : "--";
            string lowVal = snap.Fps.HasFrames && snap.Fps.OnePercentLowFps > 0.5
                ? Math.Round(snap.Fps.OnePercentLowFps).ToString("0", CultureInfo.InvariantCulture)
                : "--";
            string ftVal = snap.Fps.HasFrames
                ? snap.Fps.FrameTimeMs.ToString("0.0", CultureInfo.InvariantCulture) + "ms"
                : "--ms";

            string gpuLoad = snap.Gpu.Available ? (snap.Gpu.UtilizationGpu + "%") : "--%";
            string gpuTemp = snap.Gpu.Available ? (snap.Gpu.TemperatureC + "°C") : "--°C";
            string gpuPwr = snap.Gpu.Available ? (Math.Round(snap.Gpu.PowerWatts).ToString("0", CultureInfo.InvariantCulture) + "W") : "--W";
            string gpuClk = snap.Gpu.Available ? (snap.Gpu.ClockGraphicsMhz + "MHz") : "--";
            string gpuFan = (snap.Gpu.Available && snap.Gpu.HasFanSpeed) ? (snap.Gpu.FanSpeedPercent + "%") : "--%";
            string vramVal = snap.Gpu.Available && snap.Gpu.VramTotalGb > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0.0}G", snap.Gpu.VramUsedGb, snap.Gpu.VramTotalGb)
                : "--/--G";

            string cpuVal = snap.Sys.CpuUsagePercent + "%";
            string ramVal = string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0.0}G", snap.Sys.RamUsedGb, snap.Sys.RamTotalGb);
            bool showWarn = !snap.Fps.EtwActive && !string.IsNullOrEmpty(snap.Fps.StatusMessage);

            using (Font fFps = CreateFont(szFps))
            using (Font fVal = CreateFont(szVal))
            using (Font fLbl = CreateFont(szLabel))
            using (Font fTiny = new Font("Microsoft YaHei UI", szTiny, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                float maxRowW = 0f;
                using (Bitmap tmp = new Bitmap(1, 1))
                using (Graphics mg = Graphics.FromImage(tmp))
                {
                    ConfigureGraphics(mg);

                    float w1 = colTagW + Measure(mg, fpsVal, fFps) + gap
                        + Measure(mg, "1%", fLbl) + kvGap + Measure(mg, lowVal, fVal) + gap
                        + Measure(mg, ftVal, fVal);
                    if (w1 > maxRowW) maxRowW = w1;

                    float w2 = colTagW + Measure(mg, gpuLoad, fVal) + gap + Measure(mg, gpuTemp, fVal);
                    if (cfg.ShowGpuDetails)
                        w2 += gap + Measure(mg, gpuPwr, fVal) + gap + Measure(mg, gpuClk, fVal);
                    if (w2 > maxRowW) maxRowW = w2;

                    float w3 = colTagW + Measure(mg, vramVal, fVal);
                    if (cfg.ShowGpuDetails)
                        w3 += gap + Measure(mg, "FAN", fLbl) + kvGap + Measure(mg, gpuFan, fVal);
                    if (w3 > maxRowW) maxRowW = w3;

                    if (cfg.ShowCpuRam)
                    {
                        float w4 = colTagW + Measure(mg, cpuVal, fVal) + gap
                            + Measure(mg, "RAM", fLbl) + kvGap + Measure(mg, ramVal, fVal);
                        if (w4 > maxRowW) maxRowW = w4;
                    }

                    if (!cfg.ClickThrough)
                    {
                        float wu = Measure(mg, "拖动定位 · 双击或 Ctrl+Shift+M 锁定", fTiny) + 6 * s;
                        if (wu > maxRowW) maxRowW = wu;
                    }

                    if (showWarn)
                    {
                        float ww = Measure(mg, "!" + snap.Fps.StatusMessage, fTiny);
                        if (ww > maxRowW) maxRowW = ww;
                    }
                }

                float totalH = padY;
                if (!cfg.ClickThrough) totalH += 20 * s;
                if (cfg.ShowProcessName) totalH += 19 * s;
                totalH += fpsRowH;
                if (cfg.ShowGraph) totalH += 26 * s;
                totalH += rowGap * 2; // GPU + MEM
                if (cfg.ShowCpuRam) totalH += rowGap;
                if (showWarn) totalH += 20 * s;
                totalH += padY + 2 * s;

                int width = Math.Max((int)Math.Ceiling(maxRowW + padX * 2 + 6 * s), (int)Math.Round(170 * s));
                int height = Math.Max((int)Math.Ceiling(totalH), (int)Math.Round(60 * s));

                Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    ConfigureGraphics(g);

                    if (!cfg.ClickThrough)
                    {
                        DrawUnlockBorder(g, new RectangleF(1, 1, width - 2, height - 2), 8 * s, s);
                    }

                    float curY = padY;

                    if (!cfg.ClickThrough)
                    {
                        DrawText(g, "拖动定位 · 双击或 Ctrl+Shift+M 锁定", fTiny, ColHero, padX, curY, s);
                        curY += 20 * s;
                    }

                    if (cfg.ShowProcessName)
                    {
                        string proc = string.IsNullOrEmpty(snap.Fps.TargetProcessName) ? "DESKTOP" : snap.Fps.TargetProcessName;
                        if (proc.Length > 24) proc = proc.Substring(0, 23) + "…";
                        DrawText(g, proc.ToUpperInvariant(), fTiny, ColLabel, padX, curY, s);
                        curY += 19 * s;
                    }

                    // Row 1: FPS
                    float x = padX;
                    DrawText(g, "FPS", fLbl, ColLabel, x, curY + 5.5f * s, s);
                    x += colTagW;
                    x += DrawText(g, fpsVal, fFps, snap.Fps.HasFrames ? ColHero : ColLabel, x, curY, s) + gap;
                    x += DrawText(g, "1%", fLbl, ColLabel, x, curY + 5.5f * s, s) + kvGap;
                    x += DrawText(g, lowVal, fVal, ColPrimary, x, curY + 3.2f * s, s) + gap;
                    DrawText(g, ftVal, fVal, ColSecondary, x, curY + 3.2f * s, s);
                    curY += fpsRowH;

                    if (cfg.ShowGraph)
                    {
                        DrawSparkline(g, new RectangleF(padX, curY + 1 * s, width - padX * 2, 20 * s), snap.Fps.FrameTimeHistory, s);
                        curY += 26 * s;
                    }

                    // Row 2: GPU
                    x = padX;
                    DrawText(g, "GPU", fLbl, ColLabel, x, curY + 2.2f * s, s);
                    x += colTagW;
                    x += DrawText(g, gpuLoad, fVal, ColPrimary, x, curY, s) + gap;
                    x += DrawText(g, gpuTemp, fVal, snap.Gpu.Available ? ColHero : ColLabel, x, curY, s);
                    if (cfg.ShowGpuDetails)
                    {
                        x += gap;
                        x += DrawText(g, gpuPwr, fVal, ColPrimary, x, curY, s) + gap;
                        DrawText(g, gpuClk, fVal, ColSecondary, x, curY, s);
                    }
                    curY += rowGap;

                    // Row 3: MEM
                    x = padX;
                    DrawText(g, "MEM", fLbl, ColLabel, x, curY + 2.2f * s, s);
                    x += colTagW;
                    x += DrawText(g, vramVal, fVal, ColPrimary, x, curY, s);
                    if (cfg.ShowGpuDetails)
                    {
                        x += gap;
                        x += DrawText(g, "FAN", fLbl, ColLabel, x, curY + 2.2f * s, s) + kvGap;
                        DrawText(g, gpuFan, fVal, ColSecondary, x, curY, s);
                    }
                    curY += rowGap;

                    // Optional Row 4: CPU & RAM
                    if (cfg.ShowCpuRam)
                    {
                        x = padX;
                        DrawText(g, "CPU", fLbl, ColLabel, x, curY + 2.2f * s, s);
                        x += colTagW;
                        x += DrawText(g, cpuVal, fVal, ColPrimary, x, curY, s) + gap;
                        x += DrawText(g, "RAM", fLbl, ColLabel, x, curY + 2.2f * s, s) + kvGap;
                        DrawText(g, ramVal, fVal, ColPrimary, x, curY, s);
                        curY += rowGap;
                    }

                    if (showWarn)
                    {
                        DrawText(g, "!" + snap.Fps.StatusMessage, fTiny, ColSecondary, padX, curY + 1 * s, s);
                    }
                }

                return bmp;
            }
        }

        private Bitmap RenderHorizontal(HudSnapshot snap, HudConfig cfg, float s)
        {
            float szFps = 20.5f * s;
            float szVal = 17.0f * s;
            float szLabel = 14.0f * s;

            float padX = 6 * s;
            float padY = 4 * s;
            float gap = 12 * s;
            float kvGap = 5 * s;

            string fpsVal = snap.Fps.HasFrames
                ? Math.Round(snap.Fps.CurrentFps).ToString("0", CultureInfo.InvariantCulture)
                : "--";
            string lowVal = snap.Fps.HasFrames && snap.Fps.OnePercentLowFps > 0.5
                ? Math.Round(snap.Fps.OnePercentLowFps).ToString("0", CultureInfo.InvariantCulture)
                : "--";
            string ftVal = snap.Fps.HasFrames
                ? snap.Fps.FrameTimeMs.ToString("0.0", CultureInfo.InvariantCulture) + "ms"
                : "--ms";

            string gpuLoad = snap.Gpu.Available ? (snap.Gpu.UtilizationGpu + "%") : "--%";
            string gpuTemp = snap.Gpu.Available ? (snap.Gpu.TemperatureC + "°C") : "--°C";
            string gpuPwr = snap.Gpu.Available ? (Math.Round(snap.Gpu.PowerWatts).ToString("0", CultureInfo.InvariantCulture) + "W") : "--W";
            string gpuClk = snap.Gpu.Available ? (snap.Gpu.ClockGraphicsMhz + "MHz") : "--";
            string vramVal = snap.Gpu.Available && snap.Gpu.VramTotalGb > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0.0}G", snap.Gpu.VramUsedGb, snap.Gpu.VramTotalGb)
                : "--G";
            string cpuStr = snap.Sys.CpuUsagePercent + "%";
            string ramStr = string.Format(CultureInfo.InvariantCulture, "{0:0.0}G", snap.Sys.RamUsedGb);

            using (Font fFps = CreateFont(szFps))
            using (Font fVal = CreateFont(szVal))
            using (Font fLbl = CreateFont(szLabel))
            {
                float totalW = padX;
                using (Bitmap tmp = new Bitmap(1, 1))
                using (Graphics mg = Graphics.FromImage(tmp))
                {
                    ConfigureGraphics(mg);
                    totalW += Measure(mg, "FPS", fLbl) + kvGap + Measure(mg, fpsVal, fFps) + gap;
                    totalW += Measure(mg, "1%", fLbl) + kvGap + Measure(mg, lowVal, fVal) + gap * 0.8f;
                    totalW += Measure(mg, ftVal, fVal) + gap;

                    if (cfg.ShowGraph) totalW += 58 * s + gap;
                    totalW += 10 * s;

                    totalW += Measure(mg, "GPU", fLbl) + kvGap + Measure(mg, gpuLoad, fVal) + gap * 0.8f;
                    totalW += Measure(mg, gpuTemp, fVal) + gap * 0.8f;
                    if (cfg.ShowGpuDetails)
                    {
                        totalW += Measure(mg, gpuPwr, fVal) + gap * 0.8f;
                        totalW += Measure(mg, gpuClk, fVal) + gap * 0.8f;
                    }
                    totalW += Measure(mg, vramVal, fVal);

                    if (cfg.ShowCpuRam)
                    {
                        totalW += gap + 10 * s;
                        totalW += Measure(mg, "CPU", fLbl) + kvGap + Measure(mg, cpuStr, fVal) + gap * 0.8f;
                        totalW += Measure(mg, "RAM", fLbl) + kvGap + Measure(mg, ramStr, fVal);
                    }
                    totalW += padX + 6 * s;
                }

                int width = Math.Max((int)Math.Ceiling(totalW), (int)Math.Round(240 * s));
                int height = (int)Math.Ceiling(szFps + padY * 2 + 6 * s);

                Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    ConfigureGraphics(g);

                    if (!cfg.ClickThrough)
                    {
                        DrawUnlockBorder(g, new RectangleF(1, 1, width - 2, height - 2), height / 2.0f - 1, s);
                    }

                    float curX = padX;
                    float yFps = (height - fFps.Height) / 2.0f;
                    float yVal = (height - fVal.Height) / 2.0f + 0.5f * s;
                    float yLbl = (height - fLbl.Height) / 2.0f + 1.0f * s;

                    curX += DrawText(g, "FPS", fLbl, ColLabel, curX, yLbl, s) + kvGap;
                    curX += DrawText(g, fpsVal, fFps, snap.Fps.HasFrames ? ColHero : ColLabel, curX, yFps, s) + gap;

                    curX += DrawText(g, "1%", fLbl, ColLabel, curX, yLbl, s) + kvGap;
                    curX += DrawText(g, lowVal, fVal, ColPrimary, curX, yVal, s) + gap * 0.8f;

                    curX += DrawText(g, ftVal, fVal, ColSecondary, curX, yVal, s) + gap;

                    if (cfg.ShowGraph)
                    {
                        DrawSparkline(g, new RectangleF(curX, 6 * s, 58 * s, height - 12 * s), snap.Fps.FrameTimeHistory, s);
                        curX += 58 * s + gap;
                    }

                    DrawDivider(g, curX, 8 * s, height - 8 * s, s);
                    curX += 10 * s;

                    curX += DrawText(g, "GPU", fLbl, ColLabel, curX, yLbl, s) + kvGap;
                    curX += DrawText(g, gpuLoad, fVal, ColPrimary, curX, yVal, s) + gap * 0.8f;
                    curX += DrawText(g, gpuTemp, fVal, snap.Gpu.Available ? ColHero : ColLabel, curX, yVal, s) + gap * 0.8f;

                    if (cfg.ShowGpuDetails)
                    {
                        curX += DrawText(g, gpuPwr, fVal, ColPrimary, curX, yVal, s) + gap * 0.8f;
                        curX += DrawText(g, gpuClk, fVal, ColSecondary, curX, yVal, s) + gap * 0.8f;
                    }

                    curX += DrawText(g, vramVal, fVal, ColPrimary, curX, yVal, s);

                    if (cfg.ShowCpuRam)
                    {
                        curX += gap;
                        DrawDivider(g, curX, 8 * s, height - 8 * s, s);
                        curX += 10 * s;

                        curX += DrawText(g, "CPU", fLbl, ColLabel, curX, yLbl, s) + kvGap;
                        curX += DrawText(g, cpuStr, fVal, ColPrimary, curX, yVal, s) + gap * 0.8f;
                        curX += DrawText(g, "RAM", fLbl, ColLabel, curX, yLbl, s) + kvGap;
                        DrawText(g, ramStr, fVal, ColPrimary, curX, yVal, s);
                    }
                }

                return bmp;
            }
        }

        private static void ConfigureGraphics(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        private static float Measure(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            return g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        private static float DrawText(Graphics g, string text, Font font, Color color, float x, float y, float s)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            StringFormat sf = StringFormat.GenericTypographic;

            float o = Math.Max(0.85f, 0.85f * s);
            float d = Math.Max(0.65f, 0.65f * s);
            using (SolidBrush edge = new SolidBrush(ColEdge))
            using (SolidBrush diag = new SolidBrush(ColEdgeDiag))
            using (SolidBrush fg = new SolidBrush(color))
            {
                g.DrawString(text, font, diag, x - d, y - d, sf);
                g.DrawString(text, font, diag, x + d, y - d, sf);
                g.DrawString(text, font, diag, x - d, y + d, sf);
                g.DrawString(text, font, diag, x + d, y + d, sf);

                g.DrawString(text, font, edge, x - o, y, sf);
                g.DrawString(text, font, edge, x + o, y, sf);
                g.DrawString(text, font, edge, x, y - o, sf);
                g.DrawString(text, font, edge, x, y + o, sf);

                g.DrawString(text, font, fg, x, y, sf);
            }

            return Measure(g, text, font);
        }

        private static void DrawDivider(Graphics g, float x, float y1, float y2, float s)
        {
            using (Pen shadow = new Pen(ColShadowCore, 1.5f * s))
            using (Pen sep = new Pen(Color.FromArgb(145, 255, 255, 255), 1.1f * s))
            {
                g.DrawLine(shadow, x + 1f, y1 + 1f, x + 1f, y2 + 1f);
                g.DrawLine(sep, x, y1, x, y2);
            }
        }

        private static void DrawUnlockBorder(Graphics g, RectangleF rect, float radius, float s)
        {
            using (GraphicsPath path = CreateRoundRect(rect, radius))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(60, 18, 18, 20)))
            using (Pen border = new Pen(Color.FromArgb(200, 240, 240, 245), 1.4f * s))
            {
                border.DashStyle = DashStyle.Dash;
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }
        }

        private static void DrawSparkline(Graphics g, RectangleF rect, float[] history, float s)
        {
            if (history == null || history.Length < 2) return;

            float maxMs = 33.3f;
            for (int i = 0; i < history.Length; i++)
            {
                if (history[i] > maxMs) maxMs = Math.Min(100f, history[i] * 1.15f);
            }

            int n = history.Length;
            PointF[] pts = new PointF[n];
            PointF[] shadowPts = new PointF[n];
            float stepX = (rect.Width - 4 * s) / Math.Max(1, n - 1);
            float usableH = rect.Height - 4 * s;

            for (int i = 0; i < n; i++)
            {
                float v = Math.Max(0.5f, Math.Min(maxMs, history[i]));
                float px = rect.Left + 2 * s + i * stepX;
                float py = rect.Bottom - 2 * s - (v / maxMs) * usableH;
                pts[i] = new PointF(px, py);
                shadowPts[i] = new PointF(px + 1f, py + 1.2f);
            }

            using (Pen sp = new Pen(ColShadowCore, 1.8f * s))
            using (Pen lp = new Pen(ColHero, 1.5f * s))
            {
                sp.LineJoin = LineJoin.Round;
                lp.LineJoin = LineJoin.Round;
                g.DrawLines(sp, shadowPts);
                g.DrawLines(lp, pts);
            }
        }

        private static GraphicsPath CreateRoundRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d < 1f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
