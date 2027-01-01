using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Orrery.Core
{
    /// <summary>OS facts and small Win32 helpers shared by every module.</summary>
    public static class Win
    {
        public static readonly string Sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        public static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public static readonly int Build = ReadBuild();
        public static bool IsWin11 { get { return Build >= 22000; } }

        static int ReadBuild() { int b; return int.TryParse(RegStr(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber"), out b) ? b : 0; }

        public static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        // ---- registry, addressed as HKCU\... or HKLM\... (64-bit view)
        public static RegistryKey Open(string path, bool write = false, bool create = false)
        {
            int i = path.IndexOf('\\'); string h = path.Substring(0, i), p = path.Substring(i + 1);
            var root = RegistryKey.OpenBaseKey(h == "HKCU" ? RegistryHive.CurrentUser : h == "HKLM" ? RegistryHive.LocalMachine : h == "HKCR" ? RegistryHive.ClassesRoot : throwHive(h), RegistryView.Registry64);
            return create ? root.CreateSubKey(p) : root.OpenSubKey(p, write);
        }
        static RegistryHive throwHive(string h) { throw new ArgumentException("Unknown hive " + h); }
        public static object RegGet(string path, string name)
        {
            try { using (var k = Open(path)) return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }
        public static string RegStr(string path, string name) { return RegGet(path, name) as string; }
        public static int? RegInt(string path, string name) { var v = RegGet(path, name); return v is int ? (int)v : (int?)null; }
        public static void RegSet(string path, string name, object value)
        {
            if (value == null)
            {
                using (var k = Open(path, true)) if (k != null) k.DeleteValue(name, false);
                return;
            }
            using (var k = Open(path, true, true))
                k.SetValue(name, value, value is int ? RegistryValueKind.DWord : value is byte[] ? RegistryValueKind.Binary : RegistryValueKind.String);
        }

        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr res);
        public static void BroadcastSettingChange(string area) { IntPtr r; SendMessageTimeoutW((IntPtr)0xffff, 0x1A, IntPtr.Zero, area, 2, 300, out r); }

        // ---- processes
        public struct RunResult { public int Code; public string Out; public string Err; }
        public static RunResult Run(string exe, string args, int timeoutMs = 60000)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Sys32 };
            if (exe.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase)) { psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8; }
            using (var p = Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch (InvalidOperationException) { } throw new TimeoutException(Path.GetFileName(exe) + " did not finish in " + timeoutMs / 1000 + " s"); }
                Task.WaitAll(new Task[] { o, e }, 5000);
                return new RunResult { Code = p.ExitCode, Out = o.Result, Err = e.Result };
            }
        }
        public static string Tool(string name) { return Path.Combine(Sys32, name); }
        /// <summary>Runs a fixed script. Callers must never splice in text that has not been validated.</summary>
        public static RunResult PowerShell(string script, int timeoutMs = 120000)
        {
            string ps = Path.Combine(Sys32, @"WindowsPowerShell\v1.0\powershell.exe");
            string body = "$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script;
            return Run(ps, "-NoLogo -NoProfile -NonInteractive -Command \"" + body.Replace("\"", "\\\"") + "\"", timeoutMs);
        }
        public static void ShellOpen(string target) { using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { } }

        [DllImport("kernel32", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref int size);
        /// <summary>Uses PROCESS_QUERY_LIMITED_INFORMATION only: no memory access, so anti-cheat drivers have nothing to object to.</summary>
        public static string ProcessPath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { CloseHandle(h); }
        }

        [DllImport("shlwapi", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string src, StringBuilder buf, int n, IntPtr r);
        public static string Indirect(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] != '@') return s;
            var sb = new StringBuilder(1024);
            try { return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0 ? sb.ToString() : null; } catch (EntryPointNotFoundException) { return null; }
        }
        static readonly Dictionary<string, string[]> Ver = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        /// <summary>[company, description] from the file's version resource.</summary>
        public static string[] FileInfo(string path)
        {
            if (string.IsNullOrEmpty(path)) return new string[] { null, null };
            lock (Ver)
            {
                string[] r; if (Ver.TryGetValue(path, out r)) return r;
                try { var v = FileVersionInfo.GetVersionInfo(path); r = new[] { Nz(v.CompanyName), Nz(v.FileDescription) }; } catch (Exception) { r = new string[] { null, null }; }
                return Ver[path] = r;
            }
        }
        public static string Nz(string s) { return string.IsNullOrWhiteSpace(s) ? null : s.Trim(); }
    }

    /// <summary>WMI/CIM queries. Returns an empty list when a class or provider is missing.</summary>
    public static class Wmi
    {
        static readonly HashSet<string> Warned = new HashSet<string>();
        public static List<J> Query(string ns, string wql)
        {
            try { return Q(ns, wql); }
            catch (Exception e) { lock (Warned) if (Warned.Add(wql)) Log.Warn("WMI unavailable for [" + wql + "]: " + e.GetType().Name + ": " + e.Message); return new List<J>(); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static List<J> Q(string ns, string wql)
        {
            var res = new List<J>();
            var opt = new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(20), ReturnImmediately = true, Rewindable = false };
            using (var s = new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery(wql), opt))
            using (var c = s.Get())
                foreach (ManagementBaseObject o in c)
                    using (o)
                    {
                        var j = new J();
                        foreach (PropertyData p in o.Properties) j[p.Name] = p.Value is string[] ? new List<object>((string[])p.Value) : p.Value;
                        res.Add(j);
                    }
            return res;
        }
    }
}
