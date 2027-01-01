using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Orrery.Backup;
using Orrery.Core;
using Orrery.Monitoring;

namespace Orrery.Optimize
{
    /// <summary>Measured condition of the PC, with every lost point explained.</summary>
    public static class Health
    {
        public static J Evaluate(J tm, J hw)
        {
            var d = new List<object>(); int score = 100; Action<string, string, int, string> hit = (node, level, pts, text) => { score -= pts; d.Add(J.Of("node", node, "level", level, "points", pts, "text", text)); };
            if (tm != null)
            {
                string sys = Path.GetPathRoot(Win.WinDir).TrimEnd('\\'); var disk = tm.Obj("disk"); if (disk != null) foreach (var v in disk.Arr("volumes").OfType<J>()) { double f = 100 * v.Num("free") / Math.Max(1, v.Num("total")); bool s = v.Str("letter") == sys; if (f < 5) hit("storage", s ? "critical" : "warn", s ? 25 : 8, v.Str("letter") + " has only " + f.ToString("0") + "% free"); else if (f < 12 && s) hit("storage", "warn", 10, v.Str("letter") + " has " + f.ToString("0") + "% free. Windows works best above 12%"); }
                var ram = tm.Obj("ram"); if (ram != null) { if (ram.Str("pressure") == "critical") hit("ram", "critical", 25, "Memory is nearly full"); else if (ram.Str("pressure") == "high") hit("ram", "warn", 12, "Memory pressure is high"); }
                var gpu = tm.Obj("gpu"); if (gpu != null && gpu.Num("temp") >= 90) hit("gpu", "critical", 20, "Graphics card is at " + gpu.Int("temp") + " °C"); else if (gpu != null && gpu.Num("temp") >= 84) hit("gpu", "warn", 8, "Graphics card is at " + gpu.Int("temp") + " °C");
                var net = tm.Obj("net"); if (net != null && net.Get("connected") is bool && !net.Bool("connected")) hit("network", "warn", 5, "No network connection"); else if (net != null && net.Int("lossSamples") >= 10 && net.Num("loss") >= 5) hit("network", "warn", 8, net.Num("loss").ToString("0") + "% of test packets were lost");
                if (tm.Num("uptime") > 14 * 86400) hit("windows", "warn", 4, "Windows has been running for " + (int)(tm.Num("uptime") / 86400) + " days without a restart");
            }
            if (hw != null)
            {
                foreach (var k in hw.Arr("disks").OfType<J>()) { if (k.Str("health") == "Unhealthy") hit("storage", "critical", 35, k.Str("name") + " reports it is failing. Back up now"); else if (k.Str("health") == "Warning") hit("storage", "critical", 20, k.Str("name") + " reports a health warning"); }
                var ds = hw.Obj("display"); if (ds != null && ds.Int("maxHz") >= ds.Int("hz") + 15 && ds.Int("hz") > 0) hit("gaming", "warn", 5, "Main display runs at " + ds.Int("hz") + " Hz but supports " + ds.Int("maxHz") + " Hz");
            }
            return J.Of("score", Math.Max(0, score), "issues", d);
        }
    }

    /// <summary>The OPTIMIZE PC pipeline: scan, recommend, let the user review, apply, verify, report. Scanning never changes anything.</summary>
    public sealed class Scanner
    {
        readonly Telemetry _tm; public J LastScan, LastReport; int _busy; public bool Busy { get { return _busy != 0; } } public Scanner(Telemetry t) { _tm = t; try { if (File.Exists(F)) LastScan = Json.ParseObj(File.ReadAllText(F)); } catch (FormatException) { } }
        static string F { get { return Paths.File("last-scan.json"); } }
        static readonly Regex AutoLaunch = new Regex(@"discord|spotify|steam\b|epicgameslauncher|epic games launcher|ea ?desktop|ealauncher|origin|ubisoft|uplay|battle\.net|gog ?galaxy|teams|skype|opera|MicrosoftEdgeAutoLaunch|chrome|brave|ccleaner|adobe|creative cloud|acrobat|itunes|cortana|utorrent|bittorrent|zoom|slack|whatsapp|telegram|wallpaper|overwolf|curseforge|medal|outplayed|copilot|phone ?link|roblox|capcut|mumu|bluestacks|ldplayer", RegexOptions.IgnoreCase);

        public J Scan(Action<J> emit, CancellationToken ct)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) throw new InvalidOperationException("A scan or optimization is already running.");
            try
            {
                var recs = new List<object>(); var notes = new List<object>(); string stage = null; int idx = 0; const int N = 7; var hw = Hardware.Get(true); var last = _tm.Last ?? _tm.Sample(); var cpuN = new List<double>(); var gpuN = new List<double>();
                Action<string, string, string> note = (lvl, t, x) => notes.Add(J.Of("stage", stage, "level", lvl, "title", t, "text", x));
                Action<string, string, string, string, string, bool, bool, bool, J> rec = (id, t, why, cost, mode, pick, admin, restart, act) => recs.Add(J.Of("id", id, "stage", stage, "title", t, "why", why, "cost", cost, "mode", mode, "pick", pick, "admin", admin, "restart", restart, "action", act, "undo", act.Str("kind") != "store" && act.Str("kind") != "cleanup"));
                Action<string, string, Action> run = (id, label, body) => { ct.ThrowIfCancellationRequested(); stage = id; int r0 = recs.Count, n0 = notes.Count; emit(J.Of("stage", id, "label", label, "state", "start", "pct", 100.0 * idx / N)); try { body(); } catch (OperationCanceledException) { throw; } catch (Exception e) { Log.Error("Scan stage " + id, e); note("info", "Part of this check could not run", e.Message); } idx++; emit(J.Of("stage", id, "state", "done", "pct", 100.0 * idx / N, "recs", recs.Count - r0, "notes", notes.Skip(n0).ToList())); };
                Action<string> setting = id => { var s = Catalog.Find(id); if (s.Blocked() != null || s.IsOn(s.Read())) return; rec("setting:" + id, s.Title, s.Why, s.Cost, s.Mode, s.Mode == "safe" && !s.Preference, s.Admin, s.Restart, J.Of("kind", "setting", "id", id)); };
                var cpu = hw.Obj("cpu"); bool bat = last.Obj("power") != null && last.Obj("power").Bool("battery");

                run("cpu", "Reading processor load", () =>
                {
                    for (int i = 0; i < 4; i++) { ct.ThrowIfCancellationRequested(); Thread.Sleep(1000); var t = _tm.Last; if (t == null) continue; cpuN.Add(t.Obj("cpu").Num("usage")); if (t.Obj("gpu").Get("usage") != null) gpuN.Add(t.Obj("gpu").Num("usage")); }
                    double a = cpuN.Count > 0 ? cpuN.Average() : 0; var top = _tm.Processes.Last.GroupBy(p => p.Name).Select(g => new { g.Key, c = g.Sum(x => x.Cpu) }).OrderByDescending(x => x.c).First(); note(a > 40 ? "warn" : "ok", "Processor load is " + a.ToString("0") + "%", a > 40 ? top.Key + " is using the most (" + top.c.ToString("0") + "%). Close it before playing if you do not need it." : "Measured over 4 seconds on " + cpu.Str("name") + ".");
                    var pi = Power.Info(cpu.Str("name"), bat); var adv = pi.Obj("advice"); if (pi.Bool("saver")) rec("plan:balanced", "Leave the Power saver plan", "Power saver caps processor speed. This alone can halve frame rates.", "Uses more power under load.", "safe", true, false, false, J.Of("kind", "plan", "scheme", Power.Balanced.ToString())); else if (adv.Str("plan") == "high" && pi.Str("active") == Power.Balanced.ToString()) setting("powerplan"); note("info", "Power plan: " + pi.Str("name"), adv.Str("why"));
                });
                run("gpu", "Inspecting graphics", () =>
                {
                    var g = hw.Arr("gpus").OfType<J>().FirstOrDefault(); if (g == null) { note("info", "No graphics card identified", "Windows did not report a hardware adapter."); return; }
                    note("ok", g.Str("name"), (g.Num("vram") / 1073741824).ToString("0.#") + " GB video memory, driver " + (g.Str("driver") ?? "unknown") + "."); DateTime dd; if (g.Get("driverDate") is DateTime && (dd = (DateTime)g.Get("driverDate")) < DateTime.Now.AddMonths(-9)) note("warn", "Graphics driver is from " + dd.ToString("MMMM yyyy"), "Newer drivers often carry fixes for recent games. Get it from " + g.Str("vendor") + " directly, not from a driver updater.");
                    var ds = hw.Obj("display"); if (ds.Int("maxHz") >= ds.Int("hz") + 15) note("warn", "Display runs at " + ds.Int("hz") + " Hz, supports " + ds.Int("maxHz") + " Hz", "Raise it in Settings > System > Display > Advanced display. This is the biggest visible improvement available."); setting("hags"); setting("vrr");
                });
                run("ram", "Analysing memory", () =>
                {
                    var t = _tm.Last ?? last; var m = t.Obj("ram"); note(m.Str("pressure") == "low" || m.Str("pressure") == "moderate" ? "ok" : "warn", "Memory pressure is " + m.Str("pressure"), (m.Num("used") / 1073741824).ToString("0.0") + " of " + (m.Num("total") / 1073741824).ToString("0.0") + " GB in use, " + (m.Num("commit") / 1073741824).ToString("0.0") + " GB committed.");
                    var st = hw.Obj("ram").Arr("sticks").OfType<J>().ToList(); if (st.Count > 0) { int run_ = st.Max(x => x.Int("running")), rated = st.Max(x => x.Int("rated")); if (run_ > 0 && rated > run_ + 100) note("warn", "Memory runs at " + run_ + " MT/s, rated for " + rated, "Turn on XMP or EXPO in your BIOS. It is a manual step that Orrery cannot and will not do for you."); if (st.Count == 1) note("warn", "Only one memory stick", "A matching second stick enables dual channel, which helps minimum FPS in processor-heavy games, most of all with integrated graphics."); }
                });
                run("storage", "Checking drives", () =>
                {
                    foreach (var d in hw.Arr("disks").OfType<J>()) { string h = d.Str("health"); note(h == "Healthy" ? "ok" : h == null ? "info" : "critical", d.Str("name") + " (" + d.Str("kind") + ")", h == null ? "This drive does not report its health." : "Windows reports: " + h + "."); if (d.Bool("hdd") && d.Arr("letters").Contains(Path.GetPathRoot(Win.WinDir).TrimEnd('\\'))) note("warn", "Windows is on a hard disk", "Moving Windows to an SSD is the single largest speed-up this PC could get."); }
                    long b = Debloat.Cleanup.Preview().Cast<J>().Sum(x => (long)x.Num("bytes")); if (b > 200L << 20) rec("cleanup", "Delete " + (b / 1073741824.0).ToString("0.0") + " GB of old temporary files", "Files in your temp folder that nothing has touched for a week. Frees space, does not raise FPS.", "Cannot be undone.", "advanced", true, false, false, J.Of("kind", "cleanup"));
                });
                run("windows", "Inspecting Windows", () =>
                {
                    foreach (var id in new[] { "gamemode", "bgrecord", "gamedvr", "windowedopt", "consumerapps", "edgeboost", "widgets", "bgapps", "transparency", "animations", "mouseaccel", "adid" }) setting(id);
                    if (Win.RegInt(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") == 1) note("info", "Memory integrity is on", "It protects the kernel and can cost a few percent in some games. Orrery reports it but does not switch off security features.");
                    try { foreach (var a in Debloat.Apps.Store(false).Cast<J>().Where(x => x.Str("class") == "safe")) rec("store:" + a.Str("id"), "Remove " + a.Str("title"), a.Str("what"), a.Str("loss"), "advanced", true, false, false, J.Of("kind", "store", "id", a.Str("id"))); } catch (Exception e) { note("info", "Store apps could not be listed", e.Message); }
                    foreach (var s in Control.Services.Suggestions()) rec("service:" + s.Str("name"), "Set '" + s.Str("title") + "' to " + Control.Services.Label(s.Int("suggest")), s.Str("purpose"), s.Str("advice"), "advanced", false, true, false, J.Of("kind", "service", "name", s.Str("name"), "start", s.Int("suggest")));
                });
                run("startup", "Reviewing startup apps", () =>
                {
                    var on = Control.Startup.Describe(_tm.Processes.Last).Cast<J>().Where(x => x.Bool("enabled") && !x.Bool("isProtected")).ToList(); note(on.Count > 8 ? "warn" : "ok", on.Count + " apps start with Windows", on.Count > 8 ? "Fewer startup apps means a faster sign-in and more free memory." : "That is a reasonable number.");
                    foreach (var e in on) { double mb = e.Num("ram") / 1048576; bool known = AutoLaunch.IsMatch(e.Str("title") + " " + e.Str("command")); if (!known && mb < 150) continue; rec("startup:" + e.Str("id"), "Stop " + e.Str("title") + " starting with Windows", (mb > 1 ? "It is using " + mb.ToString("0") + " MB right now. " : "") + "You can still open it whenever you want.", "It will not run until you open it" + (Regex.IsMatch(e.Str("title") + e.Str("command"), "discord|teams|slack|whatsapp|skype|telegram", RegexOptions.IgnoreCase) ? ", so you will not get its messages until then." : "."), known ? "safe" : "advanced", known, e.Bool("admin"), false, J.Of("kind", "startup", "id", e.Str("id"))); }
                });
                run("network", "Testing network", () =>
                {
                    string host = Config.Str("pingTarget", "1.1.1.1"); var p = Network.Probe.Ping(host, 12); if (p.Int("received") == 0) note("warn", "No reply from " + host, "It may block ping, or the connection is down."); else note(p.Num("loss") > 0 || p.Num("jitter") > 10 ? "warn" : "ok", p.Num("avg").ToString("0") + " ms to " + host, p.Num("loss").ToString("0") + "% loss, " + p.Num("jitter").ToString("0.0") + " ms jitter over " + p.Int("sent") + " probes."); setting("deliveryopt");
                });
                var tm2 = _tm.Last ?? last; var res = J.Of("time", DateTime.UtcNow, "recs", recs, "notes", notes, "measured", Measure(cpuN)); res["health"] = Health.Evaluate(tm2, hw); LastScan = res; Paths.WriteAtomic(F, Json.Write(res)); Log.Info("Scan finished: " + recs.Count + " suggestions, " + notes.Count + " notes"); return res;
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }
        J Measure(List<double> cpu = null)
        {
            if (cpu == null) { cpu = new List<double>(); for (int i = 0; i < 4; i++) { Thread.Sleep(1000); if (_tm.Last != null) cpu.Add(_tm.Last.Obj("cpu").Num("usage")); } }
            var t = _tm.Last ?? _tm.Sample(); return J.Of("cpu", cpu.Count > 0 ? (object)cpu.Average() : null, "ramUsed", t.Obj("ram").Num("used"), "commit", t.Obj("ram").Num("commit"), "processes", t.Obj("cpu").Int("procs"), "startup", Control.Startup.All().Count(x => x.Enabled));
        }

        static J ApplyOne(J a)
        {
            switch (a.Str("kind"))
            {
                case "setting": return Changes.Setting(a.Str("id"), true);
                case "plan": return Changes.Plan(a.Str("scheme"));
                case "startup": return Changes.Startup(a.Str("id"), false);
                case "service": return Changes.Service(a.Str("name"), a.Int("start"), true);
                case "store": return Debloat.Apps.RemoveStore(a.Str("id"));
                case "cleanup": return Debloat.Cleanup.Run();
            }
            throw new ArgumentException("Unknown action.");
        }
        /// <param name="ids">ids from the last scan. Actions are looked up there, never taken from the caller.</param>
        public J Apply(List<string> ids, string mode, bool restorePoint, Action<J> emit)
        {
            if (LastScan == null) throw new InvalidOperationException("Run a scan first."); if (Interlocked.Exchange(ref _busy, 1) == 1) throw new InvalidOperationException("A scan or optimization is already running.");
            try
            {
                var picked = LastScan.Arr("recs").OfType<J>().Where(r => ids.Contains(r.Str("id")) && (mode != "safe" || r.Str("mode") == "safe")).ToList(); var results = new List<object>(); var before = LastScan.Obj("measured"); J rp = null; int done = 0; bool declined = false;
                if (restorePoint && picked.Count > 0) { emit(J.Of("state", "restorepoint", "pct", 0)); try { rp = (J)Privileged.Admin.Call("restorepoint", new J(), 240000); } catch (Exception e) { rp = J.Of("created", false, "note", e.Message); declined = e is Privileged.ElevationDeclinedException; } }
                foreach (var r in picked)
                {
                    emit(J.Of("state", "applying", "id", r.Str("id"), "title", r.Str("title"), "stage", r.Str("stage"), "pct", 100.0 * done / picked.Count)); J o;
                    // One "no" to the Windows prompt is a no for the whole run. Do not ask again for every item.
                    if (declined && r.Bool("admin") && !Privileged.Admin.Ready) o = J.Of("ok", false, "error", "Skipped: needs administrator permission.");
                    else try { o = ApplyOne(r.Obj("action")); } catch (Exception e) { declined |= e is Privileged.ElevationDeclinedException; o = J.Of("ok", false, "error", e.Message); Log.Error("Apply " + r.Str("id"), e); }
                    o["id"] = r.Str("id"); o["title"] = r.Str("title"); o["restart"] = r.Bool("restart"); o["undo"] = r.Bool("undo"); results.Add(o); done++; emit(J.Of("state", "applied", "id", r.Str("id"), "ok", o.Bool("ok"), "verified", o.Bool("verified"), "error", o.Str("error"), "pct", 100.0 * done / picked.Count));
                }
                emit(J.Of("state", "verifying", "pct", 100)); var after = Measure(); var okIds = new HashSet<string>(results.Cast<J>().Where(x => x.Bool("ok")).Select(x => x.Str("id"))); LastScan["recs"] = LastScan.Arr("recs").OfType<J>().Where(r => !okIds.Contains(r.Str("id"))).Cast<object>().ToList(); Paths.WriteAtomic(F, Json.Write(LastScan));
                LastReport = J.Of("time", DateTime.UtcNow, "mode", mode, "restorePoint", rp, "results", results, "before", before, "after", after, "restart", results.Cast<J>().Any(x => x.Bool("ok") && x.Bool("restart"))); string f = Path.Combine(Paths.Dir("reports"), "Orrery report " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".txt"); File.WriteAllText(f, Text(LastReport), Encoding.UTF8); LastReport["file"] = f; return LastReport;
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }
        static string Text(J r)
        {
            var sb = new StringBuilder("ORRERY OPTIMIZATION REPORT\r\n" + DateTime.Now.ToString("f") + "   Mode: " + r.Str("mode") + "\r\n\r\nCHANGES\r\n"); foreach (var x in r.Arr("results").OfType<J>()) sb.Append("  [" + (!x.Bool("ok") ? "FAILED" : x.Bool("verified") ? "VERIFIED" : "UNVERIFIED") + "] " + x.Str("title") + (x.Str("error") != null ? " - " + x.Str("error") : "") + (x.Bool("restart") ? " (after restart)" : "") + "\r\n");
            J b = r.Obj("before"), a = r.Obj("after"); Func<J, string, double, string, string> f = (j, k, div, u) => j == null || j.Get(k) == null ? "n/a" : (j.Num(k) / div).ToString("0.#") + u; sb.Append("\r\nMEASURED (before -> after)\r\n"); sb.Append("  Processor load: " + f(b, "cpu", 1, "%") + " -> " + f(a, "cpu", 1, "%") + "\r\n  Memory in use:  " + f(b, "ramUsed", 1073741824, " GB") + " -> " + f(a, "ramUsed", 1073741824, " GB") + "\r\n  Processes:      " + f(b, "processes", 1, "") + " -> " + f(a, "processes", 1, "") + "\r\n  Startup apps:   " + f(b, "startup", 1, "") + " -> " + f(a, "startup", 1, "") + "\r\n");
            sb.Append("\r\nThese are single snapshots and move by themselves from second to second. Startup changes show after the next restart.\r\nFPS is not listed because it was not measured here: use the benchmark in Game Optimizer.\r\n"); return sb.ToString();
        }
    }
}
