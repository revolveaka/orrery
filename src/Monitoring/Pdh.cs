using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Orrery.Monitoring
{
    /// <summary>Windows Performance Counters through PDH. English counter paths, so it works on every display language.</summary>
    public sealed class Pdh : IDisposable
    {
        [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh")] static extern uint PdhCloseQuery(IntPtr q);
        [DllImport("pdh")] static extern uint PdhGetFormattedCounterValue(IntPtr c, uint fmt, IntPtr type, out Value v);
        [DllImport("pdh")] static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
        [StructLayout(LayoutKind.Explicit, Size = 16)] struct Value { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Double; }

        const uint Fmt = 0x200 | 0x8000; // double, no cap at 100
        const uint MoreData = 0x800007D2;
        IntPtr _q; readonly Dictionary<string, IntPtr> _c = new Dictionary<string, IntPtr>();
        IntPtr _buf = IntPtr.Zero; uint _cap;

        public Pdh() { if (PdhOpenQueryW(null, IntPtr.Zero, out _q) != 0) _q = IntPtr.Zero; }
        /// <returns>false when this machine does not expose the counter</returns>
        public bool Add(string key, string path)
        {
            IntPtr c; if (_q == IntPtr.Zero || PdhAddEnglishCounterW(_q, path, IntPtr.Zero, out c) != 0) return false;
            _c[key] = c; return true;
        }
        public void Collect() { if (_q != IntPtr.Zero) PdhCollectQueryData(_q); }
        public double? Get(string key)
        {
            IntPtr c; Value v; if (!_c.TryGetValue(key, out c)) return null;
            if (PdhGetFormattedCounterValue(c, Fmt, IntPtr.Zero, out v) != 0 || v.Status > 1 || double.IsNaN(v.Double)) return null;
            return v.Double;
        }
        public List<KeyValuePair<string, double>> Array(string key)
        {
            var r = new List<KeyValuePair<string, double>>(); IntPtr c; if (!_c.TryGetValue(key, out c)) return r;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint size = _cap, n; uint st = PdhGetFormattedCounterArrayW(c, Fmt, ref size, out n, _buf);
                if (st == MoreData || (st == 0 && _buf == IntPtr.Zero && size > 0))
                {
                    if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf);
                    _cap = size + 4096; _buf = Marshal.AllocHGlobal((int)_cap); continue;
                }
                if (st != 0) return r;
                for (int i = 0; i < n; i++)
                {
                    IntPtr p = IntPtr.Add(_buf, i * 24);
                    if ((uint)Marshal.ReadInt32(p, 8) > 1) continue;
                    double d = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16));
                    if (!double.IsNaN(d)) r.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)), d));
                }
                return r;
            }
            return r;
        }
        public void Dispose() { if (_q != IntPtr.Zero) PdhCloseQuery(_q); _q = IntPtr.Zero; if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf); _buf = IntPtr.Zero; }
    }
}
