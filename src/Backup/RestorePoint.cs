using System;
using System.Linq;
using System.Management;
using System.Runtime.CompilerServices;
using Orrery.Core;

namespace Orrery.Backup
{
    public static class RestorePoint
    {
        public static J Create()
        {
            int before = Newest(); uint code = Invoke();
            if (code == 1058) throw new InvalidOperationException("System Restore is switched off for your Windows drive. Turn on System Protection in Windows to use restore points.");
            if (code != 0) throw new InvalidOperationException("Windows refused to create a restore point (code " + code + ").");
            int after = Newest();
            // Windows silently skips creation if one was made in the last 24 hours, so report what really happened.
            return J.Of("created", after > before, "sequence", after, "note", after > before ? "Restore point created." : "Windows already made a restore point in the last 24 hours and kept that one.");
        }
        static int Newest() { var l = Wmi.Query(@"root\default", "SELECT SequenceNumber FROM SystemRestore"); return l.Count == 0 ? 0 : l.Max(x => x.Int("SequenceNumber")); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static uint Invoke()
        {
            using (var c = new ManagementClass(@"root\default:SystemRestore"))
            using (var p = c.GetMethodParameters("CreateRestorePoint"))
            {
                p["Description"] = "Orrery - before optimization"; p["RestorePointType"] = 12; p["EventType"] = 100;
                using (var r = c.InvokeMethod("CreateRestorePoint", p, null)) return Convert.ToUInt32(r["ReturnValue"]);
            }
        }
    }
}
