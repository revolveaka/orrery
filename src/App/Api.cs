using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Orrery.Backup;
using Orrery.Core;
using Orrery.Gaming;
using Orrery.Monitoring;
using Orrery.Optimize;

namespace Orrery.App
{
    /// <summary>Everything the interface can ask for. One method name, one handler.</summary>
    public sealed class Api : IDisposable
    {
        public const string Version = Ver.Number;
        public readonly Update.Updater Updates = new Update.Updater(Ver.Repo, Ver.Number); public Action<Update.Release> Restart = r => { }; public event Action UiReady; public bool RolledBack; Timer _upd; DateTime _hiddenSince = DateTime.MaxValue; bool _told;
        public readonly Telemetry Tm = new Telemetry(); public readonly GameWatcher Games; public readonly Scanner Scan; public readonly Assistant.Vesper Her; public event Action<string, object> Event; public Func<string> BrowseExe = () => null; public Action<string, string> Notify = (a, b) => { };
        readonly Dictionary<string, Func<J, object>> _m = new Dictionary<string, Func<J, object>>(); CancellationTokenSource _ct; Timer _auto; int _tick; readonly Dictionary<string, DateTime> _alerted = new Dictionary<string, DateTime>(); J _bench;

        void Emit(string e, object d) { var h = Event; if (h != null) h(e, d); }
        public Api()
        {
            Games = new GameWatcher(Tm); Scan = new Scanner(Tm); Her = new Assistant.Vesper(this, Emit, () => _hw); Tm.PingTarget = Config.Str("pingTarget", "1.1.1.1"); Tm.PingEnabled = Config.Bool("pingEnabled", true); Map();
            Tm.Tick += j => { if (_tick++ % 10 == 0) { var h = Health.Evaluate(j, _hw); Emit("health", h); Alerts(h); } Emit("tick", j); if (Games.Current != null) Emit("game.live", Games.Live()); };
            Games.Started += g => { Emit("game.start", g); Her.GameStarted(g); if (Config.Bool("notifyGames", true)) Notify(g.Str("name") + " detected", g.Obj("applied") != null ? Profiles.Get(g.Str("profile")).Title + " profile applied. Your settings return when the game closes." : "Monitoring only."); };
            Games.Ended += g => { Emit("game.end", g); Her.GameEnded(g); if (Config.Bool("notifyGames", true) && g.Int("restored") > 0) Notify(g.Str("name") + " closed", "Your usual settings are back."); };
            Privileged.Admin.Event += (e, d) => { if (e == "elevated") Emit("admin", d); };
        }
        volatile J _hw;
        public void Start()
        {
            // "Start with Windows" must follow the copy you actually use, not an older one left elsewhere.
            try { string run = Win.RegStr(RunKey, "Orrery"), me = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; if (run != null && !string.Equals(Control.Startup.ExeOf(run), me, StringComparison.OrdinalIgnoreCase)) { Win.RegSet(RunKey, "Orrery", "\"" + me + "\" --tray"); Log.Info("Start with Windows now points at this copy"); } } catch (Exception e) { Log.Error("Startup entry", e); }
            try { if (Games.Session.Recover()) Emit("toast", J.Of("text", "Restored settings from a play session that ended unexpectedly.")); } catch (Exception e) { Log.Error("Session recovery", e); }
            Her.Voice.Start(); Tm.Start(); ThreadPool.QueueUserWorkItem(_ => { try { _hw = Hardware.Get(); Emit("hardware", _hw); GameLibrary.All(); Emit("games", null); } catch (Exception e) { Log.Error("Hardware inventory", e); } });
            Updates.Changed += () => Emit("update", UpdateState()); _upd = new Timer(_ => { if (!Monitor.TryEnter(_updGate)) return; try { UpdateTick(); } catch (Exception e) { Log.Warn("Update: " + e.Message); } finally { Monitor.Exit(_updGate); } }, null, 20000, 30000);
            _auto = new Timer(_ => { try { Automation(); } catch (Exception e) { Log.Error("Automation", e); } }, null, 60000, 60000);
        }
        void Alerts(J h)
        {
            if (!Config.Bool("alerts", true) || Games.Current != null) return;
            foreach (var i in h.Arr("issues").OfType<J>().Where(x => x.Str("level") == "critical")) { DateTime t; string k = i.Str("node"); if (_alerted.TryGetValue(k, out t) && t > DateTime.UtcNow.AddHours(-12)) continue; _alerted[k] = DateTime.UtcNow; Notify("Needs attention", i.Str("text") + "."); Her.Alert("Needs attention: " + i.Str("text") + "."); }
        }
        void Automation()
        {
            if (Games.Current != null) return; DateTime last; Func<string, int, bool> due = (k, days) => !DateTime.TryParse(Config.Str(k, null), null, System.Globalization.DateTimeStyles.RoundtripKind, out last) || last < DateTime.UtcNow.AddDays(-days);
            if (Config.Bool("autoClean", false) && due("lastClean", 7)) { Config.Change(c => c["lastClean"] = DateTime.UtcNow.ToString("o")); var r = Debloat.Cleanup.Run(); Log.Info("Scheduled cleanup freed " + r.Num("bytes")); Her.After("cleanup.run", new J(), r, null); }
            int every = Config.Int("autoScanDays", 0); if (every > 0 && due("lastAutoScan", every)) { Config.Change(c => c["lastAutoScan"] = DateTime.UtcNow.ToString("o")); var r = Scan.Scan(x => { }, CancellationToken.None); Emit("scan.auto", r); int n = r.Arr("recs").OfType<J>().Count(x => x.Bool("pick")); if (n > 0) Notify("Scheduled scan finished", n + " suggestion(s) to review. Nothing was changed."); }
        }
        public object Call(string m, J a) { Func<J, object> f; if (!_m.TryGetValue(m, out f)) throw new ArgumentException("Unknown request " + m); a = a ?? new J(); try { var r = f(a); if (Writes.Contains(m)) Emit("changes", Journal.LiveCount()); Her.After(m, a, r, null); return r; } catch (Exception e) { Her.After(m, a, null, e); throw; } }
        static readonly HashSet<string> Writes = new HashSet<string> { "power.set", "settings.set", "startup.set", "services.set", "apps.feature", "apps.remove", "net.setdns", "net.nicpower", "scan.apply", "journal.undo", "journal.undoall" };

        static readonly Dictionary<string, Type> Keys = new Dictionary<string, Type> { { "gameDetection", typeof(bool) }, { "autoProfiles", typeof(bool) }, { "notifyGames", typeof(bool) }, { "alerts", typeof(bool) }, { "autoClean", typeof(bool) }, { "autoScanDays", typeof(long) }, { "closeToTray", typeof(bool) }, { "defaultProfile", typeof(string) }, { "pingTarget", typeof(string) }, { "pingEnabled", typeof(bool) }, { "motion", typeof(string) }, { "restorePoint", typeof(bool) }, { "welcomed", typeof(bool) }, { "voiceOn", typeof(bool) }, { "voiceId", typeof(string) }, { "voiceRate", typeof(long) }, { "voicePitch", typeof(long) }, { "voiceVolume", typeof(long) }, { "voiceGames", typeof(bool) }, { "sass", typeof(string) }, { "herName", typeof(string) }, { "aiMode", typeof(string) }, { "aiModel", typeof(string) }, { "captions", typeof(bool) }, { "autoUpdate", typeof(bool) } };
        const string RunKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
        void Map()
        {
            _m["update"] = a => UpdateState(); _m["update.check"] = a => { Updates.Check(); return UpdateState(); }; _m["update.install"] = a => { InstallUpdate(true); return true; };
            _m["ui.ready"] = a => { Log.Info("Interface ready"); var h = UiReady; if (h != null) h(); return true; };
            _m["boot"] = a => J.Of("version", Version, "admin", Privileged.Admin.Ready, "hardware", _hw, "tick", Tm.Last, "config", Settings(), "scan", Scan.LastScan, "game", Games.Live(), "changes", Journal.LiveCount(), "update", UpdateState());
            _m["admin.connect"] = a => { Privileged.Admin.Connect(); return true; };
            _m["power"] = a => { var p = Tm.Last == null ? null : Tm.Last.Obj("power"); return Power.Info(Hardware.Get().Obj("cpu").Str("name"), p != null && p.Bool("battery")); }; _m["power.set"] = a => Changes.Plan(a.Str("id"));
            _m["processes"] = a => ProcessRules.Groups(Tm.Processes.Last, 60); _m["process.close"] = a => ProcessRules.End(a.Str("name")); _m["process.kill"] = a => ProcessRules.Kill(a.Str("name"));
            _m["process.ease"] = a => { string n = a.Str("name"); if (ProcessRules.IsProtectedName(n)) throw new InvalidOperationException(n + " is protected."); int c = 0; foreach (var p in Tm.Processes.Last.Where(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) if (ProcessRules.Efficiency(p, a.Bool("on")) != 0) c++; if (c == 0) throw new InvalidOperationException("Windows did not allow changing " + n + "."); return c; };
            _m["settings.list"] = a => J.Of("settings", Catalog.All.Select(s => (object)Catalog.Describe(s)).ToList(), "refused", Catalog.Refused); _m["settings.set"] = a => Changes.Setting(a.Str("id"), a.Bool("on"));
            _m["startup"] = a => Control.Startup.Describe(Tm.Processes.Last); _m["startup.set"] = a => Changes.Startup(a.Str("id"), a.Bool("on")); _m["services"] = a => Control.Services.All(Tm.Processes.Last); _m["services.set"] = a => Changes.Service(a.Str("name"), a.Int("start"), a.Bool("stop"));
            _m["apps.store"] = a => Debloat.Apps.Store(true); _m["apps.programs"] = a => Debloat.Apps.Programs(); _m["apps.features"] = a => Debloat.Features.All(); _m["apps.uninstall"] = a => Debloat.Apps.Uninstall(a.Str("id")); _m["apps.feature"] = a => Changes.Feature(a.Str("name"), a.Bool("on")); _m["apps.storepage"] = a => { Debloat.Apps.OpenStorePage(a.Str("family")); return true; };
            _m["apps.remove"] = a => { var l = a.Strs("ids").ToList(); var r = new List<object>(); for (int i = 0; i < l.Count; i++) { Emit("apps.progress", J.Of("i", i, "n", l.Count, "id", l[i])); try { var x = Debloat.Apps.RemoveStore(l[i]); x["id"] = l[i]; r.Add(x); } catch (Exception e) { Log.Error("Remove app", e); r.Add(J.Of("id", l[i], "ok", false, "error", e.Message)); } } return r; };
            _m["cleanup.preview"] = a => Debloat.Cleanup.Preview(); _m["cleanup.run"] = a => Debloat.Cleanup.Run();
            _m["net.adapter"] = a => Network.Probe.Adapter(); _m["net.diagnose"] = a => Network.Probe.Diagnose(Target(a), s => Emit("net.step", s)); _m["net.ping"] = a => Network.Probe.Ping(Target(a), a.Int("count", 40), (i, ms) => Emit("net.probe", J.Of("i", i, "ms", ms < 0 ? null : (object)ms)));
            _m["net.dns"] = a => J.Of("profiles", Network.Dns.Profiles, "current", Network.Dns.Current()); _m["net.dnsbench"] = a => Network.Dns.Benchmark(); _m["net.setdns"] = a => { string id = a.Str("id"); var p = id == "custom" ? J.Of("title", "Custom", "v4", a.Arr("v4"), "v6", new List<object>()) : Network.Dns.Profiles.FirstOrDefault(x => x.Str("id") == id); if (p == null || (id == "custom" && p.Arr("v4").Count == 0)) throw new ArgumentException("Enter at least one DNS address."); return Changes.Dns(p.Strs("v4").ToList(), p.Strs("v6").ToList(), p.Str("title")); }; _m["net.nicpower"] = a => Changes.NicPower(a.Bool("allow"));
            _m["games"] = a => { if (a.Bool("rescan")) { GameLibrary.All(true); Games.LookAgain(); } return GamesPage(); };
            _m["games.profile"] = a => { string p = a.Str("profile"), g = a.Str("id"); if (p != null && Profiles.BuiltIn.All(x => x.Id != p)) throw new ArgumentException("Unknown profile."); Config.Change(c => { var m = c.Obj("gameProfiles") ?? new J(); if (p == null) m.Remove(g); else m[g] = p; c["gameProfiles"] = m; }); return true; };
            _m["games.custom"] = a => { Config.Change(c => c["customProfile"] = J.Of("plan", a.Str("plan", "keep"), "on", a.Strs("on").Where(Profiles.Allowed.Contains).ToList(), "ease", a.Bool("ease"))); return Profiles.Describe(Profiles.Get("custom")); };
            _m["games.ease"] = a => { string n = a.Str("name"); if (ProcessRules.IsProtectedName(n)) throw new InvalidOperationException(n + " is protected."); Config.Change(c => { var l = c.Strs("easeApps").Where(x => !x.Equals(n, StringComparison.OrdinalIgnoreCase)).Cast<object>().ToList(); if (a.Bool("on")) l.Add(n); c["easeApps"] = l; }); return true; };
            _m["games.add"] = a => { string p = BrowseExe(); if (p == null) return false; GameLibrary.Add(p); Games.LookAgain(); return true; }; _m["games.remove"] = a => { GameLibrary.Remove(a.Str("id")); return true; }; _m["games.hide"] = a => { string id = a.Str("id"); GameLibrary.Hide(id); Games.Drop(id); return true; }; _m["games.unhide"] = a => { GameLibrary.ShowHidden(); Games.LookAgain(); return true; }; _m["games.gpu"] = a => { var g = GameLibrary.All().FirstOrDefault(x => x.Id == a.Str("id")); if (g == null || g.Exe == null || g.Dir == null) throw new ArgumentException("That game has no fixed program file."); GpuPreference.Set(Path.Combine(g.Dir, g.Exe), a.Str("value") == "0" ? null : a.Str("value")); return true; };
            _m["mode.on"] = a => { string id = a.Str("profile"); if (Profiles.BuiltIn.All(x => x.Id != id)) throw new ArgumentException("Unknown profile."); var p = Tm.Last == null ? null : Tm.Last.Obj("power"); var r = Games.Session.Apply(Profiles.Get(id), Hardware.Get().Obj("cpu").Str("name"), p != null && p.Bool("battery"), Tm.Processes.Last); Games.ManualProfile = id; return r; };
            _m["mode.off"] = a => { Games.ManualProfile = null; return Games.Session.Restore(Tm.Processes.Last); }; _m["mode"] = a => J.Of("active", Games.Session.Active, "profile", Games.Session.Active ? Games.Session.State.Str("profile") : null, "manual", Games.ManualProfile != null);
            _m["fps.start"] = a => { Games.StartCapture(); return true; }; _m["fps.stop"] = a => { Games.StopCapture(); return true; }; _m["bench.runs"] = a => GameWatcher.Runs(); _m["bench.delete"] = a => { GameWatcher.DeleteRun(a.Str("id")); return true; }; _m["bench.state"] = a => _bench;
            _m["bench.start"] = a => { try { return Games.Benchmark(a.Int("seconds", 60), Win.Nz(a.Str("label")) ?? "Run", p => { _bench = p; Emit("bench", p); }); } finally { _bench = null; } };
            _m["scan"] = a => { _ct = new CancellationTokenSource(); return Scan.Scan(p => Emit("scan", p), _ct.Token); }; _m["scan.cancel"] = a => { if (_ct != null) _ct.Cancel(); return true; }; _m["scan.apply"] = a => { var r = Scan.Apply(a.Strs("ids").ToList(), a.Str("mode", "safe"), a.Bool("restorePoint"), p => Emit("apply", p)); return r; }; _m["scan.report"] = a => { if (Scan.LastReport == null) throw new InvalidOperationException("No report yet."); Win.ShellOpen(Scan.LastReport.Str("file")); return true; };
            _m["restorepoint"] = a => Privileged.Admin.Call("restorepoint", new J(), 240000); _m["journal"] = a => Journal.All(); _m["journal.undo"] = a => { var r = Changes.Undo(a.Str("id")); return r; }; _m["journal.undoall"] = a => { var r = Changes.UndoAll(); return r; };
            _m["chat"] = a => Her.Chat(a.Str("text")); _m["chat.log"] = a => Her.History(); _m["chat.clear"] = a => { Her.Clear(); return true; }; _m["chat.hello"] = a => Her.Hello();
            _m["voice.get"] = a => { bool irish = a.Str("add") == "jenny"; _vct = new CancellationTokenSource(); Action<double, string> pr = (p, x) => Emit("voice.progress", J.Of("pct", p, "step", x)); Assistant.VoicePack.Main.Install(Updates.Repo, pr, _vct.Token); if (irish) Assistant.VoicePack.Jenny.Install(Updates.Repo, pr, _vct.Token); string id = irish ? "natural:" + Assistant.VoicePack.Irish : ""; Config.Change(c => { c["voiceId"] = id; c["voiceOn"] = true; }); Emit("cfg", J.Of("voiceId", id, "voiceOn", true)); Her.NewVoice(); return true; }; _m["voice.cancel"] = a => { if (_vct != null) _vct.Cancel(); return true; }; _m["voice.remove"] = a => { Her.Voice.Hush(); Her.Voice.Natural.Close(); Thread.Sleep(400); Assistant.VoicePack.Remove(); Config.Change(c => c["voiceId"] = ""); Emit("cfg", J.Of("voiceId", "")); return true; };
            _m["voice.list"] = a => J.Of("natural", J.Of("installed", Assistant.VoicePack.Installed, "size", Assistant.VoicePack.Main.Size, "source", Updates.Repo != null, "people", Assistant.VoicePack.People.Select(p => (object)J.Of("id", "natural:" + p.Id, "name", p.Name, "what", p.What, "group", p.Group, "get", Assistant.VoicePack.CanSpeak(p) ? null : (object)Assistant.VoicePack.Jenny.Size)).ToList(), "current", Assistant.Voice.Person() == null ? null : "natural:" + Assistant.Voice.Person().Id), "voices", Her.Voice.Voices(), "available", Her.Voice.Available); _m["voice.stop"] = a => { Her.Voice.Hush(); return true; }; _m["voice.test"] = a => { Her.Voice.Say(Assistant.Lines.Pick("sassy", "test"), true, true); return true; };
            _m["ai.key"] = a => { Assistant.Brain.SetKey(a.Str("key")); return Assistant.Brain.HasKey; }; _m["ai.state"] = a => J.Of("mode", Assistant.Brain.Mode, "hasKey", Assistant.Brain.HasKey, "ready", Assistant.Brain.Ready); _m["ai.models"] = a => Assistant.Brain.OllamaModels();
            _m["config"] = a => Settings();
            _m["config.set"] = a =>
            {
                string k = a.Str("key"); object v = a.Get("value"); if (k == "startWithWindows") { Win.RegSet(RunKey, "Orrery", (bool)v ? "\"" + System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName + "\" --tray" : null); return true; }
                Type t; if (!Keys.TryGetValue(k ?? "", out t) || v == null || v.GetType() != t) throw new ArgumentException("Unknown preference."); if (k == "pingTarget" && !Network.Probe.ValidHost((string)v)) throw new ArgumentException("Enter a host name or IP address."); Config.Change(c => c[k] = v); if (k == "pingTarget") Tm.PingTarget = (string)v; if (k == "pingEnabled") Tm.PingEnabled = (bool)v; if (k == "voiceOn" && !(bool)v) Her.Voice.Hush(); return true;
            };
            _m["log"] = a => Log.Recent(); _m["open"] = a => { string w = a.Str("what"); var ok = new Dictionary<string, string> { { "display", "ms-settings:display-advanced" }, { "graphics", "ms-settings:display-advancedgraphics" }, { "apps", "ms-settings:appsfeatures" }, { "power", "ms-settings:powersleep" }, { "security", "windowsdefender:" }, { "update", "ms-settings:windowsupdate" }, { "restore", Win.Tool("rstrui.exe") }, { "protection", Win.Tool("SystemPropertiesProtection.exe") }, { "data", Paths.Data } }; if (!ok.ContainsKey(w ?? "")) throw new ArgumentException("Unknown page."); Win.ShellOpen(ok[w]); return true; };
        }
        // ================= updates
        object UpdateState() { var r = Updates.Ready; return J.Of("state", Updates.State, "version", Ver.Number, "next", r == null ? null : r.Number.ToString(), "notes", r == null ? null : r.Notes, "checked", Updates.Checked, "blocked", Busy()); }
        /// <summary>Why an update must wait, or null.</summary>
        string Busy() { return Games.Current != null ? "a game is running" : Games.Session.Active ? "gaming mode is on" : Scan.Busy ? "a scan or optimization is running" : _bench != null ? "a benchmark is running" : null; }
        void InstallUpdate(bool asked)
        {
            var r = Updates.Ready; if (r == null) throw new InvalidOperationException("There is no update waiting."); string b = Busy(); if (b != null) throw new InvalidOperationException("The update waits because " + b + ".");
            string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; if (!Update.Updater.CanReplace(exe)) throw new InvalidOperationException("Orrery cannot write to its own folder. Move Orrery.exe to a folder of yours, such as Documents, and try again.");
            Log.Info("Installing update " + r.Number + (asked ? " on request" : " while hidden")); Update.Updater.Remember(r, Updates.Current); Restart(r);
        }
        void UpdateTick()
        {
            if (Updates.Repo == null || !Config.Bool("welcomed", false) || !Config.Bool("autoUpdate", true)) return; _hiddenSince = Tm.Visible ? DateTime.MaxValue : _hiddenSince == DateTime.MaxValue ? DateTime.UtcNow : _hiddenSince; if (Busy() != null) return;
            if (Updates.Ready == null && (Updates.Checked == null || Updates.Checked < DateTime.UtcNow.AddHours(-4))) { if (_nextTry > DateTime.UtcNow) return; _nextTry = DateTime.UtcNow.AddMinutes(30); Updates.Check(); }
            if (Updates.Ready == null) return;
            if (!Tm.Visible && _hiddenSince < DateTime.UtcNow.AddMinutes(-2)) InstallUpdate(false); else if (Tm.Visible && !_told) { _told = true; Her.UpdateReady(Updates.Ready.Number.ToString(), Updates.Ready.Notes); }
        }
        CancellationTokenSource _vct; DateTime _nextTry; readonly object _updGate = new object();
        static object GamesPage()
        {
            return J.Of("games", GameLibrary.All().Select(g => (object)J.Of("id", g.Id, "name", g.Name, "source", g.Source, "dir", g.Dir, "profile", Config.With(c => c.Obj("gameProfiles") == null ? null : c.Obj("gameProfiles").Str(g.Id)), "manual", g.Id.StartsWith("manual:"), "exe", g.Exe != null && g.Dir != null ? Path.Combine(g.Dir, g.Exe) : null, "gpu", g.Id.StartsWith("manual:") ? GpuPreference.Get(Path.Combine(g.Dir, g.Exe)) : null)).ToList(), "profiles", Profiles.BuiltIn.Select(p => Profiles.Describe(Profiles.Get(p.Id))).ToList(), "switches", Profiles.Allowed.Select(Catalog.Find).Select(s => (object)J.Of("id", s.Id, "title", s.Title, "blocked", s.Blocked())).ToList(), "default", Config.Str("defaultProfile", "balanced"), "ease", Config.With(c => c.Strs("easeApps").ToList()), "hidden", Config.With(c => c.Strs("notGames").Count()), "gpuCount", Gpu.Adapters().Count);
        }
        static string Target(J a) { string t = a.Str("host"); return string.IsNullOrWhiteSpace(t) ? Config.Str("pingTarget", "1.1.1.1") : t.Trim(); }
        static J Settings() { var d = J.Of("gameDetection", true, "autoProfiles", false, "notifyGames", true, "alerts", true, "autoClean", false, "autoScanDays", 0, "closeToTray", true, "defaultProfile", "balanced", "pingTarget", "1.1.1.1", "pingEnabled", true, "motion", "full", "restorePoint", true, "welcomed", false, "voiceOn", true, "voiceId", "", "voiceRate", 0, "voicePitch", -3, "voiceVolume", 80, "voiceGames", true, "sass", "sassy", "herName", "Vesper", "aiMode", "off", "aiModel", "", "captions", true, "autoUpdate", true); foreach (var k in Config.Snapshot()) if (Keys.ContainsKey(k.Key)) d[k.Key] = k.Value; d["startWithWindows"] = Win.RegStr(RunKey, "Orrery") != null; return d; }
        public void Dispose() { if (_auto != null) _auto.Dispose(); if (_upd != null) _upd.Dispose(); Her.Dispose(); try { Games.Session.Restore(Tm.Processes.Last); } catch (Exception e) { Log.Error("Restore on exit", e); } Tm.Dispose(); Privileged.Admin.Close(); }
    }
}
