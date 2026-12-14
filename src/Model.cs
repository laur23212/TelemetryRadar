using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace TelemetryRadar
{
    public class Endpoint
    {
        public string Key, Host, Ip;
        public int Port;
        public DomainInfo Info;
        public DateTime First, Last;
        public int Hits;
        public bool Active;
        public AppEntry App;
        public string Display { get { return Host ?? Ip; } }
    }

    public class AppEntry
    {
        public string Key, Name, ExePath, ExeName, Publisher, Services, ServiceDisplay;
        public Bitmap Icon;
        public bool IconLoaded;
        public readonly Dictionary<string, Endpoint> Eps = new Dictionary<string, Endpoint>();
        public bool Active;
        public int ActiveConns;
        public DateTime First, Last;
        public AppAdvice Advice;
        public bool Blocked;
        public bool IsSystemProcess { get { return ExeName == "system" || (ExeName == "svchost.exe" && string.IsNullOrEmpty(Services)); } }
        public bool SystemFlag;
        public bool IsWindowsComponent
        {
            get
            {
                if (SystemFlag) return true;
                if (Environment.OSVersion.Platform != PlatformID.Win32NT) return false;
                if (ExePath == null) return ExeName == "system";
                var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                return !string.IsNullOrEmpty(win) && ExePath.StartsWith(win, StringComparison.OrdinalIgnoreCase);
            }
        }

        public IEnumerable<Endpoint> Flagged { get { return Eps.Values.Where(e => e.Info.Flagged); } }
        public int FlaggedCount { get { return Eps.Values.Count(e => e.Info.Flagged); } }

        public Cat Worst
        {
            get
            {
                Cat w = Cat.Cdn;
                int best = -1;
                foreach (var e in Eps.Values)
                {
                    int s = Cats.Severity(e.Info.Cat);
                    if (s > best) { best = s; w = e.Info.Cat; }
                }
                return w;
            }
        }
    }

    /// <summary>Destinations grouped by company and category, for the "Destinations" radar mode.</summary>
    public class DestGroup
    {
        public string Key, Owner;
        public Cat Cat;
        public List<Endpoint> Eps = new List<Endpoint>();
        public bool Active { get { return Eps.Any(e => e.Active); } }
        public IEnumerable<AppEntry> Apps { get { return Eps.Select(e => e.App).Distinct(); } }
    }

    public class OsInfo
    {
        public string Product = "Windows", Version = "", Build = "", Edition = "";
        public bool IsAdmin;
        public string Family = "Windows";
        public string Custom;
        public bool IsLinux { get { return Family == "Linux"; } }
        public string Display { get { return Custom ?? (Product + " " + Version).Trim() + (Build.Length > 0 ? "  ·  build " + Build : ""); } }

        public static OsInfo ReadLinux()
        {
            var o = new OsInfo { Family = "Linux" };
            var rel = LinuxDefs.OsRelease();
            string name = rel.ContainsKey("PRETTY_NAME") ? rel["PRETTY_NAME"] : "Linux";
            string de = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':').LastOrDefault() ?? "";
            string kernel = (Sh.ReadFile("/proc/sys/kernel/osrelease") ?? "").Trim();
            o.Product = name;
            o.Custom = name + (de.Length > 0 ? "  ·  " + de : "") + (kernel.Length > 0 ? "  ·  kernel " + kernel : "");
            o.IsAdmin = Environment.UserName == "root";
            return o;
        }

        public static OsInfo Read()
        {
            var o = new OsInfo();
            try
            {
                const string K = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
                o.Product = Reg.Str("HKLM", K, "ProductName") ?? "Windows";
                o.Version = Reg.Str("HKLM", K, "DisplayVersion") ?? Reg.Str("HKLM", K, "ReleaseId") ?? "";
                o.Edition = Reg.Str("HKLM", K, "EditionID") ?? "";
                var build = Reg.Str("HKLM", K, "CurrentBuild") ?? "";
                var ubr = Reg.Int("HKLM", K, "UBR");
                o.Build = build + (ubr != null ? "." + ubr : "");
                int b;
                if (int.TryParse(build, out b) && b >= 22000) o.Product = o.Product.Replace("Windows 10", "Windows 11");
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                o.IsAdmin = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { }
            return o;
        }
    }

    public class Model
    {
        public readonly Dictionary<string, AppEntry> Apps = new Dictionary<string, AppEntry>();
        public DateTime LastUpdate = DateTime.MinValue;
        public int LiveConnections;
        public event Action Changed;

        public static string AppKey(ConnInfo c)
        {
            if (!string.IsNullOrEmpty(c.Services)) return "svc:" + c.Services;
            if (!string.IsNullOrEmpty(c.ExePath)) return c.ExePath.ToLowerInvariant();
            return c.ExeName ?? ("pid:" + c.Pid);
        }

        public void Merge(List<ConnInfo> conns, ICollector col)
        {
            var now = DateTime.Now;
            foreach (var a in Apps.Values)
            {
                a.Active = false;
                a.ActiveConns = 0;
                foreach (var e in a.Eps.Values) e.Active = false;
            }
            foreach (var c in conns)
            {
                string key = AppKey(c);
                AppEntry a;
                if (!Apps.TryGetValue(key, out a))
                {
                    a = new AppEntry
                    {
                        Key = key, ExePath = c.ExePath, ExeName = c.ExeName, Publisher = c.Publisher, Services = c.Services, ServiceDisplay = c.ServiceDisplay,
                        Name = !string.IsNullOrEmpty(c.ServiceDisplay) ? c.ServiceDisplay : c.Name, First = now, SystemFlag = c.IsSystem,
                    };
                    a.Advice = KB.AdviceFor(a.ExeName, a.Services);
                    Apps[key] = a;
                }
                if (!a.IconLoaded && a.ExePath != null && col != null)
                {
                    a.IconLoaded = true;
                    a.Icon = col.IconFor(a.ExePath);
                }
                a.Active = true;
                a.ActiveConns++;
                a.Last = now;
                string ekey = c.Host ?? c.Ip;
                Endpoint e;
                if (!a.Eps.TryGetValue(ekey, out e))
                {
                    e = new Endpoint { Key = ekey, Host = c.Host, Ip = c.Ip, Port = c.Port, First = now, App = a, Info = KB.Lookup(c.Host, c.Ip) };
                    a.Eps[ekey] = e;
                }
                if (!e.Active) e.Hits++;
                e.Active = true;
                e.Last = now;
                e.Ip = c.Ip;
            }
            LiveConnections = conns.Count;
            LastUpdate = now;
            if (Changed != null) Changed();
        }

        public IEnumerable<Endpoint> AllEndpoints { get { return Apps.Values.SelectMany(a => a.Eps.Values); } }

        public List<DestGroup> Destinations()
        {
            var d = new Dictionary<string, DestGroup>();
            foreach (var e in AllEndpoints)
            {
                string owner = e.Info.Owner;
                if (e.Info.Cat == Cat.Unknown && e.Host == null) owner = "Unresolved";
                string k = owner + "|" + e.Info.Cat;
                DestGroup g;
                if (!d.TryGetValue(k, out g)) d[k] = g = new DestGroup { Key = k, Owner = owner, Cat = e.Info.Cat };
                g.Eps.Add(e);
            }
            return d.Values.ToList();
        }

        public void ExportCsv(string path)
        {
            using (var w = new StreamWriter(path, false, new System.Text.UTF8Encoding(true)))
            {
                w.WriteLine("App,Executable,Publisher,Destination,IP,Port,Owner,Service,Category,What is shared,First seen,Last seen,Times seen");
                foreach (var e in AllEndpoints.OrderByDescending(x => x.Last))
                {
                    var f = new[] { e.App.Name, e.App.ExePath ?? e.App.ExeName, e.App.Publisher, e.Host, e.Ip, e.Port.ToString(), e.Info.Owner, e.Info.Service,
                        Cats.Label(e.Info.Cat), e.Info.Shares, e.First.ToString("yyyy-MM-dd HH:mm:ss"), e.Last.ToString("yyyy-MM-dd HH:mm:ss"), e.Hits.ToString() };
                    w.WriteLine(string.Join(",", f.Select(Csv)));
                }
            }
        }

        static string Csv(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }

    // ===================================================================== privacy actions backend
    public class ActionResult
    {
        public bool Ok;
        public string Message;
        public ActionResult(bool ok, string msg) { Ok = ok; Message = msg; }
    }

    public interface IBackend
    {
        OsInfo Os { get; }
        List<SettingDef> Defs { get; }
        Dictionary<string, Status> CheckAll();
        bool HasBackup(string id);
        ActionResult Apply(SettingDef d);
        ActionResult Undo(SettingDef d);
        HashSet<string> BlockedApps();
        ActionResult Block(AppEntry a);
        ActionResult Unblock(AppEntry a);
        void Open(string uri);
        void OpenFileLocation(string path);
        bool IsDemo { get; }
        bool CanBlock { get; }
    }

    public class WindowsBackend : IBackend
    {
        readonly BackupStore store = new BackupStore();
        public OsInfo Os { get; private set; }
        public List<SettingDef> Defs { get; private set; }
        public bool IsDemo { get { return false; } }
        public bool CanBlock { get { return true; } }
        const string FwGroup = "Telemetry Radar";

        public WindowsBackend() { Os = OsInfo.Read(); Defs = TelemetryRadar.Defs.All(); }

        public Dictionary<string, Status> CheckAll()
        {
            var r = new Dictionary<string, Status>();
            foreach (var d in Defs)
            {
                try { r[d.Id] = d.Check(); }
                catch (Exception ex) { r[d.Id] = new Status(State.Unknown, "Couldn't check: " + ex.Message); }
            }
            return r;
        }

        public bool HasBackup(string id) { return store.Has(id); }

        public ActionResult Apply(SettingDef d)
        {
            if (d.Ops == null) return new ActionResult(false, "This one has to be changed by hand.");
            var ops = d.Ops();
            var states = new List<OpState>();
            foreach (var op in ops)
            {
                try { states.Add(op.Capture()); } catch { }
            }
            store.Put(d.Id, states);
            var errors = new List<string>();
            foreach (var op in ops)
            {
                try { op.Apply(); }
                catch (Exception ex) { errors.Add(op.Describe() + ": " + ex.Message); }
            }
            if (errors.Count == 0) return new ActionResult(true, "Turned off: " + d.Title);
            if (errors.Count == ops.Count) return new ActionResult(false, "Couldn't change " + d.Title + ". " + errors[0]);
            return new ActionResult(true, d.Title + ": " + (ops.Count - errors.Count) + " of " + ops.Count + " changes applied. Windows protected the rest.");
        }

        public ActionResult Undo(SettingDef d)
        {
            var states = store.Get(d.Id);
            if (states == null) return new ActionResult(false, "There's no backup for this setting.");
            var errors = new List<string>();
            for (int i = states.Count - 1; i >= 0; i--)
            {
                try { Op.Restore(states[i]); }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            store.Remove(d.Id);
            return errors.Count == 0 ? new ActionResult(true, "Restored: " + d.Title)
                                     : new ActionResult(false, "Restored " + d.Title + " with " + errors.Count + " error(s): " + errors[0]);
        }

        public HashSet<string> BlockedApps()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                dynamic pol = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                foreach (dynamic r in pol.Rules)
                {
                    string g = r.Grouping;
                    if (g != FwGroup) continue;
                    string desc = r.Description;
                    if (desc != null && desc.StartsWith("key:")) set.Add(desc.Substring(4));
                }
            }
            catch { }
            return set;
        }

        static string RuleName(AppEntry a) { return "Telemetry Radar - block " + a.Name + " [" + (a.ExeName ?? "") + (a.Services != null ? ":" + a.Services : "") + "]"; }

        public ActionResult Block(AppEntry a)
        {
            if (a.ExePath == null) return new ActionResult(false, "Telemetry Radar couldn't find this app's file location, so it can't block it.");
            try
            {
                dynamic pol = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
                rule.Name = RuleName(a);
                rule.Description = "key:" + a.Key;
                rule.Grouping = FwGroup;
                rule.ApplicationName = a.ExePath;
                if (!string.IsNullOrEmpty(a.Services) && !a.Services.Contains(",")) rule.serviceName = a.Services;
                rule.Direction = 2;   // outbound
                rule.Action = 0;      // block
                rule.Protocol = 256;  // any
                rule.Profiles = 0x7FFFFFFF;
                rule.Enabled = true;
                pol.Rules.Add(rule);
                return new ActionResult(true, "Blocked internet access for " + a.Name);
            }
            catch (Exception ex) { return new ActionResult(false, "Couldn't create a firewall rule: " + ex.Message); }
        }

        public ActionResult Unblock(AppEntry a)
        {
            try
            {
                dynamic pol = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                var names = new List<string>();
                foreach (dynamic r in pol.Rules)
                {
                    string g = r.Grouping;
                    string desc = r.Description;
                    if (g == FwGroup && desc == "key:" + a.Key) names.Add((string)r.Name);
                }
                foreach (var n in names.Distinct()) pol.Rules.Remove(n);
                return new ActionResult(true, "Removed the block for " + a.Name);
            }
            catch (Exception ex) { return new ActionResult(false, "Couldn't remove the firewall rule: " + ex.Message); }
        }

        public void Open(string uri)
        {
            try
            {
                if (uri.StartsWith("app:"))
                {
                    var parts = uri.Substring(4).Split('|');
                    System.Diagnostics.Process.Start(parts[0], parts.Length > 1 ? parts[1] : "");
                }
                else System.Diagnostics.Process.Start(uri);
            }
            catch { }
        }

        public void OpenFileLocation(string path)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }
    }

    public class DemoBackend : IBackend
    {
        readonly Dictionary<string, Status> states = new Dictionary<string, Status>();
        readonly Dictionary<string, Status> backups = new Dictionary<string, Status>();
        readonly HashSet<string> blocked = new HashSet<string>();
        public OsInfo Os { get; private set; }
        public List<SettingDef> Defs { get; private set; }
        public bool IsDemo { get { return true; } }
        public bool CanBlock { get { return !linux; } }
        readonly bool linux;

        public DemoBackend(bool linux)
        {
            this.linux = linux;
            Os = linux ? new OsInfo { Family = "Linux", Custom = "Ubuntu 24.04.3 LTS  ·  GNOME  ·  kernel 6.14.0", IsAdmin = true }
                       : new OsInfo { Product = "Windows 11 Pro", Version = "24H2", Build = "26100.4652", Edition = "Professional", IsAdmin = true };
            Defs = linux ? LinuxDefs.All() : TelemetryRadar.Defs.All();
            foreach (var d in Defs) states[d.Id] = new Status(State.Sharing, "Demo: on (default)");
            states["dmwappush"] = new Status(State.Limited, "Starts on demand");
            states["feedback"] = new Status(State.Limited, "Windows decides how often to ask");
            states["delivery-opt"] = new Status(State.Limited, "Shares updates with PCs on your local network");
            states["clipboard"] = new Status(State.Off, "Off");
            states["speech"] = new Status(State.Off, "Off");
            states["defender-samples"] = new Status(State.Sharing, "Sends safe samples automatically");
            states["firefox"] = new Status(State.NotInstalled, "Not installed");
            states["pwsh"] = new Status(State.NotInstalled, "Not installed");
            states["nvidia"] = new Status(State.Manual, "Check the privacy options inside the NVIDIA App");
            states["langlist"] = new Status(State.Off, "Off");
            if (linux)
            {
                foreach (var k in new[] { "ubuntu-report", "dnf-countme", "pkgstats", "abrt", "kde-feedback", "chromium", "edge", "brave", "pwsh" })
                    states[k] = new Status(State.NotInstalled, "Not installed");
                states["ubuntu-insights"] = new Status(State.Limited, "No choice recorded yet (nothing is sent until you agree)");
                states["popcon"] = new Status(State.Off, "Not participating");
                states["location"] = new Status(State.Sharing, "Location services are on");
                states["firefox"] = new Status(State.Sharing, "Firefox defaults: telemetry is on");
            }
        }

        public Dictionary<string, Status> CheckAll() { return new Dictionary<string, Status>(states); }
        public bool HasBackup(string id) { return backups.ContainsKey(id); }

        public ActionResult Apply(SettingDef d)
        {
            System.Threading.Thread.Sleep(250);
            if (!backups.ContainsKey(d.Id)) backups[d.Id] = states[d.Id];
            states[d.Id] = new Status(State.Off, "Turned off by Telemetry Radar");
            return new ActionResult(true, "Turned off: " + d.Title);
        }

        public ActionResult Undo(SettingDef d)
        {
            Status s;
            if (!backups.TryGetValue(d.Id, out s)) return new ActionResult(false, "There's no backup for this setting.");
            states[d.Id] = s;
            backups.Remove(d.Id);
            return new ActionResult(true, "Restored: " + d.Title);
        }

        public HashSet<string> BlockedApps() { return new HashSet<string>(blocked); }
        public ActionResult Block(AppEntry a) { blocked.Add(a.Key); return new ActionResult(true, "Blocked internet access for " + a.Name + " (demo)"); }
        public ActionResult Unblock(AppEntry a) { blocked.Remove(a.Key); return new ActionResult(true, "Removed the block for " + a.Name + " (demo)"); }
        public void Open(string uri) { }
        public void OpenFileLocation(string path) { }
    }
}
