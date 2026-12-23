using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace TelemetryRadar
{
    public class RadarItem
    {
        public string Key, Title, Sub;
        public Bitmap Icon;
        public Color Ring;
        public bool Flagged, Active, Blocked;
        public int Badge;
        public double Rate;
        public List<Color> PacketColors = new List<Color>();
        public object Tag;
        public bool IsMore;
        // animation state
        public PointF Pos, Target;
        public float Alpha, Appear;
    }

    public class RadarView : Control
    {
        public Func<List<RadarItem>> Source;
        public event Action<string> Selected;
        public string SelectedKey;
        public bool ByDestination;
        public bool OnlyFlagged;
        public string PcLabel = "This PC", EmptyText = "Listening for connections...";
        /// <summary>Set these to reuse the radar for something other than connections.</summary>
        public List<Tuple<string, Color>> CustomLegend;
        public string CustomAll, CustomFlagged;
        public Func<string> CustomLive;
        public event Action ModeChanged;

        readonly Dictionary<string, RadarItem> items = new Dictionary<string, RadarItem>();
        List<RadarItem> order = new List<RadarItem>();
        class Packet { public RadarItem Node; public float T, Speed; public Color C; }
        readonly List<Packet> packets = new List<Packet>();
        readonly Random rnd = new Random();
        readonly Timer timer = new Timer { Interval = 40 };
        DateTime lastFrame = DateTime.Now;
        float sweep;
        Point mouse = new Point(-1, -1);
        Bitmap bgCache;
        Size bgSize;
        readonly List<Tuple<Rectangle, Action>> chips = new List<Tuple<Rectangle, Action>>();
        int liveCount;

        public RadarView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Th.Bg;
            timer.Tick += (s, e) => { if (Visible && FindForm() != null && FindForm().WindowState != FormWindowState.Minimized) Invalidate(); };
            timer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); if (bgCache != null) bgCache.Dispose(); }
            base.Dispose(disposing);
        }

        public void Refresh2()
        {
            if (Source == null) return;
            var list = Source();
            var keys = new HashSet<string>(list.Select(i => i.Key));
            foreach (var k in items.Keys.ToList()) if (!keys.Contains(k)) items.Remove(k);
            order = new List<RadarItem>();
            foreach (var n in list)
            {
                RadarItem cur;
                if (items.TryGetValue(n.Key, out cur))
                {
                    n.Pos = cur.Pos; n.Alpha = cur.Alpha; n.Appear = cur.Appear;
                }
                else
                {
                    n.Pos = Center; n.Appear = 0;
                }
                items[n.Key] = n;
                order.Add(n);
            }
            foreach (var p in packets) { RadarItem it; if (p.Node != null && items.TryGetValue(p.Node.Key, out it)) p.Node = it; }
            packets.RemoveAll(p => !items.ContainsKey(p.Node.Key));
            liveCount = list.Count(i => i.Active);
            Layout2();
        }

        PointF Center { get { return new PointF(ClientSize.Width / 2f, ClientSize.Height / 2f + Th.D(2)); } }
        float Radius { get { return Math.Max(Th.D(120), Math.Min(ClientSize.Width, ClientSize.Height) / 2f - Th.D(78)); } }

        void Layout2()
        {
            int n = order.Count;
            if (n == 0) return;
            var c = Center;
            float ry = Math.Max(Th.D(110), ClientSize.Height / 2f - Th.D(110));
            float rx = Math.Max(ry, Math.Min(ClientSize.Width / 2f - Th.D(110), ry * 1.7f));
            bool two = n > 14;
            int outerCount = two ? (n + 1) / 2 + n / 6 : n;
            int innerCount = n - outerCount;
            for (int i = 0; i < n; i++)
            {
                bool inner = two && i >= outerCount;
                int idx = inner ? i - outerCount : i;
                int cnt = inner ? innerCount : outerCount;
                double ang = -Math.PI / 2 + 2 * Math.PI * idx / cnt + (inner ? Math.PI / cnt : 0);
                float k = inner ? 0.56f : 1f;
                order[i].Target = new PointF(c.X + (float)(Math.Cos(ang) * rx * k), c.Y + (float)(Math.Sin(ang) * ry * k));
            }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Layout2(); }

        float NodeR { get { return Th.D(order.Count > 16 ? 21 : 25); } }
        float PcR { get { return Th.D(46); } }

        void Step()
        {
            var now = DateTime.Now;
            float dt = (float)Math.Min(0.1, (now - lastFrame).TotalSeconds);
            lastFrame = now;
            sweep = (sweep + dt * 36f) % 360f;
            foreach (var n in order)
            {
                n.Pos = new PointF(n.Pos.X + (n.Target.X - n.Pos.X) * Math.Min(1, dt * 6), n.Pos.Y + (n.Target.Y - n.Pos.Y) * Math.Min(1, dt * 6));
                float ta = n.Active ? 1f : 0.42f;
                n.Alpha += (ta - n.Alpha) * Math.Min(1, dt * 4);
                n.Appear = Math.Min(1, n.Appear + dt * 2.5f);
                if (n.Active && !n.Blocked && n.PacketColors.Count > 0 && rnd.NextDouble() < n.Rate * dt)
                {
                    packets.Add(new Packet { Node = n, T = 0, Speed = 0.55f + (float)rnd.NextDouble() * 0.35f, C = n.PacketColors[rnd.Next(n.PacketColors.Count)] });
                }
            }
            foreach (var p in packets) p.T += p.Speed * dt;
            packets.RemoveAll(p => p.T >= 1);
        }

        void BuildBackground()
        {
            if (bgCache != null && bgSize == ClientSize) return;
            if (bgCache != null) bgCache.Dispose();
            bgSize = ClientSize;
            if (ClientSize.Width < 2 || ClientSize.Height < 2) { bgCache = null; return; }
            bgCache = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bgCache))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Th.Bg);
                var c = Center;
                float R = Radius + Th.D(40);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(c.X - R, c.Y - R, R * 2, R * 2);
                    using (var pb = new PathGradientBrush(path) { CenterColor = Color.White, SurroundColors = new[] { Th.Bg } })
                        g.FillEllipse(pb, c.X - R, c.Y - R, R * 2, R * 2);
                }
                using (var pen = new Pen(Th.A(Th.Accent, 26), 1) { DashStyle = DashStyle.Dot })
                {
                    for (int i = 1; i <= 4; i++)
                    {
                        float r = (Radius + Th.D(30)) * i / 4f;
                        g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2, r * 2);
                    }
                }
                using (var pen = new Pen(Th.A(Th.Accent, 14), 1))
                {
                    g.DrawLine(pen, c.X - R, c.Y, c.X + R, c.Y);
                    g.DrawLine(pen, c.X, c.Y - R, c.X, c.Y + R);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Step();
            var g = e.Graphics;
            BuildBackground();
            if (bgCache != null) g.DrawImageUnscaled(bgCache, 0, 0); else g.Clear(Th.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var c = Center;
            float R = Radius + Th.D(30);

            // sweep
            for (int i = 0; i < 22; i++)
            {
                using (var b = new SolidBrush(Th.A(Th.Accent, 22 - i)))
                    g.FillPie(b, c.X - R, c.Y - R, R * 2, R * 2, sweep - i * 2.2f - 2.2f, 2.4f);
            }
            using (var pen = new Pen(Th.A(Th.Accent, 60), 1.2f))
            {
                double a = sweep * Math.PI / 180;
                g.DrawLine(pen, c.X, c.Y, c.X + (float)Math.Cos(a) * R, c.Y + (float)Math.Sin(a) * R);
            }

            // links
            foreach (var n in order)
            {
                var col = n.Flagged ? Th.A(n.Ring, (int)(110 * n.Alpha)) : Th.A(Th.Faint, (int)(80 * n.Alpha));
                using (var pen = new Pen(col, n.Flagged && n.Active ? 1.6f : 1.1f))
                {
                    if (!n.Active || n.Blocked) pen.DashStyle = DashStyle.Dash;
                    var a = Edge(c, n.Pos, PcR + Th.D(2));
                    var b = Edge(n.Pos, c, NodeR + Th.D(2));
                    g.DrawLine(pen, a, b);
                }
            }

            // packets
            foreach (var p in packets)
            {
                var a = Edge(c, p.Node.Pos, PcR);
                var b = Edge(p.Node.Pos, c, NodeR);
                float t = Ease(p.T);
                float x = a.X + (b.X - a.X) * t, y = a.Y + (b.Y - a.Y) * t;
                float fade = p.T < 0.1f ? p.T / 0.1f : (p.T > 0.85f ? (1 - p.T) / 0.15f : 1);
                Th.Dot(g, Th.A(p.C, (int)(55 * fade)), x, y, Th.D(6));
                Th.Dot(g, Th.A(p.C, (int)(255 * fade)), x, y, Th.D(3.2f));
            }

            // center PC
            DrawPc(g, c);

            // nodes
            RadarItem hover = HitNode(mouse);
            foreach (var n in order) DrawNode(g, n, n == hover);

            DrawOverlay(g);
        }

        static string Fit(Graphics g, string s, Font f, int w)
        {
            if (s == null || Th.W(g, s, f) <= w) return s;
            for (int len = s.Length - 1; len > 1; len--)
            {
                var t = s.Substring(0, len).TrimEnd() + "...";
                if (Th.W(g, t, f) <= w) return t;
            }
            return s.Substring(0, 1);
        }

        static float Ease(float t) { return t < 0.5f ? 2 * t * t : 1 - (float)Math.Pow(-2 * t + 2, 2) / 2; }

        static PointF Edge(PointF from, PointF to, float r)
        {
            float dx = to.X - from.X, dy = to.Y - from.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.01f) return from;
            return new PointF(from.X + dx / len * r, from.Y + dy / len * r);
        }

        void DrawPc(Graphics g, PointF c)
        {
            float r = PcR;
            bool sel = SelectedKey == "pc";
            for (int i = 3; i >= 1; i--) Th.Dot(g, Th.A(Th.Accent, 10), c.X, c.Y, r + Th.D(6 * i));
            Th.Dot(g, Th.A(Color.Black, 16), c.X, c.Y + Th.D(2), r + 1);
            Th.Dot(g, Color.White, c.X, c.Y, r);
            using (var pen = new Pen(sel ? Th.Accent : Th.A(Th.Accent, 120), sel ? Th.D(3) : Th.D(1.6f))) g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2, r * 2);
            Th.DrawPc(g, c.X, c.Y - Th.D(2), Th.D(30), Th.Text);
            Th.Centered(g, PcLabel, Th.F(9.5f, 1), Th.Text, new Rectangle((int)(c.X - Th.D(120)), (int)(c.Y + r + Th.D(6)), Th.D(240), Th.D(20)));
            if (order.Count == 0)
                Th.Centered(g, EmptyText, Th.F(9f), Th.Faint, new Rectangle((int)(c.X - Th.D(160)), (int)(c.Y + r + Th.D(26)), Th.D(320), Th.D(20)));
        }

        void DrawNode(Graphics g, RadarItem n, bool hover)
        {
            float r = NodeR * (0.6f + 0.4f * n.Appear) * (hover ? 1.08f : 1f);
            var p = n.Pos;
            int a = (int)(255 * n.Alpha * n.Appear);
            bool sel = SelectedKey == n.Key;
            if (sel) { Th.Dot(g, Th.A(Th.Accent, 40), p.X, p.Y, r + Th.D(9)); }
            if (n.Flagged && n.Active) Th.Dot(g, Th.A(n.Ring, (int)(40 * n.Alpha)), p.X, p.Y, r + Th.D(5));
            Th.Dot(g, Th.A(Color.Black, a / 14), p.X, p.Y + Th.D(1.5f), r + 1);
            Th.Dot(g, Th.A(Color.White, a), p.X, p.Y, r);
            using (var pen = new Pen(Th.A(sel ? Th.Accent : (n.Flagged ? n.Ring : Th.Border), a), sel ? Th.D(2.6f) : (n.Flagged ? Th.D(2.2f) : Th.D(1.2f))))
                g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2);

            float isz = r * 1.0f;
            var ir = new RectangleF(p.X - isz / 2, p.Y - isz / 2, isz, isz);
            if (n.IsMore)
            {
                Th.Centered(g, n.Title, Th.F(10f, 1), Th.Sub, Rectangle.Round(new RectangleF(p.X - r, p.Y - r, r * 2, r * 2)));
            }
            else if (n.Icon != null)
            {
                using (var ia = new ImageAttributes())
                {
                    var cm = new ColorMatrix { Matrix33 = a / 255f };
                    ia.SetColorMatrix(cm);
                    g.DrawImage(n.Icon, Rectangle.Round(ir), 0, 0, n.Icon.Width, n.Icon.Height, GraphicsUnit.Pixel, ia);
                }
            }
            else
            {
                var ic = n.Tag is DestGroup ? Cats.Color(((DestGroup)n.Tag).Cat) : Th.NameColor(n.Title);
                Th.Initials(g, n.Title, ir, Th.A(ic, a));
            }

            if (n.Blocked)
            {
                float br = Th.D(8);
                float bx = p.X - r * 0.72f, by = p.Y - r * 0.72f;
                Th.Dot(g, Th.A(Th.Text, a), bx, by, br);
                using (var pen = new Pen(Th.A(Color.White, a), Th.D(1.6f)))
                {
                    g.DrawEllipse(pen, bx - br * 0.5f, by - br * 0.5f, br, br);
                    g.DrawLine(pen, bx - br * 0.35f, by + br * 0.35f, bx + br * 0.35f, by - br * 0.35f);
                }
            }
            if (n.Badge > 0)
            {
                string t = n.Badge > 99 ? "99+" : n.Badge.ToString();
                var f = Th.F(7f, 1);
                float bw = Math.Max(Th.D(18), Th.W(g, t, f) + Th.D(8)), bh = Th.D(18);
                var br = new RectangleF(p.X + r * 0.55f, p.Y - r - Th.D(2), bw, bh);
                Th.FillRound(g, Th.A(Color.White, a), new RectangleF(br.X - 1.5f, br.Y - 1.5f, br.Width + 3, br.Height + 3), bh / 2 + 1.5f);
                Th.FillRound(g, Th.A(n.Ring, a), br, bh / 2);
                Th.Centered(g, t, f, Color.White, Rectangle.Round(br));
            }

            var lf = Th.F(8.5f, 1);
            int lw = Th.D(140);
            float fa = a / 255f;
            Func<Color, Color> fade = col => Th.Mix(Th.Hex("#F6F8FB"), col, fa);
            var lr = new Rectangle((int)(p.X - lw / 2), (int)(p.Y + r + Th.D(4)), lw, Th.D(17));
            Th.Centered(g, Fit(g, n.Title, lf, lw), lf, fade(Th.Text), lr);
            if (!string.IsNullOrEmpty(n.Sub))
                Th.Centered(g, n.Sub, Th.F(7.5f), fade(n.Flagged ? Th.Mix(n.Ring, Color.Black, 0.1f) : Th.Faint), new Rectangle(lr.X, lr.Bottom - Th.D(1), lw, Th.D(15)));
        }

        void DrawOverlay(Graphics g)
        {
            chips.Clear();
            int x = Th.D(18), y = Th.D(16);
            if (CustomAll != null)
            {
                x = Chip(g, x, y, CustomAll, !OnlyFlagged, () => { OnlyFlagged = false; if (ModeChanged != null) ModeChanged(); });
                Chip(g, x + Th.D(4), y, CustomFlagged, OnlyFlagged, () => { OnlyFlagged = true; if (ModeChanged != null) ModeChanged(); });
                Legend(g, CustomLegend);
                Live(g, CustomLive());
                return;
            }
            x = Chip(g, x, y, "Apps", !ByDestination, () => { ByDestination = false; SelectedKey = null; if (ModeChanged != null) ModeChanged(); });
            x = Chip(g, x + Th.D(4), y, "Destinations", ByDestination, () => { ByDestination = true; SelectedKey = null; if (ModeChanged != null) ModeChanged(); });
            x += Th.D(14);
            using (var pen = new Pen(Th.Border)) g.DrawLine(pen, x, y + Th.D(5), x, y + Th.D(23));
            x += Th.D(14);
            Chip(g, x, y, OnlyFlagged ? "Showing: telemetry & tracking" : "Showing: everything", OnlyFlagged, () => { OnlyFlagged = !OnlyFlagged; if (ModeChanged != null) ModeChanged(); });

            // legend
            var leg = new[] { Cat.Telemetry, Cat.Advertising, Cat.Analytics, Cat.Crash, Cat.Experiments, Cat.YourData, Cat.Service };
            Legend(g, leg.Select(cat => Tuple.Create(cat == Cat.Service ? "Normal / other" : Cats.Label(cat), Cats.Color(cat))));
            Live(g, liveCount + (ByDestination ? " destinations" : " apps") + " connected now");
        }

        void Legend(Graphics g, IEnumerable<Tuple<string, Color>> leg)
        {
            int ly = ClientSize.Height - Th.D(30), lx = Th.D(20);
            var lf = Th.F(8f);
            foreach (var e in leg)
            {
                Th.Dot(g, e.Item2, lx + Th.D(5), ly + Th.D(8), Th.D(4.5f));
                Th.Line(g, e.Item1, lf, Th.Sub, lx + Th.D(14), ly);
                lx += Th.D(24) + Th.W(g, e.Item1, lf);
            }
        }

        void Live(Graphics g, string live)
        {
            var f = Th.F(8.5f);
            int w = Th.W(g, live, f);
            Th.Line(g, live, f, Th.Sub, ClientSize.Width - w - Th.D(20), Th.D(22));
        }

        int Chip(Graphics g, int x, int y, string text, bool on, Action a)
        {
            var f = Th.F(8.5f, 1);
            var r = new Rectangle(x, y, Th.W(g, text, f) + Th.D(24), Th.D(28));
            bool hov = r.Contains(mouse);
            Th.FillRound(g, on ? Th.Text : (hov ? Th.Hover : Color.White), r, r.Height / 2f);
            if (!on) Th.StrokeRound(g, Th.Border, new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), r.Height / 2f);
            Th.Centered(g, text, f, on ? Color.White : Th.Sub, r);
            chips.Add(Tuple.Create(r, a));
            return r.Right;
        }

        RadarItem HitNode(Point p)
        {
            if (p.X < 0) return null;
            RadarItem best = null;
            float bd = float.MaxValue;
            foreach (var n in order)
            {
                float dx = p.X - n.Pos.X, dy = p.Y - n.Pos.Y;
                float d = dx * dx + dy * dy;
                float rr = NodeR + Th.D(10);
                if (d < rr * rr && d < bd) { bd = d; best = n; }
            }
            return best;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouse = e.Location;
            var c = Center;
            float dx = e.X - c.X, dy = e.Y - c.Y;
            bool onPc = dx * dx + dy * dy < PcR * PcR;
            Cursor = HitNode(mouse) != null || onPc || chips.Any(t => t.Item1.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            foreach (var ch in chips) if (ch.Item1.Contains(e.Location)) { ch.Item2(); return; }
            var n = HitNode(e.Location);
            var c = Center;
            float dx = e.X - c.X, dy = e.Y - c.Y;
            if (n != null) { SelectedKey = n.Key; if (Selected != null) Selected(n.Key); }
            else if (dx * dx + dy * dy < PcR * PcR) { SelectedKey = "pc"; if (Selected != null) Selected("pc"); }
            else { SelectedKey = null; if (Selected != null) Selected(null); }
        }
    }
}
