using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TelemetryRadar
{
    /// <summary>One live outbound TCP connection, already enriched with process and hostname info.</summary>
    public class ConnInfo
    {
        public int Pid;
        public string ExePath, ExeName, Name, Publisher, Services, ServiceDisplay;
        public string Ip, Host;
        public int Port;
        public bool IsSystem;
    }

    public interface ICollector
    {
        List<ConnInfo> Poll();
        Bitmap IconFor(string exePath);
    }

    // ===================================================================== Windows implementation
    public class WindowsCollector : ICollector
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        class Proc { public string Path, ExeName, Name, Publisher; public DateTime At; }
        readonly Dictionary<int, Proc> procs = new Dictionary<int, Proc>();
        readonly Dictionary<string, string> ipToHost = new Dictionary<string, string>();
        readonly HashSet<string> reversePending = new HashSet<string>();
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, List<string[]>> services = new Dictionary<int, List<string[]>>();
        DateTime servicesAt = DateTime.MinValue;
        DateTime dnsAt = DateTime.MinValue;

        bool Known(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (!IsPublic(ip)) return true;
            lock (ipToHost) return ipToHost.ContainsKey(ip.ToString());
        }

        public List<ConnInfo> Poll()
        {
            var raw = new List<Tuple<int, IPAddress, int>>();
            ReadTable(2, raw);
            ReadTable(23, raw);
            if ((DateTime.Now - dnsAt).TotalSeconds > 1.5 || (raw.Any(r => !Known(r.Item2)) && (DateTime.Now - dnsAt).TotalSeconds > 0.5))
                RefreshDnsCache();
            if ((DateTime.Now - servicesAt).TotalSeconds > 15) RefreshServices();

            var list = new List<ConnInfo>();
            foreach (var r in raw)
            {
                int pid = r.Item1;
                var ip = r.Item2;
                if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
                if (!IsPublic(ip)) continue;
                string ips = ip.ToString();
                var p = GetProc(pid);
                var c = new ConnInfo { Pid = pid, Ip = ips, Port = r.Item3, ExePath = p.Path, ExeName = p.ExeName, Name = p.Name, Publisher = p.Publisher };
                List<string[]> svc;
                if (services.TryGetValue(pid, out svc) && svc.Count > 0)
                {
                    c.Services = string.Join(",", svc.Select(s => s[0].ToLowerInvariant()));
                    c.ServiceDisplay = svc[0][1] + (svc.Count > 1 ? " (+" + (svc.Count - 1) + " more)" : "");
                }
                lock (ipToHost)
                {
                    string h;
                    if (ipToHost.TryGetValue(ips, out h)) c.Host = h;
                    else StartReverse(ips);
                }
                list.Add(c);
            }
            return list;
        }

        static void ReadTable(int af, List<Tuple<int, IPAddress, int>> into)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, 5, 0);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                IntPtr buf = Marshal.AllocHGlobal(size + 4096);
                try
                {
                    int s2 = size + 4096;
                    uint rc = GetExtendedTcpTable(buf, ref s2, false, af, 5, 0);
                    if (rc == 122) { size = s2; continue; }
                    if (rc != 0) return;
                    int n = Marshal.ReadInt32(buf);
                    int rowSize = af == 2 ? 24 : 56;
                    for (int i = 0; i < n; i++)
                    {
                        IntPtr row = IntPtr.Add(buf, 4 + i * rowSize);
                        int state, pid, port;
                        byte[] addr;
                        if (af == 2)
                        {
                            state = Marshal.ReadInt32(row, 0);
                            addr = new byte[4];
                            Marshal.Copy(IntPtr.Add(row, 12), addr, 0, 4);
                            port = Port(row, 16);
                            pid = Marshal.ReadInt32(row, 20);
                        }
                        else
                        {
                            addr = new byte[16];
                            Marshal.Copy(IntPtr.Add(row, 24), addr, 0, 16);
                            port = Port(row, 44);
                            state = Marshal.ReadInt32(row, 48);
                            pid = Marshal.ReadInt32(row, 52);
                        }
                        // 3 = SYN_SENT, 5 = ESTABLISHED
                        if (state != 5 && state != 3) continue;
                        if (pid == 0) continue;
                        into.Add(Tuple.Create(pid, new IPAddress(addr), port));
                    }
                    return;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }

        static int Port(IntPtr row, int off)
        {
            byte b0 = Marshal.ReadByte(row, off), b1 = Marshal.ReadByte(row, off + 1);
            return (b0 << 8) | b1;
        }

        public static bool IsPublic(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return false;
            var b = ip.GetAddressBytes();
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                if (b[0] == 10 || b[0] == 127 || b[0] == 0 || b[0] >= 224) return false;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
                if (b[0] == 192 && b[1] == 168) return false;
                if (b[0] == 169 && b[1] == 254) return false;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
                return true;
            }
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return false;
            if ((b[0] & 0xFE) == 0xFC) return false;
            if (ip.Equals(IPAddress.IPv6Any)) return false;
            return true;
        }

        void RefreshDnsCache()
        {
            dnsAt = DateTime.Now;
            try
            {
                var scope = new ManagementScope(@"\\.\root\StandardCimv2");
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Entry, Data, Type FROM MSFT_DNSClientCache")))
                using (var res = s.Get())
                {
                    lock (ipToHost)
                    {
                        foreach (ManagementObject o in res)
                        {
                            using (o)
                            {
                                var type = Convert.ToInt32(o["Type"]);
                                if (type != 1 && type != 28) continue;
                                var data = o["Data"] as string;
                                var entry = o["Entry"] as string;
                                if (string.IsNullOrEmpty(data) || string.IsNullOrEmpty(entry)) continue;
                                IPAddress parsed;
                                if (IPAddress.TryParse(data, out parsed)) data = parsed.ToString();
                                ipToHost[data] = entry.TrimEnd('.').ToLowerInvariant();
                            }
                        }
                    }
                }
            }
            catch { }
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
                lock (ipToHost)
                {
                    if (!ipToHost.ContainsKey(ip)) ipToHost[ip] = name;
                }
            });
        }

        void RefreshServices()
        {
            servicesAt = DateTime.Now;
            var d = new Dictionary<int, List<string[]>>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, DisplayName, ProcessId FROM Win32_Service WHERE ProcessId > 0"))
                using (var res = s.Get())
                {
                    foreach (ManagementObject o in res)
                    {
                        using (o)
                        {
                            int pid = Convert.ToInt32(o["ProcessId"]);
                            List<string[]> l;
                            if (!d.TryGetValue(pid, out l)) d[pid] = l = new List<string[]>();
                            l.Add(new[] { (string)o["Name"], (string)o["DisplayName"] });
                        }
                    }
                }
            }
            catch { }
            services = d;
        }

        Proc GetProc(int pid)
        {
            Proc p;
            if (procs.TryGetValue(pid, out p) && (DateTime.Now - p.At).TotalSeconds < 60) return p;
            p = new Proc { At = DateTime.Now };
            if (pid == 4) { p.Name = "System"; p.ExeName = "system"; p.Publisher = "Microsoft Corporation"; procs[pid] = p; return p; }
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(1024);
                    int sz = sb.Capacity;
                    if (QueryFullProcessImageName(h, 0, sb, ref sz)) p.Path = sb.ToString();
                }
                finally { CloseHandle(h); }
            }
            if (p.Path != null)
            {
                p.ExeName = Path.GetFileName(p.Path).ToLowerInvariant();
                try
                {
                    var fv = FileVersionInfo.GetVersionInfo(p.Path);
                    p.Name = Clean(fv.FileDescription);
                    p.Publisher = Clean(fv.CompanyName);
                    if (string.IsNullOrEmpty(p.Name)) p.Name = Clean(fv.ProductName);
                }
                catch { }
            }
            if (p.ExeName == null)
            {
                try { using (var pr = Process.GetProcessById(pid)) p.ExeName = (pr.ProcessName + ".exe").ToLowerInvariant(); }
                catch { p.ExeName = "pid " + pid; }
            }
            if (string.IsNullOrEmpty(p.Name)) p.Name = Path.GetFileNameWithoutExtension(p.ExeName);
            procs[pid] = p;
            return p;
        }

        static string Clean(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        public Bitmap IconFor(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return null;
            Bitmap b;
            lock (icons)
            {
                if (icons.TryGetValue(exePath, out b)) return b;
            }
            try
            {
                using (var ic = Icon.ExtractAssociatedIcon(exePath))
                    if (ic != null) b = ic.ToBitmap();
            }
            catch { }
            lock (icons) icons[exePath] = b;
            return b;
        }
    }

    // ===================================================================== Demo implementation (used with --demo or when not on Windows)
    public class DemoCollector : ICollector
    {
        readonly Random rnd = new Random(7);
        class DApp { public string Exe, Name, Pub, Svc, SvcName; public string[] Hosts; public double ActiveChance; public bool On; }
        readonly List<DApp> apps = new List<DApp>();
        int tick;

        public DemoCollector(bool linux)
        {
            if (linux) { AddLinux(); return; }
            Add("svchost.exe", "Connected User Experiences and Telemetry", "Microsoft Corporation", 0.9, "diagtrack", "Connected User Experiences and Telemetry", "v10.events.data.microsoft.com", "settings-win.data.microsoft.com", "self.events.data.microsoft.com");
            Add("compattelrunner.exe", "Microsoft Compatibility Telemetry", "Microsoft Corporation", 0.5, null, null, "v10.events.data.microsoft.com", "umwatsonc.events.data.microsoft.com");
            Add("msedge.exe", "Microsoft Edge", "Microsoft Corporation", 1, null, null, "www.bing.com", "browser.events.data.msn.com", "c.bing.com", "ntp.msn.com", "nav-edge.smartscreen.microsoft.com", "securepubads.g.doubleclick.net", "www.google-analytics.com", "www.youtube.com", "a1887.dscq.akamai.net", "config.edge.skype.com");
            Add("chrome.exe", "Google Chrome", "Google LLC", 0.95, null, null, "www.google.com", "clientservices.googleapis.com", "safebrowsing.googleapis.com", "region1.google-analytics.com", "stats.g.doubleclick.net", "connect.facebook.net", "ib.adnxs.com", "d3c3cq33003psk.cloudfront.net");
            Add("code.exe", "Visual Studio Code", "Microsoft Corporation", 0.7, null, null, "mobile.events.data.microsoft.com", "dc.services.visualstudio.com", "marketplace.visualstudio.com", "github.com");
            Add("discord.exe", "Discord", "Discord Inc.", 0.85, null, null, "discord.com", "gateway.discord.gg", "o64374.ingest.sentry.io");
            Add("spotify.exe", "Spotify", "Spotify Ltd", 0.6, null, null, "spclient.wg.spotify.com", "audio-ak-spotify-com.akamaized.net", "api-partner.spotify.com");
            Add("onedrive.exe", "Microsoft OneDrive", "Microsoft Corporation", 0.6, null, null, "my.microsoftpersonalcontent.com", "onedrive.live.com", "v20.events.data.microsoft.com");
            Add("searchhost.exe", "Search", "Microsoft Corporation", 0.5, null, null, "www.bing.com", "arc.msn.com", "fd.api.iris.microsoft.com");
            Add("widgets.exe", "Widgets", "Microsoft Corporation", 0.55, null, null, "assets.msn.com", "c.msn.com", "srtb.msn.com", "api.msn.com");
            Add("steamwebhelper.exe", "Steam", "Valve Corporation", 0.45, null, null, "store.steampowered.com", "steamcommunity.com", "cdn.cloudflare.steamstatic.com");
            Add("nvcontainer.exe", "NVIDIA Container", "NVIDIA Corporation", 0.5, null, null, "telemetry.gfe.nvidia.com", "events.gfe.nvidia.com", "gfwsl.geforce.com");
            Add("ms-teams.exe", "Microsoft Teams", "Microsoft Corporation", 0.7, null, null, "teams.microsoft.com", "browser.pipe.aria.microsoft.com", "ecs.office.com");
            Add("outlook.exe", "Microsoft Outlook", "Microsoft Corporation", 0.6, null, null, "outlook.office365.com", "nexusrules.officeapps.live.com", "ecs.office.com");
            Add("msmpeng.exe", "Antimalware Service Executable", "Microsoft Corporation", 0.3, null, null, "wdcp.microsoft.com", "go.microsoft.com");
            Add("explorer.exe", "Windows Explorer", "Microsoft Corporation", 0.35, null, null, "ris.api.iris.microsoft.com", "arc.msn.com");
            Add("fortniteclient-win64-shipping.exe", "Fortnite", "Epic Games, Inc.", 0.4, null, null, "datarouter.ol.epicgames.com", "account-public-service-prod.ol.epicgames.com");
            Add("acrobat.exe", "Adobe Acrobat", "Adobe Inc.", 0.3, null, null, "cc-api-data.adobe.io", "adobeid-na1.services.adobe.com", "dpm.demdex.net");
            Add("svchost.exe", "Windows Update", "Microsoft Corporation", 0.3, "wuauserv", "Windows Update", "fe3cr.delivery.mp.microsoft.com", "slscr.update.microsoft.com");
            Add("unknownhelper.exe", "Updater Helper", null, 0.3, null, null, null);
        }

        void AddLinux()
        {
            Add("firefox", "Firefox", "Snap: firefox", 1, null, null, "incoming.telemetry.mozilla.org", "normandy.cdn.mozilla.net", "firefox.settings.services.mozilla.com", "www.google-analytics.com", "securepubads.g.doubleclick.net", "www.youtube.com", "connect.facebook.net", "d3c3cq33003psk.cloudfront.net");
            Add("chrome", "Google Chrome", "/opt/google/chrome", 0.9, null, null, "www.google.com", "clientservices.googleapis.com", "safebrowsing.googleapis.com", "region1.google-analytics.com", "stats.g.doubleclick.net", "ib.adnxs.com");
            Add("code", "Visual Studio Code", "/usr/share/code", 0.8, null, null, "mobile.events.data.microsoft.com", "dc.services.visualstudio.com", "marketplace.visualstudio.com", "github.com");
            Add("whoopsie", "crash report submission", "System service: whoopsie.service", 0.5, "whoopsie.service", "crash report submission", "daisy.ubuntu.com");
            Add("snapd", "Snap Daemon", "System service: snapd.service", 0.6, "snapd.service", "Snap Daemon", "api.snapcraft.io", "dashboard.snapcraft.io");
            Add("NetworkManager", "Network Manager", "System service: NetworkManager.service", 0.4, "networkmanager.service", "Network Manager", "connectivity-check.ubuntu.com");
            Add("motd-news", "Message of the Day", "System service: motd-news.service", 0.3, "motd-news.service", "Message of the Day", "motd.ubuntu.com");
            Add("discord", "Discord", "Flatpak: com.discordapp.Discord", 0.85, null, null, "discord.com", "gateway.discord.gg", "o64374.ingest.sentry.io");
            Add("spotify", "Spotify", "Snap: spotify", 0.6, null, null, "spclient.wg.spotify.com", "audio-ak-spotify-com.akamaized.net");
            Add("steamwebhelper", "Steam", "/home/user/.steam", 0.45, null, null, "store.steampowered.com", "steamcommunity.com");
            Add("gnome-shell", "GNOME Shell", "/usr/bin", 0.35, null, null, "extensions.gnome.org", "api.openweathermap.org");
            Add("geoclue", "Location Service", "System service: geoclue.service", 0.3, "geoclue.service", "Location Service", "api.beacondb.net");
            Add("packagekitd", "PackageKit Daemon", "System service: packagekit.service", 0.3, "packagekit.service", "PackageKit Daemon", "archive.ubuntu.com", "security.ubuntu.com");
            Add("dotnet", ".NET Host", "/usr/lib/dotnet", 0.4, null, null, "dc.services.visualstudio.com", "api.nuget.org");
            Add("thunderbird", "Thunderbird", "Snap: thunderbird", 0.5, null, null, "incoming.telemetry.mozilla.org", "imap.gmail.com");
            Add("system-hidden", "Hidden system processes", null, 0.6, null, null, "pkgstats.archlinux.de", "metrics.ubuntu.com");
        }

        void Add(string exe, string name, string pub, double chance, string svc, string svcName, params string[] hosts)
        {
            apps.Add(new DApp { Exe = exe, Name = name, Pub = pub, Svc = svc, SvcName = svcName, Hosts = hosts ?? new string[0], ActiveChance = chance, On = rnd.NextDouble() < chance });
        }

        public List<ConnInfo> Poll()
        {
            tick++;
            var l = new List<ConnInfo>();
            int pid = 1000;
            foreach (var a in apps)
            {
                pid += 4;
                if (tick > 1 && rnd.NextDouble() < 0.12) a.On = rnd.NextDouble() < a.ActiveChance;
                if (!a.On) continue;
                var hosts = a.Hosts.Length == 0 ? new string[] { null } : a.Hosts;
                foreach (var h in hosts)
                {
                    if (tick > 1 && rnd.NextDouble() < 0.25) continue;
                    l.Add(new ConnInfo
                    {
                        Pid = pid, ExeName = a.Exe, ExePath = a.Exe == "system-hidden" ? null : (a.Exe.EndsWith(".exe") ? @"C:\Program Files\Demo\" + a.Exe : "/usr/bin/" + a.Exe), IsSystem = a.Svc != null && !a.Exe.EndsWith(".exe") || a.Exe == "system-hidden", Name = a.Name, Publisher = a.Pub,
                        Services = a.Svc, ServiceDisplay = a.SvcName, Host = h,
                        Ip = h == null ? "203.0.113." + (pid % 200) : "20.42." + (h.Length % 200) + "." + (h.GetHashCode() & 0x7F), Port = 443
                    });
                }
            }
            return l;
        }

        public Bitmap IconFor(string exePath) { return null; }
    }
}
