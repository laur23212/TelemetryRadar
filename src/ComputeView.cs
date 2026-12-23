using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace TelemetryRadar
{
    /// <summary>Side panel of the "Hidden compute" tab.</summary>
    public class ComputePanel : UiCanvas
    {
        readonly MainForm m;
        public string Sel;
        string lastSel;
        bool allLaunches;
        readonly HashSet<string> open = new HashSet<string>();
        public ComputePanel(MainForm m) { this.m = m; BackColor = Color.White; }

        protected override void OnPaint(System.Windows.Forms.PaintEventArgs e)
        {
            if (Sel != lastSel) { lastSel = Sel; ScrollY = 0; }
            base.OnPaint(e);
            using (var pen = new Pen(Th.Border)) e.Graphics.DrawLine(pen, 0, 0, 0, ClientSize.Height);
        }

        protected override int RenderContent(Graphics g, int w)
        {
            int pad = Th.D(22), cw = w - pad * 2 - Th.D(6);
            if (Sel != null && Sel.StartsWith("cpu:"))
            {
                var a = m.Compute.Find(Sel.Substring(4));
                if (a != null) return App(g, pad, pad, cw, a);
            }
            return Overview(g, pad, pad, cw);
        }

        int Section(Graphics g, string t, int x, int y)
        {
            Th.Line(g, t.ToUpperInvariant(), Th.F(7.5f, 1), Th.Faint, x, y);
            return y + Th.D(22);
        }

        int Note(Graphics g, string t, int x, int y, int cw, Color bg, Color fg)
        {
            int h = Th.MeasureWrap(g, t, Th.F(8.5f), cw - Th.D(28)) + Th.D(24);
            Th.FillRound(g, bg, new Rectangle(x, y, cw, h), Th.D(10));
            Th.Wrap(g, t, Th.F(8.5f), fg, x + Th.D(14), y + Th.D(12), cw - Th.D(28));
            return y + h;
        }

        void Icon(Graphics g, ComputeApp a, Rectangle r)
        {
            var ic = m.ComputeIcon(a);
            if (ic != null) g.DrawImage(ic, r); else Th.Initials(g, a.Name, r, Th.NameColor(a.Name));
        }

        int Row(Graphics g, ComputeApp a, int x, int y, int cw, string sub, string badge, Color col)
        {
            var row = new Rectangle(x - Th.D(8), y, cw + Th.D(16), Th.D(46));
            if (Hov(row)) Th.FillRound(g, Th.Hover, row, Th.D(8));
            Icon(g, a, new Rectangle(x, y + Th.D(11), Th.D(24), Th.D(24)));
            int bw = Th.W(g, badge, Th.F(7.5f, 1)) + Th.D(14);
            Pill(g, x + cw - bw, y + Th.D(13), badge, col);
            Th.Line(g, a.Name, Th.F(9f, 1), Th.Text, x + Th.D(36), y + Th.D(6), cw - Th.D(44) - bw);
            Th.Line(g, sub, Th.F(8f), Th.Faint, x + Th.D(36), y + Th.D(24), cw - Th.D(44) - bw);
            var key = a.Key;
            AddHit(row, () => m.SelectCompute("cpu:" + key));
            return y + Th.D(48);
        }

        public static string Span(double coreSeconds)
        {
            if (coreSeconds < 60) return Math.Max(1, (int)coreSeconds) + " s";
            if (coreSeconds < 5400) return (coreSeconds / 60).ToString("0") + " min";
            return (coreSeconds / 3600).ToString("0.#") + " h";
        }

        int Overview(Graphics g, int x, int y, int cw)
        {
            var s = m.Compute;
            y += Th.Wrap(g, "Hidden compute", Th.F(14f, 1), Th.Text, x, y, cw) + Th.D(2);
            y += Th.Wrap(g, "Who is using your computer's power, and did you start it? Looks for hidden crypto miners and other work done behind your back.", Th.F(8.5f), Th.Sub, x, y, cw) + Th.D(16);

            var flagged = s.Apps.Where(a => a.Flagged).ToList();
            int badLaunches = s.Launches.Count(l => l.Suspicious);
            double hiddenCpu = Math.Min(100, s.Apps.Where(a => a.Verdict != Verdict.Yours).Sum(a => a.Cpu));
            var tiles = new[] {
                Tuple.Create(flagged.Count.ToString(), flagged.Count == 1 ? "program to check" : "programs to check", flagged.Count > 0 ? Verdicts.Color(flagged[0].Verdict) : Th.Good),
                Tuple.Create(hiddenCpu.ToString("0") + "%", "of the processor used without a window", hiddenCpu >= 25 ? Th.Warn : Th.Text),
                Tuple.Create(badLaunches.ToString(), "unsafe hidden commands", badLaunches > 0 ? Th.Bad : Th.Good),
            };
            int gap = Th.D(8), tw = (cw - gap * 2) / 3, th = Th.D(84);
            for (int i = 0; i < 3; i++)
            {
                var r = new Rectangle(x + i * (tw + gap), y, tw, th);
                Th.FillRound(g, Th.Bg, r, Th.D(10));
                Th.Line(g, tiles[i].Item1, Th.F(17f, 1), tiles[i].Item3, r.X + Th.D(12), r.Y + Th.D(10));
                Th.Wrap(g, tiles[i].Item2, Th.F(7.5f), Th.Sub, r.X + Th.D(12), r.Y + Th.D(44), tw - Th.D(20));
            }
            y += th + Th.D(24);

            y = Section(g, "Needs your attention", x, y);
            if (flagged.Count == 0)
                y += Th.Wrap(g, s.WarmingUp ? "Watching... It takes about a minute to tell steady work from a short burst." : "Nothing suspicious seen so far. Miners often wait until you're away, so leave Telemetry Radar running when you step away.", Th.F(9f), Th.Sub, x, y, cw) + Th.D(8);
            foreach (var a in flagged) y = Row(g, a, x, y, cw, a.Reasons.Count > 0 ? a.Reasons[0].Title : "", Verdicts.Label(a.Verdict), Verdicts.Color(a.Verdict));
            y += Th.D(16);

            if (!m.IsElevated && !m.IsLinux)
            {
                y = Note(g, "Without administrator rights, programs that open and close within a split second can be missed.", x, y, cw, Th.Hex("#FFF7E6"), Th.Hex("#8A5300")) + Th.D(10);
                y = Button(g, x, y, "Run as administrator", Btn.Secondary, () => m.Elevate()).Bottom + Th.D(20);
            }
            if (m.IsLinux && !s.CanSeeWindows)
                y = Note(g, "Your desktop (Wayland) doesn't let programs see each other's windows. Telemetry Radar goes by how each program was started instead.", x, y, cw, Th.Hex("#FFF7E6"), Th.Hex("#8A5300")) + Th.D(20);

            y = Section(g, "Commands that ran without you", x, y);
            y += Th.Wrap(g, "Small programs that opened and closed again, like a black window that flashes for a second.", Th.F(8.5f), Th.Sub, x, y, cw) + Th.D(8);
            if (s.Launches.Count == 0) y += Th.Wrap(g, "None seen in this session.", Th.F(9f), Th.Sub, x, y, cw) + Th.D(8);
            int show = allLaunches ? s.Launches.Count : Math.Min(4, s.Launches.Count);
            foreach (var l in s.Launches.Take(show)) y = LaunchCard(g, l, x, y, cw);
            if (s.Launches.Count > 4)
                y = Button(g, x - Th.D(4), y, allLaunches ? "Show fewer" : "Show all " + s.Launches.Count, Btn.Ghost, () => { allLaunches = !allLaunches; Invalidate(); }, Th.D(26)).Bottom;
            y += Th.D(20);

            y = Section(g, "While you were away", x, y);
            if (s.IdleNow < 0)
                y += Th.Wrap(g, "This desktop doesn't tell Telemetry Radar when you're away.", Th.F(9f), Th.Sub, x, y, cw) + Th.D(12);
            else if (s.AwaySeconds < 30)
                y += Th.Wrap(g, "Leave the computer alone for more than 3 minutes with Telemetry Radar open (it can be minimised). When you're back, this shows what used your processor in the meantime" + (m.IsLinux ? "." : ", with Windows' own work listed separately."), Th.F(9f), Th.Sub, x, y, cw) + Th.D(12);
            else
            {
                var awayApps = s.Apps.Where(a => (a.AwayCpuSec > 3 || a.AwayGpuSec > 3) && a.Vis != Vis.Window && !a.IsSelf).OrderByDescending(a => a.AwayCpuSec + a.AwayGpuSec).ToList();
                string sum = "You were away for " + Span(s.AwaySeconds) + ". " + (m.IsLinux
                    ? "Programs without a window used " + Span(s.MicrosoftAwaySec + s.OthersAwaySec) + " of processor time."
                    : "Windows and other Microsoft programs used " + Span(s.MicrosoftAwaySec) + " of processor time, and other programs without a window used " + Span(s.OthersAwaySec) + ".");
                y += Th.Wrap(g, sum, Th.F(9f), Th.Text, x, y, cw) + Th.D(8);
                foreach (var a in awayApps.Take(8))
                    y = Row(g, a, x, y, cw, (a.AwayGpuSec > 3 ? "graphics card " + Span(a.AwayGpuSec) + "  ·  " : "") + (a.Flagged ? Verdicts.Label(a.Verdict) : a.IsMicrosoft ? "Microsoft" + (a.Explanation != null ? "  ·  explained, click for details" : "") : (a.Publisher ?? "Unknown publisher")), Span(a.AwayCpuSec), a.Flagged ? Verdicts.Color(a.Verdict) : a.IsMicrosoft ? Th.Accent : Th.Faint);
                y += Th.D(8);
            }
            if (!m.IsLinux)
                y = Note(g, MicrosoftNote, x, y, cw, Th.AccentSoft, Th.Mix(Th.Accent, Color.Black, 0.35f)) + Th.D(20);

            y = Section(g, "What this can't do", x, y);
            y += Th.Wrap(g, "Telemetry Radar judges behaviour, so it can be wrong in both directions, and it isn't an antivirus. If something is marked red, also run a full scan with Microsoft Defender or your own antivirus." + (s.HasGpu ? "" : " Graphics card use can't be read on this computer, so a miner that only uses the graphics card is recognised by its name, command or connections."), Th.F(8.5f), Th.Sub, x, y, cw);
            return y + Th.D(20);
        }

        const string MicrosoftNote = "About \"Microsoft uses your idle PC\": a Microsoft patent application published in November 2026 describes training AI on idle gaming PCs, as something owners opt in to. It's an idea on paper, and there's no evidence that Windows does this today. If Windows ever starts, the work would show up in the list above.";

        int LaunchCard(Graphics g, Launch l, int x, int y, int cw)
        {
            string id = l.Name + "|" + l.CommandLine;
            bool exp = open.Contains(id);
            var col = l.Suspicious ? Th.Bad : Th.Faint;
            int inner = cw - Th.D(28);
            string how = l.Seconds < 0 ? "still running" : l.Seconds == 0 ? "gone in a split second" : "ran for " + (l.Seconds < 10 ? l.Seconds.ToString("0.#") : l.Seconds.ToString("0")) + " s";
            string head = l.Last.ToString("HH:mm:ss") + "  ·  " + how + (l.Count > 1 ? "  ·  " + l.Count + " times" : "");
            string cmd = l.CommandLine ?? "It closed before its command could be read.";
            if (!exp && cmd.Length > 110) cmd = cmd.Substring(0, 110) + "...";
            if (exp && cmd.Length > 3000) cmd = cmd.Substring(0, 3000) + "...";
            string why = string.Join("\n", l.Why.Select(s => "• " + s));
            string dec = l.Decoded == null ? null : "Unscrambled: " + (l.Decoded.Length > (exp ? 3000 : 140) ? l.Decoded.Substring(0, exp ? 3000 : 140) + "..." : l.Decoded);
            var small = Th.F(8f);
            int h = Th.D(12) + Th.D(20) + Th.D(20);
            if (why.Length > 0) h += Th.MeasureWrap(g, why, Th.F(8.5f, 1), inner) + Th.D(6);
            h += Th.MeasureWrap(g, "Started by " + l.Parent, small, inner) + Th.D(4) + Th.MeasureWrap(g, cmd, small, inner);
            if (dec != null) h += Th.D(6) + Th.MeasureWrap(g, dec, Th.F(8f, 1), inner);
            h += Th.D(12);
            var r = new Rectangle(x, y, cw, h);
            Th.FillRound(g, Hov(r) ? Th.Hover : Th.Bg, r, Th.D(10));
            Th.FillRound(g, col, new Rectangle(x, y + Th.D(10), Th.D(4), h - Th.D(20)), Th.D(2));
            AddHit(r, () => { if (!open.Remove(id)) open.Add(id); Invalidate(); });
            int ix = x + Th.D(16), iy = y + Th.D(12);
            Th.Line(g, l.Name, Th.F(9f, 1), Th.Text, ix, iy, inner); iy += Th.D(20);
            Th.Line(g, head, small, Th.Sub, ix, iy, inner); iy += Th.D(20);
            if (why.Length > 0) iy += Th.Wrap(g, why, Th.F(8.5f, 1), l.Suspicious ? Th.Mix(Th.Bad, Color.Black, 0.2f) : Th.Text, ix, iy, inner) + Th.D(6);
            iy += Th.Wrap(g, "Started by " + l.Parent, small, Th.Sub, ix, iy, inner) + Th.D(4);
            iy += Th.Wrap(g, cmd, small, Th.Faint, ix, iy, inner);
            if (dec != null) Th.Wrap(g, dec, Th.F(8f, 1), Th.Text, ix, iy + Th.D(6), inner);
            return y + h + Th.D(8);
        }

        void Chart(Graphics g, ComputeApp a, Rectangle r)
        {
            Th.FillRound(g, Th.Bg, r, Th.D(10));
            var pr = new Rectangle(r.X + Th.D(12), r.Y + Th.D(28), r.Width - Th.D(24), r.Height - Th.D(40));
            float max = 10;
            foreach (var v in a.CpuHistory.Concat(a.GpuHistory)) max = Math.Max(max, v);
            max = max <= 10 ? 10 : max <= 25 ? 25 : max <= 50 ? 50 : 100;
            bool gpu = a.GpuHistory.Any(v => v >= 1);
            int lx = pr.X;
            foreach (var t in gpu ? new[] { "Processor", "Graphics card" } : new[] { "Processor" })
            {
                Th.Dot(g, t == "Processor" ? Th.Accent : Th.Hex("#7048E8"), lx + Th.D(4), r.Y + Th.D(17), Th.D(3.5f));
                Th.Line(g, t, Th.F(7.5f), Th.Sub, lx + Th.D(12), r.Y + Th.D(10));
                lx += Th.W(g, t, Th.F(7.5f)) + Th.D(26);
            }
            string top = "last 3 minutes, scale 0-" + max.ToString("0") + "%";
            Th.Line(g, top, Th.F(7.5f), Th.Faint, pr.Right - Th.W(g, top, Th.F(7.5f)), r.Y + Th.D(10));
            using (var pen = new Pen(Th.Border)) { g.DrawLine(pen, pr.X, pr.Bottom, pr.Right, pr.Bottom); g.DrawLine(pen, pr.X, pr.Y, pr.Right, pr.Y); }
            if (gpu) Series(g, a.GpuHistory, pr, max, Th.Hex("#7048E8"));
            Series(g, a.CpuHistory, pr, max, Th.Accent);
        }

        static void Series(Graphics g, float[] h, Rectangle r, float max, Color c)
        {
            const int slots = 90; // one point every 2 seconds
            if (h.Length < 2) return;
            var tail = h.Skip(Math.Max(0, h.Length - slots)).ToArray();
            var pts = tail.Select((v, i) => new PointF(r.Right - (tail.Length - 1 - i) * r.Width / (float)(slots - 1), r.Bottom - Math.Min(1, v / max) * r.Height)).ToArray();
            using (var pen = new Pen(c, Th.D(1.8f)) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
        }

        int App(Graphics g, int x, int y, int cw, ComputeApp a)
        {
            y = Button(g, x - Th.D(4), y - Th.D(6), "< Overview", Btn.Ghost, () => m.SelectCompute(null), Th.D(26)).Bottom + Th.D(8);
            if (a.Unaccounted) Th.Initials(g, "?", new RectangleF(x, y + Th.D(2), Th.D(40), Th.D(40)), Th.Warn); else Icon(g, a, new Rectangle(x, y + Th.D(2), Th.D(40), Th.D(40)));
            int tx = x + Th.D(54), tw = cw - Th.D(54);
            int ny = y + Th.Wrap(g, a.Name, Th.F(12.5f, 1), Th.Text, tx, y, tw);
            Th.Line(g, a.Unaccounted ? "No process found" : a.Publisher ?? "Unknown publisher", Th.F(8.5f), Th.Sub, tx, ny + Th.D(2), tw);
            y = Math.Max(y + Th.D(48), ny + Th.D(24)) + Th.D(6);
            int px = x + Pill(g, x, y, a.Trusted ? "Trusted by you" : Verdicts.Label(a.Verdict), Verdicts.Color(a.Verdict), a.Verdict == Verdict.Danger) + Th.D(6);
            Pill(g, px, y, a.Running ? "Running now" : "Closed", a.Running ? Th.Accent : Th.Faint);
            y += Th.D(32);

            Chart(g, a, new Rectangle(x, y, cw, Th.D(110)));
            y += Th.D(118);
            y += Th.Wrap(g, "Last minute: " + ComputeEngine.Load(a.AvgCpu, a.AvgGpu) + "." + (a.AwayCpuSec > 1 ? " While you were away: " + Span(a.AwayCpuSec) + " of processor time" + (a.AwayGpuSec > 3 ? " and " + Span(a.AwayGpuSec) + " of graphics card time." : ".") : ""), Th.F(8.5f), Th.Sub, x, y, cw) + Th.D(16);

            if (a.Reasons.Count > 0 && a.Verdict != Verdict.Known && a.Verdict != Verdict.Background)
            {
                bool ok = a.Verdict == Verdict.Yours;
                y = Section(g, ok ? "What Telemetry Radar noticed" : "Why it's marked", x, y);
                foreach (var r in a.Reasons.OrderByDescending(r => r.Weight))
                {
                    int h = Th.D(24) + Th.MeasureWrap(g, r.Title, Th.F(9f, 1), cw - Th.D(28)) + Th.D(3) + Th.MeasureWrap(g, r.Text, Th.F(8.5f), cw - Th.D(28));
                    Th.FillRound(g, Th.Bg, new Rectangle(x, y, cw, h), Th.D(10));
                    Th.FillRound(g, ok ? Th.Faint : r.Weight >= 35 ? Th.Bad : Th.Warn, new Rectangle(x, y + Th.D(10), Th.D(4), h - Th.D(20)), Th.D(2));
                    int iy = y + Th.D(12);
                    iy += Th.Wrap(g, r.Title, Th.F(9f, 1), Th.Text, x + Th.D(16), iy, cw - Th.D(28)) + Th.D(3);
                    Th.Wrap(g, r.Text, Th.F(8.5f), Th.Sub, x + Th.D(16), iy, cw - Th.D(28));
                    y += h + Th.D(8);
                }
                y += Th.D(10);
            }
            string sum = a.Trusted ? "You marked this program as your own. If its file changes, it's checked again." :
                a.IsMiner && a.Verdict == Verdict.Yours ? "This is a miner, and it's running in plain sight, so Telemetry Radar treats it as yours. If you didn't open it, stop it below." :
                a.Explanation != null ? a.Explanation :
                a.Verdict == Verdict.Background ? "It runs without a window. That's normal for many programs, and nothing else about it looks suspicious." : null;
            if (sum != null) { y = Section(g, "What it is", x, y); y += Th.Wrap(g, sum, Th.F(9f), Th.Text, x, y, cw) + Th.D(16); }

            if (!a.Unaccounted)
            {
                y = Section(g, "Where it came from", x, y);
                Action<string, string> line = null;
                int yy = y;
                line = (k, v) => { if (string.IsNullOrEmpty(v)) return; Th.Line(g, k, Th.F(8f, 1), Th.Sub, x, yy); yy += Th.D(17); yy += Th.Wrap(g, v.Length > 700 ? v.Substring(0, 700) + "..." : v, Th.F(8f), Th.Text, x, yy, cw) + Th.D(8); };
                line("On screen", a.VisText ?? (a.Running ? "Nothing on screen shows that it's running" : null));
                line("Started by", a.StartedBy);
                line(m.IsLinux ? "System service" : "Windows service", a.Services);
                line("File", a.ExePath ?? a.ExeName);
                line("Command", a.CommandLine);
                List<string> auto;
                if (a.Flagged && m.ComputeAutostart(a, out auto)) line("Starts by itself from", auto.Count > 0 ? string.Join("\n", auto) : "No startup entry found");
                y = yy + Th.D(8);
            }

            bool actions = a.CanStop || a.ExePath != null;
            if (actions)
            {
                y = Section(g, "What you can do", x, y);
                if (a.Flagged) y += Th.Wrap(g, "If you don't recognise it: stop it, remove the startup entry above so it can't come back, and run a full antivirus scan.", Th.F(9f), Th.Text, x, y, cw) + Th.D(12);
                else if (a.Verdict == Verdict.Known || a.IsMicrosoft) y += Th.Wrap(g, "This is normal background work, so it's best left alone. It stops when it's done.", Th.F(9f), Th.Text, x, y, cw) + Th.D(12);
                int bx = x, by = y;
                Action<string, Btn, Action> btn = (t, st, act) =>
                {
                    int bw = ButtonWidth(g, t, st);
                    if (bx > x && bx + bw > x + cw) { bx = x; by += Th.D(40); }
                    bx = Button(g, bx, by, t, st, act).Right + Th.D(8);
                };
                var def = a.SettingId != null ? m.Backend.Defs.FirstOrDefault(d => d.Id == a.SettingId) : null;
                if (def != null) btn("Go to setting: " + def.Title, Btn.Primary, () => m.GoToSetting(def.Id));
                if (a.CanStop) btn("Stop it now", Btn.Danger, () => m.StopCompute(a));
                if (a.Flagged && m.CanBlockCompute(a)) btn("Block internet access", Btn.Danger, () => m.BlockCompute(a));
                if (a.ExePath != null) btn("Show file", Btn.Secondary, () => m.Backend.OpenFileLocation(a.ExePath));
                if (a.ExePath != null && a.Verdict != Verdict.Known) btn("Look up on VirusTotal", Btn.Secondary, () => m.LookUpFile(a));
                if (a.Trusted) btn("Stop trusting it", Btn.Secondary, () => m.TrustCompute(a, false));
                else if (a.Flagged) btn("This is mine", Btn.Secondary, () => m.TrustCompute(a, true));
                y = by + Th.D(44);
                if (a.ExePath != null && a.Verdict != Verdict.Known) y += Th.Wrap(g, "VirusTotal opens in your browser with the file's fingerprint. The file itself isn't sent.", Th.F(8f), Th.Faint, x, y, cw);
            }
            return y + Th.D(24);
        }
    }
}
