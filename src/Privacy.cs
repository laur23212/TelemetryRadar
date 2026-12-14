using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace TelemetryRadar
{
    public enum State { Sharing, Limited, Off, Manual, NotInstalled, Unknown }

    public class Status
    {
        public State State;
        public string Detail;
        public Status(State s, string d) { State = s; Detail = d; }
    }

    public class SettingDef
    {
        public string Id, Group, Title, Shares, HowTo, Note, Uri, UriLabel;
        public bool Recommended, IsApp;
        public Func<Status> Check;
        public Func<List<Op>> Ops;
        public bool CanFix { get { return Ops != null; } }
    }

    // ===================================================================== registry helpers
    public static class Reg
    {
        public static RegistryKey Root(string hive)
        {
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            switch (hive)
            {
                case "HKLM": return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                case "HKU": return RegistryKey.OpenBaseKey(RegistryHive.Users, view);
                default: return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
            }
        }

        public static object Get(string hive, string path, string name)
        {
            try
            {
                using (var r = Root(hive))
                using (var k = r.OpenSubKey(path))
                    return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            }
            catch { return null; }
        }

        public static int? Int(string hive, string path, string name)
        {
            var v = Get(hive, path, name);
            if (v == null) return null;
            if (v is int) return (int)v;
            if (v is long) return (int)(long)v;
            int i;
            if (int.TryParse(v.ToString(), out i)) return i;
            return null;
        }

        public static string Str(string hive, string path, string name)
        {
            var v = Get(hive, path, name);
            return v == null ? null : v.ToString();
        }

        public static bool KeyExists(string hive, string path)
        {
            try
            {
                using (var r = Root(hive))
                using (var k = r.OpenSubKey(path))
                    return k != null;
            }
            catch { return false; }
        }
    }

    // ===================================================================== operations (all reversible)
    public class OpState
    {
        public string Kind { get; set; }
        public string Hive { get; set; }
        public string Path { get; set; }
        public string Name { get; set; }
        public string ValueKind { get; set; }
        public string Value { get; set; }
        public bool Existed { get; set; }
    }

    public abstract class Op
    {
        public abstract OpState Capture();
        public abstract void Apply();
        public abstract string Describe();

        public static void Restore(OpState s)
        {
            switch (s.Kind)
            {
                case "reg": RegOp.RestoreState(s); break;
                case "svc": ServiceOp.RestoreState(s); break;
                case "task": TaskOp.RestoreState(s); break;
                case "env": EnvOp.RestoreState(s); break;
                case "file": FileOp.RestoreState(s); break;
            }
        }
    }

    public class RegOp : Op
    {
        public string Hive, Path, Name;
        public RegistryValueKind Kind;
        public object Value;

        public RegOp(string hive, string path, string name, int dword) { Hive = hive; Path = path; Name = name; Kind = RegistryValueKind.DWord; Value = dword; }
        public RegOp(string hive, string path, string name, string str) { Hive = hive; Path = path; Name = name; Kind = RegistryValueKind.String; Value = str; }

        protected string KindTag = "reg";

        public override OpState Capture()
        {
            var s = new OpState { Kind = KindTag, Hive = Hive, Path = Path, Name = Name };
            try
            {
                using (var r = Reg.Root(Hive))
                using (var k = r.OpenSubKey(Path))
                {
                    if (k != null && k.GetValueNames().Contains(Name, StringComparer.OrdinalIgnoreCase))
                    {
                        var kind = k.GetValueKind(Name);
                        var v = k.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        s.Existed = true;
                        s.ValueKind = kind.ToString();
                        if (kind == RegistryValueKind.Binary) s.Value = Convert.ToBase64String((byte[])v);
                        else if (kind == RegistryValueKind.MultiString) s.Value = string.Join("\u0001", (string[])v);
                        else s.Value = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
            }
            catch { }
            return s;
        }

        public override void Apply()
        {
            using (var r = Reg.Root(Hive))
            using (var k = r.CreateSubKey(Path))
                k.SetValue(Name, Value, Kind);
        }

        public override string Describe()
        {
            return Hive + "\\" + Path + "\\" + Name + " = " + Value;
        }

        public static void RestoreState(OpState s)
        {
            using (var r = Reg.Root(s.Hive))
            {
                if (!s.Existed)
                {
                    using (var k = r.OpenSubKey(s.Path, true))
                        if (k != null) k.DeleteValue(s.Name, false);
                    return;
                }
                var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), s.ValueKind);
                object v;
                switch (kind)
                {
                    case RegistryValueKind.DWord: v = unchecked((int)Convert.ToInt64(s.Value)); break;
                    case RegistryValueKind.QWord: v = Convert.ToInt64(s.Value); break;
                    case RegistryValueKind.Binary: v = Convert.FromBase64String(s.Value); break;
                    case RegistryValueKind.MultiString: v = s.Value.Split('\u0001'); break;
                    default: v = s.Value; break;
                }
                using (var k = r.CreateSubKey(s.Path))
                    k.SetValue(s.Name, v, kind);
            }
        }
    }

    public class ServiceOp : RegOp
    {
        public string Service;
        public ServiceOp(string service, int start) : base("HKLM", @"SYSTEM\CurrentControlSet\Services\" + service, "Start", start)
        {
            Service = service;
            KindTag = "svc";
        }

        public override void Apply()
        {
            if (!Reg.KeyExists("HKLM", Path)) return;
            base.Apply();
            if ((int)Value == 4)
            {
                try
                {
                    using (var sc = new ServiceController(Service))
                        if (sc.Status != ServiceControllerStatus.Stopped && sc.CanStop) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8)); }
                }
                catch { }
            }
        }

        public override string Describe() { return "Service " + Service + ": startup type = Disabled"; }

        public static new void RestoreState(OpState s)
        {
            if (!s.Existed) return;
            RegOp.RestoreState(s);
            if (s.Value != "4")
            {
                try
                {
                    var name = s.Path.Substring(s.Path.LastIndexOf('\\') + 1);
                    using (var sc = new ServiceController(name))
                        if (sc.Status == ServiceControllerStatus.Stopped && s.Value == "2") sc.Start();
                }
                catch { }
            }
        }
    }

    public class TaskOp : Op
    {
        public string TaskPath;
        public TaskOp(string path) { TaskPath = path; }

        static dynamic GetTask(string path)
        {
            var t = Type.GetTypeFromProgID("Schedule.Service");
            dynamic svc = Activator.CreateInstance(t);
            svc.Connect();
            int i = path.LastIndexOf('\\');
            string folder = i <= 0 ? "\\" : path.Substring(0, i);
            string name = path.Substring(i + 1);
            dynamic f = svc.GetFolder(folder);
            return f.GetTask(name);
        }

        /// <summary>null if the task doesn't exist.</summary>
        public static bool? IsEnabled(string path)
        {
            try { dynamic t = GetTask(path); return (bool)t.Enabled; }
            catch { return null; }
        }

        public override OpState Capture()
        {
            var en = IsEnabled(TaskPath);
            return new OpState { Kind = "task", Path = TaskPath, Existed = en.HasValue, Value = en == true ? "1" : "0" };
        }

        public override void Apply()
        {
            if (IsEnabled(TaskPath) == null) return;
            dynamic t = GetTask(TaskPath);
            t.Enabled = false;
        }

        public override string Describe() { return "Scheduled task " + TaskPath + ": disabled"; }

        public static void RestoreState(OpState s)
        {
            if (!s.Existed) return;
            dynamic t = GetTask(s.Path);
            t.Enabled = s.Value == "1";
        }
    }

    public class EnvOp : Op
    {
        public string Name, Value;
        public EnvOp(string name, string value) { Name = name; Value = value; }

        public override OpState Capture()
        {
            var v = Environment.GetEnvironmentVariable(Name, EnvironmentVariableTarget.User);
            return new OpState { Kind = "env", Name = Name, Existed = v != null, Value = v };
        }

        public override void Apply() { Environment.SetEnvironmentVariable(Name, Value, EnvironmentVariableTarget.User); }
        public override string Describe() { return "User environment variable " + Name + " = " + Value; }

        public static void RestoreState(OpState s)
        {
            Environment.SetEnvironmentVariable(s.Name, s.Existed ? s.Value : null, EnvironmentVariableTarget.User);
        }
    }

    public class FileOp : Op
    {
        public string FilePath;
        public Func<string, string> Transform;
        public string Label;
        public FileOp(string path, string label, Func<string, string> transform) { FilePath = path; Label = label; Transform = transform; }

        public override OpState Capture()
        {
            bool ex = File.Exists(FilePath);
            return new OpState { Kind = "file", Path = FilePath, Existed = ex, Value = ex ? File.ReadAllText(FilePath) : null };
        }

        public override void Apply()
        {
            string cur = File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, Transform(cur), new UTF8Encoding(false));
        }

        public override string Describe() { return Label; }

        public static void RestoreState(OpState s)
        {
            if (s.Existed) File.WriteAllText(s.Path, s.Value, new UTF8Encoding(false));
            else if (File.Exists(s.Path)) File.Delete(s.Path);
        }
    }

    // ===================================================================== backups
    public class BackupStore
    {
        readonly string file;
        Dictionary<string, List<OpState>> data = new Dictionary<string, List<OpState>>();

        public BackupStore()
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelemetryRadar");
            Directory.CreateDirectory(dir);
            file = System.IO.Path.Combine(dir, "backups.json");
            try
            {
                if (File.Exists(file))
                    data = new JavaScriptSerializer().Deserialize<Dictionary<string, List<OpState>>>(File.ReadAllText(file)) ?? data;
            }
            catch { }
        }

        public string FilePath { get { return file; } }
        public bool Has(string id) { lock (data) return data.ContainsKey(id); }
        public List<OpState> Get(string id) { lock (data) { List<OpState> l; return data.TryGetValue(id, out l) ? l : null; } }

        public void Put(string id, List<OpState> ops)
        {
            lock (data) { if (!data.ContainsKey(id)) data[id] = ops; Save(); }
        }

        public void Remove(string id) { lock (data) { data.Remove(id); Save(); } }

        void Save()
        {
            try { File.WriteAllText(file, new JavaScriptSerializer().Serialize(data)); } catch { }
        }
    }

    // ===================================================================== setting definitions
    public static class Defs
    {
        const string DC = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
        const string DCUI = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection";
        const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string ADV = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string SYS = @"SOFTWARE\Policies\Microsoft\Windows\System";

        public static readonly string[] TelemetryTasks = {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Application Experience\MareBackup",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask",
            @"\Microsoft\Windows\Autochk\Proxy",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
            @"\Microsoft\Windows\Device Information\Device",
            @"\Microsoft\Windows\Device Information\Device User",
        };

        static readonly string[] SuggestionValues = {
            "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-338387Enabled",
            "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled", "SubscribedContent-310093Enabled",
            "SystemPaneSuggestionsEnabled", "SilentInstalledAppsEnabled", "SoftLandingEnabled"
        };

        public static bool IsEnterpriseLike
        {
            get
            {
                var ed = (Reg.Str("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") ?? "").ToLowerInvariant();
                return ed.Contains("enterprise") || ed.Contains("education") || ed.Contains("server") || ed.Contains("iot");
            }
        }

        static string PF { get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } }
        static string PF86 { get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86); } }
        static string LAD { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        static string AD { get { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }

        static bool AnyExists(params string[] paths) { return paths.Any(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))); }

        static Status ServiceStatus(string svc, string sharingText)
        {
            var start = Reg.Int("HKLM", @"SYSTEM\CurrentControlSet\Services\" + svc, "Start");
            if (start == null) return new Status(State.Off, "Service isn't present on this PC");
            if (start == 4) return new Status(State.Off, "Service is disabled");
            string run = "";
            try { using (var sc = new ServiceController(svc)) run = sc.Status == ServiceControllerStatus.Running ? "running now" : "not running right now"; } catch { }
            string st = start == 2 ? "Starts automatically" : start == 3 ? "Starts on demand" : "Enabled";
            return new Status(start == 3 && sharingText == null ? State.Limited : State.Sharing, st + (run.Length > 0 ? ", " + run : "") + (sharingText != null ? ". " + sharingText : ""));
        }

        static Status Count(int on, int total, string what)
        {
            if (on == 0) return new Status(State.Off, "All " + what + " are off");
            if (on == total) return new Status(State.Sharing, "All " + total + " " + what + " are on");
            return new Status(State.Limited, on + " of " + total + " " + what + " are on");
        }

        public static List<SettingDef> All()
        {
            var L = new List<SettingDef>();
            const string G1 = "Diagnostics & telemetry", G2 = "Ads & suggestions", G3 = "Search, activity & cloud", G4 = "Network & security", GA = "Installed apps";

            // ---------------------------------------------------------------- diagnostics
            L.Add(new SettingDef
            {
                Id = "diag-level", Group = G1, Recommended = true, Uri = "ms-settings:privacy-feedback",
                Title = "Diagnostic data level",
                Shares = "Required level: device ID, hardware and OS details, installed apps and drivers, update status, and reliability and crash summaries. Optional level adds detailed app and feature usage, enhanced error reports (which can include memory contents) and Edge browsing-related data.",
                HowTo = "Settings > Privacy & security > Diagnostics & feedback > turn off \"Send optional diagnostic data\". The fix also sets the \"Allow Diagnostic Data\" policy to its lowest level, stops your device name being included, and limits dump and log collection.",
                Note = "Home and Pro can't go lower than \"Required\". To actually stop the uploads there, also turn off the telemetry service below.",
                Check = () =>
                {
                    var v = Reg.Int("HKLM", DC, "AllowTelemetry") ?? Reg.Int("HKLM", DCUI, "AllowTelemetry");
                    if (v == null) return new Status(State.Sharing, "Not configured: Windows default (optional data is often on)");
                    if (v >= 2) return new Status(State.Sharing, "Optional diagnostic data is on");
                    if (v == 1) return new Status(State.Limited, "Required diagnostic data only");
                    return IsEnterpriseLike ? new Status(State.Off, "Security level (minimum)")
                                            : new Status(State.Limited, "Lowest level this edition allows (Required)");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKLM", DC, "AllowTelemetry", 0),
                    new RegOp("HKLM", DCUI, "AllowTelemetry", 0),
                    new RegOp("HKLM", DC, "AllowDeviceNameInTelemetry", 0),
                    new RegOp("HKLM", DC, "LimitDiagnosticLogCollection", 1),
                    new RegOp("HKLM", DC, "LimitDumpCollection", 1),
                    new RegOp("HKLM", DC, "DisableOneSettingsDownloads", 1),
                }
            });
            L.Add(new SettingDef
            {
                Id = "diagtrack", Group = G1, Recommended = true, Uri = "services.msc",
                Title = "Telemetry service (DiagTrack)",
                Shares = "\"Connected User Experiences and Telemetry\" is the Windows service that packages diagnostic events and uploads them to v10.events.data.microsoft.com and similar servers.",
                HowTo = "Press Win+R, type services.msc, open \"Connected User Experiences and Telemetry\", set Startup type to Disabled and click Stop.",
                Note = "Windows Update keeps working. Windows Insider builds and some troubleshooters need this service.",
                Check = () => ServiceStatus("DiagTrack", "Uploads diagnostic data"),
                Ops = () => new List<Op> { new ServiceOp("DiagTrack", 4) }
            });
            L.Add(new SettingDef
            {
                Id = "dmwappush", Group = G1, Recommended = true, Uri = "services.msc",
                Title = "WAP Push routing service",
                Shares = "\"Device Management WAP Push message Routing Service\" (dmwappushservice) routes messages for device management and diagnostic data collection.",
                HowTo = "services.msc > \"Device Management Wireless Application Protocol (WAP) Push message Routing Service\" > Startup type: Disabled.",
                Note = "Leave this on if your PC is managed by a work or school account (Intune/MDM).",
                Check = () => ServiceStatus("dmwappushservice", null),
                Ops = () => new List<Op> { new ServiceOp("dmwappushservice", 4) }
            });
            L.Add(new SettingDef
            {
                Id = "tasks", Group = G1, Recommended = true, Uri = "taskschd.msc",
                Title = "Telemetry scheduled tasks",
                Shares = "Background tasks such as Microsoft Compatibility Appraiser (CompatTelRunner.exe), Device Census and the Customer Experience Improvement Program. They inventory your apps, drivers, disks and USB devices and queue the results for upload.",
                HowTo = "Open Task Scheduler and go to Task Scheduler Library > Microsoft > Windows. Disable the tasks under Application Experience, Customer Experience Improvement Program, Device Information, Feedback > Siuf, Autochk (Proxy) and DiskDiagnostic.",
                Note = "Windows may take longer to offer you feature upgrades (such as a new Windows 11 version), because it uses the compatibility data to decide.",
                Check = () =>
                {
                    int total = 0, on = 0;
                    foreach (var t in TelemetryTasks)
                    {
                        var e = TaskOp.IsEnabled(t);
                        if (e == null) continue;
                        total++;
                        if (e == true) on++;
                    }
                    if (total == 0) return new Status(State.Off, "None of these tasks exist on this PC");
                    return Count(on, total, "tasks");
                },
                Ops = () => TelemetryTasks.Select(t => (Op)new TaskOp(t)).ToList()
            });
            L.Add(new SettingDef
            {
                Id = "wer", Group = G1, Recommended = true,
                Title = "Windows Error Reporting",
                Shares = "When an app, driver or Windows crashes or hangs, a report is sent with the app and module names, versions and error codes. It can also include a memory dump, which may contain fragments of open documents or web pages.",
                HowTo = "There's no switch for this in Settings. Set the \"Disable Windows Error Reporting\" policy (gpedit.msc > Computer Configuration > Administrative Templates > Windows Components > Windows Error Reporting), or let Telemetry Radar set it.",
                Note = "Microsoft and app makers won't see your crashes, so you won't get suggested fixes for them.",
                Check = () =>
                {
                    if (Reg.Int("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled") == 1 ||
                        Reg.Int("HKLM", @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled") == 1)
                        return new Status(State.Off, "Error reporting is disabled");
                    return new Status(State.Sharing, "Crash reports are sent automatically");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1),
                    new RegOp("HKLM", @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1),
                    new TaskOp(@"\Microsoft\Windows\Windows Error Reporting\QueueReporting"),
                }
            });
            L.Add(new SettingDef
            {
                Id = "tailored", Group = G1, Recommended = true, Uri = "ms-settings:privacy-feedback",
                Title = "Tailored experiences",
                Shares = "Lets Microsoft use your diagnostic data to personalise tips, ads and recommendations in Windows and other Microsoft products.",
                HowTo = "Settings > Privacy & security > Diagnostics & feedback > Tailored experiences > Off.",
                Check = () =>
                {
                    if (Reg.Int("HKCU", @"Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData") == 1 ||
                        Reg.Int("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled") == 0)
                        return new Status(State.Off, "Off");
                    return new Status(State.Sharing, "On: diagnostic data is used for personalisation");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                    new RegOp("HKCU", @"Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1),
                }
            });
            L.Add(new SettingDef
            {
                Id = "feedback", Group = G1, Recommended = true, Uri = "ms-settings:privacy-feedback",
                Title = "Feedback requests",
                Shares = "Windows occasionally pops up surveys. Your answers, plus diagnostic context, are sent to Microsoft.",
                HowTo = "Settings > Privacy & security > Diagnostics & feedback > Feedback frequency > Never.",
                Check = () =>
                {
                    if (Reg.Int("HKLM", DC, "DoNotShowFeedbackNotifications") == 1 || Reg.Int("HKCU", @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod") == 0)
                        return new Status(State.Off, "Never");
                    return new Status(State.Limited, "Windows decides how often to ask");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
                    new RegOp("HKLM", DC, "DoNotShowFeedbackNotifications", 1),
                }
            });

            // ---------------------------------------------------------------- ads
            L.Add(new SettingDef
            {
                Id = "adid", Group = G2, Recommended = true, Uri = "ms-settings:privacy-general",
                Title = "Advertising ID",
                Shares = "A unique ID for your Windows account that apps and ad networks can read to track you across apps and show personalised ads.",
                HowTo = "Settings > Privacy & security > General > \"Let apps show me personalised ads by using my advertising ID\" > Off.",
                Check = () =>
                {
                    if (Reg.Int("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy") == 1 ||
                        Reg.Int("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled") == 0)
                        return new Status(State.Off, "Advertising ID is off");
                    return new Status(State.Sharing, "Apps can read your advertising ID");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                    new RegOp("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy", 1),
                }
            });
            L.Add(new SettingDef
            {
                Id = "suggestions", Group = G2, Recommended = true, Uri = "ms-settings:personalization-start",
                Title = "Suggestions & promoted content",
                Shares = "Start menu app suggestions, tips, lock-screen \"fun facts\", Settings suggestions and silently installed promoted apps. These are fetched from arc.msn.com and iris.microsoft.com, and Windows reports back which ones you saw and clicked.",
                HowTo = "Settings > Personalisation > Start: turn off recommendations for tips and shortcuts. Settings > Personalisation > Lock screen: untick \"Get fun facts, tips, tricks...\". Settings > Privacy & security > General: turn off \"Show me suggested content in the Settings app\".",
                Check = () =>
                {
                    int on = 0;
                    foreach (var v in SuggestionValues) if (Reg.Int("HKCU", CDM, v) != 0) on++;
                    return Count(on, SuggestionValues.Length, "suggestion types");
                },
                Ops = () =>
                {
                    var l = SuggestionValues.Select(v => (Op)new RegOp("HKCU", CDM, v, 0)).ToList();
                    l.Add(new RegOp("HKCU", CDM, "RotatingLockScreenOverlayEnabled", 0));
                    l.Add(new RegOp("HKCU", ADV, "Start_IrisRecommendations", 0));
                    l.Add(new RegOp("HKCU", ADV, "ShowSyncProviderNotifications", 0));
                    return l;
                }
            });
            L.Add(new SettingDef
            {
                Id = "widgets", Group = G2, Recommended = false, Uri = "ms-settings:taskbar",
                Title = "Widgets & news feed",
                Shares = "The Widgets board (Win+W) loads the MSN feed: news, weather and ads personalised by your location, language and interests. Your clicks are reported back to MSN.",
                HowTo = "Settings > Personalisation > Taskbar > Widgets > Off. That only hides the button. The fix also applies the \"Allow widgets\" policy so the board can't run.",
                Note = "Takes effect after you sign out or restart.",
                Check = () =>
                {
                    if (Reg.Int("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests") == 0 ||
                        Reg.Int("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds") == 0)
                        return new Status(State.Off, "Widgets are disabled by policy");
                    if (Reg.Int("HKCU", ADV, "TaskbarDa") == 0) return new Status(State.Limited, "Hidden from the taskbar, but Widgets can still run");
                    return new Status(State.Sharing, "Widgets board is on");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKLM", @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
                    new RegOp("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0),
                }
            });
            L.Add(new SettingDef
            {
                Id = "langlist", Group = G2, Recommended = true, Uri = "ms-settings:privacy-general",
                Title = "Language list for websites",
                Shares = "Lets websites read the list of languages you've installed, so they can show local content. It also makes your browser easier to fingerprint.",
                HowTo = "Settings > Privacy & security > General > \"Let websites show me locally relevant content by accessing my language list\" > Off.",
                Check = () => Reg.Int("HKCU", @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut") == 1
                    ? new Status(State.Off, "Off") : new Status(State.Sharing, "Websites can read your language list"),
                Ops = () => new List<Op> { new RegOp("HKCU", @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1) }
            });

            // ---------------------------------------------------------------- search, activity, cloud
            L.Add(new SettingDef
            {
                Id = "websearch", Group = G3, Recommended = true, Uri = "ms-settings:search-permissions",
                Title = "Web results in Start search",
                Shares = "What you type into the Start menu or taskbar search box is sent to Bing to show web results and \"search highlights\", along with your language and approximate location.",
                HowTo = "Windows doesn't have a simple switch for this. The fix applies the \"Turn off display of recent search entries / search box suggestions\" policy and turns off Bing search and search highlights.",
                Note = "Takes effect after you sign out or restart. Start search will only show local results.",
                Check = () =>
                {
                    if (Reg.Int("HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions") == 1)
                        return new Status(State.Off, "Web search in Start is off");
                    if (Reg.Int("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled") == 0)
                        return new Status(State.Limited, "Bing search is off, but Windows 11 may still query the web");
                    return new Status(State.Sharing, "Typed searches go to Bing");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                    new RegOp("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0),
                    new RegOp("HKCU", @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0),
                }
            });
            L.Add(new SettingDef
            {
                Id = "activity", Group = G3, Recommended = true, Uri = "ms-settings:privacy-activityhistory",
                Title = "Activity history",
                Shares = "A timeline of the apps, documents and websites you used and when. If you're signed in with a Microsoft account and sync is allowed, it can be uploaded so you can pick up where you left off on other devices.",
                HowTo = "Settings > Privacy & security > Activity history > turn off \"Store my activity history on this device\", then click \"Clear history\".",
                Check = () =>
                {
                    if (Reg.Int("HKLM", SYS, "PublishUserActivities") == 0) return new Status(State.Off, "Activity history is off");
                    if (Reg.Int("HKLM", SYS, "UploadUserActivities") == 0) return new Status(State.Limited, "Stored on this PC only");
                    return new Status(State.Sharing, "Activity is recorded (and synced if your account allows)");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKLM", SYS, "PublishUserActivities", 0),
                    new RegOp("HKLM", SYS, "UploadUserActivities", 0),
                    new RegOp("HKLM", SYS, "EnableActivityFeed", 0),
                }
            });
            L.Add(new SettingDef
            {
                Id = "inking", Group = G3, Recommended = true, Uri = "ms-settings:privacy-speechtyping",
                Title = "Inking & typing data",
                Shares = "Samples of what you type and handwrite, sent to Microsoft to improve recognition and suggestions. Your contacts and typing history are also used to build a personal dictionary.",
                HowTo = "Settings > Privacy & security > Inking & typing personalisation > Off, and Settings > Privacy & security > Diagnostics & feedback > \"Improve inking and typing\" > Off.",
                Check = () =>
                {
                    var tipc = Reg.Int("HKCU", @"Software\Microsoft\Input\TIPC", "Enabled");
                    var restrict = Reg.Int("HKCU", @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection");
                    if (tipc == 1) return new Status(State.Sharing, "Typing and inking samples are sent to Microsoft");
                    if (tipc == 0 && restrict == 1) return new Status(State.Off, "Off");
                    return new Status(State.Limited, "Personal dictionary is built from your typing");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Microsoft\Input\TIPC", "Enabled", 0),
                    new RegOp("HKCU", @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1),
                    new RegOp("HKCU", @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1),
                    new RegOp("HKCU", @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0),
                    new RegOp("HKCU", @"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0),
                }
            });
            L.Add(new SettingDef
            {
                Id = "speech", Group = G3, Recommended = false, Uri = "ms-settings:privacy-speech",
                Title = "Online speech recognition",
                Shares = "Your voice recordings are sent to Microsoft's cloud to turn speech into text for dictation (Win+H), voice access and other voice features.",
                HowTo = "Settings > Privacy & security > Speech > Online speech recognition > Off.",
                Note = "Dictation (Win+H) needs this to work.",
                Check = () => Reg.Int("HKCU", @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted") == 1
                    ? new Status(State.Sharing, "Voice is sent to the cloud") : new Status(State.Off, "Off"),
                Ops = () => new List<Op> { new RegOp("HKCU", @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0) }
            });
            L.Add(new SettingDef
            {
                Id = "clipboard", Group = G3, Recommended = false, Uri = "ms-settings:clipboard",
                Title = "Clipboard sync across devices",
                Shares = "Everything you copy (text and images) is uploaded through your Microsoft account so it can be pasted on your other devices.",
                HowTo = "Settings > System > Clipboard > \"Clipboard history across your devices\" > Off.",
                Check = () =>
                {
                    if (Reg.Int("HKLM", SYS, "AllowCrossDeviceClipboard") == 0) return new Status(State.Off, "Disabled by policy");
                    return Reg.Int("HKCU", @"Software\Microsoft\Clipboard", "EnableCloudClipboard") == 1
                        ? new Status(State.Sharing, "What you copy is synced to the cloud") : new Status(State.Off, "Off");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Microsoft\Clipboard", "EnableCloudClipboard", 0),
                    new RegOp("HKLM", SYS, "AllowCrossDeviceClipboard", 0),
                }
            });
            L.Add(new SettingDef
            {
                Id = "location", Group = G3, Recommended = false, Uri = "ms-settings:privacy-location",
                Title = "Location services",
                Shares = "Your PC's location, worked out from nearby Wi-Fi networks and your IP address by Microsoft's location service. Apps and Windows features you allow can use it.",
                HowTo = "Settings > Privacy & security > Location > Location services > Off. You can also turn it off per app.",
                Note = "Find My Device, automatic time zone, Weather and Maps lose your location.",
                Check = () =>
                {
                    var v = Reg.Str("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value");
                    return string.Equals(v, "Deny", StringComparison.OrdinalIgnoreCase)
                        ? new Status(State.Off, "Location is off for this PC") : new Status(State.Sharing, "Location is available to Windows and allowed apps");
                },
                Ops = () => new List<Op> { new RegOp("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny") }
            });

            // ---------------------------------------------------------------- network & security
            L.Add(new SettingDef
            {
                Id = "delivery-opt", Group = G4, Recommended = false, Uri = "ms-settings:delivery-optimization",
                Title = "Delivery Optimization (update sharing)",
                Shares = "Your PC can upload pieces of Windows and Store updates to other PCs, on your network or on the internet. This uses your upload bandwidth and exposes your IP address to those peers.",
                HowTo = "Settings > Windows Update > Advanced options > Delivery Optimization > \"Allow downloads from other devices\" > Off.",
                Check = () =>
                {
                    var p = Reg.Int("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode");
                    var u = Reg.Int("HKU", @"S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode");
                    var v = p ?? u;
                    if (v == null) return new Status(State.Limited, "Windows default (usually local network only)");
                    if (v == 3) return new Status(State.Sharing, "Shares updates with PCs on the internet");
                    if (v == 1 || v == 2) return new Status(State.Limited, "Shares updates with PCs on your local network");
                    return new Status(State.Off, "Peer sharing is off");
                },
                Ops = () => new List<Op> { new RegOp("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0) }
            });
            L.Add(new SettingDef
            {
                Id = "defender-samples", Group = G4, Recommended = false, Uri = "windowsdefender://threatsettings",
                Title = "Defender automatic sample submission",
                Shares = "When Microsoft Defender sees a suspicious file, it can upload the file itself to Microsoft for analysis. It asks first if the file is likely to contain personal information.",
                HowTo = "Windows Security > Virus & threat protection > Manage settings > Automatic sample submission > Off. Tamper Protection blocks other apps from changing this, so it has to be done by hand.",
                Note = "This is a security trade-off. Cloud-delivered protection still works when it's off.",
                Check = () =>
                {
                    var v = Reg.Int("HKLM", @"SOFTWARE\Policies\Microsoft\Windows Defender\Spynet", "SubmitSamplesConsent")
                         ?? Reg.Int("HKLM", @"SOFTWARE\Microsoft\Windows Defender\Spynet", "SubmitSamplesConsent");
                    if (v == null) return new Status(State.Manual, "Couldn't be read. Check it in Windows Security");
                    if (v == 2) return new Status(State.Off, "Never sends samples");
                    if (v == 0) return new Status(State.Limited, "Asks before sending");
                    return new Status(State.Sharing, v == 3 ? "Sends all samples automatically" : "Sends safe samples automatically");
                },
                Ops = null
            });

            // ---------------------------------------------------------------- apps
            string edgeExe = Path.Combine(PF86, @"Microsoft\Edge\Application\msedge.exe");
            L.Add(new SettingDef
            {
                Id = "edge", Group = GA, IsApp = true, Recommended = true, Uri = "app:msedge.exe|edge://settings/privacy",
                Title = "Microsoft Edge",
                Shares = "Browser diagnostic data (which can include sites you visit if optional data is on), browsing activity for personalised ads, news and shopping, the shopping assistant's page checks, and feedback. In the EEA, Edge's diagnostic data is set separately from Windows.",
                HowTo = "edge://settings/privacy: turn off \"Optional diagnostic data\", \"Allow Microsoft to save your browsing activity...\" and \"Personalise my web experience\". In edge://settings/appearance, turn off shopping features.",
                Note = "Edge will say \"Managed by your organisation\". That's how Windows displays these policy settings.",
                Check = () =>
                {
                    if (!AnyExists(edgeExe, Path.Combine(PF, @"Microsoft\Edge\Application\msedge.exe"))) return new Status(State.NotInstalled, "Not installed");
                    const string K = @"SOFTWARE\Policies\Microsoft\Edge";
                    int set = 0;
                    if (Reg.Int("HKLM", K, "DiagnosticData") == 0) set++;
                    if (Reg.Int("HKLM", K, "PersonalizationReportingEnabled") == 0) set++;
                    if (Reg.Int("HKLM", K, "EdgeShoppingAssistantEnabled") == 0) set++;
                    if (set == 3) return new Status(State.Off, "Diagnostic data, personalisation and shopping are off");
                    if (set > 0) return new Status(State.Limited, "Partly restricted");
                    return new Status(State.Sharing, "Edge defaults: diagnostic and personalisation data are on");
                },
                Ops = () =>
                {
                    const string K = @"SOFTWARE\Policies\Microsoft\Edge";
                    return new List<Op> {
                        new RegOp("HKLM", K, "DiagnosticData", 0),
                        new RegOp("HKLM", K, "PersonalizationReportingEnabled", 0),
                        new RegOp("HKLM", K, "EdgeShoppingAssistantEnabled", 0),
                        new RegOp("HKLM", K, "UserFeedbackAllowed", 0),
                        new RegOp("HKLM", K, "ShowRecommendationsEnabled", 0),
                        new RegOp("HKLM", K, "SpotlightExperiencesAndRecommendationsEnabled", 0),
                        new RegOp("HKLM", K, "AlternateErrorPagesEnabled", 0),
                        new RegOp("HKLM", K, "ConfigureDoNotTrack", 1),
                    };
                }
            });
            L.Add(new SettingDef
            {
                Id = "chrome", Group = GA, IsApp = true, Recommended = true, Uri = "app:chrome.exe|chrome://settings/syncSetup",
                Title = "Google Chrome",
                Shares = "Usage statistics and crash reports, the addresses of pages you visit (\"Make searches and browsing better\"), and Privacy Sandbox ad topics and measurement used for interest-based ads.",
                HowTo = "chrome://settings/syncSetup: turn off \"Help improve Chrome's features and performance\" and \"Make searches and browsing better\". chrome://settings/adPrivacy: turn off ad topics, site-suggested ads and ad measurement.",
                Note = "Chrome will say \"Managed by your organisation\". That's how policy settings are displayed.",
                Check = () =>
                {
                    if (!AnyExists(Path.Combine(PF, @"Google\Chrome\Application\chrome.exe"), Path.Combine(PF86, @"Google\Chrome\Application\chrome.exe"), Path.Combine(LAD, @"Google\Chrome\Application\chrome.exe")))
                        return new Status(State.NotInstalled, "Not installed");
                    const string K = @"SOFTWARE\Policies\Google\Chrome";
                    int set = 0;
                    if (Reg.Int("HKLM", K, "MetricsReportingEnabled") == 0) set++;
                    if (Reg.Int("HKLM", K, "UrlKeyedAnonymizedDataCollectionEnabled") == 0) set++;
                    if (Reg.Int("HKLM", K, "PrivacySandboxAdTopicsEnabled") == 0) set++;
                    if (set == 3) return new Status(State.Off, "Usage stats, URL collection and ad topics are off");
                    if (set > 0) return new Status(State.Limited, "Partly restricted");
                    return new Status(State.Sharing, "Chrome defaults (depends on what you chose at install)");
                },
                Ops = () =>
                {
                    const string K = @"SOFTWARE\Policies\Google\Chrome";
                    return new List<Op> {
                        new RegOp("HKLM", K, "MetricsReportingEnabled", 0),
                        new RegOp("HKLM", K, "UrlKeyedAnonymizedDataCollectionEnabled", 0),
                        new RegOp("HKLM", K, "PrivacySandboxAdTopicsEnabled", 0),
                        new RegOp("HKLM", K, "PrivacySandboxSiteEnabledAdsEnabled", 0),
                        new RegOp("HKLM", K, "PrivacySandboxAdMeasurementEnabled", 0),
                        new RegOp("HKLM", K, "PrivacySandboxPromptEnabled", 0),
                    };
                }
            });
            L.Add(new SettingDef
            {
                Id = "firefox", Group = GA, IsApp = true, Recommended = true, Uri = "app:firefox.exe|about:preferences#privacy",
                Title = "Mozilla Firefox",
                Shares = "Technical and interaction data (telemetry), Firefox Studies experiments, and the Default Browser Agent, which reports which browser is your default.",
                HowTo = "Settings > Privacy & Security > Firefox Data Collection and Use: untick everything.",
                Check = () =>
                {
                    if (!AnyExists(Path.Combine(PF, @"Mozilla Firefox\firefox.exe"), Path.Combine(PF86, @"Mozilla Firefox\firefox.exe"))) return new Status(State.NotInstalled, "Not installed");
                    const string K = @"SOFTWARE\Policies\Mozilla\Firefox";
                    int set = 0;
                    if (Reg.Int("HKLM", K, "DisableTelemetry") == 1) set++;
                    if (Reg.Int("HKLM", K, "DisableFirefoxStudies") == 1) set++;
                    if (Reg.Int("HKLM", K, "DisableDefaultBrowserAgent") == 1) set++;
                    if (set == 3) return new Status(State.Off, "Telemetry, studies and browser agent are off");
                    if (set > 0) return new Status(State.Limited, "Partly restricted");
                    return new Status(State.Sharing, "Firefox defaults: telemetry is on");
                },
                Ops = () =>
                {
                    const string K = @"SOFTWARE\Policies\Mozilla\Firefox";
                    return new List<Op> {
                        new RegOp("HKLM", K, "DisableTelemetry", 1),
                        new RegOp("HKLM", K, "DisableFirefoxStudies", 1),
                        new RegOp("HKLM", K, "DisableDefaultBrowserAgent", 1),
                    };
                }
            });
            L.Add(new SettingDef
            {
                Id = "office", Group = GA, IsApp = true, Recommended = true,
                Title = "Microsoft 365 / Office",
                Shares = "Required and optional diagnostic data from Word, Excel, Outlook and the other apps (usage, performance, errors), and \"optional connected experiences\" that send your content to online services.",
                HowTo = "In any Office app: File > Account > Account Privacy > Manage Settings. Set diagnostic data to Required only and turn off optional connected experiences.",
                Note = "Online features such as stock images, translation and Designer may be turned off.",
                Check = () =>
                {
                    if (!Reg.KeyExists("HKLM", @"SOFTWARE\Microsoft\Office\ClickToRun\Configuration") && !Reg.KeyExists("HKLM", @"SOFTWARE\Microsoft\Office\16.0"))
                        return new Status(State.NotInstalled, "Not installed");
                    var t = Reg.Int("HKCU", @"Software\Policies\Microsoft\Office\Common\ClientTelemetry", "SendTelemetry");
                    if (t == 3) return new Status(State.Off, "Diagnostic data is off");
                    if (t == 1) return new Status(State.Limited, "Required diagnostic data only");
                    return new Status(State.Sharing, "Office defaults: diagnostic data is on");
                },
                Ops = () => new List<Op> {
                    new RegOp("HKCU", @"Software\Policies\Microsoft\Office\Common\ClientTelemetry", "SendTelemetry", 3),
                    new RegOp("HKCU", @"Software\Policies\Microsoft\Office\Common\ClientTelemetry", "DisableTelemetry", 1),
                    new RegOp("HKCU", @"Software\Policies\Microsoft\Office\16.0\Common\Privacy", "ControllerConnectedServicesEnabled", 2),
                    new TaskOp(@"\Microsoft\Office\OfficeTelemetryAgentLogOn2016"),
                    new TaskOp(@"\Microsoft\Office\OfficeTelemetryAgentFallBack2016"),
                }
            });
            string vsSettings = Path.Combine(AD, @"Code\User\settings.json");
            L.Add(new SettingDef
            {
                Id = "vscode", Group = GA, IsApp = true, Recommended = true,
                Title = "Visual Studio Code",
                Shares = "Usage data, errors and crash reports from the editor. Extensions may send their own telemetry, and most of them respect this setting.",
                HowTo = "File > Preferences > Settings, search for \"telemetry\" and set Telemetry Level to \"off\".",
                Check = () =>
                {
                    if (!AnyExists(Path.Combine(LAD, @"Programs\Microsoft VS Code\Code.exe"), Path.Combine(PF, @"Microsoft VS Code\Code.exe"), Path.Combine(AD, @"Code\User")))
                        return new Status(State.NotInstalled, "Not installed");
                    try
                    {
                        if (File.Exists(vsSettings) && Regex.IsMatch(File.ReadAllText(vsSettings), "\"telemetry\\.telemetryLevel\"\\s*:\\s*\"off\""))
                            return new Status(State.Off, "telemetry.telemetryLevel is \"off\"");
                    }
                    catch { }
                    return new Status(State.Sharing, "Telemetry is on (default)");
                },
                Ops = () => new List<Op> { new FileOp(vsSettings, "Set \"telemetry.telemetryLevel\": \"off\" in " + vsSettings, SetVsCodeTelemetryOff) }
            });
            L.Add(new SettingDef
            {
                Id = "dotnet", Group = GA, IsApp = true, Recommended = true,
                Title = ".NET SDK command line",
                Shares = "Each \"dotnet\" command you run (command name, SDK version, OS) together with a hashed machine ID.",
                HowTo = "Set the user environment variable DOTNET_CLI_TELEMETRY_OPTOUT to 1.",
                Check = () =>
                {
                    if (!AnyExists(Path.Combine(PF, @"dotnet\sdk"))) return new Status(State.NotInstalled, "SDK not installed");
                    var v = Environment.GetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", EnvironmentVariableTarget.User)
                         ?? Environment.GetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", EnvironmentVariableTarget.Machine);
                    return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)
                        ? new Status(State.Off, "Opted out") : new Status(State.Sharing, "Telemetry is on (default)");
                },
                Ops = () => new List<Op> { new EnvOp("DOTNET_CLI_TELEMETRY_OPTOUT", "1") }
            });
            L.Add(new SettingDef
            {
                Id = "pwsh", Group = GA, IsApp = true, Recommended = true,
                Title = "PowerShell 7",
                Shares = "A start-up event with the PowerShell version, OS and how it was launched.",
                HowTo = "Set the environment variable POWERSHELL_TELEMETRY_OPTOUT to 1.",
                Check = () =>
                {
                    if (!AnyExists(Path.Combine(PF, @"PowerShell\7"))) return new Status(State.NotInstalled, "Not installed");
                    var v = Environment.GetEnvironmentVariable("POWERSHELL_TELEMETRY_OPTOUT", EnvironmentVariableTarget.User)
                         ?? Environment.GetEnvironmentVariable("POWERSHELL_TELEMETRY_OPTOUT", EnvironmentVariableTarget.Machine);
                    return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)
                        ? new Status(State.Off, "Opted out") : new Status(State.Sharing, "Telemetry is on (default)");
                },
                Ops = () => new List<Op> { new EnvOp("POWERSHELL_TELEMETRY_OPTOUT", "1") }
            });
            L.Add(new SettingDef
            {
                Id = "nvidia", Group = GA, IsApp = true, Recommended = true,
                Title = "NVIDIA",
                Shares = "Your GPU, driver and system configuration, and app usage. GeForce Experience and the NVIDIA App can also report which games you play and how they perform.",
                HowTo = "NVIDIA App: Settings > Privacy Control, turn off the data-sharing options. Older drivers: disable the \"NVIDIA Telemetry Container\" service in services.msc.",
                Check = () =>
                {
                    if (Reg.KeyExists("HKLM", @"SYSTEM\CurrentControlSet\Services\NvTelemetryContainer"))
                        return ServiceStatus("NvTelemetryContainer", "NVIDIA Telemetry Container");
                    if (AnyExists(Path.Combine(PF, @"NVIDIA Corporation\NVIDIA App"), Path.Combine(PF, @"NVIDIA Corporation\NVIDIA GeForce Experience"), Path.Combine(PF86, @"NVIDIA Corporation\NVIDIA GeForce Experience")))
                        return new Status(State.Manual, "Check the privacy options inside the NVIDIA App");
                    return new Status(State.NotInstalled, "No NVIDIA software found");
                },
                Ops = () => new List<Op> { new ServiceOp("NvTelemetryContainer", 4) }
            });
            return L;
        }

        public static string SetVsCodeTelemetryOff(string content)
        {
            const string line = "\"telemetry.telemetryLevel\": \"off\"";
            if (string.IsNullOrWhiteSpace(content)) return "{\n    " + line + "\n}\n";
            var re = new Regex("\"telemetry\\.telemetryLevel\"\\s*:\\s*\"[^\"]*\"");
            if (re.IsMatch(content)) return re.Replace(content, line, 1);
            int i = content.IndexOf('{');
            if (i < 0) return "{\n    " + line + "\n}\n";
            string rest = content.Substring(i + 1);
            bool empty = Regex.IsMatch(rest, "^\\s*}");
            return content.Substring(0, i + 1) + "\n    " + line + (empty ? "" : ",") + rest;
        }
    }
}
