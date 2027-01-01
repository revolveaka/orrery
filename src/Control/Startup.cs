using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Orrery.Core;
using Orrery.Monitoring;

namespace Orrery.Control
{
    public sealed class StartupEntry { public string Id, Title, Command, Exe, Publisher, Location, Kind, Loc; public bool Enabled, Admin, Guarded; }

    /// <summary>
    /// Startup apps, toggled through the StartupApproved flags that Task Manager uses.
    /// The original entry is never deleted, so re-enabling always works.
    /// </summary>
    public static class Startup
    {
        sealed class Loc { public string Key, Run, Approved, Label; public bool Admin, Folder; }
        const string CV = @"\Microsoft\Windows\CurrentVersion\", SA = @"\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        static readonly Loc[] Locs = {
            new Loc{Key="hkcu",Run=@"HKCU\Software"+CV+"Run",Approved=@"HKCU\Software"+SA+"Run",Label="Registry, this user"},
            new Loc{Key="hklm",Run=@"HKLM\SOFTWARE"+CV+"Run",Approved=@"HKLM\SOFTWARE"+SA+"Run",Label="Registry, all users",Admin=true},
            new Loc{Key="hklm32",Run=@"HKLM\SOFTWARE\WOW6432Node"+CV+"Run",Approved=@"HKLM\SOFTWARE"+SA+"Run32",Label="Registry, all users (32-bit)",Admin=true},
            new Loc{Key="fuser",Approved=@"HKCU\Software"+SA+"StartupFolder",Label="Startup folder, this user",Folder=true},
            new Loc{Key="fall",Approved=@"HKLM\SOFTWARE"+SA+"StartupFolder",Label="Startup folder, all users",Folder=true,Admin=true},
        };
        const string UwpRoot = @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
        static readonly Regex Guard = new Regex(@"SecurityHealth|Windows Defender|RtkAud|RtHDV|Realtek|WavesSvc|Synaptics|ETDCtrl|EasyAntiCheat|vgtray|Riot Vanguard|FACEIT", RegexOptions.IgnoreCase);
        static string FolderOf(Loc l) { return Environment.GetFolderPath(l.Key == "fuser" ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup); }

        public static List<StartupEntry> All()
        {
            var r = new List<StartupEntry>();
            foreach (var l in Locs)
                try
                {
                    if (l.Folder)
                    {
                        string d = FolderOf(l); if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                        foreach (var f in Directory.GetFiles(d).Where(x => !x.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))) r.Add(Make(l, Path.GetFileName(f), f));
                    }
                    else using (var k = Win.Open(l.Run)) if (k != null) foreach (var n in k.GetValueNames().Where(x => x.Length > 0)) r.Add(Make(l, n, Convert.ToString(k.GetValue(n))));
                }
                catch (Exception e) { Log.Error("Startup location " + l.Label, e); }
            try { Uwp(r); } catch (Exception e) { Log.Error("Store startup tasks", e); }
            return r;
        }
        static StartupEntry Make(Loc l, string name, string cmd)
        {
            string exe = l.Folder ? cmd : ExeOf(cmd); var fi = Win.FileInfo(exe); var flag = Win.RegGet(l.Approved, name) as byte[];
            return new StartupEntry { Id = l.Key + "|" + name, Title = (l.Folder ? Path.GetFileNameWithoutExtension(name) : fi[1] ?? name), Command = cmd, Exe = exe, Publisher = fi[0], Location = l.Label, Loc = l.Key, Kind = "app", Admin = l.Admin, Enabled = flag == null || flag.Length == 0 || (flag[0] & 1) == 0, Guarded = Guard.IsMatch(name + " " + cmd + " " + fi[0]) };
        }
        static void Uwp(List<StartupEntry> r)
        {
            using (var root = Win.Open(UwpRoot))
            {
                if (root == null) return;
                foreach (var pfn in root.GetSubKeyNames())
                    using (var k = root.OpenSubKey(pfn))
                        foreach (var t in k.GetSubKeyNames())
                            using (var tk = k.OpenSubKey(t))
                            {
                                var st = tk.GetValue("State"); if (!(st is int)) continue; int s = (int)st; string n = pfn.Split('_')[0]; var known = Debloat.AppCatalog.Lookup(n);
                                r.Add(new StartupEntry { Id = "uwp|" + pfn + "|" + t, Title = known != null ? known.Title : Pretty(n), Command = pfn + " / " + t, Publisher = n.StartsWith("Microsoft", StringComparison.Ordinal) ? "Microsoft Corporation" : null, Location = "Store app task", Loc = "uwp", Kind = "uwp", Enabled = s == 2 || s == 4, Guarded = s == 3 || s == 4 || n.Contains("SecHealth") });
                            }
            }
        }
        public static string Pretty(string n) { string s = n.Split('.').Last(); return Regex.Replace(s, "([a-z])([A-Z])", "$1 $2"); }
        public static string ExeOf(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null; cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd[0] == '"') { int e = cmd.IndexOf('"', 1); return e > 0 ? cmd.Substring(1, e - 1) : null; }
            var m = Regex.Match(cmd, @"^(.+?\.exe)(\s|$)", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : cmd.Split(' ')[0];
        }
        public static StartupEntry Find(string id) { var e = All().FirstOrDefault(x => x.Id == id); if (e == null) throw new ArgumentException("That startup entry no longer exists."); return e; }

        public static J State(StartupEntry e)
        {
            if (e.Kind == "uwp") { var p = e.Id.Split('|'); return J.Of("enabled", e.Enabled, "state", Win.RegInt(UwpRoot + "\\" + p[1] + "\\" + p[2], "State")); }
            var l = Locs.First(x => x.Key == e.Loc); var b = Win.RegGet(l.Approved, e.Id.Substring(l.Key.Length + 1)) as byte[]; return J.Of("enabled", e.Enabled, "flag", b == null ? null : Convert.ToBase64String(b));
        }
        public static void Set(StartupEntry e, bool on)
        {
            if (e.Guarded && !on) throw new InvalidOperationException(e.Title + " belongs to security, audio, driver or anti-cheat software and is left alone.");
            if (e.Kind == "uwp") { Restore(e, J.Of("state", on ? 2 : 1)); return; }
            var f = new byte[12]; f[0] = (byte)(on ? 2 : 3); if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(f, 4);
            Restore(e, J.Of("flag", Convert.ToBase64String(f)));
        }
        public static void Restore(StartupEntry e, J state)
        {
            if (e.Kind == "uwp") { var p = e.Id.Split('|'); Win.RegSet(UwpRoot + "\\" + p[1] + "\\" + p[2], "State", state.Int("state", 2)); return; }
            var a = J.Of("loc", e.Loc, "name", e.Id.Substring(e.Loc.Length + 1), "flag", state.Str("flag")); if (e.Admin) Privileged.Admin.Call("startup.set", a); else Write(a);
        }
        internal static void WriteElevated(J a) { var l = Locs.FirstOrDefault(x => x.Key == a.Str("loc")); if (l == null || !l.Admin) throw new ArgumentException("Unknown startup location."); Write(a); }
        static void Write(J a)
        {
            var l = Locs.First(x => x.Key == a.Str("loc")); string n = a.Str("name");
            bool exists = l.Folder ? n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && File.Exists(Path.Combine(FolderOf(l), n)) : Win.RegGet(l.Run, n) != null; if (!exists) throw new ArgumentException("That startup entry no longer exists.");
            string b64 = a.Str("flag"); byte[] b = b64 == null ? null : Convert.FromBase64String(b64); if (b != null && b.Length > 64) throw new ArgumentException("Bad startup flag."); Win.RegSet(l.Approved, n, b);
        }

        public static List<object> Describe(List<Proc> running)
        {
            var ram = running.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => new { ram = g.Sum(x => x.PrivateBytes), cpu = g.Sum(x => x.CpuTicks) / 1e7 }, StringComparer.OrdinalIgnoreCase);
            return All().Select(e =>
            {
                string f = null; try { f = e.Exe == null ? null : Path.GetFileName(e.Exe); } catch (ArgumentException) { }
                var j = J.Of("id", e.Id, "title", e.Title, "publisher", e.Publisher, "location", e.Location, "command", e.Command, "enabled", e.Enabled, "admin", e.Admin, "isProtected", e.Guarded, "missing", e.Kind == "app" && e.Exe != null && Path.IsPathRooted(e.Exe) && !File.Exists(e.Exe));
                // Impact is what the program is really using right now, not an estimate.
                if (f != null && ram.ContainsKey(f)) { j["ram"] = ram[f].ram; j["cpuSeconds"] = ram[f].cpu; }
                return (object)j;
            }).OrderByDescending(x => ((J)x).Bool("enabled")).ThenByDescending(x => ((J)x).Num("ram")).ToList();
        }
    }
}
