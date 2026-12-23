using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TelemetryRadar
{
    /// <summary>Plays made-up computers through the real detection engine. Run with ./tests/run.sh</summary>
    static class ComputeTests
    {
        static int failed, passed;
        static void Is(string what, object want, object got)
        {
            if (Equals(want, got)) { passed++; return; }
            failed++;
            Console.WriteLine("FAIL  " + what + ": expected " + want + ", got " + got);
        }

        class Rig
        {
            public DemoComputeSource S;
            public ComputeEngine E;
            public DateTime Now = new DateTime(2026, 1, 1, 12, 0, 0);
            public ComputeSnapshot Last;
            public Rig(bool linux = false, Dictionary<string, string> trust = null)
            {
                S = new DemoComputeSource(linux, true) { Away = t => false };
                if (!linux) { S.Add(700, 600, "services.exe", @"C:\Windows\System32\services.exe", null); S.Add(900, 800, "explorer.exe", @"C:\Windows\explorer.exe", null, null, null, true); }
                else S.Add(1, 0, "systemd", "/usr/lib/systemd/systemd", null);
                E = new ComputeEngine(S, 42, trust);
            }
            public DemoComputeSource.DProc Add(int ppid, string path, string cmd = null, double cpu = 0, bool window = false, bool? signed = true)
            {
                var name = path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
                var p = S.Add(2000 + S.All.Count * 4, ppid, name, path, cmd, null, null, window);
                p.Cpu = (t, a) => cpu; p.Signed = signed;
                return p;
            }
            public Rig Run(int seconds = 90) { for (int i = 0; i < seconds; i += 2) { Last = E.Tick(Now); Now = Now.AddSeconds(2); } return this; }
            public Verdict Of(DemoComputeSource.DProc p) { var a = Last.Apps.FirstOrDefault(x => x.ExePath == p.Path); return a == null ? Verdict.Quiet : a.Verdict; }
            public ComputeApp App(DemoComputeSource.DProc p) { return Last.Apps.FirstOrDefault(x => x.ExePath == p.Path); }
        }

        const string Pool = "xmrig.exe -o stratum+tcp://pool.example:3333 -u wallet";

        static int Main()
        {
            // ---- miners that must be caught
            var r = new Rig();
            var p = r.Add(900, @"C:\Users\a\AppData\Roaming\x\xmrig.exe", Pool, 30, false, false);
            Is("xmrig without a window", Verdict.Danger, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Users\a\AppData\Roaming\x\audio.exe", null, 25, false, false); p.Original = "xmrig.exe";
            Is("renamed xmrig, no window", Verdict.Danger, r.Run().Of(p));

            r = new Rig(); p = r.Add(700, @"C:\Users\a\AppData\Roaming\svchost.exe", null, 25, false, false);
            Is("fake svchost working hard", Verdict.Danger, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Windows\System32\svchost.exe", null, 25);
            Is("real svchost file, started by the wrong program", Verdict.Danger, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Windows\System32\notepad.exe", null, 25);
            Is("notepad without a window working hard", Verdict.Suspicious, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Program Files\App\app.exe", null, 25, false, false);
            r.E.SetConnections(new[] { new ConnInfo { Pid = p.Pid, Host = "gulf.moneroocean.stream", Ip = "1.2.3.4", Port = 443 } });
            Is("unknown program talking to a mining pool", Verdict.Danger, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\ProgramData\Sys\helper.exe", null, 20, false, false);
            Is("unsigned hidden worker in an odd folder", Verdict.Suspicious, r.Run().Of(p));

            r = new Rig(); r.S.Away = t => t > 300 && t < 700; p = r.Add(900, @"C:\ProgramData\Sys\u.exe", null, 0, false, false); p.Cpu = (t, a) => a ? 25 : 0.1;
            Is("behaviour alone is never called a miner", Verdict.Suspicious, r.Run(690).Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Games\Crack\game.exe", null, 2, true, false);
            var kid = r.Add(p.Pid, @"C:\Users\a\AppData\Local\Temp\xmrig.exe", Pool, 40, false, false);
            Is("hidden miner started by a visible game", Verdict.Danger, r.Run().Of(kid));

            r = new Rig(); p = r.Add(900, @"C:\ProgramData\Sys\gpuhelper.exe", null, 0, false, false); p.Gpu = (t, a) => 90;
            Is("hidden graphics card worker", Verdict.Suspicious, r.Run().Of(p));

            // a miner that hides from Task Manager
            r = new Rig(); p = r.Add(900, @"C:\Program Files\Tool\tool.exe", null, 0, false, false);
            p.Cpu = (t, a) => t < 120 ? 30 : 0;
            var tm = r.Add(900, @"C:\Windows\System32\Taskmgr.exe", null, 1, true); tm.From = 119;
            Is("before Task Manager opens", Verdict.Background, r.Run(110).Of(p));
            r.Run(40);
            Is("goes quiet when Task Manager opens", true, r.App(p) != null && r.App(p).Reasons.Any(x => x.Title.Contains("Task Manager")));
            Is("... and is marked", true, r.App(p).Flagged);

            // a miner that closes itself when Task Manager opens
            r = new Rig(); p = r.Add(900, @"C:\Users\a\AppData\Roaming\q\q.exe", null, 30, false, false); p.To = 121;
            tm = r.Add(900, @"C:\Windows\System32\Taskmgr.exe", null, 1, true); tm.From = 119;
            r.Run(160);
            Is("closes when Task Manager opens", true, r.App(p) != null && r.App(p).Flagged && !r.App(p).Running);

            // works only while the person is away
            r = new Rig(); r.S.Away = t => t > 300 && t < 700;
            p = r.Add(900, @"C:\Program Files\Tool\idle.exe", null, 0, false, false); p.Cpu = (t, a) => a ? 25 : 0.1;
            r.Run(690);
            Is("works only while away", Verdict.Suspicious, r.Of(p));
            Is("away time is added up", true, r.Last.AwaySeconds > 300 && r.Last.OthersAwaySec > 500);

            r = new Rig(); r.S.Away = t => t > 100; p = r.Add(700, @"C:\Windows\System32\newthing.exe"); p.Gpu = (t, a) => a ? 80 : 0;
            Is("Windows using the graphics card while away is shown", true, r.Run(300).App(p) != null && r.App(p).AwayGpuSec > 100 && r.App(p).IsMicrosoft);

            // rootkit: the processor is busy, but nobody admits it
            r = new Rig(); r.S.ExtraBusy = 40;
            Is("CPU use without an owner", true, r.Run().Last.Apps.Any(a => a.Unaccounted));

            // ---- things that must be left alone
            r = new Rig(); p = r.Add(900, @"C:\Tools\xmrig.exe", Pool, 80, true, false);
            Is("xmrig with its window open is yours", Verdict.Yours, r.Run().Of(p));

            r = new Rig(); var term = r.Add(900, @"C:\Program Files\WindowsApps\WindowsTerminal.exe", null, 1, true); p = r.Add(term.Pid, @"C:\Tools\xmrig.exe", Pool, 80, false, false);
            Is("xmrig in an open terminal is yours", Verdict.Yours, r.Run().Of(p));

            r = new Rig(); p = r.Add(700, @"C:\ProgramData\Microsoft\Windows Defender\Platform\4\MsMpEng.exe", null, 50);
            Is("Defender scanning", Verdict.Known, r.Run().Of(p));

            r = new Rig(); p = r.Add(700, @"C:\Windows\System32\svchost.exe", null, 15); p.Svc = "wuauserv"; p.SvcName = "Windows Update";
            Is("Windows Update service", Verdict.Known, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Program Files\Backup\backup.exe", null, 20);
            Is("signed background program", Verdict.Background, r.Run().Of(p));

            r = new Rig(); var ide = r.Add(900, @"C:\Users\a\AppData\Local\Programs\Code\Code.exe", null, 3, true); p = r.Add(ide.Pid, @"C:\Users\a\AppData\Roaming\npm\node.exe", null, 30, false, false);
            Is("build started from an open editor", Verdict.Yours, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Users\a\AppData\Roaming\Spotify\Spotify.exe", null, 6); r.S.Tray.Add(p.Path);
            Is("music player next to the clock", Verdict.Yours, r.Run().Of(p));

            r = new Rig(); p = r.Add(900, @"C:\Users\a\AppData\Local\Temp\setup.exe", null, 0, false, false); p.Cpu = (t, a) => t > 40 && t < 50 ? 60 : 0;
            Is("short burst isn't suspicious", false, r.Run(120).Last.Apps.Any(a => a.Flagged));

            r = new Rig(); p = r.Add(900, @"C:\Program Files\Google\Chrome\Application\chrome.exe", null, 10, true);
            r.E.SetConnections(new[] { new ConnInfo { Pid = p.Pid, Host = "www.nicehash.com", Ip = "1.2.3.4", Port = 443 } });
            Is("reading a mining site in the browser", false, r.Run().Last.Apps.Any(a => a.IsMiner));

            r = new Rig(); p = r.Add(900, @"C:\Program Files\Tool\tool.exe", null, 25);
            tm = r.Add(900, @"C:\Windows\System32\Taskmgr.exe", null, 1, true); tm.From = 119;
            Is("keeps working with Task Manager open", Verdict.Background, r.Run(200).Of(p));

            // ---- commands that flash by
            string enc = "powershell.exe -w hidden -enc " + Convert.ToBase64String(Encoding.Unicode.GetBytes(@"Add-MpPreference -ExclusionPath C:\x"));
            r = new Rig(); r.Run(20); p = r.Add(900, @"C:\Windows\System32\powershell.exe", enc); p.From = 21; p.To = 23; r.Run(10);
            Is("scrambled command is listed", 1, r.Last.Launches.Count);
            Is("... as unsafe", true, r.Last.Launches[0].Suspicious);
            Is("... and unscrambled", @"Add-MpPreference -ExclusionPath C:\x", r.Last.Launches[0].Decoded);

            r = new Rig(); r.Run(20); p = r.Add(900, @"C:\Windows\System32\cmd.exe", "cmd.exe /c echo hi"); p.From = 21; p.To = 23; r.Run(10);
            Is("flashing window is listed", 1, r.Last.Launches.Count);
            Is("... but not as unsafe", false, r.Last.Launches[0].Suspicious);

            r = new Rig(); r.Run(20); p = r.Add(900, @"C:\Windows\System32\cmd.exe", "cmd.exe /c x.bat"); p.From = 1e6; r.S.QueueStarted(new ProcSample { Pid = p.Pid, Ppid = 900, Name = "cmd.exe" }); r.Run(6);
            Is("split-second program is listed", 1, r.Last.Launches.Count);

            r = new Rig(); r.S.Add(42, 900, "TelemetryRadar.exe", @"C:\t\TelemetryRadar.exe", null, null, null, true); r.Run(20); p = r.Add(42, @"C:\Windows\System32\schtasks.exe", "schtasks /query"); p.From = 21; p.To = 23; r.Run(10);
            Is("Telemetry Radar's own helpers aren't listed", 0, r.Last.Launches.Count);

            r = new Rig(); term = r.Add(900, @"C:\Program Files\WindowsApps\WindowsTerminal.exe", null, 1, true); r.Run(20); p = r.Add(term.Pid, @"C:\Windows\System32\cmd.exe", "cmd /c dir"); p.From = 21; p.To = 23; r.Run(10);
            Is("commands typed in a terminal aren't listed", 0, r.Last.Launches.Count);

            // ---- Linux
            r = new Rig(true); p = r.Add(1, "/dev/shm/.x/kworker", "/dev/shm/.x/kworker -o pool.supportxmr.com:3333 --donate-level 1", 30);
            Is("Linux miner in shared memory", Verdict.Danger, r.Run().Of(p));
            r = new Rig(true); p = r.Add(1, "/usr/libexec/localsearch-3", null, 30);
            Is("GNOME file indexer", Verdict.Known, r.Run().Of(p));
            r = new Rig(true); p = r.Add(1, "/home/a/xmrig", "./xmrig --donate-level 1", 70); p.Terminal = true;
            Is("xmrig in a Linux terminal is yours", Verdict.Yours, r.Run().Of(p));

            r = new Rig(true); p = r.Add(1, "/usr/bin/bash", "bash -c 'grep -- --donate-level notes.txt; sleep 99'");
            Is("idle shell that mentions mining options", false, r.Run().Last.Apps.Any(a => a.Flagged));

            // ---- trust
            r = new Rig(false, new Dictionary<string, string> { { @"c:\tools\srv\xmrig.exe", @"demo:C:\Tools\srv\xmrig.exe" } });
            p = r.Add(900, @"C:\Tools\srv\xmrig.exe", null, 70, false, false);
            Is("trusted miner", Verdict.Yours, r.Run().Of(p));
            r.E.SetTrusted(@"c:\tools\srv\xmrig.exe", null);
            Is("trust taken away", Verdict.Danger, r.Run(4).Of(p));
            r.E.SetTrusted(@"c:\tools\srv\xmrig.exe", "an older file");
            Is("trusted file was replaced", Verdict.Danger, r.Run(4).Of(p));

            // ---- parsing
            bool tty;
            var st = LinuxComputeSource.ParseStat("77 (a (b) c) S 5 77 77 34816 77 4194304 1 0 0 0 150 50 0 0 20 0 1 0 9999 1 1 1", out tty);
            Is("stat name", "a (b) c", st.Name); Is("stat parent", 5, st.Ppid); Is("stat cpu", 20000000L, st.Cpu); Is("stat start", 9999L, st.Start); Is("stat tty", true, tty);
            Is("impostor", true, ComputeKB.IsImpostor("lsass.exe", @"C:\Users\Public\lsass.exe"));
            Is("not an impostor", false, ComputeKB.IsImpostor("explorer.exe", @"C:\Windows\explorer.exe"));
            Is("Windows Temp isn't Windows", true, ComputeKB.IsImpostor("svchost.exe", @"C:\Windows\Temp\svchost.exe"));
            Is("pool name look-alike", false, ComputeKB.IsPool("notnanopool.org"));

            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
