using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Orrery.Core
{
    public static class Paths
    {
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orrery");
        public static string File(string name) { Directory.CreateDirectory(Data); return Path.Combine(Data, name); }
        public static string Dir(string name) { var d = Path.Combine(Data, name); Directory.CreateDirectory(d); return d; }

        /// <summary>Write-then-rename, so a crash mid-write never leaves a half-written state file.</summary>
        public static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (System.IO.File.Exists(path)) System.IO.File.Replace(tmp, path, null);
            else System.IO.File.Move(tmp, path);
        }
    }

    public static class Log
    {
        static readonly object Gate = new object();
        static readonly Queue<string> Ring = new Queue<string>();
        public static string Prefix = "app";

        public static void Info(string m) { Put("INFO", m); }
        public static void Warn(string m) { Put("WARN", m); }
        public static void Error(string m, Exception e = null) { Put("FAIL", e == null ? m : m + ": " + e.GetType().Name + ": " + e.Message); }

        static void Put(string lvl, string m)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + lvl + " " + m.Replace("\r", " ").Replace("\n", " ");
            lock (Gate)
            {
                Ring.Enqueue(line); while (Ring.Count > 400) Ring.Dequeue();
                try
                {
                    string dir = Paths.Dir("logs"), f = Path.Combine(dir, Prefix + "-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                    bool fresh = !File.Exists(f);
                    File.AppendAllText(f, line + Environment.NewLine);
                    if (fresh) foreach (var old in new DirectoryInfo(dir).GetFiles("*.log").Where(x => x.LastWriteTime < DateTime.Now.AddDays(-14))) old.Delete();
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        public static List<string> Recent() { lock (Gate) return Ring.ToList(); }
    }

    /// <summary>User preferences, persisted as JSON.</summary>
    public static class Config
    {
        static J _c; static readonly object Gate = new object();
        static string F { get { return Paths.File("config.json"); } }
        static J C
        {
            get
            {
                if (_c == null)
                {
                    try { _c = File.Exists(F) ? Json.ParseObj(File.ReadAllText(F)) : new J(); }
                    catch (Exception e) { Log.Error("Config unreadable, starting fresh", e); _c = new J(); }
                }
                return _c;
            }
        }
        public static T With<T>(Func<J, T> f) { lock (Gate) return f(C); }
        public static void Change(Action<J> f) { lock (Gate) { f(C); Paths.WriteAtomic(F, Json.Write(C)); } }
        public static bool Bool(string k, bool d) { return With(c => c.Bool(k, d)); }
        public static string Str(string k, string d) { return With(c => c.Str(k, d)); }
        public static int Int(string k, int d) { return With(c => c.Int(k, d)); }
        public static J Snapshot() { return With(c => Json.ParseObj(Json.Write(c))); }
    }
}
