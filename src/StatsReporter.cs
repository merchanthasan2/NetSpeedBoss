using System;
using System.IO;
using System.Net;
using System.Threading;
using Microsoft.Win32;

namespace NetSpeedBoss
{
    /// <summary>
    /// Privacy-safe install/upgrade count reporter using GoatCounter public events.
    /// Sends only event name + app version when opted in; never sends personal data or usage logs.
    /// </summary>
    public static class StatsReporter
    {
        public const string EndpointUrl = "https://netspeedboss.goatcounter.com/count";
        const string RegKeyPath = @"Software\NetSpeedBoss";

        public static void SyncOptInRegistry(bool enabled)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RegKeyPath))
                {
                    if (k != null) k.SetValue("AnonymousStats", enabled ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        public static bool? ReadInstallerOptIn()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegKeyPath, false))
                {
                    if (k == null) return null;
                    object val = k.GetValue("AnonymousStats");
                    if (val is int) return ((int)val) != 0;
                }
            }
            catch { }
            return null;
        }

        public static void ReportLaunchOnceAsync(Settings s, Action saveSettings)
        {
            if (s == null) return;
            string curVer = Updater.CurrentVersionString();
            if (string.IsNullOrEmpty(curVer) || s.StatsReportedVersion == curVer) return;

            bool firstReport = string.IsNullOrEmpty(s.StatsReportedVersion);
            bool isStore = Updater.IsStoreApp();
            bool isSetup = Updater.IsInstalledBuild();

            s.StatsReportedVersion = curVer;
            if (saveSettings != null) saveSettings();

            // Setup installs already report install-setup / upgrade-setup from Inno Setup directly.
            if (isSetup || !s.AnonymousStats) return;

            string channel = isStore ? "store" : "portable";
            string ev = (firstReport ? "install-" : "upgrade-") + channel;
            string title = (firstReport ? "Install " : "Upgrade ") + channel + " v" + curVer;

            ThreadPool.QueueUserWorkItem(delegate { SendEvent(ev, title, curVer); });
        }

        static void SendEvent(string eventName, string title, string version)
        {
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                string url = EndpointUrl
                    + "?p=" + Uri.EscapeDataString(eventName)
                    + "&t=" + Uri.EscapeDataString(title)
                    + "&e=true";

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 3500;
                req.ReadWriteTimeout = 3500;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) NetSpeedBoss/" + version;
                req.Referer = "https://merchanthasan2.github.io/NetSpeedBoss/";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                {
                    if (st != null) st.ReadByte();
                }
            }
            catch { }
        }
    }
}
