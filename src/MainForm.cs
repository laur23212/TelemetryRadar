using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace TelemetryRadar
{
    public class MainForm : Form
    {
        public readonly Model Model = new Model();
        public readonly IBackend Backend;
        readonly ICollector collector;
        public Dictionary<string, Status> Statuses = new Dictionary<string, Status>();
        public readonly HashSet<string> Busy = new HashSet<string>();
        HashSet<string> blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly DateTime StartedAt = DateTime.Now;
        public int Tab;
        public bool Paused, BulkBusy;
        public string ToastText;
        public bool ToastOk;
        DateTime toastUntil;
        public List<AppEntry> HiddenApps = new List<AppEntry>();
        public string BackupLocation;

        readonly HeaderBar header;
        readonly Panel radarTab;
        readonly RadarView radar;
        readonly DetailPanel detail;
        readonly SettingsView settings;
        readonly LogView log;
        readonly System.Windows.Forms.Timer uiTimer;
        Thread poller;
        volatile bool running = true;
        DateTime lastCheck = DateTime.MinValue;

        public readonly bool IsLinux;

        public MainForm(bool demo, bool linux)
        {
            IsLinux = linux;
            Backend = demo ? (IBackend)new DemoBackend(linux) : (linux ? (IBackend)new LinuxBackend() : new WindowsBackend());
            collector = demo ? (ICollector)new DemoCollector(linux) : (linux ? (ICollector)new LinuxCollector() : new WindowsCollector());
            BackupLocation = demo ? "%LOCALAPPDATA%\\TelemetryRadar\\backups.json" : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelemetryRadar", "backups.json");

            Text = "Telemetry Radar";
            BackColor = Th.Bg;
            StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(Th.D(1360), wa.Width - Th.D(40)), Math.Min(Th.D(860), wa.Height - Th.D(40)));
            MinimumSize = new Size(Th.D(1000), Th.D(660));
            try { Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("TelemetryRadar.app.ico")); } catch { }

            header = new HeaderBar(this) { Dock = DockStyle.Top, Height = Th.D(68) };
            radar = new RadarView { Dock = DockStyle.Fill, Source = BuildRadarItems, PcLabel = linux ? "This computer" : "This PC" };
            detail = new DetailPanel(this) { Dock = DockStyle.Right, Width = Th.D(400) };
            radarTab = new Panel { Dock = DockStyle.Fill };
            radarTab.Controls.Add(radar);
            radarTab.Controls.Add(detail);
            radar.BringToFront();
            settings = new SettingsView(this) { Dock = DockStyle.Fill, Visible = false };
            log = new LogView(this) { Dock = DockStyle.Fill, Visible = false };
            Controls.Add(radarTab);
            Controls.Add(settings);
            Controls.Add(log);
            Controls.Add(header);
            radarTab.BringToFront(); settings.BringToFront(); log.BringToFront();

            radar.Selected += key => SelectItem(key, false);
            radar.ModeChanged += () => { detail.Sel = null; radar.Refresh2(); detail.Invalidate(); };

            Model.Changed += () =>
            {
                foreach (var a in Model.Apps.Values) a.Blocked = blocked.Contains(a.Key);
                radar.Refresh2();
                detail.Invalidate();
                if (Tab == 2) log.Invalidate();
                header.Invalidate();
            };

            uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            uiTimer.Tick += (s, e) =>
            {
                if (ToastText != null && DateTime.Now > toastUntil) ToastText = null;
                header.Invalidate();
                if ((DateTime.Now - lastCheck).TotalSeconds > 90) RecheckSettings();
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            uiTimer.Start();
            RecheckSettings();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var b = Backend.BlockedApps();
                Ui(() => { blocked = b; foreach (var a in Model.Apps.Values) a.Blocked = blocked.Contains(a.Key); });
            });
            poller = new Thread(PollLoop) { IsBackground = true, Name = "poller" };
            poller.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            running = false;
            base.OnFormClosing(e);
        }

        /// <summary>
        /// Samples the connection table every 500 ms (short telemetry uploads only last a moment)
        /// and pushes the union of what was seen to the UI every 2 seconds.
        /// </summary>
        void PollLoop()
        {
            var window = new Dictionary<string, ConnInfo>();
            int n = 0;
            while (running)
            {
                if (!Paused)
                {
                    try
                    {
                        foreach (var c in collector.Poll())
                        {
                            var k = c.Pid + "|" + c.Ip + "|" + c.Port;
                            ConnInfo prev;
                            if (!window.TryGetValue(k, out prev) || (prev.Host == null && c.Host != null)) window[k] = c;
                        }
                    }
                    catch (Exception ex) { Debug.WriteLine(ex); }
                    if (++n % 4 == 1)
                    {
                        var batch = window.Values.ToList();
                        window = new Dictionary<string, ConnInfo>();
                        Ui(() => Model.Merge(batch, collector));
                    }
                }
                for (int i = 0; i < 5 && running; i++) Thread.Sleep(100);
            }
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        // ------------------------------------------------------------------ radar items
        List<RadarItem> BuildRadarItems()
        {
            var now = DateTime.Now;
            var list = new List<RadarItem>();
            if (!radar.ByDestination)
            {
                var apps = Model.Apps.Values
                    .Where(a => a.Active || (now - a.Last).TotalMinutes < 10)
                    .Where(a => !radar.OnlyFlagged || a.FlaggedCount > 0)
                    .OrderByDescending(a => a.FlaggedCount > 0).ThenByDescending(a => a.Active).ThenByDescending(a => a.FlaggedCount).ThenBy(a => a.Name)
                    .ToList();
                const int max = 22;
                var shown = apps.Take(apps.Count > max ? max - 1 : max).ToList();
                HiddenApps = apps.Skip(shown.Count).ToList();
                foreach (var a in shown.OrderByDescending(a => a.FlaggedCount > 0).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
                {
                    int fc = a.FlaggedCount;
                    var worst = a.Worst;
                    var it = new RadarItem
                    {
                        Key = "app:" + a.Key, Title = Short(a.Name), Icon = a.Icon, Tag = a, Active = a.Active, Blocked = a.Blocked,
                        Flagged = fc > 0, Badge = fc, Ring = fc > 0 ? Cats.Color(worst) : Th.Border,
                        Sub = fc > 0 ? Cats.Label(worst) : (a.Active ? a.ActiveConns + (a.ActiveConns == 1 ? " connection" : " connections") : "idle"),
                    };
                    var act = a.Eps.Values.Where(e => e.Active).ToList();
                    foreach (var e in act) it.PacketColors.Add(Cats.Color(e.Info.Cat));
                    it.Rate = Math.Min(3.0, 0.5 + 0.4 * act.Count);
                    list.Add(it);
                }
                if (HiddenApps.Count > 0)
                    list.Add(new RadarItem { Key = "more", Title = "+" + HiddenApps.Count, Sub = "more apps", IsMore = true, Active = true, Ring = Th.Border });
            }
            else
            {
                HiddenApps = new List<AppEntry>();
                var groups = Model.Destinations()
                    .Where(d => d.Active || d.Eps.Any(e => (now - e.Last).TotalMinutes < 10))
                    .Where(d => !radar.OnlyFlagged || Cats.Flagged(d.Cat))
                    .OrderByDescending(d => Cats.Severity(d.Cat)).ThenByDescending(d => d.Eps.Count)
                    .Take(24).ToList();
                foreach (var d in groups.OrderByDescending(d => Cats.Flagged(d.Cat)).ThenBy(d => d.Owner).ThenBy(d => d.Cat))
                {
                    bool fl = Cats.Flagged(d.Cat);
                    int apps = d.Apps.Count();
                    var it = new RadarItem
                    {
                        Key = "dest:" + d.Key, Title = Short(d.Owner), Sub = Cats.Label(d.Cat), Tag = d, Active = d.Active,
                        Flagged = fl, Badge = fl ? apps : 0, Ring = fl ? Cats.Color(d.Cat) : Th.Border,
                    };
                    int act = d.Eps.Count(e => e.Active);
                    it.PacketColors.Add(Cats.Color(d.Cat));
                    it.Rate = Math.Min(3.0, 0.4 + 0.4 * act);
                    list.Add(it);
                }
            }
            return list;
        }

        static string Short(string s)
        {
            if (s == null) return "?";
            return s;
        }

        // ------------------------------------------------------------------ navigation
        public void SetTab(int t)
        {
            Tab = t;
            radarTab.Visible = t == 0;
            settings.Visible = t == 1;
            log.Visible = t == 2;
            header.Invalidate();
            if (t == 1) settings.Invalidate();
            if (t == 2) log.Invalidate();
        }

        public void SelectItem(string key, bool fromList = false)
        {
            if (key != null && key.StartsWith("app:") && radar.ByDestination)
            {
                radar.ByDestination = false;
                radar.Refresh2();
            }
            if (Tab != 0) SetTab(0);
            detail.Sel = key;
            radar.SelectedKey = key;
            detail.Invalidate();
        }

        public void ShowAppOnRadar(string appKey) { SelectItem("app:" + appKey, true); }

        public void GoToSetting(string id)
        {
            SetTab(1);
            settings.Reveal(id);
        }

        public void TogglePause() { Paused = !Paused; header.Invalidate(); }

        public void Toast(string text, bool ok)
        {
            ToastText = text; ToastOk = ok; toastUntil = DateTime.Now.AddSeconds(ok ? 6 : 12);
            header.Invalidate();
        }

        public void ClearToast() { ToastText = null; header.Invalidate(); }

        public int SharingCount { get { return Statuses.Values.Count(s => s.State == State.Sharing); } }

        public List<SettingDef> RecommendedFixable()
        {
            return Backend.Defs.Where(d => d.Recommended && d.CanFix && Statuses.ContainsKey(d.Id) &&
                (Statuses[d.Id].State == State.Sharing || Statuses[d.Id].State == State.Limited)).ToList();
        }

        // ------------------------------------------------------------------ settings actions
        public void RecheckSettings()
        {
            lastCheck = DateTime.Now;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var r = Backend.CheckAll();
                Ui(() => { Statuses = r; settings.Invalidate(); header.Invalidate(); detail.Invalidate(); });
            });
        }

        public void FixSetting(SettingDef d)
        {
            var ops = Backend.IsDemo ? new List<Op>() : d.Ops();
            var bullets = ops.Select(o => o.Describe()).ToList();
            bool root = ops.OfType<LOp>().Any(o => o.Root);
            string msg = "Telemetry Radar will make these changes and save a backup first, so you can undo them from this card." +
                (root ? " Linux will ask for your password because system files are changed." : "") + (d.Note != null ? "\n\n" + d.Note : "");
            if (!ConfirmDialog.Ask(this, "Turn off " + d.Title + "?", msg, bullets, "Turn off")) return;
            RunSettingAction(d, () => Backend.Apply(d));
        }

        public void UndoSetting(SettingDef d)
        {
            RunSettingAction(d, () => Backend.Undo(d));
        }

        void RunSettingAction(SettingDef d, Func<ActionResult> f)
        {
            Busy.Add(d.Id);
            settings.Invalidate();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                ActionResult res;
                try { res = f(); } catch (Exception ex) { res = new ActionResult(false, ex.Message); }
                Status st = null;
                try { st = Backend.IsDemo ? Backend.CheckAll()[d.Id] : d.Check(); } catch { }
                Ui(() =>
                {
                    Busy.Remove(d.Id);
                    if (st != null) Statuses[d.Id] = st;
                    Toast(res.Message, res.Ok);
                    settings.Invalidate();
                    header.Invalidate();
                });
            });
        }

        public void FixAllRecommended()
        {
            var list = RecommendedFixable();
            if (list.Count == 0) return;
            if (!ConfirmDialog.Ask(this, "Turn off " + list.Count + " recommended settings?",
                "These have little or no effect on how Windows and your apps work. Each one is backed up first and can be undone separately from its card. Some changes take effect after you sign out or restart.",
                list.Select(d => d.Title + (d.Note != null ? " (" + d.Note.Split('.')[0] + ")" : "")).ToList(), "Turn off all")) return;
            BulkBusy = true;
            foreach (var d in list) Busy.Add(d.Id);
            settings.Invalidate();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                int ok = 0, fail = 0;
                string firstErr = null;
                foreach (var d in list)
                {
                    ActionResult r;
                    try { r = Backend.Apply(d); } catch (Exception ex) { r = new ActionResult(false, ex.Message); }
                    if (r.Ok) ok++; else { fail++; if (firstErr == null) firstErr = r.Message; }
                    var dd = d;
                    Ui(() => { Busy.Remove(dd.Id); settings.Invalidate(); });
                }
                var all = Backend.CheckAll();
                Ui(() =>
                {
                    BulkBusy = false;
                    Statuses = all;
                    Toast(fail == 0 ? "Turned off " + ok + " settings. Restart your PC for all of them to take effect." : ok + " turned off, " + fail + " failed: " + firstErr, fail == 0);
                    settings.Invalidate();
                    header.Invalidate();
                });
            });
        }

        // ------------------------------------------------------------------ app actions
        public void BlockApp(AppEntry a)
        {
            if (!Backend.CanBlock) return;
            string warn = a.Advice != null && a.Advice.Essential
                ? "This is an important Windows or security component. Blocking it can stop Windows from working properly."
                : "The app won't be able to reach the internet at all, so its online features (sign-in, sync, updates) will stop working too.";
            if (!ConfirmDialog.Ask(this, "Block " + a.Name + "?", warn + " Telemetry Radar adds an outbound rule to Windows Defender Firewall. You can remove it here at any time.",
                new List<string> { a.ExePath + (a.Services != null ? "  (service: " + a.Services + ")" : "") }, "Block", true)) return;
            var res = Backend.Block(a);
            if (res.Ok) { blocked.Add(a.Key); a.Blocked = true; }
            Toast(res.Message, res.Ok);
            radar.Refresh2();
            detail.Invalidate();
        }

        public void UnblockApp(AppEntry a)
        {
            var res = Backend.Unblock(a);
            if (res.Ok) { blocked.Remove(a.Key); a.Blocked = false; }
            Toast(res.Message, res.Ok);
            radar.Refresh2();
            detail.Invalidate();
        }

        public void ExportCsv()
        {
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "TelemetryRadar-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".csv" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { Model.ExportCsv(dlg.FileName); Toast("Saved " + Path.GetFileName(dlg.FileName), true); }
                catch (Exception ex) { Toast("Couldn't save: " + ex.Message, false); }
            }
        }

        /// <summary>True when Telemetry Radar can see every process's connections.</summary>
        public bool IsElevated
        {
            get
            {
                if (Backend.IsDemo) return true;
                var lc = collector as LinuxCollector;
                return lc != null ? lc.Elevated || lc.HelperStarting : Backend.Os.IsAdmin;
            }
        }

        public void Elevate()
        {
            var lc = collector as LinuxCollector;
            if (lc == null) { RestartElevated(); return; }
            string err;
            if (lc.StartElevated(out err)) Toast("Full view: enter your password in the system prompt", true);
            else Toast(err, false);
        }

        public void RestartElevated()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" });
                Close();
            }
            catch { Toast("Administrator permission was declined", false); }
        }
    }
}
