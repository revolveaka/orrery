using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Orrery.Core;

namespace Orrery.Control
{
    /// <summary>Services manager. Microsoft services can only be changed if they are on the short reviewed list below.</summary>
    public static class Services
    {
        sealed class Known { public string Purpose, Advice; public int Suggest; }
        // start types: 2 automatic, 3 manual, 4 disabled. "Manual" still lets Windows start the service when something asks for it.
        static readonly Dictionary<string, Known> Reviewed = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase) {
            {"DiagTrack", K("Sends Windows diagnostic and usage data to Microsoft.","Safe to set to Manual if you do not take part in Insider builds or organisation reporting.",3)},
            {"dmwappushservice", K("Routes device-management push messages, used with telemetry and company-managed PCs.","Leave on Manual. Not needed on a home PC.",3)},
            {"MapsBroker", K("Downloads offline maps for the Maps app.","Manual is fine unless you use offline maps.",3)},
            {"Fax", K("Sends and receives faxes through a modem.","Manual. Almost nobody needs it.",3)},
            {"RetailDemo", K("Shop display demo mode.","Manual. Never used on a home PC.",3)},
            {"WMPNetworkSvc", K("Shares Windows Media Player libraries over your network.","Manual unless you stream from Media Player.",3)},
            {"RemoteRegistry", K("Lets other computers edit this PC's registry.","Disabled is the safest choice at home.",4)},
            {"PhoneSvc", K("Keeps telephony state for apps that place calls.","Manual is the default.",3)},
            {"WpcMonSvc", K("Microsoft Family parental controls.","Manual. Keep it if a family group manages this PC.",3)},
            {"wisvc", K("Windows Insider preview builds.","Manual unless you are an Insider.",3)},
            {"lfsvc", K("Gives apps your location.","Manual. Weather, Maps and Find my device use it.",3)},
            {"WSearch", K("Indexes files so Start and Explorer search is fast.","Keep it on an SSD. On a slow hard disk, Manual reduces background disk use but makes search slow.",2)},
            {"SysMain", K("Preloads apps you use often into spare memory.","Keep it. Turning it off rarely helps and can slow app launches.",2)},
            {"Spooler", K("Handles printing, including 'Print to PDF'.","Set to Manual only if you never print.",2)},
            {"bthserv", K("Bluetooth connections.","Leave alone if you use any Bluetooth device.",3)},
            {"XblAuthManager", K("Signs you in to Xbox Live for games.","Leave on Manual. Minecraft, Game Pass and many Store games need it.",3)},
            {"XblGameSave", K("Syncs Xbox cloud saves.","Leave on Manual. Disabling it can lose progress between PCs.",3)},
            {"XboxNetApiSvc", K("Xbox Live multiplayer networking.","Leave on Manual.",3)},
            {"WerSvc", K("Sends crash reports to Microsoft.","Manual is the default.",3)},
        };
        static Known K(string p, string a, int s) { return new Known { Purpose = p, Advice = a, Suggest = s }; }
        static readonly Regex Guard = new Regex(@"defender|antivir|anti-?virus|security|malware|firewall|avast|avg |bitdefender|kaspersky|eset|norton|mcafee|sophos|crowdstrike|sentinel|webroot|anti-?cheat|battleye|BEService|vanguard|^vgc$|faceit|nvidia|^nv|amd |radeon|intel|realtek|audio|driver|synaptics|display|bluetooth|wireless|wlan|ethernet|killer|thermal|hotkey|chipset|storage|raid|backup|vpn", RegexOptions.IgnoreCase);

        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenSCManagerW(string m, string d, uint a);
        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenServiceW(IntPtr sc, string n, uint a);
        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ChangeServiceConfigW(IntPtr s, uint type, uint start, uint err, string path, string grp, IntPtr tag, string dep, string acct, string pw, string disp);
        [DllImport("advapi32")] static extern bool CloseServiceHandle(IntPtr h);
        static string Key(string n) { if (!Regex.IsMatch(n ?? "", @"^[\w .$@{}()\-]{1,256}$")) throw new ArgumentException("Bad service name."); return @"HKLM\SYSTEM\CurrentControlSet\Services\" + n; }

        public static string Label(int s) { return s == 2 ? "Automatic" : s == 3 ? "Manual" : s == 4 ? "Disabled" : "System"; }
        public static int StartType(string name) { var v = Win.RegInt(Key(name), "Start"); if (v == null) throw new ArgumentException("There is no service called " + name + "."); return v.Value; }

        /// <returns>null when the service may be changed, otherwise the reason it may not</returns>
        public static string Lock(string name)
        {
            string k = Key(name); int type = Win.RegInt(k, "Type") ?? 0; if ((type & 0x30) == 0) return "Driver or kernel component";
            if (Reviewed.ContainsKey(name)) return null;
            string path = Environment.ExpandEnvironmentVariables(Win.RegStr(k, "ImagePath") ?? "").Trim('"', ' '), disp = Win.Indirect(Win.RegStr(k, "DisplayName")) ?? name;
            if (path.Length == 0 || path.StartsWith(Win.WinDir, StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\SystemRoot", StringComparison.OrdinalIgnoreCase) || path.StartsWith("system32", StringComparison.OrdinalIgnoreCase)) return "Windows component";
            if (Guard.IsMatch(name + " " + disp + " " + path)) return "Security, driver or anti-cheat";
            return null;
        }
        public static void Set(string name, int start, bool stop) { Privileged.Admin.Call("service.set", J.Of("name", name, "start", start, "stop", stop)); }
        internal static void WriteElevated(J a)
        {
            string name = a.Str("name"); int start = a.Int("start"); if (start < 2 || start > 4) throw new ArgumentException("Bad start type."); string why = Lock(name); if (why != null) throw new InvalidOperationException(name + " is locked: " + why + ".");
            IntPtr sc = OpenSCManagerW(null, null, 1); if (sc == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr s = OpenServiceW(sc, name, 2); if (s == IntPtr.Zero) throw new Win32Exception();
                try { if (!ChangeServiceConfigW(s, uint.MaxValue, (uint)start, uint.MaxValue, null, null, IntPtr.Zero, null, null, null, null)) throw new Win32Exception(); } finally { CloseServiceHandle(s); }
            }
            finally { CloseServiceHandle(sc); }
            if (a.Bool("stop")) try { Stop(name); } catch (Exception e) { Log.Warn(name + " keeps running until restart: " + e.Message); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Stop(string n) { using (var c = new ServiceController(n)) if (c.CanStop && c.DependentServices.All(d => d.Status == ServiceControllerStatus.Stopped)) { c.Stop(); c.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } }

        public static List<object> All(List<Monitoring.Proc> procs)
        {
            var mem = procs.ToDictionary(p => p.Pid, p => p.PrivateBytes); var rows = Wmi.Query(@"root\cimv2", "SELECT Name,DisplayName,Description,State,PathName,ProcessId FROM Win32_Service");
            var shared = rows.Where(r => r.Int("ProcessId") > 0).GroupBy(r => r.Int("ProcessId")).ToDictionary(g => g.Key, g => g.Count());
            return rows.Select(r =>
            {
                string n = r.Str("Name"); string why; int st; try { why = Lock(n); st = StartType(n); } catch (ArgumentException) { return null; }
                Known k; Reviewed.TryGetValue(n, out k); int pid = r.Int("ProcessId");
                var j = J.Of("name", n, "title", r.Str("DisplayName") ?? n, "description", k != null ? k.Purpose : r.Str("Description"), "advice", k == null ? null : k.Advice, "suggest", k == null ? (object)null : k.Suggest, "start", st, "running", r.Str("State") == "Running", "locked", why, "reviewed", k != null, "windows", why == "Windows component" || k != null);
                if (pid > 0 && shared[pid] == 1 && mem.ContainsKey(pid)) j["ram"] = mem[pid]; return (object)j;
            }).Where(x => x != null).OrderBy(x => ((J)x).Str("locked") != null).ThenBy(x => ((J)x).Str("title"), StringComparer.OrdinalIgnoreCase).ToList();
        }
        /// <summary>Reviewed services whose start type is more eager than the suggestion.</summary>
        public static List<J> Suggestions()
        {
            var r = new List<J>();
            foreach (var k in Reviewed) { var v = Win.RegInt(Key(k.Key), "Start"); if (v != null && v < k.Value.Suggest) r.Add(J.Of("name", k.Key, "title", Win.Indirect(Win.RegStr(Key(k.Key), "DisplayName")) ?? k.Key, "start", v.Value, "suggest", k.Value.Suggest, "purpose", k.Value.Purpose, "advice", k.Value.Advice)); }
            return r;
        }
    }
}
