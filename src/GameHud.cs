using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NetSpeedBoss
{
    /// <summary>
    /// Per-pixel-alpha in-game HUD supporting 4 selectable layouts:
    /// 0 = Narrow Bento + Flame Dial (296px),
    /// 1 = Right-Dial Telemetry Strip (3x large overhanging concentric dial on right corner),
    /// 2 = Single 1-Line Strip (text-only, no circle),
    /// 3 = Wide Split Dial + Bento.
    /// Features animated 6-tier thermal flame-trail concentric rings (GPU outer + MEM inner).
    /// </summary>
    public class GameHud : Form
    {
        readonly TrayApp app;
        readonly Font fHead = new Font("Segoe UI Semibold", 9.2f);
        readonly Font fMono = new Font("Consolas", 9.5f, FontStyle.Bold);
        readonly Font fSmall = new Font("Consolas", 8f);
        readonly Font fBadge = new Font("Segoe UI Semibold", 7.6f);

        public const int BentoW = 296, SplitW = 548, StripW = 740, StripH = 34, StripMaxW = 1920, StripMaxH = 84;
        static readonly long AnimStartQpc = Stopwatch.GetTimestamp();

        static readonly Color RagGreen = Color.FromArgb(74, 222, 128);
        static readonly Color RagAmber = Color.FromArgb(251, 191, 36);
        static readonly Color RagRed = Color.FromArgb(248, 113, 113);
        static readonly Color DownMint = Color.FromArgb(110, 231, 183);
        static readonly Color UpAmber = Color.FromArgb(253, 186, 116);

        struct ThermalStop
        {
            public double At;
            public string Name;
            public int R, G, B, CR, CG, CB;
            public ThermalStop(double at, string n, int r, int g, int b, int cr, int cg, int cb)
            { At = at; Name = n; R = r; G = g; B = b; CR = cr; CG = cg; CB = cb; }
        }

        static readonly ThermalStop[] ThermalStops = new ThermalStop[] {
            new ThermalStop(0.00, "Icy",         103, 232, 249, 224, 242, 254),
            new ThermalStop(0.22, "Cool",         52, 211, 153, 167, 243, 208),
            new ThermalStop(0.44, "Warm",        250, 204,  21, 254, 240, 138),
            new ThermalStop(0.64, "Warmer",      249, 115,  22, 253, 186, 116),
            new ThermalStop(0.82, "Hot",         239,  68,  68, 254, 202, 202),
            new ThermalStop(1.00, "Blazing Hot", 255,  69,   0, 255, 251, 200)
        };

        public GameHud(TrayApp app)
        {
            this.app = app;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "NetSpeed Boss Gaming HUD";
            ClientSize = ComputeSize(app.S);

            MouseDown += OnMouseDownDrag;
            MouseDoubleClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) app.ShowDashboard(5); };
            LocationChanged += delegate
            {
                if (!Visible) return;
                app.S.GameHudX = Left;
                app.S.GameHudY = Top;
            };
            Shown += delegate { RenderLayered(); };
            ApplySettings();
        }

        public static int CenterDialDiameter(Settings s)
        {
            int barH = Math.Max(StripH, Math.Min(StripMaxH, s.GameHudStripH));
            double ds = Math.Max(75, Math.Min(175, s.GameHudDialScale)) / 100.0;
            return Math.Max(82, Math.Min(210, (int)Math.Round(barH * 3.0 * ds)));
        }

        public static Size ComputeSize(Settings s) { return ComputeSize(s, true); }

        public static Size ComputeSize(Settings s, bool showDial)
        {
            int lay = s.GameHudLayout;
            if (lay == 1 || lay == 2)
            {
                int maxW = Math.Min(StripMaxW, Math.Max(StripW, Screen.PrimaryScreen.WorkingArea.Width - 16));
                int w = Math.Max(StripW, Math.Min(maxW, s.GameHudStripW));
                int h = Math.Max(StripH, Math.Min(StripMaxH, s.GameHudStripH));
                if (lay == 1 && showDial && s.GameHudShowFps)
                {
                    int dialD = CenterDialDiameter(s);
                    return new Size(w, Math.Max(h + 6, dialD + 18));
                }
                return new Size(w, h);
            }
            if (lay == 3)
            {
                int dh = s.GameHudShowFps ? (int)Math.Round(138 * Math.Max(0.85, Math.Min(1.25, s.GameHudDialScale / 100.0))) + 56 : 0;
                int rh = 18 + ((s.GameHudShowCpu || s.GameHudShowMem) ? 62 : 0) + (s.GameHudShowGpu ? 68 : 0) + ((s.GameHudShowSys || s.GameHudShowNet) ? 58 : 0);
                int body = Math.Max(140, Math.Max(dh, rh));
                int gh = s.GameHudShowGraph ? 56 : 8;
                return new Size(SplitW, 28 + body + gh);
            }
            // Layout 0: Narrow Bento + Flame Dial (296px wide)
            int y = 34;
            if (s.GameHudShowFps)
            {
                int dialD = (int)Math.Round(124 * Math.Max(0.8, Math.Min(1.35, s.GameHudDialScale / 100.0)));
                y += dialD + 72;
            }
            if (s.GameHudShowCpu || s.GameHudShowMem) y += 68;
            if (s.GameHudShowGpu) y += 74;
            if (s.GameHudShowSys || s.GameHudShowNet) y += 64;
            if (s.GameHudShowGraph) y += 58;
            return new Size(BentoW, Math.Max(110, y + 6));
        }

        public static int ComputeHeight(Settings s) { return ComputeSize(s).Height; }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80000 /*WS_EX_LAYERED*/ | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                if (app != null && app.S.GameHudClickThrough) cp.ExStyle |= 0x20;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public void RecreateForClickThrough()
        {
            if (IsHandleCreated) { RecreateHandle(); if (Visible) RenderLayered(); }
        }

        public void ApplySettings()
        {
            Settings s = app.S;
            TopMost = true;
            ContextMenuStrip = app.Menu;
            Size sz = ComputeSize(s, app.Game.GameActive);
            if (ClientSize != sz) ClientSize = sz;

            if (s.GameHudX == int.MinValue || !OnAnyScreen(new Rectangle(s.GameHudX, s.GameHudY, sz.Width, sz.Height)))
                PlaceInCorner(s.GameHudCorner);
            else
                Location = new Point(s.GameHudX, s.GameHudY);
            if (Visible) RenderLayered();
        }

        public void PlaceInCorner(int corner)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Size sz = ComputeSize(app.S, app != null && app.Game != null && app.Game.GameActive);
            const int m = 16;
            if (app.S.GameHudLayout == 1 || app.S.GameHudLayout == 2)
            {
                int x = wa.Left + Math.Max(m, (wa.Width - sz.Width) / 2);
                int y = (corner >= 2) ? wa.Bottom - sz.Height - m : wa.Top + m;
                app.S.GameHudX = x; app.S.GameHudY = y;
                Location = new Point(x, y);
                return;
            }
            int cx = wa.Left + m, cy = wa.Top + m;
            switch (corner)
            {
                case 1: cx = wa.Right - sz.Width - m; cy = wa.Top + m; break;
                case 2: cx = wa.Left + m; cy = wa.Bottom - sz.Height - m; break;
                case 3: cx = wa.Right - sz.Width - m; cy = wa.Bottom - sz.Height - m; break;
            }
            app.S.GameHudX = cx; app.S.GameHudY = cy;
            Location = new Point(cx, cy);
        }

        static bool OnAnyScreen(Rectangle r)
        {
            foreach (Screen sc in Screen.AllScreens)
                if (sc.Bounds.IntersectsWith(r)) return true;
            return false;
        }

        public void RefreshOverlay()
        {
            Size sz = ComputeSize(app.S, app.Game.GameActive);
            if (ClientSize != sz)
            {
                if (Visible && ClientSize.Height != sz.Height)
                {
                    int midY = Top + ClientSize.Height / 2;
                    Screen sc = Screen.FromPoint(new Point(Left + ClientSize.Width / 2, midY));
                    Rectangle wa = sc.WorkingArea;
                    int newTop = Math.Max(wa.Top + 4, Math.Min(wa.Bottom - sz.Height - 4, midY - sz.Height / 2));
                    Top = newTop;
                }
                ClientSize = sz;
            }
            if (Visible)
            {
                RenderLayered();
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }

        void RenderLayered()
        {
            if (!IsHandleCreated) return;
            Size sz = ClientSize;
            if (sz.Width < 20 || sz.Height < 20) sz = ComputeSize(app.S, app.Game.GameActive);
            int bgAlpha = Math.Max(1, Math.Min(255, (int)Math.Round(app.S.GameHudOpacity * 2.55)));
            using (Bitmap bmp = new Bitmap(sz.Width, sz.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    PaintHud(g, new Rectangle(0, 0, sz.Width, sz.Height), app, app.Game, fHead, fMono, fSmall, fBadge, false, bgAlpha);
                }
                Native.PresentLayered(Handle, Left, Top, bmp);
            }
        }

        void OnMouseDownDrag(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || app.S.GameHudClickThrough) return;
            Native.ReleaseCapture();
            Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, new IntPtr(Native.HTCAPTION), IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x0084;
            const int WM_SIZING = 0x0214;
            const int WM_EXITSIZEMOVE = 0x0232;
            const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTBOTTOM = 15, HTBOTTOMRIGHT = 17;
            bool isStrip = app != null && (app.S.GameHudLayout == 1 || app.S.GameHudLayout == 2);

            if (m.Msg == WM_NCHITTEST && isStrip && !app.S.GameHudClickThrough)
            {
                Point pt = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                bool l = pt.X <= 7, r = pt.X >= ClientSize.Width - 9;
                if (app.S.GameHudLayout == 2)
                {
                    bool t = pt.Y <= 5, b = pt.Y >= ClientSize.Height - 6;
                    if (r && b) { m.Result = new IntPtr(HTBOTTOMRIGHT); return; }
                    if (r) { m.Result = new IntPtr(HTRIGHT); return; }
                    if (l) { m.Result = new IntPtr(HTLEFT); return; }
                    if (b) { m.Result = new IntPtr(HTBOTTOM); return; }
                    if (t) { m.Result = new IntPtr(HTTOP); return; }
                }
                else
                {
                    if (r) { m.Result = new IntPtr(HTRIGHT); return; }
                    if (l) { m.Result = new IntPtr(HTLEFT); return; }
                }
            }
            if (m.Msg == WM_SIZING && isStrip)
            {
                Native.RECT r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                int maxW = Math.Min(StripMaxW, Math.Max(StripW, Screen.PrimaryScreen.WorkingArea.Width - 16));
                int w = Math.Max(StripW, Math.Min(maxW, r.Right - r.Left));
                int edge = m.WParam.ToInt32();
                if (edge == 1 || edge == 4 || edge == 7) r.Left = r.Right - w; else r.Right = r.Left + w;
                if (app.S.GameHudLayout == 2)
                {
                    int h = Math.Max(StripH, Math.Min(StripMaxH, r.Bottom - r.Top));
                    if (edge == 3 || edge == 4 || edge == 5) r.Top = r.Bottom - h; else r.Bottom = r.Top + h;
                    app.S.GameHudStripH = h;
                }
                Marshal.StructureToPtr(r, m.LParam, false);
                app.S.GameHudStripW = w;
                m.Result = new IntPtr(1);
                return;
            }
            if (m.Msg == WM_EXITSIZEMOVE && isStrip)
            {
                app.S.GameHudStripW = Math.Max(StripW, Math.Min(StripMaxW, ClientSize.Width));
                if (app.S.GameHudLayout == 2)
                    app.S.GameHudStripH = Math.Max(StripH, Math.Min(StripMaxH, ClientSize.Height));
                app.S.GameHudX = Left;
                app.S.GameHudY = Top;
                app.Changed();
            }
            if (m.Msg == Native.WM_MOVING)
            {
                Native.RECT r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                int w = r.Right - r.Left, h = r.Bottom - r.Top;
                Screen sc = Screen.FromPoint(new Point(r.Left + w / 2, r.Top + h / 2));
                const int snap = 14;
                foreach (Rectangle a in new Rectangle[] { sc.WorkingArea, sc.Bounds })
                {
                    if (Math.Abs(r.Left - a.Left) < snap) { r.Left = a.Left; r.Right = a.Left + w; }
                    if (Math.Abs(r.Right - a.Right) < snap) { r.Right = a.Right; r.Left = a.Right - w; }
                    if (Math.Abs(r.Top - a.Top) < snap) { r.Top = a.Top; r.Bottom = a.Top + h; }
                    if (Math.Abs(r.Bottom - a.Bottom) < snap) { r.Bottom = a.Bottom; r.Top = a.Bottom - h; }
                }
                Marshal.StructureToPtr(r, m.LParam, false);
                m.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Visible && IsHandleCreated && app != null && (app.S.GameHudLayout == 1 || app.S.GameHudLayout == 2))
                RenderLayered();
        }

        // ---- Thermal 6-Stage Palette: Icy -> Cool -> Warm -> Warmer -> Hot -> Blazing Hot ----
        static void ThermalAt(double t01, out Color col, out Color core, out string stageName)
        {
            double t = Math.Max(0.0, Math.Min(1.0, t01));
            for (int i = 0; i < ThermalStops.Length - 1; i++)
            {
                ThermalStop a = ThermalStops[i], b = ThermalStops[i + 1];
                if (t <= b.At)
                {
                    double k = (t - a.At) / Math.Max(0.0001, b.At - a.At);
                    col = Color.FromArgb(255,
                        (int)Math.Round(a.R + (b.R - a.R) * k),
                        (int)Math.Round(a.G + (b.G - a.G) * k),
                        (int)Math.Round(a.B + (b.B - a.B) * k));
                    core = Color.FromArgb(255,
                        (int)Math.Round(a.CR + (b.CR - a.CR) * k),
                        (int)Math.Round(a.CG + (b.CG - a.CG) * k),
                        (int)Math.Round(a.CB + (b.CB - a.CB) * k));
                    stageName = Math.Abs(t - a.At) < Math.Abs(t - b.At) ? a.Name : b.Name;
                    return;
                }
            }
            ThermalStop last = ThermalStops[ThermalStops.Length - 1];
            col = Color.FromArgb(255, last.R, last.G, last.B);
            core = Color.FromArgb(255, last.CR, last.CG, last.CB);
            stageName = last.Name;
        }

        static double PhaseSec()
        {
            return (Stopwatch.GetTimestamp() - AnimStartQpc) / (double)Math.Max(1L, Stopwatch.Frequency);
        }

        static Color RagHigherBetter(double val, double greenMin, double amberMin, Color fallback, bool rag)
        {
            if (!rag) return fallback;
            if (val >= greenMin) return RagGreen;
            if (val >= amberMin) return RagAmber;
            return RagRed;
        }

        static void DrawTxt(Graphics g, string text, Font f, Rectangle r, Color c, StringAlignment align)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, c)))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, f, b, r, sf);
            }
        }

        static void DrawTxtF(Graphics g, string text, Font f, RectangleF r, Color c, StringAlignment align)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, c)))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, f, b, r, sf);
            }
        }

        struct Run
        {
            public string Text;
            public Color Color;
            public Font Font;
            public Run(string t, Color c, Font f) { Text = t; Color = c; Font = f; }
        }

        static void DrawRuns(Graphics g, int x, int y, int maxX, int h, params Run[] runs)
        {
            if (maxX <= x) return;
            int cur = x;
            Region prevClip = g.Clip;
            g.SetClip(new Rectangle(x, y, maxX - x, h), CombineMode.Intersect);
            try
            {
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    sf.Alignment = StringAlignment.Near;
                    sf.LineAlignment = StringAlignment.Center;
                    for (int i = 0; i < runs.Length; i++)
                    {
                        if (string.IsNullOrEmpty(runs[i].Text) || cur >= maxX) continue;
                        int tw = (int)Math.Ceiling(g.MeasureString(runs[i].Text, runs[i].Font, 2000, sf).Width);
                        int avail = maxX - cur;
                        if (avail <= 4) break;
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(255, runs[i].Color)))
                            g.DrawString(runs[i].Text, runs[i].Font, br, new Rectangle(cur, y, avail, h), sf);
                        cur += tw;
                    }
                }
            }
            finally { g.Clip = prevClip; prevClip.Dispose(); }
        }

        static Color CoolMemAt(double f01)
        {
            // Distinct cool Cyan -> Electric Violet -> Bright Magenta curve for Inner Memory Ring
            double t = Math.Max(0.0, Math.Min(1.0, f01));
            if (t < 0.5)
            {
                double k = t / 0.5;
                return Color.FromArgb(255,
                    (int)Math.Round(56 + (139 - 56) * k),
                    (int)Math.Round(189 + (92 - 189) * k),
                    (int)Math.Round(248 + (246 - 248) * k));
            }
            else
            {
                double k = (t - 0.5) / 0.5;
                return Color.FromArgb(255,
                    (int)Math.Round(139 + (232 - 139) * k),
                    (int)Math.Round(92 + (121 - 92) * k),
                    (int)Math.Round(246 + (249 - 246) * k));
            }
        }

        /// <summary>
        /// Draws an animated arc ring: coolCyanViolet=false uses the 6-stage Icy->Blazing Hot thermal flame
        /// palette (Outer GPU %); coolCyanViolet=true uses a distinct Cyan->Violet->Magenta trail (Inner MEM %).
        /// </summary>
        static void DrawFlameRing(Graphics g, float cx, float cy, float r, float lineW, double pct, double heatT, double phaseSec, int ringSeed, bool coolCyanViolet)
        {
            if (r < 4f) return;
            double clamped = Math.Max(2.0, Math.Min(100.0, pct));
            float sweepDeg = (float)(clamped / 100.0 * 360.0);
            const float startDeg = -90f;

            // Track groove
            using (Pen track = new Pen(Color.FromArgb(34, 148, 163, 184), lineW))
                g.DrawEllipse(track, cx - r, cy - r, r * 2f, r * 2f);

            // Gradient trail along arc
            int steps = Math.Max(18, Math.Min(42, (int)(sweepDeg / 8f)));
            for (int i = 0; i < steps; i++)
            {
                double f0 = i / (double)steps;
                double f1 = Math.Min(1.0, (i + 1.25) / steps);
                float a0 = startDeg + (float)(sweepDeg * f0);
                float span = Math.Max(1.5f, (float)(sweepDeg * (f1 - f0)));
                double segHeat = heatT * (0.20 + 0.80 * Math.Pow(f0, 0.85));
                Color sc;
                if (coolCyanViolet) sc = CoolMemAt(Math.Min(1.0, 0.15 + 0.85 * Math.Pow(f0, 0.75) * Math.Max(0.45, heatT)));
                else { Color score; string sname; ThermalAt(segHeat, out sc, out score, out sname); }
                int alpha = Math.Max(65, Math.Min(255, (int)Math.Round((0.36 + 0.64 * Math.Pow(f0, 0.6)) * 255.0)));
                float segW = lineW * (float)(0.72 + 0.32 * f0);
                using (Pen sp = new Pen(Color.FromArgb(alpha, sc), segW))
                {
                    sp.StartCap = LineCap.Round;
                    sp.EndCap = LineCap.Round;
                    g.DrawArc(sp, cx - r, cy - r, r * 2f, r * 2f, a0, span);
                }
            }

            // Tip coordinates & glow
            double tipRad = (startDeg + sweepDeg) * Math.PI / 180.0;
            float tipX = cx + (float)Math.Cos(tipRad) * r;
            float tipY = cy + (float)Math.Sin(tipRad) * r;
            Color headCol, headCore;
            if (coolCyanViolet)
            {
                headCol = CoolMemAt(Math.Max(0.45, heatT));
                headCore = Color.FromArgb(255, 245, 225, 255);
            }
            else { string tmpName; ThermalAt(heatT, out headCol, out headCore, out tmpName); }

            for (int h = 2; h >= 1; h--)
            {
                float hr = lineW * (h == 2 ? 1.8f : 1.12f);
                int ha = h == 2 ? 50 : 110;
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(ha, headCol)))
                    g.FillEllipse(hb, tipX - hr, tipY - hr, hr * 2f, hr * 2f);
            }

            // Animated trailing flame wisps (especially vivid on outer GPU flame ring)
            int wisps = coolCyanViolet ? 3 : 4;
            for (int k = 0; k < wisps; k++)
            {
                double flick = Math.Sin(phaseSec * (7.5 + k * 2.2) + k * 1.7 + ringSeed * 1.9);
                double backArc = (3.5 + k * 4.5) * (0.7 + 0.4 * heatT) / Math.Max(10.0, r);
                double ta = tipRad - backArc;
                float tr = r + (float)(flick * (0.9 + heatT * 1.8) + (k - 1.5) * 0.45);
                float wx = cx + (float)Math.Cos(ta) * tr;
                float wy = cy + (float)Math.Sin(ta) * tr;
                float wr = Math.Max(1.0f, lineW * 0.55f * (1f - k * 0.18f));
                Color wc;
                if (coolCyanViolet) wc = headCol;
                else { Color wcore; string wn; ThermalAt(Math.Max(0, heatT - k * 0.13), out wc, out wcore, out wn); }
                int wa = Math.Max(45, 200 - k * 45);
                using (SolidBrush wb = new SolidBrush(Color.FromArgb(wa, k == 0 ? headCore : wc)))
                    g.FillEllipse(wb, wx - wr, wy - wr, wr * 2f, wr * 2f);
            }

            // Drifting ember sparks
            int sparkCount = coolCyanViolet ? 3 : (r >= 30f ? 7 : 4);
            for (int e = 0; e < sparkCount; e++)
            {
                double speed = 0.75 + (e % 3) * 0.35;
                double life = (phaseSec * speed + e * 0.37 + ringSeed * 0.53) % 1.0;
                double backAngle = life * (0.26 + heatT * 0.44);
                double sa = tipRad - backAngle;
                double jitter = ((e % 2 == 0 ? 1 : -1) * (2.0 + (e % 3) * 1.5)) * life + Math.Sin(phaseSec * 6.5 + e) * 1.1;
                float sx = cx + (float)Math.Cos(sa) * (r + (float)jitter);
                float sy = cy + (float)Math.Sin(sa) * (r + (float)jitter);
                float sz = Math.Max(0.9f, (float)((1.1 + (e % 2) * 0.8) * (1.0 - life * 0.55) * (r >= 30 ? 1.0 : 0.75)));
                Color ec;
                if (coolCyanViolet) ec = headCol;
                else { Color ecore; string en; ThermalAt(Math.Max(0, heatT - life * 0.25), out ec, out ecore, out en); }
                int ea = Math.Max(20, Math.Min(230, (int)Math.Round((1.0 - life) * (95 + heatT * 150))));
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(ea, life < 0.22 ? headCore : ec)))
                    g.FillEllipse(sb, sx - sz, sy - sz, sz * 2f, sz * 2f);
            }

            // Core tip bead
            float cr = lineW * 0.44f;
            using (SolidBrush cb = new SolidBrush(headCore))
                g.FillEllipse(cb, tipX - cr, tipY - cr, cr * 2f, cr * 2f);
        }

        static void DrawRingCalloutTag(Graphics g, float cx, float cy, string text, Color col, Font f)
        {
            SizeF ms = g.MeasureString(text, f);
            float w = ms.Width + 9f, h = Math.Max(13f, ms.Height + 2f);
            RectangleF r = new RectangleF(cx - w / 2f, cy - h / 2f, w, h);
            using (GraphicsPath gp = BrandArt.Round(r, h / 2f))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(245, 13, 16, 23)))
            using (Pen bd = new Pen(Color.FromArgb(200, col), 1f))
            {
                g.FillPath(bg, gp);
                g.DrawPath(bd, gp);
            }
            Color textCol = Color.FromArgb(255, Math.Min(255, col.R + 40), Math.Min(255, col.G + 40), Math.Min(255, col.B + 40));
            DrawTxtF(g, text, f, r, textCol, StringAlignment.Center);
        }

        static void DrawConcentricFpsDial(Graphics g, float cx, float cy, float size, double fps, int hz, double gpuU, double gpuHeatT,
            double memU, double memHeatT, bool showFps, bool isAdmin, Color muted, Settings s, double phase)
        {
            float rOut = size * 0.42f;
            float rIn = size * 0.305f;
            float wOut = Math.Max(3.2f, size * 0.056f);
            float wIn = Math.Max(2.6f, size * 0.044f);

            // Outer circle = GPU % (Icy->Blazing thermal flame trail)
            DrawFlameRing(g, cx, cy, rOut, wOut, gpuU >= 0 ? gpuU : 4, gpuHeatT, phase, 0, false);
            // Inner circle = Memory % (distinct Cyan->Violet->Magenta trail)
            DrawFlameRing(g, cx, cy, rIn, wIn, memU >= 0 ? memU : 4, memHeatT, phase, 1, true);

            // Clean unobtrusive center bezel ring
            if (size >= 78f)
            {
                float rBezel = size * 0.23f;
                using (Pen bz = new Pen(Color.FromArgb(38, 255, 255, 255), 1f))
                    g.DrawEllipse(bz, cx - rBezel, cy - rBezel, rBezel * 2f, rBezel * 2f);
            }

            // Center ALWAYS displays FPS only (never GPU %, never ADM)
            bool hasFps = fps > 0.5;
            Color fpsCol = hasFps ? RagHigherBetter(fps, s.GameHudFpsGreen, s.GameHudFpsAmber, s.GameHudFpsColor, s.GameHudRag) : muted;
            float bigPt = size >= 78f ? Math.Max(12f, Math.Min(28f, size * 0.19f)) : Math.Max(6.5f, size * 0.185f);
            string mainTxt = hasFps ? fps.ToString("0") : "--";
            using (Font fBig = new Font("Segoe UI", bigPt, FontStyle.Bold))
            {
                float yOff = size >= 78f ? -size * 0.032f : 0f;
                DrawTxtF(g, mainTxt, fBig, new RectangleF(cx - size * 0.32f, cy - size * 0.19f + yOff, size * 0.64f, size * 0.38f), fpsCol, StringAlignment.Center);
            }
            if (size >= 78f)
            {
                float subPt = Math.Max(5.8f, Math.Min(8.5f, size * 0.062f));
                using (Font fSub = new Font("Consolas", subPt, FontStyle.Bold))
                    DrawTxtF(g, "FPS", fSub, new RectangleF(cx - size * 0.25f, cy + size * 0.082f, size * 0.50f, size * 0.12f), muted, StringAlignment.Center);

                // Direct on-ring callout tags so each circle clearly identifies what it shows
                Color gCol, gCore; string gStage;
                ThermalAt(gpuHeatT, out gCol, out gCore, out gStage);
                Color mCol = CoolMemAt(Math.Max(0.45, memHeatT));
                float tagPt = Math.Max(5.6f, Math.Min(7.8f, size * 0.056f));
                using (Font fTag = new Font("Consolas", tagPt, FontStyle.Bold))
                {
                    DrawRingCalloutTag(g, cx, cy - rOut, "GPU " + (gpuU >= 0 ? gpuU.ToString("0") + "%" : "--"), gCol, fTag);
                    DrawRingCalloutTag(g, cx, cy + rIn, "MEM " + memU.ToString("0") + "%", mCol, fTag);
                }
            }
        }

        static void DrawBentoCard(Graphics g, Rectangle r, Color accentCol, Color borderCol, int bgAlpha)
        {
            int cardAlpha = Math.Max(45, Math.Min(215, (int)Math.Round(bgAlpha * 0.72)));
            using (GraphicsPath gp = BrandArt.Round(new RectangleF(r.X, r.Y, r.Width, r.Height), 7))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(cardAlpha, 18, 22, 32)))
            using (Pen border = new Pen(Color.FromArgb(80, Color.FromArgb(
                (accentCol.R + borderCol.R) / 2, (accentCol.G + borderCol.G) / 2, (accentCol.B + borderCol.B) / 2)), 1f))
            {
                g.FillPath(fill, gp);
                Region prev = g.Clip;
                g.SetClip(gp);
                using (SolidBrush bar = new SolidBrush(Color.FromArgb(225, accentCol)))
                    g.FillRectangle(bar, r.X, r.Y, 2.5f, r.Height);
                g.Clip = prev;
                g.DrawPath(border, gp);
            }
        }

        static void DrawProgressBar(Graphics g, Rectangle r, double pct, Color cStart, Color cEnd)
        {
            double p = Math.Max(0, Math.Min(100, pct));
            using (GraphicsPath bg = BrandArt.Round(r, r.Height / 2f))
            using (SolidBrush tr = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                g.FillPath(tr, bg);
            int fw = Math.Max(0, (int)Math.Round(r.Width * (p / 100.0)));
            if (fw >= 2)
            {
                Rectangle fr = new Rectangle(r.X, r.Y, fw, r.Height);
                using (GraphicsPath fp = BrandArt.Round(fr, r.Height / 2f))
                using (LinearGradientBrush lb = new LinearGradientBrush(fr, cStart, cEnd, LinearGradientMode.Horizontal))
                    g.FillPath(lb, fp);
            }
        }

        static void DrawTempBadge(Graphics g, int rightX, int y, string text, Color col, Font f)
        {
            DrawTempBadgeRect(g, rightX, y, text, col, f, true);
        }

        static void DrawTempBadgeLeft(Graphics g, int leftX, int y, string text, Color col, Font f)
        {
            DrawTempBadgeRect(g, leftX, y, text, col, f, false);
        }

        static void DrawTempBadgeRect(Graphics g, int anchorX, int y, string text, Color col, Font f, bool alignRight)
        {
            int tw = (int)Math.Ceiling(g.MeasureString(text, f).Width) + 9;
            Rectangle r = new Rectangle(alignRight ? (anchorX - tw) : anchorX, y, tw, 15);
            using (GraphicsPath gp = BrandArt.Round(r, 4))
            using (SolidBrush fb = new SolidBrush(Color.FromArgb(32, col)))
            using (Pen pb = new Pen(Color.FromArgb(95, col), 1f))
            {
                g.FillPath(fb, gp);
                g.DrawPath(pb, gp);
            }
            DrawTxt(g, text, f, r, col, StringAlignment.Center);
        }

        public static void PaintHud(Graphics g, Rectangle rc, TrayApp app, GameTelemetry t,
            Font fHead, Font fMono, Font fSmall, Font fBadge, bool useSampleIfIdle, int bgAlpha)
        {
            Settings s = app.S;
            bool sample = useSampleIfIdle && !t.GameActive;
            double phase = PhaseSec();

            string gameTitle = sample ? "ForzaHorizon5 (Preview)"
                : (t.GameActive && t.GameName.Length > 0 ? t.GameName : (t.GpuName.Length > 0 ? t.GpuName : "Gaming HUD"));
            int scrW = t.ScreenW, scrH = t.ScreenH, hz = t.RefreshHz;
            double fps = sample ? 124.2 : t.Fps, fpsMin = sample ? 98 : t.FpsMin, fpsMax = sample ? 142 : t.FpsMax, fms = sample ? 8.1 : t.FrameMs;
            double fps1Low = sample ? 106.4 : t.Fps1PctLow;
            double cpuU = sample ? 48 : t.CpuUtil, cpuGhz = sample ? 4.6 : t.CpuGhz, cpuT = sample ? 66 : t.CpuTempC;
            double[] cores = sample ? new double[] { 64, 42, 84, 38, 72, 55, 29, 93, 46, 39, 68, 25 } : t.CoreUtils;
            double memU = sample ? 54 : t.MemUtil, memT = sample ? 41 : t.MemTempC;
            long memUsed = sample ? 36800000000L : t.MemUsedBytes, memTotal = sample ? 68719476736L : t.MemTotalBytes;
            long gameMem = sample ? 6950000000L : t.GameMemBytes;
            double gpuU = sample ? 86 : t.GpuUtil, gpuT = sample ? 79 : t.GpuTempC, gpuF = sample ? 66 : t.GpuFanPct, gpuP = sample ? 182 : t.GpuPowerW;
            int gpuClk = sample ? 2685 : t.GpuClockMhz;
            long vUsed = sample ? 7420 : t.VramUsedMB, vTot = sample ? 12282 : t.VramTotalMB;
            double sysT = sample ? 38 : t.SysTempC;
            string sysFan = sample ? "1380 / 960 RPM" : t.SysFanSummary;
            double netRx = sample ? 840000 : t.GameRx, netTx = sample ? 145000 : t.GameTx;
            long pingMs = sample ? 24 : t.PingMs;
            string pingLbl = sample ? "Srv" : (t.PingLabel == "Game Srv" ? "Srv" : "Net");

            // Compute normalized thermal intensity (0..1) across Icy -> Blazing Hot
            double tempHeat = gpuT >= 0 ? Math.Max(0, Math.Min(1, (gpuT - 34.0) / 56.0)) : 0.25;
            double gpuHeatT = gpuU >= 0 ? Math.Max(tempHeat * 0.85, gpuU / 100.0) : tempHeat;
            double memHeatT = Math.Max(memT > 0 ? (memT - 30.0) / 52.0 : tempHeat * 0.45, memU / 100.0);
            double cpuHeatT = cpuT > 0 ? Math.Max((cpuT - 36.0) / 56.0, cpuU / 100.0 * 0.85) : Math.Max(0.12, cpuU / 100.0);
            double sysHeatT = sysT > 0 ? Math.Max(0, Math.Min(1, (sysT - 28.0) / 52.0)) : 0.2;

            Color bg = Color.FromArgb(Math.Max(1, Math.Min(255, bgAlpha)), s.GameHudBackColor);
            Color fg = Color.FromArgb(255, s.GameHudTextColor);
            Color muted = Color.FromArgb(225, Math.Min(255, fg.R / 2 + 112), Math.Min(255, fg.G / 2 + 112), Math.Min(255, fg.B / 2 + 118));
            Color borderCol = Color.FromArgb(Math.Max(140, Math.Min(255, bgAlpha + 85)), s.GameHudBorderColor);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            bool showCircle = (t.GameActive || sample) && s.GameHudShowFps;
            if (s.GameHudLayout == 1)
            {
                PaintCenterDialStrip(g, rc, s, showCircle, app.IsAdmin, bg, fg, muted, borderCol, bgAlpha,
                    fps, fps1Low, hz, cpuU, cpuT, cpuHeatT, memU, memUsed, memTotal, memT, memHeatT,
                    gpuU, gpuT, gpuHeatT, vUsed, vTot, sysT, sysHeatT, sysFan, gpuF, netRx, netTx, pingMs, phase);
                g.SmoothingMode = SmoothingMode.None;
                return;
            }
            if (s.GameHudLayout == 2)
            {
                using (GraphicsPath p = BrandArt.Round(new RectangleF(rc.X, rc.Y, rc.Width - 1, rc.Height - 1), 8))
                using (SolidBrush bb = new SolidBrush(bg))
                using (Pen bp = new Pen(borderCol)) { g.FillPath(bb, p); g.DrawPath(bp, p); }
                PaintCompactStrip(g, rc, s, showCircle, app.IsAdmin, fg, muted, borderCol,
                    fps, fps1Low, hz, cpuU, cpuT, cpuHeatT, memU, memUsed, memTotal, memT, memHeatT,
                    gpuU, gpuT, gpuHeatT, vUsed, vTot, sysT, sysHeatT, sysFan, gpuF, netRx, pingMs, phase);
                g.SmoothingMode = SmoothingMode.None;
                return;
            }

            // Outer frame for Bento (0) and Split (3)
            using (GraphicsPath p = BrandArt.Round(new RectangleF(rc.X, rc.Y, rc.Width - 1, rc.Height - 1), 10))
            using (SolidBrush bb = new SolidBrush(bg))
            using (Pen bp = new Pen(borderCol)) { g.FillPath(bb, p); g.DrawPath(bp, p); }

            // Header strip
            int pad = 9;
            int x = rc.X + pad, w = rc.Width - pad * 2, y = rc.Y + 6;
            string meta = (!string.IsNullOrEmpty(t.GraphicsApi) && t.GraphicsApi.StartsWith("D") ? "DX · " : "") + hz + "Hz";
            int mw = (int)Math.Ceiling(g.MeasureString(meta, fSmall).Width) + 8;
            using (SolidBrush dot = new SolidBrush(t.GameActive ? RagGreen : s.GameHudFpsColor))
                g.FillEllipse(dot, x + 2, y + 6, 6, 6);
            DrawTxt(g, gameTitle, fHead, new Rectangle(x + 12, y, w - mw - 14, 18), fg, StringAlignment.Near);
            DrawTxt(g, meta, fSmall, new Rectangle(x + w - mw, y, mw, 18), muted, StringAlignment.Far);
            y += 22;

            Color gpuThermCol, gpuThermCore; string gpuStage;
            ThermalAt(gpuHeatT, out gpuThermCol, out gpuThermCore, out gpuStage);
            Color memThermCol, memThermCore; string memStage;
            ThermalAt(memHeatT, out memThermCol, out memThermCore, out memStage);

            if (s.GameHudLayout == 3)
            {
                PaintSplitDialBento(g, rc, x, y, w, s, app.IsAdmin, t, sample, bgAlpha, fg, muted, borderCol, fSmall, fBadge,
                    fps, fpsMin, fpsMax, fps1Low, fms, hz, cpuU, cpuGhz, cpuT, cpuHeatT, cores,
                    memU, memUsed, memTotal, memT, memHeatT, memThermCol, gameMem,
                    gpuU, gpuT, gpuHeatT, gpuThermCol, gpuStage, gpuF, gpuP, gpuClk, vUsed, vTot,
                    sysT, sysHeatT, sysFan, netRx, netTx, pingMs, phase);
                g.SmoothingMode = SmoothingMode.None;
                return;
            }

            // ---- Layout 0: Narrow 296px Bento + Concentric Flame-Trail FPS Dial ----
            if (s.GameHudShowFps)
            {
                int dialD = (int)Math.Round(124 * Math.Max(0.8, Math.Min(1.35, s.GameHudDialScale / 100.0)));
                int heroH = dialD + 66;
                Rectangle hr = new Rectangle(x, y, w, heroH);
                int cardA = Math.Max(45, Math.Min(215, (int)Math.Round(bgAlpha * 0.72)));
                using (GraphicsPath hgp = BrandArt.Round(hr, 8))
                using (SolidBrush hfb = new SolidBrush(Color.FromArgb(cardA, 18, 22, 32)))
                using (Pen hbp = new Pen(Color.FromArgb(90, borderCol), 1f))
                { g.FillPath(hfb, hgp); g.DrawPath(hbp, hgp); }

                // Top thermal tier badge inside Hero (aligned neatly with left padding)
                DrawTempBadgeLeft(g, x + 7, y + 6, gpuStage.ToUpperInvariant(), gpuThermCol, fBadge);
                DrawTxt(g, fms > 0.1 ? fms.ToString("0.0") + " ms" : "0.0 ms", fSmall, new Rectangle(hr.Right - 84, y + 5, 76, 16), s.GameHudFpsColor, StringAlignment.Far);

                float dcx = x + w / 2f;
                float dcy = y + 23 + dialD / 2f;
                DrawConcentricFpsDial(g, dcx, dcy, dialD, fps, hz, gpuU, gpuHeatT, memU, memHeatT, true, app.IsAdmin, muted, s, phase);

                // Bottom 3 mini pills: 1% Low | Outer GPU | Inner MEM
                int py = hr.Bottom - 36, pw = (w - 22) / 3;
                Color lowCol = fps > 0.5 ? RagHigherBetter(fps1Low > 0 ? fps1Low : fpsMin, s.GameHudFpsGreen * 0.75, s.GameHudFpsAmber * 0.75, fg, s.GameHudRag) : muted;
                PaintMiniPill(g, new Rectangle(x + 6, py, pw, 30), "1% LOW", fps > 0.5 ? (fps1Low > 0 ? fps1Low : fpsMin).ToString("0") + " FPS" : "--", lowCol, borderCol, fBadge, fSmall);
                PaintMiniPill(g, new Rectangle(x + 11 + pw, py, pw, 30), "OUTER · GPU", gpuU >= 0 ? gpuU.ToString("0") + "%" : "--", gpuThermCol, gpuThermCol, fBadge, fSmall);
                Color memRingCol = CoolMemAt(Math.Max(0.45, memHeatT));
                PaintMiniPill(g, new Rectangle(x + 16 + pw * 2, py, pw, 30), "INNER · MEM", memU.ToString("0") + "%", memRingCol, memRingCol, fBadge, fSmall);

                y += heroH + 6;
            }

            // Row 2: CPU | MEM side-by-side Bento Cards
            if (s.GameHudShowCpu || s.GameHudShowMem)
            {
                int gap = 6, cw = (s.GameHudShowCpu && s.GameHudShowMem) ? (w - gap) / 2 : w;
                int cx = x;
                if (s.GameHudShowCpu)
                {
                    DrawCpuBento(g, new Rectangle(cx, y, cw, 62), s, cpuU, cpuGhz, cpuT, cpuHeatT, cores, fg, muted, borderCol, bgAlpha, fSmall, fBadge);
                    cx += cw + gap;
                }
                if (s.GameHudShowMem)
                {
                    DrawMemBento(g, new Rectangle(cx, y, cw, 62), s, memU, memUsed, memTotal, memT, memHeatT, memThermCol, gameMem, fg, muted, borderCol, bgAlpha, fSmall, fBadge);
                }
                y += 68;
            }

            // Row 3: Full-width GPU + VRAM Bento Card
            if (s.GameHudShowGpu)
            {
                DrawGpuBento(g, new Rectangle(x, y, w, 68), s, gpuU, gpuT, gpuThermCol, gpuP, gpuClk, gpuF, vUsed, vTot, fg, muted, borderCol, bgAlpha, fSmall, fBadge);
                y += 74;
            }

            // Row 4: SYS/FANS | NET side-by-side Bento Cards
            if (s.GameHudShowSys || s.GameHudShowNet)
            {
                int gap = 6, cw = (s.GameHudShowSys && s.GameHudShowNet) ? (w - gap) / 2 : w;
                int cx = x;
                if (s.GameHudShowSys)
                {
                    DrawSysBento(g, new Rectangle(cx, y, cw, 58), s, sysT, sysHeatT, sysFan, gpuF, fg, muted, borderCol, bgAlpha, fSmall, fBadge);
                    cx += cw + gap;
                }
                if (s.GameHudShowNet)
                {
                    DrawNetBento(g, new Rectangle(cx, y, cw, 58), s, netRx, netTx, pingMs, pingLbl, muted, borderCol, bgAlpha, fSmall, fBadge);
                }
                y += 64;
            }

            // Row 5: Frametime Waveform Bento Card
            if (s.GameHudShowGraph)
            {
                DrawGraphBento(g, new Rectangle(x, y, w, rc.Bottom - y - 7), t, sample, hz, fps, fpsMin, fpsMax, fms, s, muted, borderCol, bgAlpha, fSmall, fBadge);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        // ---- Right-Corner Dial Telemetry Strip (3x Large Concentric Dial at Right Corner when game active, line-only when idle) ----
        static void PaintCenterDialStrip(Graphics g, Rectangle rc, Settings s, bool showCircle, bool isAdmin, Color bg, Color fg, Color muted, Color borderCol, int bgAlpha,
            double fps, double fps1Low, int hz, double cpuU, double cpuT, double cpuHeatT,
            double memU, long memUsed, long memTotal, double memT, double memHeatT,
            double gpuU, double gpuT, double gpuHeatT, long vUsed, long vTot,
            double sysT, double sysHeatT, string sysFan, double gpuF,
            double netRx, double netTx, long pingMs, double phase)
        {
            int barH = Math.Max(StripH, Math.Min(StripMaxH, s.GameHudStripH));
            int dialD = showCircle ? Math.Min(rc.Height - 4, CenterDialDiameter(s)) : 0;
            int barY = rc.Y + (rc.Height - barH) / 2;
            float dRad = dialD / 2f;
            float cx = rc.Right - dRad - 4f;
            float cy = rc.Y + rc.Height / 2f;

            // Bar spans cleanly edge-to-edge when idle, or centered into the extreme-right dial circle during a game
            int barRight = showCircle ? Math.Max(rc.X + 200, (int)Math.Ceiling(cx)) : (rc.Right - 4);
            Rectangle barRc = new Rectangle(rc.X + 4, barY, barRight - (rc.X + 4), barH);

            using (GraphicsPath bp = BrandArt.Round(barRc, Math.Min(12, barH / 2)))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(borderCol, 1f))
            { g.FillPath(br, bp); g.DrawPath(pen, bp); }

            float sc = Math.Max(1f, barH / 34f);
            float monoPt = Math.Min(20f, 8.8f * sc);
            float smallPt = Math.Min(16f, 7.6f * sc);
            float lblPt = Math.Min(15f, 7.4f * sc);

            Color gpuCol, gc2; string gs; ThermalAt(gpuHeatT, out gpuCol, out gc2, out gs);
            Color memCol, mc2; string ms; ThermalAt(memHeatT, out memCol, out mc2, out ms);
            Color cpuCol, cc2; string cs; ThermalAt(cpuHeatT, out cpuCol, out cc2, out cs);
            Color sysCol, sc2; string ss; ThermalAt(sysHeatT, out sysCol, out sc2, out ss);

            int barContentLeft = barRc.Left + (int)Math.Round(10 * sc);
            int barContentRight = showCircle
                ? Math.Max(barContentLeft + 120, (int)Math.Floor(cx - dRad) - (int)Math.Round(8 * sc))
                : Math.Max(barContentLeft + 120, barRc.Right - (int)Math.Round(10 * sc));

            using (Font fM = new Font("Consolas", monoPt, FontStyle.Bold))
            using (Font fS = new Font("Consolas", smallPt))
            using (Font fL = new Font("Segoe UI", lblPt, FontStyle.Bold))
            using (Pen sep = new Pen(Color.FromArgb(145, borderCol), Math.Max(1.1f, 1.2f * sc)))
            {
                List<StripChip> chips = new List<StripChip>();
                if (s.GameHudShowCpu)
                {
                    chips.Add(new StripChip("CPU", s.GameHudCpuColor,
                        new Run(cpuU.ToString("0") + "%", cpuCol, fM),
                        cpuT > 0 ? new Run(" " + cpuT.ToString("0") + "°C", cpuCol, fM) : new Run("", muted, fS)));
                }
                if (s.GameHudShowMem)
                {
                    string usedG = memUsed > 0 ? (memUsed / 1073741824.0).ToString("0.0") : "--";
                    string totG = memTotal > 0 ? "/" + (memTotal / 1073741824.0).ToString("0") + "G" : "";
                    chips.Add(new StripChip("MEM", s.GameHudMemColor,
                        new Run(usedG + totG + " ", fg, fS),
                        new Run(memU.ToString("0") + "%", memCol, fM),
                        memT > 0 ? new Run(" " + memT.ToString("0") + "°", memCol, fS) : new Run("", muted, fS)));
                }
                if (s.GameHudShowGpu)
                {
                    string vr = (vUsed >= 0 && vTot > 0) ? string.Format(" {0:0.0}G", vUsed / 1024.0) : "";
                    chips.Add(new StripChip("GPU", gpuCol,
                        new Run(gpuU >= 0 ? gpuU.ToString("0") + "%" : "--", gpuCol, fM),
                        vr.Length > 0 ? new Run(vr, fg, fS) : new Run("", muted, fS),
                        gpuT >= 0 ? new Run(" " + gpuT.ToString("0") + "°C", gpuCol, fM) : new Run("", muted, fS)));
                }
                if (s.GameHudShowSys)
                {
                    string fanS = sysFan.Length > 0 ? (sysFan.Contains("/") ? sysFan.Substring(0, sysFan.IndexOf('/')).Trim() : sysFan).Replace(" RPM", "") + "r"
                        : (gpuF >= 0 ? gpuF.ToString("0") + "%" : "--");
                    chips.Add(new StripChip("SYS", s.GameHudSysColor,
                        sysT > 0 ? new Run(sysT.ToString("0") + "° ", sysCol, fM) : new Run("", muted, fS),
                        new Run(fanS, fg, fS)));
                }
                if (s.GameHudShowNet)
                {
                    Color pc = pingMs < 0 ? muted : RagLowerBetter(pingMs, s.GameHudPingGreen, s.GameHudPingAmber, s.GameHudNetColor, s.GameHudRag);
                    chips.Add(new StripChip("NET", s.GameHudNetColor,
                        new Run((pingMs >= 0 ? pingMs + "ms " : "-- "), pc, fM),
                        new Run("↓" + Fmt.Speed(netRx, s.Unit), DownMint, fS)));
                }
                DrawStripWing(g, barContentLeft, barContentRight, barRc.Top, barRc.Height, chips, fL, sep, sc);
            }

            // Right-Hand Corner 3x Large Floating Concentric Dial Circle (only when a game is detected / previewed)
            if (showCircle)
            {
                RectangleF dialBox = new RectangleF(cx - dRad, cy - dRad, dialD, dialD);
                using (SolidBrush disc = new SolidBrush(Color.FromArgb(Math.Max(205, bgAlpha), s.GameHudBackColor)))
                using (Pen rim = new Pen(Color.FromArgb(155, gpuCol), 1.5f))
                {
                    g.FillEllipse(disc, dialBox);
                    g.DrawEllipse(rim, dialBox);
                }
                DrawConcentricFpsDial(g, cx, cy, dialD - 8f, fps, hz, gpuU, gpuHeatT, memU, memHeatT, s.GameHudShowFps, isAdmin, muted, s, phase);
            }
        }

        struct StripChip
        {
            public string Label;
            public Color LabelColor;
            public Run[] Runs;
            public StripChip(string l, Color lc, params Run[] runs) { Label = l; LabelColor = lc; Runs = runs; }
        }

        static void DrawStripWing(Graphics g, int x0, int x1, int y, int h, List<StripChip> chips, Font fLbl, Pen sep, float sc)
        {
            if (chips.Count == 0 || x1 <= x0 + 20) return;
            int w = x1 - x0;
            int[] natW = new int[chips.Count];
            int[] lblW = new int[chips.Count];
            int sumNat = 0;
            using (StringFormat msf = new StringFormat(StringFormat.GenericTypographic))
            {
                msf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                for (int i = 0; i < chips.Count; i++)
                {
                    lblW[i] = (int)Math.Ceiling(g.MeasureString(chips[i].Label, fLbl).Width) + (int)Math.Round(5 * sc);
                    int tw = 0;
                    foreach (Run r in chips[i].Runs)
                        if (!string.IsNullOrEmpty(r.Text))
                            tw += (int)Math.Ceiling(g.MeasureString(r.Text, r.Font, 2000, msf).Width);
                    natW[i] = lblW[i] + tw + (int)Math.Round(10 * sc);
                    sumNat += natW[i];
                }
            }

            int cur = x0;
            for (int i = 0; i < chips.Count; i++)
            {
                StripChip c = chips[i];
                int sw = (i == chips.Count - 1) ? (x1 - cur) : (int)Math.Round(w * (natW[i] / (double)Math.Max(1, sumNat)));
                if (i > 0) g.DrawLine(sep, cur - (int)(3 * sc), y + (int)(5 * sc), cur - (int)(3 * sc), y + h - (int)(5 * sc));
                DrawTxt(g, c.Label, fLbl, new Rectangle(cur + 2, y, lblW[i], h), c.LabelColor, StringAlignment.Near);
                DrawRuns(g, cur + 2 + lblW[i], y, Math.Max(cur + 6 + lblW[i], cur + sw - (int)Math.Round(4 * sc)), h, c.Runs);
                cur += sw;
            }
        }

        // ---- Single 1-Line Strip (No Circle, Layout 2) ----
        static void PaintCompactStrip(Graphics g, Rectangle rc, Settings s, bool showCircle, bool isAdmin, Color fg, Color muted, Color borderCol,
            double fps, double fps1Low, int hz, double cpuU, double cpuT, double cpuHeatT,
            double memU, long memUsed, long memTotal, double memT, double memHeatT,
            double gpuU, double gpuT, double gpuHeatT, long vUsed, long vTot,
            double sysT, double sysHeatT, string sysFan, double gpuF, double netRx, long pingMs, double phase)
        {
            float sc = Math.Max(1f, rc.Height / 34f);
            float monoPt = Math.Min(20f, 8.8f * sc), smallPt = Math.Min(16f, 7.6f * sc), lblPt = Math.Min(15f, 7.4f * sc);
            Color gpuCol, gc2; string gs; ThermalAt(gpuHeatT, out gpuCol, out gc2, out gs);
            Color memCol, mc2; string ms; ThermalAt(memHeatT, out memCol, out mc2, out ms);
            Color cpuCol, cc2; string cs; ThermalAt(cpuHeatT, out cpuCol, out cc2, out cs);
            Color sysCol, sc2; string ss; ThermalAt(sysHeatT, out sysCol, out sc2, out ss);

            int pad = (int)Math.Round(10 * sc);
            using (Font fM = new Font("Consolas", monoPt, FontStyle.Bold))
            using (Font fS = new Font("Consolas", smallPt))
            using (Font fL = new Font("Segoe UI", lblPt, FontStyle.Bold))
            using (Pen sep = new Pen(Color.FromArgb(145, borderCol), Math.Max(1.1f, 1.2f * sc)))
            {
                List<StripChip> chips = new List<StripChip>();
                if (showCircle && s.GameHudShowFps)
                {
                    bool hasFps = fps > 0.5;
                    Color fc = hasFps ? RagHigherBetter(fps, s.GameHudFpsGreen, s.GameHudFpsAmber, s.GameHudFpsColor, s.GameHudRag) : muted;
                    chips.Add(new StripChip("FPS", s.GameHudFpsColor,
                        hasFps
                            ? new Run[] { new Run(fps.ToString("0"), fc, fM), new Run(" (1%:" + (fps1Low > 0 ? fps1Low : fps).ToString("0") + ")", muted, fS) }
                            : new Run[] { new Run(isAdmin ? "--" : "Admin", muted, fS) }));
                }
                if (s.GameHudShowCpu)
                    chips.Add(new StripChip("CPU", s.GameHudCpuColor, new Run(cpuU.ToString("0") + "%", cpuCol, fM), cpuT > 0 ? new Run(" " + cpuT.ToString("0") + "°C", cpuCol, fM) : new Run("", muted, fS)));
                if (s.GameHudShowMem)
                {
                    string uG = memUsed > 0 ? (memUsed / 1073741824.0).ToString("0.0") : "--";
                    string tG = memTotal > 0 ? "/" + (memTotal / 1073741824.0).ToString("0") + "G" : "";
                    chips.Add(new StripChip("MEM", s.GameHudMemColor, new Run(uG + tG + " ", fg, fS), new Run(memU.ToString("0") + "%", memCol, fM), memT > 0 ? new Run(" " + memT.ToString("0") + "°", memCol, fS) : new Run("", muted, fS)));
                }
                if (s.GameHudShowGpu)
                {
                    string vr = (vUsed >= 0 && vTot > 0) ? string.Format(" {0:0.0}G", vUsed / 1024.0) : "";
                    chips.Add(new StripChip("GPU", gpuCol, new Run(gpuU >= 0 ? gpuU.ToString("0") + "%" : "--", gpuCol, fM), vr.Length > 0 ? new Run(vr, fg, fS) : new Run("", muted, fS), gpuT >= 0 ? new Run(" " + gpuT.ToString("0") + "°C", gpuCol, fM) : new Run("", muted, fS)));
                }
                if (s.GameHudShowSys)
                {
                    string fanS = sysFan.Length > 0 ? (sysFan.Contains("/") ? sysFan.Substring(0, sysFan.IndexOf('/')).Trim() : sysFan).Replace(" RPM", "") + "r" : (gpuF >= 0 ? gpuF.ToString("0") + "%" : "--");
                    chips.Add(new StripChip("SYS", s.GameHudSysColor, sysT > 0 ? new Run(sysT.ToString("0") + "° ", sysCol, fM) : new Run("", muted, fS), new Run(fanS, fg, fS)));
                }
                if (s.GameHudShowNet)
                {
                    Color pc = pingMs < 0 ? muted : RagLowerBetter(pingMs, s.GameHudPingGreen, s.GameHudPingAmber, s.GameHudNetColor, s.GameHudRag);
                    chips.Add(new StripChip("NET", s.GameHudNetColor, new Run((pingMs >= 0 ? pingMs + "ms " : "-- "), pc, fM), new Run("↓" + Fmt.Speed(netRx, s.Unit), DownMint, fS)));
                }
                DrawStripWing(g, rc.X + pad, rc.Right - pad, rc.Y, rc.Height, chips, fL, sep, sc);
            }
        }

        // ---- Wide Split Dial + Bento (Layout 3) ----
        static void PaintSplitDialBento(Graphics g, Rectangle rc, int x, int y, int w, Settings s, bool isAdmin, GameTelemetry t, bool sample,
            int bgAlpha, Color fg, Color muted, Color borderCol, Font fSmall, Font fBadge,
            double fps, double fpsMin, double fpsMax, double fps1Low, double fms, int hz,
            double cpuU, double cpuGhz, double cpuT, double cpuHeatT, double[] cores,
            double memU, long memUsed, long memTotal, double memT, double memHeatT, Color memThermCol, long gameMem,
            double gpuU, double gpuT, double gpuHeatT, Color gpuThermCol, string gpuStage, double gpuF, double gpuP, int gpuClk, long vUsed, long vTot,
            double sysT, double sysHeatT, string sysFan, double netRx, double netTx, long pingMs, double phase)
        {
            int graphH = s.GameHudShowGraph ? 48 : 0;
            int bodyH = rc.Bottom - y - graphH - (graphH > 0 ? 12 : 8);
            int leftW = 178, gap = 8;

            if (s.GameHudShowFps)
            {
                Rectangle dr = new Rectangle(x, y, leftW, bodyH);
                DrawBentoCard(g, dr, gpuThermCol, borderCol, bgAlpha);
                DrawTempBadgeLeft(g, dr.X + 7, dr.Y + 6, gpuStage.ToUpperInvariant(), gpuThermCol, fBadge);
                DrawTxt(g, fms > 0.1 ? fms.ToString("0.0") + " ms" : "", fSmall, new Rectangle(dr.Right - 66, dr.Y + 5, 60, 15), s.GameHudFpsColor, StringAlignment.Far);
                float dialD = Math.Min(leftW - 22, (int)Math.Round(122 * Math.Max(0.85, Math.Min(1.25, s.GameHudDialScale / 100.0))));
                DrawConcentricFpsDial(g, dr.X + leftW / 2f, dr.Y + 24 + dialD / 2f, dialD, fps, hz, gpuU, gpuHeatT, memU, memHeatT, true, isAdmin, muted, s, phase);
                Color lowCol = fps > 0.5 ? RagHigherBetter(fps1Low > 0 ? fps1Low : fpsMin, s.GameHudFpsGreen * 0.75, s.GameHudFpsAmber * 0.75, fg, s.GameHudRag) : muted;
                DrawTxt(g, string.Format("1%:{0:0} · G:{1:0}% · M:{2:0}%", fps > 0.5 ? (fps1Low > 0 ? fps1Low : fpsMin) : 0, gpuU >= 0 ? gpuU : 0, memU), fSmall,
                    new Rectangle(dr.X + 4, dr.Bottom - 20, leftW - 8, 16), lowCol, StringAlignment.Center);
            }

            int rx = s.GameHudShowFps ? (x + leftW + gap) : x;
            int rw = s.GameHudShowFps ? (w - leftW - gap) : w;
            int ry = y;
            if (s.GameHudShowCpu || s.GameHudShowMem)
            {
                int cw = (s.GameHudShowCpu && s.GameHudShowMem) ? (rw - 6) / 2 : rw;
                int cx = rx;
                if (s.GameHudShowCpu) { DrawCpuBento(g, new Rectangle(cx, ry, cw, 58), s, cpuU, cpuGhz, cpuT, cpuHeatT, cores, fg, muted, borderCol, bgAlpha, fSmall, fBadge); cx += cw + 6; }
                if (s.GameHudShowMem) { DrawMemBento(g, new Rectangle(cx, ry, cw, 58), s, memU, memUsed, memTotal, memT, memHeatT, memThermCol, gameMem, fg, muted, borderCol, bgAlpha, fSmall, fBadge); }
                ry += 62;
            }
            if (s.GameHudShowGpu)
            {
                DrawGpuBento(g, new Rectangle(rx, ry, rw, 64), s, gpuU, gpuT, gpuThermCol, gpuP, gpuClk, gpuF, vUsed, vTot, fg, muted, borderCol, bgAlpha, fSmall, fBadge);
                ry += 68;
            }
            if (s.GameHudShowSys || s.GameHudShowNet)
            {
                int cw = (s.GameHudShowSys && s.GameHudShowNet) ? (rw - 6) / 2 : rw;
                int cx = rx;
                if (s.GameHudShowSys) { DrawSysBento(g, new Rectangle(cx, ry, cw, 54), s, sysT, sysHeatT, sysFan, gpuF, fg, muted, borderCol, bgAlpha, fSmall, fBadge); cx += cw + 6; }
                if (s.GameHudShowNet) { DrawNetBento(g, new Rectangle(cx, ry, cw, 54), s, netRx, netTx, pingMs, "Srv", muted, borderCol, bgAlpha, fSmall, fBadge); }
            }
            if (s.GameHudShowGraph)
            {
                DrawGraphBento(g, new Rectangle(x, rc.Bottom - graphH - 7, w, graphH), t, sample, hz, fps, fpsMin, fpsMax, fms, s, muted, borderCol, bgAlpha, fSmall, fBadge);
            }
        }

        // ---- Bento Component Card Painters ----
        static void PaintMiniPill(Graphics g, Rectangle r, string k, string v, Color vCol, Color bCol, Font fK, Font fV)
        {
            using (GraphicsPath gp = BrandArt.Round(r, 5))
            using (SolidBrush fb = new SolidBrush(Color.FromArgb(145, 11, 14, 21)))
            using (Pen pb = new Pen(Color.FromArgb(75, bCol), 1f))
            { g.FillPath(fb, gp); g.DrawPath(pb, gp); }
            DrawTxt(g, k, fK, new Rectangle(r.X + 2, r.Y + 2, r.Width - 4, 12), Color.FromArgb(170, 200, 215, 235), StringAlignment.Center);
            DrawTxt(g, v, fV, new Rectangle(r.X + 2, r.Y + 13, r.Width - 4, 15), vCol, StringAlignment.Center);
        }

        static void DrawCpuBento(Graphics g, Rectangle r, Settings s, double cpuU, double cpuGhz, double cpuT, double cpuHeatT, double[] cores,
            Color fg, Color muted, Color borderCol, int bgAlpha, Font fSmall, Font fBadge)
        {
            Color cpuC, c2; string sn; ThermalAt(cpuHeatT, out cpuC, out c2, out sn);
            DrawBentoCard(g, r, s.GameHudCpuColor, borderCol, bgAlpha);
            DrawTxt(g, "CPU", fBadge, new Rectangle(r.X + 8, r.Y + 5, 42, 15), s.GameHudCpuColor, StringAlignment.Near);
            if (cpuT > 0) DrawTempBadge(g, r.Right - 6, r.Y + 5, cpuT.ToString("0") + "°C", cpuC, fSmall);
            using (Font fVal = new Font("Segoe UI", 12.5f, FontStyle.Bold))
                DrawTxt(g, cpuU.ToString("0") + "%", fVal, new Rectangle(r.X + 7, r.Y + 21, 56, 21), cpuC, StringAlignment.Near);
            if (cpuGhz > 0)
                DrawTxt(g, cpuGhz.ToString("0.0") + "G", fSmall, new Rectangle(r.Right - 60, r.Y + 24, 54, 16), muted, StringAlignment.Far);
            if (cores != null && cores.Length > 0)
                DrawCoreBars(g, new Rectangle(r.X + 8, r.Bottom - 14, r.Width - 15, 9), cores, s);
            else
                DrawProgressBar(g, new Rectangle(r.X + 8, r.Bottom - 10, r.Width - 15, 4), cpuU, s.GameHudCpuColor, cpuC);
        }

        static void DrawMemBento(Graphics g, Rectangle r, Settings s, double memU, long memUsed, long memTotal, double memT, double memHeatT, Color memThermCol,
            long gameMem, Color fg, Color muted, Color borderCol, int bgAlpha, Font fSmall, Font fBadge)
        {
            DrawBentoCard(g, r, s.GameHudMemColor, borderCol, bgAlpha);
            DrawTxt(g, "MEMORY", fBadge, new Rectangle(r.X + 8, r.Y + 5, 58, 15), s.GameHudMemColor, StringAlignment.Near);
            if (memT > 0) DrawTempBadge(g, r.Right - 6, r.Y + 5, memT.ToString("0") + "°C", memThermCol, fSmall);
            using (Font fVal = new Font("Segoe UI", 12.5f, FontStyle.Bold))
                DrawTxt(g, memU.ToString("0") + "%", fVal, new Rectangle(r.X + 7, r.Y + 21, 54, 21), memThermCol, StringAlignment.Near);
            string memSub = memTotal > 0 ? string.Format("{0:0.0}/{1:0}G", memUsed / 1073741824.0, memTotal / 1073741824.0) : Fmt.Size(memUsed);
            DrawTxt(g, memSub, fSmall, new Rectangle(r.Right - 76, r.Y + 24, 70, 16), fg, StringAlignment.Far);
            DrawProgressBar(g, new Rectangle(r.X + 8, r.Bottom - 10, r.Width - 15, 4), memU, Color.FromArgb(56, 189, 248), memThermCol);
        }

        static void DrawGpuBento(Graphics g, Rectangle r, Settings s, double gpuU, double gpuT, Color gpuThermCol, double gpuP, int gpuClk, double gpuF,
            long vUsed, long vTot, Color fg, Color muted, Color borderCol, int bgAlpha, Font fSmall, Font fBadge)
        {
            DrawBentoCard(g, r, gpuThermCol, borderCol, bgAlpha);
            DrawTxt(g, "GPU · GRAPHICS", fBadge, new Rectangle(r.X + 8, r.Y + 5, 118, 15), gpuThermCol, StringAlignment.Near);
            if (gpuT >= 0) DrawTempBadge(g, r.Right - 6, r.Y + 5, gpuT.ToString("0") + "°C", gpuThermCol, fSmall);
            using (Font fVal = new Font("Segoe UI", 13f, FontStyle.Bold))
                DrawTxt(g, gpuU >= 0 ? gpuU.ToString("0") + "%" : "--", fVal, new Rectangle(r.X + 7, r.Y + 20, 62, 22), gpuThermCol, StringAlignment.Near);
            string rightSpec = (gpuP >= 0 ? gpuP.ToString("0") + "W " : "") + (gpuClk > 0 ? gpuClk + "MHz " : "") + (gpuF >= 0 ? "Fan " + gpuF.ToString("0") + "%" : "");
            if (rightSpec.Length > 0)
                DrawTxt(g, rightSpec.Trim(), fSmall, new Rectangle(r.X + 68, r.Y + 24, r.Width - 75, 16), muted, StringAlignment.Far);

            double vp = (vUsed >= 0 && vTot > 0) ? 100.0 * vUsed / vTot : 0;
            Color vCol, vc2; string vs; ThermalAt(vp / 100.0, out vCol, out vc2, out vs);
            string vTxt = (vUsed >= 0 && vTot > 0) ? string.Format("VRAM {0:0.0} / {1:0.0} GB ({2:0}%)", vUsed / 1024.0, vTot / 1024.0, vp) : "VRAM --";
            DrawTxt(g, vTxt, fSmall, new Rectangle(r.X + 8, r.Bottom - 23, r.Width - 15, 14), fg, StringAlignment.Near);
            DrawProgressBar(g, new Rectangle(r.X + 8, r.Bottom - 8, r.Width - 15, 4), vp, Color.FromArgb(52, 211, 153), vCol);
        }

        static void DrawSysBento(Graphics g, Rectangle r, Settings s, double sysT, double sysHeatT, string sysFan, double gpuF,
            Color fg, Color muted, Color borderCol, int bgAlpha, Font fSmall, Font fBadge)
        {
            Color sysC, sc2; string ss; ThermalAt(sysHeatT, out sysC, out sc2, out ss);
            DrawBentoCard(g, r, s.GameHudSysColor, borderCol, bgAlpha);
            DrawTxt(g, "SYS · FANS", fBadge, new Rectangle(r.X + 8, r.Y + 5, 76, 15), s.GameHudSysColor, StringAlignment.Near);
            if (sysT > 0) DrawTempBadge(g, r.Right - 6, r.Y + 5, sysT.ToString("0") + "°C", sysC, fSmall);
            string fanLine = sysFan.Length > 0 ? sysFan : (gpuF >= 0 ? "GPU Fan " + gpuF.ToString("0") + "%" : "No fan RPM");
            DrawTxt(g, fanLine, fSmall, new Rectangle(r.X + 8, r.Y + 24, r.Width - 14, 16), sysFan.Length > 0 || gpuF >= 0 ? fg : muted, StringAlignment.Near);
            DrawTxt(g, sysT > 0 ? "Thermal zone" : "System cooling", fSmall, new Rectangle(r.X + 8, r.Bottom - 18, r.Width - 14, 14), muted, StringAlignment.Near);
        }

        static void DrawNetBento(Graphics g, Rectangle r, Settings s, double netRx, double netTx, long pingMs, string pingLbl,
            Color muted, Color borderCol, int bgAlpha, Font fSmall, Font fBadge)
        {
            DrawBentoCard(g, r, s.GameHudNetColor, borderCol, bgAlpha);
            DrawTxt(g, "NETWORK", fBadge, new Rectangle(r.X + 8, r.Y + 5, 66, 15), s.GameHudNetColor, StringAlignment.Near);
            Color pingCol = pingMs < 0 ? muted : RagLowerBetter(pingMs, s.GameHudPingGreen, s.GameHudPingAmber, s.GameHudNetColor, s.GameHudRag);
            DrawTempBadge(g, r.Right - 6, r.Y + 5, pingMs >= 0 ? pingMs + "ms" : "--", pingCol, fSmall);
            DrawTxt(g, "↓ " + Fmt.Speed(netRx, s.Unit), fSmall, new Rectangle(r.X + 8, r.Y + 23, r.Width - 14, 15), DownMint, StringAlignment.Near);
            DrawTxt(g, "↑ " + Fmt.Speed(netTx, s.Unit), fSmall, new Rectangle(r.X + 8, r.Bottom - 18, r.Width - 14, 14), UpAmber, StringAlignment.Near);
        }

        static void DrawGraphBento(Graphics g, Rectangle r, GameTelemetry t, bool sample, int hz, double fps, double fpsMin, double fpsMax, double fms,
            Settings s, Color muted, Color borderCol, int bgAlpha, Font fSmall, Font fBadge)
        {
            DrawBentoCard(g, r, s.GameHudFpsColor, borderCol, bgAlpha);
            DrawTxt(g, "FRAMETIME", fBadge, new Rectangle(r.X + 8, r.Y + 4, 82, 14), s.GameHudFpsColor, StringAlignment.Near);
            string right = (fms > 0.1 ? fms.ToString("0.0") + " ms" : "") + (fps > 0.5 ? string.Format(" · [{0:0}-{1:0}]", fpsMin, fpsMax) : "");
            DrawTxt(g, right, fSmall, new Rectangle(r.X + 88, r.Y + 4, r.Width - 95, 14), muted, StringAlignment.Far);

            Rectangle plot = new Rectangle(r.X + 8, r.Y + 20, r.Width - 15, Math.Max(14, r.Height - 25));
            double[] fh = t.FpsHist; int pos = t.HistPos;
            if (sample)
            {
                fh = new double[60]; pos = 0;
                for (int i = 0; i < 60; i++) fh[i] = 116 + Math.Sin(i / 4.0) * 14;
            }
            double maxFps = Math.Max(60.0, hz);
            foreach (double v in fh) if (v > maxFps) maxFps = v;
            DrawTrace(g, plot, fh, pos, maxFps, s.GameHudFpsColor);
        }

        static Color RagLowerBetter(double val, double greenMax, double amberMax, Color fallback, bool rag)
        {
            if (!rag) return fallback;
            if (val < greenMax) return RagGreen;
            if (val < amberMax) return RagAmber;
            return RagRed;
        }

        static void DrawCoreBars(Graphics g, Rectangle r, double[] cores, Settings s)
        {
            int n = Math.Min(16, cores.Length);
            float slot = r.Width / (float)n;
            float bw = Math.Max(2f, slot - 1.5f);
            for (int i = 0; i < n; i++)
            {
                double v = Math.Max(0, Math.Min(100, cores[i]));
                int bh = Math.Max(2, (int)Math.Round(r.Height * (v / 100.0)));
                Color c, c2; string sn; ThermalAt(v / 100.0, out c, out c2, out sn);
                using (SolidBrush b = new SolidBrush(c))
                    g.FillRectangle(b, r.Left + i * slot + 0.5f, r.Bottom - bh, bw, bh);
            }
        }

        static void DrawTrace(Graphics g, Rectangle plot, double[] arr, int pos, double maxVal, Color c)
        {
            int n = arr.Length;
            PointF[] pts = new PointF[n];
            float step = plot.Width / (float)(n - 1);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                double v = arr[((pos + i) % n + n) % n];
                if (v > 0) any = true;
                double ratio = Math.Max(0, Math.Min(1.0, v / maxVal));
                pts[i] = new PointF(plot.Left + i * step, (float)(plot.Bottom - 2 - ratio * (plot.Height - 4)));
            }
            if (!any) return;
            using (Pen p = new Pen(Color.FromArgb(245, c), 1.6f)) g.DrawLines(p, pts);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { fHead.Dispose(); fMono.Dispose(); fSmall.Dispose(); fBadge.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Interactive live preview panel embedded inside the Gaming HUD dashboard tab.</summary>
    public class GameHudPreview : Control
    {
        public TrayApp App;
        readonly Font fHead = new Font("Segoe UI Semibold", 9.2f);
        readonly Font fMono = new Font("Consolas", 9.5f, FontStyle.Bold);
        readonly Font fSmall = new Font("Consolas", 8f);
        readonly Font fBadge = new Font("Segoe UI Semibold", 7.6f);

        public GameHudPreview()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.IsDark ? Color.FromArgb(24, 28, 36) : Color.FromArgb(40, 48, 62));
            for (int y = 0; y < Height; y += 16)
                for (int x = 0; x < Width; x += 16)
                    if (((x / 16 + y / 16) & 1) == 0)
                        using (SolidBrush cb = new SolidBrush(Color.FromArgb(24, 255, 255, 255)))
                            g.FillRectangle(cb, x, y, 16, 16);

            if (App == null) return;
            Size hudSz = GameHud.ComputeSize(App.S);
            int alpha = Math.Max(1, Math.Min(255, (int)Math.Round(App.S.GameHudOpacity * 2.55)));
            if (hudSz.Width > Width - 12 || hudSz.Height > Height - 12)
            {
                float fit = Math.Min((Width - 12f) / hudSz.Width, (Height - 12f) / hudSz.Height);
                float drawW = hudSz.Width * fit, drawH = hudSz.Height * fit;
                float dx = Math.Max(6f, (Width - drawW) / 2f), dy = Math.Max(6f, (Height - drawH) / 2f);
                g.TranslateTransform(dx, dy);
                g.ScaleTransform(fit, fit);
                GameHud.PaintHud(g, new Rectangle(0, 0, hudSz.Width, hudSz.Height), App, App.Game, fHead, fMono, fSmall, fBadge, true, alpha);
                g.ResetTransform();
                return;
            }
            Rectangle rc = new Rectangle((Width - hudSz.Width) / 2, Math.Max(6, (Height - hudSz.Height) / 2), hudSz.Width, hudSz.Height);
            GameHud.PaintHud(g, rc, App, App.Game, fHead, fMono, fSmall, fBadge, true, alpha);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { fHead.Dispose(); fMono.Dispose(); fSmall.Dispose(); fBadge.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
