using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Orrery.Core;

namespace Orrery.Monitoring
{
    public sealed class Proc
    {
        public int Pid, Parent, Session, Threads, Handles;
        public string Name;
        public long WorkingSet, PrivateBytes, CpuTicks, CreateTime;
        public double Cpu;       // % of the whole machine since the previous sample
        public double Gpu;       // % of the busiest engine, filled in by Telemetry
    }

    /// <summary>One system call for the entire process list, so sampling costs about a millisecond and opens no handles.</summary>
    public sealed class ProcessTable
    {
        [DllImport("ntdll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        int _cap = 1 << 19; Dictionary<long, long> _prev = new Dictionary<long, long>(); long _prevStamp;
        readonly object _gate = new object(); List<Proc> _last = new List<Proc>();

        public List<Proc> Last { get { lock (_gate) return _last; } }

        public List<Proc> Sample()
        {
            lock (_gate)
            {
                var list = Read(); long now = Stopwatch.GetTimestamp();
                double wall = (now - _prevStamp) * 1e7 / Stopwatch.Frequency * Environment.ProcessorCount;
                var next = new Dictionary<long, long>(list.Count);
                foreach (var p in list)
                {
                    long key = p.CreateTime ^ ((long)p.Pid << 40), old; next[key] = p.CpuTicks;
                    if (_prevStamp != 0 && wall > 0 && _prev.TryGetValue(key, out old)) p.Cpu = Math.Max(0, Math.Min(100, (p.CpuTicks - old) * 100.0 / wall));
                }
                _prev = next; _prevStamp = now; return _last = list;
            }
        }

        List<Proc> Read()
        {
            var r = new List<Proc>(256); if (IntPtr.Size != 8) throw new PlatformNotSupportedException("64-bit Windows required");
            for (int attempt = 0; attempt < 6; attempt++)
            {
                IntPtr b = Marshal.AllocHGlobal(_cap);
                try
                {
                    int ret, st = NtQuerySystemInformation(5, b, _cap, out ret);
                    if (st == unchecked((int)0xC0000004)) { _cap = Math.Max(_cap * 2, ret + 65536); continue; }
                    if (st != 0) { Log.Warn("Process list query failed 0x" + st.ToString("X8")); return r; }
                    IntPtr p = b;
                    while (true)
                    {
                        int next = Marshal.ReadInt32(p, 0), pid = (int)Marshal.ReadInt64(p, 80), nameLen = (ushort)Marshal.ReadInt16(p, 56);
                        IntPtr nm = Marshal.ReadIntPtr(p, 64);
                        if (pid != 0)
                            r.Add(new Proc
                            {
                                Pid = pid, Parent = (int)Marshal.ReadInt64(p, 88), Name = nm == IntPtr.Zero ? "System" : Marshal.PtrToStringUni(nm, nameLen / 2),
                                Threads = Marshal.ReadInt32(p, 4), Handles = Marshal.ReadInt32(p, 96), Session = Marshal.ReadInt32(p, 100),
                                CreateTime = Marshal.ReadInt64(p, 32), CpuTicks = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48),
                                WorkingSet = Marshal.ReadInt64(p, 144), PrivateBytes = Marshal.ReadInt64(p, 200)
                            });
                        if (next == 0) return r;
                        p = IntPtr.Add(p, next);
                    }
                }
                finally { Marshal.FreeHGlobal(b); }
            }
            return r;
        }
    }

    public static class ProcessRules
    {
        // Ending or throttling these can take down Windows, security, drivers or anti-cheat.
        static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "System","Registry","Secure System","Memory Compression","smss.exe","csrss.exe","wininit.exe","winlogon.exe","services.exe","lsass.exe","LsaIso.exe","svchost.exe","fontdrvhost.exe","dwm.exe","explorer.exe","sihost.exe","taskhostw.exe","ctfmon.exe","RuntimeBroker.exe","ShellExperienceHost.exe","StartMenuExperienceHost.exe","SearchHost.exe","conhost.exe","dllhost.exe","audiodg.exe","spoolsv.exe","WmiPrvSE.exe","TextInputHost.exe","ApplicationFrameHost.exe","SystemSettings.exe",
            "MsMpEng.exe","NisSrv.exe","MpDefenderCoreService.exe","SecurityHealthService.exe","SecurityHealthSystray.exe","smartscreen.exe","MsSense.exe","SgrmBroker.exe",
            "EasyAntiCheat.exe","EasyAntiCheat_EOS.exe","BEService.exe","BEService_x64.exe","vgc.exe","vgtray.exe","FACEIT.exe","faceitservice.exe","EAAntiCheat.GameService.exe","GameGuard.des","RobloxCrashHandler.exe","xhunter1.sys",
            "nvcontainer.exe","NVDisplay.Container.exe","nvsphelper64.exe","atieclxx.exe","atiesrxx.exe","igfxEM.exe","igfxCUIService.exe","RtkAudUService64.exe","WUDFHost.exe",
            "TrustedInstaller.exe","TiWorker.exe","msiexec.exe","MoUsoCoreWorker.exe","Orrery.exe","msedgewebview2.exe"
        };
        static readonly int Self = Process.GetCurrentProcess().Id;
        public static bool IsProtected(Proc p) { return p.Pid <= 4 || p.Session == 0 || Never.Contains(p.Name) || p.Pid == Self; }
        public static bool IsProtectedName(string exe) { return Never.Contains(exe); }

        /// <summary>User-visible background load, grouped by executable.</summary>
        public static List<object> Groups(List<Proc> all, int take)
        {
            return all.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var top = g.OrderByDescending(x => x.WorkingSet).First();
                return new { g, ram = g.Sum(x => x.PrivateBytes), cpu = g.Sum(x => x.Cpu), gpu = g.Sum(x => x.Gpu), top };
            }).OrderByDescending(x => x.ram / 1048576.0 + x.cpu * 200 + x.gpu * 100).Take(take).Select(x =>
            {
                string path = Win.ProcessPath(x.top.Pid); var fi = Win.FileInfo(path);
                return (object)J.Of("name", x.g.Key, "count", x.g.Count(), "ram", x.ram, "cpu", x.cpu, "gpu", x.gpu, "pid", x.top.Pid, "title", fi[1], "company", fi[0], "path", path, "isProtected", x.g.Any(IsProtected), "handles", x.g.Sum(h => h.Handles));
            }).ToList();
        }

        public static J End(string name)
        {
            if (IsProtectedName(name)) throw new InvalidOperationException(name + " is protected and will not be ended.");
            int asked = 0, left = 0;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)))
                using (p)
                {
                    if (p.SessionId == 0) throw new InvalidOperationException(name + " runs as a system service. Use System Control instead.");
                    try { asked++; if (!p.CloseMainWindow() || !p.WaitForExit(4000)) left++; } catch (InvalidOperationException) { }
                }
            Log.Info("Asked " + name + " to close: " + asked + " process(es), " + left + " still running");
            return J.Of("asked", asked, "left", left);
        }
        public static J Kill(string name)
        {
            if (IsProtectedName(name)) throw new InvalidOperationException(name + " is protected and will not be ended.");
            int n = 0;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)))
                using (p) { if (p.SessionId == 0) continue; try { p.Kill(); n++; } catch (InvalidOperationException) { } }
            Log.Info("Force-ended " + n + " " + name); return J.Of("ended", n);
        }

        // ---- EcoQoS: the same documented switch as Task Manager's "Efficiency mode"
        [StructLayout(LayoutKind.Sequential)] struct Throttle { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int cls, ref Throttle t, int size);
        [DllImport("kernel32", SetLastError = true)] static extern bool SetPriorityClass(IntPtr h, uint cls);
        [DllImport("kernel32", SetLastError = true)] static extern uint GetPriorityClass(IntPtr h);
        /// <returns>previous priority class, or 0 when the process could not be changed</returns>
        public static uint Efficiency(Proc p, bool on, uint restorePriority = 0x20)
        {
            if (IsProtected(p)) return 0;
            IntPtr h = Win.OpenProcess(0x1000 | 0x0200, false, p.Pid); if (h == IntPtr.Zero) return 0;
            try
            {
                uint prev = GetPriorityClass(h); var t = new Throttle { Version = 1, ControlMask = on ? 1u : 0u, StateMask = on ? 1u : 0u };
                bool ok = SetProcessInformation(h, 4, ref t, 12); SetPriorityClass(h, on ? 0x40u : restorePriority);
                return ok ? prev : 0;
            }
            finally { Win.CloseHandle(h); }
        }
    }
}
