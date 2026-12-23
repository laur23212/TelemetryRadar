using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace TelemetryRadar
{
    /// <summary>Reads processes from /proc, windows from X11 and NVIDIA GPU use from nvidia-smi.</summary>
    public class LinuxComputeSource : IComputeSource
    {
        [DllImport("libc", SetLastError = true)] static extern int readlink(string path, byte[] buf, int size);
        [DllImport("libc", SetLastError = true)] static extern int kill(int pid, int sig);
        [DllImport("libX11.so.6")] static extern IntPtr XOpenDisplay(string name);
        [DllImport("libX11.so.6")] static extern IntPtr XDefaultRootWindow(IntPtr d);
        [DllImport("libX11.so.6")] static extern IntPtr XInternAtom(IntPtr d, string name, bool onlyIfExists);
        [DllImport("libX11.so.6")] static extern int XGetWindowProperty(IntPtr d, IntPtr w, IntPtr prop, IntPtr off, IntPtr len, bool del, IntPtr type, out IntPtr actual, out int format, out IntPtr n, out IntPtr after, out IntPtr data);
        [DllImport("libX11.so.6")] static extern int XFree(IntPtr p);
        [DllImport("libXss.so.1")] static extern int XScreenSaverQueryInfo(IntPtr d, IntPtr w, IntPtr info);
        [DllImport("libXss.so.1")] static extern IntPtr XScreenSaverAllocInfo();

        readonly LinuxCollector names = new LinuxCollector(); // own copy: it isn't made to be shared between threads
        readonly Dictionary<int, ProcSample> known = new Dictionary<int, ProcSample>();
        readonly Dictionary<int, Vis> evidence = new Dictionary<int, Vis>();
        readonly HashSet<int> hasTty = new HashSet<int>();
        IntPtr display = IntPtr.Zero, xss = IntPtr.Zero;
        readonly bool wayland, nvidia;
        volatile bool running = true;
        Dictionary<int, double> gpu = new Dictionary<int, double>();

        public bool IsLinux { get { return true; } }
        public int Cores { get { return Environment.ProcessorCount; } }
        public bool CanSeeWindows { get { return !wayland && display != IntPtr.Zero; } }
        public bool HasGpu { get { return nvidia; } }

        public LinuxComputeSource()
        {
            wayland = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "wayland" || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
            try { display = XOpenDisplay(null); } catch { }
            if (!wayland && display != IntPtr.Zero) try { xss = XScreenSaverAllocInfo(); } catch { }
            nvidia = Sh.Has("nvidia-smi");
            if (nvidia) new System.Threading.Thread(GpuLoop) { IsBackground = true, Name = "compute-gpu" }.Start();
        }

        void GpuLoop()
        {
            while (running)
            {
                // "# gpu pid type sm mem ..." : one line per process, sm is the compute share in percent
                var o = Sh.Out("nvidia-smi", "pmon -c 1 -s u", 6000);
                var d = new Dictionary<int, double>();
                foreach (var l in (o ?? "").Split('\n'))
                {
                    var f = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    int pid; double sm;
                    if (f.Length < 4 || f[0].StartsWith("#") || !int.TryParse(f[1], out pid) || !double.TryParse(f[3], out sm)) continue;
                    double old;
                    d.TryGetValue(pid, out old);
                    d[pid] = Math.Min(100, old + sm);
                }
                gpu = d;
                for (int i = 0; i < 40 && running; i++) System.Threading.Thread.Sleep(100);
            }
        }

        // ------------------------------------------------------------------ processes
        static string ReadAll(string path)
        {
            try { using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s)) return r.ReadToEnd(); }
            catch { return null; }
        }

        ProcSample ReadStat(int pid)
        {
            var t = ReadAll("/proc/" + pid + "/stat");
            bool tty;
            var s = ParseStat(t, out tty);
            if (s != null) { if (tty) hasTty.Add(pid); else hasTty.Remove(pid); }
            return s;
        }

        /// <summary>Parses /proc/N/stat. The name is in brackets and may itself contain spaces and brackets.</summary>
        public static ProcSample ParseStat(string t, out bool tty)
        {
            tty = false;
            if (t == null) return null;
            int a = t.IndexOf('('), b = t.LastIndexOf(')');
            if (a < 1 || b < a) return null;
            var f = t.Substring(b + 1).Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 20 || f[0] == "Z") return null;
            tty = f[4] != "0";
            return new ProcSample
            {
                Pid = int.Parse(t.Substring(0, a).Trim()), Name = t.Substring(a + 1, b - a - 1), Ppid = int.Parse(f[1]),
                Cpu = (long.Parse(f[11]) + long.Parse(f[12])) * 100000, Start = long.Parse(f[19]) // clock ticks are 1/100 s
            };
        }

        public List<ProcSample> Snapshot(DateTime now, bool full)
        {
            var list = new List<ProcSample>();
            var alive = new HashSet<int>();
            string[] dirs;
            try { dirs = Directory.GetDirectories("/proc"); } catch { return list; }
            foreach (var d in dirs)
            {
                int pid;
                if (!int.TryParse(d.Substring(6), out pid)) continue;
                ProcSample s;
                if (full || !known.TryGetValue(pid, out s))
                {
                    s = ReadStat(pid);
                    if (s == null) continue;
                    ProcSample old;
                    if (known.TryGetValue(pid, out old) && old.Start != s.Start) evidence.Remove(pid);
                    known[pid] = s;
                }
                alive.Add(pid);
                list.Add(new ProcSample { Pid = s.Pid, Ppid = s.Ppid, Name = s.Name, Start = s.Start, Cpu = s.Cpu });
            }
            foreach (var k in known.Keys.Where(k => !alive.Contains(k)).ToList()) { known.Remove(k); evidence.Remove(k); hasTty.Remove(k); }
            return list;
        }

        static readonly Regex KernelName = new Regex("^\\[?(kworker|ksoftirqd|kthreadd|kswapd|migration/|rcu_|khugepaged|kdevtmpfs|cpuhp/|irq/)[-+/\\d:u_a-zA-Z]*\\]?$");
        static readonly HashSet<string> Interp = new HashSet<string> { "python", "python2", "python3", "perl", "ruby", "node", "java", "mono", "dotnet", "bash", "sh", "dash" };

        public ProcDetails Details(ProcSample p)
        {
            var d = new ProcDetails();
            string dir = "/proc/" + p.Pid;
            string raw = null;
            try
            {
                var buf = new byte[4096];
                int n = readlink(dir + "/exe", buf, buf.Length);
                if (n > 0) raw = Encoding.UTF8.GetString(buf, 0, n);
            }
            catch { }
            var cmd = (ReadAll(dir + "/cmdline") ?? "").TrimEnd('\0');
            var argv = cmd.Split('\0');
            if (cmd.Length > 0) d.CommandLine = string.Join(" ", argv);
            if (raw != null)
            {
                d.Deleted = raw.EndsWith(" (deleted)");
                d.Path = d.Deleted ? raw.Substring(0, raw.Length - 10) : raw;
                d.MemoryOnly = d.Path.StartsWith("/memfd:");
            }
            else if (argv[0].StartsWith("/")) d.Path = argv[0].Split(' ')[0];
            if (d.Path != null && (Interp.Contains(Path.GetFileName(d.Path)) || Path.GetFileName(d.Path).StartsWith("python3.")))
            {
                var script = argv.Skip(1).FirstOrDefault(x => x.Length > 0 && !x.StartsWith("-"));
                if (script != null && script.StartsWith("/") && script.IndexOf(' ') < 0) { d.Path = script; d.Deleted = false; }
            }
            d.FakeKernelThread = p.Pid != 2 && p.Ppid != 2 && (cmd.Length > 0 || raw != null) && KernelName.IsMatch(p.Name ?? "");
            var cg = ReadAll(dir + "/cgroup") ?? "";
            var sys = Regex.Match(cg, "/system\\.slice/(?:[^/\\n]+\\.slice/)?([^/\\n]+\\.service)");
            // Everything cron starts shares its unit, so cron jobs are told apart by file.
            if (sys.Success && !Regex.IsMatch(sys.Groups[1].Value, "^(cron|crond|ssh|sshd|docker|containerd)\\b") && !d.MemoryOnly && !d.FakeKernelThread) d.Services = sys.Groups[1].Value;
            evidence[p.Pid] = Evidence(cg);
            return d;
        }

        /// <summary>Desktops put each program that you open in its own "app-..." group.</summary>
        static Vis Evidence(string cg)
        {
            if (Regex.IsMatch(cg, "/vte-spawn-[^/\\n]+\\.scope")) return Vis.Terminal;
            if (cg.Contains("@autostart")) return Vis.None;
            return Regex.IsMatch(cg, "/app-[^/\\n]+\\.(scope|service)") || Regex.IsMatch(cg, "/snap\\.[^/\\n]+\\.scope") ? Vis.Launched : Vis.None;
        }

        public AppFacts Describe(ProcSample p, ProcDetails d)
        {
            try { return names.Facts(p.Pid, p.Name); } catch { return null; }
        }

        public Vis LaunchEvidence(ProcSample p, ProcDetails d)
        {
            if (hasTty.Contains(p.Pid)) return Vis.Terminal;
            Vis v;
            return evidence.TryGetValue(p.Pid, out v) ? v : Vis.None;
        }

        // ------------------------------------------------------------------ X11
        List<long> Prop(IntPtr w, string name)
        {
            var res = new List<long>();
            IntPtr actual, n, after, data; int fmt;
            var atom = XInternAtom(display, name, true);
            if (atom == IntPtr.Zero) return res;
            if (XGetWindowProperty(display, w, atom, IntPtr.Zero, new IntPtr(4096), false, IntPtr.Zero, out actual, out fmt, out n, out after, out data) != 0 || data == IntPtr.Zero) return res;
            if (fmt == 32) for (int i = 0; i < n.ToInt64(); i++) res.Add(Marshal.ReadIntPtr(data, i * IntPtr.Size).ToInt64());
            XFree(data);
            return res;
        }

        public HashSet<int> WindowPids()
        {
            var set = new HashSet<int>();
            if (display == IntPtr.Zero) return set;
            try
            {
                foreach (var w in Prop(XDefaultRootWindow(display), "_NET_CLIENT_LIST"))
                    foreach (var pid in Prop(new IntPtr(w), "_NET_WM_PID")) set.Add((int)pid);
            }
            catch { }
            return set;
        }

        public bool HasTrayIcon(string path) { return false; }
        public Dictionary<int, double> Gpu() { return gpu; }

        public double IdleSeconds(DateTime now)
        {
            if (xss == IntPtr.Zero) return -1;
            try
            {
                if (XScreenSaverQueryInfo(display, XDefaultRootWindow(display), xss) == 0) return -1;
                // struct { Window window; int state; int kind; unsigned long til_or_since; unsigned long idle; ... }
                return Marshal.ReadIntPtr(xss, IntPtr.Size + 8 + IntPtr.Size).ToInt64() / 1000.0;
            }
            catch { return -1; }
        }

        public long BusyTime()
        {
            var t = ReadAll("/proc/stat");
            if (t == null) return -1;
            var f = t.Substring(0, t.IndexOf('\n')).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            // cpu user nice system idle iowait irq softirq
            return f.Length < 8 ? -1 : (long.Parse(f[1]) + long.Parse(f[2]) + long.Parse(f[3])) * 100000;
        }

        long lastForks = -1;
        public List<ProcSample> DrainStarted() { return new List<ProcSample>(); }

        public int CountStarted()
        {
            var m = Regex.Match(ReadAll("/proc/stat") ?? "", "^processes (\\d+)", RegexOptions.Multiline);
            if (!m.Success) return -1;
            long v = long.Parse(m.Groups[1].Value), d = lastForks < 0 ? 0 : v - lastForks;
            lastForks = v;
            return (int)Math.Min(100000, d);
        }

        public bool? IsSigned(string path) { return null; } // Linux programs aren't signed one by one
        public string Fingerprint(string path) { return ComputeFiles.Fingerprint(path); }

        public List<string> FindAutostart(string path)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(path)) return res;
            string cron;
            if (Sh.Has("crontab") && Sh.Run("crontab", "-l", out cron, 3000) == 0)
                foreach (var l in cron.Split('\n')) if (!l.StartsWith("#") && l.Contains(path)) res.Add("Your crontab: " + l.Trim());
            var home = Environment.GetEnvironmentVariable("HOME") ?? "";
            foreach (var dir in new[] { "/etc/cron.d", "/etc/cron.hourly", "/etc/cron.daily", "/etc/systemd/system", "/etc/init.d", Path.Combine(home, ".config/autostart"), Path.Combine(home, ".config/systemd/user") })
                try { if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir)) if ((ReadAll(f) ?? "").Contains(path)) res.Add("Startup file: " + f); } catch { }
            foreach (var f in new[] { "/etc/crontab", "/etc/rc.local", "/etc/ld.so.preload", Path.Combine(home, ".bashrc"), Path.Combine(home, ".profile") })
                if ((ReadAll(f) ?? "").Contains(path)) res.Add("Startup file: " + f);
            return res;
        }

        public bool Kill(ProcSample p, out string error)
        {
            error = null;
            bool tty;
            var cur = ParseStat(ReadAll("/proc/" + p.Pid + "/stat"), out tty);
            if (cur == null || cur.Start != p.Start) return true; // already gone
            if (kill(p.Pid, 9) == 0) return true;
            error = Marshal.GetLastWin32Error() == 1 ? "it belongs to another user or the system" : "Linux refused";
            return false;
        }

        public void Dispose() { running = false; }
    }
}
