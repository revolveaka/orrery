using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Orrery.Core;

namespace Orrery.Monitoring
{
    public sealed class GpuAdapter
    {
        public string Name, Vendor, Driver, LuidKey; public DateTime? DriverDate; public long Vram, Shared; public uint VendorId;
    }

    /// <summary>GPU identity from DXGI, sensors from each vendor's own documented library. Read-only: no clocks, volts or fans.</summary>
    public static class Gpu
    {
        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory1
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8();
            [PreserveSig] int EnumAdapters1(uint i, out IDXGIAdapter1 a);
        }
        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIAdapter1
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6();
            [PreserveSig] int GetDesc1(out Desc d);
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Desc
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
            public uint VendorId, DeviceId, SubSys, Rev; public UIntPtr Vram, SysMem, Shared; public uint LuidLow; public int LuidHigh; public uint Flags;
        }
        [DllImport("dxgi")] static extern int CreateDXGIFactory1(ref Guid iid, out IDXGIFactory1 f);

        static List<GpuAdapter> _list;
        public static List<GpuAdapter> Adapters()
        {
            if (_list != null) return _list; var r = new List<GpuAdapter>();
            try
            {
                IDXGIFactory1 f; var iid = typeof(IDXGIFactory1).GUID;
                if (CreateDXGIFactory1(ref iid, out f) == 0)
                {
                    IDXGIAdapter1 a;
                    for (uint i = 0; f.EnumAdapters1(i, out a) == 0; i++)
                    {
                        Desc d; a.GetDesc1(out d); Marshal.ReleaseComObject(a);
                        if ((d.Flags & 2) != 0 || d.VendorId == 0x1414) continue; // software adapter
                        string key = "luid_0x" + d.LuidHigh.ToString("X8") + "_0x" + d.LuidLow.ToString("X8");
                        if (r.Any(x => x.LuidKey == key)) continue;
                        var g = new GpuAdapter { Name = d.Name.Trim(), VendorId = d.VendorId, Vendor = d.VendorId == 0x10DE ? "NVIDIA" : d.VendorId == 0x1002 || d.VendorId == 0x1022 ? "AMD" : d.VendorId == 0x8086 ? "Intel" : "Other", Vram = (long)d.Vram, Shared = (long)d.Shared, LuidKey = key };
                        Driver(g); r.Add(g);
                    }
                    Marshal.ReleaseComObject(f);
                }
            }
            catch (Exception e) { Log.Error("GPU enumeration", e); }
            // Largest dedicated memory first: on hybrid laptops that is the gaming GPU.
            return _list = r.OrderByDescending(x => x.Vram).ToList();
        }
        static void Driver(GpuAdapter g)
        {
            const string cls = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            using (var k = Win.Open(cls))
            {
                if (k == null) return;
                foreach (var s in k.GetSubKeyNames().Where(x => x.Length == 4))
                {
                    string p = cls + "\\" + s; if (!string.Equals(Win.RegStr(p, "DriverDesc"), g.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    g.Driver = Win.RegStr(p, "DriverVersion"); DateTime dt;
                    if (DateTime.TryParseExact(Win.RegStr(p, "DriverDate"), "M-d-yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt)) g.DriverDate = dt;
                    // NVIDIA's public number is the last five digits: 32.0.15.6094 -> 560.94
                    if (g.VendorId == 0x10DE && g.Driver != null) { string d = g.Driver.Replace(".", ""); if (d.Length >= 5) { d = d.Substring(d.Length - 5); g.Driver = d.Substring(0, 3) + "." + d.Substring(3); } }
                    return;
                }
            }
        }

        // ================= vendor sensors
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryExW(string f, IntPtr h, uint flags);
        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr h, string n);
        static T Fn<T>(IntPtr lib, string n) where T : class { IntPtr p = GetProcAddress(lib, n); return p == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T)); }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvHandle(uint i, out IntPtr d);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvU1(IntPtr d, out uint v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvU2(IntPtr d, uint kind, out uint v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvUtil(IntPtr d, out NvRates v);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvMem(IntPtr d, out NvMemory v);
        [StructLayout(LayoutKind.Sequential)] struct NvRates { public uint Gpu, Mem; }
        [StructLayout(LayoutKind.Sequential)] struct NvMemory { public ulong Total, Free, Used; }
        static bool _nvTried; static IntPtr _nv; static NvU2 _nvTemp, _nvClock; static NvU1 _nvPower, _nvLimit; static NvUtil _nvUtil; static NvMem _nvMem;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr AdlMalloc(int n);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlCreate(AdlMalloc m, int connected, out IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlCount(IntPtr ctx, out int n);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlPm(IntPtr ctx, int adapter, IntPtr output);
        static bool _adlTried; static IntPtr _adl; static int _adlIdx = -1; static AdlPm _adlPm; static readonly AdlMalloc Alloc = n => Marshal.AllocCoTaskMem(n);

        /// <summary>Live sensor values for one adapter. Anything the driver does not report is simply absent.</summary>
        public static J Sensors(GpuAdapter g)
        {
            var j = new J();
            try { if (g.VendorId == 0x10DE) Nvidia(j); else if (g.VendorId == 0x1002) Amd(j); }
            catch (Exception e) { Log.Error("GPU sensors", e); }
            return j;
        }
        static void Nvidia(J j)
        {
            if (!_nvTried)
            {
                _nvTried = true; IntPtr lib = LoadLibraryExW("nvml.dll", IntPtr.Zero, 0x800);
                if (lib == IntPtr.Zero) { string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvml.dll"); if (File.Exists(old)) lib = LoadLibraryExW(old, IntPtr.Zero, 0); }
                if (lib == IntPtr.Zero) { Log.Warn("NVML not found: NVIDIA temperature and power unavailable"); return; }
                var init = Fn<NvInit>(lib, "nvmlInit_v2"); var get = Fn<NvHandle>(lib, "nvmlDeviceGetHandleByIndex_v2"); IntPtr d;
                if (init == null || get == null || init() != 0 || get(0, out d) != 0) { Log.Warn("NVML did not initialise"); return; }
                _nvTemp = Fn<NvU2>(lib, "nvmlDeviceGetTemperature"); _nvClock = Fn<NvU2>(lib, "nvmlDeviceGetClockInfo"); _nvPower = Fn<NvU1>(lib, "nvmlDeviceGetPowerUsage");
                _nvLimit = Fn<NvU1>(lib, "nvmlDeviceGetEnforcedPowerLimit"); _nvUtil = Fn<NvUtil>(lib, "nvmlDeviceGetUtilizationRates"); _nvMem = Fn<NvMem>(lib, "nvmlDeviceGetMemoryInfo"); _nv = d;
            }
            if (_nv == IntPtr.Zero) return; uint v; NvRates r; NvMemory m;
            if (_nvTemp != null && _nvTemp(_nv, 0, out v) == 0) j["temp"] = v;
            if (_nvPower != null && _nvPower(_nv, out v) == 0) j["power"] = v / 1000.0;
            if (_nvLimit != null && _nvLimit(_nv, out v) == 0) j["powerLimit"] = v / 1000.0;
            if (_nvClock != null && _nvClock(_nv, 0, out v) == 0) j["clock"] = v;
            if (_nvClock != null && _nvClock(_nv, 2, out v) == 0) j["memClock"] = v;
            if (_nvUtil != null && _nvUtil(_nv, out r) == 0) j["usage"] = r.Gpu;
            if (_nvMem != null && _nvMem(_nv, out m) == 0) { j["vramUsed"] = m.Used; j["vramTotal"] = m.Total; }
            j["source"] = "NVIDIA NVML";
        }
        static void Amd(J j)
        {
            const int N = 4 + 256 * 8;
            if (!_adlTried)
            {
                _adlTried = true; IntPtr lib = LoadLibraryExW("atiadlxx.dll", IntPtr.Zero, 0x800);
                if (lib == IntPtr.Zero) { Log.Warn("AMD ADL not found: temperature and power unavailable"); return; }
                var create = Fn<AdlCreate>(lib, "ADL2_Main_Control_Create"); var count = Fn<AdlCount>(lib, "ADL2_Adapter_NumberOfAdapters_Get"); _adlPm = Fn<AdlPm>(lib, "ADL2_New_QueryPMLogData_Get"); int n;
                if (create == null || count == null || _adlPm == null || create(Alloc, 1, out _adl) != 0 || count(_adl, out n) != 0) { _adl = IntPtr.Zero; return; }
                IntPtr t = Marshal.AllocHGlobal(N);
                for (int i = 0; i < n && _adlIdx < 0; i++) { Zero(t, N); if (_adlPm(_adl, i, t) == 0 && (Sensor(t, 8) != null || Sensor(t, 27) != null)) _adlIdx = i; }
                Marshal.FreeHGlobal(t);
            }
            if (_adl == IntPtr.Zero || _adlIdx < 0) return;
            IntPtr b = Marshal.AllocHGlobal(N);
            try
            {
                Zero(b, N); if (_adlPm(_adl, _adlIdx, b) != 0) return;
                Put(j, "temp", Sensor(b, 8), 1, 125); Put(j, "hotspot", Sensor(b, 27), 1, 130); Put(j, "power", Sensor(b, 23), 1, 900); Put(j, "clock", Sensor(b, 1), 1, 6000); Put(j, "usage", Sensor(b, 19), 0, 100);
                j["source"] = "AMD ADL";
            }
            finally { Marshal.FreeHGlobal(b); }
        }
        static void Zero(IntPtr p, int n) { for (int i = 0; i < n; i += 4) Marshal.WriteInt32(p, i, 0); Marshal.WriteInt32(p, 0, n); }
        static int? Sensor(IntPtr b, int i) { int o = 4 + i * 8; return Marshal.ReadInt32(b, o) != 0 ? Marshal.ReadInt32(b, o + 4) : (int?)null; }
        static void Put(J j, string k, int? v, int lo, int hi) { if (v != null && v >= lo && v <= hi) j[k] = v.Value; }
    }
}
