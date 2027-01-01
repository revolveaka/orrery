using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Orrery.Core;
using Orrery.Privileged;

namespace Orrery.Optimize
{
    /// <summary>One Windows setting Orrery understands: how to read it, what "optimized" means, and how to put it back exactly.</summary>
    public abstract class Setting
    {
        public string Id, Title, Group, Why, Cost, Mode = "safe"; public bool Admin, Restart, Preference; public Func<string> Blocked = () => null;
        public abstract J Read();
        public abstract J Target(bool on);
        public abstract void WriteLocal(J state);
        public virtual bool IsOn(J s) { var t = Target(true); return t.All(k => Equals(Norm(s.Get(k.Key)), Norm(k.Value))); }
        protected static object Norm(object o) { return o is int || o is long || o is double || o is uint ? Convert.ToInt64(o) : o; }
        public static bool Same(J a, J b) { return a.Count == b.Count && a.All(k => b.ContainsKey(k.Key) && Equals(Norm(k.Value), Norm(b[k.Key]))); }
        public void Write(J state) { if (Admin) Privileged.Admin.Call("setting.write", J.Of("id", Id, "state", state)); else WriteLocal(state); }
    }

    public sealed class RegSetting : Setting
    {
        public sealed class V { public string Path, Name; public int On; public int? Off; public int? Missing; }
        public V[] Values; public string Broadcast;
        public override J Read() { var j = new J(); for (int i = 0; i < Values.Length; i++) j[i.ToString()] = (object)Win.RegInt(Values[i].Path, Values[i].Name); return j; }
        public override J Target(bool on) { var j = new J(); for (int i = 0; i < Values.Length; i++) j[i.ToString()] = on ? Values[i].On : (object)Values[i].Off; return j; }
        /// <summary>A missing value means the Windows default, which may already be what we want.</summary>
        public override bool IsOn(J s) { for (int i = 0; i < Values.Length; i++) { var v = s.Get(i.ToString()); long eff = v == null ? (Values[i].Missing ?? int.MinValue) : Convert.ToInt64(v); if (eff != Values[i].On) return false; } return true; }
        public override void WriteLocal(J state)
        {
            foreach (var kv in state)
            {
                int i; if (!int.TryParse(kv.Key, out i) || i < 0 || i >= Values.Length) throw new ArgumentException("Unknown value index for " + Id);
                if (kv.Value != null && !(kv.Value is int || kv.Value is long)) throw new ArgumentException("Only numbers are allowed for " + Id);
                long n = kv.Value == null ? 0 : Convert.ToInt64(kv.Value); if (n < 0 || n > 65535) throw new ArgumentException("Value out of range for " + Id);
                Win.RegSet(Values[i].Path, Values[i].Name, kv.Value == null ? null : (object)(int)n);
            }
            if (Broadcast != null) Win.BroadcastSettingChange(Broadcast);
        }
    }

    /// <summary>One key inside the "A=1;B=0;" string where Windows keeps its graphics defaults.</summary>
    public sealed class DirectXSetting : Setting
    {
        const string P = @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences", N = "DirectXUserGlobalSettings"; public string Key;
        public static List<KeyValuePair<string, string>> Parse(string s) { return (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).Select(x => new KeyValuePair<string, string>(x[0], x[1])).ToList(); }
        public static string Merge(string s, string key, string val) { var l = Parse(s).Where(x => x.Key != key).ToList(); if (val != null) l.Add(new KeyValuePair<string, string>(key, val)); return string.Concat(l.Select(x => x.Key + "=" + x.Value + ";")); }
        public override J Read() { return J.Of("v", Parse(Win.RegStr(P, N)).Where(x => x.Key == Key).Select(x => x.Value).FirstOrDefault()); }
        public override J Target(bool on) { return J.Of("v", on ? "1" : "0"); }
        public override void WriteLocal(J s) { string m = Merge(Win.RegStr(P, N), Key, s.Str("v")); Win.RegSet(P, N, m.Length == 0 ? null : m); }
    }

    public sealed class MouseSetting : Setting
    {
        [DllImport("user32", SetLastError = true)] static extern bool SystemParametersInfoW(uint a, uint n, int[] v, uint f);
        public override J Read() { var v = new int[3]; SystemParametersInfoW(3, 0, v, 0); return J.Of("a", v[0], "b", v[1], "c", v[2]); }
        public override J Target(bool on) { return on ? J.Of("a", 0, "b", 0, "c", 0) : J.Of("a", 6, "b", 10, "c", 1); }
        public override bool IsOn(J s) { return s.Int("c") == 0; }
        public override void WriteLocal(J s) { if (!SystemParametersInfoW(4, 0, new[] { s.Int("a"), s.Int("b"), s.Int("c") }, 3)) throw new System.ComponentModel.Win32Exception(); }
    }

    public sealed class AnimationSetting : Setting
    {
        [StructLayout(LayoutKind.Sequential)] struct AnimInfo { public uint Size; public int Min; }
        [DllImport("user32", SetLastError = true)] static extern bool SystemParametersInfoW(uint a, uint n, ref int v, uint f);
        [DllImport("user32", SetLastError = true)] static extern bool SystemParametersInfoW(uint a, uint n, IntPtr v, uint f);
        [DllImport("user32", SetLastError = true)] static extern bool SystemParametersInfoW(uint a, uint n, ref AnimInfo v, uint f);
        public override J Read() { int c = 1; SystemParametersInfoW(0x1042, 0, ref c, 0); var m = new AnimInfo { Size = 8 }; SystemParametersInfoW(0x48, 8, ref m, 0); return J.Of("client", c != 0 ? 1 : 0, "min", m.Min != 0 ? 1 : 0); }
        public override J Target(bool on) { int v = on ? 0 : 1; return J.Of("client", v, "min", v); }
        public override void WriteLocal(J s)
        {
            if (!SystemParametersInfoW(0x1043, 0, (IntPtr)s.Int("client"), 3)) throw new System.ComponentModel.Win32Exception();
            var m = new AnimInfo { Size = 8, Min = s.Int("min") }; if (!SystemParametersInfoW(0x49, 8, ref m, 3)) throw new System.ComponentModel.Win32Exception();
        }
    }

    public sealed class PowerSetting : Setting
    {
        public override J Read() { return J.Of("scheme", Power.Active().ToString()); }
        public override J Target(bool on) { var g = Power.Resolve(on ? "high" : "balanced", on); if (g == null) throw new InvalidOperationException("Windows does not offer that power plan on this PC."); return J.Of("scheme", g.ToString()); }
        public override bool IsOn(J s) { var g = Power.Resolve("high", false); return s.Str("scheme") == Power.Ultimate.ToString() || (g != null && s.Str("scheme") == g.ToString()); }
        public override void WriteLocal(J s) { Guid g = Guid.Parse(s.Str("scheme")); try { Power.Activate(g); } catch (System.ComponentModel.Win32Exception e) { if (e.NativeErrorCode != 5) throw; Privileged.Admin.Call("power.set", J.Of("scheme", g.ToString())); } }
    }

    public static class Catalog
    {
        static RegSetting.V D(string p, string n, int on, int? off, int? missing = null) { return new RegSetting.V { Path = p, Name = n, On = on, Off = off, Missing = missing }; }
        const string CDM = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", GDX = @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

        public static readonly List<Setting> All = new List<Setting> {
            new RegSetting { Id="gamemode", Title="Windows Game Mode", Group="Gaming", Why="Gives the game in front priority on CPU and GPU and holds back Windows Update installs while you play.", Cost="None for most PCs.",
                Values=new[]{ D(@"HKCU\Software\Microsoft\GameBar","AutoGameModeEnabled",1,0,1) } },
            new RegSetting { Id="bgrecord", Title="Turn off always-on background recording", Group="Gaming", Why="'Record what happened' keeps the video encoder running in every game. Turning it off frees encoder time, memory and disk writes.", Cost="You can no longer save the last 30 seconds after the fact. Starting a recording by hand still works.",
                Values=new[]{ D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR","HistoricalCaptureEnabled",0,1,0) } },
            new RegSetting { Id="gamedvr", Title="Turn off Game Bar capture completely", Group="Gaming", Mode="advanced", Preference=true, Why="Removes the capture hook from games entirely. Worth trying if Game Bar causes stutter on your PC.", Cost="Win+Alt+R clips and Game Bar screenshots stop working. OBS, NVIDIA and AMD recorders are not affected.",
                Values=new[]{ D(@"HKCU\System\GameConfigStore","GameDVR_Enabled",0,1,1), D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR","AppCaptureEnabled",0,1,1) } },
            new DirectXSetting { Id="windowedopt", Title="Optimizations for windowed games", Group="Gaming", Key="SwapEffectUpgradeEnable", Why="Moves older DirectX 10/11 games in windowed or borderless mode to the modern flip presentation path, which lowers display latency.", Cost="Rarely, an old game shows glitches. Turn it off for that game.", Blocked=()=>Win.IsWin11?null:"Needs Windows 11." },
            new DirectXSetting { Id="vrr", Title="Variable refresh rate for windowed games", Group="Gaming", Key="VRROptimizeEnable", Mode="advanced", Preference=true, Why="Lets G-SYNC or FreeSync work in some DirectX 11 fullscreen titles that lack support of their own.", Cost="Only useful with a VRR monitor.", Blocked=()=>Win.Build>=18362?null:"Needs Windows 10 version 1903 or later." },
            new RegSetting { Id="hags", Title="Hardware-accelerated GPU scheduling", Group="Gaming", Mode="advanced", Admin=true, Restart=true, Why="Lets the GPU manage its own memory queue. Required for DLSS Frame Generation. Effect on FPS varies by game, usually within a few percent.", Cost="Uses a little more VRAM. Needs a restart.",
                Values=new[]{ D(GDX,"HwSchMode",2,1) }, Blocked=()=>Win.RegInt(GDX,"HwSchMode")!=null?null:"Your graphics driver does not expose this switch." },
            new PowerSetting { Id="powerplan", Title="High performance power plan", Group="Power", Mode="advanced", Preference=true, Why="Keeps the processor from dropping to low clocks between bursts of work.", Cost="More heat and idle power. Not advised for X3D, Intel hybrid or laptop processors." },
            new RegSetting { Id="bgapps", Title="Stop Store apps running in the background", Group="Background", Why="Stops Store apps from updating tiles and syncing while you are not using them.", Cost="Mail, Calendar and similar apps stop notifying until opened.", Preference=true, Mode="advanced", Blocked=()=>Win.IsWin11?"Windows 11 controls this per app instead.":null,
                Values=new[]{ D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications","GlobalUserDisabled",1,0,0) } },
            new RegSetting { Id="consumerapps", Title="Block silently installed promo apps", Group="Background", Why="Stops Windows from downloading suggested apps and games on its own, and hides suggestions in Start and Settings.", Cost="None.",
                Values=new[]{ D(CDM,"SilentInstalledAppsEnabled",0,1,1), D(CDM,"SystemPaneSuggestionsEnabled",0,1,1), D(CDM,"SoftLandingEnabled",0,1,1), D(CDM,"SubscribedContent-338388Enabled",0,1,1), D(CDM,"SubscribedContent-338389Enabled",0,1,1) } },
            new RegSetting { Id="edgeboost", Title="Stop Edge preloading itself", Group="Background", Mode="advanced", Admin=true, Why="Edge keeps processes in memory after sign-in and after you close it. This policy switches that off.", Cost="Edge opens slightly slower and its settings page says 'managed by your organization'.",
                Values=new[]{ D(@"HKLM\SOFTWARE\Policies\Microsoft\Edge","StartupBoostEnabled",0,null), D(@"HKLM\SOFTWARE\Policies\Microsoft\Edge","BackgroundModeEnabled",0,null) } },
            new RegSetting { Id="widgets", Title="Turn off Widgets", Group="Background", Mode="advanced", Admin=true, Restart=true, Preference=true, Why="Widgets runs several browser processes in the background.", Cost="The Widgets board and the taskbar weather disappear.", Blocked=()=>Win.IsWin11?null:"Windows 11 only.",
                Values=new[]{ D(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh","AllowNewsAndInterests",0,null) } },
            new RegSetting { Id="deliveryopt", Title="Stop uploading updates to other PCs", Group="Network", Admin=true, Why="Delivery Optimization can use your upload bandwidth to send Windows updates to other PCs. This limits it to normal downloads.", Cost="None for a single PC. Updates still arrive.",
                Values=new[]{ D(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization","DODownloadMode",0,null) } },
            new RegSetting { Id="transparency", Title="Turn off transparency effects", Group="Visual", Mode="advanced", Preference=true, Broadcast="ImmersiveColorSet", Why="Saves a little GPU time on the desktop. Only noticeable on weak integrated graphics.", Cost="Taskbar and menus become solid.",
                Values=new[]{ D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",0,1,1) } },
            new AnimationSetting { Id="animations", Title="Turn off window animations", Group="Visual", Mode="advanced", Preference=true, Why="Makes a slow PC feel quicker. Does not change FPS in games.", Cost="Windows open and close without motion." },
            new MouseSetting { Id="mouseaccel", Title="Turn off mouse acceleration", Group="Input", Mode="advanced", Preference=true, Why="Makes cursor movement depend only on distance, which many competitive players prefer. Games using raw input ignore it either way.", Cost="Your aim will feel different until you get used to it." },
            new RegSetting { Id="adid", Title="Turn off advertising ID", Group="Privacy", Mode="advanced", Preference=true, Why="Stops apps from using a shared ID to personalise ads. This is for privacy, not speed.", Cost="Ads become less personalised.",
                Values=new[]{ D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo","Enabled",0,1,1) } },
        };
        public static Setting Find(string id) { var s = All.FirstOrDefault(x => x.Id == id); if (s == null) throw new ArgumentException("Unknown setting " + id); return s; }

        internal static void WriteElevated(J a)
        {
            var s = Find(a.Str("id")); if (!s.Admin) throw new InvalidOperationException(s.Id + " does not need administrator rights.");
            s.WriteLocal(a.Obj("state"));
        }
        public static J Describe(Setting s)
        {
            string blocked = s.Blocked(); bool? on = null; if (blocked == null) try { on = s.IsOn(s.Read()); } catch (Exception e) { blocked = e.Message; }
            return J.Of("id", s.Id, "title", s.Title, "group", s.Group, "why", s.Why, "cost", s.Cost, "mode", s.Mode, "admin", s.Admin, "restart", s.Restart, "preference", s.Preference, "on", on, "blocked", blocked);
        }

        /// <summary>Popular tweaks that are left out on purpose, with the reason.</summary>
        public static readonly List<object> Refused = new List<object> {
            J.Of("name","RAM cleaners / emptying the standby list","why","The standby list is cached data that Windows hands over instantly when needed. Clearing it forces slow reloads from disk and causes stutter."),
            J.Of("name","Disabling memory compression or the page file","why","Leads to out-of-memory crashes in modern games. Windows already sizes both on its own."),
            J.Of("name","Registry 'lower ping' tweaks (Nagle, NetworkThrottlingIndex)","why","Most games use UDP, which Nagle does not touch. No registry value shortens the route to the server."),
            J.Of("name","Disabling HPET / forcing timer resolution","why","Modern Windows already uses the fastest stable timer. Forcing another often makes frame pacing worse."),
            J.Of("name","Turning off Spectre/Meltdown fixes, Defender or Windows Update","why","Trades real security for a difference you would struggle to measure on current hardware."),
            J.Of("name","Setting games to 'Realtime' priority","why","Can starve audio, input and network threads, and many anti-cheats block it."),
            J.Of("name","Bulk-disabling services","why","Idle services use almost no CPU. Random lists break printing, Bluetooth, the Store or Xbox sign-in."),
        };
    }
}
