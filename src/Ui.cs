using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TelemetryRadar
{
    public static class Th
    {
        public static float S = 1f;
        public static float FontScale = 1f;
        public static int D(float v) { return (int)Math.Round(v * S); }

        public static Color Hex(string h)
        {
            h = h.TrimStart('#');
            return Color.FromArgb(Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16));
        }

        public static Color A(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c); }
        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static readonly Color Bg = Hex("#F3F5F8");
        public static readonly Color Surface = Color.White;
        public static readonly Color Border = Hex("#E2E6EC");
        public static readonly Color Text = Hex("#161D27");
        public static readonly Color Sub = Hex("#566070");
        public static readonly Color Faint = Hex("#8B94A3");
        public static readonly Color Accent = Hex("#2563EB");
        public static readonly Color AccentSoft = Hex("#EAF1FE");
        public static readonly Color Good = Hex("#1E9E50");
        public static readonly Color Warn = Hex("#D97706");
        public static readonly Color Bad = Hex("#E03131");
        public static readonly Color Hover = Hex("#EEF1F5");

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        static string family, semi;

        /// <summary>
        /// On Linux the text is laid out by Telemetry Radar itself: older libgdiplus builds (without Pango) squeeze
        /// wrapped lines together and can't render bold, so bold is drawn as a double stroke where needed.
        /// </summary>
        public static bool OwnLayout;
        static bool fakeBoldNeeded;
        static readonly HashSet<Font> fakeBold = new HashSet<Font>(new RefEq());
        class RefEq : IEqualityComparer<Font> { public bool Equals(Font a, Font b) { return ReferenceEquals(a, b); } public int GetHashCode(Font f) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(f); } }
        static readonly Dictionary<string, List<string>> wrapCache = new Dictionary<string, List<string>>();

        static void InitFamilies()
        {
            if (family != null) return;
            var names = new HashSet<string>(FontFamily.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            var forced = Environment.GetEnvironmentVariable("TELEMETRY_RADAR_FONT");
            family = !string.IsNullOrEmpty(forced) && names.Contains(forced) ? forced : new[] { "Segoe UI", "Noto Sans", "Ubuntu", "Cantarell", "Inter", "DejaVu Sans", "Liberation Sans" }.FirstOrDefault(n => names.Contains(n)) ?? FontFamily.GenericSansSerif.Name;
            semi = names.Contains("Segoe UI Semibold") ? "Segoe UI Semibold" : (names.Contains(family + " SemiBold") ? family + " SemiBold" : null);
            if (OwnLayout)
            {
                try
                {
                    using (var bmp = new Bitmap(4, 4))
                    using (var g = Graphics.FromImage(bmp))
                    using (var r = new Font(family, 20f))
                    using (var b = new Font(family, 20f, FontStyle.Bold))
                    {
                        const string probe = "Telemetry Radar Bold Probe";
                        fakeBoldNeeded = Math.Abs(g.MeasureString(probe, r).Width - g.MeasureString(probe, b).Width) < 1f;
                    }
                }
                catch { }
                if (fakeBoldNeeded) semi = null;
            }
        }

        /// <summary>Font helper. weight: 0 regular, 1 semibold, 2 bold.</summary>
        public static Font F(float size, int weight = 0)
        {
            InitFamilies();
            size *= FontScale;
            string k = size + ":" + weight;
            Font f;
            if (fonts.TryGetValue(k, out f)) return f;
            if (weight == 1 && semi != null) f = new Font(semi, size, FontStyle.Regular);
            else if (weight >= 1 && fakeBoldNeeded) { f = new Font(family, size, FontStyle.Regular); fakeBold.Add(f); }
            else f = new Font(family, size, weight >= 1 ? FontStyle.Bold : FontStyle.Regular);
            fonts[k] = f;
            return f;
        }

        public const TextFormatFlags TF = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;

        static void Draw(Graphics g, string text, Font f, Rectangle r, Color c, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, text, f, r, c, flags);
            if (fakeBold.Contains(f))
            {
                r.Offset(1, 0);
                TextRenderer.DrawText(g, text, f, r, c, flags);
            }
        }

        static int LineH(Font f) { return (int)Math.Ceiling(f.GetHeight() * 1.06f); }

        static List<string> Lines(Graphics g, string text, Font f, int w)
        {
            string key = f.GetHashCode() + "|" + w + "|" + text;
            List<string> res;
            if (wrapCache.TryGetValue(key, out res)) return res;
            res = new List<string>();
            foreach (var para in text.Replace("\r", "").Split('\n'))
            {
                string cur = "";
                foreach (var word in para.Split(' '))
                {
                    var cand = cur.Length == 0 ? word : cur + " " + word;
                    if (cur.Length > 0 && W(g, cand, f) > w) { res.Add(cur); cur = word; }
                    else cur = cand;
                    while (cur.Length > 1 && W(g, cur, f) > w)
                    {
                        int n = cur.Length - 1;
                        while (n > 1 && W(g, cur.Substring(0, n), f) > w) n--;
                        res.Add(cur.Substring(0, n));
                        cur = cur.Substring(n);
                    }
                }
                res.Add(cur);
            }
            if (wrapCache.Count > 4000) wrapCache.Clear();
            wrapCache[key] = res;
            return res;
        }

        public static int Wrap(Graphics g, string text, Font f, Color c, int x, int y, int w)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            if (OwnLayout)
            {
                var lines = Lines(g, text, f, w);
                int lh = LineH(f);
                for (int i = 0; i < lines.Count; i++)
                    Draw(g, lines[i], f, new Rectangle(x, y + i * lh, w + 4, lh + 4), c, TF | TextFormatFlags.SingleLine);
                return lines.Count * lh;
            }
            var flags = TF | TextFormatFlags.WordBreak;
            var sz = TextRenderer.MeasureText(g, text, f, new Size(w, int.MaxValue), flags);
            TextRenderer.DrawText(g, text, f, new Rectangle(x, y, w, sz.Height + 2), c, flags);
            return sz.Height;
        }

        public static int MeasureWrap(Graphics g, string text, Font f, int w)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            if (OwnLayout) return Lines(g, text, f, w).Count * LineH(f);
            return TextRenderer.MeasureText(g, text, f, new Size(w, int.MaxValue), TF | TextFormatFlags.WordBreak).Height;
        }

        public static void Line(Graphics g, string text, Font f, Color c, int x, int y, int maxW = 4000)
        {
            if (OwnLayout && text != null && W(g, text, f) > maxW)
            {
                int n = text.Length;
                while (n > 1 && W(g, text.Substring(0, n) + "...", f) > maxW) n--;
                text = text.Substring(0, n).TrimEnd() + "...";
            }
            Draw(g, text ?? "", f, new Rectangle(x, y, maxW, f.Height + 4), c, TF | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        public static void Centered(Graphics g, string text, Font f, Color c, Rectangle r)
        {
            if (OwnLayout && text != null && r.Width > 8 && W(g, text, f) > r.Width)
            {
                int n = text.Length;
                while (n > 1 && W(g, text.Substring(0, n) + "...", f) > r.Width) n--;
                text = text.Substring(0, n).TrimEnd() + "...";
            }
            Draw(g, text ?? "", f, r, c, TF | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        public static int W(Graphics g, string text, Font f)
        {
            return TextRenderer.MeasureText(g, text ?? "", f, new Size(4000, 100), TF | TextFormatFlags.SingleLine).Width;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float rad)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void StrokeRound(Graphics g, Color c, RectangleF r, float rad, float w = 1)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        public static void Card(Graphics g, Rectangle r, float rad)
        {
            FillRound(g, A(Color.Black, 10), new RectangleF(r.X, r.Y + D(1), r.Width, r.Height + D(1)), rad);
            FillRound(g, Surface, r, rad);
            StrokeRound(g, Border, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), rad);
        }

        public static void Dot(Graphics g, Color c, float cx, float cy, float r)
        {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
        }

        public static string StateLabel(State s)
        {
            switch (s)
            {
                case State.Sharing: return "Sharing";
                case State.Limited: return "Limited";
                case State.Off: return "Off";
                case State.Manual: return "Check manually";
                case State.NotInstalled: return "Not installed";
                default: return "Unknown";
            }
        }

        public static Color StateColor(State s)
        {
            switch (s)
            {
                case State.Sharing: return Bad;
                case State.Limited: return Warn;
                case State.Off: return Good;
                case State.Manual: return Accent;
                default: return Faint;
            }
        }

        public static string Ago(DateTime t)
        {
            var s = (DateTime.Now - t).TotalSeconds;
            if (s < 5) return "just now";
            if (s < 60) return (int)s + "s ago";
            if (s < 3600) return (int)(s / 60) + " min ago";
            return t.ToString("HH:mm");
        }

        /// <summary>Initials badge used when an app has no icon.</summary>
        public static void Initials(Graphics g, string name, RectangleF r, Color c)
        {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
            string ini = "";
            foreach (var w in (name ?? "?").Split(new[] { ' ', '-', '.', '_' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (char.IsLetterOrDigit(w[0])) ini += char.ToUpperInvariant(w[0]);
                if (ini.Length == 2) break;
            }
            if (ini.Length == 0) ini = "?";
            Centered(g, ini, F(r.Width > D(30) ? 10f : 7.5f, 1), c.A < 255 ? Mix(Hex("#F6F8FB"), Color.White, c.A / 255f) : Color.White, Rectangle.Round(r));
        }

        public static Color NameColor(string s)
        {
            var palette = new[] { "#4C6EF5", "#7048E8", "#1098AD", "#37B24D", "#F59F00", "#E8590C", "#D6336C", "#495057", "#228BE6", "#AE3EC9" };
            int h = 0;
            foreach (var ch in s ?? "") h = h * 31 + ch;
            return Hex(palette[Math.Abs(h) % palette.Length]);
        }

        public static void DrawPc(Graphics g, float cx, float cy, float s, Color c)
        {
            using (var pen = new Pen(c, Math.Max(1.5f, s * 0.09f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                var scr = new RectangleF(cx - s * 0.62f, cy - s * 0.48f, s * 1.24f, s * 0.78f);
                using (var p = Round(scr, s * 0.1f)) g.DrawPath(pen, p);
                g.DrawLine(pen, cx, scr.Bottom, cx, scr.Bottom + s * 0.2f);
                g.DrawLine(pen, cx - s * 0.32f, scr.Bottom + s * 0.24f, cx + s * 0.32f, scr.Bottom + s * 0.24f);
            }
        }
    }

    public enum Btn { Primary, Secondary, Ghost, Danger, Chip, ChipOn }

    /// <summary>
    /// A double-buffered, scrollable, immediate-mode canvas. Subclasses paint everything themselves and
    /// register clickable areas while painting; hover and click handling is done here.
    /// </summary>
    public class UiCanvas : Control
    {
        protected int ScrollY;
        protected int HeaderH;
        int contentH;
        class Hit { public Rectangle R; public Action A; public bool Header; }
        List<Hit> hits = new List<Hit>();
        List<Hit> building = new List<Hit>();
        Point mouse = new Point(-1, -1);
        bool paintingHeader;
        bool dragThumb;
        int dragY0, dragScroll0;

        public UiCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Th.Bg;
        }

        protected virtual void RenderHeader(Graphics g, int w) { }
        protected virtual int RenderContent(Graphics g, int w) { return 0; }

        protected int ViewH { get { return ClientSize.Height - HeaderH; } }
        protected int MaxScroll { get { return Math.Max(0, contentH - ViewH); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(BackColor);
            building = new List<Hit>();
            int w = ClientSize.Width;

            var st = g.Save();
            g.SetClip(new Rectangle(0, HeaderH, w, Math.Max(0, ViewH)));
            g.TranslateTransform(0, HeaderH - ScrollY);
            paintingHeader = false;
            contentH = RenderContent(g, w);
            g.Restore(st);

            if (HeaderH > 0)
            {
                paintingHeader = true;
                RenderHeader(g, w);
                paintingHeader = false;
            }
            hits = building;
            if (ScrollY > MaxScroll) { ScrollY = MaxScroll; Invalidate(); }
            DrawScrollbar(g);
        }

        Rectangle ThumbRect()
        {
            if (contentH <= ViewH || ViewH <= 0) return Rectangle.Empty;
            int track = ViewH - Th.D(8);
            int th = Math.Max(Th.D(36), track * ViewH / contentH);
            int ty = HeaderH + Th.D(4) + (int)((long)(track - th) * ScrollY / Math.Max(1, MaxScroll));
            return new Rectangle(ClientSize.Width - Th.D(10), ty, Th.D(6), th);
        }

        void DrawScrollbar(Graphics g)
        {
            var r = ThumbRect();
            if (r.IsEmpty) return;
            bool hot = dragThumb || new Rectangle(r.X - Th.D(6), HeaderH, r.Width + Th.D(12), ViewH).Contains(mouse);
            Th.FillRound(g, Th.A(Th.Text, hot ? 90 : 45), r, r.Width / 2f);
        }

        // ------------------------------------------------------------ immediate-mode helpers
        protected Point MouseContent { get { return new Point(mouse.X, mouse.Y - HeaderH + ScrollY); } }
        protected bool Hov(Rectangle r)
        {
            if (mouse.X < 0) return false;
            if (paintingHeader) return r.Contains(mouse);
            if (mouse.Y < HeaderH) return false;
            return r.Contains(MouseContent);
        }

        protected void AddHit(Rectangle r, Action a)
        {
            building.Add(new Hit { R = r, A = a, Header = paintingHeader });
        }

        protected int ButtonWidth(Graphics g, string text, Btn style)
        {
            return Th.W(g, text, Th.F(style == Btn.Chip || style == Btn.ChipOn ? 8.5f : 9f, 1)) + Th.D(style == Btn.Ghost ? 8 : 26);
        }

        protected Rectangle Button(Graphics g, int x, int y, string text, Btn style, Action a, int h = 0, bool enabled = true)
        {
            var f = Th.F(style == Btn.Chip || style == Btn.ChipOn ? 8.5f : 9f, 1);
            if (h == 0) h = Th.D(style == Btn.Chip || style == Btn.ChipOn ? 28 : 32);
            var r = new Rectangle(x, y, ButtonWidth(g, text, style), h);
            bool hov = enabled && Hov(r);
            Color bg, fg, border = Color.Empty;
            switch (style)
            {
                case Btn.Primary: bg = hov ? Th.Mix(Th.Accent, Color.Black, 0.12f) : Th.Accent; fg = Color.White; break;
                case Btn.Danger: bg = hov ? Th.Hex("#FFF0F0") : Color.White; fg = Th.Bad; border = Th.Hex("#F3C4C4"); break;
                case Btn.Ghost: bg = hov ? Th.AccentSoft : Color.Transparent; fg = Th.Accent; break;
                case Btn.ChipOn: bg = Th.Text; fg = Color.White; break;
                case Btn.Chip: bg = hov ? Th.Hover : Color.White; fg = Th.Sub; border = Th.Border; break;
                default: bg = hov ? Th.Hover : Color.White; fg = Th.Text; border = Th.Border; break;
            }
            if (!enabled) { fg = Th.Faint; bg = style == Btn.Primary ? Th.Hover : bg; }
            float rad = style == Btn.Chip || style == Btn.ChipOn ? h / 2f : Th.D(7);
            if (bg.A > 0) Th.FillRound(g, bg, r, rad);
            if (!border.IsEmpty) Th.StrokeRound(g, border, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), rad);
            Th.Centered(g, text, f, fg, r);
            if (enabled && a != null) AddHit(r, a);
            return r;
        }

        protected int Pill(Graphics g, int x, int y, string text, Color c, bool solid = false)
        {
            var f = Th.F(7.5f, 1);
            int w = Th.W(g, text, f) + Th.D(14);
            int h = Th.D(20);
            var r = new Rectangle(x, y, w, h);
            Th.FillRound(g, solid ? c : Th.A(c, 28), r, h / 2f);
            Th.Centered(g, text, f, solid ? Color.White : Th.Mix(c, Color.Black, 0.15f), r);
            return w;
        }

        public void ScrollTo(int y) { ScrollY = Math.Max(0, Math.Min(MaxScroll, y)); Invalidate(); }

        // ------------------------------------------------------------ input
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (MaxScroll <= 0) return;
            ScrollY = Math.Max(0, Math.Min(MaxScroll, ScrollY - e.Delta * Th.D(70) / 120));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragThumb)
            {
                int track = ViewH - Th.D(8);
                var tr = ThumbRect();
                int free = Math.Max(1, track - tr.Height);
                ScrollY = Math.Max(0, Math.Min(MaxScroll, dragScroll0 + (e.Y - dragY0) * MaxScroll / free));
                Invalidate();
                return;
            }
            var old = mouse;
            mouse = e.Location;
            var h1 = Find(old);
            var h2 = Find(mouse);
            Cursor = h2 != null ? Cursors.Hand : Cursors.Default;
            if (h1 != h2) Invalidate();
            var tr2 = ThumbRect();
            if (!tr2.IsEmpty && (tr2.Contains(old) != tr2.Contains(mouse))) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mouse = new Point(-1, -1);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!(FindForm() != null && FindForm().ActiveControl is TextBox)) Focus();
        }

        Hit Find(Point p)
        {
            if (p.X < 0) return null;
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                var h = hits[i];
                if (h.Header) { if (h.R.Contains(p)) return h; }
                else if (p.Y >= HeaderH && h.R.Contains(new Point(p.X, p.Y - HeaderH + ScrollY))) return h;
            }
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var tr = ThumbRect();
            if (!tr.IsEmpty && new Rectangle(tr.X - Th.D(4), tr.Y, tr.Width + Th.D(8), tr.Height).Contains(e.Location))
            {
                dragThumb = true; dragY0 = e.Y; dragScroll0 = ScrollY; Capture = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragThumb) { dragThumb = false; Capture = false; Invalidate(); return; }
            if (e.Button != MouseButtons.Left) return;
            var h = Find(e.Location);
            if (h != null) h.A();
        }
    }

    /// <summary>Simple owner-drawn confirmation dialog.</summary>
    public class ConfirmDialog : Form
    {
        class Body : UiCanvas
        {
            public string Title, Message, Ok;
            public List<string> Bullets;
            public bool Danger;
            public ConfirmDialog Owner2;
            public int Measured;
            protected override int RenderContent(Graphics g, int w)
            {
                int pad = Th.D(24), x = pad, y = pad, cw = w - pad * 2;
                y += Th.Wrap(g, Title, Th.F(13f, 1), Th.Text, x, y, cw) + Th.D(10);
                y += Th.Wrap(g, Message, Th.F(9.5f), Th.Sub, x, y, cw) + Th.D(12);
                if (Bullets != null && Bullets.Count > 0)
                {
                    int listTop = y;
                    int iy = y + Th.D(10);
                    foreach (var b in Bullets)
                    {
                        Th.Dot(g, Th.Faint, x + Th.D(14), iy + Th.D(9), Th.D(2.5f));
                        iy += Th.Wrap(g, b, Th.F(9f), Th.Text, x + Th.D(26), iy, cw - Th.D(36)) + Th.D(6);
                    }
                    iy += Th.D(4);
                    using (var p = new Pen(Th.Border)) g.DrawRectangle(p, x, listTop, cw, iy - listTop);
                    y = iy + Th.D(16);
                }
                int by = y + Th.D(4);
                var okW = ButtonWidth(g, Ok, Btn.Primary);
                var cancelW = ButtonWidth(g, "Cancel", Btn.Secondary);
                Button(g, w - pad - okW, by, Ok, Danger ? Btn.Danger : Btn.Primary, () => { Owner2.DialogResult = DialogResult.OK; Owner2.Close(); }, Th.D(34));
                Button(g, w - pad - okW - Th.D(8) - cancelW, by, "Cancel", Btn.Secondary, () => { Owner2.DialogResult = DialogResult.Cancel; Owner2.Close(); }, Th.D(34));
                Measured = by + Th.D(34) + pad;
                return Measured;
            }
        }

        public ConfirmDialog(string title, string message, List<string> bullets, string ok, bool danger)
        {
            Text = "Telemetry Radar";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            var body = new Body { BackColor = Color.White, Title = title, Message = message, Bullets = bullets, Ok = ok, Danger = danger, Owner2 = this, Dock = DockStyle.Fill };
            Controls.Add(body);
            int w = Th.D(500);
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                var mi = typeof(Body).GetMethod("RenderContent", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                mi.Invoke(body, new object[] { g, w });
            }
            ClientSize = new Size(w, Math.Min(body.Measured, Screen.PrimaryScreen.WorkingArea.Height - Th.D(120)));
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } else if (e.KeyCode == Keys.Enter) { DialogResult = DialogResult.OK; Close(); } };
        }

        public static bool Ask(IWin32Window owner, string title, string message, List<string> bullets, string ok, bool danger = false)
        {
            using (var d = new ConfirmDialog(title, message, bullets, ok, danger))
                return d.ShowDialog(owner) == DialogResult.OK;
        }
    }
}
