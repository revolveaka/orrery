using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Orrery.Core;
using Orrery.Monitoring;

namespace Orrery.Gaming
{
    public sealed class Game { public string Id, Name, Dir, Exe, Source; }

    public static class GameLibrary
    {
        static List<Game> _cache;
        // Steam also sells programs. These run for hours in the background and must not count as playing.
        static readonly HashSet<string> SteamTools = new HashSet<string> { "431960", "250820", "228980", "629520", "1905180", "365670", "993090", "223850", "1325860", "908520", "431730", "227260", "1360220", "607380", "1173510", "388080", "280680", "1009850", "868020", "616720", "1070560", "1391110", "1628350", "1493710" };
        static readonly Regex ToolName = new Regex(@"^(Wallpaper Engine|SteamVR|Soundpad|OBS Studio|Blender|Lossless Scaling|3DMark|VTube Studio|fpsVR|Aseprite|DisplayFusion|Krita|Borderless Gaming|MyDockFinder|OVR ?Toolkit|XSOverlay|Live2DViewerEX|Desktop Mate|Rainmeter|Process Lasso|Voicemod|PC Building.*Tool|.*(Dedicated Server|Soundtrack|SDK|Editor))$", RegexOptions.IgnoreCase);
        public static bool IsTool(Game g) { return g.Source == "Steam" && (SteamTools.Contains(g.Id.Substring(6)) || ToolName.IsMatch(g.Name)); }
        public static void Hide(string id) { Config.Change(c => { var l = c.Arr("notGames"); if (!l.Contains(id)) l.Add(id); c["notGames"] = l; }); All(true); }
        public static void ShowHidden() { Config.Change(c => c.Remove("notGames")); All(true); }
        public static List<Game> All(bool rescan = false)
        {
            if (_cache != null && !rescan) return _cache; var r = new List<Game>();
            foreach (Action<List<Game>> f in new Action<List<Game>>[] { Steam, Epic, Gog, Ubisoft, Xbox, Roblox, Riot, Manual }) try { f(r); } catch (Exception e) { Log.Error("Game scan (" + f.Method.Name + ")", e); }
            var hide = new HashSet<string>(Config.With(c => c.Strs("notGames").ToList())); return _cache = r.Where(g => !hide.Contains(g.Id) && !IsTool(g)).GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static IEnumerable<KeyValuePair<string, string>> Vdf(string text) { foreach (Match m in Regex.Matches(text, "\"([^\"]+)\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"")) yield return new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value.Replace("\\\\", "\\")); }
        static void Steam(List<Game> r)
        {
            string root = Win.RegStr(@"HKCU\Software\Valve\Steam", "SteamPath") ?? Win.RegStr(@"HKLM\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"); if (root == null) return; root = root.Replace('/', '\\');
            var libs = new List<string> { root }; string lf = Path.Combine(root, @"steamapps\libraryfolders.vdf"); if (File.Exists(lf)) libs.AddRange(Vdf(File.ReadAllText(lf)).Where(x => x.Key == "path").Select(x => x.Value));
            foreach (var l in libs.Select(x => x.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string sa = Path.Combine(l, "steamapps"); if (!Directory.Exists(sa)) continue;
                foreach (var f in Directory.GetFiles(sa, "appmanifest_*.acf"))
                {
                    var v = Vdf(File.ReadAllText(f)).GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.First().Value); string id, n, d; if (!v.TryGetValue("appid", out id) || !v.TryGetValue("name", out n) || !v.TryGetValue("installdir", out d)) continue;
                    if (id == "228980" || Regex.IsMatch(n, @"^(Proton |Steam Linux Runtime|SteamVR|Steamworks)")) continue; string dir = Path.Combine(sa, "common", d); if (Directory.Exists(dir)) r.Add(new Game { Id = "steam:" + id, Name = n, Dir = dir, Source = "Steam" });
                }
            }
        }
        static void Epic(List<Game> r)
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests"); if (!Directory.Exists(d)) return;
            foreach (var f in Directory.GetFiles(d, "*.item")) { var j = Json.ParseObj(File.ReadAllText(f)); string loc = j.Str("InstallLocation"), app = j.Str("AppName"); if (loc == null || !Directory.Exists(loc) || !j.Strs("AppCategories").Contains("games")) continue; r.Add(new Game { Id = "epic:" + app, Name = j.Str("DisplayName") ?? app, Dir = loc.Replace('/', '\\'), Source = "Epic Games" }); }
        }
        static void Gog(List<Game> r) { const string k = @"HKLM\SOFTWARE\WOW6432Node\GOG.com\Games"; using (var g = Win.Open(k)) if (g != null) foreach (var s in g.GetSubKeyNames()) { string p = Win.RegStr(k + "\\" + s, "path"); if (p != null && Directory.Exists(p) && string.IsNullOrEmpty(Win.RegStr(k + "\\" + s, "dependsOn"))) r.Add(new Game { Id = "gog:" + s, Name = Win.RegStr(k + "\\" + s, "gameName") ?? s, Dir = p, Source = "GOG" }); } }
        static void Ubisoft(List<Game> r) { const string k = @"HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"; using (var g = Win.Open(k)) if (g != null) foreach (var s in g.GetSubKeyNames()) { string p = Win.RegStr(k + "\\" + s, "InstallDir"); if (p != null && Directory.Exists(p)) r.Add(new Game { Id = "ubi:" + s, Name = new DirectoryInfo(p).Name, Dir = p.Replace('/', '\\').TrimEnd('\\'), Source = "Ubisoft" }); } }
        static void Xbox(List<Game> r) { foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady)) { string p = Path.Combine(d.Name, "XboxGames"); if (Directory.Exists(p)) foreach (var g in Directory.GetDirectories(p)) { string n = Path.GetFileName(g); if (n != "GameSave" && Directory.Exists(Path.Combine(g, "Content"))) r.Add(new Game { Id = "xbox:" + n, Name = n, Dir = g, Source = "Xbox" }); } } }
        static void Roblox(List<Game> r) { string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), v = new[] { "Roblox", "Bloxstrap", "Fishstrap" }.Select(x => Path.Combine(la, x, "Versions")).FirstOrDefault(Directory.Exists); if (v != null) r.Add(new Game { Id = "roblox", Name = "Roblox", Dir = v, Exe = "RobloxPlayerBeta.exe", Source = "Roblox" });
            r.Add(new Game { Id = "minecraft", Name = "Minecraft (Java)", Exe = "javaw.exe", Source = "Minecraft" }); if (!MinecraftPresent()) r.RemoveAt(r.Count - 1); }
        static bool MinecraftPresent() { string u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); return Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft")) || Directory.Exists(Path.Combine(u, @"curseforge\minecraft")); }
        static void Riot(List<Game> r) { foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady)) foreach (var g in new[] { new[] { "VALORANT", "VALORANT" }, new[] { "League of Legends", "League of Legends" } }) { string p = Path.Combine(d.Name, "Riot Games", g[0]); if (Directory.Exists(p)) r.Add(new Game { Id = "riot:" + g[0], Name = g[1], Dir = p, Source = "Riot" }); } }
        static void Manual(List<Game> r) { foreach (var o in Config.With(c => c.Arr("games").OfType<J>().ToList())) r.Add(new Game { Id = "manual:" + o.Str("path").ToLowerInvariant(), Name = o.Str("name"), Dir = Path.GetDirectoryName(o.Str("path")), Exe = Path.GetFileName(o.Str("path")), Source = "Added by you" }); }
        public static void Add(string path) { if (!File.Exists(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Pick the game's .exe file."); string n = Win.FileInfo(path)[1] ?? Path.GetFileNameWithoutExtension(path); Config.Change(c => { var l = c.Arr("games"); if (!l.OfType<J>().Any(x => string.Equals(x.Str("path"), path, StringComparison.OrdinalIgnoreCase))) l.Add(J.Of("path", path, "name", n)); c["games"] = l; }); All(true); }
        public static void Remove(string id) { Config.Change(c => c["games"] = c.Arr("games").OfType<J>().Where(x => "manual:" + x.Str("path").ToLowerInvariant() != id).Cast<object>().ToList()); All(true); }

        static readonly Regex Helper = new Regex(@"crash|report|unins|setup|install|redist|vcredist|dxsetup|launcher|updater|patch|helper|webhelper|cefprocess|subprocess|EasyAntiCheat|start_protected_game|BEService|BattlEye|anticheat|vgc|7z|dotnet|UE4PrereqSetup|QtWebEngine|overlay|bootstrap", RegexOptions.IgnoreCase);
        static readonly Regex Mc = new Regex(@"minecraft|curseforge|modrinth|java-runtime-|prismlauncher|multimc|atlauncher", RegexOptions.IgnoreCase);
        public static bool Matches(Game g, string exe, string path)
        {
            if (path == null) return false; if (g.Id == "roblox") return exe.Equals(g.Exe, StringComparison.OrdinalIgnoreCase); if (g.Id == "minecraft") return exe.Equals("javaw.exe", StringComparison.OrdinalIgnoreCase) && Mc.IsMatch(path);
            if (g.Exe != null && !exe.Equals(g.Exe, StringComparison.OrdinalIgnoreCase)) return false; if (!path.StartsWith(g.Dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return false; return g.Exe != null || !Helper.IsMatch(exe);
        }
    }

    public sealed class Profile { public string Id, Title, What, Plan; public string[] On; public bool Ease, AskClose; }

    public static class Profiles
    {
        // Every switch below is a catalogue setting that is applied when the game starts and restored when it ends.
        public static readonly List<Profile> BuiltIn = new List<Profile> {
            new Profile { Id="competitive", Title="Competitive", What="Lowest latency: steady clocks, raw mouse movement, no capture hook.", Plan="auto", On=new[]{"gamemode","bgrecord","gamedvr","windowedopt","mouseaccel"}, Ease=true },
            new Profile { Id="maximum", Title="Maximum performance", What="Every temporary switch that can free CPU or GPU time.", Plan="high", On=new[]{"gamemode","bgrecord","gamedvr","windowedopt","transparency","animations"}, Ease=true },
            new Profile { Id="balanced", Title="Balanced gaming", What="Game Mode on and background recording off. Everything else stays as you like it.", Plan="keep", On=new[]{"gamemode","bgrecord","windowedopt"} },
            new Profile { Id="lowend", Title="Low-end PC", What="Strips desktop effects and eases off the background apps you pick.", Plan="high", On=new[]{"gamemode","bgrecord","gamedvr","transparency","animations"}, Ease=true },
            new Profile { Id="streaming", Title="Streaming + gaming", What="Keeps capture working and leaves OBS, Discord and browsers at full speed.", Plan="auto", On=new[]{"gamemode","windowedopt"} },
            new Profile { Id="custom", Title="Custom", What="Your own mix.", Plan="keep", On=new[]{"gamemode","bgrecord"} },
        };
        public static readonly string[] Allowed = { "gamemode", "bgrecord", "gamedvr", "windowedopt", "vrr", "transparency", "animations", "mouseaccel" };
        public static Profile Get(string id)
        {
            var p = BuiltIn.FirstOrDefault(x => x.Id == id) ?? BuiltIn[2]; if (p.Id != "custom") return p; var c = Config.With(x => x.Obj("customProfile")); if (c == null) return p;
            string plan = c.Str("plan", "keep"); return new Profile { Id = p.Id, Title = p.Title, What = p.What, Plan = new[] { "keep", "auto", "balanced", "high", "ultimate" }.Contains(plan) ? plan : "keep", On = c.Strs("on").Where(Allowed.Contains).ToArray(), Ease = c.Bool("ease") };
        }
        public static string For(string gameId) { return Config.With(c => { var m = c.Obj("gameProfiles"); return (m == null ? null : m.Str(gameId)) ?? c.Str("defaultProfile", "balanced"); }); }
        public static object Describe(Profile p) { return J.Of("id", p.Id, "title", p.Title, "what", p.What, "plan", p.Plan, "on", p.On, "ease", p.Ease); }
    }

    /// <summary>Temporary settings for one play session. The original values go to disk before anything changes, so even a power cut is recoverable.</summary>
    public sealed class SessionGuard
    {
        static string F { get { return Paths.File("session.json"); } } readonly object _gate = new object(); J _s;
        public bool Active { get { return _s != null; } } public J State { get { return _s; } }

        /// <summary>Called once at start-up: puts back anything a crash left behind.</summary>
        public bool Recover()
        {
            lock (_gate) { if (!File.Exists(F)) return false; try { _s = Json.ParseObj(File.ReadAllText(F)); } catch (FormatException e) { Log.Error("Session file damaged", e); File.Move(F, F + ".damaged"); return false; } Log.Warn("Restoring settings left over from an interrupted session"); Restore(null); return true; }
        }
        public J Apply(Profile p, string cpu, bool battery, List<Proc> procs)
        {
            lock (_gate)
            {
                if (_s != null) Restore(procs); var saved = new List<object>(); var done = new List<object>(); var failed = new List<object>(); _s = J.Of("profile", p.Id, "started", DateTime.UtcNow, "saved", saved, "eased", new List<object>());
                Action<string, Func<Optimize.Setting, J>> put = (id, target) =>
                {
                    var s = Optimize.Catalog.Find(id); if (s.Blocked() != null || s.Admin) return;
                    try { J before = s.Read(), want = target(s); if (id != "powerplan" ? s.IsOn(before) : Optimize.Setting.Same(before, want)) { done.Add(J.Of("title", s.Title, "already", true)); return; } saved.Insert(0, J.Of("id", id, "before", before, "after", want)); Save(); s.Write(want); done.Add(J.Of("title", id == "powerplan" ? "Power plan: " + Optimize.Power.Name(Guid.Parse(want.Str("scheme"))) : s.Title)); }
                    catch (Exception e) { Log.Error("Session setting " + id, e); failed.Add(s.Title + ": " + e.Message); }
                };
                foreach (var id in p.On) put(id, s => s.Target(true));
                try
                {
                    string plan = p.Plan == "auto" ? Optimize.Power.Advice(cpu, battery).Str("plan") : p.Plan; if (plan == "ultimate" && battery) plan = "high";
                    if (plan != "keep") { var g = Optimize.Power.Resolve(plan, true) ?? Optimize.Power.Resolve("high", true); if (g != null) put("powerplan", s => J.Of("scheme", g.ToString())); }
                }
                catch (Exception e) { Log.Error("Session power plan", e); failed.Add("Power plan: " + e.Message); }
                if (p.Ease)
                {
                    var list = Config.With(c => c.Strs("easeApps").ToList()); var eased = (List<object>)_s["eased"];
                    foreach (var q in procs.Where(x => list.Contains(x.Name, StringComparer.OrdinalIgnoreCase))) { uint prev = ProcessRules.Efficiency(q, true); if (prev != 0) eased.Add(J.Of("pid", q.Pid, "created", q.CreateTime, "name", q.Name, "priority", prev)); }
                    if (eased.Count > 0) done.Add(J.Of("title", "Efficiency mode for " + eased.Cast<J>().Select(x => x.Str("name")).Distinct().Count() + " background app(s)"));
                }
                Save(); _s["done"] = done; _s["failed"] = failed; Log.Info("Profile " + p.Id + " applied: " + done.Count + " ok, " + failed.Count + " failed"); return J.Of("profile", p.Id, "done", done, "failed", failed);
            }
        }
        void Save() { Paths.WriteAtomic(F, Json.Write(_s)); }
        public int Restore(List<Proc> procs)
        {
            lock (_gate)
            {
                if (_s == null) return 0; int n = 0; var keep = new List<object>();
                foreach (var o in _s.Arr("saved").OfType<J>())
                {
                    var s = Optimize.Catalog.All.FirstOrDefault(x => x.Id == o.Str("id")); if (s == null) continue;
                    try
                    {
                        // If you changed the setting yourself while playing, your choice wins.
                        var now = s.Read(); if (o.Obj("after") != null && !Optimize.Setting.Same(now, o.Obj("after"))) { Log.Info("Left " + s.Id + " alone: changed by someone else during the session"); continue; }
                        s.Write(o.Obj("before")); n++;
                    }
                    catch (Exception e) { Log.Error("Restore " + s.Id, e); keep.Add(o); }
                }
                foreach (var e in _s.Arr("eased").OfType<J>()) { var p = (procs ?? new ProcessTable().Sample()).FirstOrDefault(x => x.Pid == e.Int("pid") && x.CreateTime == (long)e.Num("created")); if (p != null) ProcessRules.Efficiency(p, false, (uint)e.Int("priority", 0x20)); }
                if (keep.Count > 0) { _s["saved"] = keep; _s["eased"] = new List<object>(); Save(); } else File.Delete(F);
                _s = null; Log.Info("Session settings restored: " + n); return n;
            }
        }
    }

    /// <summary>Watches the process list for known games and runs the apply, monitor, restore cycle.</summary>
    public sealed class GameWatcher
    {
        readonly Telemetry _tm; public readonly SessionGuard Session = new SessionGuard(); public readonly FrameStore Frames = new FrameStore();
        readonly HashSet<long> _seen = new HashSet<long>(); Game _game; readonly HashSet<int> _pids = new HashSet<int>(); DateTime _gone; readonly List<double> _cpu = new List<double>(), _gpu = new List<double>(), _ram = new List<double>(), _vram = new List<double>(), _temp = new List<double>();
        public event Action<J> Started, Ended; public volatile bool Capturing; DateTime _start; public volatile string ManualProfile; readonly object _gate = new object();
        public GameWatcher(Telemetry t) { _tm = t; t.Tick += OnTick; Privileged.Admin.Event += (ev, d) => { if (ev == "frames") Frames.Push((J)d); if (ev == "elevated" && !(bool)d) Capturing = false; }; }
        public Game Current { get { return _game; } }
        volatile string _dropped;
        /// <summary>The user says this is not a game: end the session now and put the settings back.</summary>
        public void Drop(string id) { _dropped = id; }
        volatile bool _again;
        /// <summary>Re-check programs that are already running, for example after a game was added.</summary>
        public void LookAgain() { _again = true; }

        void OnTick(J j)
        {
            if (!System.Threading.Monitor.TryEnter(_gate)) return;
            try
            {
                if (_again) { _again = false; _seen.Clear(); } var procs = _tm.Processes.Last; var alive = new HashSet<int>(procs.Select(p => p.Pid));
                if (Config.Bool("gameDetection", true))
                    foreach (var p in procs)
                    {
                        if (p.Session == 0 || !_seen.Add(p.CreateTime ^ ((long)p.Pid << 40))) continue; if (ProcessRules.IsProtectedName(p.Name)) continue; string path = Win.ProcessPath(p.Pid); if (path == null) continue;
                        var g = _game != null && GameLibrary.Matches(_game, p.Name, path) ? _game : GameLibrary.All().FirstOrDefault(x => GameLibrary.Matches(x, p.Name, path)); if (g == null) continue;
                        if (_game == null) Begin(g, p, procs); else if (_game.Id == g.Id) _pids.Add(p.Pid);
                    }
                if (_game != null && _dropped == _game.Id) { _dropped = null; Finish(procs); }
                if (_seen.Count > 20000) { _seen.Clear(); }
                if (_game != null)
                {
                    _pids.RemoveWhere(x => !alive.Contains(x));
                    if (_pids.Count > 0) { _gone = DateTime.MinValue; Collect(j); } else if (_gone == DateTime.MinValue) _gone = DateTime.UtcNow; else if (DateTime.UtcNow - _gone > TimeSpan.FromSeconds(6)) Finish(procs);
                }
            }
            catch (Exception e) { Log.Error("Game watcher", e); }
            finally { System.Threading.Monitor.Exit(_gate); }
        }
        void Collect(J j) { Action<List<double>, J, string> a = (l, o, k) => { if (o != null && o.Get(k) != null) l.Add(o.Num(k)); }; a(_cpu, j.Obj("cpu"), "usage"); a(_gpu, j.Obj("gpu"), "usage"); a(_ram, j.Obj("ram"), "used"); a(_vram, j.Obj("gpu"), "vramUsed"); a(_temp, j.Obj("gpu"), "temp"); }
        void Begin(Game g, Proc p, List<Proc> procs)
        {
            _game = g; _pids.Clear(); _pids.Add(p.Pid); _gone = DateTime.MinValue; _start = DateTime.UtcNow; foreach (var l in new[] { _cpu, _gpu, _ram, _vram, _temp }) l.Clear(); _tm.GameRunning = true; J applied = null; string pid = ManualProfile ?? Profiles.For(g.Id);
            if (Config.Bool("autoProfiles", false) && ManualProfile == null) { var h = Hardware.Get(); var pw = _tm.Last == null ? null : _tm.Last.Obj("power"); applied = Session.Apply(Profiles.Get(pid), h.Obj("cpu").Str("name"), pw != null && pw.Bool("battery"), procs); }
            Log.Info("Game started: " + g.Name); var ev = Started; if (ev != null) ev(J.Of("id", g.Id, "name", g.Name, "profile", pid, "applied", applied));
        }
        void Finish(List<Proc> procs)
        {
            var g = _game; _game = null; _pids.Clear(); _tm.GameRunning = false; int restored = ManualProfile == null ? Session.Restore(procs) : 0; Frames.Clear();
            var s = J.Of("id", g.Id, "name", g.Name, "minutes", (DateTime.UtcNow - _start).TotalMinutes, "restored", restored, "cpu", Avg(_cpu), "gpu", Avg(_gpu), "gpuTempMax", _temp.Count == 0 ? (object)null : _temp.Max()); Log.Info("Game ended: " + g.Name); var ev = Ended; if (ev != null) ev(s);
        }
        static object Avg(List<double> l) { return l.Count == 0 ? null : (object)l.Average(); }

        public J Live()
        {
            var g = _game; if (g == null) return null; int[] ids; lock (_gate) ids = _pids.ToArray(); var j = J.Of("id", g.Id, "name", g.Name, "source", g.Source, "seconds", (DateTime.UtcNow - _start).TotalSeconds, "profile", ManualProfile ?? Profiles.For(g.Id), "capturing", Capturing);
            if (Capturing) { int p = Frames.Busiest(ids); if (p > 0) { j["pid"] = p; j["stats"] = FrameStats.From(Frames.Tail(p, 10000)); j["now"] = FrameStats.From(Frames.Tail(p, 1000)); j["trace"] = Frames.Tail(p, 4000); } } return j;
        }
        public void StartCapture() { Privileged.Admin.Call("frames.start", new J()); Capturing = true; }
        public void StopCapture() { if (Capturing) Privileged.Admin.Call("frames.stop", new J()); Capturing = false; Frames.Clear(); }

        volatile bool _bench;
        public J Benchmark(int seconds, string label, Action<J> progress)
        {
            if (_bench) throw new InvalidOperationException("A benchmark is already running."); seconds = Math.Max(10, Math.Min(300, seconds)); var g = _game; if (g == null) throw new InvalidOperationException("Start a game first, then run the benchmark."); _bench = true;
            try
            {
                if (!Capturing) { StartCapture(); System.Threading.Thread.Sleep(2500); }
                for (int i = 5; i > 0; i--) { progress(J.Of("phase", "countdown", "left", i)); System.Threading.Thread.Sleep(1000); }
                int[] ids; lock (_gate) ids = _pids.ToArray(); int pid = Frames.Busiest(ids); if (pid < 0) throw new InvalidOperationException("No frames seen from " + g.Name + ". Make sure it is on screen and drawing.");
                int c0 = _cpu.Count, g0 = _gpu.Count, r0 = _ram.Count, v0 = _vram.Count, t0 = _temp.Count; Frames.BeginRecord(pid);
                for (int i = 0; i < seconds; i++) { System.Threading.Thread.Sleep(1000); progress(J.Of("phase", "recording", "left", seconds - i - 1, "total", seconds)); if (_game == null) break; }
                var ft = Frames.EndRecord(); var s = FrameStats.From(ft); if (s == null || ft.Count < 30) throw new InvalidOperationException("Too few frames were recorded to give a fair result.");
                Func<List<double>, int, object> tail = (l, n) => l.Count > n ? (object)l.Skip(n).Average() : null; var applied = Backup.Journal.All().OfType<J>().Where(Backup.Journal.IsLive).Select(x => (object)x.Str("title")).ToList();
                var run = J.Of("id", DateTime.UtcNow.ToString("yyyyMMddHHmmss"), "time", DateTime.UtcNow, "game", g.Name, "gameId", g.Id, "label", label, "profile", Session.Active ? Session.State.Str("profile") : null, "stats", s, "cpu", tail(_cpu, c0), "gpu", tail(_gpu, g0), "ram", tail(_ram, r0), "vram", tail(_vram, v0), "gpuTemp", tail(_temp, t0), "changes", applied, "trace", Thin(ft, 1200));
                Paths.WriteAtomic(Path.Combine(Paths.Dir("benchmarks"), run.Str("id") + ".json"), Json.Write(run)); return run;
            }
            finally { _bench = false; }
        }
        /// <summary>Keeps the worst frame of each bucket so spikes stay visible in the graph.</summary>
        public static List<double> Thin(List<double> l, int n) { if (l.Count <= n) return l; var r = new List<double>(n); double step = (double)l.Count / n; for (int i = 0; i < n; i++) { int a = (int)(i * step), b = Math.Max(a + 1, (int)((i + 1) * step)); double m = 0; for (int k = a; k < b && k < l.Count; k++) m = Math.Max(m, l[k]); r.Add(m); } return r; }
        public static List<object> Runs() { return Directory.GetFiles(Paths.Dir("benchmarks"), "*.json").OrderByDescending(x => x).Take(60).Select(f => { try { return (object)Json.ParseObj(File.ReadAllText(f)); } catch (FormatException) { return null; } }).Where(x => x != null).ToList(); }
        public static void DeleteRun(string id) { if (!Regex.IsMatch(id ?? "", @"^\d{14}$")) throw new ArgumentException("Bad run id."); File.Delete(Path.Combine(Paths.Dir("benchmarks"), id + ".json")); }
    }

    /// <summary>Per-game graphics processor choice, the same one as Settings > Display > Graphics.</summary>
    public static class GpuPreference
    {
        const string P = @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences";
        public static string Get(string exe) { return Optimize.DirectXSetting.Parse(Win.RegStr(P, exe)).Where(x => x.Key == "GpuPreference").Select(x => x.Value).FirstOrDefault(); }
        public static void Set(string exe, string v) { if (v != null && v != "0" && v != "1" && v != "2") throw new ArgumentException("Bad GPU choice."); string m = Optimize.DirectXSetting.Merge(Win.RegStr(P, exe), "GpuPreference", v); Win.RegSet(P, exe, m.Length == 0 ? null : m); }
    }
}
