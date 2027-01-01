using System; using System.Collections.Generic; using Orrery.Assistant; using Orrery.Core;
static class B { static int bad; static void Is(bool c, string n) { Console.WriteLine((c ? "  ok   " : "  FAIL ") + n); if (!c) bad++; }
  static string Err(Action a) { try { a(); return null; } catch (InvalidOperationException e) { return e.Message; } }
  static int Main() {
    var turns = new List<J> { J.Of("role", "user", "content", "hello \"quoted\" \u2603") };
    Config.Change(c => { c["aiMode"] = "ollama"; c["aiModel"] = "fake"; }); Is(Json.Write(Brain.OllamaModels()) == "[\"fake\"]", "lists local models"); string a = Brain.Ask("sys", turns); Is(a.Contains("Tasteful"), "answer arrives: " + a);
    var acts = Vesper.Actions(ref a); Is(acts == null && !a.Contains("[["), "hostile tags produce no buttons: " + a); Config.Change(c => c["aiModel"] = "broken"); Is(Err(() => Brain.Ask("sys", turns)) == "Ollama is not answering", "server error is reported");
    Is(Json.Write(Brain.Request("s", turns)) == "{\"model\":\"claude-haiku-5-5\",\"max_tokens\":400,\"thinking\":{\"type\":\"disabled\"},\"system\":\"s\",\"messages\":[{\"role\":\"user\",\"content\":\"hello \\\"quoted\\\" \u2603\"}]}", "Claude request body");
    Config.Change(c => c["aiMode"] = "claude"); Is(!Brain.Ready, "not ready without a key"); Brain.SetKey("sk-ant-not-a-real-key"); Is(Brain.Ready && !System.IO.File.ReadAllText(Paths.File("config.json")).Contains("not-a-real"), "key is not stored in plain text"); Console.WriteLine("  live call with a fake key: " + Err(() => Brain.Ask("sys", turns))); Brain.SetKey(""); Is(!Brain.HasKey, "key removed"); return bad; } }
