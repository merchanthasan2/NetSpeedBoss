using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace NetSpeedBoss
{
    public enum SpeedUnit { Bytes, Bits }
    public enum DashTheme { Auto, Light, Dark }

    public class Settings
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetSpeedBoss");
        static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }
        /// <summary>Human-readable usage logs: Documents\NetSpeed Boss</summary>
        public static string LogDir
        {
            get
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrEmpty(docs)) docs = Dir;
                return Path.Combine(docs, "NetSpeed Boss");
            }
        }

        // ----- general -----
        public SpeedUnit Unit = SpeedUnit.Bits;
        public int IntervalMs = 1000;
        public string Adapter = "auto";          // "auto" | "all" | adapter Id
        // ----- taskbar meter -----
        public bool ShowOnTaskbar = true;
        public bool TaskbarAutoPlace = true;     // auto-fit into empty taskbar space (near weather bar)
        public int TaskbarOffset = 6;            // px between the meter and the notification area
        public float TaskbarFontSize = 9f;
        public string TaskbarFontName = "Segoe UI";
        public bool TaskbarBold = true;
        public bool TaskbarAutoColors = true;    // follow the Windows light/dark theme
        public Color TaskbarTextColor = Color.FromArgb(26, 26, 26);
        // ----- floating meter -----
        public bool ShowMeter = false;
        public bool AlwaysOnTop = true;
        public bool LockPosition = false;
        public bool HideOnFullscreen = true;
        public bool Horizontal = false;
        public bool ShowGraph = true;
        public bool ClickThrough = false;
        public int OpacityPct = 92;
        public float FontSize = 9f;
        public int X = int.MinValue, Y = int.MinValue;
        public Color DownColor = Color.FromArgb(70, 215, 120);
        public Color UpColor = Color.FromArgb(255, 165, 60);
        public Color BackColor = Color.FromArgb(22, 24, 29);
        public Color TextColor = Color.FromArgb(235, 238, 242);
        // ----- usage -----
        public double MonthlyLimitGB = 0;      // 0 = off
        public int MonthStartDay = 1;
        public string LimitWarnedPeriod = "";
        // ----- dashboard -----
        public int DashW = 900, DashH = 600;
        public bool WelcomeShown = false;
        public bool AutoCheckUpdates = true;
        public bool AnonymousStats = true;
        public string StatsReportedVersion = "";
        public DashTheme ThemeMode = DashTheme.Auto;
        // ----- game status HUD -----
        public bool GameHudAuto = true;
        public bool GameHudPinned = false;
        public int GameHudCorner = 0;
        public int GameHudOpacity = 88;
        public bool GameHudClickThrough = false;
        public int GameHudX = int.MinValue, GameHudY = int.MinValue;
        public bool GameHudRag = true;
        public int GameHudFpsGreen = 60, GameHudFpsAmber = 30;
        public int GameHudTempGreen = 72, GameHudTempAmber = 84;
        public int GameHudPingGreen = 50, GameHudPingAmber = 100;
        public int GameHudLoadAmber = 80, GameHudLoadRed = 92;
        public bool GameHudShowFps = true, GameHudShowGpu = true, GameHudShowCpu = true;
        public bool GameHudShowMem = true, GameHudShowSys = true, GameHudShowNet = true, GameHudShowGraph = true;
        public Color GameHudBackColor = Color.FromArgb(14, 16, 20);
        public Color GameHudBorderColor = Color.FromArgb(62, 70, 84);
        public Color GameHudTextColor = Color.FromArgb(240, 244, 248);
        public Color GameHudFpsColor = Color.FromArgb(56, 189, 248);
        public Color GameHudGpuColor = Color.FromArgb(74, 222, 128);
        public Color GameHudCpuColor = Color.FromArgb(96, 165, 250);
        public Color GameHudMemColor = Color.FromArgb(192, 132, 252);
        public Color GameHudSysColor = Color.FromArgb(45, 212, 191);
        public Color GameHudNetColor = Color.FromArgb(251, 191, 36);
        public bool GameHudStrip = false;
        public int GameHudLayout = 0; // 0=Narrow Bento+Dial, 1=Center-Dial Strip (3x), 2=Compact 1-Line Strip, 3=Wide Split Dial
        public int GameHudStripW = 780, GameHudStripH = 34, GameHudDialScale = 100;
        public bool GameHudLogSessions = true;
        // ----- v1.4 hotkeys, alerts & profiles -----
        public bool GlobalHotkeysEnabled = true;
        public string GameHudAltKey = "G";
        public bool AlertOnWanDrop = true;
        public double HogAlertMBps = 0;         // 0 = off; alert if a non-game app exceeds MB/s
        public bool HogAlertDuringGame = true;
        public string ProfilePreset = "Standard"; // Standard | Gaming | Travel
        public bool TrackOutages = true;
        public bool WatchNewLanDevices = false;
        public bool AlertNewNetworkApps = false;
        public double PlanDownMbps = 0, PlanUpMbps = 0;

        public static Settings Load()
        {
            Settings s = new Settings();
            bool hasFile = File.Exists(FilePath);
            bool seenAnonSetting = false;
            try
            {
                if (hasFile)
                {
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();
                        if (key == "AnonymousStats") seenAnonSetting = true;
                        FieldInfo f = typeof(Settings).GetField(key, BindingFlags.Public | BindingFlags.Instance);
                        if (f == null) continue;
                        try { f.SetValue(s, Parse(f.FieldType, val)); } catch { }
                    }
                }
            }
            catch { }
            if (!seenAnonSetting)
            {
                bool? regOptIn = StatsReporter.ReadInstallerOptIn();
                if (regOptIn.HasValue) s.AnonymousStats = regOptIn.Value;
            }
            if (s.IntervalMs < 250) s.IntervalMs = 250;
            if (s.OpacityPct < 20) s.OpacityPct = 20;
            if (s.FontSize < 6 || s.FontSize > 30) s.FontSize = 9f;
            if (s.MonthStartDay < 1 || s.MonthStartDay > 28) s.MonthStartDay = 1;
            if (s.GameHudStripW < 740) s.GameHudStripW = 740;
            if (s.GameHudStripH < 34) s.GameHudStripH = 34;
            if (s.GameHudDialScale < 75) s.GameHudDialScale = 75;
            if (s.GameHudDialScale > 175) s.GameHudDialScale = 175;
            if (s.GameHudLayout < 0 || s.GameHudLayout > 3) s.GameHudLayout = 0;
            if (s.GameHudStrip && s.GameHudLayout != 1 && s.GameHudLayout != 2) s.GameHudLayout = 1;
            s.GameHudStrip = (s.GameHudLayout == 1 || s.GameHudLayout == 2);
            if (string.IsNullOrEmpty(s.GameHudAltKey)) s.GameHudAltKey = "G";
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                foreach (FieldInfo f in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                    sb.Append(f.Name).Append('=').Append(Format(f.GetValue(this))).AppendLine();
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString());
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch { }
            StatsReporter.SyncOptInRegistry(AnonymousStats);
        }

        static object Parse(Type t, string v)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            if (t == typeof(string)) return v;
            if (t == typeof(int)) return int.Parse(v, ci);
            if (t == typeof(double)) return double.Parse(v, ci);
            if (t == typeof(float)) return float.Parse(v, ci);
            if (t == typeof(bool)) return bool.Parse(v);
            if (t == typeof(Color)) return Color.FromArgb(int.Parse(v, NumberStyles.HexNumber, ci));
            if (t.IsEnum) return Enum.Parse(t, v, true);
            throw new NotSupportedException();
        }

        static string Format(object o)
        {
            if (o is Color) return ((Color)o).ToArgb().ToString("X8");
            if (o is IFormattable) return ((IFormattable)o).ToString(null, CultureInfo.InvariantCulture);
            return o == null ? "" : o.ToString();
        }
    }
}
