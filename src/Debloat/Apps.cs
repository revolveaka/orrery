using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Orrery.Backup;
using Orrery.Core;

namespace Orrery.Debloat
{
    public sealed class KnownApp { public string Match, Title, What, Loss, Class; }

    /// <summary>Reviewed list of apps that ship with Windows or with PCs. Anything not listed is shown as unreviewed, never as safe.</summary>
    public static class AppCatalog
    {
        static KnownApp A(string m, string t, string w, string l, string c = "safe") { return new KnownApp { Match = m, Title = t, What = w, Loss = l, Class = c }; }
        static readonly List<KnownApp> L = new List<KnownApp> {
            A("Microsoft.BingNews","News","MSN news reader.","News app goes. Nothing else uses it."),
            A("Microsoft.BingWeather","Weather","MSN weather app.","Weather app goes. The taskbar weather is separate.","optional"),
            A("Microsoft.BingSearch","Bing web search in Start","Adds web results to Start search.","Start shows only local results.","optional"),
            A("Microsoft.BingFinance","Money","MSN finance reader.","Money app goes."), A("Microsoft.BingSports","Sports","MSN sports reader.","Sports app goes."),
            A("Microsoft.GetHelp","Get Help","Opens Microsoft support articles.","Some 'Get help' links and troubleshooters stop opening.","optional"),
            A("Microsoft.Getstarted","Tips","Windows tips and tour.","Tips app goes."),
            A("Microsoft.MicrosoftOfficeHub","Microsoft 365 hub","Launcher and adverts for Office online.","The hub goes. Installed Word, Excel and PowerPoint keep working."),
            A("Microsoft.MicrosoftSolitaireCollection","Solitaire Collection","Card games with adverts.","Solitaire goes, along with local progress if not signed in."),
            A("Microsoft.People","People","Old contacts app.","Contacts integration in Mail is reduced."),
            A("Microsoft.WindowsFeedbackHub","Feedback Hub","Sends feedback to Microsoft.","You cannot file Windows feedback."),
            A("Microsoft.WindowsMaps","Maps","Offline maps, retired by Microsoft.","Maps app goes."),
            A("Microsoft.ZuneVideo","Films & TV","Video player and rentals.","Videos open in another player. Bought films need this app.","optional"),
            A("Microsoft.ZuneMusic","Media Player","The default music and video player.","You will need another player for music files.","optional"),
            A("Microsoft.Todos","Microsoft To Do","Task lists.","Tasks stay in your Microsoft account.","optional"),
            A("Microsoft.PowerAutomateDesktop","Power Automate","Desktop automation tool.","Flows stop running until reinstalled."),
            A("Microsoft.549981C3F5F10","Cortana","Retired voice assistant.","Nothing. Microsoft ended it in 2023."),
            A("Microsoft.Microsoft3DViewer","3D Viewer","Views 3D models.","3D files need another viewer."), A("Microsoft.MSPaint","Paint 3D","Retired 3D drawing app.","Classic Paint is separate and stays."), A("Microsoft.Print3D","Print 3D","3D printing helper.","None unless you 3D print from Windows."),
            A("Microsoft.MixedReality.Portal","Mixed Reality Portal","Windows VR headsets, retired.","Old Windows Mixed Reality headsets stop working."), A("Microsoft.SkypeApp","Skype","Retired calling app.","Skype goes."),
            A("Microsoft.Wallet","Microsoft Pay","Retired wallet app.","None."), A("Microsoft.OneConnect","Mobile Plans","Sells mobile data for PCs with a SIM.","None without a SIM slot."), A("Microsoft.Messaging","Messaging","Operator text messages.","None."),
            A("Microsoft.Windows.DevHome","Dev Home","Developer dashboard, retired.","Dashboard goes."),
            A("Microsoft.OutlookForWindows","Outlook (new)","Mail and calendar.","Mail stays on the server. You need another mail app.","optional"), A("microsoft.windowscommunicationsapps","Mail and Calendar","Old mail app, retired.","Use Outlook or a browser.","optional"),
            A("MicrosoftTeams","Teams (personal)","Personal chat client.","Personal Teams goes. Work Teams is separate."), A("MSTeams","Microsoft Teams","Chat and meetings for work, school and home.","Meetings need the web version.","optional"),
            A("Microsoft.YourPhone","Phone Link","Connects an Android phone or iPhone.","Phone notifications, calls and photos on the PC stop.","optional"), A("MicrosoftCorporationII.QuickAssist","Quick Assist","Remote help tool.","You cannot give or get remote help with it.","optional"), A("MicrosoftCorporationII.MicrosoftFamily","Family Safety","Parental controls app.","Limits on child accounts still apply, but the app goes.","optional"),
            A("Microsoft.Copilot","Copilot","Microsoft's AI assistant app.","Copilot app and its shortcut go.","optional"), A("Microsoft.Windows.Ai.Copilot.Provider","Copilot provider","Taskbar Copilot helper.","Copilot on the taskbar stops.","optional"),
            A("Clipchamp.Clipchamp","Clipchamp","Video editor.","Projects stored locally in Clipchamp can be lost.","optional"), A("Microsoft.MicrosoftStickyNotes","Sticky Notes","Desktop notes.","Notes not synced to your account are lost.","advanced"),
            A("Microsoft.WindowsSoundRecorder","Sound Recorder","Records audio.","You need another recorder.","optional"), A("Microsoft.WindowsAlarms","Clock","Alarms, timers and focus sessions.","Alarms and focus sessions stop.","optional"),
            A("Microsoft.WindowsCamera","Camera","Webcam app.","Other apps still use the camera.","optional"), A("Microsoft.WindowsCalculator","Calculator","Calculator.","You need another calculator.","advanced"), A("Microsoft.Paint","Paint","Image editor.","You need another editor.","advanced"), A("Microsoft.WindowsNotepad","Notepad","Text editor.","Text files need another editor.","advanced"), A("Microsoft.Windows.Photos","Photos","Default image viewer.","Images need another viewer.","advanced"), A("Microsoft.ScreenSketch","Snipping Tool","Screenshots with Win+Shift+S.","Win+Shift+S stops working.","advanced"), A("Microsoft.WindowsTerminal","Terminal","Command line window.","Falls back to the old console.","advanced"),
            A("Microsoft.XboxGamingOverlay","Xbox Game Bar","Win+G overlay. Also tells AMD X3D chips when a game is running.","Capture and overlay stop, a 'ms-gamingoverlay' pop-up may appear, and X3D core parking stops working.","advanced"), A("Microsoft.XboxSpeechToTextOverlay","Xbox speech overlay","Live captions for Xbox chat.","Xbox chat captions stop.","optional"), A("Microsoft.GamingApp","Xbox app","Game Pass and Xbox social.","Game Pass games can no longer be installed or updated.","advanced"), A("Microsoft.Xbox.TCUI","Xbox Live in-game UI","Friend and invite windows inside games.","Invites break in Xbox-enabled games.","advanced"), A("Microsoft.XboxApp","Xbox Console Companion","Old Xbox app, retired.","None."),
            A("MicrosoftWindows.Client.WebExperience","Widgets","Widgets board and taskbar weather.","Widgets go.","optional"),
            // commonly bundled by stores and PC makers
            A("king.com","King games","Candy Crush and similar.","The game goes. Progress is kept if signed in."), A("Facebook","Facebook","Web app wrapper.","Use the website."), A("Instagram","Instagram","Web app wrapper.","Use the website."), A("BytedancePte","TikTok","Web app wrapper.","Use the website."), A("AmazonVideo","Prime Video","Streaming app.","Use the website."), A("Disney","Disney+","Streaming app.","Use the website."), A("SpotifyAB","Spotify","Music player.","Spotify goes. Playlists stay online.","optional"), A("LinkedIn","LinkedIn","Web app wrapper.","Use the website."), A("McAfee","McAfee promo","Trial antivirus front end.","Windows Security takes over.","optional"), A("ExpressVPN","ExpressVPN promo","VPN trial.","Trial goes.","optional"), A("Booking","Booking.com promo","Travel shortcut.","None."), A("DropboxOEM","Dropbox offer","Storage trial offer.","None."), A("Duolingo","Duolingo","Language app.","Use the website."), A("HiddenCity","Hidden City","Bundled game.","The game goes."), A("MarchofEmpires","March of Empires","Bundled game.","The game goes."), A("GAMELOFT","Gameloft games","Bundled game.","The game goes."), A("ROBLOXCORPORATION","Roblox (Store version)","Roblox from the Microsoft Store.","This version of Roblox goes.","optional"), A("Microsoft.MinecraftUWP","Minecraft for Windows","Bedrock edition.","The game goes, and worlds stored only on this PC are lost.","advanced"), A("Microsoft.4297127D64EC6","Minecraft Launcher","Launcher for Java and Bedrock.","You cannot start Minecraft until reinstalled.","advanced"),
        };
        // Removing any of these breaks Windows, security, the Store, sign-in, drivers or other apps.
        static readonly Regex Hard = new Regex(@"^(Microsoft\.(WindowsStore|StorePurchaseApp|DesktopAppInstaller|SecHealthUI|Windows\.SecHealthUI|VCLibs|UI\.Xaml|NET\.|WindowsAppRuntime|WinAppRuntime|Services\.Store|GamingServices|XboxIdentityProvider|AAD|AccountsControl|LockApp|CredDialogHost|Win32WebViewHost|MicrosoftEdge|WebpImage|HEIF|HEVC|AV1|VP9|RawImage|WebMedia|MPEG2|AVC|LanguageExperience|ECApp|AsyncText|BioEnrollment|DirectX|Advertising\.Xaml|ApplicationCompat|WidgetsPlatform)|MicrosoftWindows\.(Client\.(CBS|Core|FileExp|Photon|OOBE|AIX|LKG)|UndockedDevKit|CrossDevice)|windows\.|Windows\.|NcsiUwpApp|1527c705|E2A4F912|F46D4000|c5e2524a|NVIDIACorp|AdvancedMicroDevices|AppUp\.Intel|RealtekSemiconductor|DolbyLaboratories|DTSInc|WavesAudio|SynapticsIncorporated|ELANMicro)", RegexOptions.IgnoreCase);

        public static KnownApp Lookup(string name) { return L.FirstOrDefault(a => name.Equals(a.Match, StringComparison.OrdinalIgnoreCase)) ?? L.FirstOrDefault(a => !a.Match.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) && name.IndexOf(a.Match, StringComparison.OrdinalIgnoreCase) >= 0); }
        /// <summary>Finds a reviewed app mentioned in a sentence, longest name first.</summary>
        public static KnownApp ByTitle(string text) { return L.OrderByDescending(a => a.Title.Length).FirstOrDefault(a => Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(a.Title) + @"(?!\w)", RegexOptions.IgnoreCase)); }
        /// <summary>safe | optional | advanced | required</summary>
        public static string Classify(string name, bool framework, bool nonRemovable, string signature)
        {
            if (framework || nonRemovable || string.Equals(signature, "System", StringComparison.OrdinalIgnoreCase) || Hard.IsMatch(name)) return "required";
            var k = Lookup(name); return k == null ? "advanced" : k.Class;
        }
    }

    public static class Apps
    {
        const string ListScript = "@(Get-AppxPackage | Select-Object Name,PackageFullName,PackageFamilyName,Publisher,PublisherId,InstallLocation,IsFramework,NonRemovable,@{n='Sig';e={[string]$_.SignatureKind}},@{n='Ver';e={[string]$_.Version}},@{n='Arch';e={[string]$_.Architecture}}) | ConvertTo-Json -Compress -Depth 2";
        static readonly Regex FullName = new Regex(@"^[A-Za-z0-9.\-]+_[0-9.]+_[a-z0-9]*_[A-Za-z0-9.\-~]*_[a-z0-9]{13}$"), Family = new Regex(@"^[A-Za-z0-9.\-]+_[a-z0-9]{13}$");

        static List<J> Packages()
        {
            var r = Win.PowerShell(ListScript); if (r.Code != 0 || r.Out.Trim().Length == 0) throw new InvalidOperationException("Windows could not list Store apps: " + First(r.Err));
            var o = Json.Parse(r.Out.Trim()); return o is J ? new List<J> { (J)o } : ((List<object>)o).OfType<J>().ToList();
        }
        static string First(string s) { s = (s ?? "").Trim(); int i = s.IndexOf('\n'); return i > 0 ? s.Substring(0, i).Trim() : s; }

        public static List<object> Store(bool sizes)
        {
            return Packages().Select(p =>
            {
                string n = p.Str("Name"), cls = AppCatalog.Classify(n, p.Bool("IsFramework"), p.Bool("NonRemovable"), p.Str("Sig")); var k = AppCatalog.Lookup(n); string loc = p.Str("InstallLocation");
                var j = J.Of("kind", "store", "id", p.Str("PackageFullName"), "family", p.Str("PackageFamilyName"), "name", n, "title", k != null ? k.Title : DisplayName(p) ?? Control.Startup.Pretty(n), "publisher", PublisherName(p.Str("Publisher")), "version", p.Str("Ver"), "location", loc,
                    "class", cls, "reviewed", k != null, "what", k != null ? k.What : cls == "required" ? "Part of Windows, a driver, or a component other apps depend on." : "Not reviewed by Orrery. You or another program installed it.", "loss", cls == "required" ? "Removing it can break Windows or other apps, so it is locked." : k != null ? k.Loss : "Data stored only inside this app is deleted.", "framework", p.Bool("IsFramework"));
                if (sizes && cls != "required") { long s = DirSize(loc); if (s > 0) j["size"] = s; } return (object)j;
            }).OrderBy(x => Array.IndexOf(new[] { "safe", "optional", "advanced", "required" }, ((J)x).Str("class"))).ThenBy(x => ((J)x).Str("title"), StringComparer.OrdinalIgnoreCase).ToList();
        }
        static string PublisherName(string s) { var m = Regex.Match(s ?? "", @"(?:^|,\s*)O=(?:""([^""]+)""|([^,]+))"); if (!m.Success) m = Regex.Match(s ?? "", @"CN=(?:""([^""]+)""|([^,]+))"); string v = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value; return Regex.IsMatch(v, "^[0-9A-Fa-f-]{36}$") ? null : Win.Nz(v); }
        static string DisplayName(J p)
        {
            try
            {
                string f = Path.Combine(p.Str("InstallLocation") ?? "", "AppxManifest.xml"); if (!File.Exists(f)) return null; var m = Regex.Match(File.ReadAllText(f), @"<DisplayName>([^<]+)</DisplayName>"); if (!m.Success) return null; string v = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
                if (!v.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return v; string res = v.Substring(12);
                foreach (var path in res.StartsWith("//") ? new[] { "ms-resource:" + res } : new[] { "ms-resource://" + p.Str("Name") + "/resources/" + res.TrimStart('/'), "ms-resource://" + p.Str("Name") + "/" + res.TrimStart('/') }) { var s = Win.Indirect("@{" + p.Str("PackageFullName") + "?" + path + "}"); if (!string.IsNullOrEmpty(s) && !s.StartsWith("ms-resource")) return s; }
            }
            catch (Exception) { } return null;
        }
        public static long DirSize(string d)
        {
            long n = 0; if (string.IsNullOrEmpty(d)) return 0; var st = new Stack<DirectoryInfo>(); try { st.Push(new DirectoryInfo(d)); } catch (ArgumentException) { return 0; }
            while (st.Count > 0) try { foreach (var i in st.Pop().EnumerateFileSystemInfos()) { if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue; if (i is FileInfo) n += ((FileInfo)i).Length; else st.Push((DirectoryInfo)i); } } catch (UnauthorizedAccessException) { } catch (IOException) { }
            return n;
        }

        /// <summary>Removes one Store app for the current user. The package is classified again here, so a stale or forged request cannot remove a protected one.</summary>
        public static J RemoveStore(string full)
        {
            if (!FullName.IsMatch(full ?? "")) throw new ArgumentException("That is not a valid app package name.");
            var p = Packages().FirstOrDefault(x => x.Str("PackageFullName") == full); if (p == null) throw new InvalidOperationException("That app is no longer installed.");
            string n = p.Str("Name"), cls = AppCatalog.Classify(n, p.Bool("IsFramework"), p.Bool("NonRemovable"), p.Str("Sig")); if (cls == "required") throw new InvalidOperationException(n + " is a required component and will not be removed.");
            var k = AppCatalog.Lookup(n); string title = k != null ? k.Title : DisplayName(p) ?? n, fam = p.Str("PackageFamilyName");
            string id = Journal.Begin("app", "Removed app: " + title, J.Of("full", full, "family", fam), J.Of("installed", true, "version", p.Str("Ver")), J.Of("installed", false), false);
            var r = Win.PowerShell("Remove-AppxPackage -Package '" + full + "'"); bool gone = false; try { gone = Packages().All(x => x.Str("PackageFullName") != full); } catch (InvalidOperationException) { }
            if (!gone) { string m = First(r.Err); if (m.Length == 0) m = "The app is still installed."; Journal.Finish(id, "failed", m); throw new InvalidOperationException(title + ": " + m); }
            Journal.Finish(id, "applied", "Reinstall from the Microsoft Store"); return J.Of("ok", true, "verified", true, "title", title, "family", fam, "entry", id);
        }
        public static void OpenStorePage(string family) { if (!Family.IsMatch(family ?? "")) throw new ArgumentException("Bad app name."); Win.ShellOpen("ms-windows-store://pdp/?PFN=" + family); }

        // ---- classic desktop programs: always removed through their own uninstaller, in front of the user
        static readonly string[] Un = { @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall" };
        static readonly Regex Sys = new Regex(@"Visual C\+\+|\.NET|DirectX|Windows SDK|Microsoft Edge|WebView2|Anti-?Cheat|BattlEye|Vanguard|FACEIT AC|NVIDIA|AMD (Software|Chipset)|Radeon|Realtek|Intel\(?R?\)?|Driver|Firmware|Synaptics|Update Health|Windows PC Health|OpenAL|PhysX|Vulkan", RegexOptions.IgnoreCase);
        static readonly Regex Junk = new Regex(@"McAfee|Norton Security|WildTangent|Booking\.com|ByteFence|Driver ?(Booster|Easy|Updater|Support)|PC ?(Accelerate|Cleaner|Optimizer)|WebCompanion|Web Companion|OneLaunch|Wave Browser|Segurazo|Reimage|ExpressVPN|Dropbox .*promotion|Amazon Assistant|Ask Toolbar|Opera GX Offer", RegexOptions.IgnoreCase);
        public static List<object> Programs()
        {
            var r = new List<object>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in Un)
                using (var k = Win.Open(root))
                {
                    if (k == null) continue;
                    foreach (var s in k.GetSubKeyNames())
                        using (var p = k.OpenSubKey(s))
                        {
                            string t = Win.Nz(p.GetValue("DisplayName") as string), u = Win.Nz(p.GetValue("UninstallString") as string); if (t == null || u == null || Equals(p.GetValue("SystemComponent"), 1) || p.GetValue("ParentKeyName") != null || !seen.Add(t)) continue;
                            bool sys = Sys.IsMatch(t), junk = !sys && Junk.IsMatch(t); object kb = p.GetValue("EstimatedSize"); string dt = p.GetValue("InstallDate") as string;
                            r.Add(J.Of("kind", "program", "id", root + "\\" + s, "title", t, "publisher", Win.Nz(p.GetValue("Publisher") as string), "version", p.GetValue("DisplayVersion") as string, "location", Win.Nz(p.GetValue("InstallLocation") as string), "installed", dt != null && dt.Length == 8 ? dt.Substring(0, 4) + "-" + dt.Substring(4, 2) + "-" + dt.Substring(6) : null, "size", kb is int ? (object)((int)kb * 1024L) : null,
                                "class", sys ? "required" : junk ? "safe" : "optional", "reviewed", junk, "what", sys ? "A driver, runtime or anti-cheat that other software needs." : junk ? "Often preinstalled or bundled with other downloads." : "A program you or an installer added.", "loss", sys ? "Games and apps may stop starting, so Orrery leaves it alone." : "Its own uninstaller opens and decides what happens to your data."));
                        }
                }
            return r.OrderBy(x => Array.IndexOf(new[] { "safe", "optional", "advanced", "required" }, ((J)x).Str("class"))).ThenByDescending(x => ((J)x).Num("size")).ToList();
        }
        public static J Uninstall(string id)
        {
            var e = Programs().Cast<J>().FirstOrDefault(x => x.Str("id") == id); if (e == null) throw new ArgumentException("That program is no longer installed."); if (e.Str("class") == "required") throw new InvalidOperationException(e.Str("title") + " is needed by other software and is locked.");
            string cmd = Environment.ExpandEnvironmentVariables(Win.RegStr(id, "UninstallString") ?? ""); string exe, args; var msi = Regex.Match(cmd, @"msiexec(?:\.exe)?""?\s+/[IX]\s*(\{[0-9A-F-]{36}\})", RegexOptions.IgnoreCase);
            if (msi.Success) { exe = Win.Tool("msiexec.exe"); args = "/X" + msi.Groups[1].Value; }
            else { exe = Control.Startup.ExeOf(cmd); if (exe == null || !File.Exists(exe)) throw new InvalidOperationException("Its uninstaller is missing. Remove it from Windows Settings > Apps instead."); int at = cmd.IndexOf(exe, StringComparison.OrdinalIgnoreCase) + exe.Length; args = cmd.Substring(at).TrimStart('"', ' '); }
            string j = Journal.Begin("program", "Opened uninstaller: " + e.Str("title"), J.Of("id", id), new J(), new J(), false);
            try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = true })) { } } catch (Exception x) { Journal.Finish(j, "failed", x.Message); throw; }
            Journal.Finish(j, "applied", "Reinstall from the publisher if you need it back"); return J.Of("ok", true, "opened", true);
        }
    }

    public static class Features
    {
        sealed class F { public string Name, Title, What, Loss, Class; }
        static readonly F[] L = {
            new F{Name="SMB1Protocol",Title="SMB 1.0 file sharing",What="Obsolete file sharing with known security holes.",Loss="Very old network drives and printers stop connecting.",Class="safe"},
            new F{Name="MicrosoftWindowsPowerShellV2Root",Title="PowerShell 2.0",What="Old scripting engine that attackers use to avoid logging.",Loss="Only very old scripts need it.",Class="safe"},
            new F{Name="WorkFolders-Client",Title="Work Folders client",What="Syncs files from a company server.",Loss="Company Work Folders stop syncing.",Class="safe"},
            new F{Name="Printing-XPSServices-Features",Title="XPS document writer",What="Prints to Microsoft's XPS format.",Loss="Print to PDF is separate and stays.",Class="safe"},
            new F{Name="FaxServicesClientPackage",Title="Windows Fax and Scan",What="Faxing and basic scanning.",Loss="The Fax and Scan app goes.",Class="optional"},
            new F{Name="WindowsMediaPlayer",Title="Windows Media Player Legacy",What="The classic media player.",Loss="Some older games use its codecs for cutscenes.",Class="advanced"},
            new F{Name="Printing-Foundation-InternetPrinting-Client",Title="Internet Printing client",What="Prints to printers over HTTP.",Loss="Internet printers stop working.",Class="optional"},
        };
        public static string TitleOf(string n) { return Get(n).Title; }
        static F Get(string n) { var f = L.FirstOrDefault(x => x.Name == n); if (f == null) throw new ArgumentException("That Windows feature is not on the reviewed list."); return f; }
        static Dictionary<string, int> States() { return Wmi.Query(@"root\cimv2", "SELECT Name,InstallState FROM Win32_OptionalFeature").GroupBy(x => x.Str("Name")).ToDictionary(g => g.Key, g => g.First().Int("InstallState")); }
        public static bool IsOn(string n) { Get(n); int s; return States().TryGetValue(n, out s) && s == 1; }
        public static List<object> All() { var s = States(); return L.Where(f => s.ContainsKey(f.Name) && s[f.Name] != 3).Select(f => (object)J.Of("kind", "feature", "id", f.Name, "title", f.Title, "publisher", "Microsoft Windows", "what", f.What, "loss", f.Loss, "class", f.Class, "on", s[f.Name] == 1, "reviewed", true)).ToList(); }
        public static void Set(string n, bool on) { Get(n); Privileged.Admin.Call("feature.set", J.Of("name", n, "on", on), 900000); }
        internal static object WriteElevated(J a)
        {
            var f = Get(a.Str("name")); var r = Win.Run(Win.Tool("dism.exe"), "/Online /English /NoRestart " + (a.Bool("on") ? "/Enable-Feature /All" : "/Disable-Feature") + " /FeatureName:" + f.Name, 840000);
            if (r.Code != 0 && r.Code != 3010) throw new InvalidOperationException("DISM could not change " + f.Title + " (code " + r.Code + ")."); return J.Of("restart", r.Code == 3010);
        }
    }

    /// <summary>Old temporary files only. Shows the exact size first and skips anything in use or newer than a week.</summary>
    public static class Cleanup
    {
        static readonly TimeSpan Age = TimeSpan.FromDays(7);
        static IEnumerable<KeyValuePair<string, string>> Roots()
        {
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return new KeyValuePair<string, string>("Temporary files", Path.Combine(la, "Temp")); yield return new KeyValuePair<string, string>("App crash dumps", Path.Combine(la, "CrashDumps"));
        }
        static IEnumerable<FileInfo> Old(string root)
        {
            var st = new Stack<DirectoryInfo>(); if (Directory.Exists(root)) st.Push(new DirectoryInfo(root)); var cut = DateTime.UtcNow - Age;
            while (st.Count > 0)
            {
                FileSystemInfo[] l; try { l = st.Pop().GetFileSystemInfos(); } catch (UnauthorizedAccessException) { continue; } catch (IOException) { continue; }
                foreach (var i in l) { if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue; var d = i as DirectoryInfo; if (d != null) { st.Push(d); continue; } if (i.LastWriteTimeUtc < cut && i.CreationTimeUtc < cut) yield return (FileInfo)i; }
            }
        }
        public static List<object> Preview() { return Roots().Select(r => { long n = 0, c = 0; foreach (var f in Old(r.Value)) try { n += f.Length; c++; } catch (IOException) { } return (object)J.Of("title", r.Key, "path", r.Value, "files", c, "bytes", n); }).ToList(); }
        public static J Run()
        {
            long freed = 0, n = 0, skipped = 0; string id = Journal.Begin("cleanup", "Deleted old temporary files", new J(), new J(), new J(), false);
            foreach (var r in Roots()) foreach (var f in Old(r.Value)) try { long s = f.Length; f.Delete(); freed += s; n++; } catch (IOException) { skipped++; } catch (UnauthorizedAccessException) { skipped++; }
            Journal.Finish(id, "applied", n + " files, " + freed / 1048576 + " MB, " + skipped + " in use and skipped"); return J.Of("ok", true, "verified", true, "entry", id, "files", n, "bytes", freed, "skipped", skipped);
        }
    }
}
