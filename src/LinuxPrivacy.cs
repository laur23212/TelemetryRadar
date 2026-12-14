using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace TelemetryRadar
{
    // ===================================================================== shell helpers
    public static class Sh
    {
        public static string Q(string s) { return "'" + (s ?? "").Replace("'", "'\\''") + "'"; }
        /// <summary>Quotes one argument for ProcessStartInfo.Arguments (Mono/.NET parse double quotes, not shell quotes).</summary>
        public static string DQ(string s) { return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        public static bool Has(string cmd)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(':').Concat(new[] { "/usr/sbin", "/sbin" }))
                if (dir.Length > 0 && File.Exists(Path.Combine(dir, cmd))) return true;
            return false;
        }

        /// <summary>Runs a program and returns (exit code, stdout). Never throws.</summary>
        public static int Run(string file, string args, out string output, int timeoutMs = 8000, string stdin = null)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                    RedirectStandardInput = stdin != null, CreateNoWindow = true
                };
                psi.EnvironmentVariables["LC_ALL"] = "C";
                using (var p = Process.Start(psi))
                {
                    if (stdin != null) { p.StandardInput.Write(stdin); p.StandardInput.Close(); }
                    var errTask = p.StandardError.ReadToEndAsync();
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = ""; return -1; }
                    output = outTask.Result;
                    var err = errTask.Result;
                    if (p.ExitCode != 0 && output.Length == 0) output = err;
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -1; }
        }

        public static string Out(string file, string args, int timeoutMs = 5000)
        {
            string o;
            return Run(file, args, out o, timeoutMs) == 0 ? o.Trim() : null;
        }

        /// <summary>Runs a shell script as the current user, or as root through pkexec (graphical password prompt).</summary>
        public static int Script(string script, bool root, out string output)
        {
            if (!root || Environment.UserName == "root") return Run("/bin/sh", "-s", out output, 120000, script);
            if (!Has("pkexec")) { output = "pkexec isn't installed, so Telemetry Radar can't ask for administrator rights."; return 127; }
            return Run("pkexec", "/bin/sh -s", out output, 300000, script);
        }

        public static string ReadFile(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; } catch { return null; }
        }
    }

    // ===================================================================== reversible Linux operations
    /// <summary>
    /// A Linux change is prepared as a pair of shell snippets: one that applies it and one that undoes it.
    /// Both are worked out up front from the current state, so the undo can be saved before anything changes.
    /// </summary>
    public abstract class LOp : Op
    {
        public bool Root;
        public string Label;
        public abstract void Prepare(out string apply, out string restore);
        public override string Describe() { return Label; }
        public override OpState Capture() { throw new NotSupportedException(); }
        public override void Apply() { throw new NotSupportedException(); }
    }

    public class LFileOp : LOp
    {
        readonly string path;
        readonly Func<string, string> transform; // returns new content, or null to delete
        public LFileOp(string path, bool root, string label, Func<string, string> transform) { this.path = path; Root = root; Label = label; this.transform = transform; }

        static string Write(string path, string content)
        {
            var b64 = Convert.ToBase64String(new UTF8Encoding(false).GetBytes(content));
            return "mkdir -p " + Sh.Q(Path.GetDirectoryName(path)) + " && printf '%s' " + Sh.Q(b64) + " | base64 -d > " + Sh.Q(path);
        }

        public override void Prepare(out string apply, out string restore)
        {
            bool exists = File.Exists(path);
            string cur = exists ? File.ReadAllText(path) : null;
            string next = transform(cur);
            apply = next == null ? (exists ? "rm -f " + Sh.Q(path) : "") : (next == cur ? "" : Write(path, next));
            restore = exists ? Write(path, cur) : "rm -f " + Sh.Q(path);
            if (apply == "") restore = "";
        }
    }

    public class LUnitOp : LOp
    {
        readonly string unit;
        public LUnitOp(string unit) { this.unit = unit; Root = true; Label = "Disable and stop " + unit; }

        public override void Prepare(out string apply, out string restore)
        {
            apply = restore = "";
            var en = (Sh.Out("systemctl", "is-enabled " + unit) ?? "").Trim();
            string act;
            Sh.Run("systemctl", "is-active " + unit, out act);
            act = act.Trim();
            if (en.Length == 0 || en.Contains("not-found") || en == "masked") return;
            apply = "systemctl disable --now " + Sh.Q(unit) + " 2>/dev/null || systemctl stop " + Sh.Q(unit) + " 2>/dev/null; true";
            var r = new List<string>();
            if (en == "enabled") r.Add("systemctl enable " + Sh.Q(unit));
            if (act == "active") r.Add("systemctl start " + Sh.Q(unit));
            restore = r.Count == 0 ? "true" : string.Join("; ", r);
        }

        public static string State(string unit)
        {
            var en = Sh.Out("systemctl", "is-enabled " + unit);
            if (en == null)
            {
                string o;
                Sh.Run("systemctl", "is-enabled " + unit, out o);
                en = o.Trim();
            }
            return en;
        }
    }

    public class LGSettingsOp : LOp
    {
        readonly string schema, key, value;
        public LGSettingsOp(string schema, string key, string value) { this.schema = schema; this.key = key; this.value = value; Label = "gsettings set " + schema + " " + key + " " + value; }

        public override void Prepare(out string apply, out string restore)
        {
            apply = restore = "";
            var old = Sh.Out("gsettings", "get " + schema + " " + key);
            if (old == null) return;
            apply = "gsettings set " + schema + " " + key + " " + Sh.Q(value);
            restore = "gsettings set " + schema + " " + key + " " + Sh.Q(old);
        }
    }

    public class LCmdOp : LOp
    {
        readonly Func<string[]> prep; // returns { apply, restore } or null when not applicable
        public LCmdOp(bool root, string label, Func<string[]> prep) { Root = root; Label = label; this.prep = prep; }
        public override void Prepare(out string apply, out string restore)
        {
            var r = prep();
            apply = r == null ? "" : r[0];
            restore = r == null ? "" : r[1];
        }
    }

    // ===================================================================== Linux setting definitions
    public static class LinuxDefs
    {
        static string Home { get { return Environment.GetEnvironmentVariable("HOME") ?? "/root"; } }
        static string Config { get { return Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(Home, ".config"); } }

        public static Dictionary<string, string> OsRelease()
        {
            var d = new Dictionary<string, string>();
            var t = Sh.ReadFile("/etc/os-release") ?? Sh.ReadFile("/usr/lib/os-release") ?? "";
            foreach (var line in t.Split('\n'))
            {
                int i = line.IndexOf('=');
                if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1).Trim().Trim('"');
            }
            return d;
        }

        static bool AnyExists(params string[] p) { return p.Any(x => File.Exists(x) || Directory.Exists(x)); }

        static bool UnitExists(string unit)
        {
            var s = LUnitOp.State(unit) ?? "";
            return s.Length > 0 && !s.Contains("not-found") && !s.Contains("No such file") && !s.Contains("Failed");
        }

        static bool UnitOn(string unit)
        {
            var s = (LUnitOp.State(unit) ?? "").Trim();
            if (s == "enabled" || s == "static" || s == "enabled-runtime" || s == "indirect" || s == "alias") return true;
            string a;
            Sh.Run("systemctl", "is-active " + unit, out a);
            return a.Trim() == "active";
        }

        /// <summary>Sets KEY=value in a shell-style config file, replacing a commented or existing line.</summary>
        public static string SetKv(string content, string key, string value)
        {
            content = content ?? "";
            var re = new Regex("^[ \\t]*#?[ \\t]*" + Regex.Escape(key) + "[ \\t]*=.*$", RegexOptions.Multiline);
            var line = key + "=" + value;
            if (re.IsMatch(content)) return re.Replace(content, line, 1);
            return content + (content.Length > 0 && !content.EndsWith("\n") ? "\n" : "") + line + "\n";
        }

        /// <summary>Sets key=value inside an INI [section].</summary>
        public static string SetIni(string content, string section, string key, string value)
        {
            content = content ?? "";
            var lines = content.Replace("\r", "").Split('\n').ToList();
            if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
            int start = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (start < 0) { lines.Add("[" + section + "]"); lines.Add(key + "=" + value); return string.Join("\n", lines) + "\n"; }
            int end = lines.FindIndex(start + 1, l => l.Trim().StartsWith("["));
            if (end < 0) end = lines.Count;
            for (int i = start + 1; i < end; i++)
            {
                var t = lines[i].TrimStart('#', ' ', '\t');
                if (Regex.IsMatch(t, "^" + Regex.Escape(key) + "\\s*=")) { lines[i] = key + "=" + value; return string.Join("\n", lines) + "\n"; }
            }
            lines.Insert(end, key + "=" + value);
            return string.Join("\n", lines) + "\n";
        }

        static string Kv(string content, string key)
        {
            if (content == null) return null;
            var m = Regex.Match(content, "^[ \\t]*" + Regex.Escape(key) + "[ \\t]*=[ \\t]*\"?([^\"\\n]*)\"?", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        static string GGet(string schema, string key) { return Sh.Out("gsettings", "get " + schema + " " + key); }

        // ---- browser policies
        static string ChromiumPolicy(Dictionary<string, object> pol)
        {
            return new JavaScriptSerializer().Serialize(pol) + "\n";
        }

        static Status PolicyStatus(string file, string[] keys)
        {
            var t = Sh.ReadFile(file);
            if (t == null) return null;
            int n = keys.Count(k => t.Contains("\"" + k + "\""));
            if (n == keys.Length) return new Status(State.Off, "Policies applied (" + file + ")");
            if (n > 0) return new Status(State.Limited, "Partly restricted");
            return null;
        }

        static string MergeFirefoxPolicies(string content)
        {
            var js = new JavaScriptSerializer();
            Dictionary<string, object> root = null;
            try { if (!string.IsNullOrWhiteSpace(content)) root = js.DeserializeObject(content) as Dictionary<string, object>; } catch { }
            if (root == null) root = new Dictionary<string, object>();
            object p;
            var pol = root.TryGetValue("policies", out p) && p is Dictionary<string, object> ? (Dictionary<string, object>)p : new Dictionary<string, object>();
            pol["DisableTelemetry"] = true;
            pol["DisableFirefoxStudies"] = true;
            root["policies"] = pol;
            return js.Serialize(root) + "\n";
        }

        public static List<SettingDef> All()
        {
            var L = new List<SettingDef>();
            var os = OsRelease();
            string id = (os.ContainsKey("ID") ? os["ID"] : "") + " " + (os.ContainsKey("ID_LIKE") ? os["ID_LIKE"] : "");
            const string G1 = "Distribution telemetry", G2 = "Crash reporting", G3 = "Desktop & network", GA = "Installed apps";

            // ---------------------------------------------------------------- distribution telemetry
            L.Add(new SettingDef
            {
                Id = "ubuntu-insights", Group = G1, Recommended = true, Uri = "cmd:gnome-control-center privacy", UriLabel = "Open Settings",
                Title = "Ubuntu Insights",
                Shares = "Ubuntu's opt-in system report: hardware (CPU, GPU, RAM, screens), Ubuntu version, desktop, language and install details. It's sent about once a month and kept in ~/.cache/ubuntu-insights so you can read it. If you decline, only an opt-out flag is sent.",
                HowTo = "Run: ubuntu-insights consent -s=false. On Ubuntu 26.04 there's also a toggle under Settings > Privacy & Security > Telemetry.",
                Check = () =>
                {
                    if (!Sh.Has("ubuntu-insights")) return new Status(State.NotInstalled, "Not installed");
                    string o;
                    Sh.Run("ubuntu-insights", "consent", out o);
                    var low = o.ToLowerInvariant();
                    if (Regex.IsMatch(low, "\\btrue\\b")) return new Status(State.Sharing, "Consent is given: reports are uploaded");
                    if (Regex.IsMatch(low, "\\bfalse\\b")) return new Status(State.Off, "Opted out");
                    return new Status(State.Limited, "No choice recorded yet (nothing is sent until you agree)");
                },
                Ops = () => new List<Op> {
                    new LCmdOp(false, "ubuntu-insights consent -s=false", () => {
                        string o; Sh.Run("ubuntu-insights", "consent", out o);
                        bool was = Regex.IsMatch(o.ToLowerInvariant(), "\\btrue\\b");
                        return new[] { "ubuntu-insights consent -s=false >/dev/null 2>&1; ubuntu-insights consent linux ubuntu_desktop_provision -s=false >/dev/null 2>&1; true",
                                       was ? "ubuntu-insights consent -s=true >/dev/null 2>&1; true" : "true" };
                    })
                }
            });
            L.Add(new SettingDef
            {
                Id = "ubuntu-report", Group = G1, Recommended = true,
                Title = "Ubuntu Report (older Ubuntu)",
                Shares = "A one-time report per Ubuntu version to metrics.ubuntu.com: hardware, screen layout, language, timezone, install media and whether you have restricted drivers.",
                HowTo = "Run: ubuntu-report -f send no",
                Check = () =>
                {
                    if (!Sh.Has("ubuntu-report")) return new Status(State.NotInstalled, "Not installed");
                    var dir = Path.Combine(Home, ".cache", "ubuntu-report");
                    if (!Directory.Exists(dir)) return new Status(State.Limited, "Not answered yet: it will ask (or send) on next login");
                    var files = Directory.GetFiles(dir);
                    if (files.Any(f => (Sh.ReadFile(f) ?? "").Contains("OptOut"))) return new Status(State.Off, "Opted out");
                    return new Status(State.Sharing, "A report was sent for this Ubuntu version");
                },
                Ops = () => new List<Op> { new LCmdOp(false, "ubuntu-report -f send no", () => new[] { "ubuntu-report -f send no >/dev/null 2>&1; true", "true" }) }
            });
            L.Add(new SettingDef
            {
                Id = "popcon", Group = G1, Recommended = true,
                Title = "Popularity contest (popcon)",
                Shares = "Every week, the list of installed packages and how recently each was used, sent with a random host ID to popcon.ubuntu.com or popcon.debian.org.",
                HowTo = "sudo dpkg-reconfigure popularity-contest and answer No, or set PARTICIPATE=\"no\" in /etc/popularity-contest.conf.",
                Check = () =>
                {
                    var t = Sh.ReadFile("/etc/popularity-contest.conf");
                    if (t == null) return new Status(State.NotInstalled, "Not installed");
                    return Kv(t, "PARTICIPATE") == "yes" ? new Status(State.Sharing, "Participating: package list is sent weekly") : new Status(State.Off, "Not participating");
                },
                Ops = () => new List<Op> { new LFileOp("/etc/popularity-contest.conf", true, "Set PARTICIPATE=\"no\" in /etc/popularity-contest.conf", c => c == null ? null : SetKv(c, "PARTICIPATE", "\"no\"")) }
            });
            L.Add(new SettingDef
            {
                Id = "motd-news", Group = G1, Recommended = true,
                Title = "Ubuntu MOTD & APT news",
                Shares = "Ubuntu fetches messages from motd.ubuntu.com for the login banner and for apt. The request's user agent includes your Ubuntu version, CPU architecture, uptime and cloud ID.",
                HowTo = "Set ENABLED=0 in /etc/default/motd-news and run: sudo pro config set apt_news=false",
                Check = () =>
                {
                    var t = Sh.ReadFile("/etc/default/motd-news");
                    bool hasPro = Sh.Has("pro");
                    if (t == null && !hasPro) return new Status(State.NotInstalled, "Not present");
                    bool motdOn = t != null && Kv(t, "ENABLED") == "1";
                    bool aptOn = false;
                    if (hasPro) { var o = Sh.Out("pro", "config show") ?? ""; aptOn = Regex.IsMatch(o, "apt_news\\s+True"); }
                    if (motdOn && aptOn) return new Status(State.Sharing, "Login and apt news are fetched");
                    if (motdOn || aptOn) return new Status(State.Limited, (motdOn ? "Login" : "APT") + " news is still fetched");
                    return new Status(State.Off, "Off");
                },
                Ops = () => new List<Op> {
                    new LFileOp("/etc/default/motd-news", true, "Set ENABLED=0 in /etc/default/motd-news", c => c == null ? null : SetKv(c, "ENABLED", "0")),
                    new LCmdOp(true, "pro config set apt_news=false", () => {
                        if (!Sh.Has("pro")) return null;
                        var o = Sh.Out("pro", "config show") ?? "";
                        bool was = Regex.IsMatch(o, "apt_news\\s+True");
                        return was ? new[] { "pro config set apt_news=false >/dev/null 2>&1; true", "pro config set apt_news=true >/dev/null 2>&1; true" } : null;
                    }),
                }
            });
            L.Add(new SettingDef
            {
                Id = "dnf-countme", Group = G1, Recommended = true,
                Title = "Fedora \"Count Me\"",
                Shares = "Once a week, DNF adds a countme flag to a repository request. It tells Fedora's mirror service your release, architecture, variant and roughly how old your installation is, so Fedora can count active systems.",
                HowTo = "Change countme=1 to countme=0 in each file in /etc/yum.repos.d/. Package updates can turn it back on. On Atomic desktops, also mask rpm-ostree-countme.timer.",
                Note = "Repository packages may switch this back on when they update. Re-check after big upgrades.",
                Check = () =>
                {
                    if (!Directory.Exists("/etc/yum.repos.d")) return new Status(State.NotInstalled, "Not a Fedora-family system");
                    var on = Directory.GetFiles("/etc/yum.repos.d", "*.repo").Count(f => Regex.IsMatch(Sh.ReadFile(f) ?? "", "^\\s*countme\\s*=\\s*(1|true|True)", RegexOptions.Multiline));
                    bool timer = UnitExists("rpm-ostree-countme.timer") && UnitOn("rpm-ostree-countme.timer");
                    if (on == 0 && !timer) return new Status(State.Off, "No repository counts this system");
                    return new Status(State.Sharing, on + " repository file(s) have countme on" + (timer ? ", plus the rpm-ostree countme timer" : ""));
                },
                Ops = () =>
                {
                    var l = new List<Op>();
                    if (Directory.Exists("/etc/yum.repos.d"))
                        foreach (var f in Directory.GetFiles("/etc/yum.repos.d", "*.repo"))
                        {
                            var ff = f;
                            if (Regex.IsMatch(Sh.ReadFile(f) ?? "", "^\\s*countme\\s*=\\s*(1|true|True)", RegexOptions.Multiline))
                                l.Add(new LFileOp(ff, true, "countme=0 in " + ff, c => Regex.Replace(c ?? "", "^(\\s*countme\\s*=\\s*)(1|true|True)", "${1}0", RegexOptions.Multiline)));
                        }
                    l.Add(new LUnitOp("rpm-ostree-countme.timer"));
                    return l;
                }
            });
            L.Add(new SettingDef
            {
                Id = "pkgstats", Group = G1, Recommended = true,
                Title = "Arch pkgstats",
                Shares = "Every week, your list of installed packages, the mirror you use, your CPU architecture and your approximate country, sent to pkgstats.archlinux.de.",
                HowTo = "sudo systemctl disable --now pkgstats.timer, or uninstall the pkgstats package.",
                Check = () =>
                {
                    if (!UnitExists("pkgstats.timer")) return new Status(State.NotInstalled, "Not installed");
                    return UnitOn("pkgstats.timer") ? new Status(State.Sharing, "Weekly upload timer is on") : new Status(State.Off, "Timer is off");
                },
                Ops = () => new List<Op> { new LUnitOp("pkgstats.timer") }
            });

            // ---------------------------------------------------------------- crash reporting
            L.Add(new SettingDef
            {
                Id = "ubuntu-crash", Group = G2, Recommended = true, Uri = "cmd:gnome-control-center privacy", UriLabel = "Open Settings",
                Title = "Ubuntu error reports (Apport + Whoopsie)",
                Shares = "When a program crashes, Apport saves a report with the program, package versions, stack trace and sometimes a memory dump. Whoopsie uploads it to daisy.ubuntu.com (errors.ubuntu.com) with a machine ID.",
                HowTo = "Settings > Privacy > Diagnostics > \"Send error reports to Canonical\": Never. To stop it completely: set enabled=0 in /etc/default/apport and run sudo systemctl disable --now apport whoopsie.",
                Note = "You won't see \"System program problem detected\" pop-ups any more.",
                Check = () =>
                {
                    bool apport = File.Exists("/etc/default/apport"), whoopsie = UnitExists("whoopsie.service");
                    if (!apport && !whoopsie) return new Status(State.NotInstalled, "Not present");
                    bool apOn = apport && Kv(Sh.ReadFile("/etc/default/apport"), "enabled") != "0" && UnitOn("apport.service");
                    var wcfg = Sh.ReadFile("/etc/whoopsie");
                    bool whOn = whoopsie && UnitOn("whoopsie.service") && !(wcfg != null && Regex.IsMatch(wcfg, "report_crashes\\s*=\\s*false", RegexOptions.IgnoreCase));
                    if (whOn) return new Status(State.Sharing, "Crash reports are uploaded to Canonical");
                    if (apOn) return new Status(State.Limited, "Crashes are collected locally, not uploaded automatically");
                    return new Status(State.Off, "Off");
                },
                Ops = () => new List<Op> {
                    new LFileOp("/etc/whoopsie", true, "Set report_crashes=false in /etc/whoopsie", c => c == null ? null : SetIni(c, "General", "report_crashes", "false")),
                    new LFileOp("/etc/default/apport", true, "Set enabled=0 in /etc/default/apport", c => c == null ? null : SetKv(c, "enabled", "0")),
                    new LUnitOp("whoopsie.service"),
                    new LUnitOp("whoopsie.path"),
                    new LUnitOp("apport.service"),
                    new LUnitOp("apport-autoreport.path"),
                    new LGSettingsOp("org.gnome.desktop.privacy", "report-technical-problems", "false"),
                }
            });
            L.Add(new SettingDef
            {
                Id = "abrt", Group = G2, Recommended = true,
                Title = "ABRT crash reporting (Fedora / RHEL)",
                Shares = "ABRT catches crashes and kernel oopses. If auto-reporting is on, it uploads backtraces, package versions and system details to Fedora's retrace server (FAF).",
                HowTo = "Run: sudo abrt-auto-reporting disabled. To stop crash collection completely: sudo systemctl disable --now abrtd abrt-journal-core abrt-oops abrt-xorg.",
                Check = () =>
                {
                    if (!UnitExists("abrtd.service")) return new Status(State.NotInstalled, "Not installed");
                    var a = Sh.Out("abrt-auto-reporting", "") ?? "";
                    bool on = UnitOn("abrtd.service");
                    if (on && a.ToLowerInvariant().Contains("enabled")) return new Status(State.Sharing, "Crashes are reported automatically");
                    if (on) return new Status(State.Limited, "Crashes are collected; reporting asks first");
                    return new Status(State.Off, "Off");
                },
                Ops = () => new List<Op> {
                    new LCmdOp(true, "abrt-auto-reporting disabled", () => {
                        var a = (Sh.Out("abrt-auto-reporting", "") ?? "").ToLowerInvariant();
                        return a.Contains("enabled") ? new[] { "abrt-auto-reporting disabled; true", "abrt-auto-reporting enabled; true" } : null;
                    }),
                    new LUnitOp("abrtd.service"), new LUnitOp("abrt-journal-core.service"), new LUnitOp("abrt-oops.service"), new LUnitOp("abrt-xorg.service"),
                }
            });
            L.Add(new SettingDef
            {
                Id = "gnome-usage", Group = G2, Recommended = true, Uri = "cmd:gnome-control-center privacy", UriLabel = "Open Settings",
                Title = "GNOME problem reporting & usage stats",
                Shares = "Two GNOME switches that let the desktop send technical problem reports and software usage statistics to your distribution, if it has a service that uses them.",
                HowTo = "Settings > Privacy > Diagnostics: turn off problem reporting. Or run: gsettings set org.gnome.desktop.privacy report-technical-problems false; gsettings set org.gnome.desktop.privacy send-software-usage-stats false",
                Check = () =>
                {
                    var a = GGet("org.gnome.desktop.privacy", "report-technical-problems");
                    var b = GGet("org.gnome.desktop.privacy", "send-software-usage-stats");
                    if (a == null && b == null) return new Status(State.NotInstalled, "GNOME isn't installed");
                    int on = (a == "true" ? 1 : 0) + (b == "true" ? 1 : 0);
                    return on == 0 ? new Status(State.Off, "Both are off") : new Status(on == 2 ? State.Sharing : State.Limited, on + " of 2 are on");
                },
                Ops = () => new List<Op> {
                    new LGSettingsOp("org.gnome.desktop.privacy", "report-technical-problems", "false"),
                    new LGSettingsOp("org.gnome.desktop.privacy", "send-software-usage-stats", "false"),
                }
            });

            // ---------------------------------------------------------------- desktop & network
            L.Add(new SettingDef
            {
                Id = "nm-connectivity", Group = G3, Recommended = false, Uri = "cmd:gnome-control-center privacy", UriLabel = "Open Settings",
                Title = "Network connectivity checking",
                Shares = "NetworkManager regularly fetches a small page (for example connectivity-check.ubuntu.com or fedoraproject.org/static/hotspot.txt) to detect Wi-Fi login pages. Your distribution sees your IP address and how often you're online.",
                HowTo = "Settings > Privacy > Connectivity Checking > Off.",
                Note = "Hotel and airport Wi-Fi login pages won't open on their own.",
                Check = () =>
                {
                    if (!Sh.Has("busctl")) return new Status(State.NotInstalled, "NetworkManager not found");
                    var o = Sh.Out("busctl", "get-property org.freedesktop.NetworkManager /org/freedesktop/NetworkManager org.freedesktop.NetworkManager ConnectivityCheckEnabled");
                    if (o == null) return new Status(State.NotInstalled, "NetworkManager not running");
                    return o.Contains("true") ? new Status(State.Sharing, "On") : new Status(State.Off, "Off");
                },
                Ops = () => new List<Op> {
                    new LCmdOp(true, "NetworkManager: ConnectivityCheckEnabled = false", () => {
                        var o = Sh.Out("busctl", "get-property org.freedesktop.NetworkManager /org/freedesktop/NetworkManager org.freedesktop.NetworkManager ConnectivityCheckEnabled") ?? "";
                        const string set = "busctl set-property org.freedesktop.NetworkManager /org/freedesktop/NetworkManager org.freedesktop.NetworkManager ConnectivityCheckEnabled b ";
                        return o.Contains("true") ? new[] { set + "false", set + "true" } : null;
                    })
                }
            });
            L.Add(new SettingDef
            {
                Id = "location", Group = G3, Recommended = false, Uri = "cmd:gnome-control-center location", UriLabel = "Open Settings",
                Title = "Location services",
                Shares = "GeoClue works out your location by sending nearby Wi-Fi networks and your IP address to an online location service (BeaconDB or Google, depending on the distribution). Apps you allow can then use it.",
                HowTo = "Settings > Privacy > Location Services > Off.",
                Note = "Weather, Maps, Night Light's sunset timing and automatic time zone lose your location.",
                Check = () =>
                {
                    var v = GGet("org.gnome.system.location", "enabled");
                    if (v == null) return new Status(State.NotInstalled, "GNOME location settings not found");
                    return v == "true" ? new Status(State.Sharing, "Location services are on") : new Status(State.Off, "Off");
                },
                Ops = () => new List<Op> { new LGSettingsOp("org.gnome.system.location", "enabled", "false") }
            });
            L.Add(new SettingDef
            {
                Id = "kde-feedback", Group = G3, Recommended = false, Uri = "cmd:systemsettings kcm_feedback", UriLabel = "Open Settings",
                Title = "KDE Plasma user feedback",
                Shares = "Plasma can send anonymous usage statistics (screens, apps used, Plasma version and similar) to KDE. It's off unless you turn it on.",
                HowTo = "System Settings > Privacy > User Feedback: choose \"Disabled\".",
                Check = () =>
                {
                    var de = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").ToUpperInvariant();
                    if (!de.Contains("KDE") && !Sh.Has("plasmashell")) return new Status(State.NotInstalled, "KDE Plasma isn't installed");
                    var t = Sh.ReadFile(Path.Combine(Config, "PlasmaUserFeedback")) ?? "";
                    var m = Regex.Match(t, "FeedbackLevel\\s*=\\s*(\\d+)");
                    if (!m.Success || m.Groups[1].Value == "0") return new Status(State.Off, "Disabled (KDE's default)");
                    return new Status(State.Sharing, "Feedback level " + m.Groups[1].Value);
                },
                Ops = () => new List<Op> { new LFileOp(Path.Combine(Config, "PlasmaUserFeedback"), false, "FeedbackLevel=0 in ~/.config/PlasmaUserFeedback", c => SetIni(c, "Global", "FeedbackLevel", "0")) }
            });

            // ---------------------------------------------------------------- apps
            L.Add(new SettingDef
            {
                Id = "firefox", Group = GA, IsApp = true, Recommended = true, Uri = "app:firefox|about:preferences#privacy", UriLabel = "Open in browser",
                Title = "Mozilla Firefox",
                Shares = "Technical and interaction data (telemetry) and Firefox Studies experiments, sent with a random client ID.",
                HowTo = "Settings > Privacy & Security > Firefox Data Collection and Use: untick everything.",
                Note = "Applies to the Firefox package and the Snap. Flatpak Firefox doesn't read system policies.",
                Check = () =>
                {
                    if (!Sh.Has("firefox") && !AnyExists("/usr/lib/firefox", "/usr/lib64/firefox", "/snap/firefox")) return new Status(State.NotInstalled, "Not installed");
                    var t = Sh.ReadFile("/etc/firefox/policies/policies.json") ?? "";
                    bool a = Regex.IsMatch(t, "\"DisableTelemetry\"\\s*:\\s*true"), b = Regex.IsMatch(t, "\"DisableFirefoxStudies\"\\s*:\\s*true");
                    if (a && b) return new Status(State.Off, "Telemetry and studies are off");
                    if (a || b) return new Status(State.Limited, "Partly restricted");
                    return new Status(State.Sharing, "Firefox defaults: telemetry is on");
                },
                Ops = () => new List<Op> { new LFileOp("/etc/firefox/policies/policies.json", true, "Add DisableTelemetry and DisableFirefoxStudies to /etc/firefox/policies/policies.json", MergeFirefoxPolicies) }
            });
            AddChromium(L, "chrome", "Google Chrome", "/etc/opt/chrome/policies/managed/telemetry-radar.json", new[] { "/opt/google/chrome" }, "app:google-chrome|chrome://settings/syncSetup", null);
            AddChromium(L, "chromium", "Chromium", "/etc/chromium/policies/managed/telemetry-radar.json", new[] { "/usr/lib/chromium", "/usr/lib/chromium-browser", "/usr/lib64/chromium-browser", "/snap/chromium" }, "app:chromium|chrome://settings/syncSetup",
                "/etc/chromium-browser/policies/managed/telemetry-radar.json");
            AddChromium(L, "edge", "Microsoft Edge", "/etc/opt/edge/policies/managed/telemetry-radar.json", new[] { "/opt/microsoft/msedge" }, "app:microsoft-edge|edge://settings/privacy", null);
            L.Add(new SettingDef
            {
                Id = "brave", Group = GA, IsApp = true, Recommended = true, Uri = "app:brave-browser|brave://settings/privacy", UriLabel = "Open in browser",
                Title = "Brave",
                Shares = "Brave's privacy-preserving product analytics (P3A), daily usage pings and crash reports.",
                HowTo = "brave://settings/privacy: turn off \"Help improve Brave's features with privacy-preserving product analytics\" and \"Automatically send daily usage ping to Brave\".",
                Check = () =>
                {
                    if (!AnyExists("/opt/brave.com", "/snap/brave")) return new Status(State.NotInstalled, "Not installed");
                    return PolicyStatus("/etc/brave/policies/managed/telemetry-radar.json", new[] { "BraveP3AEnabled", "BraveStatsPingEnabled" }) ?? new Status(State.Sharing, "Brave defaults");
                },
                Ops = () => new List<Op> { new LFileOp("/etc/brave/policies/managed/telemetry-radar.json", true, "Write Brave policy file (P3A, stats ping, metrics off)",
                    c => ChromiumPolicy(new Dictionary<string, object> { { "BraveP3AEnabled", false }, { "BraveStatsPingEnabled", false }, { "MetricsReportingEnabled", false } })) }
            });
            string vs = Path.Combine(Config, "Code", "User", "settings.json");
            L.Add(new SettingDef
            {
                Id = "vscode", Group = GA, IsApp = true, Recommended = true,
                Title = "Visual Studio Code",
                Shares = "Usage data, errors and crash reports from the editor. Extensions may send their own telemetry, and most of them respect this setting.",
                HowTo = "File > Preferences > Settings, search for \"telemetry\" and set Telemetry Level to \"off\".",
                Check = () =>
                {
                    if (!Sh.Has("code") && !Directory.Exists(Path.Combine(Config, "Code"))) return new Status(State.NotInstalled, "Not installed");
                    var t = Sh.ReadFile(vs) ?? "";
                    return Regex.IsMatch(t, "\"telemetry\\.telemetryLevel\"\\s*:\\s*\"off\"") ? new Status(State.Off, "telemetry.telemetryLevel is \"off\"") : new Status(State.Sharing, "Telemetry is on (default)");
                },
                Ops = () => new List<Op> { new LFileOp(vs, false, "Set \"telemetry.telemetryLevel\": \"off\" in " + vs, Defs.SetVsCodeTelemetryOff) }
            });
            AddEnv(L, "dotnet", ".NET SDK command line", "DOTNET_CLI_TELEMETRY_OPTOUT",
                "Each \"dotnet\" command you run (command name, SDK version, OS) together with a hashed machine ID.",
                () => Sh.Has("dotnet") || AnyExists("/usr/share/dotnet", "/usr/lib/dotnet", "/usr/lib64/dotnet", Path.Combine(Home, ".dotnet")));
            AddEnv(L, "pwsh", "PowerShell 7", "POWERSHELL_TELEMETRY_OPTOUT",
                "A start-up event with the PowerShell version, OS and how it was launched.",
                () => Sh.Has("pwsh") || AnyExists("/opt/microsoft/powershell"));
            return L;
        }

        static void AddChromium(List<SettingDef> L, string id, string title, string file, string[] installDirs, string uri, string altFile)
        {
            var keys = new[] { "MetricsReportingEnabled", "UrlKeyedAnonymizedDataCollectionEnabled", "PrivacySandboxAdTopicsEnabled" };
            Func<string, string> content = c => ChromiumPolicy(new Dictionary<string, object> {
                { "MetricsReportingEnabled", false }, { "UrlKeyedAnonymizedDataCollectionEnabled", false },
                { "PrivacySandboxAdTopicsEnabled", false }, { "PrivacySandboxSiteEnabledAdsEnabled", false },
                { "PrivacySandboxAdMeasurementEnabled", false }, { "PrivacySandboxPromptEnabled", false },
                { "UserFeedbackAllowed", false } });
            L.Add(new SettingDef
            {
                Id = id, Group = "Installed apps", IsApp = true, Recommended = true, Uri = uri, UriLabel = "Open in browser",
                Title = title,
                Shares = "Usage statistics and crash reports, the addresses of pages you visit (\"Make searches and browsing better\"), and Privacy Sandbox ad topics and measurement used for interest-based ads.",
                HowTo = "In the browser's settings, under \"Sync and services\" (or \"Privacy\"), turn off usage statistics / \"Help improve...\" and \"Make searches and browsing better\". Under Ad privacy, turn off ad topics and ad measurement.",
                Note = "The browser will say \"Managed by your organisation\". That's how policy settings are displayed.",
                Check = () =>
                {
                    if (!installDirs.Any(d => Directory.Exists(d))) return new Status(State.NotInstalled, "Not installed");
                    return PolicyStatus(file, keys) ?? (altFile != null ? PolicyStatus(altFile, keys) : null) ?? new Status(State.Sharing, "Browser defaults (depends on what you chose at first run)");
                },
                Ops = () =>
                {
                    var l = new List<Op> { new LFileOp(file, true, "Write policy file " + file, content) };
                    if (altFile != null) l.Add(new LFileOp(altFile, true, "Write policy file " + altFile, content));
                    return l;
                }
            });
        }

        static void AddEnv(List<SettingDef> L, string id, string title, string var, string shares, Func<bool> installed)
        {
            string file = Path.Combine(Config, "environment.d", "90-telemetry-radar-" + id + ".conf");
            L.Add(new SettingDef
            {
                Id = id, Group = "Installed apps", IsApp = true, Recommended = true,
                Title = title, Shares = shares,
                HowTo = "Add \"export " + var + "=1\" to your ~/.profile (or ~/.bashrc), then log out and back in.",
                Note = "Takes effect after you log out and back in.",
                Check = () =>
                {
                    if (!installed()) return new Status(State.NotInstalled, "Not installed");
                    var v = Environment.GetEnvironmentVariable(var);
                    if (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || File.Exists(file)) return new Status(State.Off, "Opted out");
                    return new Status(State.Sharing, "Telemetry is on (default)");
                },
                Ops = () => new List<Op> { new LFileOp(file, false, "Write " + file + " with " + var + "=1", c => var + "=1\n") }
            });
        }
    }

    // ===================================================================== Linux backend
    public class LinuxBackend : IBackend
    {
        readonly BackupStore store = new BackupStore();
        public OsInfo Os { get; private set; }
        public List<SettingDef> Defs { get; private set; }
        public bool IsDemo { get { return false; } }
        public bool CanBlock { get { return false; } }

        public LinuxBackend() { Os = OsInfo.ReadLinux(); Defs = LinuxDefs.All(); }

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

        public bool NeedsRoot(SettingDef d) { return d.Ops != null && d.Ops().OfType<LOp>().Any(o => o.Root); }

        public ActionResult Apply(SettingDef d)
        {
            if (d.Ops == null) return new ActionResult(false, "This one has to be changed by hand.");
            var ops = d.Ops().OfType<LOp>().ToList();
            var states = new List<OpState>();
            var userScript = new StringBuilder("set +e\n");
            var rootScript = new StringBuilder("set +e\n");
            int nUser = 0, nRoot = 0;
            var errors = new List<string>();
            foreach (var op in ops)
            {
                string apply, restore;
                try { op.Prepare(out apply, out restore); }
                catch (Exception ex) { errors.Add(op.Label + ": " + ex.Message); continue; }
                if (string.IsNullOrEmpty(apply)) continue;
                states.Add(new OpState { Kind = "lsh", Name = op.Root ? "root" : "user", Path = op.Label, Value = restore });
                (op.Root ? rootScript : userScript).Append(apply).Append("\n");
                if (op.Root) nRoot++; else nUser++;
            }
            if (nUser + nRoot == 0)
                return errors.Count > 0 ? new ActionResult(false, errors[0]) : new ActionResult(true, d.Title + " is already off");
            store.Put(d.Id, states);
            string o;
            if (nUser > 0 && Sh.Script(userScript.ToString(), false, out o) != 0) errors.Add(o.Trim());
            if (nRoot > 0)
            {
                int rc = Sh.Script(rootScript.ToString(), true, out o);
                if (rc == 126 || rc == 127)
                {
                    if (nUser == 0) store.Remove(d.Id);
                    return new ActionResult(false, "Administrator password was not given, so nothing was changed for the system-wide part.");
                }
                if (rc != 0) errors.Add(o.Trim());
            }
            if (errors.Count == 0) return new ActionResult(true, "Turned off: " + d.Title);
            return new ActionResult(true, d.Title + ": applied with warnings: " + errors[0]);
        }

        public ActionResult Undo(SettingDef d)
        {
            var states = store.Get(d.Id);
            if (states == null) return new ActionResult(false, "There's no backup for this setting.");
            var user = new StringBuilder("set +e\n");
            var root = new StringBuilder("set +e\n");
            int nu = 0, nr = 0;
            for (int i = states.Count - 1; i >= 0; i--)
            {
                var s = states[i];
                if (string.IsNullOrEmpty(s.Value)) continue;
                if (s.Name == "root") { root.Append(s.Value).Append("\n"); nr++; } else { user.Append(s.Value).Append("\n"); nu++; }
            }
            string o;
            if (nr > 0)
            {
                int rc = Sh.Script(root.ToString(), true, out o);
                if (rc == 126 || rc == 127) return new ActionResult(false, "Administrator password was not given, so nothing was restored.");
            }
            if (nu > 0) Sh.Script(user.ToString(), false, out o);
            store.Remove(d.Id);
            return new ActionResult(true, "Restored: " + d.Title);
        }

        public HashSet<string> BlockedApps() { return new HashSet<string>(); }
        public ActionResult Block(AppEntry a) { return new ActionResult(false, "Blocking single apps isn't available on Linux."); }
        public ActionResult Unblock(AppEntry a) { return new ActionResult(false, "Blocking single apps isn't available on Linux."); }

        public void Open(string uri)
        {
            try
            {
                if (uri.StartsWith("cmd:"))
                {
                    var parts = uri.Substring(4).Split(new[] { ' ' }, 2);
                    Process.Start(new ProcessStartInfo(parts[0], parts.Length > 1 ? parts[1] : "") { UseShellExecute = false });
                }
                else if (uri.StartsWith("app:"))
                {
                    var parts = uri.Substring(4).Split('|');
                    Process.Start(new ProcessStartInfo(parts[0], parts.Length > 1 ? Sh.DQ(parts[1]) : "") { UseShellExecute = false });
                }
                else Process.Start(new ProcessStartInfo("xdg-open", Sh.DQ(uri)) { UseShellExecute = false });
            }
            catch { }
        }

        public void OpenFileLocation(string path)
        {
            try
            {
                var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                Process.Start(new ProcessStartInfo("xdg-open", Sh.DQ(dir)) { UseShellExecute = false });
            }
            catch { }
        }
    }
}
