using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TelemetryRadar
{
    // ===================================================================== header bar
    public class HeaderBar : UiCanvas
    {
        readonly MainForm m;
        public HeaderBar(MainForm m) { this.m = m; BackColor = Color.White; }

        protected override int RenderContent(Graphics g, int w)
        {
            int h = ClientSize.Height;
            using (var pen = new Pen(Th.Border)) g.DrawLine(pen, 0, h - 1, w, h - 1);

            // logo
            int lx = Th.D(22), cy = h / 2;
            float lr = Th.D(15);
            Th.Dot(g, Th.Accent, lx + lr, cy, lr);
            using (var pen = new Pen(Th.A(Color.White, 150), Th.D(1.3f)))
            {
                g.DrawEllipse(pen, lx + lr - lr * 0.55f, cy - lr * 0.55f, lr * 1.1f, lr * 1.1f);
                g.DrawLine(pen, lx + lr, cy, lx + lr + lr * 0.62f, cy - lr * 0.62f);
            }
            Th.Dot(g, Color.White, lx + lr, cy, Th.D(2.4f));
            Th.Dot(g, Th.Hex("#FFB347"), lx + lr + lr * 0.45f, cy + lr * 0.25f, Th.D(2.2f));
            int tx = lx + (int)(lr * 2) + Th.D(12);
            Th.Line(g, "Telemetry Radar", Th.F(12.5f, 1), Th.Text, tx, cy - Th.D(19));

            // tabs
            var names = new[] { "Radar", "Privacy settings", "Activity log", "Hidden compute" };
            var f = Th.F(9.5f, 1);
            int sharing = m.SharingCount;
            int hidden = m.Compute.FlaggedCount;
            Func<int, int> count = i => i == 1 ? sharing : i == 3 ? hidden : 0;
            var widths = names.Select((n, i) => Th.W(g, n, f) + Th.D(w < Th.D(1250) ? 24 : 36) + (count(i) > 0 ? Th.D(28) : 0)).ToArray();
            int total = widths.Sum() + Th.D(8);
            int x = Math.Max(tx + Th.D(w < Th.D(1250) ? 215 : 260), (w - total) / 2);
            var outer = new Rectangle(x, cy - Th.D(19), total, Th.D(38));
            Th.Line(g, m.Backend.Os.Display + (m.Backend.IsDemo ? "  ·  DEMO DATA" : ""), Th.F(8f), Th.Faint, tx, cy + Th.D(3), x - tx - Th.D(16));
            Th.FillRound(g, Th.Hover, outer, Th.D(10));
            int ix = x + Th.D(4);
            for (int i = 0; i < names.Length; i++)
            {
                var r = new Rectangle(ix, outer.Y + Th.D(4), widths[i], outer.Height - Th.D(8));
                bool on = m.Tab == i;
                if (on)
                {
                    Th.FillRound(g, Th.A(Color.Black, 14), new RectangleF(r.X, r.Y + 1, r.Width, r.Height), Th.D(8));
                    Th.FillRound(g, Color.White, r, Th.D(8));
                }
                else if (Hov(r)) Th.FillRound(g, Th.A(Color.White, 140), r, Th.D(8));
                int tw = Th.W(g, names[i], f);
                int textX = r.X + Th.D(w < Th.D(1250) ? 12 : 18);
                Th.Line(g, names[i], f, on ? Th.Text : Th.Sub, textX, r.Y + (r.Height - f.Height) / 2);
                if (count(i) > 0)
                {
                    string s = count(i).ToString();
                    var bf = Th.F(7.5f, 1);
                    var br = new Rectangle(textX + tw + Th.D(7), r.Y + (r.Height - Th.D(18)) / 2, Math.Max(Th.D(20), Th.W(g, s, bf) + Th.D(10)), Th.D(18));
                    Th.FillRound(g, Th.Bad, br, br.Height / 2f);
                    Th.Centered(g, s, bf, Color.White, br);
                }
                int idx = i;
                AddHit(r, () => m.SetTab(idx));
                ix += widths[i];
            }

            // right side
            int rx = w - Th.D(20);
            var pbW = ButtonWidth(g, m.Paused ? "Resume" : "Pause", Btn.Secondary);
            rx -= pbW;
            Button(g, rx, cy - Th.D(16), m.Paused ? "Resume" : "Pause", Btn.Secondary, () => m.TogglePause());
            rx -= Th.D(14);

            string toast = m.ToastText;
            if (toast != null)
            {
                var tf = Th.F(8.5f, 1);
                int maxW = Math.Max(Th.D(120), rx - (outer.Right + Th.D(30)));
                int tw = Math.Min(Th.W(g, toast, tf) + Th.D(38), maxW);
                var tr = new Rectangle(rx - tw, cy - Th.D(16), tw, Th.D(32));
                Color c = m.ToastOk ? Th.Good : Th.Bad;
                Th.FillRound(g, Th.A(c, 26), tr, Th.D(16));
                Th.Dot(g, c, tr.X + Th.D(16), cy, Th.D(4));
                Th.Line(g, toast, tf, Th.Mix(c, Color.Black, 0.25f), tr.X + Th.D(26), cy - tf.Height / 2, tw - Th.D(36));
                AddHit(tr, () => m.ClearToast());
            }
            else
            {
                string live = m.Paused ? "Paused" : "Live";
                string upd = m.Model.LastUpdate == DateTime.MinValue ? "starting..." : "updated " + Th.Ago(m.Model.LastUpdate);
                var lf = Th.F(8.5f, 1);
                var sf = Th.F(8f);
                int lw = Th.W(g, live, lf), sw = Th.W(g, upd, sf);
                int bx = rx - Math.Max(lw, sw) - Th.D(18);
                if (!m.IsElevated)
                {
                    string adm = m.IsLinux ? "Enable full view" : "Run as administrator";
                    int aw = ButtonWidth(g, adm, Btn.Danger);
                    Button(g, bx - aw - Th.D(16), cy - Th.D(16), adm, Btn.Danger, () => m.Elevate());
                }
                float pulse = (float)(0.5 + 0.5 * Math.Sin(DateTime.Now.TimeOfDay.TotalSeconds * 3));
                Color dc = m.Paused ? Th.Faint : Th.Good;
                if (!m.Paused) Th.Dot(g, Th.A(dc, (int)(40 + 50 * pulse)), bx + Th.D(5), cy - Th.D(7), Th.D(7));
                Th.Dot(g, dc, bx + Th.D(5), cy - Th.D(7), Th.D(4));
                Th.Line(g, live, lf, Th.Text, bx + Th.D(16), cy - Th.D(15));
                Th.Line(g, upd, sf, Th.Faint, bx + Th.D(16), cy + Th.D(2));
            }
            return h;
        }
    }

    // ===================================================================== detail side panel
    public class DetailPanel : UiCanvas
    {
        readonly MainForm m;
        public string Sel;
        bool showAllOther;
        string lastSel;
        public DetailPanel(MainForm m) { this.m = m; BackColor = Color.White; }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Sel != lastSel) { lastSel = Sel; ScrollY = 0; showAllOther = false; }
            base.OnPaint(e);
            using (var pen = new Pen(Th.Border)) e.Graphics.DrawLine(pen, 0, 0, 0, ClientSize.Height);
        }

        protected override int RenderContent(Graphics g, int w)
        {
            int pad = Th.D(22);
            int cw = w - pad * 2 - Th.D(6);
            int y = pad;
            if (Sel == null) return Overview(g, pad, y, cw);
            if (Sel == "pc") return Pc(g, pad, y, cw);
            if (Sel == "more") return More(g, pad, y, cw);
            if (Sel.StartsWith("app:"))
            {
                AppEntry a;
                if (m.Model.Apps.TryGetValue(Sel.Substring(4), out a)) return App(g, pad, y, cw, a);
            }
            if (Sel.StartsWith("dest:"))
            {
                var d = m.Model.Destinations().FirstOrDefault(x => x.Key == Sel.Substring(5));
                if (d != null) return Dest(g, pad, y, cw, d);
            }
            return Overview(g, pad, y, cw);
        }

        int SectionTitle(Graphics g, string t, int x, int y)
        {
            Th.Line(g, t.ToUpperInvariant(), Th.F(7.5f, 1), Th.Faint, x, y);
            return y + Th.D(22);
        }

        int Back(Graphics g, int x, int y)
        {
            var r = Button(g, x - Th.D(4), y - Th.D(6), "< Overview", Btn.Ghost, () => m.SelectItem(null), Th.D(26));
            return r.Bottom + Th.D(8);
        }

        void AppIcon(Graphics g, AppEntry a, Rectangle r)
        {
            if (a.Icon != null) g.DrawImage(a.Icon, r);
            else Th.Initials(g, a.Name, r, Th.NameColor(a.Name));
        }

        int AppRow(Graphics g, AppEntry a, int x, int y, int cw, string sub, string badge, Color badgeColor)
        {
            var row = new Rectangle(x - Th.D(8), y, cw + Th.D(16), Th.D(46));
            if (Hov(row)) Th.FillRound(g, Th.Hover, row, Th.D(8));
            AppIcon(g, a, new Rectangle(x, y + Th.D(11), Th.D(24), Th.D(24)));
            int bw = 0;
            if (badge != null)
            {
                bw = Th.W(g, badge, Th.F(7.5f, 1)) + Th.D(14);
                Pill(g, x + cw - bw, y + Th.D(13), badge, badgeColor);
            }
            Th.Line(g, a.Name, Th.F(9f, 1), Th.Text, x + Th.D(36), y + Th.D(6), cw - Th.D(44) - bw);
            Th.Line(g, sub, Th.F(8f), Th.Faint, x + Th.D(36), y + Th.D(24), cw - Th.D(44) - bw);
            var key = a.Key;
            AddHit(row, () => m.SelectItem("app:" + key, true));
            return y + Th.D(48);
        }

        int Overview(Graphics g, int x, int y, int cw)
        {
            y += Th.Wrap(g, "Live overview", Th.F(14f, 1), Th.Text, x, y, cw) + Th.D(2);
            y += Th.Wrap(g, "Everything Telemetry Radar has seen since " + m.StartedAt.ToString("HH:mm") + ". Click an app on the radar for details.", Th.F(8.5f), Th.Sub, x, y, cw) + Th.D(16);

            var apps = m.Model.Apps.Values.ToList();
            int online = apps.Count(a => a.Active);
            int trackers = m.Model.AllEndpoints.Where(e => e.Info.Flagged).Select(e => e.Key).Distinct().Count();
            int sharing = m.SharingCount;
            var tiles = new[] {
                Tuple.Create(online.ToString(), "apps online now", Th.Accent),
                Tuple.Create(trackers.ToString(), "telemetry & tracking servers", trackers > 0 ? Cats.Color(Cat.Telemetry) : Th.Good),
                Tuple.Create(sharing.ToString(), "privacy settings sharing data", sharing > 0 ? Th.Bad : Th.Good),
            };
            int gap = Th.D(8), tw = (cw - gap * 2) / 3, th = Th.D(84);
            for (int i = 0; i < 3; i++)
            {
                var r = new Rectangle(x + i * (tw + gap), y, tw, th);
                Th.FillRound(g, Th.Bg, r, Th.D(10));
                Th.Line(g, tiles[i].Item1, Th.F(17f, 1), tiles[i].Item3, r.X + Th.D(12), r.Y + Th.D(10));
                Th.Wrap(g, tiles[i].Item2, Th.F(7.5f), Th.Sub, r.X + Th.D(12), r.Y + Th.D(44), tw - Th.D(20));
                if (i == 2) AddHit(r, () => m.SetTab(1));
            }
            y += th + Th.D(24);

            y = SectionTitle(g, "Top data senders", x, y);
            var top = apps.Where(a => a.FlaggedCount > 0).OrderByDescending(a => a.FlaggedCount).ThenByDescending(a => a.Last).Take(8).ToList();
            if (top.Count == 0)
                y += Th.Wrap(g, m.Model.LastUpdate == DateTime.MinValue ? "Scanning..." : "No telemetry or tracking traffic seen yet. Leave the radar open while you use your computer.", Th.F(9f), Th.Sub, x, y, cw) + Th.D(8);
            foreach (var a in top)
            {
                var w = a.Worst;
                int n = a.FlaggedCount;
                y = AppRow(g, a, x, y, cw, Cats.Label(w) + (a.Active ? "  ·  online now" : "  ·  " + Th.Ago(a.Last)), n + (n == 1 ? " server" : " servers"), Cats.Color(w));
            }
            y += Th.D(16);

            y = SectionTitle(g, "How to read the radar", x, y);
            y += Th.Wrap(g, "Your computer is in the middle. Each bubble is an app that connected to the internet. The dots flying out are its connections, coloured by what the server they reach is known for. Switch to \"Destinations\" to see the same traffic grouped by company.", Th.F(9f), Th.Text, x, y, cw) + Th.D(12);
            Th.FillRound(g, Th.AccentSoft, new Rectangle(x, y, cw, Th.MeasureWrap(g, NoteText, Th.F(8.5f), cw - Th.D(28)) + Th.D(24)), Th.D(10));
            y += Th.D(12) + Th.Wrap(g, NoteText, Th.F(8.5f), Th.Mix(Th.Accent, Color.Black, 0.35f), x + Th.D(14), y + Th.D(12), cw - Th.D(28)) + Th.D(20);
            return y + Th.D(10);
        }

        const string NoteText = "Traffic is encrypted, so no tool can read exactly what's inside it without breaking that encryption. Telemetry Radar identifies who each app talks to and explains what those services are documented to collect.";

        int Pc(Graphics g, int x, int y, int cw)
        {
            y = Back(g, x, y);
            Th.FillRound(g, Th.AccentSoft, new Rectangle(x, y, Th.D(44), Th.D(44)), Th.D(12));
            Th.DrawPc(g, x + Th.D(22), y + Th.D(21), Th.D(24), Th.Accent);
            Th.Line(g, m.IsLinux ? "This computer" : "This PC", Th.F(13f, 1), Th.Text, x + Th.D(56), y + Th.D(2));
            Th.Line(g, m.Backend.Os.Display, Th.F(8.5f), Th.Sub, x + Th.D(56), y + Th.D(25), cw - Th.D(56));
            y += Th.D(62);

            int sh = m.Statuses.Values.Count(s => s.State == State.Sharing);
            int li = m.Statuses.Values.Count(s => s.State == State.Limited);
            int off = m.Statuses.Values.Count(s => s.State == State.Off);
            y = SectionTitle(g, "Privacy settings", x, y);
            int px = x;
            px += Pill(g, px, y, sh + " sharing", Th.Bad) + Th.D(6);
            px += Pill(g, px, y, li + " limited", Th.Warn) + Th.D(6);
            Pill(g, px, y, off + " off", Th.Good);
            y += Th.D(32);
            y += Th.Wrap(g, m.IsLinux
                ? "Linux distributions and desktops can send system reports, crash reports, package statistics and connectivity checks, and browsers and developer tools send their own telemetry. The Privacy settings tab explains each one and can turn it off for you, with an undo."
                : "Windows sends diagnostic data, crash reports, ad and suggestion data, and search queries. The Privacy settings tab explains each one and can turn it off for you, with an undo.", Th.F(9f), Th.Text, x, y, cw) + Th.D(12);
            if (!m.IsElevated)
            {
                y += Th.Wrap(g, m.IsLinux ? "Connections from other users' and system processes are hidden until you enable full view." : "Run as administrator to see every process.", Th.F(8.5f), Th.Warn, x, y, cw) + Th.D(8);
                y = Button(g, x, y, m.IsLinux ? "Enable full view" : "Run as administrator", Btn.Secondary, () => m.Elevate()).Bottom + Th.D(16);
            }
            y = Button(g, x, y, "Review privacy settings", Btn.Primary, () => m.SetTab(1)).Bottom + Th.D(24);

            var win = m.Model.Apps.Values.Where(a => a.IsWindowsComponent && a.FlaggedCount > 0).OrderByDescending(a => a.FlaggedCount).ToList();
            y = SectionTitle(g, m.IsLinux ? "System services sending data" : "Windows components sending data", x, y);
            if (win.Count == 0) y += Th.Wrap(g, "None seen yet in this session.", Th.F(9f), Th.Sub, x, y, cw) + Th.D(8);
            foreach (var a in win)
                y = AppRow(g, a, x, y, cw, Cats.Label(a.Worst), a.FlaggedCount.ToString(), Cats.Color(a.Worst));
            return y + Th.D(20);
        }

        int More(Graphics g, int x, int y, int cw)
        {
            y = Back(g, x, y);
            y += Th.Wrap(g, "More apps", Th.F(13f, 1), Th.Text, x, y, cw) + Th.D(4);
            y += Th.Wrap(g, "These didn't fit on the radar.", Th.F(8.5f), Th.Sub, x, y, cw) + Th.D(12);
            foreach (var a in m.HiddenApps)
                y = AppRow(g, a, x, y, cw, a.FlaggedCount > 0 ? Cats.Label(a.Worst) : (a.Active ? "online now" : Th.Ago(a.Last)),
                    a.FlaggedCount > 0 ? a.FlaggedCount.ToString() : null, Cats.Color(a.Worst));
            return y + Th.D(20);
        }

        int EndpointCard(Graphics g, Endpoint e, int x, int y, int cw)
        {
            var col = Cats.Color(e.Info.Cat);
            int inner = cw - Th.D(28);
            int h = Th.D(14);
            h += Th.MeasureWrap(g, e.Display, Th.F(9f, 1), inner) + Th.D(6);
            h += Th.D(22);
            h += Th.MeasureWrap(g, e.Info.Service, Th.F(8.5f, 1), inner) + Th.D(4);
            h += Th.MeasureWrap(g, e.Info.Shares, Th.F(8.5f), inner) + Th.D(14);
            var r = new Rectangle(x, y, cw, h);
            Th.FillRound(g, Th.Bg, r, Th.D(10));
            Th.FillRound(g, col, new Rectangle(x, y + Th.D(10), Th.D(4), h - Th.D(20)), Th.D(2));
            int ix = x + Th.D(16), iy = y + Th.D(12);
            iy += Th.Wrap(g, e.Display, Th.F(9f, 1), Th.Text, ix, iy, inner) + Th.D(6);
            int pw = Pill(g, ix, iy, Cats.Label(e.Info.Cat), col);
            Th.Line(g, e.Info.Owner + "  ·  " + (e.Active ? "now" : Th.Ago(e.Last)), Th.F(8f), Th.Sub, ix + pw + Th.D(8), iy + Th.D(3), inner - pw - Th.D(8));
            iy += Th.D(26);
            iy += Th.Wrap(g, e.Info.Service, Th.F(8.5f, 1), Th.Text, ix, iy, inner) + Th.D(4);
            Th.Wrap(g, e.Info.Shares, Th.F(8.5f), Th.Sub, ix, iy, inner);
            return y + h + Th.D(8);
        }

        int App(Graphics g, int x, int y, int cw, AppEntry a)
        {
            y = Back(g, x, y);
            AppIcon(g, a, new Rectangle(x, y + Th.D(2), Th.D(40), Th.D(40)));
            int tx = x + Th.D(54), tw = cw - Th.D(54);
            int ny = y + Th.Wrap(g, a.Name, Th.F(12.5f, 1), Th.Text, tx, y, tw);
            Th.Line(g, a.Publisher ?? "Unknown publisher", Th.F(8.5f), Th.Sub, tx, ny + Th.D(2), tw);
            y = Math.Max(y + Th.D(48), ny + Th.D(24)) + Th.D(6);

            int px = x;
            int fc = a.FlaggedCount;
            if (fc > 0) px += Pill(g, px, y, fc + (fc == 1 ? " telemetry / tracking server" : " telemetry / tracking servers"), Cats.Color(a.Worst)) + Th.D(6);
            else px += Pill(g, px, y, "No tracking seen", Th.Good) + Th.D(6);
            px += Pill(g, px, y, a.Active ? "Online now" : "Last seen " + Th.Ago(a.Last), a.Active ? Th.Accent : Th.Faint) + Th.D(6);
            if (a.Blocked) Pill(g, px, y, "Blocked", Th.Text, true);
            y += Th.D(32);

            if (a.Advice != null && a.Advice.About != null)
                y += Th.Wrap(g, a.Advice.About, Th.F(9f), Th.Text, x, y, cw) + Th.D(8);
            string path = a.ExePath ?? a.ExeName;
            if (!string.IsNullOrEmpty(a.ServiceDisplay)) path = (m.IsLinux ? "System service: " : "Windows service: ") + a.Services + (path != null ? "\n" + path : "");
            y += Th.Wrap(g, path, Th.F(7.5f), Th.Faint, x, y, cw) + Th.D(18);

            var eps = a.Eps.Values.OrderByDescending(e => Cats.Severity(e.Info.Cat)).ThenBy(e => e.First).ThenBy(e => e.Key).ToList();
            var flagged = eps.Where(e => e.Info.Flagged || e.Info.Cat == Cat.Experiments || e.Info.Cat == Cat.YourData).ToList();
            var other = eps.Except(flagged).ToList();

            y = SectionTitle(g, "Where it sends data (" + eps.Count + ")", x, y);
            foreach (var e in flagged) y = EndpointCard(g, e, x, y, cw);
            if (other.Count > 0)
            {
                if (flagged.Count > 0) y += Th.D(6);
                Th.Line(g, flagged.Count > 0 ? "Other connections" : "Connections", Th.F(8.5f, 1), Th.Sub, x, y);
                y += Th.D(22);
                int show = showAllOther ? other.Count : Math.Min(5, other.Count);
                foreach (var e in other.Take(show))
                {
                    Th.Dot(g, Cats.Color(e.Info.Cat), x + Th.D(5), y + Th.D(9), Th.D(4));
                    Th.Line(g, e.Display, Th.F(8.5f), Th.Text, x + Th.D(16), y, cw - Th.D(16));
                    Th.Line(g, Cats.Label(e.Info.Cat) + "  ·  " + e.Info.Owner + "  ·  " + (e.Active ? "now" : Th.Ago(e.Last)), Th.F(7.5f), Th.Faint, x + Th.D(16), y + Th.D(17), cw - Th.D(16));
                    y += Th.D(38);
                }
                if (other.Count > 5)
                    y = Button(g, x - Th.D(4), y, showAllOther ? "Show fewer" : "Show all " + other.Count, Btn.Ghost, () => { showAllOther = !showAllOther; Invalidate(); }, Th.D(26)).Bottom + Th.D(4);
            }
            y += Th.D(18);

            y = SectionTitle(g, "How to stop it", x, y);
            string stop = a.Advice != null && a.Advice.Stop != null ? a.Advice.Stop : Cats.StopAdvice(fc > 0 ? a.Worst : Cat.Service);
            y += Th.Wrap(g, stop, Th.F(9f), Th.Text, x, y, cw) + Th.D(14);
            int bx = x, by = y;
            var def = a.Advice != null && a.Advice.SettingId != null ? m.Backend.Defs.FirstOrDefault(d => d.Id == a.Advice.SettingId) : null;
            if (def != null)
            {
                string t = "Go to setting: " + def.Title;
                var r = Button(g, bx, by, t, Btn.Primary, () => m.GoToSetting(def.Id));
                by = r.Bottom + Th.D(8);
            }
            bool canBlock = m.Backend.CanBlock && a.ExePath != null && !a.IsSystemProcess && !(a.Services ?? "").Contains(",");
            if (a.ExeName == "system-hidden" && !m.IsElevated)
            {
                by = Button(g, bx, by, "Enable full view", Btn.Primary, () => m.Elevate()).Bottom + Th.D(8);
            }
            if (a.Blocked)
                bx = Button(g, bx, by, "Remove internet block", Btn.Secondary, () => m.UnblockApp(a)).Right + Th.D(8);
            else if (canBlock)
                bx = Button(g, bx, by, "Block internet access", Btn.Danger, () => m.BlockApp(a)).Right + Th.D(8);
            if (a.ExePath != null)
            {
                string t = "Show file";
                if (bx + ButtonWidth(g, t, Btn.Secondary) > x + cw) { bx = x; by += Th.D(40); }
                Button(g, bx, by, t, Btn.Secondary, () => m.Backend.OpenFileLocation(a.ExePath));
            }
            y = by + Th.D(44);
            if (!canBlock && !a.Blocked)
                y += Th.Wrap(g, m.IsLinux
                    ? "Linux firewalls can't block a single desktop app by name, so Telemetry Radar doesn't offer a block button here. Use the app's own settings, the Privacy settings tab, or uninstall the app."
                    : "This is a shared Windows process, so it can't be blocked safely on its own. Use the Privacy settings tab instead.", Th.F(8f), Th.Faint, x, y, cw) + Th.D(8);
            return y + Th.D(16);
        }

        int Dest(Graphics g, int x, int y, int cw, DestGroup d)
        {
            y = Back(g, x, y);
            var col = Cats.Color(d.Cat);
            Th.Initials(g, d.Owner, new RectangleF(x, y + Th.D(2), Th.D(40), Th.D(40)), col);
            Th.Line(g, d.Owner, Th.F(12.5f, 1), Th.Text, x + Th.D(54), y, cw - Th.D(54));
            Pill(g, x + Th.D(54), y + Th.D(26), Cats.Label(d.Cat), col);
            y += Th.D(60);

            y = SectionTitle(g, "What's shared", x, y);
            foreach (var grp in d.Eps.GroupBy(e => e.Info.Service))
            {
                var info = grp.First().Info;
                y += Th.Wrap(g, info.Service, Th.F(9f, 1), Th.Text, x, y, cw) + Th.D(3);
                y += Th.Wrap(g, info.Shares, Th.F(8.5f), Th.Sub, x, y, cw) + Th.D(12);
            }
            y += Th.D(8);

            var apps = d.Apps.ToList();
            y = SectionTitle(g, "Apps sending here (" + apps.Count + ")", x, y);
            foreach (var a in apps.OrderByDescending(a => a.Active).ThenBy(a => a.Name))
            {
                int n = d.Eps.Count(e => e.App == a);
                y = AppRow(g, a, x, y, cw, a.Active ? "online now" : Th.Ago(a.Last), n + (n == 1 ? " server" : " servers"), col);
            }
            y += Th.D(14);

            y = SectionTitle(g, "Servers", x, y);
            foreach (var e in d.Eps.GroupBy(e => e.Display).Select(gr => gr.OrderByDescending(e => e.Last).First()))
            {
                Th.Line(g, e.Display, Th.F(8.5f), Th.Text, x, y, cw);
                Th.Line(g, e.Ip + "  ·  " + (e.Active ? "now" : Th.Ago(e.Last)), Th.F(7.5f), Th.Faint, x, y + Th.D(17), cw);
                y += Th.D(38);
            }
            y += Th.D(14);

            y = SectionTitle(g, "How to stop it", x, y);
            y += Th.Wrap(g, Cats.StopAdvice(d.Cat), Th.F(9f), Th.Text, x, y, cw) + Th.D(14);
            string sid = null;
            if (d.Owner == "Microsoft")
            {
                if (d.Cat == Cat.Telemetry || d.Cat == Cat.Experiments) sid = "diag-level";
                else if (d.Cat == Cat.Crash) sid = "wer";
                else if (d.Cat == Cat.Advertising) sid = "suggestions";
                else if (d.Cat == Cat.Content) sid = "widgets";
                else if (d.Cat == Cat.YourData) sid = "websearch";
            }
            else if (d.Owner == "NVIDIA") sid = "nvidia";
            else if (d.Owner == "Mozilla") sid = "firefox";
            else if (d.Owner == "Google" && d.Cat == Cat.Experiments) sid = "chrome";
            var def = sid == null ? null : m.Backend.Defs.FirstOrDefault(x2 => x2.Id == sid);
            if (def != null) y = Button(g, x, y, "Go to setting: " + def.Title, Btn.Primary, () => m.GoToSetting(def.Id)).Bottom + Th.D(10);
            return y + Th.D(16);
        }
    }

    // ===================================================================== privacy settings
    public class SettingsView : UiCanvas
    {
        readonly MainForm m;
        readonly HashSet<string> expanded = new HashSet<string>();
        readonly Dictionary<string, int> cardY = new Dictionary<string, int>();
        string reveal;
        public string Flash;
        DateTime flashAt;

        public SettingsView(MainForm m) { this.m = m; }

        public void Reveal(string id) { reveal = id; Flash = id; flashAt = DateTime.Now; Invalidate(); }

        protected override int RenderContent(Graphics g, int w)
        {
            int maxW = Th.D(1180);
            int cw = Math.Min(maxW, w - Th.D(48));
            int x = (w - cw) / 2;
            int y = Th.D(24);
            cardY.Clear();

            // ---- summary card
            int sharing = m.SharingCount;
            var fixable = m.RecommendedFixable();
            int sh = Th.D(118);
            var sr = new Rectangle(x, y, cw, sh);
            Th.Card(g, sr, Th.D(14));
            int sx = x + Th.D(24);
            Color big = sharing > 0 ? Th.Bad : Th.Good;
            string head = m.Statuses.Count == 0 ? "Checking your settings..." :
                          sharing == 0 ? "Nothing is set to share data" :
                          sharing + (sharing == 1 ? " setting is" : " settings are") + " sharing data";
            Th.Dot(g, big, sx + Th.D(6), y + Th.D(36), Th.D(6));
            Th.Line(g, head, Th.F(15f, 1), Th.Text, sx + Th.D(22), y + Th.D(22), cw - Th.D(380));
            Th.Line(g, m.Backend.Os.Display, Th.F(8.5f), Th.Sub, sx + Th.D(22), y + Th.D(54), cw - Th.D(380));
            Th.Line(g, "Every change is backed up. Use Undo on a card to put it back.", Th.F(8.5f), Th.Faint, sx + Th.D(22), y + Th.D(74), cw - Th.D(380));
            int bx = x + cw - Th.D(24);
            string allT = m.BulkBusy ? "Working..." : "Turn off all recommended (" + fixable.Count + ")";
            int aw = ButtonWidth(g, allT, Btn.Primary);
            Button(g, bx - aw, y + Th.D(30), allT, Btn.Primary, () => m.FixAllRecommended(), Th.D(38), fixable.Count > 0 && !m.BulkBusy);
            int rw = ButtonWidth(g, "Re-check", Btn.Secondary);
            Button(g, bx - aw - Th.D(10) - rw, y + Th.D(30), "Re-check", Btn.Secondary, () => m.RecheckSettings(), Th.D(38));
            y += sh + Th.D(28);

            // ---- groups
            var groups = m.Backend.Defs.GroupBy(d => d.Group).ToList();
            var notInstalled = new List<SettingDef>();
            foreach (var grp in groups)
            {
                var defs = grp.Where(d => State(d) != TelemetryRadar.State.NotInstalled).ToList();
                notInstalled.AddRange(grp.Where(d => State(d) == TelemetryRadar.State.NotInstalled));
                if (defs.Count == 0) continue;
                Th.Line(g, grp.Key, Th.F(11f, 1), Th.Text, x + Th.D(2), y);
                int on = defs.Count(d => State(d) == TelemetryRadar.State.Sharing);
                string gs = on > 0 ? on + " sharing" : "all good";
                int gw = Th.W(g, grp.Key, Th.F(11f, 1));
                Pill(g, x + gw + Th.D(12), y + Th.D(2), gs, on > 0 ? Th.Bad : Th.Good);
                y += Th.D(34);

                int cols = cw >= Th.D(860) ? 2 : 1;
                int gap = Th.D(16);
                int colW = (cw - gap * (cols - 1)) / cols;
                var colY = new int[cols];
                for (int i = 0; i < cols; i++) colY[i] = y;
                foreach (var d in defs)
                {
                    int c = 0;
                    for (int i = 1; i < cols; i++) if (colY[i] < colY[c]) c = i;
                    int cx = x + c * (colW + gap);
                    int h = Card(g, d, cx, colY[c], colW, false);
                    Card(g, d, cx, colY[c], colW, true);
                    cardY[d.Id] = colY[c];
                    colY[c] += h + gap;
                }
                y = colY.Max() + Th.D(16);
            }
            if (notInstalled.Count > 0)
            {
                y += Th.Wrap(g, "Not found on this PC: " + string.Join(", ", notInstalled.Select(d => d.Title)) + ".", Th.F(8.5f), Th.Faint, x + Th.D(2), y, cw) + Th.D(10);
            }
            y += Th.Wrap(g, "Backups are saved in " + m.BackupLocation, Th.F(7.5f), Th.Faint, x + Th.D(2), y, cw) + Th.D(30);

            if (reveal != null && cardY.ContainsKey(reveal))
            {
                int target = Math.Max(0, cardY[reveal] - Th.D(20));
                reveal = null;
                BeginInvoke(new Action(() => ScrollTo(target)));
            }
            return y;
        }

        State State(SettingDef d)
        {
            Status s;
            return m.Statuses.TryGetValue(d.Id, out s) ? s.State : TelemetryRadar.State.Unknown;
        }

        /// <summary>Lays out (and when draw is true, paints) one setting card. Returns its height.</summary>
        int Card(Graphics g, SettingDef d, int x, int y, int w, bool draw)
        {
            Status st;
            m.Statuses.TryGetValue(d.Id, out st);
            var state = st == null ? TelemetryRadar.State.Unknown : st.State;
            bool busy = m.Busy.Contains(d.Id);
            bool hasBackup = m.Backend.HasBackup(d.Id);
            bool exp = expanded.Contains(d.Id);
            int pad = Th.D(20), iw = w - pad * 2;
            int h = 0;

            // measure
            h += pad + Th.D(24);
            h += Th.MeasureWrap(g, d.Title, Th.F(11f, 1), iw) + Th.D(2);
            string detail = st != null ? st.Detail : "Checking...";
            h += Th.MeasureWrap(g, detail, Th.F(8.5f), iw) + Th.D(14);
            h += Th.D(18) + Th.MeasureWrap(g, d.Shares, Th.F(9f), iw) + Th.D(12);
            if (d.Note != null) h += Th.MeasureWrap(g, d.Note, Th.F(8.5f), iw - Th.D(24)) + Th.D(20) + Th.D(12);
            if (exp) h += Th.D(18) + Th.MeasureWrap(g, d.HowTo, Th.F(9f), iw) + Th.D(12);
            h += Th.D(36) + pad;
            if (!draw) return h;

            var r = new Rectangle(x, y, w, h);
            Th.Card(g, r, Th.D(12));
            if (Flash == d.Id)
            {
                double t = (DateTime.Now - flashAt).TotalSeconds;
                if (t < 2.5)
                {
                    Th.StrokeRound(g, Th.A(Th.Accent, (int)(255 * (1 - t / 2.5))), new RectangleF(x + 1, y + 1, w - 2, h - 2), Th.D(12), Th.D(2.5f));
                    BeginInvoke(new Action(Invalidate));
                }
                else Flash = null;
            }
            int ix = x + pad, iy = y + pad;
            var sc = Th.StateColor(state);
            Th.Dot(g, sc, ix + Th.D(5), iy + Th.D(9), Th.D(4.5f));
            Th.Line(g, Th.StateLabel(state).ToUpperInvariant(), Th.F(7.5f, 1), sc, ix + Th.D(16), iy + Th.D(2));
            if (d.Recommended && (state == TelemetryRadar.State.Sharing || state == TelemetryRadar.State.Limited) && d.CanFix)
            {
                var tf = Th.F(7.5f);
                string rec = "Recommended to turn off";
                Th.Line(g, rec, tf, Th.Faint, x + w - pad - Th.W(g, rec, tf), iy + Th.D(2));
            }
            iy += Th.D(24);
            iy += Th.Wrap(g, d.Title, Th.F(11f, 1), Th.Text, ix, iy, iw) + Th.D(2);
            iy += Th.Wrap(g, detail, Th.F(8.5f), Th.Sub, ix, iy, iw) + Th.D(14);
            Th.Line(g, "WHAT'S SHARED", Th.F(7f, 1), Th.Faint, ix, iy);
            iy += Th.D(18);
            iy += Th.Wrap(g, d.Shares, Th.F(9f), Th.Text, ix, iy, iw) + Th.D(12);
            if (d.Note != null)
            {
                int nh = Th.MeasureWrap(g, d.Note, Th.F(8.5f), iw - Th.D(24)) + Th.D(20);
                Th.FillRound(g, Th.Hex("#FFF7E6"), new Rectangle(ix, iy, iw, nh), Th.D(8));
                Th.Wrap(g, d.Note, Th.F(8.5f), Th.Hex("#8A5300"), ix + Th.D(12), iy + Th.D(10), iw - Th.D(24));
                iy += nh + Th.D(12);
            }
            if (exp)
            {
                Th.Line(g, "HOW TO DO IT YOURSELF", Th.F(7f, 1), Th.Faint, ix, iy);
                iy += Th.D(18);
                iy += Th.Wrap(g, d.HowTo, Th.F(9f), Th.Text, ix, iy, iw) + Th.D(12);
            }

            // buttons
            int bx = ix, by = y + h - pad - Th.D(32);
            bool fixable = d.CanFix && (state == TelemetryRadar.State.Sharing || state == TelemetryRadar.State.Limited);
            if (busy) bx = Button(g, bx, by, "Working...", Btn.Primary, null, 0, false).Right + Th.D(8);
            else if (fixable) bx = Button(g, bx, by, "Turn off", Btn.Primary, () => m.FixSetting(d)).Right + Th.D(8);
            if (hasBackup && !busy) bx = Button(g, bx, by, "Undo", Btn.Secondary, () => m.UndoSetting(d)).Right + Th.D(8);
            if (d.Uri != null)
            {
                string ot = d.UriLabel != null ? d.UriLabel : d.Uri.StartsWith("ms-settings") ? "Open Settings" : d.Uri.StartsWith("app:") ? "Open in browser" :
                            d.Uri == "services.msc" ? "Open Services" : d.Uri == "taskschd.msc" ? "Open Task Scheduler" : d.Uri.StartsWith("windowsdefender") ? "Open Windows Security" : "Open";
                bx = Button(g, bx, by, ot, Btn.Secondary, () => m.Backend.Open(d.Uri)).Right + Th.D(8);
            }
            string ht = exp ? "Hide steps" : "Do it yourself";
            int hw = ButtonWidth(g, ht, Btn.Ghost);
            Button(g, Math.Max(bx, x + w - pad - hw), by, ht, Btn.Ghost, () => { if (!expanded.Remove(d.Id)) expanded.Add(d.Id); Invalidate(); });
            return h;
        }
    }

    // ===================================================================== activity log
    public class LogView : UiCanvas
    {
        readonly MainForm m;
        readonly TextBox search;
        bool onlyFlagged;
        List<Endpoint> rows = new List<Endpoint>();

        public LogView(MainForm m)
        {
            this.m = m;
            HeaderH = Th.D(72);
            search = new TextBox { BorderStyle = BorderStyle.None, Font = Th.F(10f), BackColor = Color.White, ForeColor = Th.Text };
            search.TextChanged += (s, e) => Invalidate();
            Controls.Add(search);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            search.SetBounds(Th.D(52), Th.D(18) + (Th.D(36) - search.PreferredHeight) / 2, Th.D(260), search.PreferredHeight);
        }

        protected override void RenderHeader(Graphics g, int w)
        {
            using (var b = new SolidBrush(Th.Bg)) g.FillRectangle(b, 0, 0, w, HeaderH);
            var sr = new Rectangle(Th.D(20), Th.D(18), Th.D(310), Th.D(36));
            Th.FillRound(g, Color.White, sr, Th.D(8));
            Th.StrokeRound(g, search.Focused ? Th.Accent : Th.Border, new RectangleF(sr.X + .5f, sr.Y + .5f, sr.Width - 1, sr.Height - 1), Th.D(8));
            using (var pen = new Pen(Th.Faint, Th.D(1.5f)))
            {
                g.DrawEllipse(pen, sr.X + Th.D(12), sr.Y + Th.D(11), Th.D(11), Th.D(11));
                g.DrawLine(pen, sr.X + Th.D(21), sr.Y + Th.D(20), sr.X + Th.D(25), sr.Y + Th.D(24));
            }
            if (search.Text.Length == 0 && !search.Focused)
                Th.Line(g, "Search apps, servers, companies...", Th.F(9.5f), Th.Faint, Th.D(52), sr.Y + (sr.Height - Th.F(9.5f).Height) / 2);

            int x = sr.Right + Th.D(14);
            x = Button(g, x, Th.D(22), "Everything", onlyFlagged ? Btn.Chip : Btn.ChipOn, () => { onlyFlagged = false; Invalidate(); }).Right + Th.D(6);
            x = Button(g, x, Th.D(22), "Telemetry & tracking only", onlyFlagged ? Btn.ChipOn : Btn.Chip, () => { onlyFlagged = true; Invalidate(); }).Right + Th.D(16);
            Th.Line(g, rows.Count + " connections", Th.F(8.5f), Th.Sub, x, Th.D(28));
            int ew = ButtonWidth(g, "Export CSV", Btn.Secondary);
            Button(g, w - Th.D(24) - ew, Th.D(20), "Export CSV", Btn.Secondary, () => m.ExportCsv());
        }

        protected override int RenderContent(Graphics g, int w)
        {
            string q = search.Text.Trim().ToLowerInvariant();
            rows = m.Model.AllEndpoints
                .Where(e => !onlyFlagged || e.Info.Flagged)
                .Where(e => q.Length == 0 || (e.App.Name ?? "").ToLowerInvariant().Contains(q) || (e.Display ?? "").Contains(q) ||
                            (e.Info.Owner ?? "").ToLowerInvariant().Contains(q) || Cats.Label(e.Info.Cat).ToLowerInvariant().Contains(q) || (e.App.ExeName ?? "").Contains(q))
                .OrderByDescending(e => e.Active).ThenByDescending(e => e.Last).ToList();

            int x = Th.D(20), cw = w - Th.D(40);
            int y = 0;
            int rh = Th.D(44);
            var card = new Rectangle(x, y, cw, Th.D(40) + Math.Max(1, rows.Count) * rh + Th.D(8));
            Th.Card(g, card, Th.D(12));
            // columns
            int cTime = Th.D(96), cApp = Math.Max(Th.D(170), cw / 5), cCat = Th.D(170), cOwner = Th.D(140), cSeen = Th.D(70);
            int cDest = cw - cTime - cApp - cCat - cOwner - cSeen - Th.D(32);
            int[] colX = new int[6];
            colX[0] = x + Th.D(16); colX[1] = colX[0] + cTime; colX[2] = colX[1] + cApp; colX[3] = colX[2] + cDest; colX[4] = colX[3] + cCat; colX[5] = colX[4] + cOwner;
            var hf = Th.F(7.5f, 1);
            string[] heads = { "LAST SEEN", "APP", "DESTINATION", "CATEGORY", "OWNER", "SEEN" };
            for (int i = 0; i < 6; i++) Th.Line(g, heads[i], hf, Th.Faint, colX[i], y + Th.D(14));
            y += Th.D(40);
            using (var pen = new Pen(Th.Border)) g.DrawLine(pen, x, y, x + cw, y);
            if (rows.Count == 0)
            {
                Th.Line(g, m.Model.LastUpdate == DateTime.MinValue ? "Scanning..." : "No connections match.", Th.F(9f), Th.Sub, colX[0], y + Th.D(14));
                return card.Bottom + Th.D(24);
            }
            int first = Math.Max(0, (ScrollY - y) / rh - 1);
            int last = Math.Min(rows.Count, first + ViewH / rh + 3);
            for (int i = first; i < last; i++)
            {
                var e = rows[i];
                int ry = y + i * rh;
                var rr = new Rectangle(x + 1, ry, cw - 2, rh);
                if (Hov(rr)) using (var b = new SolidBrush(Th.Hover)) g.FillRectangle(b, rr);
                if (i > 0) using (var pen = new Pen(Th.A(Th.Border, 150))) g.DrawLine(pen, x + Th.D(12), ry, x + cw - Th.D(12), ry);
                int ty = ry + (rh - Th.F(9f).Height) / 2;
                if (e.Active) { Th.Dot(g, Th.Good, colX[0] + Th.D(4), ry + rh / 2, Th.D(3.5f)); Th.Line(g, "now", Th.F(8.5f, 1), Th.Good, colX[0] + Th.D(14), ty); }
                else Th.Line(g, e.Last.ToString("HH:mm:ss"), Th.F(8.5f), Th.Sub, colX[0], ty);
                var ir = new Rectangle(colX[1], ry + (rh - Th.D(18)) / 2, Th.D(18), Th.D(18));
                if (e.App.Icon != null) g.DrawImage(e.App.Icon, ir); else Th.Initials(g, e.App.Name, ir, Th.NameColor(e.App.Name));
                Th.Line(g, e.App.Name, Th.F(9f, 1), Th.Text, colX[1] + Th.D(26), ty, cApp - Th.D(34));
                Th.Line(g, e.Display + (e.Host != null ? "  " + e.Ip : ""), Th.F(9f), Th.Text, colX[2], ty, cDest - Th.D(12));
                Pill(g, colX[3], ry + (rh - Th.D(20)) / 2, Cats.Label(e.Info.Cat), Cats.Color(e.Info.Cat));
                Th.Line(g, e.Info.Owner, Th.F(8.5f), Th.Sub, colX[4], ty, cOwner - Th.D(10));
                Th.Line(g, e.Hits + "x", Th.F(8.5f), Th.Sub, colX[5], ty);
                var key = e.App.Key;
                AddHit(rr, () => m.ShowAppOnRadar(key));
            }
            return card.Bottom + Th.D(24);
        }
    }
}
