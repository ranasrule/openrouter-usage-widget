// OpenRouter Usage Widget - desktop-pinned tray widget showing "Usage by model"
// Ranges: last 7 days, last 30 days, last 12 months. Resizable when unpinned.
// Built with .NET Framework 4.x csc (no external dependencies).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OpenRouterWidget
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] public static extern int GetWindowLong(IntPtr hWnd, int idx);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] public static extern int SetWindowLong(IntPtr hWnd, int idx, int val);
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr minSize, IntPtr maxSize);
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        public struct POINT { public int X; public int Y; }
    }

    class ModelAgg
    {
        public double Usage, Tokens, Requests;
    }

    class Bucket
    {
        public DateTime Date;
        public Dictionary<string, double> Models = new Dictionary<string, double>();
        public Dictionary<string, ModelAgg> Detail = new Dictionary<string, ModelAgg>();
        public double Total;
        public double TotalTokens;
        public double TotalRequests;
    }

    class Settings
    {
        public string ApiKey;
        public int Left = 100;
        public int Top = 100;
        public bool Pinned = true;
        public bool HasPosition = false;
        public int Width = 760;
        public int Height = 292;
        public string Range = "30d";
        public int RefreshMinutes = 5;
        public double Opacity = 1.0;
        public double BgOpacity = 1.0;   // background-only transparency (chart/text stay opaque)
        public Dictionary<string, string> Colors = new Dictionary<string, string>();   // element colours, hex strings
        public bool Outline = true;   // dark halo behind text for readability

        static string DirPath()
        {
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                if (!string.IsNullOrEmpty(exeDir)) return exeDir;
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenRouterUsageWidget");
        }
        static string FilePath() { return Path.Combine(DirPath(), "settings.json"); }
        static string LegacyPath()
        {
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenRouterUsageWidget"), "settings.json");
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                string f = FilePath();
                bool fromLegacy = false;
                if (!File.Exists(f))
                {
                    string legacy = LegacyPath();
                    if (File.Exists(legacy)) { f = legacy; fromLegacy = true; }
                    else return s;
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                if (d == null) return s;
                if (d.ContainsKey("key") && d["key"] != null)
                {
                    byte[] raw = ProtectedData.Unprotect(Convert.FromBase64String((string)d["key"]), null, DataProtectionScope.CurrentUser);
                    s.ApiKey = Encoding.UTF8.GetString(raw);
                }
                if (d.ContainsKey("left")) s.Left = Convert.ToInt32(d["left"]);
                if (d.ContainsKey("top")) s.Top = Convert.ToInt32(d["top"]);
                if (d.ContainsKey("pinned")) s.Pinned = Convert.ToBoolean(d["pinned"]);
                if (d.ContainsKey("hasPosition")) s.HasPosition = Convert.ToBoolean(d["hasPosition"]);
                if (d.ContainsKey("width")) s.Width = Convert.ToInt32(d["width"]);
                if (d.ContainsKey("height")) s.Height = Convert.ToInt32(d["height"]);
                if (d.ContainsKey("range")) s.Range = Convert.ToString(d["range"]);
                if (d.ContainsKey("refresh")) s.RefreshMinutes = Convert.ToInt32(d["refresh"]);
                if (d.ContainsKey("opacity")) s.Opacity = Convert.ToDouble(d["opacity"], CultureInfo.InvariantCulture);
                if (s.Opacity < 0.2) s.Opacity = 0.2;
                if (s.Opacity > 1.0) s.Opacity = 1.0;
                if (d.ContainsKey("bgOpacity")) s.BgOpacity = Convert.ToDouble(d["bgOpacity"], CultureInfo.InvariantCulture);
                if (s.BgOpacity < 0.2) s.BgOpacity = 0.2;
                if (s.BgOpacity > 1.0) s.BgOpacity = 1.0;
                if (d.ContainsKey("outline")) s.Outline = Convert.ToBoolean(d["outline"]);
                if (d.ContainsKey("colors") && d["colors"] is Dictionary<string, object>)
                {
                    Dictionary<string, object> cd = (Dictionary<string, object>)d["colors"];
                    foreach (KeyValuePair<string, object> kv in cd)
                        if (kv.Value != null) s.Colors[kv.Key] = Convert.ToString(kv.Value);
                }
                if (s.Width < 480) s.Width = 480;
                if (s.Height < 220) s.Height = 220;
                if (s.RefreshMinutes < 1) s.RefreshMinutes = 5;
                if (s.Range != "1d" && s.Range != "7d" && s.Range != "30d" && s.Range != "12m") s.Range = "30d";
                if (fromLegacy) s.Save();
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DirPath());
                Dictionary<string, object> d = new Dictionary<string, object>();
                if (ApiKey != null)
                    d["key"] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(ApiKey), null, DataProtectionScope.CurrentUser));
                d["left"] = Left; d["top"] = Top; d["pinned"] = Pinned; d["hasPosition"] = HasPosition;
                d["width"] = Width; d["height"] = Height; d["range"] = Range; d["refresh"] = RefreshMinutes;
                d["opacity"] = Opacity;
                d["bgOpacity"] = BgOpacity;
                if (Colors != null && Colors.Count > 0) d["colors"] = Colors;
                d["outline"] = Outline;
                File.WriteAllText(FilePath(), new JavaScriptSerializer().Serialize(d));
            }
            catch { }
        }
    }

    class KeyDialog : Form
    {
        public TextBox Box;
        public KeyDialog(string current)
        {
            Text = "OpenRouter Management key";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; ShowInTaskbar = true;
            ClientSize = new Size(480, 148); BackColor = Color.FromArgb(24, 27, 32); ForeColor = Color.White;
            Label lbl = new Label();
            lbl.Text = "Paste your OpenRouter Management API key (needs activity:read).\nCreate it at openrouter.ai -> Settings -> API keys -> Management key.";
            lbl.AutoSize = false; lbl.SetBounds(16, 12, 448, 40); lbl.ForeColor = Color.FromArgb(200, 206, 214);
            Box = new TextBox(); Box.UseSystemPasswordChar = true; Box.SetBounds(16, 58, 448, 24); Box.Text = current ?? "";
            Button ok = new Button(); ok.Text = "Save"; ok.DialogResult = DialogResult.OK; ok.SetBounds(288, 98, 85, 28);
            Button cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(379, 98, 85, 28);
            Controls.AddRange(new Control[] { lbl, Box, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
        }
    }

    class SettingsForm : Form
    {
        TextBox tbKey;
        ComboBox cbRange, cbInterval, cbTrans, cbBg;
        CheckBox cbPin, cbAuto;
        int[] intervalVals = new int[] { 1, 5, 15, 30, 60 };
        int[] pctVals = new int[] { 0, 20, 40, 60, 80 };
        string[] ranges = new string[] { "1d", "7d", "30d", "12m" };
        Dictionary<string, string> colors = new Dictionary<string, string>();
        Dictionary<string, Button> slotButtons = new Dictionary<string, Button>();
        Button[] paletteButtons = new Button[12];
        string[] slotKeys = new string[] { "bg", "title", "text", "footer", "grid", "accent", "balance", "outline" };
        string[] slotNames = new string[] { "Background", "Title text", "Axis / label text", "Footer text", "Grid lines", "Accent (border, Explore)", "Balance text", "Text outline" };
        string[] slotDefaults = new string[] { "#0D0F12", "#F0F2F5", "#8C949F", "#6E7680", "#22262C", "#5A96E6", "#82C3F0", "#000000" };
        string[] paletteDefaults = new string[] { "#FA6E32", "#F7B500", "#2F8FEF", "#C56BE8", "#14B8A6", "#8E9AAF", "#F472B6", "#A3E632", "#EF4444", "#60A5FA", "#34D399", "#EAB308" };
        CheckBox cbOutline;

        public SettingsForm(string key, string range, int refreshMinutes, int transPct, int bgPct, bool pin, bool autoStart, Dictionary<string, string> currentColors, bool outlineEnabled)
        {
            if (currentColors != null) foreach (KeyValuePair<string, string> kv in currentColors) colors[kv.Key] = kv.Value;
            Text = "OpenRouter Widget Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true; TopMost = true;
            BackColor = Color.FromArgb(24, 27, 32); ForeColor = Color.White;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(780, 404);

            int y = 16;
            Controls.Add(MakeLabel("API key (blank = keep current)", 16, y + 2));
            tbKey = new TextBox();
            tbKey.UseSystemPasswordChar = true;
            tbKey.SetBounds(230, y, 224, 24);
            tbKey.Text = "";
            Controls.Add(tbKey);

            y += 40;
            Controls.Add(MakeLabel("Chart range", 16, y + 3));
            cbRange = new ComboBox();
            cbRange.DropDownStyle = ComboBoxStyle.DropDownList;
            cbRange.Items.AddRange(new object[] { "Today (by hour)", "Last 7 days", "Last 30 days", "Last 12 months" });
            cbRange.SetBounds(230, y, 224, 24);
            cbRange.SelectedIndex = range == "1d" ? 0 : (range == "7d" ? 1 : (range == "12m" ? 3 : 2));
            Controls.Add(cbRange);

            y += 36;
            Controls.Add(MakeLabel("Refresh every", 16, y + 3));
            cbInterval = new ComboBox();
            cbInterval.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (int m in intervalVals) cbInterval.Items.Add(m + " min");
            cbInterval.SetBounds(230, y, 224, 24);
            cbInterval.SelectedIndex = Math.Max(0, Array.IndexOf(intervalVals, refreshMinutes));
            Controls.Add(cbInterval);

            y += 36;
            Controls.Add(MakeLabel("Whole-window transparency", 16, y + 3));
            cbTrans = new ComboBox();
            cbTrans.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (int p in pctVals) cbTrans.Items.Add(p == 0 ? "Off (opaque)" : p + "% transparent");
            cbTrans.SetBounds(230, y, 224, 24);
            cbTrans.SelectedIndex = NearestIndex(pctVals, transPct);
            Controls.Add(cbTrans);

            y += 36;
            Controls.Add(MakeLabel("Background-only transparency", 16, y + 3));
            cbBg = new ComboBox();
            cbBg.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (int p in pctVals) cbBg.Items.Add(p == 0 ? "Off (solid panel)" : p + "% transparent background");
            cbBg.SetBounds(230, y, 224, 24);
            cbBg.SelectedIndex = NearestIndex(pctVals, bgPct);
            Controls.Add(cbBg);

            y += 42;
            cbPin = new CheckBox();
            cbPin.Text = "Pin to desktop (bottom-most, click-through)";
            cbPin.SetBounds(16, y, 440, 22);
            cbPin.Checked = pin;
            Controls.Add(cbPin);

            y += 28;
            cbAuto = new CheckBox();
            cbAuto.Text = "Start with Windows";
            cbAuto.SetBounds(16, y, 440, 22);
            cbAuto.Checked = autoStart;
            Controls.Add(cbAuto);

            Button ok = new Button(); ok.Text = "OK"; ok.DialogResult = DialogResult.OK; ok.SetBounds(596, 366, 82, 28);
            Button cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(686, 366, 82, 28);
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;

            // ---------- element colours (right column) ----------
            Controls.Add(MakeLabel("Colours", 486, 14));
            for (int i = 0; i < slotKeys.Length; i++)
            {
                int yy = 42 + i * 26;
                Controls.Add(MakeLabel(slotNames[i], 486, yy + 3));
                string sk = slotKeys[i], def = slotDefaults[i];
                Button b = new Button();
                b.SetBounds(662, yy, 78, 22);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 90);
                b.BackColor = ParseHexColor(colors.ContainsKey(sk) ? colors[sk] : def, ParseHexColor(def, Color.Black));
                b.Click += delegate
                {
                    Color cur = b.BackColor;
                    using (ColorDialog cd = new ColorDialog())
                    {
                        cd.FullOpen = true;
                        cd.Color = cur;
                        if (cd.ShowDialog(this) == DialogResult.OK)
                        {
                            b.BackColor = cd.Color;
                            colors[sk] = ToHexColor(cd.Color);
                        }
                    }
                };
                slotButtons[sk] = b;
                Controls.Add(b);
            }

            Controls.Add(MakeLabel("Model series colours", 486, 286));
            string[] pal = ParsePalette(colors.ContainsKey("palette") ? colors["palette"] : null);
            for (int i = 0; i < 12; i++)
            {
                int col = i % 6, row = i / 6;
                int px = 486 + col * 34, py = 310 + row * 28;
                int idx = i;
                Button b = new Button();
                b.SetBounds(px, py, 28, 22);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Color.FromArgb(70, 78, 90);
                b.BackColor = ParseHexColor(pal[i], ParseHexColor(paletteDefaults[i], Color.Black));
                b.Click += delegate
                {
                    using (ColorDialog cd = new ColorDialog())
                    {
                        cd.FullOpen = true;
                        cd.Color = b.BackColor;
                        if (cd.ShowDialog(this) == DialogResult.OK)
                        {
                            b.BackColor = cd.Color;
                            string[] pp = ParsePalette(colors.ContainsKey("palette") ? colors["palette"] : null);
                            pp[idx] = ToHexColor(cd.Color);
                            colors["palette"] = string.Join(",", pp);
                        }
                    }
                };
                paletteButtons[i] = b;
                Controls.Add(b);
            }

            Button reset = new Button(); reset.Text = "Reset colours"; reset.SetBounds(486, 366, 106, 28);
            reset.Click += delegate
            {
                for (int i = 0; i < slotKeys.Length; i++)
                {
                    colors[slotKeys[i]] = slotDefaults[i];
                    slotButtons[slotKeys[i]].BackColor = ParseHexColor(slotDefaults[i], Color.Black);
                }
                for (int i = 0; i < 12; i++)
                {
                    paletteButtons[i].BackColor = ParseHexColor(paletteDefaults[i], Color.Black);
                }
                colors["palette"] = string.Join(",", paletteDefaults);
            };
            Controls.Add(reset);

            cbOutline = new CheckBox();
            cbOutline.Text = "Enable text outline";
            cbOutline.SetBounds(486, 256, 220, 22);
            cbOutline.ForeColor = Color.FromArgb(205, 212, 220);
            cbOutline.Checked = outlineEnabled;
            Controls.Add(cbOutline);

            // the two transparency modes are mutually exclusive: picking one turns the other off
            cbTrans.SelectedIndexChanged += delegate { if (cbTrans.SelectedIndex > 0 && cbBg.SelectedIndex > 0) cbBg.SelectedIndex = 0; };
            cbBg.SelectedIndexChanged += delegate { if (cbBg.SelectedIndex > 0 && cbTrans.SelectedIndex > 0) cbTrans.SelectedIndex = 0; };
        }

        static int NearestIndex(int[] vals, int v)
        {
            int best = 0;
            for (int i = 1; i < vals.Length; i++) if (Math.Abs(vals[i] - v) < Math.Abs(vals[best] - v)) best = i;
            return best;
        }

        static Color ParseHexColor(string hex, Color fallback)
        {
            try
            {
                if (hex == null) return fallback;
                hex = hex.Trim();
                if (hex.StartsWith("#")) hex = hex.Substring(1);
                if (hex.Length == 6)
                    return Color.FromArgb(Convert.ToInt32(hex.Substring(0, 2), 16), Convert.ToInt32(hex.Substring(2, 2), 16), Convert.ToInt32(hex.Substring(4, 2), 16));
            }
            catch { }
            return fallback;
        }

        static string ToHexColor(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        string[] ParsePalette(string s)
        {
            string[] res = new string[12];
            for (int i = 0; i < 12; i++) res[i] = paletteDefaults[i];
            if (!string.IsNullOrEmpty(s))
            {
                string[] parts = s.Split(',');
                for (int i = 0; i < 12 && i < parts.Length; i++) if (parts[i].Trim().Length >= 6) res[i] = parts[i].Trim();
            }
            return res;
        }

        public Dictionary<string, string> ColorsDict { get { return colors; } }
        public bool OutlineEnabled { get { return cbOutline.Checked; } }

        Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text; l.AutoSize = true; l.ForeColor = Color.FromArgb(205, 212, 220);
            l.Location = new Point(x, y);
            return l;
        }

        public string NewKey { get { return tbKey.Text.Trim(); } }
        public string Range { get { return ranges[Math.Max(0, Math.Min(3, cbRange.SelectedIndex))]; } }
        public int IntervalMinutes { get { return intervalVals[Math.Max(0, cbInterval.SelectedIndex)]; } }
        public int TransPct { get { return pctVals[Math.Max(0, cbTrans.SelectedIndex)]; } }
        public int BgPct { get { return pctVals[Math.Max(0, cbBg.SelectedIndex)]; } }
        public bool Pinned { get { return cbPin.Checked; } }
        public bool AutoStart { get { return cbAuto.Checked; } }
    }

    class WidgetForm : Form
    {
        const int MINW = 480, MINH = 220;
        const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        const int WS_CHILD = 0x40000000, WS_POPUP = unchecked((int)0x80000000);
        const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_APPWINDOW = 0x00040000;
        const int WS_EX_TRANSPARENT = 0x00000020, WS_EX_LAYERED = 0x00080000;
        const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;
        const int WM_WINDOWPOSCHANGING = 0x0046, WM_NCHITTEST = 0x0084;
        static readonly IntPtr HWND_BOTTOM = (IntPtr)1;
        const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RUN_NAME = "OpenRouterUsageWidget";
        const string DASH_URL = "https://openrouter.ai/activity";

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS { public IntPtr hwndInsertAfter; public IntPtr hwnd; public int x; public int y; public int cx; public int cy; public uint flags; }

        Settings settings = new Settings();
        string apiKey;
        bool pinned = true;

        List<Bucket> days = new List<Bucket>();
        List<string> models = new List<string>();
        Dictionary<string, Color> modelColor = new Dictionary<string, Color>();
        Dictionary<string, double> modelTotals = new Dictionary<string, double>();
        string rangeTitle = "Last 30 days";
        string errorText = null;
        bool loading = false;
        DateTime lastUpdated = DateTime.MinValue;
        double balance = -1;   // remaining credits, -1 = unknown
        double avgPerDay = -1;  // recent burn rate, -1 = unknown
        double todayTotal = -1;
        double mtdTotal = -1;   // month-to-date spend
        double runwayDays = -1; // estimated days of credit left
        bool lowAlertShown = false;

        Rectangle[] barRects = new Rectangle[32];
        Rectangle exploreRect = Rectangle.Empty;
        int hoverDay = -1;
        int selectedDay = -1;   // bar clicked to pin its tooltip

        bool dragging = false;
        Point dragOffset;
        bool movedDuringDrag = false;
        bool suppressSave = false;
        System.Windows.Forms.Timer saveTimer;

        System.Windows.Forms.Timer refreshTimer;
        NotifyIcon tray;
        ContextMenuStrip menu;
        ToolStripMenuItem miPin, miAuto, miKey, miRefresh, miDash, miExit, miSettings;
        ToolStripMenuItem miR1, miR7, miR30, miR12;
        Dictionary<int, ToolStripMenuItem> miIntervals = new Dictionary<int, ToolStripMenuItem>();
        Dictionary<int, ToolStripMenuItem> miOpacity = new Dictionary<int, ToolStripMenuItem>();
        Dictionary<int, ToolStripMenuItem> miBgOpacity = new Dictionary<int, ToolStripMenuItem>();
        Icon trayIcon;

        static readonly Color[] Palette = new Color[] {
            Color.FromArgb(250, 110, 50),  // orange
            Color.FromArgb(247, 181, 0),   // yellow
            Color.FromArgb(47, 143, 239),  // blue
            Color.FromArgb(197, 107, 232), // purple
            Color.FromArgb(20, 184, 166),  // teal
            Color.FromArgb(142, 154, 175), // gray
            Color.FromArgb(244, 114, 182), // pink
            Color.FromArgb(163, 230, 53),  // lime
            Color.FromArgb(239, 68, 68),   // red
            Color.FromArgb(96, 165, 250),  // light blue
            Color.FromArgb(52, 211, 153),  // green
            Color.FromArgb(234, 179, 8)    // amber
        };

        static readonly string[] PaletteHexDefault = new string[] {
            "#FA6E32", "#F7B500", "#2F8FEF", "#C56BE8", "#14B8A6", "#8E9AAF",
            "#F472B6", "#A3E632", "#EF4444", "#60A5FA", "#34D399", "#EAB308"
        };

        // active element colours (loaded from settings.Colors, see LoadColors)
        Color colBg = Color.FromArgb(13, 15, 18);
        Color colTitle = Color.FromArgb(240, 242, 245);
        Color colText = Color.FromArgb(140, 148, 159);
        Color colFooter = Color.FromArgb(110, 118, 128);
        Color colGrid = Color.FromArgb(34, 38, 44);
        Color colAccent = Color.FromArgb(90, 150, 230);
        Color colBalance = Color.FromArgb(130, 195, 240);
        Color colOutline = Color.Black;
        Color[] colPalette = (Color[])Palette.Clone();

        static Color ParseHex(string hex, Color fallback)
        {
            try
            {
                if (hex == null) return fallback;
                hex = hex.Trim();
                if (hex.StartsWith("#")) hex = hex.Substring(1);
                if (hex.Length == 6)
                    return Color.FromArgb(
                        Convert.ToInt32(hex.Substring(0, 2), 16),
                        Convert.ToInt32(hex.Substring(2, 2), 16),
                        Convert.ToInt32(hex.Substring(4, 2), 16));
            }
            catch { }
            return fallback;
        }

        static string ToHex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        public void LoadColors()
        {
            colBg = ParseHex(GetCol("bg"), Color.FromArgb(13, 15, 18));
            colTitle = ParseHex(GetCol("title"), Color.FromArgb(240, 242, 245));
            colText = ParseHex(GetCol("text"), Color.FromArgb(140, 148, 159));
            colFooter = ParseHex(GetCol("footer"), Color.FromArgb(110, 118, 128));
            colGrid = ParseHex(GetCol("grid"), Color.FromArgb(34, 38, 44));
            colAccent = ParseHex(GetCol("accent"), Color.FromArgb(90, 150, 230));
            colBalance = ParseHex(GetCol("balance"), Color.FromArgb(130, 195, 240));
            colOutline = ParseHex(GetCol("outline"), Color.Black);
            colPalette = (Color[])Palette.Clone();
            string phex = GetCol("palette");
            if (!string.IsNullOrEmpty(phex))
            {
                string[] parts = phex.Split(',');
                for (int i = 0; i < colPalette.Length && i < parts.Length; i++)
                    colPalette[i] = ParseHex(parts[i], colPalette[i]);
            }
        }

        string GetCol(string key)
        {
            string v;
            return settings.Colors != null && settings.Colors.TryGetValue(key, out v) ? v : null;
        }

        Dictionary<string, string> CurrentColors()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            d["bg"] = ToHex(colBg); d["title"] = ToHex(colTitle); d["text"] = ToHex(colText);
            d["footer"] = ToHex(colFooter); d["grid"] = ToHex(colGrid); d["accent"] = ToHex(colAccent);
            d["balance"] = ToHex(colBalance);
            d["outline"] = ToHex(colOutline);
            string[] ph = new string[colPalette.Length];
            for (int i = 0; i < colPalette.Length; i++) ph[i] = ToHex(colPalette[i]);
            d["palette"] = string.Join(",", ph);
            return d;
        }

        public WidgetForm()
        {
            Text = "OpenRouter Usage";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(760, 292);
            MinimumSize = new Size(MINW, MINH);
            BackColor = Color.FromArgb(13, 15, 18);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            try { this.Icon = MakeTrayIcon(); } catch { }

            settings = Settings.Load();
            apiKey = settings.ApiKey;
            string envKey = Environment.GetEnvironmentVariable("ORW_KEY");
            if (!string.IsNullOrEmpty(envKey)) { apiKey = envKey.Trim(); settings.ApiKey = apiKey; settings.Save(); }
            pinned = settings.Pinned;
            LoadColors();
            ClientSize = new Size(Math.Max(MINW, settings.Width), Math.Max(MINH, settings.Height));
            if (settings.HasPosition) Location = new Point(settings.Left, settings.Top);
            // if the saved position is off every monitor (monitor layout changed, display unplugged),
            // fall back to a visible spot instead of starting hidden off-screen
            if (!settings.HasPosition || !IsOnAnyScreen(new Rectangle(Location.X, Location.Y, Width, Height)))
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + 40);
            }

            BuildMenu();
            BuildTray();
            ApplyRegion();
            ApplyOpacity();

            refreshTimer = new System.Windows.Forms.Timer();
            refreshTimer.Interval = settings.RefreshMinutes * 60000;
            refreshTimer.Tick += delegate(object s, EventArgs e) { RefreshData(); };
            refreshTimer.Start();

            // debounced save of window position/size so moves and resizes are never lost
            saveTimer = new System.Windows.Forms.Timer();
            saveTimer.Interval = 400;
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveState(); };
        }

        void SaveState()
        {
            if (suppressSave || !IsHandleCreated || !Visible || WindowState != FormWindowState.Normal) return;
            settings.Left = Location.X; settings.Top = Location.Y;
            settings.Width = Width; settings.Height = Height;
            settings.Pinned = pinned; settings.HasPosition = true;
            settings.Save();
        }

        void QueueSave()
        {
            if (suppressSave || saveTimer == null || !Visible || WindowState != FormWindowState.Normal) return;
            saveTimer.Stop(); saveTimer.Start();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (!pinned) QueueSave();
        }

        static Icon MakeTrayIcon()
        {
            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush b1 = new SolidBrush(Palette[0])) g.FillRectangle(b1, 4, 16, 6, 12);
                using (SolidBrush b2 = new SolidBrush(Palette[1])) g.FillRectangle(b2, 13, 8, 6, 20);
                using (SolidBrush b3 = new SolidBrush(Palette[2])) g.FillRectangle(b3, 22, 19, 6, 9);
            }
            IntPtr h = bmp.GetHicon();
            return (Icon)Icon.FromHandle(h).Clone();
        }

        void ApplyRegion()
        {
            using (GraphicsPath gp = RoundedRect(new Rectangle(0, 0, Width, Height), 10f))
                Region = new Region(gp);
        }

        void BuildMenu()
        {
            menu = new ContextMenuStrip();
            miRefresh = new ToolStripMenuItem("Refresh now");
            miRefresh.Click += delegate { RefreshData(); };

            ToolStripMenuItem miRange = new ToolStripMenuItem("Range");
            miR1 = new ToolStripMenuItem("Today (by hour)"); miR1.Click += delegate { SetRange("1d"); };
            miR7 = new ToolStripMenuItem("Last 7 days"); miR7.Click += delegate { SetRange("7d"); };
            miR30 = new ToolStripMenuItem("Last 30 days"); miR30.Click += delegate { SetRange("30d"); };
            miR12 = new ToolStripMenuItem("Last 12 months"); miR12.Click += delegate { SetRange("12m"); };
            miRange.DropDownItems.Add(miR1); miRange.DropDownItems.Add(miR7); miRange.DropDownItems.Add(miR30); miRange.DropDownItems.Add(miR12);

            ToolStripMenuItem miInt = new ToolStripMenuItem("Update every");
            int[] mins = new int[] { 1, 5, 15, 30, 60 };
            foreach (int mm in mins)
            {
                int minsLocal = mm;
                ToolStripMenuItem it = new ToolStripMenuItem(mm + " min");
                it.Click += delegate { SetRefreshMinutes(minsLocal); };
                miIntervals[mm] = it;
                miInt.DropDownItems.Add(it);
            }

            ToolStripMenuItem miTrans = new ToolStripMenuItem("Transparency");
            int[] pcts = new int[] { 0, 20, 40, 60, 80 };
            foreach (int pct in pcts)
            {
                int pctLocal = pct;
                ToolStripMenuItem it = new ToolStripMenuItem(pct == 0 ? "Opaque (0%)" : pct + "% transparent");
                it.Click += delegate { SetTransparency(pctLocal); };
                miOpacity[100 - pct] = it;
                miTrans.DropDownItems.Add(it);
            }

            ToolStripMenuItem miBgTrans = new ToolStripMenuItem("Background transparency only");
            foreach (int pct in pcts)
            {
                int pctLocal = pct;
                ToolStripMenuItem it = new ToolStripMenuItem(pct == 0 ? "Off (solid background)" : pct + "% transparent background");
                it.Click += delegate { SetBgTransparency(pctLocal); };
                miBgOpacity[100 - pct] = it;
                miBgTrans.DropDownItems.Add(it);
            }

            miPin = new ToolStripMenuItem("Unpin from desktop");
            miPin.Click += delegate { if (pinned) UnpinFromDesktop(); else PinToDesktop(); };
            miAuto = new ToolStripMenuItem("Start with Windows");
            miAuto.Click += delegate { SetAutoStart(!IsAutoStart()); miAuto.Checked = IsAutoStart(); };
            miSettings = new ToolStripMenuItem("Settings...");
            miSettings.Click += delegate { ShowSettings(); };
            miKey = new ToolStripMenuItem("Set API key...");
            miKey.Click += delegate { PromptKey(); };
            miDash = new ToolStripMenuItem("Open OpenRouter dashboard");
            miDash.Click += delegate { OpenDashboard(); };
            miExit = new ToolStripMenuItem("Exit");
            miExit.Click += delegate { RealExit(); };

            menu.Items.Add(miRefresh);
            menu.Items.Add(miRange);
            menu.Items.Add(miInt);
            menu.Items.Add(miTrans);
            menu.Items.Add(miBgTrans);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miSettings);
            menu.Items.Add(miPin);
            menu.Items.Add(miAuto);
            menu.Items.Add(miKey);
            menu.Items.Add(miDash);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);
            menu.Opening += delegate { SyncMenu(); };
            SyncMenu();
        }

        void SyncMenu()
        {
            miPin.Text = pinned ? "Unpin from desktop" : "Pin to desktop";
            miAuto.Checked = IsAutoStart();
            miR1.Checked = settings.Range == "1d";
            miR7.Checked = settings.Range == "7d";
            miR30.Checked = settings.Range == "30d";
            miR12.Checked = settings.Range == "12m";
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in miIntervals) kv.Value.Checked = (kv.Key == settings.RefreshMinutes);
            int opPct = (int)Math.Round(settings.Opacity * 100);
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in miOpacity) kv.Value.Checked = (kv.Key == opPct);
            int bgPct = (int)Math.Round(settings.BgOpacity * 100);
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in miBgOpacity) kv.Value.Checked = (kv.Key == bgPct);
        }

        void SetTransparency(int percent)
        {
            settings.Opacity = Math.Max(0.2, Math.Min(1.0, (100 - percent) / 100.0));
            if (percent > 0) settings.BgOpacity = 1.0;   // the two modes are mutually exclusive
            settings.Save();
            ApplyOpacity();
            SyncMenu();
            Repaint();
        }

        void SetBgTransparency(int percent)
        {
            settings.BgOpacity = Math.Max(0.2, Math.Min(1.0, (100 - percent) / 100.0));
            if (percent > 0) settings.Opacity = 1.0;
            settings.Save();
            ApplyOpacity();
            SyncMenu();
            Repaint();
        }

        void TrimWorkingSetSoon()
        {
            // after a data refresh, give the GC a moment and then hand unused pages back to Windows
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 2500;
            t.Tick += delegate
            {
                t.Stop(); t.Dispose();
                try
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Native.SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
                }
                catch { }
            };
            t.Start();
        }

        void ApplyOpacity()
        {
            bool bgMode = settings.BgOpacity < 0.999;
            if (bgMode)
            {
                // per-pixel alpha rendering (UpdateLayeredWindow) handles the background fade;
                // the whole-window Opacity must stay 1.0 so it does not conflict with it
                if (this.Opacity != 1.0) this.Opacity = 1.0;
            }
            else
            {
                double o = settings.Opacity;
                if (o >= 0.999) { if (this.Opacity != 1.0) this.Opacity = 1.0; }
                else { if (this.Opacity != o) this.Opacity = o; }
            }
            // WinForms removes WS_EX_LAYERED when Opacity returns to 1.0, which would also kill
            // click-through (WS_EX_TRANSPARENT needs a layered window), so re-assert our style.
            if (IsHandleCreated) SetExStyle(pinned);
        }

        void SetRange(string code)
        {
            if (settings.Range == code) { RefreshData(); return; }
            settings.Range = code;
            selectedDay = -1;
            settings.Save();
            errorText = null;
            RefreshData();
            Repaint();
        }

        void SetRefreshMinutes(int mins)
        {
            settings.RefreshMinutes = mins;
            settings.Save();
            refreshTimer.Interval = mins * 60000;
            refreshTimer.Stop(); refreshTimer.Start();
        }

        void BuildTray()
        {
            trayIcon = MakeTrayIcon();
            tray = new NotifyIcon();
            tray.Icon = trayIcon;
            tray.Text = "OpenRouter usage";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleWidget();
            };
        }

        static bool IsOnAnyScreen(Rectangle r)
        {
            foreach (Screen s in Screen.AllScreens)
            {
                Rectangle inter = Rectangle.Intersect(s.Bounds, r);
                if (inter.Width >= 160 && inter.Height >= 80) return true;
            }
            return false;
        }

        void ToggleWidget()
        {
            if (pinned)
            {
                Visible = !Visible;
                if (Visible)
                {
                    Native.SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }
            else
            {
                if (!Visible) Show();
                Activate();
                BringToFront();
            }
        }

        void ShowSettings()
        {
            int transPct = settings.Opacity >= 0.999 ? 0 : (int)Math.Round((1.0 - settings.Opacity) * 100);
            int bgPct = settings.BgOpacity >= 0.999 ? 0 : (int)Math.Round((1.0 - settings.BgOpacity) * 100);
            using (SettingsForm f = new SettingsForm(apiKey, settings.Range, settings.RefreshMinutes, transPct, bgPct, pinned, IsAutoStart(), CurrentColors(), settings.Outline))
            {
                if (f.ShowDialog() != DialogResult.OK) return;
                ApplyFromDialog(f.NewKey, f.Range, f.IntervalMinutes, f.TransPct, f.BgPct, f.Pinned, f.AutoStart, f.ColorsDict, f.OutlineEnabled);
            }
            SyncMenu();
            Repaint();
        }

        void ApplyFromDialog(string newKey, string range, int refreshMin, int transPct, int bgPct, bool pin, bool autoStart, Dictionary<string, string> colors, bool outlineEnabled)
        {
            settings.Outline = outlineEnabled;
            if (colors != null)
            {
                settings.Colors = new Dictionary<string, string>(colors);
                LoadColors();
                RecomputeModels();
            }
            if (!string.IsNullOrEmpty(newKey) && newKey != apiKey) { apiKey = newKey; settings.ApiKey = newKey; }
            bool rangeChanged = settings.Range != range;
            settings.Range = range;
            if (rangeChanged) selectedDay = -1;
            if (settings.RefreshMinutes != refreshMin)
            {
                settings.RefreshMinutes = refreshMin;
                refreshTimer.Interval = refreshMin * 60000;
                refreshTimer.Stop(); refreshTimer.Start();
            }
            // the two transparency modes are mutually exclusive
            if (bgPct > 0) transPct = 0;
            settings.BgOpacity = bgPct > 0 ? Math.Max(0.2, Math.Min(1.0, (100 - bgPct) / 100.0)) : 1.0;
            settings.Opacity = transPct > 0 ? Math.Max(0.2, Math.Min(1.0, (100 - transPct) / 100.0)) : 1.0;
            try { if (IsAutoStart() != autoStart) SetAutoStart(autoStart); } catch (Exception ex) { errorText = "Auto-start change failed: " + ex.Message; }
            settings.Save();
            ApplyOpacity();
            if (pin != pinned) { if (pin) PinToDesktop(); else UnpinFromDesktop(); }
            errorText = null;
            RefreshData();
            Repaint();
        }

        bool IsAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RUN_KEY))
                    return k != null && k.GetValue(RUN_NAME) != null;
            }
            catch { return false; }
        }

        void SetAutoStart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RUN_KEY))
                {
                    if (on) k.SetValue(RUN_NAME, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RUN_NAME, false);
                }
            }
            catch (Exception ex) { errorText = "Auto-start change failed: " + ex.Message; Repaint(); }
            SyncMenu();
        }

        void OpenDashboard()
        {
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(DASH_URL);
                psi.UseShellExecute = true;
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                errorText = "Could not open browser: " + ex.Message;
                Repaint();
            }
        }

        void PromptKey()
        {
            using (KeyDialog d = new KeyDialog(apiKey))
            {
                if (d.ShowDialog() == DialogResult.OK)
                {
                    apiKey = d.Box.Text.Trim();
                    settings.ApiKey = apiKey;
                    settings.Save();
                    errorText = null;
                    days.Clear(); models.Clear(); modelColor.Clear(); modelTotals.Clear();
                    RefreshData();
                }
            }
        }

        // ---------- Desktop pinning (bottom-most window on the desktop layer) ----------

        void SetExStyle(bool pinnedMode)
        {
            int ex = Native.GetWindowLong(Handle, GWL_EXSTYLE);
            ex &= ~WS_EX_APPWINDOW;
            ex |= WS_EX_TOOLWINDOW;
            if (pinnedMode)
            {
                // click-through: mouse events fall through to the desktop/underlying windows.
                // WS_EX_TRANSPARENT only works for hit-testing on layered windows, so LAYERED is forced on.
                ex |= WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED;
            }
            else
            {
                ex &= ~(WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);
                if (settings.Opacity >= 0.999 && settings.BgOpacity >= 0.999) ex &= ~WS_EX_LAYERED;
                else ex |= WS_EX_LAYERED;
            }
            Native.SetWindowLong(Handle, GWL_EXSTYLE, ex);
        }

        void PinToDesktop()
        {
            if (pinned) return;
            pinned = true;
            SetExStyle(true);
            Native.SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            settings.Pinned = true; settings.Left = Location.X; settings.Top = Location.Y; settings.HasPosition = true;
            settings.Save();
            SyncMenu(); Repaint();
        }

        void UnpinFromDesktop()
        {
            if (!pinned) return;
            pinned = false;
            SetExStyle(false);
            settings.Pinned = false; settings.Left = Location.X; settings.Top = Location.Y; settings.HasPosition = true;
            settings.Save();
            Activate();
            Native.SetWindowPos(Handle, IntPtr.Zero, Location.X, Location.Y, Width, Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            SyncMenu(); Repaint();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_WINDOWPOSCHANGING && pinned)
            {
                WINDOWPOS wp = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
                wp.hwndInsertAfter = HWND_BOTTOM;
                wp.flags &= ~SWP_NOZORDER;
                Marshal.StructureToPtr(wp, m.LParam, false);
                base.WndProc(ref m);
                return;
            }
            if (m.Msg == WM_NCHITTEST && !pinned)
            {
                base.WndProc(ref m);
                long lp = m.LParam.ToInt64();
                int sx = (short)(lp & 0xFFFF);
                int sy = (short)((lp >> 16) & 0xFFFF);
                Point p = PointToClient(new Point(sx, sy));
                int b = 7;
                bool left = p.X < b, right = p.X >= Width - b, top = p.Y < b, bottom = p.Y >= Height - b;
                int ht = 0;
                if (top && left) ht = 13;
                else if (top && right) ht = 14;
                else if (bottom && left) ht = 16;
                else if (bottom && right) ht = 17;
                else if (left) ht = 10;
                else if (right) ht = 11;
                else if (top) ht = 12;
                else if (bottom) ht = 15;
                if (ht != 0) { m.Result = (IntPtr)ht; return; }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && pinned)
            {
                WindowState = FormWindowState.Normal;
                Show();
                return;
            }
            if (!pinned && IsHandleCreated && Visible)
            {
                if (settings.Width != Width || settings.Height != Height) QueueSave();
            }
            if (IsHandleCreated) ApplyRegion();
            Repaint();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SetExStyle(pinned);   // always: TOOLWINDOW + LAYERED when needed (bg transparency/click-through)
            if (pinned)
            {
                Native.SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            SaveState();
            if ((apiKey == null || apiKey.Length == 0))
            {
                BeginInvoke((MethodInvoker)delegate { PromptKey(); });
            }
            RefreshData();
        }

        // ---------- Data ----------

        static string Shorten(string s, int max)
        {
            if (s == null) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }

        static double ToDouble(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        static string PrettyModel(string model)
        {
            if (string.IsNullOrEmpty(model)) return "unknown";
            // strip trailing "-YYYYMMDD" version suffix for readability
            int dash = model.LastIndexOf('-');
            if (dash > 0 && model.Length - dash - 1 == 8)
            {
                bool allDigits = true;
                for (int i = dash + 1; i < model.Length; i++) if (!char.IsDigit(model[i])) { allDigits = false; break; }
                if (allDigits) return model.Substring(0, dash);
            }
            return model;
        }

        List<Bucket> Fetch(string key, out string title, out DateTime through)
        {
            // Daily views are built from UTC-hour rows and bucketed into LOCAL days, so "today"
            // is the user's local today (the UTC calendar day can be a day behind for UTC+N zones).
            DateTime localToday = DateTime.Now.Date;
            string range = settings.Range;
            string granularity; int count; string dateField; DateTime startLocal;
            bool hourly = false, byHour = false;
            if (range == "1d") { granularity = "hour"; hourly = true; byHour = true; count = 24; startLocal = localToday; dateField = "date__hour"; title = "Today (by hour)"; }
            else if (range == "7d") { granularity = "hour"; hourly = true; count = 7; startLocal = localToday.AddDays(-6); dateField = "date__hour"; title = "Last 7 days"; }
            else if (range == "12m") { granularity = "month"; count = 12; startLocal = new DateTime(localToday.Year, localToday.Month, 1).AddMonths(-11); dateField = "date__month"; title = "Last 12 months"; }
            else { granularity = "hour"; hourly = true; count = 30; startLocal = localToday.AddDays(-29); dateField = "date__hour"; title = "Last 30 days"; }
            through = localToday;

            DateTime startUtc, endUtc;
            if (hourly)
            {
                startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Local));
                endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday.AddDays(1), DateTimeKind.Local));
            }
            else
            {
                startUtc = DateTime.SpecifyKind(startLocal, DateTimeKind.Utc);
                endUtc = DateTime.SpecifyKind(localToday.AddDays(1), DateTimeKind.Utc);
            }
            Dictionary<string, object> timeRange = new Dictionary<string, object>();
            timeRange["start"] = startUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            timeRange["end"] = endUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["dimensions"] = new string[] { "model" };
            body["metrics"] = new string[] { "total_usage", "tokens_total", "request_count" };
            body["granularity"] = granularity;
            body["time_range"] = timeRange;
            body["limit"] = 5000;
            string payload = new JavaScriptSerializer().Serialize(body);

            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://openrouter.ai/api/v1/analytics/query");
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Headers["Authorization"] = "Bearer " + key;
            req.UserAgent = "OpenRouterUsageWidget/1.1";
            req.Accept = "application/json";
            req.Timeout = 25000; req.ReadWriteTimeout = 25000;
            byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);
            using (Stream rs = req.GetRequestStream()) rs.Write(payloadBytes, 0, payloadBytes.Length);

            string response;
            try
            {
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    response = sr.ReadToEnd();
            }
            catch (WebException we)
            {
                HttpWebResponse hr = we.Response as HttpWebResponse;
                if (hr != null)
                {
                    string eb = "";
                    try { using (StreamReader sr = new StreamReader(hr.GetResponseStream(), Encoding.UTF8)) eb = sr.ReadToEnd(); } catch { }
                    if (hr.StatusCode == HttpStatusCode.Forbidden)
                        throw new Exception("Access denied (403): analytics needs an OpenRouter Management key with read access.");
                    if (hr.StatusCode == HttpStatusCode.Unauthorized)
                        throw new Exception("Invalid or expired API key (401).");
                    string msg = eb;
                    try
                    {
                        Dictionary<string, object> ej = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(eb);
                        if (ej.ContainsKey("error"))
                        {
                            Dictionary<string, object> e2 = ej["error"] as Dictionary<string, object>;
                            if (e2 != null && e2.ContainsKey("message")) msg = Convert.ToString(e2["message"]);
                        }
                    }
                    catch { }
                    throw new Exception("API error " + (int)hr.StatusCode + ": " + Shorten(msg, 120));
                }
                throw new Exception("Network error: " + we.Message);
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(response);
            object dataObj = root.ContainsKey("data") ? root["data"] : null;
            Dictionary<string, object> dataDict = dataObj as Dictionary<string, object>;
            IEnumerable rows = null;
            if (dataDict != null && dataDict.ContainsKey("data")) rows = dataDict["data"] as IEnumerable;

            Dictionary<string, Dictionary<string, ModelAgg>> agg = new Dictionary<string, Dictionary<string, ModelAgg>>();
            if (rows != null)
            {
                foreach (object ro in rows)
                {
                    Dictionary<string, object> r = ro as Dictionary<string, object>;
                    if (r == null) continue;
                    if (!r.ContainsKey(dateField) || r[dateField] == null) continue;
                    string ds = Convert.ToString(r[dateField]);
                    DateTime dt;
                    if (hourly)
                    {
                        // "yyyy-MM-dd HH:mm:ss" in UTC -> local calendar day
                        if (ds.Length < 19) continue;
                        if (!DateTime.TryParseExact(ds.Substring(0, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) continue;
                        dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToLocalTime();
                        if (!byHour) dt = dt.Date;
                    }
                    else
                    {
                        if (ds.Length >= 10) ds = ds.Substring(0, 10);
                        if (!DateTime.TryParseExact(ds, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) continue;
                        dt = new DateTime(dt.Year, dt.Month, 1);
                    }
                    string model = r.ContainsKey("model") && r["model"] != null ? Convert.ToString(r["model"]) : "unknown";
                    double usage = r.ContainsKey("total_usage") ? ToDouble(r["total_usage"]) : 0;
                    double toks = r.ContainsKey("tokens_total") ? ToDouble(r["tokens_total"]) : 0;
                    double reqs = r.ContainsKey("request_count") ? ToDouble(r["request_count"]) : 0;
                    string bkey = dt.ToString(byHour ? "yyyy-MM-dd HH" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (!agg.ContainsKey(bkey)) agg[bkey] = new Dictionary<string, ModelAgg>();
                    Dictionary<string, ModelAgg> md = agg[bkey];
                    if (!md.ContainsKey(model)) md[model] = new ModelAgg();
                    md[model].Usage += usage;
                    md[model].Tokens += toks;
                    md[model].Requests += reqs;
                }
            }
            List<Bucket> result = new List<Bucket>();
            for (int i = 0; i < count; i++)
            {
                DateTime d = byHour ? startLocal.AddHours(i) : (granularity == "month" ? startLocal.AddMonths(i) : startLocal.AddDays(i));
                Bucket b = new Bucket(); b.Date = d;
                string k = d.ToString(byHour ? "yyyy-MM-dd HH" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (agg.ContainsKey(k))
                {
                    foreach (KeyValuePair<string, ModelAgg> kv in agg[k])
                    {
                        b.Models[kv.Key] = kv.Value.Usage;
                        b.Detail[kv.Key] = kv.Value;
                        b.Total += kv.Value.Usage;
                        b.TotalTokens += kv.Value.Tokens;
                        b.TotalRequests += kv.Value.Requests;
                    }
                }
                result.Add(b);
            }
            return result;
        }

        static double? FetchBalance(string key)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://openrouter.ai/api/v1/credits");
                req.Method = "GET";
                req.Headers["Authorization"] = "Bearer " + key;
                req.UserAgent = "OpenRouterUsageWidget/1.2";
                req.Accept = "application/json";
                req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    Dictionary<string, object> d = root != null && root.ContainsKey("data") ? root["data"] as Dictionary<string, object> : null;
                    if (d == null) return null;
                    double tc = d.ContainsKey("total_credits") ? ToDouble(d["total_credits"]) : 0;
                    double tu = d.ContainsKey("total_usage") ? ToDouble(d["total_usage"]) : 0;
                    return tc - tu;
                }
            }
            catch { return null; }
        }

        static double? FetchMonthToDate(string key)
        {
            try
            {
                DateTime localToday = DateTime.Now.Date;
                DateTime monthStartLocal = new DateTime(localToday.Year, localToday.Month, 1);
                DateTime su = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monthStartLocal, DateTimeKind.Local));
                DateTime eu = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday.AddDays(1), DateTimeKind.Local));
                Dictionary<string, object> tr = new Dictionary<string, object>();
                tr["start"] = su.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                tr["end"] = eu.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                Dictionary<string, object> body = new Dictionary<string, object>();
                body["dimensions"] = new string[] { "model" };
                body["metrics"] = new string[] { "total_usage" };
                body["granularity"] = "day";
                body["time_range"] = tr;
                body["limit"] = 5000;
                string payload = new JavaScriptSerializer().Serialize(body);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://openrouter.ai/api/v1/analytics/query");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Headers["Authorization"] = "Bearer " + key;
                req.UserAgent = "OpenRouterUsageWidget/1.3";
                req.Accept = "application/json";
                req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                byte[] pb = Encoding.UTF8.GetBytes(payload);
                using (Stream rs = req.GetRequestStream()) rs.Write(pb, 0, pb.Length);
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    Dictionary<string, object> data = root != null && root.ContainsKey("data") ? root["data"] as Dictionary<string, object> : null;
                    IEnumerable rows = data != null && data.ContainsKey("data") ? data["data"] as IEnumerable : null;
                    double sum = 0;
                    if (rows != null)
                        foreach (object ro in rows)
                        {
                            Dictionary<string, object> r = ro as Dictionary<string, object>;
                            if (r != null && r.ContainsKey("total_usage")) sum += ToDouble(r["total_usage"]);
                        }
                    return sum;
                }
            }
            catch { return null; }
        }

        void ComputeStats()
        {
            if (days.Count == 0) return;
            DateTime today = DateTime.Now.Date;
            bool monthlyView = settings.Range == "12m";
            bool byHour = settings.Range == "1d";
            Bucket last = days[days.Count - 1];
            if (byHour)
            {
                // all 24 buckets are today: sum them, and project the day's burn from the elapsed hours
                double tot = 0;
                foreach (Bucket b in days) tot += b.Total;
                todayTotal = tot;
                int elapsed = Math.Max(1, Math.Min(24, (int)DateTime.Now.TimeOfDay.TotalHours + 1));
                avgPerDay = tot / elapsed * 24.0;
                if (mtdTotal < 0)
                {
                    double m = 0;
                    foreach (Bucket b in days) if (b.Date.Year == today.Year && b.Date.Month == today.Month) m += b.Total;
                    mtdTotal = m;
                }
            }
            else if (!monthlyView)
            {
                todayTotal = last.Date == today ? last.Total : 0;
                double sum = 0; int cnt = 0;
                for (int i = days.Count - 2; i >= 0 && cnt < 7; i--) { sum += days[i].Total; cnt++; }
                if (cnt > 0) avgPerDay = sum / cnt;
                else avgPerDay = todayTotal > 0 ? todayTotal : -1;
                // month-to-date fallback if the dedicated query failed
                if (mtdTotal < 0)
                {
                    double m = 0;
                    foreach (Bucket b in days) if (b.Date.Year == today.Year && b.Date.Month == today.Month) m += b.Total;
                    mtdTotal = m;
                }
            }
            else
            {
                todayTotal = -1;
                Bucket prev = days.Count >= 2 ? days[days.Count - 2] : null;
                avgPerDay = prev != null ? prev.Total / DateTime.DaysInMonth(prev.Date.Year, prev.Date.Month) : -1;
                if (mtdTotal < 0 && last.Date.Year == today.Year && last.Date.Month == today.Month) mtdTotal = last.Total;
            }
            runwayDays = (balance >= 0 && avgPerDay > 0) ? balance / avgPerDay : -1;
        }

        void CheckLowBalanceAlert()
        {
            if (balance < 0) return;
            bool low = balance < 2.0 || (runwayDays >= 0 && runwayDays < 1.0);
            if (low && !lowAlertShown)
            {
                lowAlertShown = true;
                try
                {
                    string msg = "Remaining " + Money(balance);
                    if (runwayDays >= 0)
                        msg += " - about " + runwayDays.ToString("0.0", CultureInfo.InvariantCulture) + " day" + (runwayDays >= 1.5 ? "s" : "") + " left at the current burn rate.";
                    tray.ShowBalloonTip(8000, "OpenRouter balance low", msg, ToolTipIcon.Warning);
                }
                catch { }
            }
            else if (!low && balance > 3.0) lowAlertShown = false;
        }

        void RefreshData()
        {
            if (loading) return;
            if (apiKey == null || apiKey.Length == 0) { errorText = "No API key set. Right-click > Set API key..."; Repaint(); return; }
            loading = true;
            string key = apiKey;
            string rangeAtRequest = settings.Range;
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                List<Bucket> fresh = null; string err = null; string title = null; DateTime through = DateTime.MinValue;
                double? bal = null, mtd = null;
                try { fresh = Fetch(key, out title, out through); }
                catch (Exception ex) { err = ex.Message; }
                try { bal = FetchBalance(key); } catch { }
                try { mtd = FetchMonthToDate(key); } catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        loading = false;
                        if (bal.HasValue) balance = bal.Value;
                        if (mtd.HasValue) mtdTotal = mtd.Value;
                        if (rangeAtRequest != settings.Range) return; // stale response, a newer request is coming
                        if (err != null) errorText = err;
                        else
                        {
                            errorText = null;
                            days = fresh;
                            if (selectedDay >= days.Count) selectedDay = -1;
                            rangeTitle = title;
                            lastUpdated = DateTime.Now;
                            RecomputeModels();
                            ComputeStats();
                            CheckLowBalanceAlert();
                        }
                        Repaint();
                        TrimWorkingSetSoon();
                    });
                }
                catch { }
            });
        }

        void RecomputeModels()
        {
            modelTotals.Clear();
            foreach (Bucket d in days)
                foreach (KeyValuePair<string, double> kv in d.Models)
                {
                    if (!modelTotals.ContainsKey(kv.Key)) modelTotals[kv.Key] = 0;
                    modelTotals[kv.Key] += kv.Value;
                }
            models = new List<string>(modelTotals.Keys);
            models.Sort(delegate(string a, string b) { return modelTotals[b].CompareTo(modelTotals[a]); });
            modelColor.Clear();
            for (int i = 0; i < models.Count; i++)
                modelColor[models[i]] = colPalette[i % colPalette.Length];
        }

        // ---------- Painting ----------

        static GraphicsPath RoundedRect(Rectangle r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static GraphicsPath RoundTop(Rectangle r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > 2 * r.Height) d = 2 * r.Height;
            if (d < 0.5f) d = 0.5f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddLine(r.Right, r.Y + d / 2f, r.Right, r.Bottom);
            p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            p.AddLine(r.X, r.Bottom, r.X, r.Y + d / 2f);
            p.CloseFigure();
            return p;
        }

        static double NiceStep(double raw)
        {
            if (raw <= 0) return 1;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double norm = raw / mag;
            double s;
            if (norm <= 1) s = 1;
            else if (norm <= 2) s = 2;
            else if (norm <= 2.5) s = 2.5;
            else if (norm <= 5) s = 5;
            else s = 10;
            return s * mag;
        }

        static string AxisMoney(double v, double step)
        {
            if (step >= 1) return "$" + v.ToString("0", CultureInfo.InvariantCulture);
            return "$" + v.ToString("0.00", CultureInfo.InvariantCulture);
        }

        static string Money(double v) { return "$" + v.ToString("0.00", CultureInfo.InvariantCulture); }

        float ScaleFactor()
        {
            float sx = Width / 760f, sy = Height / 292f;
            float k = (float)Math.Sqrt(sx * sy);
            if (k < 0.6f) k = 0.6f;
            if (k > 3.5f) k = 3.5f;
            return k;
        }

        bool layerPending = false;

        // In background-transparency mode the window is painted via UpdateLayeredWindow, and such
        // windows don't get WM_PAINT from Invalidate(), so repaint requests must go through here.
        void Repaint()
        {
            if (settings.BgOpacity < 0.999 && IsHandleCreated && !suppressSave) QueueLayerRender();
            else Invalidate();
        }

        void QueueLayerRender()
        {
            if (layerPending) return;
            layerPending = true;
            try { BeginInvoke((MethodInvoker)delegate { layerPending = false; RenderLayered(); }); }
            catch { layerPending = false; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (settings.BgOpacity < 0.999 && IsHandleCreated && !suppressSave)
            {
                // background-only transparency is rendered to an offscreen ARGB bitmap and pushed
                // with UpdateLayeredWindow; do that outside the WM_PAINT handler.
                QueueLayerRender();
                return;
            }
            PaintAll(e.Graphics);
        }

        void RenderLayered()
        {
            if (!IsHandleCreated || settings.BgOpacity >= 0.999 || suppressSave) return;
            // render the whole widget to a 32bpp ARGB bitmap: background pixels carry alpha,
            // chart/text/bars are drawn fully opaque on top, then hand it to DWM.
            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
            using (Graphics gg = Graphics.FromImage(bmp))
            {
                PaintAll(gg);
                gg.Flush(FlushIntention.Sync);
                int err = 0;
                bool ok;
                {
                    int ex = Native.GetWindowLong(Handle, GWL_EXSTYLE);
                    if ((ex & WS_EX_LAYERED) == 0) { Native.SetWindowLong(Handle, GWL_EXSTYLE, ex | WS_EX_LAYERED); }
                    Native.POINT dst = new Native.POINT(); dst.X = Left; dst.Y = Top;
                    Native.SIZE sz = new Native.SIZE(); sz.cx = Width; sz.cy = Height;
                    Native.POINT src = new Native.POINT(); src.X = 0; src.Y = 0;
                    Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                    blend.BlendOp = 0; blend.BlendFlags = 0; blend.SourceConstantAlpha = 255; blend.AlphaFormat = 1; // AC_SRC_OVER / AC_SRC_ALPHA
                    IntPtr screen = Native.GetDC(IntPtr.Zero);
                    IntPtr mem = Native.CreateCompatibleDC(screen);
                    IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                    IntPtr old = Native.SelectObject(mem, hBmp);
                    ok = Native.UpdateLayeredWindow(Handle, screen, ref dst, ref sz, mem, ref src, 0, ref blend, 2); // ULW_ALPHA
                    err = Marshal.GetLastWin32Error();
                    Native.SelectObject(mem, old);
                    Native.DeleteObject(hBmp);
                    Native.DeleteDC(mem);
                    Native.ReleaseDC(IntPtr.Zero, screen);
                }
                if (!ok)
                {
                    // fallback: at least draw the normal way so the widget stays usable
                    try { using (Graphics g = CreateGraphics()) PaintAll(g); } catch { }
                }
            }
        }

        bool ShadowOn { get { return settings.Outline; } }

        // Text helpers that add a dark halo when the background is see-through, so light text
        // stays readable over bright wallpapers.
        void DrawLabel(Graphics g, string s, Font f, Color c, float x, float y, float k)
        {
            if (ShadowOn)
            {
                float d = Math.Max(1f, 1.05f * k);
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(235, colOutline.R, colOutline.G, colOutline.B)))
                {
                    for (int ix = -1; ix <= 1; ix++)
                        for (int iy = -1; iy <= 1; iy++)
                        {
                            if (ix == 0 && iy == 0) continue;
                            g.DrawString(s, f, sb, x + ix * d, y + iy * d);
                        }
                }
            }
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, x, y);
        }

        void DrawLabelRect(Graphics g, string s, Font f, Color c, RectangleF r, StringFormat sf, float k)
        {
            if (ShadowOn)
            {
                float d = Math.Max(1f, 1.05f * k);
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(235, colOutline.R, colOutline.G, colOutline.B)))
                {
                    for (int ix = -1; ix <= 1; ix++)
                        for (int iy = -1; iy <= 1; iy++)
                        {
                            if (ix == 0 && iy == 0) continue;
                            g.DrawString(s, f, sb, new RectangleF(r.X + ix * d, r.Y + iy * d, r.Width, r.Height), sf);
                        }
                }
            }
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, r, sf);
        }

        void PaintAll(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = settings.BgOpacity >= 0.999 ? TextRenderingHint.ClearTypeGridFit : TextRenderingHint.AntiAliasGridFit;
            int bgAlpha = (int)Math.Round(Math.Max(0.2, Math.Min(1.0, settings.BgOpacity)) * 255);
            g.Clear(Color.FromArgb(bgAlpha, colBg.R, colBg.G, colBg.B));

            // everything is laid out from a 760x292 design and scaled so text/bars grow with the window
            float k = ScaleFactor();

            // frame border (subtle when pinned; dashed accent when movable/resizable)
            if (pinned)
            {
                using (Pen bp = new Pen(colGrid)) g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);
            }
            else
            {
                using (Pen bp = new Pen(colAccent, Math.Max(2f, 1.6f * k))) { bp.DashStyle = DashStyle.Dash; g.DrawRectangle(bp, 1, 1, Width - 3, Height - 3); }
                // resize grip in the bottom-right corner
                using (Pen gp = new Pen(Color.FromArgb(150, colText), Math.Max(1.4f, 1.3f * k)))
                {
                    for (int i = 1; i <= 3; i++)
                        g.DrawLine(gp, Width - 4 * k - i * 5 * k, Height - 4 * k, Width - 4 * k, Height - 4 * k - i * 5 * k);
                }
            }

            // header
            using (Font tf = new Font("Segoe UI", 11.5f * k, FontStyle.Bold))
                DrawLabel(g, "Usage by Model", tf, colTitle, 16 * k, 7 * k, k);

            using (Font ef = new Font("Segoe UI", 9f * k))
            using (SolidBrush eb = new SolidBrush(Color.FromArgb(175, 182, 192)))
            {
                string ex = "Explore \u203A";
                SizeF es = g.MeasureString(ex, ef);
                exploreRect = new Rectangle(Width - (int)(16 * k) - (int)Math.Ceiling(es.Width), (int)(9 * k), (int)Math.Ceiling(es.Width), (int)Math.Ceiling(es.Height));
                DrawLabel(g, ex, ef, colAccent, exploreRect.X, exploreRect.Y, k);
            }

            // right side header stats: balance, burn rate, runway (dropped right-to-left if the window is narrow)
            {
                using (Font bf = new Font("Segoe UI", 9f * k))
                using (Font tf0 = new Font("Segoe UI", 11.5f * k, FontStyle.Bold))
                {
                    List<string> parts = new List<string>();
                    if (balance >= 0) parts.Add("Balance " + Money(balance));
                    if (avgPerDay > 0) parts.Add("~" + Money(avgPerDay) + "/day");
                    if (runwayDays >= 0) parts.Add(runwayDays >= 100 ? "100+ d left" : "~" + runwayDays.ToString(runwayDays < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " d left");
                    if (parts.Count > 0)
                    {
                        float minX = 16 * k + g.MeasureString("Usage by Model", tf0).Width + 14 * k;
                        while (parts.Count > 1)
                        {
                            string cand = string.Join("   \u00B7   ", parts.ToArray());
                            if (exploreRect.X - 14 * k - g.MeasureString(cand, bf).Width >= minX) break;
                            parts.RemoveAt(parts.Count - 1);
                        }
                        string text = string.Join("   \u00B7   ", parts.ToArray());
                        float bx = exploreRect.X - 14 * k - g.MeasureString(text, bf).Width;
                        Color bc;
                        bool low = balance >= 0 && (balance < 2.0 || (runwayDays >= 0 && runwayDays < 1.0));
                        if (low) bc = Color.FromArgb(240, 110, 100);
                        else if (balance >= 0 && balance < 5) bc = Color.FromArgb(250, 160, 110);
                        else bc = colBalance;
                        DrawLabel(g, text, bf, bc, bx, 9 * k, k);
                    }
                }
            }

            // footer status
            using (Font sf = new Font("Segoe UI", 8f * k))
            using (SolidBrush sbr = new SolidBrush(Color.FromArgb(110, 118, 128)))
            {
                string foot = "";
                if (errorText != null) foot = errorText;
                else if (lastUpdated != DateTime.MinValue)
                {
                    foot = "Updated " + lastUpdated.ToString("HH:mm") + "  |  " + rangeTitle;
                    if (todayTotal >= 0) foot += "  |  Today " + Money(todayTotal) + (avgPerDay > 0 ? " (avg " + Money(avgPerDay) + "/day)" : "");
                    if (mtdTotal >= 0) foot += "  |  This month " + Money(mtdTotal);
                    if (!pinned) foot += "  |  drag: move  ·  edges: resize  ·  right-click: menu";
                }
                else if (loading) foot = "Loading...";
                DrawLabel(g, Shorten(foot, 145), sf, colFooter, 16 * k, Height - 20 * k, k);
            }

            if (days.Count == 0)
            {
                string msg = errorText != null ? Shorten(errorText, 110) : (loading ? "Loading usage data..." : "No data");
                using (Font mf = new Font("Segoe UI", 10f * k))
                {
                    StringFormat c = new StringFormat(); c.Alignment = StringAlignment.Center; c.LineAlignment = StringAlignment.Center;
                    Color mc = errorText != null ? Color.FromArgb(248, 113, 113) : colText;
                    DrawLabelRect(g, msg, mf, mc, new RectangleF(40 * k, 40 * k, Width - 80 * k, Height - 90 * k), c, k);
                }
                return;
            }

            int pl = (int)Math.Round(54 * k), pt = (int)Math.Round(46 * k), pr = Width - (int)Math.Round(16 * k), pb = Height - (int)Math.Round(46 * k);
            int pw = pr - pl, ph = pb - pt;
            if (pw < 60 || ph < 40) return;

            double maxTotal = 0;
            foreach (Bucket d in days) if (d.Total > maxTotal) maxTotal = d.Total;
            if (maxTotal <= 0) maxTotal = 1;
            double step = NiceStep(maxTotal / 4.0);
            double yMax = step * 4;
            while (yMax < maxTotal) yMax += step;

            // grid + y labels
            using (Pen gp = new Pen(colGrid, 1f))
            {
                gp.DashStyle = DashStyle.Dash; gp.DashPattern = new float[] { 3, 4 };
                using (Font af = new Font("Segoe UI", 8.5f * k))
                using (StringFormat sfmt = new StringFormat())
                {
                    sfmt.Alignment = StringAlignment.Far; sfmt.LineAlignment = StringAlignment.Center;
                    for (int i = 0; i <= 4; i++)
                    {
                        double val = step * i;
                        int y = pb - (int)Math.Round(ph * (val / yMax));
                        g.DrawLine(gp, pl, y, pr, y);
                        DrawLabelRect(g, AxisMoney(val, step), af, colText, new RectangleF(0, y - 9 * k, pl - 10 * k, 18 * k), sfmt, k);
                    }
                }
            }

            // bars
            int n = days.Count;
            bool monthly = settings.Range == "12m";
            bool byHour = settings.Range == "1d";
            float stepX = pw / (float)n;
            float gapS = Math.Max(3f * k, stepX * 0.28f);
            float barW = stepX - gapS;
            if (barW < 3f * k) barW = 3f * k;
            for (int i = 0; i < n; i++)
            {
                Bucket d = days[i];
                float cx = pl + stepX * i + stepX / 2f;
                int rx = (int)Math.Round(cx - barW / 2f);
                int bw = (int)Math.Ceiling(barW);
                barRects[i] = new Rectangle(rx, pt, bw, ph);
                if (d.Total <= 0) continue;
                int colH = (int)Math.Round(ph * (d.Total / yMax));
                if (colH < 2) colH = 2;
                Rectangle colRect = new Rectangle(rx, pb - colH, bw, colH);
                using (GraphicsPath clip = RoundTop(colRect, 2.5f * k))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    double acc = 0;
                    for (int mi = 0; mi < models.Count; mi++)
                    {
                        double v;
                        if (!d.Models.TryGetValue(models[mi], out v) || v <= 0) continue;
                        int y1 = pb - (int)Math.Round(ph * (acc / yMax));
                        acc += v;
                        int y2 = pb - (int)Math.Round(ph * (acc / yMax));
                        if (y1 - y2 < 1) y2 = y1 - 1;
                        if (y2 < pt) y2 = pt;
                        using (SolidBrush b = new SolidBrush(modelColor[models[mi]]))
                            g.FillRectangle(b, rx, y2, bw, y1 - y2);
                    }
                    g.Restore(st);
                }
            }

            // x labels
            using (Font xf = new Font("Segoe UI", 8.5f * k))
            using (SolidBrush xb = new SolidBrush(Color.FromArgb(140, 148, 159)))
            {
                StringFormat cf = new StringFormat(); cf.Alignment = StringAlignment.Center; cf.LineAlignment = StringAlignment.Near;
                int lstep = 1;
                if (!monthly)
                {
                    float minGap = 58f * k;
                    while (stepX * lstep < minGap) lstep++;
                }
                for (int i = 0; i < n; i++)
                {
                    if ((n - 1 - i) % lstep != 0) continue;
                    string lbl;
                    if (byHour)
                    {
                        lbl = days[i].Date.ToString("HH", CultureInfo.InvariantCulture) + ":00";
                    }
                    else if (monthly)
                    {
                        lbl = days[i].Date.ToString("MMM", CultureInfo.InvariantCulture);
                        if (days[i].Date.Month == 1 || i == 0) lbl += " '" + days[i].Date.ToString("yy", CultureInfo.InvariantCulture);
                    }
                    else lbl = days[i].Date.ToString("MMM d", CultureInfo.InvariantCulture);
                    float cx = pl + stepX * i + stepX / 2f;
                    DrawLabelRect(g, lbl, xf, colText, new RectangleF(cx - 40 * k, pb + 7 * k, 80 * k, 18 * k), cf, k);
                }
            }

            // highlight the clicked bar
            if (selectedDay >= 0 && selectedDay < n && days[selectedDay].Total > 0)
            {
                Rectangle sr = barRects[selectedDay];
                using (Pen sp = new Pen(Color.FromArgb(120, 205, 220, 235), Math.Max(1.5f, 1.2f * k)))
                    g.DrawRectangle(sp, sr.X - 2, sr.Y + 1, sr.Width + 4, ph - 2);
            }

            // tooltip (hovered bar, or the clicked/pinned one)
            int tipDay = hoverDay >= 0 ? hoverDay : selectedDay;
            if (tipDay >= 0 && tipDay < n && days[tipDay].Total > 0 && !dragging)
            {
                DrawTooltip(g, days[tipDay], barRects[tipDay], pl, pr, monthly, k, byHour);
            }
        }

        static string ShortTokens(double v)
        {
            if (v >= 1e9) return (v / 1e9).ToString("0.0", CultureInfo.InvariantCulture) + "B";
            if (v >= 1e6) return (v / 1e6).ToString("0.0", CultureInfo.InvariantCulture) + "M";
            if (v >= 1e3) return (v / 1e3).ToString("0.0", CultureInfo.InvariantCulture) + "k";
            return v.ToString("0", CultureInfo.InvariantCulture);
        }

        static string FormatCount(double v)
        {
            if (v >= 1e6) return (v / 1e6).ToString("0.0", CultureInfo.InvariantCulture) + "M";
            if (v >= 1e4) return (v / 1e3).ToString("0.0", CultureInfo.InvariantCulture) + "k";
            return v.ToString("0", CultureInfo.InvariantCulture);
        }

        void DrawTooltip(Graphics g, Bucket d, Rectangle bar, int pl, int pr, bool monthly, float k, bool byHour)
        {
            List<KeyValuePair<string, double>> items = new List<KeyValuePair<string, double>>(d.Models);
            items.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b) { return b.Value.CompareTo(a.Value); });
            int shown = Math.Min(items.Count, 8);
            float rowH = 18f * k;
            int boxW = (int)Math.Min(420f * k, Math.Max(300f * k, pr - pl + 10));
            int boxH = (int)(32f * k + Math.Max(1, shown) * rowH + (items.Count > shown ? rowH : 0));
            int bx = bar.X + bar.Width / 2 + (int)(10 * k);
            if (bx + boxW > pr + 8) bx = bar.X - boxW - (int)(10 * k);
            if (bx < (int)(6 * k)) bx = (int)(6 * k);
            int by = (int)Math.Round(46 * k);
            Rectangle box = new Rectangle(bx, by, boxW, boxH);

            using (GraphicsPath p = RoundedRect(box, 6f * k))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(238, 24, 28, 34)))
            using (Pen pen = new Pen(Color.FromArgb(55, 64, 76)))
            {
                g.FillPath(fill, p);
                g.DrawPath(pen, p);
            }
            string head = byHour
                ? d.Date.ToString("HH:00", CultureInfo.InvariantCulture) + " - " + d.Date.AddHours(1).ToString("HH:00", CultureInfo.InvariantCulture)
                : (monthly ? d.Date.ToString("MMMM yyyy", CultureInfo.InvariantCulture) : d.Date.ToString("ddd, MMM d", CultureInfo.InvariantCulture));
            using (Font hf = new Font("Segoe UI", 9f * k, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.FromArgb(240, 242, 245)))
            {
                g.DrawString(head + "   " + Money(d.Total), hf, wb, box.X + 10 * k, box.Y + 8 * k);
                if (d.TotalTokens > 0)
                {
                    string ts = ShortTokens(d.TotalTokens) + " tok" + (d.TotalRequests > 0 ? "   " + FormatCount(d.TotalRequests) + " req" : "");
                    using (Font tf2 = new Font("Segoe UI", 8.5f * k))
                    using (SolidBrush tb2 = new SolidBrush(Color.FromArgb(175, 186, 200)))
                    using (StringFormat rf2 = new StringFormat())
                    {
                        rf2.Alignment = StringAlignment.Far;
                        rf2.FormatFlags = StringFormatFlags.NoWrap;
                        g.DrawString(ts, tf2, tb2, new RectangleF(box.X + boxW - 150 * k, box.Y + 10 * k, 142 * k, 16 * k), rf2);
                    }
                }
            }

            using (Font rf = new Font("Segoe UI", 8.5f * k))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(210, 216, 224)))
            using (StringFormat sf = new StringFormat())
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                int y = box.Y + (int)(26 * k);
                for (int i = 0; i < shown; i++)
                {
                    Color c;
                    if (!modelColor.TryGetValue(items[i].Key, out c)) c = colPalette[0];
                    float swR = 9f * k;
                    using (SolidBrush sb = new SolidBrush(c))
                        g.FillRectangle(sb, box.X + 10 * k, y + 4 * k, swR, swR);
                    g.DrawString(PrettyModel(items[i].Key), rf, tb, new RectangleF(box.X + 25 * k, y, boxW - 190 * k, rowH), sf);
                    ModelAgg ma;
                    if (d.Detail.TryGetValue(items[i].Key, out ma) && ma != null && ma.Tokens > 0)
                    {
                        StringFormat trfa = new StringFormat(); trfa.Alignment = StringAlignment.Far; trfa.FormatFlags = StringFormatFlags.NoWrap;
                        using (SolidBrush db = new SolidBrush(Color.FromArgb(150, 160, 174)))
                            g.DrawString(ShortTokens(ma.Tokens), rf, db, new RectangleF(box.X + boxW - 180 * k, y, 76 * k, rowH), trfa);
                    }
                    StringFormat right = new StringFormat(); right.Alignment = StringAlignment.Far;
                    g.DrawString(Money(items[i].Value), rf, tb, new RectangleF(box.X + boxW - 96 * k, y, 84 * k, rowH), right);
                    y += (int)Math.Round(rowH);
                }
                if (items.Count > shown)
                {
                    using (SolidBrush dim = new SolidBrush(Color.FromArgb(140, 148, 159)))
                        g.DrawString("+" + (items.Count - shown) + " more models", rf, dim, box.X + 25 * k, y);
                }
            }
        }

        // ---------- Mouse ----------

        int BarAt(Point p)
        {
            for (int i = 0; i < days.Count && i < barRects.Length; i++)
                if (barRects[i].Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                Point np = new Point(Cursor.Position.X - dragOffset.X, Cursor.Position.Y - dragOffset.Y);
                if (np.X != Location.X || np.Y != Location.Y) movedDuringDrag = true;
                Location = np;
                return;
            }
            int found = BarAt(e.Location);
            if (found >= 0 && days[found].Total <= 0) found = -1;
            if (found != hoverDay) { hoverDay = found; Repaint(); }
            Cursor = exploreRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverDay != -1) { hoverDay = -1; Repaint(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                SyncMenu();
                menu.Show(Cursor.Position);
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                if (!pinned)
                {
                    dragging = true; movedDuringDrag = false;
                    dragOffset = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
                    Capture = true;
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                if (dragging)
                {
                    dragging = false; Capture = false;
                    if (movedDuringDrag)
                    {
                        SaveState();
                        Repaint();
                        return;
                    }
                    // not moved: a plain click, fall through to the link check below
                }
                if (exploreRect.Contains(e.Location)) { OpenDashboard(); return; }
                // clicking a bar pins its details tooltip; clicking it again or elsewhere hides it
                int bi = BarAt(e.Location);
                if (bi >= 0 && bi < days.Count && days[bi].Total > 0) selectedDay = (selectedDay == bi ? -1 : bi);
                else selectedDay = -1;
                Repaint();
            }
        }

        // ---------- Offscreen render (verification): widget --render out.png [7d|30d|12m] ----------
        void FillDemoBucket(Bucket b, double total, string[] names, double[] w, Random rnd)
        {
            double[] share = new double[names.Length];
            double sum = 0;
            for (int i = 0; i < names.Length; i++) { share[i] = w[i] * (0.75 + rnd.NextDouble() * 0.5); sum += share[i]; }
            for (int i = 0; i < names.Length; i++)
            {
                ModelAgg ma = new ModelAgg();
                ma.Usage = Math.Round(total * share[i] / sum, 4);
                ma.Tokens = Math.Round(ma.Usage * (1200000 + rnd.Next(600000)));
                ma.Requests = Math.Round(ma.Usage * (90 + rnd.Next(60)));
                b.Models[names[i]] = ma.Usage;
                b.Detail[names[i]] = ma;
                b.Total += ma.Usage;
                b.TotalTokens += ma.Tokens;
                b.TotalRequests += ma.Requests;
            }
        }

        void BuildDemoData()
        {
            // Clearly synthetic data used only for screenshots / docs (--render-demo)
            string[] names = new string[] { "deepseek/deepseek-v4.1-flash", "google/gemini-3-flash", "anthropic/claude-sonnet-4.5", "openai/gpt-5-mini", "qwen/qwen3-235b-a22b", "meta-llama/llama-4-maverick" };
            double[] w = new double[] { 0.40, 0.22, 0.16, 0.10, 0.08, 0.04 };
            string range = settings.Range;
            DateTime today = DateTime.Now.Date;
            Random rnd = new Random(20261225);
            days = new List<Bucket>();
            if (range == "1d")
            {
                int cur = DateTime.Now.Hour;
                for (int h = 0; h < 24; h++)
                {
                    Bucket b = new Bucket(); b.Date = today.AddHours(h);
                    if (h <= cur)
                    {
                        double shape = 0.25 + 0.75 * Math.Sin(Math.PI * (h + 0.5) / 24.0);
                        double total = (h == cur ? 0.35 : 0.72) * shape * (0.8 + rnd.NextDouble() * 0.4) * 0.9;
                        FillDemoBucket(b, total, names, w, rnd);
                    }
                    days.Add(b);
                }
                rangeTitle = "Today (by hour)";
            }
            else if (range == "12m")
            {
                DateTime start = new DateTime(today.Year, today.Month, 1).AddMonths(-11);
                for (int i = 0; i < 12; i++)
                {
                    Bucket b = new Bucket(); b.Date = start.AddMonths(i);
                    double total = 45 + rnd.NextDouble() * 80 + i * 3.5;
                    FillDemoBucket(b, total, names, w, rnd);
                    days.Add(b);
                }
                rangeTitle = "Last 12 months";
            }
            else
            {
                int count = range == "7d" ? 7 : 30;
                DateTime start = today.AddDays(-(count - 1));
                for (int i = 0; i < count; i++)
                {
                    Bucket b = new Bucket(); b.Date = start.AddDays(i);
                    double total = 2.2 + rnd.NextDouble() * 3.4;
                    if (i == count - 1) total *= 0.55;
                    FillDemoBucket(b, total, names, w, rnd);
                    days.Add(b);
                }
                rangeTitle = count == 7 ? "Last 7 days" : "Last 30 days";
            }
            lastUpdated = DateTime.Now;
            errorText = null;
            balance = 18.42;
            mtdTotal = 64.85;
            RecomputeModels();
            ComputeStats();
        }

        public void RenderToDemo(string path, string rangeOverride)
        {
            suppressSave = true;
            if (!string.IsNullOrEmpty(rangeOverride)) settings.Range = rangeOverride;
            pinned = true;
            settings.BgOpacity = 1.0;
            ClientSize = new Size(Math.Max(MINW, settings.Width), Math.Max(MINH, settings.Height));
            IsExiting = true;
            BuildDemoData();
            Show();
            Application.DoEvents();
            Repaint(); Application.DoEvents();
            using (Bitmap bmp = new Bitmap(Width, Height))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            Close();
        }

        public void RenderTo(string path, string rangeOverride)
        {
            suppressSave = true;
            if (!string.IsNullOrEmpty(rangeOverride)) settings.Range = rangeOverride;
            pinned = false;
            ClientSize = new Size(Math.Max(MINW, settings.Width), Math.Max(MINH, settings.Height));
            IsExiting = true;
            try
            {
                string title; DateTime through;
                days = Fetch(apiKey, out title, out through);
                rangeTitle = title; lastUpdated = DateTime.Now; errorText = null;
                try { double? bb = FetchBalance(apiKey); if (bb.HasValue) balance = bb.Value; } catch { }
                try { double? mm = FetchMonthToDate(apiKey); if (mm.HasValue) mtdTotal = mm.Value; } catch { }
                RecomputeModels();
                ComputeStats();
            }
            catch (Exception ex) { errorText = ex.Message; }
            Show();
            Application.DoEvents();
            Repaint(); Application.DoEvents();
            using (Bitmap bmp = new Bitmap(Width, Height))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            Close();
        }

        // ---------- Lifecycle ----------

        void RealExit()
        {
            IsExiting = true;
            refreshTimer.Stop();
            if (!suppressSave)
            {
                if (WindowState == FormWindowState.Normal)
                {
                    settings.Left = Location.X; settings.Top = Location.Y;
                    settings.Width = Width; settings.Height = Height;
                }
                settings.Pinned = pinned; settings.HasPosition = true;
                settings.Save();
            }
            tray.Visible = false;
            tray.Dispose();
            Application.Exit();
        }

        bool IsExiting = false;

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !IsExiting)
            {
                e.Cancel = true;
                Visible = false;
                return;
            }
            SaveState();
            base.OnFormClosing(e);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (Mutex m = new Mutex(true, "OpenRouterUsageWidget_SingleInstance", out created))
            {
                if (!created) return;
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (args.Length >= 2 && args[0] == "--render")
                {
                    WidgetForm wf = new WidgetForm();
                    wf.RenderTo(args[1], args.Length >= 3 ? args[2] : null);
                    return;
                }
                if (args.Length >= 2 && args[0] == "--render-demo")
                {
                    WidgetForm wf = new WidgetForm();
                    wf.RenderToDemo(args[1], args.Length >= 3 ? args[2] : null);
                    return;
                }
                if (args.Length >= 1 && args[0] == "--settings-check")
                {
                    // layout self-check: report overlapping or clipped controls
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    using (SettingsForm f = new SettingsForm("x", "7d", 5, 0, 80, false, true, null, true))
                    {
                        f.CreateControl();
                        List<Control> cs = new List<Control>();
                        foreach (Control c in f.Controls) cs.Add(c);
                        int bad = 0;
                        for (int i = 0; i < cs.Count; i++)
                            for (int j = i + 1; j < cs.Count; j++)
                                if (cs[i].Bounds.IntersectsWith(cs[j].Bounds) && !(cs[i] is Label && cs[j] is Label))
                                { sb.AppendLine("OVERLAP " + cs[i].GetType().Name + " '" + cs[i].Text + "' " + cs[i].Bounds + " x " + cs[j].GetType().Name + " '" + cs[j].Text + "' " + cs[j].Bounds); bad++; }
                        foreach (Control c in cs)
                            if (c.Right > f.ClientSize.Width || c.Bottom > f.ClientSize.Height)
                            { sb.AppendLine("OUTSIDE " + c.GetType().Name + " '" + c.Text + "' " + c.Bounds); bad++; }
                        sb.AppendLine("controls=" + cs.Count + " problems=" + bad + " client=" + f.ClientSize);
                    }
                    File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "settings_check.txt"), sb.ToString());
                    return;
                }

                Application.Run(new WidgetForm());
            }
        }
    }
}
