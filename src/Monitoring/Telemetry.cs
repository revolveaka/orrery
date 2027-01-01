using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using Orrery.Core;

namespace Orrery.Monitoring
{
    /// <summary>Static hardware facts. Collected once, on a background thread.</summary>
    public static class Hardware
    {
        static J _h; static readonly object Gate = new object();
        public static J Get(bool refresh = false) { lock (Gate) { if (_h == null || refresh) _h = Read(); return _h; } }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName; public short SpecVersion, DriverVersion, Size, DriverExtra; public int Fields, X, Y, Orientation, FixedOutput;
            public short Color, Duplex, YRes, TTOption, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName; public short LogPixels; public int Bpp, W, H, Flags, Hz, r1, r2, r3, r4, r5, r6, r7, r8;
        }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DevMode m);

        static J Read()
        {
            const string cpuKey = @"HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0", nt = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            var c = Wmi.Query(@"root\cimv2", "SELECT NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,L3CacheSize FROM Win32_Processor");
            var cpu = J.Of("name", (Win.RegStr(cpuKey, "ProcessorNameString") ?? "Unknown processor").Trim(), "threads", Environment.ProcessorCount, "baseMhz", Win.RegInt(cpuKey, "~MHz"));
            if (c.Count > 0) { cpu["cores"] = c.Sum(x => x.Int("NumberOfCores")); cpu["l3Kb"] = c.Sum(x => x.Int("L3CacheSize")); }

            var sticks = Wmi.Query(@"root\cimv2", "SELECT Capacity,Speed,ConfiguredClockSpeed,Manufacturer,DeviceLocator,SMBIOSMemoryType FROM Win32_PhysicalMemory");
            var ram = J.Of("sticks", sticks.Select(s => (object)J.Of("bytes", s.Num("Capacity"), "rated", s.Int("Speed"), "running", s.Int("ConfiguredClockSpeed"), "slot", s.Str("DeviceLocator"), "type", MemType(s.Int("SMBIOSMemoryType")))).ToList());

            var gpus = Gpu.Adapters().Select(g => (object)J.Of("name", g.Name, "vendor", g.Vendor, "vram", g.Vram, "shared", g.Shared, "driver", g.Driver, "driverDate", g.DriverDate)).ToList();

            var disks = new List<object>();
            var parts = Wmi.Query(@"root\Microsoft\Windows\Storage", "SELECT DiskNumber,DriveLetter FROM MSFT_Partition");
            foreach (var d in Wmi.Query(@"root\Microsoft\Windows\Storage", "SELECT DeviceId,FriendlyName,MediaType,BusType,HealthStatus,Size FROM MSFT_PhysicalDisk"))
            {
                int mt = d.Int("MediaType"), bt = d.Int("BusType"), hs = d.Int("HealthStatus", 5);
                var letters = parts.Where(p => p.Str("DiskNumber") == d.Str("DeviceId")).Select(p => Letter(p.Get("DriveLetter"))).Where(x => x != null).Cast<object>().ToList();
                disks.Add(J.Of("name", (d.Str("FriendlyName") ?? "Disk").Trim(), "kind", bt == 17 ? "NVMe SSD" : mt == 4 ? "SSD" : mt == 3 ? "Hard disk" : "Disk", "ssd", bt == 17 || mt == 4, "hdd", mt == 3, "health", hs == 0 ? "Healthy" : hs == 1 ? "Warning" : hs == 2 ? "Unhealthy" : null, "size", d.Num("Size"), "letters", letters));
            }

            var display = new J(); var cur = new DevMode(); cur.Size = (short)Marshal.SizeOf(typeof(DevMode));
            if (EnumDisplaySettingsW(null, -1, ref cur))
            {
                int best = cur.Hz; var m = new DevMode(); m.Size = cur.Size;
                for (int i = 0; EnumDisplaySettingsW(null, i, ref m); i++) if (m.W == cur.W && m.H == cur.H && m.Bpp == cur.Bpp && m.Hz > best) best = m.Hz;
                display = J.Of("w", cur.W, "h", cur.H, "hz", cur.Hz, "maxHz", best);
            }
            string prod = Win.RegStr(nt, "ProductName") ?? "Windows"; if (Win.IsWin11) prod = prod.Replace("Windows 10", "Windows 11"); // the registry still says 10 on 11
            var os = J.Of("name", prod, "version", Win.RegStr(nt, "DisplayVersion"), "build", Win.Build + "." + (Win.RegInt(nt, "UBR") ?? 0), "win11", Win.IsWin11);
            return J.Of("cpu", cpu, "ram", ram, "gpus", gpus, "disks", disks, "display", display, "os", os, "machine", Environment.MachineName);
        }
        static string Letter(object o) { if (o == null) return null; char c = o is char ? (char)o : (char)Convert.ToInt32(o); return char.IsLetter(c) ? c + ":" : null; }
        static string MemType(int t) { return t == 24 ? "DDR3" : t == 26 ? "DDR4" : t == 34 ? "DDR5" : t == 30 ? "LPDDR4" : t == 35 ? "LPDDR5" : null; }
    }

    /// <summary>The live sampler. One thread, one tick per second while visible, slower when hidden.</summary>
    public sealed class Telemetry : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct MemStatus { public uint Length, Load; public ulong Total, Avail, PageTotal, PageAvail, VTotal, VAvail, Ext; }
        [StructLayout(LayoutKind.Sequential)] struct PerfInfo { public uint cb; public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysTotal, PhysAvail, SysCache, KTotal, KPaged, KNonpaged, Page; public uint Handles, Procs, Threads; }
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("psapi")] static extern bool GetPerformanceInfo(out PerfInfo p, uint cb);
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32")] static extern ulong GetTickCount64();
        [StructLayout(LayoutKind.Sequential)] struct PowerStatus { public byte Ac, Flag, Percent, Saver; public int Life, Full; }
        [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out PowerStatus p);

        public readonly ProcessTable Processes = new ProcessTable();
        public event Action<J> Tick;
        public volatile bool Visible = true; public volatile bool GameRunning;
        public volatile string PingTarget = "1.1.1.1"; public volatile bool PingEnabled = true;

        readonly Pdh _pdh = new Pdh(); Thread _t; volatile bool _stop; J _last; readonly object _gate = new object();
        bool _hasUtil, _hasPerf, _hasGpu, _hasGpuMem, _hasTherm, _hasEnergy; long _pi, _pk, _pu; long _rx, _tx, _nt; string _nic;
        readonly Queue<double> _ping = new Queue<double>(); DateTime _nextPing = DateTime.MinValue; volatile bool _pinging;

        public J Last { get { lock (_gate) return _last; } }

        public void Start()
        {
            _hasUtil = _pdh.Add("util", @"\Processor Information(_Total)\% Processor Utility");
            _hasPerf = _pdh.Add("perf", @"\Processor Information(_Total)\% Processor Performance");
            _pdh.Add("basefreq", @"\Processor Information(_Total)\Processor Frequency"); _pdh.Add("cores", @"\Processor Information(*)\% Processor Time");
            _pdh.Add("dr", @"\PhysicalDisk(*)\Disk Read Bytes/sec"); _pdh.Add("dw", @"\PhysicalDisk(*)\Disk Write Bytes/sec"); _pdh.Add("di", @"\PhysicalDisk(*)\% Idle Time");
            _pdh.Add("pages", @"\Memory\Pages Input/sec");
            _hasGpu = _pdh.Add("gpu", @"\GPU Engine(*)\Utilization Percentage"); _hasGpuMem = _pdh.Add("gpumem", @"\GPU Adapter Memory(*)\Dedicated Usage");
            _hasTherm = _pdh.Add("therm", @"\Thermal Zone Information(*)\High Precision Temperature"); _hasEnergy = _pdh.Add("energy", @"\Energy Meter(*)\Power");
            _pdh.Collect(); GetSystemTimes(out _pi, out _pk, out _pu); Processes.Sample();
            _t = new Thread(Loop) { IsBackground = true, Name = "telemetry", Priority = ThreadPriority.BelowNormal }; _t.Start();
        }
        void Loop()
        {
            while (!_stop)
            {
                Thread.Sleep(Visible ? 1000 : GameRunning ? 2000 : 3000);
                try { var j = Sample(); lock (_gate) _last = j; var h = Tick; if (h != null) h(j); }
                catch (Exception e) { Log.Error("Telemetry tick", e); }
            }
        }

        public J Sample()
        {
            _pdh.Collect(); var procs = Processes.Sample(); var j = J.Of("t", (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds);

            long i, k, u; GetSystemTimes(out i, out k, out u); double total = (k - _pk) + (u - _pu), busy = total > 0 ? 100 * (1 - (i - _pi) / total) : 0; _pi = i; _pk = k; _pu = u;
            double? util = _hasUtil ? _pdh.Get("util") : null, perf = _hasPerf ? _pdh.Get("perf") : null, freq = _pdh.Get("basefreq");
            var cpu = J.Of("usage", Clamp(util ?? busy), "procs", procs.Count, "threads", procs.Sum(p => p.Threads), "handles", procs.Sum(p => p.Handles));
            double? mhz = freq ?? Win.RegInt(@"HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz"); if (mhz != null && mhz > 0) cpu["mhz"] = perf != null && perf > 0 ? mhz * perf / 100 : mhz;
            cpu["cores"] = _pdh.Array("cores").Where(x => x.Key.IndexOf("_Total", StringComparison.Ordinal) < 0).Select(x => new { p = x.Key.Split(','), x.Value }).Where(x => x.p.Length == 2).OrderBy(x => int.Parse(x.p[0])).ThenBy(x => int.Parse(x.p[1])).Select(x => (object)Clamp(x.Value)).ToList();
            if (_hasTherm) { var z = _pdh.Array("therm").Select(x => x.Value / 10 - 273.15).Where(x => x > 5 && x < 120).ToList(); if (z.Count > 0) { cpu["zoneTemp"] = z.Max(); cpu["zoneNote"] = "ACPI thermal zone: reported by the motherboard, may not be the CPU core."; } }
            if (_hasEnergy) { var e = _pdh.Array("energy").Where(x => x.Key.IndexOf("PKG", StringComparison.OrdinalIgnoreCase) >= 0).Sum(x => x.Value) / 1000; if (e > 0.1 && e < 1000) cpu["power"] = e; }
            j["cpu"] = cpu;

            var ms = new MemStatus { Length = 64 }; GlobalMemoryStatusEx(ref ms); PerfInfo pi; GetPerformanceInfo(out pi, 104); double pg = (double)pi.Page; double pin = _pdh.Get("pages") ?? 0;
            double commit = (double)pi.CommitTotal * pg, limit = (double)pi.CommitLimit * pg, availPct = ms.Total > 0 ? 100.0 * ms.Avail / ms.Total : 100, cPct = limit > 0 ? 100 * commit / limit : 0;
            string pressure = availPct < 6 || cPct > 93 ? "critical" : availPct < 15 || cPct > 82 || (pin > 800 && availPct < 25) ? "high" : availPct < 30 ? "moderate" : "low";
            j["ram"] = J.Of("total", ms.Total, "avail", ms.Avail, "used", ms.Total - ms.Avail, "usage", 100 - availPct, "commit", commit, "commitLimit", limit, "cached", (double)pi.SysCache * pg, "hardFaults", pin, "pressure", pressure);

            j["gpu"] = Part("graphics", () => GpuSample(procs)); j["disk"] = Part("drives", Disk); j["net"] = Part("network", Net);
            j["uptime"] = GetTickCount64() / 1000.0; PowerStatus ps; if (GetSystemPowerStatus(out ps)) j["power"] = J.Of("battery", (ps.Flag & 128) == 0 && ps.Flag != 255, "ac", ps.Ac == 1, "percent", ps.Percent == 255 ? (object)null : (int)ps.Percent);
            return j;
        }

        readonly HashSet<string> _warned = new HashSet<string>();
        /// <summary>One broken driver or adapter must only blank its own readout.</summary>
        J Part(string name, Func<J> f) { try { return f(); } catch (Exception e) { if (_warned.Add(name)) Log.Error("Live " + name + " data unavailable", e); return new J(); } }

        J GpuSample(List<Proc> procs)
        {
            var g = new J(); var ad = Gpu.Adapters().FirstOrDefault(); if (ad == null) return g;
            if (_hasGpu)
            {
                var engines = new Dictionary<string, double>(); var per = new Dictionary<int, Dictionary<string, double>>();
                foreach (var e in _pdh.Array("gpu"))
                {
                    if (e.Value <= 0) continue; int a = e.Key.IndexOf("luid_", StringComparison.Ordinal), pid; if (a < 5) continue;
                    string rest = e.Key.Substring(a); if (!int.TryParse(e.Key.Substring(4, a - 5), out pid)) continue;
                    Dictionary<string, double> d; if (!per.TryGetValue(pid, out d)) per[pid] = d = new Dictionary<string, double>(); Add(d, rest, e.Value);
                    if (rest.StartsWith(ad.LuidKey, StringComparison.OrdinalIgnoreCase)) Add(engines, rest, e.Value);
                }
                g["usage"] = engines.Count == 0 ? 0 : Clamp(engines.Values.Max());
                foreach (var p in procs) { Dictionary<string, double> d; if (per.TryGetValue(p.Pid, out d)) p.Gpu = Clamp(d.Values.Max()); }
            }
            g["vramTotal"] = ad.Vram;
            if (_hasGpuMem) { var m = _pdh.Array("gpumem").Where(x => x.Key.StartsWith(ad.LuidKey, StringComparison.OrdinalIgnoreCase)).ToList(); if (m.Count > 0) g["vramUsed"] = m.Sum(x => x.Value); }
            double? win = g.ContainsKey("usage") ? g.Num("usage") : (double?)null;
            foreach (var s in Gpu.Sensors(ad)) g[s.Key] = s.Value;
            if (win != null) g["usage"] = win; // the same figure Task Manager shows
            return g;
        }
        static void Add(Dictionary<string, double> d, string k, double v) { double o; d.TryGetValue(k, out o); d[k] = o + v; }

        J Disk()
        {
            var vols = new List<object>();
            foreach (var d in DriveInfo.GetDrives())
                try { if (d.DriveType == DriveType.Fixed && d.IsReady) vols.Add(J.Of("letter", d.Name.TrimEnd('\\'), "label", d.VolumeLabel, "total", d.TotalSize, "free", d.AvailableFreeSpace)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            var r = _pdh.Array("dr"); var w = _pdh.Array("dw").ToDictionary(x => x.Key, x => x.Value); var idle = _pdh.Array("di").ToDictionary(x => x.Key, x => x.Value);
            var act = r.Where(x => x.Key != "_Total").Select(x => (object)J.Of("id", x.Key, "read", x.Value, "write", w.ContainsKey(x.Key) ? w[x.Key] : 0, "active", idle.ContainsKey(x.Key) ? Clamp(100 - idle[x.Key]) : 0)).ToList();
            return J.Of("volumes", vols, "disks", act, "read", r.Where(x => x.Key != "_Total").Sum(x => x.Value), "write", w.Where(x => x.Key != "_Total").Sum(x => x.Value), "active", act.Count == 0 ? (object)null : act.Cast<J>().Max(x => x.Num("active")));
        }

        /// <summary>The adapter that carries the default route, ignoring tunnels and virtual switches.</summary>
        public static NetworkInterface Primary()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(n => { try { return n.GetIPProperties().GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(System.Net.IPAddress.Any)) ? 2 : 0; } catch (NetworkInformationException) { return 0; } })
                .ThenBy(n => n.Description.IndexOf("virtual", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0).FirstOrDefault();
        }
        J Net()
        {
            var n = Primary(); if (n == null) return J.Of("connected", false);
            var st = n.GetIPStatistics(); long now = System.Diagnostics.Stopwatch.GetTimestamp(); double dt = (now - _nt) / (double)System.Diagnostics.Stopwatch.Frequency;
            double down = 0, up = 0; if (_nic == n.Id && dt > 0) { down = Math.Max(0, (st.BytesReceived - _rx) / dt); up = Math.Max(0, (st.BytesSent - _tx) / dt); }
            _nic = n.Id; _rx = st.BytesReceived; _tx = st.BytesSent; _nt = now;
            if (PingEnabled && (Visible || GameRunning) && DateTime.UtcNow > _nextPing && !_pinging) PingOnce();
            var j = J.Of("connected", true, "name", n.Name, "adapter", n.Description, "wifi", n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, "linkMbps", n.Speed > 0 ? n.Speed / 1e6 : 0, "down", down, "up", up);
            lock (_ping) if (_ping.Count > 0) { var ok = _ping.Where(x => x >= 0).ToList(); if (ok.Count > 0) j["latency"] = ok.Last(); j["loss"] = 100.0 * (_ping.Count - ok.Count) / _ping.Count; j["lossSamples"] = _ping.Count; j["pingTarget"] = PingTarget; }
            return j;
        }
        async void PingOnce()
        {
            _pinging = true; _nextPing = DateTime.UtcNow.AddSeconds(4); double ms = -1;
            try { using (var p = new Ping()) { var r = await p.SendPingAsync(PingTarget, 1500).ConfigureAwait(false); if (r.Status == IPStatus.Success) ms = r.RoundtripTime; } }
            catch (Exception) { }
            lock (_ping) { _ping.Enqueue(ms); while (_ping.Count > 30) _ping.Dequeue(); }
            _pinging = false;
        }
        static double Clamp(double v) { return v < 0 ? 0 : v > 100 ? 100 : v; }
        public void Dispose() { _stop = true; if (_t != null) _t.Join(1500); _pdh.Dispose(); }
    }
}
