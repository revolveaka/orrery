using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Orrery.Core;

[assembly: AssemblyTitle("Orrery")]
[assembly: AssemblyDescription("Orrery PC optimizer")]
[assembly: AssemblyProduct("Orrery")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyVersion(Orrery.App.Ver.Number + ".0")]
[assembly: AssemblyFileVersion(Orrery.App.Ver.Number + ".0")]

namespace Orrery.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var b = Res("lib/" + new AssemblyName(e.Name).Name + ".dll"); return b == null ? null : Assembly.Load(b); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Error("Unhandled", e.ExceptionObject as Exception);
            if (args.Length == 4 && args[0] == "--broker") { int pid; return int.TryParse(args[2], out pid) ? Privileged.BrokerServer.Run(args[1], pid, args[3]) : 2; }
            if (args.Length == 2 && args[0] == "--voice") { int pid; return int.TryParse(args[1], out pid) ? Assistant.NaturalHost.Run(pid, Assistant.VoicePack.Dir) : 2; }
            int u = Array.IndexOf(args, "--updated"); return Ui(args.Contains("--tray"), u >= 0 && u + 1 < args.Length ? args[u + 1] : null, args.Contains("--rolledback"));
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Ui(bool tray, string confirm, bool rolledBack)
        {
            Update.Release next = null; string staged = null; bool hidden = false; bool first; using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Orrery.Show")) using (var mx = new Mutex(true, "Local\\Orrery.Single", out first))
            {
                if (!first && !Takeover(show, mx)) { show.Set(); return 0; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.ThreadException += (s, e) => Log.Error("UI", e.Exception);
                Log.Info("Orrery " + Api.Version + " on Windows build " + Win.Build); var shell = new Shell(tray, show, confirm, rolledBack); Application.Run(shell); next = shell.Next; staged = shell.Staged; hidden = shell.NextHidden; if (next != null) mx.ReleaseMutex(); GC.KeepAlive(mx);
            }
            // The window, its browser and the single-instance lock are gone now, so the new version can take over cleanly.
            if (next != null) Orrery.Update.Updater.Install(next, staged, System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName, hidden); return 0;
        }
        /// <summary>A newer copy replaces an older one that is still in the tray. Returns false when the running copy is just as new.</summary>
        static bool Takeover(EventWaitHandle show, Mutex mx)
        {
            var me = System.Diagnostics.Process.GetCurrentProcess(); var old = new List<System.Diagnostics.Process>();
            foreach (var p in System.Diagnostics.Process.GetProcesses())
                try { if (p.Id == me.Id || p.SessionId != me.SessionId) continue; string f = Win.ProcessPath(p.Id); if (f == null) continue; var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(f); Version n; if (v.ProductName == "Orrery" && Version.TryParse(v.FileVersion, out n) && n < new Version(Ver.Number + ".0")) old.Add(p); } catch (Exception) { }
            if (old.Count == 0) return false; Log.Info("Replacing an older running copy");
            // Bring its window up, then close it the clean way, so it puts any gaming settings back itself.
            show.Set(); Thread.Sleep(2000);
            foreach (var p in old) try { p.Refresh(); p.CloseMainWindow(); if (!p.WaitForExit(10000)) { p.Kill(); p.WaitForExit(5000); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception e) { Log.Warn("Older copy would not close: " + e.Message); return false; }
            try { return mx.WaitOne(8000); } catch (AbandonedMutexException) { return true; }
        }
        public static byte[] Res(string name) { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) { if (s == null) return null; var b = new byte[s.Length]; int n = 0, r; while (n < b.Length && (r = s.Read(b, n, b.Length - n)) > 0) n += r; return b; } }
    }

    /// <summary>The window: a dark native frame around the interface, plus the tray icon.</summary>
    sealed class Shell : Form
    {
        const string Origin = "https://orrery.example/"; readonly WebView2 _web = new WebView2(); readonly Api _api = new Api(); readonly NotifyIcon _tray = new NotifyIcon(); bool _ready, _quit, _suspended, _told; readonly bool _startHidden; readonly System.Windows.Forms.Timer _sleep = new System.Windows.Forms.Timer { Interval = 4000 };
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);

        public Update.Release Next; public string Staged; public bool NextHidden; readonly string _confirm;
        public Shell(bool tray, EventWaitHandle show, string confirm, bool rolledBack)
        {
            _confirm = confirm; _api.RolledBack = rolledBack; _api.Restart = r => Ui(() => { Next = r; Staged = _api.Updates.Staged; NextHidden = !_api.Tm.Visible; _quit = true; Close(); }); _api.UiReady += Confirm;
            _startHidden = tray; Text = "Orrery"; BackColor = Color.FromArgb(3, 7, 12); StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.None; var wa = Screen.PrimaryScreen.WorkingArea; float k; using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f; Size = new Size(Math.Min((int)(1480 * k), wa.Width - 40), Math.Min((int)(920 * k), wa.Height - 40)); MinimumSize = new Size(Math.Min((int)(1200 * k), wa.Width - 40), Math.Min((int)(740 * k), wa.Height - 40));
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); _web.Dock = DockStyle.Fill; _web.DefaultBackgroundColor = BackColor; Controls.Add(_web);
            _tray.Icon = Icon; _tray.Text = "Orrery"; _tray.Visible = true; _tray.DoubleClick += (s, e) => Reveal(); _tray.BalloonTipClicked += (s, e) => Reveal(); var m = new ContextMenuStrip(); m.Items.Add("Open Orrery", null, (s, e) => Reveal()); m.Items.Add(new ToolStripSeparator()); m.Items.Add("Exit", null, (s, e) => { _quit = true; Close(); }); _tray.ContextMenuStrip = m;
            _api.Notify = (t, x) => Ui(() => { _tray.BalloonTipTitle = t; _tray.BalloonTipText = x; _tray.BalloonTipIcon = ToolTipIcon.None; _tray.ShowBalloonTip(4000); }); _api.Event += (e, d) => Post(J.Of("ev", e, "data", d)); _api.BrowseExe = () => (string)Invoke(new Func<string>(() => { using (var f = new OpenFileDialog { Title = "Choose the game's program file", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true }) return f.ShowDialog(this) == DialogResult.OK ? f.FileName : null; }));
            _sleep.Tick += async (s, e) => { _sleep.Stop(); if (!_ready || (Visible && WindowState != FormWindowState.Minimized)) return; _web.Visible = false; try { _suspended = await _web.CoreWebView2.TrySuspendAsync(); Log.Info("Interface asleep: " + _suspended); if (_api.Tm.Visible) Wake(); } catch (Exception x) { Log.Warn("Suspend: " + x.Message); } };
            new Thread(() => { try { while (show.WaitOne()) Ui(Reveal); } catch (ObjectDisposedException) { } }) { IsBackground = true }.Start();
        }
        protected override void SetVisibleCore(bool v) { if (_startHidden && !_told) { if (!IsHandleCreated) CreateHandle(); _told = true; Log.Info("Started in the tray"); _api.Tm.Visible = false; _api.Start(); v = false; Confirm(); } base.SetVisibleCore(v); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int on = 1, cap = 0x000C0703, txt = 0x00C8B49A; DwmSetWindowAttribute(Handle, 20, ref on, 4); DwmSetWindowAttribute(Handle, 35, ref cap, 4); DwmSetWindowAttribute(Handle, 34, ref cap, 4); DwmSetWindowAttribute(Handle, 36, ref txt, 4); }
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            try
            {
                string bin = Paths.Dir("bin"), dll = Path.Combine(bin, "WebView2Loader.dll"); var want = Program.Res("lib/WebView2Loader.dll"); if (!File.Exists(dll) || !File.ReadAllBytes(dll).SequenceEqual(want)) File.WriteAllBytes(dll, want); CoreWebView2Environment.SetLoaderDllFolderPath(bin);
                var env = await CoreWebView2Environment.CreateAsync(null, Paths.Dir("webview")); await _web.EnsureCoreWebView2Async(env); var c = _web.CoreWebView2; var s = c.Settings; s.AreDevToolsEnabled = false; s.AreDefaultContextMenusEnabled = false; s.IsStatusBarEnabled = false; s.AreHostObjectsAllowed = false; s.AreBrowserAcceleratorKeysEnabled = false; s.IsPasswordAutosaveEnabled = false; s.IsGeneralAutofillEnabled = false;
                c.NavigationStarting += (o, a) => { if (!a.Uri.StartsWith(Origin, StringComparison.Ordinal)) a.Cancel = true; }; c.NewWindowRequested += (o, a) => a.Handled = true; c.PermissionRequested += (o, a) => a.State = CoreWebView2PermissionState.Deny; c.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All); c.WebResourceRequested += Serve; c.WebMessageReceived += OnMessage; c.ProcessFailed += (o, a) => { Log.Error("Interface process failed: " + a.ProcessFailedKind); if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) c.Reload(); };
                if (!_told) { _told = true; _api.Start(); } _ready = true; c.Navigate(Origin + "index.html");
            }
            catch (WebView2RuntimeNotFoundException) { if (MessageBox.Show(this, "Orrery draws its interface with Microsoft Edge WebView2, which is missing on this PC.\n\nOpen Microsoft's download page?", "Orrery", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) Win.ShellOpen("https://developer.microsoft.com/microsoft-edge/webview2/"); _quit = true; Close(); }
            catch (Exception x) { Log.Error("Interface start", x); MessageBox.Show(this, "The interface could not start:\n" + x.Message + "\n\nDetails are in " + Paths.Dir("logs"), "Orrery", MessageBoxButtons.OK, MessageBoxIcon.Error); _quit = true; Close(); }
        }
        static readonly Dictionary<string, string> Mime = new Dictionary<string, string> { { ".html", "text/html; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" }, { ".css", "text/css; charset=utf-8" }, { ".woff2", "font/woff2" } };
        void Serve(object o, CoreWebView2WebResourceRequestedEventArgs a)
        {
            // The interface is served from inside the signed-in program itself. Every other address is refused, so the UI never talks to the internet.
            var env = _web.CoreWebView2.Environment; byte[] b = null; string p = null; if (a.Request.Uri.StartsWith(Origin, StringComparison.Ordinal)) { p = new Uri(a.Request.Uri).AbsolutePath.TrimStart('/'); b = Program.Res("ui/" + p); }
            string ct; if (b == null || !Mime.TryGetValue(Path.GetExtension(p), out ct)) { a.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); return; } a.Response = env.CreateWebResourceResponse(new MemoryStream(b), 200, "OK", "Content-Type: " + ct + "\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data: blob:");
        }
        void OnMessage(object o, CoreWebView2WebMessageReceivedEventArgs a)
        {
            if (!a.Source.StartsWith(Origin, StringComparison.Ordinal)) return; J m; try { m = Json.ParseObj(a.WebMessageAsJson); } catch (FormatException) { return; }
            var id = m.Get("id"); string n = m.Str("m"); ThreadPool.QueueUserWorkItem(_ => { J r; try { r = J.Of("id", id, "ok", true, "result", _api.Call(n, m.Obj("a"))); } catch (OperationCanceledException) { r = J.Of("id", id, "ok", false, "error", "Cancelled", "cancelled", true); } catch (Exception e) { if (!(e is InvalidOperationException || e is ArgumentException || e is Privileged.ElevationDeclinedException)) Log.Error("Request " + n, e); r = J.Of("id", id, "ok", false, "error", e.Message); } Post(r); });
        }
        void Post(J j) { if (!_ready || (_suspended && j.ContainsKey("ev"))) return; string s = Json.Write(j); Ui(() => { if (!_web.IsDisposed && _web.CoreWebView2 != null) try { _web.CoreWebView2.PostWebMessageAsJson(s); } catch (InvalidOperationException) { } catch (COMException) { } }); }
        void Ui(Action a) { if (IsDisposed || !IsHandleCreated) return; try { BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Confirm() { if (_confirm == null) return; Log.Info("Confirming update"); Orrery.Update.Updater.Confirm(_confirm); new Thread(() => { Thread.Sleep(15000); Orrery.Update.Updater.Tidy(Application.ExecutablePath); }) { IsBackground = true }.Start(); }
        void Reveal() { _sleep.Stop(); Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Wake(); Activate(); }
        void Wake() { _sleep.Stop(); Log.Info("Window open"); _api.Tm.Visible = true; if (_ready) { if (!_web.Visible) _web.Visible = true; if (_suspended) { _suspended = false; try { _web.CoreWebView2.Resume(); } catch (InvalidOperationException) { } } } Post(J.Of("ev", "visible", "data", true)); }
        void Doze() { _api.Tm.Visible = false; Post(J.Of("ev", "visible", "data", false)); _sleep.Stop(); _sleep.Start(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (!_ready) return; if (WindowState == FormWindowState.Minimized) Doze(); else if (!_api.Tm.Visible) Wake(); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_quit && e.CloseReason == CloseReason.UserClosing && _ready && Config.Bool("closeToTray", true)) { e.Cancel = true; _web.Visible = false; Hide(); Doze(); if (!Config.Bool("trayHint", false)) { Config.Change(c => c["trayHint"] = true); _api.Notify("Orrery is still running", "It watches for games from here. Right-click the icon to exit."); } return; }
            _tray.Visible = false; _api.Dispose(); _ready = false; base.OnFormClosing(e);
        }
    }
}
