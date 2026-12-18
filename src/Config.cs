using System;
using System.IO;
using System.Text;

namespace LiteHUD
{
    public enum LayoutMode
    {
        Vertical = 0,
        Horizontal = 1
    }

    public class HudConfig
    {
        public int PosX { get; set; }
        public int PosY { get; set; }
        public LayoutMode Layout { get; set; }
        public int RefreshMs { get; set; }
        public bool Visible { get; set; }
        public bool ClickThrough { get; set; }
        public bool ShowGraph { get; set; }
        public bool ShowGpuDetails { get; set; }
        public bool ShowCpuRam { get; set; }
        public bool ShowProcessName { get; set; }

        public HudConfig()
        {
            PosX = 16;
            PosY = 14;
            Layout = LayoutMode.Vertical;
            RefreshMs = 500;
            Visible = true;
            ClickThrough = true;
            ShowGraph = false;
            ShowGpuDetails = true;
            ShowCpuRam = false;
            ShowProcessName = false;
        }

        public static string GetConfigPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LiteHUD.ini");
        }

        public static HudConfig Load()
        {
            HudConfig cfg = new HudConfig();
            string path = GetConfigPath();
            if (!File.Exists(path)) return cfg;

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    int iv;
                    bool bv;

                    if (key == "PosX" && int.TryParse(val, out iv)) cfg.PosX = iv;
                    else if (key == "PosY" && int.TryParse(val, out iv)) cfg.PosY = iv;
                    else if (key == "Layout" && int.TryParse(val, out iv)) cfg.Layout = (iv == 1) ? LayoutMode.Horizontal : LayoutMode.Vertical;
                    else if (key == "RefreshMs" && int.TryParse(val, out iv)) cfg.RefreshMs = Math.Max(150, Math.Min(2000, iv));
                    else if (key == "Visible" && bool.TryParse(val, out bv)) cfg.Visible = bv;
                    else if (key == "ClickThrough" && bool.TryParse(val, out bv)) cfg.ClickThrough = bv;
                    else if (key == "ShowGraph" && bool.TryParse(val, out bv)) cfg.ShowGraph = bv;
                    else if (key == "ShowGpuDetails" && bool.TryParse(val, out bv)) cfg.ShowGpuDetails = bv;
                    else if (key == "ShowCpuRam" && bool.TryParse(val, out bv)) cfg.ShowCpuRam = bv;
                    else if (key == "ShowProcessName" && bool.TryParse(val, out bv)) cfg.ShowProcessName = bv;
                }
            }
            catch
            {
            }

            return cfg;
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# LiteHUD Configuration");
                sb.AppendLine("PosX=" + PosX);
                sb.AppendLine("PosY=" + PosY);
                sb.AppendLine("Layout=" + (int)Layout);
                sb.AppendLine("RefreshMs=" + RefreshMs);
                sb.AppendLine("Visible=" + Visible);
                sb.AppendLine("ClickThrough=" + ClickThrough);
                sb.AppendLine("ShowGraph=" + ShowGraph);
                sb.AppendLine("ShowGpuDetails=" + ShowGpuDetails);
                sb.AppendLine("ShowCpuRam=" + ShowCpuRam);
                sb.AppendLine("ShowProcessName=" + ShowProcessName);
                File.WriteAllText(GetConfigPath(), sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
