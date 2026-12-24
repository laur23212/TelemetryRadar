# Telemetry Radar

**See which apps on your computer send telemetry, who they send it to, what that data contains, and turn it off.**

Telemetry Radar puts your computer in the middle of a live radar. Every app that talks to the internet shows up as a bubble around it. Dots fly out along each connection, coloured by what the server on the other end is known for: telemetry, ads and tracking, analytics, crash reports, or plain app traffic. Click any app to see every server it contacted, what each one is documented to collect, and how to stop it.

It runs on **Windows 10/11** and on **Linux** (as a Flatpak or an AppImage).

![Telemetry Radar on Windows](docs/screenshots/windows-radar.png)

## Download

Get the latest version from the [**Releases page**](https://github.com/laur23212/TelemetryRadar/releases/latest).

| Platform | File | Requirements |
|---|---|---|
| Windows 10 / 11 | [`TelemetryRadar.exe`](https://github.com/laur23212/TelemetryRadar/releases/latest/download/TelemetryRadar.exe) | .NET Framework 4.7.2+ (already part of Windows 10 1803 and later) |
| Linux x86_64, with updates | [`TelemetryRadar.flatpakref`](https://laur23212.github.io/TelemetryRadar/TelemetryRadar.flatpakref) | Flatpak, glibc 2.35+ |
| Linux x86_64 | [AppImage on the Releases page](https://github.com/laur23212/TelemetryRadar/releases/latest) | glibc 2.35+ (Ubuntu 22.04+, Debian 12+, Fedora 36+, Mint 21+, Arch, ...) |

The Windows and AppImage versions are single files. There's no installer and nothing else to download.

## Features

### Live radar, per app and per company
- **Apps view:** each bubble is a program, such as Edge, Chrome, VS Code, Discord, Windows services or Linux system services. A badge shows how many telemetry or tracking servers it has contacted.
- **Destinations view:** the same traffic grouped by company and purpose, for example "Microsoft · Telemetry", "Google · Ads & tracking" or "Sentry · Crash reports".
- **Detail panel:** for the app you click, it lists
  - every server the app contacted
  - who runs each server and what kind of data it receives
  - what it's documented to collect
  - how to stop it, with a direct link to the right setting
- A built-in database of known telemetry, advertising, analytics and crash-reporting servers (Microsoft, Google, Meta, Adobe, NVIDIA, Mozilla, Sentry, Unity, Epic, Ubuntu, Fedora and many more).

### Privacy settings, explained and reversible
Each card shows:
- whether the setting is **Sharing**, **Limited** or **Off**
- what is shared
- the steps to change it yourself
- a **Turn off** button that does it for you

Before changing anything, Telemetry Radar saves the original values, so **Undo** puts back exactly what was there before. **Turn off all recommended** only touches settings that don't affect how your system works.

| Windows | Linux |
|---|---|
| Diagnostic data level, the telemetry service (DiagTrack), WAP Push, telemetry scheduled tasks (Compatibility Appraiser, CEIP, Device Census), Windows Error Reporting, tailored experiences, feedback requests | Ubuntu Insights / Ubuntu Report, popularity-contest, Ubuntu MOTD & APT news, Fedora "Count Me", Arch pkgstats |
| Advertising ID, Start / lock-screen suggestions, Widgets & news feed, website language list | Apport + Whoopsie error reports, ABRT, GNOME problem reporting & usage stats |
| Web results in Start search, activity history, inking & typing data, online speech, clipboard sync, location | NetworkManager connectivity checking, location services, KDE user feedback |
| Delivery Optimization, Defender sample submission | |
| **Apps:** Edge, Chrome, Firefox, Microsoft 365, VS Code, .NET SDK, PowerShell 7, NVIDIA | **Apps:** Firefox, Chrome, Chromium, Edge, Brave, VS Code, .NET SDK, PowerShell 7 |

![Privacy settings on Windows](docs/screenshots/windows-privacy-settings.png)

### Hidden compute: is someone else using your computer?
A second radar shows which programs use your processor and graphics card, and whether you opened them. A program counts as yours when it has a window, runs in an open terminal or has an icon next to the clock (Windows 11). It looks for:
- **Hidden crypto miners:** known miners (also renamed ones), mining settings in the command, and connections to mining pools. XMRig that you opened yourself is left alone.
- **Tricks miners use:** going quiet when you open Task Manager, working only while you're away, pretending to be part of Windows or Linux, and running from memory or odd folders.
- **Windows that flash and disappear:** small commands that opened and closed without you, who started them, and what they did. Scrambled PowerShell commands are unscrambled.
- **Work done while you're away:** how much processor and graphics card time each program used, with Microsoft's own background work listed separately and explained.
- **Processor use that no program admits to**, which can be a driver problem or a rootkit.

Each finding explains why it's marked, how the program starts, and lets you stop it, block it (Windows), look up its fingerprint on VirusTotal, or mark it as yours.

Good to know:
- It judges behaviour, so it can miss things and it can be wrong. It doesn't replace an antivirus.
- Seeing programs that close within a split second needs administrator rights on Windows. On Linux, programs that live for less than about a quarter of a second can be missed.
- On Linux, graphics card use is read for NVIDIA cards only, and "away" time needs an X11 desktop.

![Hidden compute on Windows](docs/screenshots/windows-hidden-compute.png)

### Also
- **Activity log** of every connection, with search, a telemetry-only filter and CSV export.
- **Block an app's internet access** with one click through Windows Defender Firewall, and remove the block just as easily (Windows only).
- Telemetry Radar itself sends nothing anywhere. **Look up on VirusTotal** opens your browser with the file's fingerprint, only when you click it.

## Getting started

### Windows
1. Download `TelemetryRadar.exe` and double-click it.
2. The exe isn't code-signed yet, so SmartScreen may say "Windows protected your PC". Click **More info**, then **Run anyway**.
3. Allow the administrator prompt. It's needed to see every process's connections and to change system settings.

### Linux: Flatpak
```bash
flatpak install --user https://laur23212.github.io/TelemetryRadar/TelemetryRadar.flatpakref
```
New versions then arrive with your other Flatpak updates. Telemetry Radar has to see every program on the computer, so it runs outside the Flatpak sandbox, with the same access as the AppImage.

### Linux: AppImage
1. Download the `.AppImage` file from the [latest release](https://github.com/laur23212/TelemetryRadar/releases/latest).
2. Make it executable: `chmod +x TelemetryRadar-*.AppImage`, or tick "Allow executing file as program" in your file manager's Properties.
3. Double-click it, or run it from a terminal.
   - If your distribution doesn't have FUSE 2, run it with `--appimage-extract-and-run`.
4. Without a password you see your own apps' connections. Click **Enable full view** and enter your password to also see system services. A small read-only helper runs as root through `pkexec` and stops when you close the app.

Optional environment variables on Linux:
- `TELEMETRY_RADAR_SCALE=1.5` makes the interface larger or smaller.
- `TELEMETRY_RADAR_FONT="Noto Sans"` picks the font.

### Demo mode
To look around with made-up data, start it with `--demo`. On Linux you can also use `--demo-windows` to see the Windows edition.

<p align="center">
  <img src="docs/screenshots/linux-radar.png" width="49%" alt="Telemetry Radar on Linux">
  <img src="docs/screenshots/linux-privacy-settings.png" width="49%" alt="Privacy settings on Linux">
</p>

## How it works

| | Windows | Linux |
|---|---|---|
| Connections | `GetExtendedTcpTable` (TCP v4 + v6, with process IDs), sampled twice a second | `ss -tnpH` (iproute2), sampled twice a second |
| Hostnames | Windows DNS client cache (`MSFT_DNSClientCache`), with reverse DNS as a fallback | systemd-resolved cache (`resolvectl show-cache`, full view only), with reverse DNS as a fallback |
| App names | Executable version info, plus Windows service names for `svchost` | `/proc`, systemd cgroups (service names, Flatpak/Snap IDs) and `.desktop` files for names and icons |
| Changing settings | Registry, services, Task Scheduler, environment variables, firewall rules | Config files, `systemctl`, `gsettings` and browser policy files, run through `pkexec` |
| Backups | `%LOCALAPPDATA%\TelemetryRadar\backups.json` | `~/.local/share/TelemetryRadar/backups.json` |

## Limits

- **Encrypted traffic.** Almost all traffic is encrypted (HTTPS), and Telemetry Radar doesn't break that encryption. It identifies *who* each app talks to, and the "what's shared" text comes from the vendors' published privacy and diagnostic-data documentation.
- **TCP only.** UDP/QUIC (used by some browser traffic) isn't listed by the operating system with a remote address, so it isn't shown.
- **Short connections can be missed.** A connection that lasts only a fraction of a second may not show up. Leave the radar open for a while for a fuller picture.
- **Apps with their own encrypted DNS** may show up as an IP address or a reverse-DNS name instead of a hostname.
- **Windows Home and Pro** can't go below the "Required" diagnostic level. Turning off the DiagTrack service is what actually stops the uploads there.
- **Some changes need a restart or sign-out**, and big Windows or distribution upgrades can switch settings back on. Use **Re-check** after upgrades.

## Building from source

The app is written in C# (WinForms) and targets .NET Framework 4.7.2. On Linux it runs on a bundled Mono.

```bash
# Windows exe (Mono's compiler on Linux/macOS)
sudo apt install mono-complete
./build.sh                    # -> bin/TelemetryRadar.exe

# Linux AppImage (Ubuntu/Debian with mono-complete)
./build-appimage.sh           # -> bin/TelemetryRadar-x86_64.AppImage
```

On Windows you can compile with the `csc.exe` that ships with .NET Framework, using the same files and references as in `build.sh`.

The Flatpak is packed from the released AppImage by [a GitHub workflow](.github/workflows/flatpak-repo.yml) whenever a release is published, so attach the AppImage before publishing.

`build-appimage.sh` bundles the Mono runtime and libgdiplus from Ubuntu 22.04 packages, so the AppImage runs on older distributions too.

### Project layout

| File | Purpose |
|---|---|
| `src/Knowledge.cs` | Database of known servers (owner, category, what's shared) and per-app advice |
| `src/Privacy.cs` | Windows privacy settings: checks, reversible changes, backups |
| `src/LinuxPrivacy.cs` | Linux privacy settings and the Linux backend |
| `src/Collector.cs` | Windows connection collector, plus the demo data |
| `src/LinuxCollector.cs` | Linux connection collector |
| `src/Model.cs` | Apps, endpoints, destinations, Windows backend |
| `src/Compute.cs` | Hidden compute: the detection engine, known miners and background work, demo data |
| `src/ComputeWindows.cs`, `src/ComputeLinux.cs` | Hidden compute: reading processes, windows and GPU use |
| `src/ComputeView.cs` | Hidden compute: side panel |
| `tests/` | Detection tests with made-up computers (`./tests/run.sh`) |
| `src/RadarView.cs` | The animated radar |
| `src/Views.cs`, `src/Ui.cs`, `src/MainForm.cs` | Header, detail panel, settings and log views, drawing helpers |
| `packaging/` | AppImage launcher, desktop entry, icon, Mono config and Flatpak packaging |

## Contributing

New servers, apps and settings are very welcome.
- **A server:** add it in `src/Knowledge.cs` with an `R(...)` line: category, owner, service name, what it's documented to collect, and the domain patterns.
- **A privacy setting:** add it in `src/Privacy.cs` (Windows) or `src/LinuxPrivacy.cs` (Linux).

Please link to the vendor documentation that the description is based on.
