using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Orrery.Core;

namespace Orrery.Optimize
{
    /// <summary>Windows power plans through powrprof. Plans only: nothing here touches voltage, clocks or thermal limits.</summary>
    public static class Power
    {
        public static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), High = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), Saver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a"), Ultimate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");
        [DllImport("powrprof")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr g);
        [DllImport("powrprof")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid g);
        [DllImport("powrprof")] static extern uint PowerEnumerate(IntPtr root, IntPtr sch, IntPtr sub, uint flags, uint idx, ref Guid buf, ref uint size);
        [DllImport("powrprof", CharSet = CharSet.Unicode)] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid sch, IntPtr sub, IntPtr set, StringBuilder buf, ref uint size);
        [DllImport("powrprof")] static extern uint PowerDuplicateScheme(IntPtr root, ref Guid src, ref IntPtr dst);
        [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr p);

        public static Guid Active()
        {
            IntPtr p; uint r = PowerGetActiveScheme(IntPtr.Zero, out p); if (r != 0) throw new Win32Exception((int)r);
            var g = (Guid)Marshal.PtrToStructure(p, typeof(Guid)); LocalFree(p); return g;
        }
        public static List<Guid> Plans()
        {
            var l = new List<Guid>(); for (uint i = 0; i < 64; i++) { var g = Guid.Empty; uint n = 16; if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, ref g, ref n) != 0) break; l.Add(g); }
            return l;
        }
        public static string Name(Guid g) { var sb = new StringBuilder(512); uint n = 1024; return PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, sb, ref n) == 0 && sb.Length > 0 ? sb.ToString() : g == Balanced ? "Balanced" : g == High ? "High performance" : g == Saver ? "Power saver" : "Custom plan"; }
        public static void Activate(Guid g) { uint r = PowerSetActiveScheme(IntPtr.Zero, ref g); if (r != 0) throw new Win32Exception((int)r); }

        /// <summary>Resolves "balanced", "high" or "ultimate" to a plan on this PC, adding Microsoft's own template when Windows hides it.</summary>
        public static Guid? Resolve(string want, bool create)
        {
            Guid t = want == "ultimate" ? Ultimate : want == "high" ? High : want == "saver" ? Saver : Balanced; var plans = Plans(); if (plans.Contains(t)) return t;
            string saved = Config.Str("plan." + want, null); Guid s; if (saved != null && Guid.TryParse(saved, out s) && plans.Contains(s)) return s;
            if (!create) return null; IntPtr d = IntPtr.Zero; if (PowerDuplicateScheme(IntPtr.Zero, ref t, ref d) != 0 || d == IntPtr.Zero) return null;
            var made = (Guid)Marshal.PtrToStructure(d, typeof(Guid)); LocalFree(d); Config.Change(c => c["plan." + want] = made.ToString()); return made;
        }
        /// <summary>Which plan suits this processor for gaming, and why.</summary>
        public static J Advice(string cpu, bool battery)
        {
            cpu = cpu ?? "";
            if (battery) return J.Of("plan", "balanced", "why", "This PC has a battery. Balanced already reaches full clocks under load and avoids the heat that causes throttling.");
            if (cpu.IndexOf("X3D", StringComparison.OrdinalIgnoreCase) >= 0) return J.Of("plan", "balanced", "why", "AMD recommends Balanced on X3D processors: the 3D V-Cache scheduler relies on core parking, which High performance turns off.");
            if (System.Text.RegularExpressions.Regex.IsMatch(cpu, @"1[2-9]th Gen|i[3579]-1[2-9]\d{3}|Core\(TM\) Ultra", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return J.Of("plan", "balanced", "why", "Intel hybrid processors are tuned for Balanced, which lets Thread Director place work on the right cores.");
            return J.Of("plan", "high", "why", "On a desktop with this processor, High performance removes the small ramp-up delay from idle clocks. Idle power use goes up a little.");
        }
        public static J Info(string cpu, bool battery)
        {
            var a = Active();
            return J.Of("active", a.ToString(), "name", Name(a), "saver", a == Saver, "plans", Plans().Select(p => (object)J.Of("id", p.ToString(), "name", Name(p), "active", p == a)).ToList(), "advice", Advice(cpu, battery));
        }
    }
}
