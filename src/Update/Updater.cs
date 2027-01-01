using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Orrery.App;
using Orrery.Core;

namespace Orrery.Update
{
    /// <summary>What a release says about itself. The download address is built here, never read from the file.</summary>
    public sealed class Release
    {
        public Version Number; public string Sha256; public long Size; public List<string> Notes;
        static readonly Regex Sha = new Regex("^[0-9a-f]{64}$"), Num = new Regex(@"^\d{1,4}\.\d{1,4}\.\d{1,4}$");
        public static Release Parse(string json)
        {
            J j; try { j = Json.ParseObj(json); } catch (FormatException) { throw new InvalidDataException("The release information is damaged."); }
            string v = j.Str("version") ?? "", h = (j.Str("sha256") ?? "").ToLowerInvariant(); double size = j.Num("size"); if (!Num.IsMatch(v) || !Sha.IsMatch(h) || size < 1 || size > Updater.MaxSize) throw new InvalidDataException("The release information is incomplete.");
            return new Release { Number = new Version(v), Sha256 = h, Size = (long)size, Notes = j.Strs("notes").Where(x => x.Length > 0).Select(x => x.Length > 200 ? x.Substring(0, 200) : x).Take(12).ToList() };
        }
    }

    public sealed class Updater
    {
        public const long MaxSize = 60L << 20; static readonly Regex RepoRx = new Regex(@"^[A-Za-z0-9](?:[A-Za-z0-9\-]{0,38})/[A-Za-z0-9._\-]{1,100}$");
        public readonly string Repo; readonly Version _current; public Func<string, long, byte[]> Fetch = Download; readonly object _gate = new object();
        public Release Ready { get; private set; } public string State { get; private set; } public DateTime? Checked { get; private set; } public event Action Changed;
        public Updater(string repo, string current) { Repo = RepoRx.IsMatch(repo ?? "") ? repo : null; _current = new Version(current); State = Repo == null ? "off" : "idle"; }
        public Version Current { get { return _current; } }
        void Set(string s) { State = s; var h = Changed; if (h != null) h(); }
        static string StageFile(Release r) { return Path.Combine(Paths.Dir("update"), "Orrery-" + r.Number + ".exe"); }
        public static string Hash(string file) { using (var s = SHA256.Create()) using (var f = File.OpenRead(file)) return string.Concat(s.ComputeHash(f).Select(b => b.ToString("x2"))); }

        /// <summary>Looks for a newer release, downloads it and checks it. Nothing is installed here.</summary>
        public bool Check()
        {
            if (Repo == null) throw new InvalidOperationException("This copy of Orrery has no update source.");
            lock (_gate)
            {
                try
                {
                    Set("checking"); var r = Release.Parse(Encoding.UTF8.GetString(Fetch("https://github.com/" + Repo + "/releases/latest/download/update.json", 65536))); Checked = DateTime.UtcNow;
                    // Strictly newer only, so nobody can be pushed back to an old version with a known hole.
                    if (r.Number <= _current || r.Number.ToString() == Config.Str("skipVersion", null)) { Ready = null; Set("current"); return false; }
                    if (Ready != null && Ready.Number == r.Number && Ready.Sha256 == r.Sha256) { Set("ready"); return true; }
                    string f = StageFile(r); if (!(File.Exists(f) && new FileInfo(f).Length == r.Size && Hash(f) == r.Sha256))
                    {
                        Set("downloading"); var b = Fetch("https://github.com/" + Repo + "/releases/download/v" + r.Number + "/Orrery.exe", r.Size); if (b.LongLength != r.Size) throw new InvalidDataException("The download is incomplete."); foreach (var x in Directory.GetFiles(Paths.Dir("update"), "*.exe")) try { File.Delete(x); } catch (IOException) { } File.WriteAllBytes(f, b);
                        if (Hash(f) != r.Sha256) { File.Delete(f); throw new InvalidDataException("The download does not match its fingerprint and was thrown away."); }
                    }
                    Ready = r; Set("ready"); Log.Info("Update " + r.Number + " downloaded and verified"); return true;
                }
                catch (Exception e) { Log.Warn("Update check: " + e.Message); Set("error"); if (e is WebException) { var h = ((WebException)e).Response as HttpWebResponse; if (h != null && h.StatusCode == HttpStatusCode.NotFound) { Checked = DateTime.UtcNow; Set("current"); return false; } throw new InvalidOperationException("The update server could not be reached."); } throw; }
            }
        }

        /// <summary>HTTPS only, and only GitHub's own hosts, including after redirects.</summary>
        static byte[] Download(string url, long max)
        {
            for (int hop = 0; hop < 6; hop++)
            {
                var u = new Uri(url); if (!Allowed(u)) throw new InvalidDataException("The update address is not trusted: " + u.Host);
                var q = (HttpWebRequest)WebRequest.Create(u); q.AllowAutoRedirect = false; q.Timeout = 20000; q.ReadWriteTimeout = 30000; q.UserAgent = "Orrery/" + Ver.Number; q.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using (var r = (HttpWebResponse)q.GetResponse())
                {
                    int c = (int)r.StatusCode; if (c >= 300 && c < 400) { url = new Uri(u, r.Headers["Location"]).AbsoluteUri; continue; }
                    using (var s = r.GetResponseStream()) using (var m = new MemoryStream()) { var b = new byte[81920]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > max) throw new InvalidDataException("The download is larger than announced."); } return m.ToArray(); }
                }
            }
            throw new InvalidDataException("Too many redirects.");
        }
        public static bool Allowed(Uri u) { return u.Scheme == "https" && u.IsDefaultPort && (u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal)); }

        public static bool CanReplace(string exe) { try { string t = exe + ".probe"; using (File.Create(t, 1, FileOptions.DeleteOnClose)) { } return true; } catch (UnauthorizedAccessException) { return false; } catch (IOException) { return false; } }

        public enum Outcome { Updated, RolledBack, NotInstalled }
        /// <summary>
        /// Runs in the old program after its window has closed. Puts the new file in place, starts it and waits for its "I am running" signal.
        /// If that never comes, the old file goes back and is started again, and that version is not tried again.
        /// </summary>
        public static Outcome Install(Release r, string staged, string exe, bool tray, int waitMs = 90000)
        {
            string old = exe + ".old", fresh = exe + ".new", args = tray ? " --tray" : "", id = Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(staged, fresh, true); if (Hash(fresh) != r.Sha256) { File.Delete(fresh); throw new InvalidDataException("The staged file changed after it was checked."); }
                if (File.Exists(old)) File.Delete(old); File.Move(exe, old); // Windows allows renaming a running program
                try { File.Move(fresh, exe); } catch { File.Move(old, exe); throw; }
            }
            catch (Exception e) { Log.Error("Update not installed", e); if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe); Start(exe, args); return Outcome.NotInstalled; }
            using (var ok = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\Orrery.Updated." + id))
            {
                Process p = null; try { p = Start(exe, "--updated " + id + args); } catch (Exception e) { Log.Error("New version would not start", e); }
                var sw = Stopwatch.StartNew(); while (p != null && sw.ElapsedMilliseconds < waitMs) { if (ok.WaitOne(250)) { Log.Info("Updated to " + r.Number); return Outcome.Updated; } if (p.HasExited) break; }
                Log.Warn("Version " + r.Number + " did not start properly. Going back."); try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(5000); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                for (int i = 0; ; i++) try { File.Delete(exe); break; } catch (Exception e) { if (i > 20 || !(e is IOException || e is UnauthorizedAccessException)) { File.Move(exe, exe + ".bad"); break; } Thread.Sleep(250); }
                File.Move(old, exe); Config.Change(c => c["skipVersion"] = r.Number.ToString()); Start(exe, "--rolledback" + args); return Outcome.RolledBack;
            }
        }
        static Process Start(string exe, string args) { return Process.Start(new ProcessStartInfo(exe, args.Trim()) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); }

        /// <summary>Called by the new version once it is really up.</summary>
        public static void Confirm(string id) { Guid g; if (!Guid.TryParseExact(id, "N", out g)) return; EventWaitHandle h; if (EventWaitHandle.TryOpenExisting("Local\\Orrery.Updated." + id, out h)) using (h) h.Set(); }
        public static void Remember(Release r, Version from) { Paths.WriteAtomic(Path.Combine(Paths.Dir("update"), "last.json"), Json.Write(J.Of("from", from.ToString(), "to", r.Number.ToString(), "notes", r.Notes))); }
        /// <summary>The notes for the version now running, once.</summary>
        public static J TakeNews() { string f = Path.Combine(Paths.Dir("update"), "last.json"); if (!File.Exists(f)) return null; J j; try { j = Json.ParseObj(File.ReadAllText(f)); } catch (FormatException) { j = null; } File.Delete(f); return j != null && j.Str("to") == new Version(Ver.Number).ToString() ? j : null; }
        public static void Tidy(string exe) { foreach (var f in new[] { exe + ".old", exe + ".new", exe + ".bad" }.Concat(Directory.GetFiles(Paths.Dir("update"), "*.exe"))) try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        public string Staged { get { return Ready == null ? null : StageFile(Ready); } }
    }
}
