using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Orrery.Core;
using Orrery.Monitoring;

namespace Orrery.Network
{
    public static class Probe
    {
        static readonly Regex Host = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9.\-:]{0,252}[A-Za-z0-9])?$");
        public static bool ValidHost(string h) { return h != null && Host.IsMatch(h); }
        /// <summary>Real ICMP probes. Jitter is the mean difference between neighbouring replies.</summary>
        public static J Ping(string host, int count, Action<int, double> progress = null)
        {
            if (!ValidHost(host)) throw new ArgumentException("Enter a host name or IP address."); count = Math.Max(4, Math.Min(200, count)); var ok = new List<double>(); var all = new List<object>(); string err = null;
            using (var p = new Ping())
                for (int i = 0; i < count; i++)
                {
                    double ms = -1; try { var r = p.Send(host, 1000, new byte[32], new PingOptions(128, true)); if (r.Status == IPStatus.Success) ms = r.RoundtripTime; else err = r.Status.ToString(); } catch (PingException e) { err = e.InnerException != null ? e.InnerException.Message : e.Message; }
                    if (ms >= 0) ok.Add(ms); all.Add(ms < 0 ? null : (object)ms); if (progress != null) progress(i + 1, ms); if (i < count - 1) Thread.Sleep(120); if (i == 3 && ok.Count == 0) { count = 4; break; }
                }
            var j = J.Of("host", host, "sent", all.Count, "received", ok.Count, "loss", 100.0 * (all.Count - ok.Count) / all.Count, "samples", all);
            if (ok.Count > 0) { j["min"] = ok.Min(); j["avg"] = ok.Average(); j["max"] = ok.Max(); j["jitter"] = ok.Count > 1 ? ok.Zip(ok.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0; } else j["error"] = err ?? "No reply"; return j;
        }
        public static string Gateway() { var n = Telemetry.Primary(); var g = n == null ? null : n.GetIPProperties().GatewayAddresses.Select(x => x.Address).FirstOrDefault(a => a != null && a.AddressFamily == AddressFamily.InterNetwork); return g == null ? null : g.ToString(); }

        /// <summary>Splits trouble between your own network and the internet by testing the router and an outside host.</summary>
        public static J Diagnose(string target, Action<string> step)
        {
            var notes = new List<object>(); var n = Telemetry.Primary(); if (n == null) return J.Of("notes", new List<object> { J.Of("level", "critical", "text", "No active network connection.") });
            string gw = Gateway(); J lan = null, wan; if (gw != null) { step("Testing your router"); lan = Ping(gw, 30); } step("Testing " + target); wan = Ping(target, 30); step("Resolving names"); double dns = -1; try { var sw = Stopwatch.StartNew(); System.Net.Dns.GetHostAddresses("www.msftconnecttest.com"); dns = sw.Elapsed.TotalMilliseconds; } catch (SocketException) { }
            bool wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            if (lan != null && lan.Int("received") == 0) notes.Add(J.Of("level", "info", "text", "Your router does not answer ping, so the local part cannot be measured separately."));
            else if (lan != null && (lan.Num("loss") > 0 || lan.Num("jitter") > 5 || lan.Num("max") > 40)) notes.Add(J.Of("level", "warn", "text", "The link to your own router is unstable. " + (wifi ? "Wi-Fi is the likely cause: try a cable or the 5/6 GHz band." : "Check the cable and the router port.")));
            else if (lan != null) notes.Add(J.Of("level", "ok", "text", "The link to your router is stable."));
            if (wan.Int("received") == 0) notes.Add(J.Of("level", "critical", "text", target + " did not answer. It may block ping, or the internet connection is down.")); else if (wan.Num("loss") > 0) notes.Add(J.Of("level", "warn", "text", "Packets are being lost on the way to " + target + ". If the router link is clean, contact your provider.")); else if (wan.Num("jitter") > 10) notes.Add(J.Of("level", "warn", "text", "Latency is uneven. Downloads or uploads on your network are a common cause.")); else notes.Add(J.Of("level", "ok", "text", "No packet loss and steady latency to " + target + "."));
            if (dns < 0) notes.Add(J.Of("level", "critical", "text", "Name lookup failed. Your DNS server is not responding.")); else if (dns > 150) notes.Add(J.Of("level", "warn", "text", "Name lookup is slow. A different DNS server could make pages start loading sooner. It will not change in-game ping."));
            if (!wifi && n.Speed > 0 && n.Speed <= 100000000) notes.Add(J.Of("level", "warn", "text", "Your cable link runs at 100 Mbit/s. A damaged or old cable often causes this on gigabit ports."));
            return J.Of("router", lan, "internet", wan, "dnsMs", dns < 0 ? (object)null : dns, "notes", notes);
        }
        public static J Adapter()
        {
            var n = Telemetry.Primary(); if (n == null) return null; var ip = n.GetIPProperties(); var np = NicPower.Read(); var cur = Dns.Current();
            var tcp = Wmi.Query(@"root\StandardCimv2", "SELECT SettingName,AutoTuningLevelLocal,CongestionProvider,EcnCapability,Timestamps FROM MSFT_NetTCPSetting").FirstOrDefault(x => x.Str("SettingName") == "Internet"); string[] at = { "Disabled", "Highly restricted", "Restricted", "Normal", "Experimental" }; 
            return J.Of("name", n.Name, "adapter", n.Description, "type", n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet", "linkMbps", n.Speed > 0 ? n.Speed / 1e6 : 0, "ipv4", ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => (object)a.Address.ToString()).ToList(), "gateway", Gateway(), "dns", ip.DnsAddresses.Select(a => (object)a.ToString()).ToList(), "dnsAuto", cur.Arr("v4").Count == 0, "power", np == null ? null : (object)np.Bool("allow"),
                "tcp", tcp == null ? null : J.Of("autotuning", tcp.Get("AutoTuningLevelLocal") == null ? null : at[Math.Min(4, Math.Max(0, tcp.Int("AutoTuningLevelLocal")))], "congestion", new[] { "Default", "None", "CTCP", "DCTCP", "LEDBAT", "CUBIC", "BBR2" }.ElementAtOrDefault(tcp.Int("CongestionProvider"))));
        }
    }

    public static class Dns
    {
        public static readonly List<J> Profiles = new List<J> {
            J.Of("id","auto","title","Automatic","note","Whatever your router hands out. The Windows default.","v4",new List<object>(),"v6",new List<object>()),
            J.Of("id","cloudflare","title","Cloudflare","note","Fast, short log retention.","v4",new List<object>{"1.1.1.1","1.0.0.1"},"v6",new List<object>{"2606:4700:4700::1111","2606:4700:4700::1001"}),
            J.Of("id","google","title","Google","note","Widely available.","v4",new List<object>{"8.8.8.8","8.8.4.4"},"v6",new List<object>{"2001:4860:4860::8888","2001:4860:4860::8844"}),
            J.Of("id","quad9","title","Quad9","note","Blocks known malicious sites.","v4",new List<object>{"9.9.9.9","149.112.112.112"},"v6",new List<object>{"2620:fe::fe","2620:fe::9"}),
        };
        public static J Current()
        {
            var n = Telemetry.Primary(); if (n == null) throw new InvalidOperationException("No active network adapter.");
            return J.Of("guid", n.Id, "index", n.GetIPProperties().GetIPv4Properties().Index, "v4", Static(n.Id, "Tcpip"), "v6", Static(n.Id, "Tcpip6"));
        }
        static List<object> Static(string g, string fam) { return (Win.RegStr(@"HKLM\SYSTEM\CurrentControlSet\Services\" + fam + @"\Parameters\Interfaces\" + g, "NameServer") ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Cast<object>().ToList(); }
        public static void Set(J s) { Privileged.Admin.Call("dns.set", s); try { Win.Run(Win.Tool("ipconfig.exe"), "/flushdns", 10000); } catch (Exception e) { Log.Error("flushdns", e); } }
        internal static void WriteElevated(J a)
        {
            int idx = a.Int("index"); if (idx <= 0) throw new ArgumentException("Bad adapter."); var v4 = Check(a.Strs("v4"), AddressFamily.InterNetwork); var v6 = Check(a.Strs("v6"), AddressFamily.InterNetworkV6); Apply("ipv4", idx, v4, true); Apply("ipv6", idx, v6, false);
        }
        static List<string> Check(IEnumerable<string> l, AddressFamily f) { var r = l.Take(4).Select(s => { IPAddress ip; if (!IPAddress.TryParse(s, out ip) || ip.AddressFamily != f) throw new ArgumentException("'" + s + "' is not a valid DNS address."); return ip.ToString(); }).ToList(); return r; }
        static void Apply(string fam, int idx, List<string> l, bool must)
        {
            Action<string> sh = c => { var r = Win.Run(Win.Tool("netsh.exe"), "interface " + fam + " " + c, 20000); if (r.Code != 0) { string m = (r.Out + r.Err).Trim(); if (must) throw new InvalidOperationException("Windows refused the DNS change: " + m); Log.Warn(fam + " DNS: " + m); } };
            if (l.Count == 0) { sh("set dnsservers " + idx + " source=dhcp"); return; } sh("set dnsservers " + idx + " static " + l[0] + " primary validate=no"); for (int i = 1; i < l.Count; i++) sh("add dnsservers " + idx + " " + l[i] + " index=" + (i + 1) + " validate=no");
        }
        /// <summary>Times uncached-path lookups by querying each server directly over UDP.</summary>
        public static List<object> Benchmark()
        {
            string[] names = { "www.google.com", "store.steampowered.com", "www.youtube.com", "discord.com", "www.roblox.com", "www.microsoft.com" }; var servers = Profiles.Skip(1).Select(p => new { t = p.Str("title"), id = p.Str("id"), ip = p.Strs("v4").First() }).ToList(); string cur = Telemetry.Primary() == null ? null : Telemetry.Primary().GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).FirstOrDefault(); if (cur != null && servers.All(s => s.ip != cur)) servers.Insert(0, new { t = "Current", id = "current", ip = cur });
            return servers.AsParallel().Select(s => { var t = new List<double>(); int fail = 0; for (int r = 0; r < 2; r++) foreach (var n in names) { double ms = Query(s.ip, n); if (ms < 0) fail++; else t.Add(ms); } t.Sort(); return (object)J.Of("id", s.id, "title", s.t, "ip", s.ip, "median", t.Count == 0 ? (object)null : t[t.Count / 2], "worst", t.Count == 0 ? (object)null : t[t.Count - 1], "failed", fail, "isCurrent", s.ip == cur); }).OrderBy(x => ((J)x).Get("median") == null ? 1e9 : ((J)x).Num("median")).ToList();
        }
        public static byte[] BuildQuery(ushort id, string name) { var ms = new MemoryStream(); Action<int> w = v => { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }; w(id); w(0x0100); w(1); w(0); w(0); w(0); foreach (var p in name.Split('.')) { ms.WriteByte((byte)p.Length); foreach (char c in p) ms.WriteByte((byte)c); } ms.WriteByte(0); w(1); w(1); return ms.ToArray(); }
        static double Query(string ip, string name)
        {
            try { using (var u = new UdpClient()) { u.Client.ReceiveTimeout = 1500; ushort id = (ushort)new Random(Guid.NewGuid().GetHashCode()).Next(65536); var q = BuildQuery(id, name); u.Connect(ip, 53); var sw = Stopwatch.StartNew(); u.Send(q, q.Length); IPEndPoint ep = null; var r = u.Receive(ref ep); return r.Length > 12 && r[0] == q[0] && r[1] == q[1] ? sw.Elapsed.TotalMilliseconds : -1; } } catch (SocketException) { return -1; }
        }
    }

    /// <summary>The "allow the computer to turn off this device to save power" tick box.</summary>
    public static class NicPower
    {
        static string Pnp() { var n = Telemetry.Primary(); if (n == null) return null; var r = Wmi.Query(@"root\cimv2", "SELECT PNPDeviceID,GUID FROM Win32_NetworkAdapter WHERE GUID IS NOT NULL").FirstOrDefault(x => string.Equals(x.Str("GUID"), n.Id, StringComparison.OrdinalIgnoreCase)); return r == null ? null : r.Str("PNPDeviceID"); }
        public static J Read()
        {
            string p = Pnp(); if (p == null) return null; const string cls = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}"; var n = Telemetry.Primary();
            using (var k = Win.Open(cls)) { if (k == null) return null; foreach (var s in k.GetSubKeyNames().Where(x => x.Length == 4)) if (string.Equals(Win.RegStr(cls + "\\" + s, "NetCfgInstanceId"), n.Id, StringComparison.OrdinalIgnoreCase)) { var v = Win.RegInt(cls + "\\" + s, "PnPCapabilities"); return J.Of("pnp", p, "key", s, "raw", v, "allow", v == null || (v.Value & 0x10) == 0); } }
            return null;
        }
        public static void Set(J s) { Privileged.Admin.Call("nicpower.set", s); }
        internal static void WriteElevated(J a)
        {
            var cur = Read(); if (cur == null || cur.Str("pnp") != a.Str("pnp")) throw new InvalidOperationException("The network adapter changed. Nothing was written.");
            string key = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\" + cur.Str("key");
            if (a.ContainsKey("raw")) { Win.RegSet(key, "PnPCapabilities", a.Get("raw") == null ? null : (object)a.Int("raw")); return; }
            // 0x10 = "do not let Windows turn this device off"; 0x08 pairs with it in the device manager's own tick box
            int v = cur.Get("raw") == null ? 0 : cur.Int("raw"); Win.RegSet(key, "PnPCapabilities", a.Bool("allow") ? v & ~0x18 : v | 0x18);
        }
    }
}
