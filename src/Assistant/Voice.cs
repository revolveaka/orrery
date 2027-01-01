using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Orrery.Core;

namespace Orrery.Assistant
{
    /// <summary>Speaks through the voices already installed in Windows. Works offline, and also while the window is hidden.</summary>
    public sealed class Voice : IDisposable
    {
        sealed class Job { public string Text; public bool Force; }
        readonly LinkedList<Job> _q = new LinkedList<Job>(); readonly object _gate = new object(); readonly AutoResetEvent _wake = new AutoResetEvent(false); Thread _t; volatile bool _stop, _quit; List<J> _voices = new List<J>(); readonly ManualResetEvent _listed = new ManualResetEvent(false);
        object _v; readonly List<object> _tokens = new List<object>(); public volatile bool Available; public readonly NaturalVoice Natural = new NaturalVoice(); public volatile bool Quiet;
        /// <summary>The chosen natural voice, or null for a Windows voice.</summary>
        public static Person Person() { if (!VoicePack.Installed) return null; string id = Config.Str("voiceId", ""); int n = VoicePack.Default; if (id != "" && !(id.StartsWith("natural:", StringComparison.Ordinal) && int.TryParse(id.Substring(8), out n))) return null; var p = VoicePack.People.FirstOrDefault(x => x.Id == n); return p != null && VoicePack.CanSpeak(p) ? p : VoicePack.People.First(x => x.Id == VoicePack.Default); }
        /// <summary>Raised once per problem when the natural voice fails and Windows speech takes over.</summary>
        public event Action<string> NaturalFailed; public event Action<bool, string> Speaking;
        // Dry and female first, then the butler, then anything that speaks English.
        static readonly string[] Prefer = { "Sonia", "Libby", "Hazel", "Susan", "George", "Ryan", "Catherine", "Zira", "Aria", "Jenny", "David", "Mark" };

        public void Start() { _t = new Thread(Loop) { IsBackground = true, Name = "voice" }; _t.SetApartmentState(ApartmentState.STA); _t.Start(); }
        public List<J> Voices() { _listed.WaitOne(8000); lock (_gate) return _voices.ToList(); }
        public void Say(string text, bool interrupt, bool force = false)
        {
            if (string.IsNullOrWhiteSpace(text) || (!force && !Config.Bool("voiceOn", true))) return;
            lock (_gate) { if (interrupt) { _q.Clear(); _stop = true; } while (_q.Count > 2) _q.RemoveFirst(); _q.AddLast(new Job { Text = text, Force = force }); } _wake.Set();
        }
        public void Hush() { lock (_gate) { _q.Clear(); _stop = true; } _wake.Set(); }

        // ---- late-bound SAPI, so nothing extra has to ship with the app
        static object Get(object o, string n) { return o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null); }
        static void Set(object o, string n, object v) { o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, new[] { v }); }
        static object Do(object o, string n, params object[] a) { return o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a); }

        void Init()
        {
            var t = Type.GetTypeFromProgID("SAPI.SpVoice"); if (t == null) throw new InvalidOperationException("Windows speech is not installed."); _v = Activator.CreateInstance(t);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var list = new List<J>();
            // The newer Windows voices live in their own list, which SAPI can also read.
            foreach (var cat in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices" })
                try
                {
                    object c = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpObjectTokenCategory")); Do(c, "SetId", cat, false); object e = Do(c, "EnumerateTokens", "", ""); int n = Convert.ToInt32(Get(e, "Count"));
                    for (int i = 0; i < n; i++) { object k = Do(e, "Item", i); string name = Convert.ToString(Do(k, "GetDescription", 0)), id = Convert.ToString(Get(k, "Id")), key = Regex.Replace(name, @" (Desktop|Mobile)\b.*| - .*", ""); if (!seen.Add(key)) continue; _tokens.Add(k); list.Add(J.Of("id", id, "name", name)); }
                }
                catch (Exception e) { Log.Warn("Voice list " + cat.Substring(40) + ": " + Inner(e)); }
            lock (_gate) _voices = list; Available = list.Count > 0;
        }
        static string Inner(Exception e) { while (e.InnerException != null) e = e.InnerException; return e.Message; }
        int Choose()
        {
            string id = Config.Str("voiceId", ""); int i = _voices.FindIndex(v => v.Str("id") == id); if (i >= 0) return i;
            foreach (var p in Prefer) if ((i = _voices.FindIndex(v => v.Str("name").IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)) >= 0) return i;
            return Math.Max(0, _voices.FindIndex(v => v.Str("name").IndexOf("English", StringComparison.OrdinalIgnoreCase) >= 0));
        }
        void Loop()
        {
            try { Init(); } catch (Exception e) { Log.Warn("Speech unavailable: " + Inner(e)); } _listed.Set();
            while (!_quit)
            {
                _wake.WaitOne(); while (!_quit)
                {
                    Job job; lock (_gate) { _stop = false; if (_q.Count == 0) break; job = _q.First.Value; _q.RemoveFirst(); } if (!job.Force && !Config.Bool("voiceOn", true)) continue;
                    var who = Person();
                    if (who != null) try { Natural.Say(Plain(job.Text), who, 1 + Clamp(Config.Int("voiceRate", 0), -5, 6) * .06, Clamp(Config.Int("voicePitch", -3), -10, 10), Clamp(Config.Int("voiceVolume", 80), 0, 100), () => _stop || _quit, () => Raise(true, null)); Raise(false, null); _lastError = null; if (Quiet) Natural.Close(); continue; }
                        catch (Exception e) { Raise(false, null); string why = Inner(e); if (why != _lastError) { Log.Warn("Natural voice failed, using Windows speech: " + why); var h = NaturalFailed; if (h != null) h(why); } _lastError = why; }
                    // With no usable Windows voice the interface gets the text and tries its own speech instead.
                    if (!Available) { Raise(false, job.Text); continue; }
                    try
                    {
                        Set(_v, "Voice", _tokens[Choose()]); Set(_v, "Volume", Clamp(Config.Int("voiceVolume", 80), 0, 100)); Set(_v, "Rate", Clamp(Config.Int("voiceRate", 0), -5, 6));
                        Do(_v, "Speak", Markup(job.Text), 1 | 2 | 8); Raise(true, null);
                        while (!Convert.ToBoolean(Do(_v, "WaitUntilDone", 60))) if (_stop || _quit) { Do(_v, "Speak", "", 1 | 2); break; }
                    }
                    catch (Exception e) { string why = Inner(e); if (why != _lastError) Log.Warn("Speech failed, will try again next time: " + why); _lastError = why; Raise(false, job.Text); continue; }
                    _lastError = null;
                    Raise(false, null);
                }
            }
        }
        string _lastError;
        static string Markup(string t) { return "<pitch absmiddle=\"" + Clamp(Config.Int("voicePitch", -3), -10, 10) + "\">" + System.Security.SecurityElement.Escape(Readable(t)) + "</pitch>"; }
        /// <summary>Writes speech to a WAV file with the same voice and settings. Used to test speech on machines without speakers.</summary>
        public bool Render(string text, string wav)
        {
            if (Voices().Count == 0) return false; object v = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")), f = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")); Do(f, "Open", wav, 3, false);
            try { Set(v, "AudioOutputStream", f); Set(v, "Voice", _tokens[Choose()]); Do(v, "Speak", Markup(text), 8); } finally { Do(f, "Close"); } return true;
        }
        void Raise(bool on, string fallback) { var h = Speaking; if (h != null) h(on, fallback); }
        static int Clamp(int v, int a, int b) { return Math.Max(a, Math.Min(b, v)); }
        /// <summary>The natural voice reads abbreviations properly by itself, so only symbols are spelled out.</summary>
        public static string Plain(string s) { return Readable(s).Replace("F P S", "FPS").Replace("G P U", "GPU").Replace("C P U", "CPU").Replace("D N S", "DNS"); }
        /// <summary>Spells out units and symbols that voices stumble over.</summary>
        public static string Readable(string s)
        {
            s = Regex.Replace(s, @"(?<=\d) ?MB\b", " megabytes"); s = Regex.Replace(s, @"(?<=\d) ?GB\b", " gigabytes"); s = Regex.Replace(s, @"(?<=\d) ?ms\b", " milliseconds"); s = Regex.Replace(s, @"(?<=\d) ?°C", " degrees"); s = Regex.Replace(s, @"(?<=\d) ?Hz\b", " hertz"); s = Regex.Replace(s, @"(?<=\d) ?W\b", " watts"); s = Regex.Replace(s, @"(\d) ?MT/s", "$1 megatransfers"); s = Regex.Replace(s, @"(\d+)%", "$1 percent");
            return Regex.Replace(s.Replace(" / 100", " out of 100").Replace("FPS", "F P S").Replace("GPU", "G P U").Replace("CPU", "C P U").Replace("DNS", "D N S").Replace("&", " and "), @"\s+", " ").Trim();
        }
        public void Dispose() { _quit = true; Natural.Dispose(); Hush(); if (_t != null) _t.Join(1000); }
    }
}
