using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Orrery.Core;

namespace Orrery.Gaming
{
    /// <summary>
    /// Counts frames from Event Tracing for Windows, the same source Intel PresentMon and CapFrameX use.
    /// Windows itself reports each "present"; nothing is injected into or read from the game.
    /// </summary>
    public static class FrameCapture
    {
        const string Session = "Orrery-Frames";
        static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3D9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Kernel = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void RecordCallback(IntPtr rec);
        [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong h, string name, IntPtr props);
        [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong h, string name, IntPtr props, uint code);
        [DllImport("advapi32")] static extern int EnableTraceEx2(ulong h, ref Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr prm);
        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32")] static extern int ProcessTrace(ulong[] h, uint n, IntPtr s, IntPtr e);
        [DllImport("advapi32")] static extern int CloseTrace(ulong h);

        const int PropSize = 120, NameBytes = 256; // EVENT_TRACE_PROPERTIES on x64
        const int LogfileSize = 448;               // EVENT_TRACE_LOGFILEW on x64
        static readonly object Gate = new object(); static ulong _ses, _trace = ulong.MaxValue; static RecordCallback _cb; static Thread _pump, _flush; static volatile bool _run;

        sealed class Stream { public readonly List<long> T = new List<long>(256); public int Rank; }
        static readonly Dictionary<int, Stream> Streams = new Dictionary<int, Stream>();

        static IntPtr Props() { IntPtr p = Marshal.AllocHGlobal(PropSize + NameBytes); for (int i = 0; i < PropSize + NameBytes; i += 4) Marshal.WriteInt32(p, i, 0); Marshal.WriteInt32(p, 0, PropSize + NameBytes); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000); Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 52, 8); Marshal.WriteInt32(p, 56, 64); Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 1); Marshal.WriteInt32(p, 116, PropSize); return p; }

        internal static void StartElevated()
        {
            lock (Gate)
            {
                if (_run) return; IntPtr p = Props();
                try
                {
                    ControlTraceW(0, Session, p, 1); // clear a session left behind by a crash
                    Marshal.FreeHGlobal(p); p = Props(); int r = StartTraceW(out _ses, Session, p); if (r != 0) throw new Win32Exception(r);
                }
                finally { Marshal.FreeHGlobal(p); }
                try
                {
                    Enable(Dxgi, 0, new ushort[] { 42, 55 }); Enable(D3D9, 0, new ushort[] { 1 }); Enable(Kernel, 0x8000000, new ushort[] { 184 });
                    _cb = OnEvent; IntPtr lf = Marshal.AllocHGlobal(LogfileSize), nm = Marshal.StringToHGlobalUni(Session); for (int i = 0; i < LogfileSize; i += 4) Marshal.WriteInt32(lf, i, 0);
                    Marshal.WriteIntPtr(lf, 8, nm); Marshal.WriteInt32(lf, 28, unchecked((int)0x10000100)); Marshal.WriteIntPtr(lf, 424, Marshal.GetFunctionPointerForDelegate(_cb));
                    _trace = OpenTraceW(lf); int err = Marshal.GetLastWin32Error(); Marshal.FreeHGlobal(lf); Marshal.FreeHGlobal(nm); if (_trace == ulong.MaxValue) throw new Win32Exception(err);
                }
                catch { Stop(); throw; }
                _run = true; lock (Streams) Streams.Clear();
                _pump = new Thread(() => { int r = ProcessTrace(new[] { _trace }, 1, IntPtr.Zero, IntPtr.Zero); if (r != 0) Log.Warn("Frame trace ended with code " + r); }) { IsBackground = true, Name = "etw", Priority = ThreadPriority.AboveNormal }; _pump.Start();
                _flush = new Thread(Flush) { IsBackground = true, Name = "etw-flush" }; _flush.Start(); Log.Info("Frame capture running");
            }
        }
        static void Enable(Guid g, ulong kw, ushort[] ids)
        {
            // EVENT_FILTER_EVENT_ID { FilterIn, Reserved, Count, Events[] } keeps every other event out of the session.
            IntPtr f = Marshal.AllocHGlobal(4 + 2 * ids.Length), d = Marshal.AllocHGlobal(16), e = Marshal.AllocHGlobal(48);
            try
            {
                Marshal.WriteByte(f, 0, 1); Marshal.WriteByte(f, 1, 0); Marshal.WriteInt16(f, 2, (short)ids.Length); for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(f, 4 + 2 * i, (short)ids[i]);
                Marshal.WriteInt64(d, 0, f.ToInt64()); Marshal.WriteInt32(d, 8, 4 + 2 * ids.Length); Marshal.WriteInt32(d, 12, unchecked((int)0x80000200));
                for (int i = 0; i < 48; i += 4) Marshal.WriteInt32(e, i, 0); Marshal.WriteInt32(e, 0, 2); Marshal.WriteIntPtr(e, 32, d); Marshal.WriteInt32(e, 40, 1);
                int r = EnableTraceEx2(_ses, ref g, 1, 4, kw, 0, 0, e); if (r != 0) { Log.Warn("Provider " + g + " not enabled, code " + r); }
            }
            finally { Marshal.FreeHGlobal(f); Marshal.FreeHGlobal(d); Marshal.FreeHGlobal(e); }
        }
        static void Stop()
        {
            if (_trace != ulong.MaxValue) CloseTrace(_trace); _trace = ulong.MaxValue; IntPtr p = Props(); ControlTraceW(0, Session, p, 1); Marshal.FreeHGlobal(p); _ses = 0;
        }
        internal static void StopElevated() { lock (Gate) { if (!_run) return; _run = false; Stop(); Log.Info("Frame capture stopped"); } }

        static void OnEvent(IntPtr r)
        {
            // EVENT_HEADER: Flags@4, ProcessId@12, TimeStamp@16, ProviderId@24, Id@40. EVENT_RECORD: UserDataLength@86, UserData@96.
            int pid = Marshal.ReadInt32(r, 12); long ts = Marshal.ReadInt64(r, 16); int first = Marshal.ReadInt32(r, 24); int rank = first == unchecked((int)0xCA11C036) ? 3 : first == unchecked((int)0x783ACA0A) ? 2 : first == unchecked((int)0x802EC45A) ? 1 : 0; if (rank == 0 || pid <= 4) return;
            if (rank >= 2)
            {
                bool is32 = (Marshal.ReadInt16(r, 4) & 0x20) != 0; int off = is32 ? 4 : 8, len = (ushort)Marshal.ReadInt16(r, 86); IntPtr u = Marshal.ReadIntPtr(r, 96);
                if (rank == 3 && u != IntPtr.Zero && len >= off + 4 && (Marshal.ReadInt32(u, off) & 1) != 0) return; // DXGI_PRESENT_TEST draws nothing
            }
            lock (Streams)
            {
                Stream s; if (!Streams.TryGetValue(pid, out s)) Streams[pid] = s = new Stream();
                // Prefer the runtime's own event. The kernel event covers Vulkan and OpenGL, where no runtime event exists.
                if (rank < s.Rank) return; if (rank > s.Rank) { s.Rank = rank; s.T.Clear(); } s.T.Add(ts);
            }
        }
        static void Flush()
        {
            while (_run)
            {
                Thread.Sleep(500); var j = new J();
                lock (Streams) foreach (var kv in Streams) if (kv.Value.T.Count > 0) { var t = kv.Value.T; t.Sort(); j[kv.Key.ToString()] = t.Select(x => (object)x).ToList(); t.Clear(); }
                if (j.Count > 0) { if (Privileged.BrokerServer.Active) Privileged.BrokerServer.Emit("frames", j); else Privileged.Admin.Raise("frames", j); }
            }
        }
    }

    public sealed class FrameStats
    {
        /// <param name="ft">frame times in milliseconds</param>
        public static J From(List<double> ft)
        {
            if (ft.Count < 2) return null; double total = ft.Sum(), mean = total / ft.Count; var s = ft.OrderByDescending(x => x).ToList(); Func<double, double> low = f => { int n = Math.Max(1, (int)Math.Ceiling(ft.Count * f)); return 1000 / s.Take(n).Average(); };
            double dev = Math.Sqrt(ft.Sum(x => (x - mean) * (x - mean)) / ft.Count), step = 0; for (int i = 1; i < ft.Count; i++) step += Math.Abs(ft[i] - ft[i - 1]);
            int stutter = 0; for (int i = 0; i < ft.Count; i++) if (ft[i] > 2.5 * s[s.Count / 2] && ft[i] > 25) stutter++;
            return J.Of("fps", 1000 / mean, "low1", low(0.01), "low01", ft.Count >= 1000 ? (object)low(0.001) : null, "avgMs", mean, "p99Ms", s[(int)(ft.Count * 0.01)], "deviation", dev, "consistency", step / (ft.Count - 1), "stutters", stutter, "frames", ft.Count, "seconds", total / 1000);
        }
    }

    /// <summary>Unelevated side: turns timestamps into frame times per process and keeps the last seconds.</summary>
    public sealed class FrameStore
    {
        readonly Dictionary<int, List<double>> _ft = new Dictionary<int, List<double>>(); readonly Dictionary<int, long> _last = new Dictionary<int, long>(); readonly Dictionary<int, DateTime> _seen = new Dictionary<int, DateTime>();
        int _rec = -1; List<double> _recFt;
        public void Push(J batch)
        {
            lock (_ft)
                foreach (var kv in batch)
                {
                    int pid; if (!int.TryParse(kv.Key, out pid)) continue; List<double> l; if (!_ft.TryGetValue(pid, out l)) _ft[pid] = l = new List<double>(); long p; _last.TryGetValue(pid, out p);
                    foreach (var o in (List<object>)kv.Value) { long t = Convert.ToInt64(o); if (p != 0) { double ms = (t - p) / 10000.0; if (ms > 0 && ms < 2000) { l.Add(ms); if (pid == _rec) _recFt.Add(ms); } } p = t; }
                    _last[pid] = p; _seen[pid] = DateTime.UtcNow; if (l.Count > 4000) l.RemoveRange(0, l.Count - 4000);
                }
            lock (_ft) foreach (var dead in _seen.Where(x => x.Value < DateTime.UtcNow.AddSeconds(-30)).Select(x => x.Key).ToList()) { _ft.Remove(dead); _last.Remove(dead); _seen.Remove(dead); }
        }
        public void Clear() { lock (_ft) { _ft.Clear(); _last.Clear(); _seen.Clear(); } }
        /// <summary>The candidate that is drawing the most frames.</summary>
        public int Busiest(IEnumerable<int> pids) { lock (_ft) return pids.Where(p => _ft.ContainsKey(p) && _seen[p] > DateTime.UtcNow.AddSeconds(-3)).OrderByDescending(p => _ft[p].Count).DefaultIfEmpty(-1).First(); }
        public List<double> Tail(int pid, double ms) { lock (_ft) { List<double> l; if (!_ft.TryGetValue(pid, out l) || _seen[pid] < DateTime.UtcNow.AddSeconds(-3)) return new List<double>(); double t = 0; int i = l.Count; while (i > 0 && t < ms) t += l[--i]; return l.GetRange(i, l.Count - i); } }
        public void BeginRecord(int pid) { lock (_ft) { _recFt = new List<double>(); _rec = pid; } }
        public List<double> EndRecord() { lock (_ft) { var r = _recFt ?? new List<double>(); _rec = -1; _recFt = null; return r; } }
    }
}
