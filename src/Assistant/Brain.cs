using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Orrery.Core;

namespace Orrery.Assistant
{
    /// <summary>Optional free conversation. Off until you choose a service. Claude needs your own API key; Ollama runs on this PC.</summary>
    public static class Brain
    {
        public static string Mode { get { var m = Config.Str("aiMode", "off"); return m == "claude" || m == "ollama" ? m : "off"; } }
        public static bool HasKey { get { return Config.Str("aiKey", null) != null; } }
        public static bool Ready { get { return Mode == "ollama" ? Config.Str("aiModel", "").Length > 0 : Mode == "claude" && HasKey; } }
        /// <summary>The key is encrypted for this Windows account and is never sent back to the interface.</summary>
        public static void SetKey(string k)
        {
            if (string.IsNullOrWhiteSpace(k)) { Config.Change(c => c.Remove("aiKey")); return; } k = k.Trim(); if (k.Length > 300 || k.Any(ch => ch <= 32 || ch > 126)) throw new ArgumentException("That does not look like an API key."); string e = Seal(k); Config.Change(c => c["aiKey"] = e);
        }
        static readonly byte[] Salt = Encoding.ASCII.GetBytes("Orrery assistant key");
        [MethodImpl(MethodImplOptions.NoInlining)] static string Seal(string k) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(k), Salt, DataProtectionScope.CurrentUser)); }
        [MethodImpl(MethodImplOptions.NoInlining)] static string Unseal(string s) { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), Salt, DataProtectionScope.CurrentUser)); }

        const string Ollama = "http://127.0.0.1:11434";
        public static List<object> OllamaModels() { try { return Json.ParseObj(Http("GET", Ollama + "/api/tags", null, null, 4000)).Arr("models").OfType<J>().Select(x => (object)x.Str("name")).ToList(); } catch (WebException e) { Log.Warn("Ollama: " + e.Status + " " + e.Message); throw new InvalidOperationException("Ollama is not running on this PC. Install it from ollama.com, start it and download a model."); } }

        public static string Ask(string system, List<J> turns)
        {
            if (Mode == "ollama")
            {
                var m = new List<object> { J.Of("role", "system", "content", system) }; m.AddRange(turns); string r;
                try { r = Http("POST", Ollama + "/api/chat", J.Of("model", Config.Str("aiModel", ""), "messages", m, "stream", false, "options", J.Of("num_predict", 300)), null, 90000); } catch (WebException e) { throw new InvalidOperationException(e.Status == WebExceptionStatus.Timeout ? "Ollama took too long to answer" : "Ollama is not answering"); }
                var o = Json.ParseObj(r).Obj("message"); return Clean(o == null ? null : o.Str("content"));
            }
            string key; try { key = Unseal(Config.Str("aiKey", "")); } catch (Exception e) { Log.Error("API key", e); throw new InvalidOperationException("the saved API key could not be read. Enter it again"); }
            try
            {
                var a = Json.ParseObj(Http("POST", "https://api.anthropic.com/v1/messages", Request(system, turns), key, 45000)); if (a.Str("stop_reason") == "refusal") throw new InvalidOperationException("Claude declined that one");
                return Clean(string.Concat(a.Arr("content").OfType<J>().Where(b => b.Str("type") == "text").Select(b => b.Str("text"))));
            }
            catch (WebException e)
            {
                var h = e.Response as HttpWebResponse; int s = h == null ? 0 : (int)h.StatusCode; Log.Warn("Claude API: " + e.Status + " " + s);
                throw new InvalidOperationException(s == 401 ? "the API key was rejected" : s == 403 ? "the API key has no access" : s == 429 ? "the API limit was reached" : s == 400 ? "the request was refused. Check your API credit" : s >= 500 ? "Claude is busy" : e.Status == WebExceptionStatus.Timeout ? "Claude took too long to answer" : "Claude could not be reached");
            }
        }
        /// <summary>Thinking is switched off because a quip should not take ten seconds.</summary>
        public static J Request(string system, List<J> turns) { return J.Of("model", "claude-haiku-5-5", "max_tokens", 400, "thinking", J.Of("type", "disabled"), "system", system, "messages", turns); }
        static string Clean(string s) { s = Win.Nz(s); if (s == null) throw new InvalidOperationException("the answer came back empty"); return s.Length > 1500 ? s.Substring(0, 1500) + "..." : s; }
        static string Http(string verb, string url, J body, string key, int timeout)
        {
            var q = (HttpWebRequest)WebRequest.Create(url); q.Method = verb; q.Timeout = timeout; q.ReadWriteTimeout = timeout; q.AllowAutoRedirect = false; q.UserAgent = "Orrery/" + App.Api.Version; if (url.StartsWith(Ollama, StringComparison.Ordinal)) q.Proxy = null;
            if (key != null) { q.Headers["x-api-key"] = key; q.Headers["anthropic-version"] = "2023-06-01"; }
            if (body != null) { q.ContentType = "application/json"; var b = Encoding.UTF8.GetBytes(Json.Write(body)); q.ContentLength = b.Length; using (var s = q.GetRequestStream()) s.Write(b, 0, b.Length); }
            using (var r = q.GetResponse()) using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd();
        }
    }
}
