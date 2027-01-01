using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Orrery.Core;

namespace Orrery.Backup
{
    /// <summary>
    /// Every change Orrery makes is written here with its previous state BEFORE it is applied.
    /// An entry can be undone on its own, or all of them together, newest first.
    /// </summary>
    public static class Journal
    {
        static readonly object Gate = new object();
        static List<object> _e;
        static string F { get { return Paths.File("journal.json"); } }
        static List<object> E
        {
            get
            {
                if (_e == null)
                {
                    try { _e = File.Exists(F) ? (List<object>)Json.Parse(File.ReadAllText(F)) : new List<object>(); }
                    catch (Exception ex)
                    {
                        // Never silently discard undo data.
                        string keep = F + ".damaged-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                        try { File.Copy(F, keep, true); } catch (IOException) { }
                        Log.Error("Journal unreadable, kept a copy at " + keep, ex); _e = new List<object>();
                    }
                }
                return _e;
            }
        }
        static void Save() { Paths.WriteAtomic(F, Json.Write(E)); }

        /// <param name="op">Which module can undo it: setting, startup, service, feature, dns, nicpower, note</param>
        public static string Begin(string op, string title, J target, J before, J after, bool undoable = true)
        {
            lock (Gate)
            {
                string id = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
                E.Add(J.Of("id", id, "time", DateTime.UtcNow, "op", op, "title", title, "target", target, "before", before, "after", after, "undoable", undoable, "state", "pending"));
                Save(); return id;
            }
        }
        public static void Finish(string id, string state, string detail = null)
        {
            lock (Gate) { var e = Find(id); if (e == null) return; e["state"] = state; if (detail != null) e["detail"] = detail; Save(); }
            Log.Info("Change " + id + " -> " + state + (detail == null ? "" : " (" + detail + ")"));
        }
        static J Find(string id) { return E.OfType<J>().FirstOrDefault(x => x.Str("id") == id); }
        public static J Get(string id) { lock (Gate) { var e = Find(id); return e == null ? null : Json.ParseObj(Json.Write(e)); } }
        public static List<object> All() { lock (Gate) { var l = (List<object>)Json.Parse(Json.Write(E)); l.Reverse(); return l; } }
        /// <summary>"pending" counts as applied: a crash between write and confirm must still be undoable.</summary>
        public static bool IsLive(J e) { var s = e.Str("state"); return e.Bool("undoable") && (s == "applied" || s == "pending" || s == "unverified"); }
        public static int LiveCount() { lock (Gate) return E.OfType<J>().Count(IsLive); }
    }
}
