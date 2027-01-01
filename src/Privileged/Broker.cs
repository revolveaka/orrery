using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Orrery.Core;

namespace Orrery.Privileged
{
    /// <summary>
    /// The only operations that may run with administrator rights. There is deliberately no "run this command" entry:
    /// each operation validates its own arguments against a fixed catalogue.
    /// </summary>
    public static class Ops
    {
        public static object Exec(string op, J a)
        {
            switch (op)
            {
                case "ping": return J.Of("admin", Win.IsAdmin());
                case "setting.write": Optimize.Catalog.WriteElevated(a); return true;
                case "power.set": Optimize.Power.Activate(Guid.Parse(a.Str("scheme"))); return true;
                case "startup.set": Control.Startup.WriteElevated(a); return true;
                case "service.set": Control.Services.WriteElevated(a); return true;
                case "feature.set": return Debloat.Features.WriteElevated(a);
                case "dns.set": Network.Dns.WriteElevated(a); return true;
                case "nicpower.set": Network.NicPower.WriteElevated(a); return true;
                case "restorepoint": return Backup.RestorePoint.Create();
                case "frames.start": Gaming.FrameCapture.StartElevated(); return true;
                case "frames.stop": Gaming.FrameCapture.StopElevated(); return true;
            }
            throw new InvalidOperationException("Operation '" + op + "' is not on the privileged allow-list.");
        }
    }

    static class PipeNative
    {
        [StructLayout(LayoutKind.Sequential)] public struct SecAttr { public int Len; public IntPtr Desc; public int Inherit; }
        [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string s, uint rev, out IntPtr sd, IntPtr size);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern SafePipeHandle CreateNamedPipeW(string name, uint open, uint mode, uint max, uint outb, uint inb, uint timeout, ref SecAttr sa);
        [DllImport("kernel32", SetLastError = true)] public static extern bool GetNamedPipeClientProcessId(SafePipeHandle h, out uint pid);
        [DllImport("kernel32", SetLastError = true)] public static extern bool GetNamedPipeServerProcessId(SafePipeHandle h, out uint pid);
        [DllImport("kernel32")] public static extern IntPtr LocalFree(IntPtr p);
    }

    /// <summary>Elevated half: a second instance of Orrery.exe that serves exactly one client, its parent, and exits with it.</summary>
    public static class BrokerServer
    {
        static StreamWriter _w; static readonly object WGate = new object(); public static bool Active { get { return _w != null; } }
        public static void Emit(string ev, object data) { Send(J.Of("ev", ev, "data", data)); }
        static void Send(J j) { lock (WGate) { if (_w == null) return; try { _w.WriteLine(Json.Write(j)); _w.Flush(); } catch (IOException) { } catch (ObjectDisposedException) { } } }

        public static int Run(string pipe, int parentPid, string sid)
        {
            Log.Prefix = "broker"; Guid g; if (!Guid.TryParseExact(pipe, "N", out g)) return 2;
            new SecurityIdentifier(sid); // throws on anything that is not a plain SID, so it cannot inject SDDL
            string self = Process.GetCurrentProcess().MainModule.FileName;
            if (!string.Equals(Win.ProcessPath(parentPid), self, StringComparison.OrdinalIgnoreCase)) { Log.Warn("Refused: parent is not Orrery"); return 3; }
            Process parent; try { parent = Process.GetProcessById(parentPid); } catch (ArgumentException) { return 3; }

            IntPtr sd; if (!PipeNative.ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;" + sid + ")", 1, out sd, IntPtr.Zero)) throw new Win32Exception();
            var sa = new PipeNative.SecAttr { Len = Marshal.SizeOf(typeof(PipeNative.SecAttr)), Desc = sd };
            // duplex | overlapped | first instance only ; byte mode, reject remote clients
            var h = PipeNative.CreateNamedPipeW(@"\\.\pipe\Orrery." + pipe, 3 | 0x40000000 | 0x00080000, 8, 1, 65536, 65536, 0, ref sa); int err = Marshal.GetLastWin32Error(); PipeNative.LocalFree(sd);
            if (h.IsInvalid) throw new Win32Exception(err);
            using (var s = new NamedPipeServerStream(PipeDirection.InOut, true, false, h))
            {
                if (!s.WaitForConnectionAsync().Wait(30000)) return 4;
                uint cp; if (!PipeNative.GetNamedPipeClientProcessId(s.SafePipeHandle, out cp) || cp != parentPid) { Log.Warn("Refused client pid " + cp); return 5; }
                _w = new StreamWriter(s, new UTF8Encoding(false)); var r = new StreamReader(s, Encoding.UTF8);
                Log.Info("Elevated broker ready for pid " + parentPid);
                string line;
                try
                {
                    while ((line = r.ReadLine()) != null)
                    {
                        var m = Json.ParseObj(line); string op = m.Str("op"); long id = (long)m.Num("id");
                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            try { Log.Info("op " + op + " " + Json.Write(m.Obj("args"))); Send(J.Of("id", id, "ok", true, "result", Ops.Exec(op, m.Obj("args") ?? new J()))); }
                            catch (Exception e) { var x = e is AggregateException && e.InnerException != null ? e.InnerException : e; Log.Error("op " + op, x); Send(J.Of("id", id, "ok", false, "error", x.Message)); }
                        });
                    }
                }
                catch (IOException) { }
                finally { Gaming.FrameCapture.StopElevated(); parent.Dispose(); }
            }
            Log.Info("Client gone, broker exiting"); return 0;
        }
    }

    public sealed class ElevationDeclinedException : Exception { public ElevationDeclinedException() : base("Administrator permission was declined, so nothing was changed.") { } }

    /// <summary>Unelevated half. Shows one UAC prompt the first time something needs it, then keeps the channel for the session.</summary>
    public static class Admin
    {
        static readonly object Gate = new object(), WGate = new object(); static NamedPipeClientStream _p; static StreamWriter _w; static long _id;
        static readonly ConcurrentDictionary<long, TaskCompletionSource<object>> Wait = new ConcurrentDictionary<long, TaskCompletionSource<object>>();
        public static event Action<string, object> Event;
        static readonly bool Direct = Win.IsAdmin();
        public static bool Ready { get { return Direct || (_p != null && _p.IsConnected); } }
        internal static void Raise(string ev, object d) { var h = Event; if (h != null) h(ev, d); }

        public static object Call(string op, J args, int timeoutMs = 180000)
        {
            if (Direct) return Ops.Exec(op, args);
            Connect(); long id = Interlocked.Increment(ref _id); var t = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously); Wait[id] = t;
            lock (WGate) { _w.WriteLine(Json.Write(J.Of("id", id, "op", op, "args", args))); _w.Flush(); }
            try { if (!t.Task.Wait(timeoutMs)) { TaskCompletionSource<object> x; Wait.TryRemove(id, out x); throw new TimeoutException("The elevated helper did not answer in time."); } }
            catch (AggregateException e) { throw new InvalidOperationException(e.InnerException.Message); }
            return t.Task.Result;
        }
        public static void Connect()
        {
            if (Direct) return;
            lock (Gate)
            {
                if (_p != null && _p.IsConnected) return;
                string self = Process.GetCurrentProcess().MainModule.FileName, name = Guid.NewGuid().ToString("N"), sid; using (var w = WindowsIdentity.GetCurrent()) sid = w.User.Value;
                Process child;
                try { child = Process.Start(new ProcessStartInfo(self, "--broker " + name + " " + Process.GetCurrentProcess().Id + " " + sid) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); }
                catch (Win32Exception e) { if (e.NativeErrorCode == 1223) throw new ElevationDeclinedException(); throw; }
                var p = new NamedPipeClientStream(".", "Orrery." + name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
                try { p.Connect(20000); } catch (TimeoutException) { p.Dispose(); throw new InvalidOperationException("The elevated helper did not start."); }
                uint sp; if (!PipeNative.GetNamedPipeServerProcessId(p.SafePipeHandle, out sp) || sp != child.Id) { p.Dispose(); throw new InvalidOperationException("The elevated helper could not be verified."); }
                _w = new StreamWriter(p, new UTF8Encoding(false)); _p = p;
                new Thread(() => Reader(p)) { IsBackground = true, Name = "broker-reader" }.Start(); Raise("elevated", true);
            }
        }
        static void Reader(NamedPipeClientStream p)
        {
            try
            {
                var r = new StreamReader(p, Encoding.UTF8); string line;
                while ((line = r.ReadLine()) != null)
                {
                    var m = Json.ParseObj(line); string ev = m.Str("ev"); if (ev != null) { Raise(ev, m.Get("data")); continue; }
                    TaskCompletionSource<object> t; if (!Wait.TryRemove((long)m.Num("id"), out t)) continue;
                    if (m.Bool("ok")) t.TrySetResult(m.Get("result")); else t.TrySetException(new InvalidOperationException(m.Str("error")));
                }
            }
            catch (Exception e) { Log.Warn("Broker channel closed: " + e.Message); }
            foreach (var k in Wait.Keys) { TaskCompletionSource<object> t; if (Wait.TryRemove(k, out t)) t.TrySetException(new InvalidOperationException("The elevated helper closed unexpectedly.")); }
            Raise("elevated", false);
        }
        public static void Close() { var p = _p; _p = null; if (p != null) p.Dispose(); }
    }
}
