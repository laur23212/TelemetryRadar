using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Telemetry Radar")]
[assembly: System.Reflection.AssemblyProduct("Telemetry Radar")]
[assembly: System.Reflection.AssemblyDescription("See which apps on your PC send telemetry, and turn it off.")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace TelemetryRadar
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool demo = args.Any(a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
            bool linux = Environment.OSVersion.Platform != PlatformID.Win32NT;
            if (args.Any(a => a.Equals("--demo-windows", StringComparison.OrdinalIgnoreCase))) { demo = true; linux = false; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Report(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Report(e.ExceptionObject as Exception);
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) Th.S = g.DpiX / 96f; } catch { Th.S = 1f; }
            if (linux)
            {
                // Mono renders at 96 DPI; honour the desktop's scale factor ourselves.
                float scale = LinuxScale();
                Th.S = scale;
                Th.FontScale = scale;
                Th.OwnLayout = true;
            }
            Application.Run(new MainForm(demo, linux));
        }

        static float LinuxScale()
        {
            float f;
            var env = Environment.GetEnvironmentVariable("TELEMETRY_RADAR_SCALE");
            if (env != null && float.TryParse(env, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) && f >= 0.75f && f <= 4f) return f;
            try
            {
                var o = Sh.Out("xrdb", "-query", 2000);
                if (o != null)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(o, "Xft\\.dpi:\\s*([0-9.]+)");
                    if (m.Success && float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) && f >= 72)
                        return Math.Max(1f, Math.Min(4f, f / 96f));
                }
            }
            catch { }
            int gdk;
            if (int.TryParse(Environment.GetEnvironmentVariable("GDK_SCALE"), out gdk) && gdk >= 1 && gdk <= 4) return gdk;
            return 1f;
        }

        static void Report(Exception ex)
        {
            try
            {
                var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TelemetryRadar-error.txt");
                System.IO.File.WriteAllText(path, DateTime.Now + "\r\n" + ex);
                MessageBox.Show("Something went wrong:\n\n" + (ex == null ? "unknown error" : ex.Message) + "\n\nDetails were saved to " + path, "Telemetry Radar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }
    }
}
