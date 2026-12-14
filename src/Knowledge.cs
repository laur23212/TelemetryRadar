using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace TelemetryRadar
{
    public enum Cat { Telemetry, Advertising, Analytics, Crash, Experiments, YourData, Content, Unknown, Security, Updates, Service, Cdn }

    public static class Cats
    {
        public static Color Color(Cat c)
        {
            switch (c)
            {
                case Cat.Telemetry: return Th.Hex("#F76707");
                case Cat.Advertising: return Th.Hex("#E03131");
                case Cat.Analytics: return Th.Hex("#C2255C");
                case Cat.Crash: return Th.Hex("#E8A100");
                case Cat.Experiments: return Th.Hex("#7950F2");
                case Cat.YourData: return Th.Hex("#1C7ED6");
                case Cat.Content: return Th.Hex("#3B5BDB");
                case Cat.Security: return Th.Hex("#2F9E44");
                case Cat.Updates: return Th.Hex("#0C8599");
                case Cat.Service: return Th.Hex("#868E96");
                case Cat.Cdn: return Th.Hex("#ADB5BD");
                default: return Th.Hex("#5C6670");
            }
        }

        public static string Label(Cat c)
        {
            switch (c)
            {
                case Cat.Telemetry: return "Telemetry";
                case Cat.Advertising: return "Ads & tracking";
                case Cat.Analytics: return "Analytics";
                case Cat.Crash: return "Crash reports";
                case Cat.Experiments: return "Config & experiments";
                case Cat.YourData: return "Your content to cloud";
                case Cat.Content: return "Personalised feed";
                case Cat.Security: return "Security check";
                case Cat.Updates: return "Updates";
                case Cat.Service: return "App service";
                case Cat.Cdn: return "Content delivery";
                default: return "Unrecognised";
            }
        }

        /// <summary>Categories that exist mainly to collect data about you or your device.</summary>
        public static bool Flagged(Cat c)
        {
            return c == Cat.Telemetry || c == Cat.Advertising || c == Cat.Analytics || c == Cat.Crash;
        }

        public static int Severity(Cat c)
        {
            switch (c)
            {
                case Cat.Advertising: return 10;
                case Cat.Telemetry: return 9;
                case Cat.Analytics: return 8;
                case Cat.Crash: return 7;
                case Cat.Experiments: return 6;
                case Cat.YourData: return 5;
                case Cat.Content: return 4;
                case Cat.Unknown: return 3;
                case Cat.Security: return 2;
                case Cat.Updates: return 1;
                case Cat.Service: return 1;
                default: return 0;
            }
        }

        public static string StopAdvice(Cat c)
        {
            switch (c)
            {
                case Cat.Telemetry:
                    return "Look in the app's settings for options such as \"Send usage data\", \"Help improve...\" or \"Diagnostics\" and turn them off. For Windows itself, use the Privacy settings tab.";
                case Cat.Advertising:
                    return "This is usually triggered by web pages or ads inside an app. A content blocker such as uBlock Origin in your browser stops most of it. For Windows ads, turn off the Advertising ID and Suggestions in the Privacy settings tab.";
                case Cat.Analytics:
                    return "Turn off \"usage statistics\" or \"analytics\" in the app's settings. In browsers, a content blocker stops most website analytics.";
                case Cat.Crash:
                    return "Crash reports are only sent when something fails. Most apps have a \"Send crash reports\" option. For Windows, turn off Windows Error Reporting in the Privacy settings tab.";
                case Cat.Experiments:
                    return "These requests download feature flags and experiments and identify your device. They usually stop when you turn off the app's or Windows' optional diagnostic data.";
                case Cat.YourData:
                    return "This is a cloud feature that uploads what you type, say or do so it can work. Turn the feature off if you don't use it.";
                default:
                    return "This looks like normal app traffic. If you still want to stop it, you can block the app's internet access, which also stops its normal online features.";
            }
        }
    }

    public class DomainInfo
    {
        public string Owner;
        public string Service;
        public string Shares;
        public Cat Cat;
        public string Pattern;
        public bool Flagged { get { return Cats.Flagged(Cat); } }
    }

    public class AppAdvice
    {
        public string About;
        public string Stop;
        public string SettingId;
        public bool Essential;
    }

    public static class KB
    {
        static readonly List<DomainInfo> Rules = new List<DomainInfo>();
        static readonly Dictionary<string, DomainInfo> Cache = new Dictionary<string, DomainInfo>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, AppAdvice> Apps = new Dictionary<string, AppAdvice>(StringComparer.OrdinalIgnoreCase);

        static void R(Cat c, string owner, string service, string shares, params string[] patterns)
        {
            foreach (var p in patterns)
                Rules.Add(new DomainInfo { Owner = owner, Service = service, Shares = shares, Cat = c, Pattern = p.ToLowerInvariant() });
        }

        static void A(string about, string stop, string settingId, bool essential, params string[] exes)
        {
            foreach (var e in exes)
                Apps[e] = new AppAdvice { About = about, Stop = stop, SettingId = settingId, Essential = essential };
        }

        static KB()
        {
            // ---------------- Microsoft: diagnostic data ----------------
            R(Cat.Crash, "Microsoft", "Windows Error Reporting / Online Crash Analysis",
              "Crash and hang reports: which app or driver failed, module versions and error codes. Larger reports can include memory dumps, which may contain fragments of whatever was open in the app when it crashed.",
              "watson.events.data.microsoft.com", "*watsonc.events.data.microsoft.com", "watson.telemetry.microsoft.com", "watson.microsoft.com",
              "oca.telemetry.microsoft.com", "oca.microsoft.com", "ceuswatcab01.blob.core.windows.net", "ceuswatcab02.blob.core.windows.net",
              "eaus2watcab01.blob.core.windows.net", "eaus2watcab02.blob.core.windows.net", "weus2watcab01.blob.core.windows.net", "weus2watcab02.blob.core.windows.net");
            R(Cat.Telemetry, "Microsoft", "Windows diagnostic data (Connected User Experiences and Telemetry)",
              "Diagnostic events tied to a device ID: hardware and OS configuration, installed apps and drivers, app and feature usage, reliability and performance data. With \"Optional diagnostic data\" on, it adds more detailed usage and browsing-related events. Office, Edge, Teams and VS Code send through this same pipeline.",
              "events.data.microsoft.com", "telemetry.microsoft.com", "vortex.data.microsoft.com", "vortex-win.data.microsoft.com", "data.microsoft.com");
            R(Cat.Experiments, "Microsoft", "OneSettings (diagnostic and feature configuration)",
              "Your device ID, Windows build and configuration. In return Windows gets told what diagnostic data to collect and which features or experiments to turn on for your PC.",
              "settings-win.data.microsoft.com", "settings.data.microsoft.com");
            R(Cat.Telemetry, "Microsoft", "Microsoft Edge / MSN diagnostic data",
              "Browser diagnostic data: version, crashes, performance and feature usage. With optional diagnostic data on, this can include information about websites you visit.",
              "browser.events.data.msn.com", "browser.events.data.microsoft.com");
            R(Cat.Telemetry, "Microsoft", "Microsoft 365 / Aria telemetry pipeline",
              "Usage events, performance and error data from Microsoft 365, Teams and Skype, tagged with device and session identifiers.",
              "pipe.aria.microsoft.com", "nexus.officeapps.live.com", "nexusrules.officeapps.live.com", "officeclient.microsoft.com");
            R(Cat.Experiments, "Microsoft", "Experimentation & Configuration Service (ECS)",
              "App version, device and user identifiers, so Microsoft can turn features and A/B experiments on or off for you.",
              "ecs.office.com", "config.edge.skype.com", "ecs.office.trafficmanager.net", "ecs.skype.com");
            R(Cat.Telemetry, "Microsoft", "Azure Application Insights (app telemetry)",
              "Usage events, performance metrics and errors from the app. Many developer tools (Visual Studio, VS Code extensions, .NET tools) and third-party apps report here.",
              "dc.services.visualstudio.com", "applicationinsights.azure.com", "applicationinsights.microsoft.com", "in.applicationinsights.azure.com");
            R(Cat.Telemetry, "Microsoft", "Visual Studio App Center",
              "App launches, session lengths, custom usage events and crash reports from apps built with App Center.",
              "appcenter.ms", "in.appcenter.ms");

            // ---------------- Microsoft: ads, content, cloud features ----------------
            R(Cat.Advertising, "Microsoft", "Windows Spotlight & promoted content",
              "Your advertising ID (if on), language, region and device details. Microsoft uses them to pick suggested apps, lock-screen \"fun facts\" and promotions, and to report what you saw and clicked.",
              "arc.msn.com", "iris.microsoft.com", "ris.api.iris.microsoft.com", "fd.api.iris.microsoft.com");
            R(Cat.Advertising, "Microsoft", "Microsoft Advertising tracking",
              "Tracking beacons that record page views, ad views and clicks against a cookie or advertising ID for targeting and measurement.",
              "c.msn.com", "c.bing.com", "c1.microsoft.com", "bat.bing.com", "ads.msn.com", "adsdk.microsoft.com", "g.msn.com", "rad.msn.com", "srtb.msn.com");
            R(Cat.Analytics, "Microsoft", "Microsoft Clarity session recording",
              "Mouse movements, clicks, scrolling and page content, used to replay how you used a website.",
              "clarity.ms");
            R(Cat.Content, "Microsoft", "MSN news feed (Widgets, Edge new tab, Start)",
              "Feed requests include your language, approximate location and interests so news, weather and ads can be personalised. Your clicks are reported back.",
              "assets.msn.com", "api.msn.com", "ntp.msn.com", "www.msn.com", "msn.com", "tile-service.weather.microsoft.com");
            R(Cat.YourData, "Microsoft", "Activity history / cross-device sync",
              "Which apps, documents and websites you used and when. If you're signed in with a Microsoft account and sync is on, this also covers what you copy to the clipboard.",
              "activity.windows.com", "edge.activity.windows.com", "cdpcs.access.microsoft.com", "dcp.microsoft.com");
            R(Cat.YourData, "Microsoft", "Bing web search (Start menu, Edge, Widgets)",
              "What you type into Start or address-bar search, plus your language and approximate location, used to show web results and suggestions.",
              "www.bing.com", "bing.com", "business.bing.com", "api.bing.com");
            R(Cat.YourData, "Microsoft", "Copilot (AI assistant)",
              "The prompts, files, and page or screen content you give to Copilot.",
              "copilot.microsoft.com", "sydney.bing.com", "copilot.cloud.microsoft", "substrate.office.com");
            R(Cat.YourData, "Microsoft", "Online speech recognition",
              "Your voice recordings, sent to Microsoft to turn speech into text (dictation, voice access, Cortana).",
              "speech.platform.bing.com", "speech.microsoft.com", "stt.speech.microsoft.com");
            R(Cat.YourData, "Microsoft", "Windows location service",
              "Nearby Wi-Fi networks and your IP address, used to work out where your PC is.",
              "inference.location.live.net", "location-inference-westus.cloudapp.net");
            R(Cat.Security, "Microsoft", "Microsoft Defender SmartScreen",
              "Addresses of sites you visit in Edge, and the name, hash and publisher of files you download or run, checked against Microsoft's reputation lists.",
              "smartscreen.microsoft.com", "smartscreen-prod.microsoft.com", "checkappexec.microsoft.com", "urs.microsoft.com", "urs.smartscreen.microsoft.com");
            R(Cat.Security, "Microsoft", "Microsoft Defender cloud protection",
              "Metadata about suspicious files and, if automatic sample submission is on, the files themselves.",
              "wdcp.microsoft.com", "wdcpalt.microsoft.com", "wd.microsoft.com", "wdatp.microsoft.com", "endpoint.security.microsoft.com");
            R(Cat.Updates, "Microsoft", "Windows Update / Microsoft Store",
              "Your device model and OS version, needed to offer the right updates and apps.",
              "windowsupdate.com", "update.microsoft.com", "delivery.mp.microsoft.com", "mp.microsoft.com", "emdl.ws.microsoft.com", "dsp.mp.microsoft.com",
              "update.code.visualstudio.com", "marketplace.visualstudio.com", "vsassets.io", "gallerycdn.vsassets.io", "officecdn.microsoft.com");
            R(Cat.Service, "Microsoft", "Network connectivity check",
              "A tiny test request that tells Windows whether you're online.",
              "msftconnecttest.com", "msftncsi.com");
            R(Cat.Service, "Microsoft", "Microsoft account & Microsoft 365",
              "Sign-in tokens and the content of the service you're using (mail, chat, files).",
              "login.live.com", "login.microsoftonline.com", "account.live.com", "live.com", "office.com", "office.net", "office365.com",
              "outlook.com", "microsoft365.com", "teams.microsoft.com", "teams.live.com", "skype.com", "sharepoint.com", "onedrive.com",
              "onedrive.live.com", "storage.live.com", "1drv.com", "1drv.ms", "skyapi.live.net", "microsoftpersonalcontent.com", "svc.ms", "cloud.microsoft", "microsoftonline.com", "msauth.net", "msftauth.net");
            R(Cat.Service, "Microsoft", "Windows Push Notification Service",
              "A long-lived connection that delivers notifications to apps and the Start menu.",
              "notify.windows.com", "wns.windows.com", "client.wns.windows.com");
            R(Cat.Service, "Microsoft", "Xbox services", "Xbox app, Game Bar and game sign-in.", "xboxlive.com", "xbox.com", "gamepass.com");
            R(Cat.Service, "Microsoft", "Microsoft services",
              "A general Microsoft service. Telemetry Radar can't tell which feature this is from the address alone.",
              "microsoft.com", "windows.com", "windows.net", "azure.com", "azureedge.net", "trafficmanager.net", "cloudapp.net", "msedge.net", "edge.microsoft.com", "fs.microsoft.com");
            R(Cat.Service, "Microsoft Azure", "Cloud hosting (any company's server)",
              "This server is hosted on Microsoft Azure. It may belong to any company, not necessarily Microsoft.",
              "cloudapp.azure.com", "blob.core.windows.net", "azurewebsites.net", "azurefd.net");

            // ---------------- Google ----------------
            R(Cat.Analytics, "Google", "Google Analytics",
              "Pages and screens you view, clicks and events, device and browser details, approximate location and a persistent client ID.",
              "google-analytics.com", "analytics.google.com", "googletagmanager.com", "app-measurement.com",
              "firebaselogging-pa.googleapis.com", "firebaselogging.googleapis.com", "firebase-settings.crashlytics.com");
            R(Cat.Advertising, "Google", "Google Ads / DoubleClick",
              "Ad requests plus impression and click tracking tied to cookies or advertising IDs. Used to build an interest profile and measure ads.",
              "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com", "googletagservices.com", "pagead2.googlesyndication.com");
            R(Cat.Crash, "Google", "Firebase Crashlytics",
              "Crash reports with stack traces, device model and OS version, and app state.",
              "crashlytics.com");
            R(Cat.Experiments, "Google", "Chrome variations (field trials)",
              "Your Chrome version, platform and a seed, used to enrol you in feature experiments. Chrome's usage statistics are reported with these experiment IDs.",
              "clientservices.googleapis.com");
            R(Cat.Security, "Google", "Google Safe Browsing",
              "Partial hashes of sites you visit (more with Enhanced protection), checked against Google's lists of dangerous sites.",
              "safebrowsing.googleapis.com", "safebrowsing.google.com");
            R(Cat.Updates, "Google", "Google software updates",
              "App version and OS details, used to download updates.",
              "update.googleapis.com", "dl.google.com", "gvt1.com", "edgedl.me.gvt1.com");
            R(Cat.Service, "Google", "Google services",
              "A general Google service (search, YouTube, sync, Gmail...).",
              "google.com", "googleapis.com", "gstatic.com", "googleusercontent.com", "1e100.net", "youtube.com", "googlevideo.com", "ytimg.com", "ggpht.com", "gmail.com");

            // ---------------- Crash / analytics SDKs ----------------
            R(Cat.Crash, "Sentry", "Sentry error reporting",
              "Error reports with stack traces, app version and OS details, sometimes with recent user actions (\"breadcrumbs\") and an IP-based location.",
              "sentry.io", "ingest.sentry.io", "sentry-cdn.com", "ingest.us.sentry.io", "ingest.de.sentry.io");
            R(Cat.Crash, "Bugsnag", "Bugsnag error & session reporting",
              "A ping each time the app starts, plus crash reports with device details.",
              "bugsnag.com", "sessions.bugsnag.com", "notify.bugsnag.com");
            R(Cat.Crash, "Backtrace", "Backtrace crash reporting (common in games)",
              "Crash dumps, hardware details and game version.",
              "backtrace.io", "sp.backtrace.io");
            R(Cat.Analytics, "Mixpanel", "Mixpanel product analytics", "Every tracked click or action in the app, with device details and a user ID.", "mixpanel.com", "api-js.mixpanel.com");
            R(Cat.Analytics, "Segment", "Segment customer-data pipeline", "Usage events that are forwarded on to many other analytics and marketing tools.", "segment.io", "segment.com");
            R(Cat.Analytics, "Amplitude", "Amplitude product analytics", "Every tracked click or action in the app, with device details and a user ID.", "amplitude.com");
            R(Cat.Analytics, "Hotjar", "Hotjar session recording", "Mouse movements, clicks and scrolling, used to replay how you used a page.", "hotjar.com", "hotjar.io");
            R(Cat.Telemetry, "Datadog", "Datadog monitoring", "Performance metrics, logs and sometimes user-session data from the app.", "datadoghq.com", "datadoghq.eu", "browser-intake-datadoghq.com", "browser-intake-datadoghq.eu");
            R(Cat.Telemetry, "New Relic", "New Relic monitoring", "Performance metrics, errors and page-load timings.", "nr-data.net", "newrelic.com");
            R(Cat.Analytics, "Yandex", "Yandex Metrica", "Page views, clicks and session recordings.", "mc.yandex.ru", "mc.yandex.com");
            R(Cat.Analytics, "Cloudflare", "Cloudflare Web Analytics", "Page views and load times (no cookies).", "cloudflareinsights.com");

            // ---------------- Ad networks ----------------
            R(Cat.Advertising, "Meta", "Meta Pixel / Facebook SDK",
              "Pages you visit and actions you take (purchases, sign-ups), matched to your Facebook/Instagram profile for ads.",
              "connect.facebook.net", "facebook.net", "graph.facebook.com", "an.facebook.com");
            R(Cat.Advertising, "Ad network", "Ad exchange / ad network",
              "Ad requests that carry cookie IDs, the page address and device details. Used for real-time bidding and cross-site profiling.",
              "adnxs.com", "criteo.com", "criteo.net", "taboola.com", "outbrain.com", "adsrvr.org", "rubiconproject.com", "pubmatic.com",
              "openx.net", "casalemedia.com", "amazon-adsystem.com", "ads-twitter.com", "ads.linkedin.com", "quantserve.com", "moatads.com",
              "adform.net", "smartadserver.com", "bidswitch.net", "3lift.com", "teads.tv", "media.net", "sharethrough.com", "indexww.com",
              "scorecardresearch.com", "analytics.tiktok.com", "ads.tiktok.com", "adcolony.com", "applovin.com", "unityads.unity3d.com", "chartboost.com");

            // ---------------- Vendors ----------------
            R(Cat.Telemetry, "NVIDIA", "NVIDIA telemetry (GeForce Experience / NVIDIA App)",
              "Your GPU, driver and system configuration, app usage and, if you allow it, the games you play and how they perform.",
              "telemetry.gfe.nvidia.com", "events.gfe.nvidia.com", "gfe.nvidia.com", "telemetry.nvidia.com", "events.nvidia.com");
            R(Cat.Updates, "NVIDIA", "NVIDIA driver update check", "GPU model and driver version.", "gfwsl.geforce.com", "download.nvidia.com", "us.download.nvidia.com");
            R(Cat.Service, "NVIDIA", "NVIDIA services", "Account and app services.", "nvidia.com", "geforce.com", "nvidiagrid.net", "geforcenow.com");
            R(Cat.Telemetry, "Adobe", "Adobe Creative Cloud usage data",
              "Which Adobe apps and features you use, how long you use them, performance and error data.",
              "cc-api-data.adobe.io", "cc-api-data-stage.adobe.io");
            R(Cat.Analytics, "Adobe", "Adobe Analytics", "Pages and screens you view and actions you take.", "omtrdc.net", "2o7.net", "adobedtm.com");
            R(Cat.Advertising, "Adobe", "Adobe Audience Manager", "A cross-site visitor ID used to build marketing audiences.", "demdex.net", "everesttech.net");
            R(Cat.Service, "Adobe", "Adobe services", "Sign-in, licensing and cloud documents.", "adobe.com", "adobe.io", "adobelogin.com", "adobecc.com");
            R(Cat.Telemetry, "Mozilla", "Firefox telemetry",
              "Browser usage measurements, performance and crash data and installed add-ons, tagged with a random client ID.",
              "incoming.telemetry.mozilla.org", "telemetry.mozilla.org");
            R(Cat.Experiments, "Mozilla", "Firefox Studies (Normandy)", "Your Firefox version and settings, used to enrol you in experiments.", "normandy.cdn.mozilla.net", "normandy.services.mozilla.com");
            R(Cat.Crash, "Mozilla", "Firefox crash reports", "Crash reports for Firefox.", "crash-reports.mozilla.com");
            R(Cat.Service, "Mozilla", "Mozilla services", "Sync, add-ons and remote settings.", "mozilla.org", "mozilla.com", "mozilla.net", "firefox.com", "firefoxusercontent.com");
            R(Cat.Analytics, "Apple", "Apple analytics (iCloud / iTunes for Windows)", "Usage and diagnostic events from Apple apps.", "metrics.icloud.com", "xp.apple.com", "metrics.apple.com");
            R(Cat.Service, "Apple", "Apple services", "iCloud, App Store and Apple ID.", "apple.com", "icloud.com", "mzstatic.com");
            R(Cat.Telemetry, "Unity", "Unity Analytics (games)",
              "Game session start/stop, device specs, performance and in-game events.",
              "cdp.cloud.unity3d.com", "perf-events.cloud.unity3d.com", "config.uca.cloud.unity3d.com", "api.uca.cloud.unity3d.com", "stats.unity3d.com");
            R(Cat.Telemetry, "Epic Games", "Epic / Unreal Engine data router",
              "Launcher and game usage, hardware specs, performance and crash events.",
              "datarouter.ol.epicgames.com", "datarouter.api.epicgames.com");
            R(Cat.Service, "Epic Games", "Epic Games services", "Store, downloads and accounts.", "epicgames.com", "epicgames.dev", "unrealengine.com");
            R(Cat.Service, "Valve", "Steam services", "Store, friends, downloads and game servers.", "steampowered.com", "steamcommunity.com", "steamserver.net", "steamcontent.com", "steamstatic.com", "valvesoftware.com");
            R(Cat.Service, "Discord", "Discord services", "Your messages, voice and presence. Discord's own usage analytics also go to discord.com, so they can't be told apart from the address.", "discord.com", "discord.gg", "discordapp.com", "discord.media", "discordapp.net");
            R(Cat.Service, "Spotify", "Spotify services", "Streaming, and your listening activity.", "spotify.com", "scdn.co", "spotifycdn.com", "spotify.net");
            R(Cat.Service, "Zoom", "Zoom services", "Meetings and chat.", "zoom.us", "zoom.com");
            R(Cat.Service, "Slack", "Slack services", "Messages and files.", "slack.com", "slack-edge.com", "slack-msgs.com");
            R(Cat.Service, "Amazon AWS", "Cloud hosting (any company's server)", "This server is hosted on Amazon Web Services. It may belong to any company.", "amazonaws.com", "awsglobalaccelerator.com");
            R(Cat.Service, "GitHub", "GitHub", "Code hosting and Copilot.", "github.com", "githubusercontent.com", "githubcopilot.com");
            R(Cat.Service, "Dropbox", "Dropbox sync", "Files in folders you sync.", "dropbox.com", "dropboxapi.com");
            R(Cat.Service, "Cloudflare", "Cloudflare network", "A website or app served through Cloudflare.", "cloudflare.com", "cloudflare.net", "cloudflare-dns.com");

            // ---------------- Linux distributions & desktops ----------------
            R(Cat.Telemetry, "Canonical", "Ubuntu Insights / Ubuntu Report",
              "The opt-in Ubuntu system report: hardware, Ubuntu version, desktop, language and install details. If you declined, only an opt-out flag is sent.",
              "metrics.ubuntu.com", "insights.ubuntu.com");
            R(Cat.Crash, "Canonical", "Ubuntu error tracker (Whoopsie)",
              "Crash reports from Apport: program, package versions, stack trace and sometimes a memory dump, with a machine ID.",
              "daisy.ubuntu.com", "errors.ubuntu.com");
            R(Cat.Telemetry, "Debian / Ubuntu", "Popularity contest (popcon)",
              "Your list of installed packages and when each was last used, with a random host ID.",
              "popcon.ubuntu.com", "popcon.debian.org");
            R(Cat.Content, "Canonical", "Ubuntu MOTD & APT news",
              "Login and apt news. The request's user agent carries your Ubuntu version, CPU architecture, uptime and cloud ID.",
              "motd.ubuntu.com");
            R(Cat.Service, "Canonical", "Connectivity check",
              "A tiny test request that tells NetworkManager whether you're online or behind a Wi-Fi login page.",
              "connectivity-check.ubuntu.com", "nmcheck.gnome.org", "network-test.debian.org", "conncheck.opensuse.org");
            R(Cat.Updates, "Canonical", "Snap Store",
              "Your installed snaps, their versions and a device ID, used to deliver updates.",
              "snapcraft.io", "api.snapcraft.io", "snapcraftcontent.com");
            R(Cat.Updates, "Linux distribution", "Package updates",
              "Your release and architecture, used to download package lists and updates.",
              "archive.ubuntu.com", "security.ubuntu.com", "ports.ubuntu.com", "changelogs.ubuntu.com", "ppa.launchpadcontent.net", "esm.ubuntu.com",
              "deb.debian.org", "security.debian.org", "dl.fedoraproject.org", "download.fedoraproject.org", "mirrors.fedoraproject.org",
              "archlinux.org", "geo.mirror.pkgbuild.com", "download.opensuse.org", "flathub.org", "dl.flathub.org", "fwupd.org", "cdn.fwupd.org");
            R(Cat.Telemetry, "Arch Linux", "pkgstats",
              "Your list of installed packages, mirror, CPU architecture and approximate country.",
              "pkgstats.archlinux.de");
            R(Cat.Crash, "Fedora", "ABRT / FAF crash reports",
              "Backtraces, package versions and system details of crashed programs.",
              "retrace.fedoraproject.org", "abrt.fedoraproject.org", "faf.fedoraproject.org");
            R(Cat.YourData, "Location service", "Wi-Fi geolocation (GeoClue)",
              "Nearby Wi-Fi networks and your IP address, used to work out where your computer is.",
              "beacondb.net", "api.beacondb.net", "location.services.mozilla.com");
            R(Cat.Service, "GNOME", "GNOME services", "Extensions, software ratings and weather.", "gnome.org", "extensions.gnome.org", "odrs.gnome.org");
            R(Cat.Service, "Canonical", "Ubuntu services", "Ubuntu Pro, Livepatch and Launchpad.", "ubuntu.com", "canonical.com", "launchpad.net");

            R(Cat.Cdn, "CDN", "Content delivery network",
              "Downloads of web pages, images, video or updates from a cache server. These usually carry little personal data.",
              "akamaiedge.net", "akamaized.net", "akamai.net", "akamaitechnologies.com", "akamaihd.net", "edgekey.net", "edgesuite.net",
              "cloudfront.net", "fastly.net", "fastlylb.net", "llnwd.net", "edgecastcdn.net", "jsdelivr.net", "cdn77.org", "b-cdn.net");

            Rules.Sort((a, b) => b.Pattern.TrimStart('*').Length.CompareTo(a.Pattern.TrimStart('*').Length));

            // ---------------- Per-app advice ----------------
            A("Microsoft Compatibility Telemetry. It scans your installed programs, drivers and hardware and uploads an inventory so Microsoft can check upgrade compatibility.",
              "Turn off \"Telemetry scheduled tasks\" in the Privacy settings tab. That stops the tasks that launch this program.", "tasks", false, "compattelrunner.exe");
            A("Device Census. It collects details about your hardware and configuration for Windows diagnostic data.",
              "Turn off \"Telemetry scheduled tasks\" in the Privacy settings tab.", "tasks", false, "devicecensus.exe");
            A("Windows Error Reporting. It uploads crash and hang reports.",
              "Turn off Windows Error Reporting in the Privacy settings tab.", "wer", false, "wermgr.exe", "werfault.exe", "wersvc");
            A("Connected User Experiences and Telemetry. This is the Windows service that uploads diagnostic data.",
              "Turn off the telemetry service and lower the diagnostic data level in the Privacy settings tab.", "diagtrack", false, "svc:diagtrack");
            A("Windows Search. With web search on, what you type into Start is sent to Bing.",
              "Turn off \"Web results in Start search\" in the Privacy settings tab.", "websearch", false, "searchhost.exe", "searchapp.exe", "searchui.exe");
            A("The Widgets board. It loads the MSN news feed, weather and ads.",
              "Turn off \"Widgets & news feed\" in the Privacy settings tab, or hide Widgets in Taskbar settings.", "widgets", false, "widgets.exe", "widgetservice.exe", "webexperiencehostapp.exe");
            A("Microsoft Edge. Besides the websites you open, it sends browser diagnostic data and, by default, data for personalised ads and shopping features.",
              "Apply the \"Microsoft Edge\" fix in the Privacy settings tab, or go to edge://settings/privacy and turn off optional diagnostic data and personalisation.", "edge", false, "msedge.exe", "msedge");
            A("Microsoft Edge WebView2, the Edge engine built into other apps (Widgets, Teams, Outlook and others). Its traffic belongs to whichever app is using it.",
              "Its diagnostic data follows your Edge and Windows settings. Apply the \"Microsoft Edge\" and \"Diagnostic data\" fixes in the Privacy settings tab.", "edge", false, "msedgewebview2.exe");
            A("Google Chrome. Besides the websites you open, it reports usage statistics, takes part in Google's feature experiments, and loads the ads and analytics that web pages include.", "Apply the \"Google Chrome\" fix in the Privacy settings tab, or go to chrome://settings/syncSetup and turn off \"Help improve Chrome's features and performance\" and \"Make searches and browsing better\".", "chrome", false, "chrome.exe", "chrome", "google-chrome");
            A("Mozilla Firefox. It reports technical and interaction data and can enrol you in studies.", "Apply the \"Mozilla Firefox\" fix in the Privacy settings tab, or go to Settings, then Privacy & Security, and untick everything under \"Firefox Data Collection and Use\".", "firefox", false, "firefox.exe", "firefox", "firefox-bin");
            A("Visual Studio Code. It sends usage and error telemetry through Microsoft's 1DS pipeline. Extensions can send their own.",
              "Apply the \"VS Code\" fix in the Privacy settings tab, which sets telemetry.telemetryLevel to \"off\".", "vscode", false, "code.exe", "code");
            A("Microsoft 365 (Office). It sends diagnostic data and uses \"connected experiences\" that analyse your content.",
              "Apply the \"Microsoft 365 / Office\" fix in the Privacy settings tab, or in any Office app go to File, Account, Account Privacy, Manage Settings.", "office", false,
              "winword.exe", "excel.exe", "powerpnt.exe", "outlook.exe", "onenote.exe", "msaccess.exe", "officeclicktorun.exe", "msoia.exe", "olk.exe");
            A("OneDrive. It syncs your files, which is expected, and also sends usage telemetry through Microsoft's diagnostic pipeline.",
              "Lowering Windows diagnostic data reduces OneDrive's telemetry. To stop OneDrive completely, unlink this PC in OneDrive's settings.", "diag-level", false, "onedrive.exe");
            A("Microsoft Teams. Besides chat and calls, it reports usage and experiment data to Microsoft.", "Teams follows your Microsoft 365 privacy settings. Apply the Office fix in the Privacy settings tab, and turn off optional diagnostic data in Teams' Settings, under Privacy.", "office", false, "ms-teams.exe", "teams.exe");
            A("NVIDIA's driver helper and the NVIDIA App / GeForce Experience.",
              "Apply the \"NVIDIA\" item in the Privacy settings tab. In the NVIDIA App, open Settings, then Privacy, and turn off data sharing.", "nvidia", false,
              "nvcontainer.exe", "nvidia app.exe", "nvidia share.exe", "nvdisplay.container.exe", "nvidia web helper.exe", "nvtelemetrycontainer.exe");
            A("Discord. Its analytics go to discord.com alongside normal chat traffic.",
              "In Discord, open User Settings, then Data & Privacy, and turn off \"Use data to improve Discord\" and \"Use data to customise my Discord experience\".", null, false, "discord.exe", "discord", "Discord");
            A("Spotify. It streams music and reports your listening activity, which is used for recommendations and ads.", "Open your Spotify account page and, under Privacy settings, turn off \"Process my personal data for tailored ads\".", null, false, "spotify.exe", "spotify");
            A("Steam. It mostly talks to Valve's store, community and download servers.",
              "Decline the Steam Hardware & Software Survey when you're asked. Steam's other traffic is needed for it to work.", null, false, "steam.exe", "steamwebhelper.exe", "steamservice.exe", "steam", "steamwebhelper");
            A("Windows Explorer. It loads OneDrive status, recommended files and Start suggestions.",
              "Turn off \"Suggestions & promoted content\" in the Privacy settings tab.", "suggestions", true, "explorer.exe");
            A("SmartScreen. It checks downloads and apps against Microsoft's malware reputation lists.",
              "This is a security feature, and we recommend keeping it on.", null, true, "smartscreen.exe");
            A("Microsoft Defender Antivirus.",
              "Keep it on. To stop automatic file uploads, see \"Defender sample submission\" in the Privacy settings tab.", "defender-samples", true, "msmpeng.exe", "mpdefendercoreservice.exe", "nissrv.exe");
            A("Delivery Optimization. It downloads updates in pieces, and can upload them to other PCs.",
              "Set peer sharing to off in the Privacy settings tab (\"Delivery Optimization\").", "delivery-opt", true, "svc:dosvc");
            A("Windows Update. It keeps your PC patched.", "Keep this on. Blocking it leaves your PC without security fixes.", null, true, "svc:wuauserv", "svc:usosvc", "svc:bits", "tiworker.exe", "musnotification.exe", "mousocoreworker.exe");
            A("Connected Devices Platform. It syncs activity history, clipboard and nearby sharing.",
              "Turn off Activity history and Clipboard sync in the Privacy settings tab.", "activity", false, "svc:cdpusersvc", "svc:cdpsvc");
            A("Geolocation service. It works out where your PC is for apps that ask.", "Turn off Location in the Privacy settings tab if you don't need it.", "location", false, "svc:lfsvc");
            A(".NET SDK command line. It reports which commands you run, with a hashed machine ID.", "Apply the \".NET SDK\" fix in the Privacy settings tab (sets DOTNET_CLI_TELEMETRY_OPTOUT=1).", "dotnet", false, "dotnet.exe", "dotnet");
            A("PowerShell 7. It reports startup telemetry (version, OS, how it was started).", "Apply the \"PowerShell 7\" fix in the Privacy settings tab (sets POWERSHELL_TELEMETRY_OPTOUT=1).", "pwsh", false, "pwsh.exe", "pwsh");
            A("Whoopsie, Ubuntu's crash report uploader.", "Turn off \"Ubuntu error reports\" in the Privacy settings tab.", "ubuntu-crash", false, "svc:whoopsie.service", "whoopsie");
            A("Ubuntu's message-of-the-day news fetcher.", "Turn off \"Ubuntu MOTD & APT news\" in the Privacy settings tab.", "motd-news", false, "svc:motd-news.service", "svc:apt-news.service");
            A("Ubuntu Insights, the opt-in system report uploader.", "Turn off \"Ubuntu Insights\" in the Privacy settings tab.", "ubuntu-insights", false, "ubuntu-insights", "ubuntu-report");
            A("Arch Linux package statistics.", "Turn off \"Arch pkgstats\" in the Privacy settings tab.", "pkgstats", false, "pkgstats", "svc:pkgstats.service");
            A("Popularity contest upload.", "Turn off \"Popularity contest\" in the Privacy settings tab.", "popcon", false, "popcon-upload", "popularity-contest");
            A("NetworkManager. It manages your connections and runs the connectivity check.", "Turn off \"Network connectivity checking\" in the Privacy settings tab if you don't need Wi-Fi login page detection.", "nm-connectivity", true, "svc:networkmanager.service", "NetworkManager");
            A("GeoClue, the location service.", "Turn off Location services in the Privacy settings tab if you don't need them.", "location", false, "svc:geoclue.service", "geoclue");
            A("snapd. It installs and updates Snap packages.", "This keeps your snaps updated. You can stop it by removing snapd, which also removes all Snap apps.", null, true, "svc:snapd.service", "snapd");
            A("PackageKit / your software updater.", "This checks for system updates. Keep it on.", null, true, "svc:packagekit.service", "packagekitd", "svc:apt-daily.service", "svc:fwupd.service", "fwupd", "gnome-software");
            A("ABRT, Fedora's crash reporter.", "Turn off \"ABRT crash reporting\" in the Privacy settings tab.", "abrt", false, "svc:abrtd.service", "abrtd");
            A("Processes that belong to other users or to the system. Linux hides their details from normal programs.",
              "Click \"Enable full view\" and enter your password to see which programs these are.", null, true, "system-hidden");
            A("Thunderbird. It sends Mozilla telemetry, like Firefox.", "Settings > Privacy & Security > Thunderbird Data Collection and Use: untick everything.", null, false, "thunderbird");
            A("A core Windows process.", "Blocking it can break Windows. Use the Privacy settings tab instead.", null, true, "system", "lsass.exe", "services.exe", "svchost.exe", "wininit.exe", "csrss.exe");
        }

        public static DomainInfo Lookup(string host, string ip)
        {
            if (string.IsNullOrEmpty(host))
                return new DomainInfo { Owner = "Unknown", Service = "Unresolved address " + ip, Cat = Cat.Unknown, Pattern = "",
                    Shares = "No hostname was found for this address. The app may use encrypted DNS or a hard-coded IP, so Telemetry Radar can't tell what it is." };
            host = host.TrimEnd('.').ToLowerInvariant();
            DomainInfo d;
            lock (Cache)
            {
                if (Cache.TryGetValue(host, out d)) return d;
            }
            foreach (var r in Rules)
            {
                bool m;
                if (r.Pattern.StartsWith("*")) m = host.EndsWith(r.Pattern.Substring(1));
                else m = host == r.Pattern || host.EndsWith("." + r.Pattern);
                if (m) { d = r; break; }
            }
            if (d == null)
                d = new DomainInfo { Owner = RegistrableDomain(host), Service = "Unrecognised server", Cat = Cat.Unknown, Pattern = "",
                    Shares = "This server isn't in Telemetry Radar's database. It may be the app's own server, such as for logins, content or updates." };
            lock (Cache) Cache[host] = d;
            return d;
        }

        public static string RegistrableDomain(string host)
        {
            var parts = host.Split('.');
            if (parts.Length <= 2) return host;
            string last2 = parts[parts.Length - 2] + "." + parts[parts.Length - 1];
            var twoLevel = new[] { "co.uk", "com.au", "co.jp", "com.br", "co.in", "com.cn", "co.kr", "com.tr", "com.ro" };
            if (twoLevel.Contains(last2) && parts.Length >= 3) return parts[parts.Length - 3] + "." + last2;
            return last2;
        }

        public static AppAdvice AdviceFor(string exeName, string services)
        {
            AppAdvice a;
            if (!string.IsNullOrEmpty(services))
            {
                foreach (var s in services.Split(','))
                    if (Apps.TryGetValue("svc:" + s.Trim(), out a)) return a;
            }
            if (exeName != null && Apps.TryGetValue(exeName, out a)) return a;
            return null;
        }
    }
}
