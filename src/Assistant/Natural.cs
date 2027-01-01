using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Orrery.Core;

namespace Orrery.Assistant
{
    /// <summary>The optional natural voice: an open speech model that runs on this PC. Fetched once, from Orrery's own releases page.</summary>
    public static class VoicePack
    {
        public const string Tag = "voice-1", Sha256 = "58e1d63c6909b95ee7204df148d425916ae4eaf5da5321efb4e6344ed299e08e"; public const long Size = 338916119;
        // The two program files are checked again every time before they are loaded.
        static readonly Dictionary<string, string> Code = new Dictionary<string, string> { { "onnxruntime.dll", "7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25" }, { "sherpa-onnx-c-api.dll", "2729a0da3fbd20fb4e14e157f7cc0e00af848b55f04121319d445c138aeba214" } };
        public static readonly string[][] People = { // id in the model, name, description
            new[]{"26","George","British butler, calm"}, new[]{"24","Daniel","British, deep and crisp"}, new[]{"25","Fable","British, storyteller"}, new[]{"27","Lewis","British, gravelly"}, new[]{"21","Emma","British, warm"}, new[]{"22","Isabella","British, composed"}, new[]{"20","Alice","British, bright"}, new[]{"23","Lily","British, soft"} };
        public static string Dir { get { return Path.Combine(Paths.Data, "voice", Tag); } }
        static string Mark { get { return Path.Combine(Dir, "ready"); } }
        public static bool Installed { get { try { return File.Exists(Mark) && File.ReadAllText(Mark) == Sha256; } catch (IOException) { return false; } } }
        public static void CheckCode(string dir) { foreach (var c in Code) if (Update.Updater.Hash(Path.Combine(dir, c.Key)) != c.Value) throw new InvalidDataException(c.Key + " is not the file that was released."); }

        static int _busy;
        public static void Install(string repo, Action<double, string> progress, CancellationToken ct)
        {
            if (Installed) return; if (repo == null) throw new InvalidOperationException("This copy of Orrery has no download source."); if (Interlocked.Exchange(ref _busy, 1) == 1) throw new InvalidOperationException("The voice is already being downloaded.");
            string root = Path.Combine(Paths.Data, "voice"), zip = Path.Combine(root, "pack.zip"), tmp = Path.Combine(root, "unpacking");
            try
            {
                Directory.CreateDirectory(root); if (new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace < 1200L << 20) throw new InvalidOperationException("The natural voice needs 1.2 GB of free space while it installs.");
                if (!(File.Exists(zip) && new FileInfo(zip).Length == Size && Update.Updater.Hash(zip) == Sha256)) Download("https://github.com/" + repo + "/releases/download/" + Tag + "/Orrery-voice.zip", zip, progress, ct);
                progress(100, "Unpacking"); Unpack(zip, tmp); CheckCode(tmp); if (Directory.Exists(Dir)) Directory.Delete(Dir, true); Directory.Move(tmp, Dir); File.WriteAllText(Mark, Sha256); File.Delete(zip); Log.Info("Natural voice installed");
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }
        public static void Remove() { string root = Path.Combine(Paths.Data, "voice"); if (!Directory.Exists(root)) return; if (File.Exists(Mark)) File.Delete(Mark); for (int i = 0; ; i++) try { Directory.Delete(root, true); return; } catch (Exception e) { if (i >= 12 || !(e is IOException || e is UnauthorizedAccessException)) throw new InvalidOperationException("Some voice files are still in use. Try again in a moment."); Thread.Sleep(250); } }
        static void Download(string url, string file, Action<double, string> progress, CancellationToken ct)
        {
            try
            {
                for (int hop = 0; hop < 6; hop++)
                {
                    var u = new Uri(url); if (!Update.Updater.Allowed(u)) throw new InvalidDataException("The download address is not trusted: " + u.Host); var q = (HttpWebRequest)WebRequest.Create(u); q.AllowAutoRedirect = false; q.Timeout = 20000; q.ReadWriteTimeout = 30000; q.UserAgent = "Orrery/" + App.Ver.Number;
                    using (var r = (HttpWebResponse)q.GetResponse())
                    {
                        int c = (int)r.StatusCode; if (c >= 300 && c < 400) { url = new Uri(u, r.Headers["Location"]).AbsoluteUri; continue; }
                        using (var sha = SHA256.Create()) using (var s = r.GetResponseStream()) using (var f = File.Create(file))
                        {
                            var b = new byte[1 << 17]; long got = 0; int n; double last = -1; while ((n = s.Read(b, 0, b.Length)) > 0) { ct.ThrowIfCancellationRequested(); f.Write(b, 0, n); sha.TransformBlock(b, 0, n, null, 0); got += n; if (got > Size) break; double p = Math.Floor(1000.0 * got / Size) / 10; if (p >= last + .5) { last = p; progress(p, "Downloading"); } }
                            sha.TransformFinalBlock(b, 0, 0); if (got != Size || string.Concat(sha.Hash.Select(x => x.ToString("x2"))) != Sha256) throw new InvalidDataException("The voice download is damaged. Try again.");
                        }
                        return;
                    }
                }
                throw new InvalidDataException("Too many redirects.");
            }
            catch (WebException e) { Log.Warn("Voice download: " + e.Message); throw new InvalidOperationException("The voice could not be downloaded. Check your connection and try again."); }
            catch { try { File.Delete(file); } catch (IOException) { } throw; }
        }
        public static void Unpack(string zip, string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); string root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            using (var s = File.OpenRead(zip)) using (var z = new ZipArchive(s, ZipArchiveMode.Read))
                foreach (var e in z.Entries) { string f = Path.GetFullPath(Path.Combine(dir, e.FullName)); if (!f.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The voice pack contains a bad path."); if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(f); continue; } Directory.CreateDirectory(Path.GetDirectoryName(f)); using (var i = e.Open()) using (var o = File.Create(f)) i.CopyTo(o); }
        }
    }

    /// <summary>Runs in a separate Orrery process: loads the model, speaks what it is told and reports back. A crash here cannot touch the app.</summary>
    public static class NaturalHost
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryExW(string f, IntPtr h, uint flags);
        [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxCreateOfflineTts(IntPtr cfg);
        [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)] static extern int SherpaOnnxOfflineTtsSampleRate(IntPtr t);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Chunk(IntPtr samples, int n);
        [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxOfflineTtsGenerateWithCallback(IntPtr t, IntPtr text, int sid, float speed, Chunk cb);
        [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDestroyOfflineTtsGeneratedAudio(IntPtr a);

        static IntPtr Utf8(string s) { var b = Encoding.UTF8.GetBytes(s + "\0"); IntPtr p = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, p, b.Length); return p; }
        static IntPtr Load(string dir)
        {
            VoicePack.CheckCode(dir); foreach (var f in new[] { "onnxruntime.dll", "sherpa-onnx-c-api.dll" }) if (LoadLibraryExW(Path.Combine(dir, f), IntPtr.Zero, 8) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            IntPtr c = Marshal.AllocHGlobal(448); for (int i = 0; i < 448; i += 4) Marshal.WriteInt32(c, i, 0); Action<int, string> s = (o, v) => Marshal.WriteIntPtr(c, o, Utf8(v)); // SherpaOnnxOfflineTtsConfig, v1.13.8 on x64
            s(128, Path.Combine(dir, "model.onnx")); s(136, Path.Combine(dir, "voices.bin")); s(144, Path.Combine(dir, "tokens.txt")); s(152, Path.Combine(dir, "espeak-ng-data")); Marshal.Copy(new[] { 1f }, 0, IntPtr.Add(c, 160), 1); s(176, Path.Combine(dir, "lexicon-gb-en.txt"));
            Marshal.WriteInt32(c, 56, Math.Max(2, Math.Min(6, Environment.ProcessorCount / 2))); s(64, "cpu"); Marshal.WriteInt32(c, 424, 1); Marshal.Copy(new[] { .2f }, 0, IntPtr.Add(c, 440), 1); IntPtr t = SherpaOnnxCreateOfflineTts(c); if (t == IntPtr.Zero) throw new InvalidOperationException("The voice model did not load."); return t;
        }

        static int _cancel; static readonly object Out = new object(); static StreamWriter _w;
        static void Send(J j) { lock (Out) { _w.WriteLine(Json.Write(j)); _w.Flush(); } }
        public static int Run(int parent, string dir)
        {
            Log.Prefix = "voice"; _w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)); var r = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8); var jobs = new System.Collections.Concurrent.BlockingCollection<J>();
            new Thread(() => { try { Process.GetProcessById(parent).WaitForExit(); } catch (ArgumentException) { } Environment.Exit(0); }) { IsBackground = true }.Start();
            new Thread(() => { string l; while ((l = r.ReadLine()) != null) { var j = Json.ParseObj(l); if (j.Str("cmd") == "stop") Interlocked.Exchange(ref _cancel, j.Int("id")); else jobs.Add(j); } Environment.Exit(0); }) { IsBackground = true }.Start();
            IntPtr t; int rate; try { var sw = Stopwatch.StartNew(); t = Load(dir); rate = SherpaOnnxOfflineTtsSampleRate(t); Send(J.Of("ev", "ready", "ms", sw.ElapsedMilliseconds)); } catch (Exception e) { Log.Error("Natural voice", e); Send(J.Of("ev", "dead", "error", e.Message)); return 1; }
            foreach (var j in jobs.GetConsumingEnumerable())
            {
                int id = j.Int("id"); string err = null; var wall = Stopwatch.StartNew(); long first = -1, total = 0; string wav = j.Str("wav"); var keep = wav == null ? null : new List<short>();
                try
                {
                    // Depth: played slightly slower for a deeper tone, with the speech sped up to match.
                    double tone = 1 + Math.Max(-10, Math.Min(10, j.Int("pitch"))) * .01; float speed = (float)(Math.Max(.6, Math.Min(1.6, j.Num("speed", 1))) / tone); double gain = Math.Max(0, Math.Min(1, j.Num("volume", 80) / 100)); Player pl = wav == null ? new Player((int)(rate * tone)) : null; IntPtr text = Utf8(j.Str("text"));
                    Chunk cb = (p, n) => { if (_cancel >= id) return 0; if (first < 0) { first = wall.ElapsedMilliseconds; Send(J.Of("ev", "start", "id", id)); } var f = new float[n]; Marshal.Copy(p, f, 0, n); var s = new short[n]; for (int i = 0; i < n; i++) s[i] = (short)(Math.Max(-1, Math.Min(1, f[i] * 1.5 * gain)) * 32000); total += n; if (pl != null) pl.Add(s); else keep.AddRange(s); return 1; };
                    try { IntPtr a = SherpaOnnxOfflineTtsGenerateWithCallback(t, text, j.Int("sid", 26), speed, cb); GC.KeepAlive(cb); if (a != IntPtr.Zero) SherpaOnnxDestroyOfflineTtsGeneratedAudio(a); if (pl != null) pl.Finish(() => _cancel >= id); } finally { Marshal.FreeHGlobal(text); if (pl != null) pl.Dispose(); }
                    if (wav != null) Wav(wav, keep, (int)(rate * tone));
                }
                catch (Exception e) { err = e.Message; Log.Error("Speaking", e); }
                Send(J.Of("ev", "end", "id", id, "error", err, "firstMs", first, "audioMs", total * 1000 / rate));
            }
            return 0;
        }
        static void Wav(string f, List<short> s, int rate) { using (var w = new BinaryWriter(File.Create(f))) { w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + s.Count * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(s.Count * 2); foreach (var x in s) w.Write(x); } }

        /// <summary>Plays pieces back to back on the default speakers while the next sentence is still being made.</summary>
        sealed class Player : IDisposable
        {
            [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Fmt { public short Tag, Ch; public int Rate, Bytes; public short Align, Bits, Extra; }
            [DllImport("winmm")] static extern int waveOutOpen(out IntPtr h, int dev, ref Fmt f, IntPtr cb, IntPtr inst, int flags);
            [DllImport("winmm")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int n);
            [DllImport("winmm")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int n);
            [DllImport("winmm")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int n);
            [DllImport("winmm")] static extern int waveOutReset(IntPtr h);
            [DllImport("winmm")] static extern int waveOutClose(IntPtr h);
            const int Hdr = 48; readonly IntPtr _h; readonly List<IntPtr> _b = new List<IntPtr>();
            public Player(int rate) { var f = new Fmt { Tag = 1, Ch = 1, Rate = rate, Bytes = rate * 2, Align = 2, Bits = 16 }; int r = waveOutOpen(out _h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0); if (r != 0) throw new InvalidOperationException(r == 2 || r == 6 ? "No speakers or headset found." : "The speakers could not be opened (" + r + ")."); }
            public void Add(short[] s) { IntPtr m = Marshal.AllocHGlobal(Hdr + s.Length * 2); for (int i = 0; i < Hdr; i += 4) Marshal.WriteInt32(m, i, 0); Marshal.Copy(s, 0, IntPtr.Add(m, Hdr), s.Length); Marshal.WriteIntPtr(m, 0, IntPtr.Add(m, Hdr)); Marshal.WriteInt32(m, 8, s.Length * 2); _b.Add(m); waveOutPrepareHeader(_h, m, Hdr); waveOutWrite(_h, m, Hdr); }
            public void Finish(Func<bool> stop) { while (_b.Count > 0 && (Marshal.ReadInt32(_b[_b.Count - 1], 24) & 1) == 0) { if (stop()) return; Thread.Sleep(30); } }
            public void Dispose() { waveOutReset(_h); foreach (var m in _b) { waveOutUnprepareHeader(_h, m, Hdr); Marshal.FreeHGlobal(m); } waveOutClose(_h); }
        }
    }

    /// <summary>The app's side: starts the voice process when needed and lets it go again after a quiet spell.</summary>
    public sealed class NaturalVoice : IDisposable
    {
        Process _p; StreamWriter _w; int _id; readonly object _gate = new object(); readonly Dictionary<int, J> _done = new Dictionary<int, J>(); string _dead; volatile int _started; readonly Timer _idle; public int IdleMs = 120000; public volatile bool Ready;
        public Func<int, ProcessStartInfo> Command = pid => new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--voice " + pid);
        public NaturalVoice() { _idle = new Timer(_ => Close()); }
        public void Warm()
        {
            lock (_gate)
            {
                if (_p != null && !_p.HasExited) return; _dead = null; Ready = false; var s = Command(Process.GetCurrentProcess().Id); s.UseShellExecute = false; s.CreateNoWindow = true; s.RedirectStandardInput = true; s.RedirectStandardOutput = true; s.StandardOutputEncoding = Encoding.UTF8; var p = Process.Start(s); try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { }
                _w = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)); _p = p; new Thread(() => { string l; try { while ((l = p.StandardOutput.ReadLine()) != null) { var j = Json.ParseObj(l); lock (_done) { string ev = j.Str("ev"); if (ev == "ready") { Ready = true; Log.Info("Natural voice loaded in " + j.Int("ms") + " ms"); } else if (ev == "dead") _dead = j.Str("error") ?? "failed"; else if (ev == "start") _started = j.Int("id"); else if (ev == "end") _done[j.Int("id")] = j; Monitor.PulseAll(_done); } } } catch (Exception e) { Log.Warn("Voice process: " + e.Message); } lock (_done) { if (_p == p) _dead = _dead ?? "The voice process stopped."; Monitor.PulseAll(_done); } }) { IsBackground = true, Name = "voice-pipe" }.Start();
            }
        }
        /// <returns>what the voice process reported, or null when it was stopped early</returns>
        public J Say(string text, int sid, double speed, int pitch, int volume, Func<bool> stop, Action started, string wav = null)
        {
            _idle.Change(Timeout.Infinite, Timeout.Infinite); Warm(); int id = ++_id; lock (_gate) { _w.WriteLine(Json.Write(J.Of("cmd", "say", "id", id, "text", text, "sid", sid, "speed", speed, "pitch", pitch, "volume", volume, "wav", wav))); _w.Flush(); } bool told = false; var sw = Stopwatch.StartNew();
            try
            {
                while (true)
                {
                    J d; lock (_done) { if (_done.TryGetValue(id, out d)) { _done.Remove(id); if (d.Str("error") != null) throw new InvalidOperationException(d.Str("error")); return d; } if (_dead != null) throw new InvalidOperationException(_dead); Monitor.Wait(_done, 50); }
                    if (!told && _started >= id) { told = true; if (started != null) started(); } if (stop()) { lock (_gate) { _w.WriteLine(Json.Write(J.Of("cmd", "stop", "id", id))); _w.Flush(); } return null; } if (!told && sw.ElapsedMilliseconds > 40000) { Close(); throw new TimeoutException("The natural voice took too long."); }
                }
            }
            finally { _idle.Change(IdleMs, Timeout.Infinite); }
        }
        public void Close() { lock (_gate) { var p = _p; _p = null; Ready = false; if (p == null) return; try { if (!p.HasExited) { p.Kill(); p.WaitForExit(4000); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } p.Dispose(); } }
        public void Dispose() { _idle.Dispose(); Close(); }
    }
}
