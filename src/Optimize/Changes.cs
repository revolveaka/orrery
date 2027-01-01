using System;
using System.Collections.Generic;
using System.Linq;
using Orrery.Backup;
using Orrery.Core;

namespace Orrery.Optimize
{
    /// <summary>The single path for permanent changes: record, apply, read back, report. Undo runs the same path backwards.</summary>
    public static class Changes
    {
        static readonly object Gate = new object();

        static J Do(string op, string title, J target, J before, J after, Action apply, Func<bool> verify)
        {
            string id = Journal.Begin(op, title, target, before, after);
            try { apply(); }
            catch (Exception e) { Journal.Finish(id, "failed", e.Message); throw; }
            bool ok; try { ok = verify(); } catch (Exception e) { Log.Error("verify " + title, e); ok = false; }
            Journal.Finish(id, ok ? "applied" : "unverified", ok ? null : "Windows accepted the change but reading it back gave a different value.");
            return J.Of("ok", true, "verified", ok, "entry", id);
        }

        public static J Setting(string id, bool on)
        {
            lock (Gate)
            {
                var s = Catalog.Find(id); string b = s.Blocked(); if (b != null) throw new InvalidOperationException(b);
                J before = s.Read(); if (s.IsOn(before) == on) return J.Of("ok", true, "verified", true, "noop", true);
                J after = s.Target(on); return Do("setting", s.Title + (on ? "" : " (switched back)"), J.Of("id", id), before, after, () => s.Write(after), () => s.IsOn(s.Read()) == on);
            }
        }
        public static J Plan(string scheme)
        {
            lock (Gate) { var s = Catalog.Find("powerplan"); Guid g = Guid.Parse(scheme); if (!Power.Plans().Contains(g)) throw new ArgumentException("That power plan is not installed."); J before = s.Read(), after = J.Of("scheme", g.ToString()); return Do("setting", "Power plan: " + Power.Name(g), J.Of("id", "powerplan"), before, after, () => s.Write(after), () => Power.Active() == g); }
        }
        public static J Startup(string id, bool enabled)
        {
            lock (Gate) { var e = Control.Startup.Find(id); J before = Control.Startup.State(e); return Do("startup", (enabled ? "Enable" : "Disable") + " at startup: " + e.Title, J.Of("id", id), before, J.Of("enabled", enabled), () => Control.Startup.Set(e, enabled), () => Control.Startup.Find(id).Enabled == enabled); }
        }
        public static J Service(string name, int start, bool stop)
        {
            lock (Gate) { int before = Control.Services.StartType(name); return Do("service", "Service " + name + ": " + Control.Services.Label(start), J.Of("name", name), J.Of("start", before), J.Of("start", start), () => Control.Services.Set(name, start, stop), () => Control.Services.StartType(name) == start); }
        }
        public static J Feature(string name, bool on)
        {
            lock (Gate) { bool b = Debloat.Features.IsOn(name); return Do("feature", (on ? "Enable" : "Disable") + " Windows feature: " + Debloat.Features.TitleOf(name), J.Of("name", name), J.Of("on", b), J.Of("on", on), () => Debloat.Features.Set(name, on), () => Debloat.Features.IsOn(name) == on); }
        }
        public static J Dns(List<string> v4, List<string> v6, string label)
        {
            lock (Gate) { var cur = Network.Dns.Current(); var after = J.Of("guid", cur.Str("guid"), "index", cur.Int("index"), "v4", v4, "v6", v6); return Do("dns", "DNS: " + label, J.Of("guid", cur.Str("guid")), cur, after, () => Network.Dns.Set(after), () => Network.Dns.Current().Strs("v4").SequenceEqual(v4)); }
        }
        public static J NicPower(bool allowSleep)
        {
            lock (Gate) { var cur = Network.NicPower.Read(); if (cur == null) throw new InvalidOperationException("This adapter does not offer a power-saving switch."); var after = J.Of("pnp", cur.Str("pnp"), "allow", allowSleep); return Do("nicpower", (allowSleep ? "Allow" : "Stop") + " Windows powering down the network adapter", J.Of("pnp", cur.Str("pnp")), cur, after, () => Network.NicPower.Set(after), () => Network.NicPower.Read().Bool("allow") == allowSleep); }
        }

        public static J Undo(string entryId)
        {
            lock (Gate)
            {
                var e = Journal.Get(entryId); if (e == null) throw new ArgumentException("That entry no longer exists."); if (!Journal.IsLive(e)) throw new InvalidOperationException("That change is already undone or cannot be undone automatically.");
                J t = e.Obj("target"), b = e.Obj("before"); bool ok = true;
                switch (e.Str("op"))
                {
                    case "setting": var s = Catalog.Find(t.Str("id")); s.Write(b); ok = Optimize.Setting.Same(s.Read(), b); break;
                    case "startup": Control.Startup.Restore(Control.Startup.Find(t.Str("id")), b); ok = Control.Startup.Find(t.Str("id")).Enabled == b.Bool("enabled"); break;
                    case "service": Control.Services.Set(t.Str("name"), b.Int("start"), false); ok = Control.Services.StartType(t.Str("name")) == b.Int("start"); break;
                    case "feature": Debloat.Features.Set(t.Str("name"), b.Bool("on")); ok = Debloat.Features.IsOn(t.Str("name")) == b.Bool("on"); break;
                    case "dns": Network.Dns.Set(b); ok = true; break;
                    case "nicpower": Network.NicPower.Set(b); ok = true; break;
                    default: throw new InvalidOperationException("This entry is informational.");
                }
                Journal.Finish(entryId, "undone", ok ? null : "Restored, but the value read back differs."); return J.Of("ok", true, "verified", ok);
            }
        }
        /// <summary>Newest first, so overlapping changes unwind in the right order.</summary>
        public static J UndoAll()
        {
            int ok = 0; var errors = new List<object>();
            foreach (var e in Journal.All().OfType<J>().Where(Journal.IsLive).ToList()) try { Undo(e.Str("id")); ok++; } catch (Exception x) { errors.Add(e.Str("title") + ": " + x.Message); }
            return J.Of("undone", ok, "errors", errors);
        }
    }
}
