using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace TelemetryRadar
{
    /// <summary>
    /// Linux connection collector. Reads sockets with `ss -tnpH` (iproute2). Without root, process details are only
    /// visible for your own processes; "full view" starts a small root helper loop through pkexec that streams
    /// `ss` output and the systemd-resolved DNS cache.
    /// </summary>
    public class LinuxCollector : ICollector
    {
        [DllImport("libc", SetLastError = true)]
        static extern int readlink(string path, byte[] buf, int size);

        class Proc { public string Path, ExeName, Name, Publisher, Unit, UnitDesc, IconPath; public bool System; public DateTime At; }
        class Desktop { public string Name, Icon; }

        readonly Dictionary<int, Proc> procs = new Dictionary<int, Proc>();
        readonly Dictionary<string, string> ipToHost = new Dictionary<string, string>();
        readonly HashSet<string> reversePending = new HashSet<string>();
        readonly Dictionary<string, string> iconPaths = new Dictionary<string, string>();
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();
        readonly Dictionary<string, string> unitDesc = new Dictionary<string, string>();
        Dictionary<string, Desktop> desktop;
        readonly bool hasSs = Sh.Has("ss");

        Process helper;
        readonly object helperLock = new object();
        List<string> helperSs;
        DateTime helperAt;
        public bool Elevated { get { return Environment.UserName == "root" || (helper != null && !helper.HasExited && (DateTime.Now - helperAt).TotalSeconds < 10); } }
        public bool HelperStarting;

        // ------------------------------------------------------------------ elevated helper
        public bool StartElevated(out string error)
        {
            error = null;
            if (Environment.UserName == "root") return true;
            if (!Sh.Has("pkexec")) { error = "pkexec isn't installed, so Telemetry Radar can't ask for administrator rights."; return false; }
            const string loop =
                "trap 'exit 0' PIPE\n" +
                "i=0\n" +
                "while :; do\n" +
                "  echo '@@SS'; ss -tnpH 2>/dev/null\n" +
                "  if [ $((i % 4)) -eq 0 ] && command -v resolvectl >/dev/null 2>&1; then echo '@@DNS'; resolvectl show-cache 2>/dev/null; fi\n" +
                "  echo '@@END' || exit 0\n" +
                "  i=$((i+1)); sleep 0.5\n" +
                "done\n";
            try
            {
                var psi = new ProcessStartInfo("pkexec", "/bin/sh -s")
                {
                    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
                };
                var p = Process.Start(psi);
                p.StandardInput.Write(loop);
                p.StandardInput.Close();
                helper = p;
                HelperStarting = true;
                var t = new Thread(() => ReadHelper(p)) { IsBackground = true, Name = "root-helper" };
                t.Start();
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        void ReadHelper(Process p)
        {
            var ss = new List<string>();
            var dns = new List<string>();
            List<string> cur = null;
            try
            {
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    if (line == "@@SS") { ss = new List<string>(); dns = null; cur = ss; continue; }
                    if (line == "@@DNS") { dns = new List<string>(); cur = dns; continue; }
                    if (line == "@@END")
                    {
                        lock (helperLock) { helperSs = ss; helperAt = DateTime.Now; }
                        HelperStarting = false;
                        if (dns != null) ParseResolvedCache(dns);
                        cur = null;
                        continue;
                    }
                    if (cur != null) cur.Add(line);
                }
            }
            catch { }
            HelperStarting = false;
        }

        /// <summary>Parses `resolvectl show-cache` lines such as "host.example.com IN A 1.2.3.4", following CNAME chains back to the name the app asked for.</summary>
        public void ParseResolvedCache(List<string> lines)
        {
            var cname = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // target -> alias
            var addr = new List<KeyValuePair<string, string>>();
            var re = new Regex("^\\s*(\\S+?)\\.?\\s+IN\\s+(A|AAAA|CNAME)\\s+(\\S+?)\\.?\\s*$");
            foreach (var l in lines)
            {
                var m = re.Match(l);
                if (!m.Success) continue;
                if (m.Groups[2].Value == "CNAME") cname[m.Groups[3].Value] = m.Groups[1].Value;
                else addr.Add(new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[3].Value));
            }
            lock (ipToHost)
            {
                foreach (var a in addr)
                {
                    string name = a.Key, alias;
                    for (int i = 0; i < 8 && cname.TryGetValue(name, out alias); i++) name = alias;
                    IPAddress ip;
                    if (IPAddress.TryParse(a.Value, out ip)) ipToHost[ip.ToString()] = name.ToLowerInvariant();
                }
            }
        }

        // ------------------------------------------------------------------ polling
        public List<ConnInfo> Poll()
        {
            List<string> lines = null;
            if (helper != null && Elevated)
                lock (helperLock) lines = helperSs;
            if (lines == null)
            {
                if (hasSs)
                {
                    string o;
                    Sh.Run("ss", "-tnpH", out o, 4000);
                    lines = o.Split('\n').ToList();
                }
                else lines = ProcNetTcp();
            }

            var list = new List<ConnInfo>();
            foreach (var line in lines)
            {
                var c = ParseSsLine(line);
                if (c == null) continue;
                Enrich(c);
                list.Add(c);
            }
            return list;
        }

        static readonly Regex UsersRe = new Regex("\\(\"((?:[^\"\\\\]|\\\\.)*)\",pid=(\\d+)");

        /// <summary>Parses one line of `ss -tnpH`: STATE RECV-Q SEND-Q LOCAL PEER [users:(("name",pid=N,fd=M),...)]</summary>
        public static ConnInfo ParseSsLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            int ui = line.IndexOf("users:(", StringComparison.Ordinal);
            var head = (ui >= 0 ? line.Substring(0, ui) : line).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (head.Length < 5) return null;
            var state = head[0];
            if (state != "ESTAB" && state != "SYN-SENT") return null;
            string peer = head[4];
            int colon = peer.LastIndexOf(':');
            if (colon <= 0) return null;
            string host = peer.Substring(0, colon).Trim('[', ']');
            int pct = host.IndexOf('%');
            if (pct >= 0) host = host.Substring(0, pct);
            int port;
            int.TryParse(peer.Substring(colon + 1), out port);
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip)) return null;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (!WindowsCollector.IsPublic(ip)) return null;
            var c = new ConnInfo { Ip = ip.ToString(), Port = port, Pid = -1 };
            if (ui >= 0)
            {
                var m = UsersRe.Match(line, ui);
                if (m.Success)
                {
                    c.Name = m.Groups[1].Value.Replace("\\\"", "\"");
                    c.Pid = int.Parse(m.Groups[2].Value);
                }
            }
            return c;
        }

        /// <summary>Fallback when iproute2 isn't installed: read /proc/net/tcp{,6} (no process info).</summary>
        static List<string> ProcNetTcp()
        {
            var res = new List<string>();
            foreach (var f in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
            {
                var t = Sh.ReadFile(f);
                if (t == null) continue;
                foreach (var l in t.Split('\n').Skip(1))
                {
                    var p = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length < 4) continue;
                    string st = p[3] == "01" ? "ESTAB" : p[3] == "02" ? "SYN-SENT" : null;
                    if (st == null) continue;
                    var rem = p[2].Split(':');
                    var hex = rem[0];
                    var bytes = new byte[hex.Length / 2];
                    for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                    // /proc stores addresses as host-order 32-bit words
                    for (int w = 0; w < bytes.Length; w += 4) Array.Reverse(bytes, w, 4);
                    var ip = new IPAddress(bytes);
                    res.Add(st + " 0 0 0.0.0.0:0 " + (bytes.Length == 16 ? "[" + ip + "]" : ip.ToString()) + ":" + Convert.ToInt32(rem[1], 16));
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ process details
        void Enrich(ConnInfo c)
        {
            lock (ipToHost)
            {
                string h;
                if (ipToHost.TryGetValue(c.Ip, out h)) c.Host = h;
                else StartReverse(c.Ip);
            }
            if (c.Pid <= 0)
            {
                c.Name = "Hidden system processes";
                c.ExeName = "system-hidden";
                c.Publisher = "Not visible without full view";
                c.IsSystem = true;
                return;
            }
            var p = GetProc(c.Pid, c.Name);
            c.ExePath = p.Path;
            c.ExeName = p.ExeName;
            c.Name = p.Name;
            c.Publisher = p.Publisher;
            c.IsSystem = p.System;
            if (p.Unit != null) { c.Services = p.Unit; c.ServiceDisplay = p.UnitDesc; }
            if (p.IconPath != null && p.Path != null) lock (iconPaths) iconPaths[p.Path] = p.IconPath;
        }

        /// <summary>Friendly name and origin of a process, for the hidden compute radar.</summary>
        public AppFacts Facts(int pid, string comm)
        {
            var p = GetProc(pid, comm);
            if (p.IconPath != null && p.Path != null) lock (iconPaths) iconPaths[p.Path] = p.IconPath;
            return new AppFacts { Name = p.Name, Publisher = p.Publisher };
        }

        void StartReverse(string ip)
        {
            if (reversePending.Contains(ip)) return;
            reversePending.Add(ip);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string name = null;
                try { var e = Dns.GetHostEntry(ip); if (e != null && !string.IsNullOrEmpty(e.HostName) && e.HostName != ip) name = e.HostName.ToLowerInvariant(); }
                catch { }
                lock (ipToHost) if (!ipToHost.ContainsKey(ip) || ipToHost[ip] == null) ipToHost[ip] = name;
            });
        }

        static string ReadLink(string path)
        {
            try
            {
                var buf = new byte[4096];
                int n = readlink(path, buf, buf.Length);
                if (n <= 0) return null;
                var s = Encoding.UTF8.GetString(buf, 0, n);
                return s.EndsWith(" (deleted)") ? s.Substring(0, s.Length - 10) : s;
            }
            catch { return null; }
        }

        static readonly HashSet<string> Interpreters = new HashSet<string> { "python", "python3", "python2", "perl", "ruby", "node", "java", "sh", "bash", "dash", "mono", "dotnet" };

        Proc GetProc(int pid, string comm)
        {
            Proc p;
            if (procs.TryGetValue(pid, out p) && (DateTime.Now - p.At).TotalSeconds < 60) return p;
            p = new Proc { At = DateTime.Now };
            string dir = "/proc/" + pid;
            p.Path = ReadLink(dir + "/exe");
            string[] argv = ((Sh.ReadFile(dir + "/cmdline") ?? "").TrimEnd('\0')).Split('\0');
            if (p.Path == null && argv.Length > 0 && argv[0].Length > 0) p.Path = argv[0].Split(' ')[0];
            p.ExeName = p.Path != null ? Path.GetFileName(p.Path) : (comm ?? "pid " + pid);
            if (Interpreters.Contains(p.ExeName) || p.ExeName.StartsWith("python3."))
            {
                var script = argv.Skip(1).FirstOrDefault(a => a.Length > 0 && !a.StartsWith("-"));
                if (script != null) { p.Path = script; p.ExeName = Path.GetFileName(script); }
            }

            // uid + cgroup tell us whether this is a system service or a desktop app
            var status = Sh.ReadFile(dir + "/status") ?? "";
            var um = Regex.Match(status, "^Uid:\\s*(\\d+)", RegexOptions.Multiline);
            int uid = um.Success ? int.Parse(um.Groups[1].Value) : -1;
            var cg = Sh.ReadFile(dir + "/cgroup") ?? "";
            var sys = Regex.Match(cg, "/system\\.slice/(?:[^/\\n]+\\.slice/)?([^/\\n]+\\.service)");
            string appId = null;
            var am = Regex.Match(cg, "/(app-[^/\\n]+?)\\.(scope|service)");
            if (am.Success) appId = AppIdFromUnit(am.Groups[1].Value);
            var flat = Regex.Match(cg, "app-flatpak-([^/\\n]+?)-\\d+\\.scope");
            string flatpakId = flat.Success ? flat.Groups[1].Value.Replace("\\x2d", "-") : null;
            var snap = p.Path != null ? Regex.Match(p.Path, "^/snap/([^/]+)/") : Match.Empty;
            var snapCg = Regex.Match(cg, "snap\\.([^.\\n/]+)\\.");

            if (sys.Success)
            {
                p.Unit = sys.Groups[1].Value;
                p.UnitDesc = UnitDescription(p.Unit);
                p.System = true;
            }
            else if (uid >= 0 && uid < 1000) p.System = true;

            // friendly name + icon from .desktop files
            Desktop d = null;
            if (flatpakId != null) d = FindDesktop(flatpakId);
            if (d == null && snap.Success) d = FindDesktop(snap.Groups[1].Value) ?? FindDesktop(snap.Groups[1].Value + "_" + snap.Groups[1].Value);
            if (d == null && snapCg.Success) d = FindDesktop(snapCg.Groups[1].Value);
            if (d == null) d = FindDesktop(p.ExeName);
            if (d == null && appId != null && p.Path != null && !Regex.IsMatch(p.Path, "^/(usr/)?s?bin/")) d = FindDesktop(appId);
            if (d == null && comm != null) d = FindDesktop(comm);
            p.Name = d != null ? d.Name : (comm ?? p.ExeName);
            if (d != null) p.IconPath = ResolveIcon(d.Icon);

            if (flatpakId != null) p.Publisher = "Flatpak: " + flatpakId;
            else if (snap.Success || snapCg.Success) p.Publisher = "Snap: " + (snap.Success ? snap.Groups[1].Value : snapCg.Groups[1].Value);
            else if (p.Unit != null) p.Publisher = "System service: " + p.Unit;
            else if (p.Path != null && p.Path.StartsWith("/")) p.Publisher = Path.GetDirectoryName(p.Path);
            procs[pid] = p;
            return p;
        }

        static string AppIdFromUnit(string unit)
        {
            // app[-<launcher>]-<ApplicationID>[-<RANDOM>] with '-' inside the ID escaped as \x2d
            var s = unit.Substring(4);
            s = Regex.Replace(s, "(-|@)[0-9a-f]+$", "");
            var parts = s.Split('-');
            var id = parts.Length > 1 ? string.Join("-", parts.Skip(1)) : parts[0];
            return id.Replace("\\x2d", "-");
        }

        string UnitDescription(string unit)
        {
            string d;
            if (unitDesc.TryGetValue(unit, out d)) return d;
            d = Sh.Out("systemctl", "show -p Description --value " + unit, 3000);
            if (string.IsNullOrEmpty(d)) d = unit;
            unitDesc[unit] = d;
            return d;
        }

        // ------------------------------------------------------------------ .desktop index
        Desktop FindDesktop(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (desktop == null) BuildDesktopIndex();
            Desktop d;
            return desktop.TryGetValue(key.ToLowerInvariant(), out d) ? d : null;
        }

        void BuildDesktopIndex()
        {
            desktop = new Dictionary<string, Desktop>();
            var home = Environment.GetEnvironmentVariable("HOME") ?? "";
            var dirs = new List<string> { Path.Combine(home, ".local/share/applications"), "/usr/share/applications", "/usr/local/share/applications",
                "/var/lib/snapd/desktop/applications", "/var/lib/flatpak/exports/share/applications", Path.Combine(home, ".local/share/flatpak/exports/share/applications") };
            foreach (var x in (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") ?? "").Split(':'))
                if (x.Length > 0) dirs.Add(Path.Combine(x, "applications"));
            foreach (var dir in dirs.Distinct())
            {
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.desktop"); } catch { continue; }
                foreach (var f in files)
                {
                    try
                    {
                        string name = null, icon = null, exec = null, wm = null;
                        bool inMain = false;
                        foreach (var raw in File.ReadLines(f))
                        {
                            var l = raw.Trim();
                            if (l.StartsWith("[")) { if (inMain) break; inMain = l == "[Desktop Entry]"; continue; }
                            if (!inMain) continue;
                            if (name == null && l.StartsWith("Name=")) name = l.Substring(5);
                            else if (icon == null && l.StartsWith("Icon=")) icon = l.Substring(5);
                            else if (exec == null && l.StartsWith("Exec=")) exec = l.Substring(5);
                            else if (wm == null && l.StartsWith("StartupWMClass=")) wm = l.Substring(15);
                        }
                        if (name == null) continue;
                        var d = new Desktop { Name = name, Icon = icon };
                        var id = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                        Add(id, d);
                        if (wm != null) Add(wm.ToLowerInvariant(), d);
                        var bin = ExecBinary(exec);
                        if (bin != null) Add(bin.ToLowerInvariant(), d);
                    }
                    catch { }
                }
            }
        }

        void Add(string k, Desktop d) { if (!desktop.ContainsKey(k)) desktop[k] = d; }

        static string ExecBinary(string exec)
        {
            if (string.IsNullOrEmpty(exec)) return null;
            var toks = Regex.Matches(exec, "\"[^\"]*\"|\\S+").Cast<Match>().Select(m => m.Value.Trim('"')).ToList();
            int i = 0;
            if (i < toks.Count && toks[i] == "env") { i++; while (i < toks.Count && toks[i].Contains("=")) i++; }
            if (i >= toks.Count) return null;
            var b = Path.GetFileName(toks[i]);
            if (b == "flatpak") return toks.Skip(i + 1).LastOrDefault(t => !t.StartsWith("-") && !t.StartsWith("@@") && !t.StartsWith("%") && t.Contains("."));
            return b;
        }

        static string ResolveIcon(string icon)
        {
            if (string.IsNullOrEmpty(icon)) return null;
            if (icon.StartsWith("/")) return icon.EndsWith(".png") && File.Exists(icon) ? icon : null;
            var home = Environment.GetEnvironmentVariable("HOME") ?? "";
            var bases = new[] { Path.Combine(home, ".local/share/icons/hicolor"), "/usr/share/icons/hicolor", "/var/lib/flatpak/exports/share/icons/hicolor",
                Path.Combine(home, ".local/share/flatpak/exports/share/icons/hicolor") };
            foreach (var size in new[] { "48x48", "64x64", "128x128", "96x96", "256x256", "32x32", "512x512" })
                foreach (var b in bases)
                {
                    var p = Path.Combine(b, size, "apps", icon + ".png");
                    if (File.Exists(p)) return p;
                }
            var px = "/usr/share/pixmaps/" + icon + ".png";
            return File.Exists(px) ? px : null;
        }

        public Bitmap IconFor(string exePath)
        {
            if (exePath == null) return null;
            string ip;
            lock (iconPaths) if (!iconPaths.TryGetValue(exePath, out ip)) return null;
            Bitmap b;
            if (icons.TryGetValue(ip, out b)) return b;
            try
            {
                using (var src = new Bitmap(ip))
                {
                    b = new Bitmap(64, 64);
                    using (var g = Graphics.FromImage(b))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, 64, 64);
                    }
                }
            }
            catch { b = null; }
            icons[ip] = b;
            return b;
        }
    }
}
