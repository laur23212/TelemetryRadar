using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace TelemetryRadar
{
    /// <summary>Reads processes, windows, GPU use and process starts on Windows 10/11. Works best as administrator.</summary>
    public class WindowsComputeSource : IComputeSource
    {
        // ------------------------------------------------------------------ native
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr buf, int len, out int ret);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern uint GetTickCount();
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint Size, Time; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO { public int cb; [MarshalAs(UnmanagedType.LPWStr)] public string path; public IntPtr hFile, knownSubject; }
        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public int cb; public IntPtr policy, sip; public int ui, revocation, choice; public IntPtr file; public int stateAction; public IntPtr state, url; public int provFlags, uiContext; public IntPtr signatureSettings;
        }

        public bool IsLinux { get { return false; } }
        public int Cores { get { return Environment.ProcessorCount; } }
        public bool CanSeeWindows { get { return true; } }
        public bool HasGpu { get { return gpuOk; } }

        volatile bool running = true, gpuOk;
        Dictionary<int, double> gpu = new Dictionary<int, double>();
        Dictionary<int, List<string[]>> services = new Dictionary<int, List<string[]>>();
        DateTime trayAt = DateTime.MinValue;
        List<string> tray = new List<string>();
        readonly Dictionary<string, bool?> signed = new Dictionary<string, bool?>(StringComparer.OrdinalIgnoreCase);
        readonly List<ProcSample> startedNow = new List<ProcSample>();
        ManagementEventWatcher watcher;

        public WindowsComputeSource()
        {
            RefreshServices();
            new Thread(SlowLoop) { IsBackground = true, Name = "compute-slow" }.Start();
            ThreadPool.QueueUserWorkItem(_ => StartWatcher());
        }

        /// <summary>Asks Windows to report every process start, so even programs that close within milliseconds are noticed. Needs administrator rights.</summary>
        void StartWatcher()
        {
            try
            {
                var w = new ManagementEventWatcher(new WqlEventQuery("SELECT ProcessID, ParentProcessID, ProcessName FROM Win32_ProcessStartTrace"));
                w.EventArrived += (s, e) =>
                {
                    try
                    {
                        using (var o = e.NewEvent)
                        {
                            var p = new ProcSample { Pid = Convert.ToInt32(o["ProcessID"]), Ppid = Convert.ToInt32(o["ParentProcessID"]), Name = o["ProcessName"] as string ?? "?" };
                            // Read the command right now, it may be gone in a moment.
                            var d = Read(p.Pid);
                            lock (startedNow) { startedNow.Add(p); early[p.Pid] = d; if (startedNow.Count > 2000) startedNow.RemoveRange(0, 1000); }
                        }
                    }
                    catch { }
                };
                w.Start();
                watcher = w;
                if (!running) w.Stop();
            }
            catch { }
        }
        readonly Dictionary<int, ProcDetails> early = new Dictionary<int, ProcDetails>();

        public List<ProcSample> DrainStarted()
        {
            lock (startedNow)
            {
                var l = startedNow.ToList();
                startedNow.Clear();
                // Details() is asked for these right after; keep them for one more round only.
                earlyOld.Clear();
                foreach (var kv in early) earlyOld[kv.Key] = kv.Value;
                early.Clear();
                return l;
            }
        }
        readonly Dictionary<int, ProcDetails> earlyOld = new Dictionary<int, ProcDetails>();

        public int CountStarted() { return -1; }

        void SlowLoop()
        {
            int n = 0;
            while (running)
            {
                try { ReadGpu(); } catch { gpuOk = false; }
                if (++n % 6 == 0) RefreshServices();
                for (int i = 0; i < 40 && running; i++) Thread.Sleep(100);
            }
        }

        void ReadGpu()
        {
            var perEngine = new Dictionary<string, double>();
            using (var s = new ManagementObjectSearcher("SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine WHERE UtilizationPercentage > 0"))
            using (var res = s.Get())
                foreach (ManagementObject o in res)
                    using (o)
                    {
                        // pid_1234_luid_0x..._phys_0_eng_3_engtype_Compute_0
                        var name = o["Name"] as string ?? "";
                        double v;
                        perEngine.TryGetValue(name, out v);
                        perEngine[name] = v + Convert.ToDouble(o["UtilizationPercentage"]);
                    }
            var d = new Dictionary<int, double>();
            foreach (var kv in perEngine)
            {
                var m = Regex.Match(kv.Key, "^pid_(\\d+)_");
                if (!m.Success) continue;
                int pid = int.Parse(m.Groups[1].Value);
                double old;
                // Like Task Manager: a program's GPU use is that of its busiest engine.
                d.TryGetValue(pid, out old);
                d[pid] = Math.Max(old, Math.Min(100, kv.Value));
            }
            gpu = d;
            gpuOk = true;
        }

        void RefreshServices()
        {
            var d = new Dictionary<int, List<string[]>>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, DisplayName, ProcessId FROM Win32_Service WHERE ProcessId > 0"))
                using (var res = s.Get())
                    foreach (ManagementObject o in res)
                        using (o)
                        {
                            int pid = Convert.ToInt32(o["ProcessId"]);
                            List<string[]> l;
                            if (!d.TryGetValue(pid, out l)) d[pid] = l = new List<string[]>();
                            l.Add(new[] { (string)o["Name"], (string)o["DisplayName"] });
                        }
                services = d;
            }
            catch { }
        }

        // ------------------------------------------------------------------ processes
        int bufSize = 1 << 20;

        public List<ProcSample> Snapshot(DateTime now, bool full)
        {
            var list = new List<ProcSample>(400);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                IntPtr buf = Marshal.AllocHGlobal(bufSize);
                try
                {
                    int need;
                    int rc = NtQuerySystemInformation(5, buf, bufSize, out need);
                    if (rc == unchecked((int)0xC0000004)) { bufSize = Math.Max(need, bufSize) + (1 << 17); continue; }
                    if (rc != 0) return list;
                    // SYSTEM_PROCESS_INFORMATION: fixed part up to the kernel time, then pointer-sized fields
                    bool x64 = IntPtr.Size == 8;
                    int oPid = x64 ? 80 : 68, oPpid = x64 ? 88 : 72, oName = x64 ? 64 : 60;
                    IntPtr p = buf;
                    while (true)
                    {
                        int next = Marshal.ReadInt32(p);
                        int pid = (int)Marshal.ReadIntPtr(p, oPid).ToInt64();
                        if (pid != 0)
                        {
                            int len = (ushort)Marshal.ReadInt16(p, 56);
                            IntPtr np = Marshal.ReadIntPtr(p, oName);
                            string name = np != IntPtr.Zero && len > 0 ? Marshal.PtrToStringUni(np, len / 2) : "System";
                            list.Add(new ProcSample
                            {
                                Pid = pid, Ppid = (int)Marshal.ReadIntPtr(p, oPpid).ToInt64(), Name = name,
                                Start = Marshal.ReadInt64(p, 32), Cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48)
                            });
                        }
                        if (next == 0) break;
                        p = IntPtr.Add(p, next);
                    }
                    return list;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return list;
        }

        static ProcDetails Read(int pid)
        {
            var d = new ProcDetails();
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return d;
            try
            {
                var sb = new StringBuilder(2048);
                int sz = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref sz)) d.Path = sb.ToString();
                int need;
                NtQueryInformationProcess(h, 60, IntPtr.Zero, 0, out need); // ProcessCommandLineInformation
                if (need > 0 && need < 200000)
                {
                    IntPtr b = Marshal.AllocHGlobal(need + 16);
                    try
                    {
                        if (NtQueryInformationProcess(h, 60, b, need + 16, out need) == 0)
                        {
                            int len = (ushort)Marshal.ReadInt16(b);
                            IntPtr s = Marshal.ReadIntPtr(b, IntPtr.Size);
                            if (len > 0 && s != IntPtr.Zero) d.CommandLine = Marshal.PtrToStringUni(s, len / 2).Trim();
                        }
                    }
                    finally { Marshal.FreeHGlobal(b); }
                }
            }
            catch { }
            finally { CloseHandle(h); }
            return d;
        }

        public ProcDetails Details(ProcSample p)
        {
            var d = Read(p.Pid);
            if (d.Path == null && d.CommandLine == null)
                lock (startedNow) { ProcDetails e; if (early.TryGetValue(p.Pid, out e) || earlyOld.TryGetValue(p.Pid, out e)) d = e; }
            List<string[]> l;
            if (services.TryGetValue(p.Pid, out l) && l.Count > 0)
            {
                d.Services = string.Join(",", l.Select(s => s[0].ToLowerInvariant()));
                d.ServiceDisplay = l[0][1] + (l.Count > 1 ? " (+" + (l.Count - 1) + " more)" : "");
            }
            else if (p.Name != null && p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
            {
                // A service that started after the last refresh: its name is in the command (svchost.exe -k group -s name).
                var m = Regex.Match(d.CommandLine ?? "", "\\s-s\\s+(\\S+)");
                if (m.Success) { d.Services = m.Groups[1].Value.ToLowerInvariant(); d.ServiceDisplay = m.Groups[1].Value; }
            }
            return d;
        }

        public AppFacts Describe(ProcSample p, ProcDetails d)
        {
            var f = new AppFacts();
            if (d.Path == null) { if (p.Pid == 4 || ComputeKB.IsEssential(p.Name)) f.Publisher = "Microsoft Corporation"; return f; }
            try
            {
                var v = FileVersionInfo.GetVersionInfo(d.Path);
                f.Name = Clean(v.FileDescription) ?? Clean(v.ProductName);
                f.Publisher = Clean(v.CompanyName);
                f.OriginalName = Clean(v.OriginalFilename);
            }
            catch { }
            return f;
        }
        static string Clean(string s) { return string.IsNullOrWhiteSpace(s) ? null : s.Trim('\0', ' '); }

        // ------------------------------------------------------------------ what's on screen
        public HashSet<int> WindowPids()
        {
            var set = new HashSet<int>();
            var virt = new RECT { L = GetSystemMetrics(76), T = GetSystemMetrics(77) };
            virt.R = virt.L + GetSystemMetrics(78); virt.B = virt.T + GetSystemMetrics(79);
            EnumWindows((h, l) =>
            {
                try
                {
                    if (!IsWindowVisible(h)) return true;
                    int pid;
                    GetWindowThreadProcessId(h, out pid);
                    var cn = new StringBuilder(128);
                    GetClassName(h, cn, 128);
                    string cls = cn.ToString();
                    // Console programs inside Windows Terminal own a tiny stand-in window that is only "visible" while their tab is.
                    if (cls == "PseudoConsoleWindow") { set.Add(pid); return true; }
                    if (GetWindowTextLength(h) == 0) return true;
                    int ex = GetWindowLong(h, -20);
                    if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return true; // tool window, not in the taskbar
                    int cloaked;
                    try { if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && (cloaked & 1) != 0) return true; } catch { }
                    if ((ex & 0x80000) != 0) { uint k, fl; byte alpha; if (GetLayeredWindowAttributes(h, out k, out alpha, out fl) && (fl & 2) != 0 && alpha < 25) return true; }
                    if (!IsIconic(h))
                    {
                        RECT r;
                        if (!GetWindowRect(h, out r)) return true;
                        if (r.R - r.L < 40 || r.B - r.T < 20) return true;
                        if (r.R <= virt.L || r.L >= virt.R || r.B <= virt.T || r.T >= virt.B) return true; // parked off screen
                    }
                    set.Add(pid);
                    // Store apps live inside a frame that belongs to another process.
                    if (cls == "ApplicationFrameWindow")
                        EnumChildWindows(h, (c, l2) => { int cp; GetWindowThreadProcessId(c, out cp); if (cp != 0) set.Add(cp); return true; }, IntPtr.Zero);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            return set;
        }

        public Vis LaunchEvidence(ProcSample p, ProcDetails d) { return Vis.None; }

        /// <summary>Windows 11 remembers which programs put an icon next to the clock.</summary>
        public bool HasTrayIcon(string path)
        {
            if (path == null) return false;
            if ((DateTime.Now - trayAt).TotalSeconds > 30)
            {
                trayAt = DateTime.Now;
                var l = new List<string>();
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                        if (k != null)
                            foreach (var n in k.GetSubKeyNames())
                                using (var s = k.OpenSubKey(n))
                                {
                                    var v = s == null ? null : s.GetValue("ExecutablePath") as string;
                                    if (string.IsNullOrEmpty(v)) continue;
                                    // "{6D809377-...}\App\app.exe" uses an id for the Program Files folder
                                    if (v.StartsWith("{")) { int i = v.IndexOf('\\'); if (i < 0) continue; v = v.Substring(i); }
                                    l.Add(v);
                                }
                }
                catch { }
                tray = l;
            }
            return tray.Any(t => t[0] == '\\' ? path.EndsWith(t, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(path, "^[a-z]:\\\\(Program Files|Windows)", RegexOptions.IgnoreCase) : path.Equals(t, StringComparison.OrdinalIgnoreCase));
        }

        public Dictionary<int, double> Gpu() { return gpu; }

        public double IdleSeconds(DateTime now)
        {
            var i = new LASTINPUTINFO { Size = 8 };
            return GetLastInputInfo(ref i) ? unchecked(GetTickCount() - i.Time) / 1000.0 : -1;
        }

        public long BusyTime()
        {
            long idle, k, u;
            return GetSystemTimes(out idle, out k, out u) ? k + u - idle : -1;
        }

        // ------------------------------------------------------------------ file checks
        public bool? IsSigned(string path)
        {
            if (path == null || !File.Exists(path)) return null;
            bool? r;
            if (signed.TryGetValue(path, out r)) return r;
            r = null;
            IntPtr pf = IntPtr.Zero, pd = IntPtr.Zero;
            try
            {
                var fi = new WINTRUST_FILE_INFO { cb = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), path = path };
                pf = Marshal.AllocHGlobal(fi.cb);
                Marshal.StructureToPtr(fi, pf, false);
                // no UI, no revocation lookups, file choice, close state afterwards, cache-only (never goes online)
                var wd = new WINTRUST_DATA { cb = Marshal.SizeOf(typeof(WINTRUST_DATA)), ui = 2, revocation = 0, choice = 1, file = pf, stateAction = 0, provFlags = 0x1000 | 0x10 };
                pd = Marshal.AllocHGlobal(wd.cb);
                Marshal.StructureToPtr(wd, pd, false);
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                int rc = WinVerifyTrust(new IntPtr(-1), ref action, pd);
                // 0 = valid. No signature, a broken one or an untrusted one all mean nobody vouches for the file.
                if (rc == 0) r = true;
                else if (rc == unchecked((int)0x800B0100) || rc == unchecked((int)0x80096010) || rc == unchecked((int)0x800B0109) || rc == unchecked((int)0x800B0101)) r = false;
            }
            catch { }
            finally
            {
                if (pf != IntPtr.Zero) { Marshal.DestroyStructure(pf, typeof(WINTRUST_FILE_INFO)); Marshal.FreeHGlobal(pf); }
                if (pd != IntPtr.Zero) Marshal.FreeHGlobal(pd);
            }
            signed[path] = r;
            return r;
        }

        public string Fingerprint(string path) { return ComputeFiles.Fingerprint(path); }

        // ------------------------------------------------------------------ how it starts
        public List<string> FindAutostart(string path)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(path)) return res;
            string file = Path.GetFileName(path);
            Func<string, bool> hit = s => s != null && (s.IndexOf(path, StringComparison.OrdinalIgnoreCase) >= 0 ||
                Environment.ExpandEnvironmentVariables(s).IndexOf(path, StringComparison.OrdinalIgnoreCase) >= 0);
            foreach (var hive in new[] { "HKCU", "HKLM" })
                foreach (var sub in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" })
                    try
                    {
                        using (var k = (hive == "HKCU" ? Registry.CurrentUser : Registry.LocalMachine).OpenSubKey(sub))
                            if (k != null) foreach (var n in k.GetValueNames()) if (hit(k.GetValue(n) as string)) res.Add("Startup entry: " + n + "  (" + hive + "\\" + sub + ")");
                    }
                    catch { }
            foreach (var sf in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
                try
                {
                    var dir = Environment.GetFolderPath(sf);
                    if (Directory.Exists(dir))
                        foreach (var f in Directory.GetFiles(dir))
                            if (Path.GetFileNameWithoutExtension(f).Equals(Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase)) res.Add("Startup folder: " + f);
                }
                catch { }
            try
            {
                var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                var root = Path.Combine(win, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32", "Tasks");
                foreach (var f in Walk(root, 8))
                    try { if (hit(File.ReadAllText(f))) res.Add("Scheduled task: " + f.Substring(root.Length)); } catch { }
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, PathName FROM Win32_Service"))
                using (var r = s.Get())
                    foreach (ManagementObject o in r) using (o) if (hit(o["PathName"] as string)) res.Add("Windows service: " + o["Name"]);
            }
            catch { }
            try
            {
                using (var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\subscription"), new ObjectQuery("SELECT Name, CommandLineTemplate, ExecutablePath FROM CommandLineEventConsumer")))
                using (var r = s.Get())
                    foreach (ManagementObject o in r) using (o) if (hit(o["CommandLineTemplate"] as string) || hit(o["ExecutablePath"] as string)) res.Add("Hidden WMI trigger: " + o["Name"]);
            }
            catch { }
            return res;
        }

        static IEnumerable<string> Walk(string dir, int depth)
        {
            string[] files = new string[0], dirs = new string[0];
            try { files = Directory.GetFiles(dir); if (depth > 0) dirs = Directory.GetDirectories(dir); } catch { }
            foreach (var f in files) yield return f;
            foreach (var d in dirs) foreach (var f in Walk(d, depth - 1)) yield return f;
        }

        public bool Kill(ProcSample p, out string error)
        {
            error = null;
            IntPtr h = OpenProcess(0x1001, false, p.Pid);
            if (h == IntPtr.Zero)
            {
                int e = Marshal.GetLastWin32Error();
                if (e == 87) return true; // already gone
                error = new Win32Exception(e).Message;
                return false;
            }
            try
            {
                long c, x, k, u;
                if (GetProcessTimes(h, out c, out x, out k, out u) && p.Start != 0 && c != p.Start) return true; // the number now belongs to another program
                if (TerminateProcess(h, 1)) return true;
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }
            finally { CloseHandle(h); }
        }

        public void Dispose()
        {
            running = false;
            try { if (watcher != null) { watcher.Stop(); watcher.Dispose(); } } catch { }
        }
    }

    public static class ComputeFiles
    {
        /// <summary>Changes when the file is replaced, so trusting a program doesn't trust whatever takes its place later.</summary>
        public static string Fingerprint(string path)
        {
            try { return path == null ? "none" : Sha256(path) ?? "none"; } catch { return "none"; }
        }

        public static string Sha256(string path)
        {
            try
            {
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var h = SHA256.Create())
                    return string.Concat(h.ComputeHash(s).Select(b => b.ToString("x2")));
            }
            catch { return null; }
        }
    }

    /// <summary>Remembers the programs the person marked as their own.</summary>
    public class TrustStore
    {
        readonly string file;
        public readonly Dictionary<string, string> Items = new Dictionary<string, string>();

        public TrustStore(bool demo)
        {
            if (demo) return;
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelemetryRadar", "trusted-programs.txt");
            try
            {
                if (File.Exists(file))
                    foreach (var l in File.ReadAllLines(file)) { int i = l.IndexOf('\t'); if (i > 0) Items[l.Substring(i + 1)] = l.Substring(0, i); }
            }
            catch { }
        }

        public void Save(string key, string fingerprint)
        {
            lock (Items)
            {
                if (fingerprint == null) Items.Remove(key); else Items[key] = fingerprint;
                if (file == null) return;
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllLines(file, Items.Select(k => k.Value + "\t" + k.Key)); } catch { }
            }
        }
    }
}
