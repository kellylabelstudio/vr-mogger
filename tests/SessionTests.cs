using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Text;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Drawing.Imaging;
using VRMogger;

internal static class SessionTests
{
    private static int passed, failed;
    private static readonly DisplayMode Desktop = new DisplayMode(1920, 1080, 165);
    private static readonly DisplayMode Game = new DisplayMode(1280, 720, 60);
    private sealed class FakeDisplay : IDisplayService
    {
        public Dictionary<string, DisplayMode> Current = new Dictionary<string, DisplayMode> { { "laptop", Desktop }, { "external", new DisplayMode(2560, 1440, 144) } };
        public List<string> Writes = new List<string>();
        public bool FailApply, PartlyApply, FailRestore;
        public IList<DisplayTarget> GetDisplays()
        {
            List<DisplayTarget> result = new List<DisplayTarget>();
            foreach (string id in Current.Keys) result.Add(new DisplayTarget(id, id == "laptop" ? "DISPLAY1" : id == "external" ? "DISPLAY2" : "DISPLAY3", id, id == "laptop"));
            return result;
        }
        public IList<DisplayMode> GetModes(string id)
        { return Current.ContainsKey(id) ? new List<DisplayMode> { Desktop, Game, new DisplayMode(2560, 1440, 144) } : new List<DisplayMode>(); }
        public bool TryGetCurrent(string id, out DisplayMode mode, out string error)
        { error = null; if (Current.TryGetValue(id, out mode)) return true; error = "Monitor disconnected"; return false; }
        public bool TryApply(string id, DisplayMode mode, out string error)
        {
            error = null;
            if (!Current.ContainsKey(id)) { error = "Monitor disconnected"; return false; }
            Writes.Add(id + ":" + mode.Serialize());
            if ((FailApply && mode.Equals(Game)) || (FailRestore && !mode.Equals(Game)))
            { if (PartlyApply) Current[id] = mode; error = "Driver refused mode"; return false; }
            Current[id] = mode; return true;
        }
    }
    private sealed class MemoryRecovery : IRecoveryStore
    {
        public RecoveryRecord Record;
        public bool FailSave, FailClear, FailLoad;
        public int Saves;
        public RecoveryRecord Load() { if (FailLoad) throw new IOException("Corrupt record"); return Record; }
        public void Save(RecoveryRecord value) { if (FailSave) throw new IOException("Disk full"); Saves++; Record = new RecoveryRecord(value.DisplayId, value.OriginalMode, value.RestoreMode); }
        public void Clear() { if (FailClear) throw new IOException("Access denied"); Record = null; }
    }
    private sealed class Fixture
    {
        public FakeDisplay Displays = new FakeDisplay();
        public MemoryRecovery Recovery = new MemoryRecovery();
        public Settings Settings = new Settings { DisplayId = "laptop", GameMode = Game, DownloadArt = false };
        public SessionController Controller;
        public Fixture() { Controller = new SessionController(Displays, Recovery); }
        public void Enter() { Controller.Tick(true, Settings, 0); Assert(Controller.IsActive, "Expected active session"); }
        public void End(long when) { Controller.Tick(false, Settings, when); Controller.Tick(false, Settings, when + Settings.DelaySeconds * 1000L); }
    }
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Equal(object expected, object actual)
    { Assert(object.Equals(expected, actual), "Expected " + expected + ", got " + actual); }
    private static void Test(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Test("Manual and installer launches open the dashboard; sign-in honors the tray choice", delegate {
            foreach (bool tray in new[] { false,true })
            {
                Assert(TrayContext.ShowDashboardAtLaunch(false,false,false,tray),"Hidden manual launch");
                Assert(TrayContext.ShowDashboardAtLaunch(true,false,true,tray),"Hidden first launch");
                Assert(TrayContext.ShowDashboardAtLaunch(false,true,true,tray),"Hidden setup repair");
                Equal(!tray,TrayContext.ShowDashboardAtLaunch(false,false,true,tray));
            }
        });
        Test("Overlapping games use separate monitor journals and independent restore deadlines", MultiMonitor);
        Test("Imported profiles and pins persist while private path overrides stay local", TransferRoundTrip);
        Test("VRChat sends silent UTF-8 title and artist to an isolated local OSC receiver", ChatboxLoopback);
        Test("Steam import matches installed VR entries across libraries without scanning game trees", ScanInstalled);
        Test("Custom game banner and logo load offline for an unlisted game", CustomArt);
        Test("Published release checks skip drafts and compare stable and beta tags numerically", delegate {
            byte[] json = Encoding.UTF8.GetBytes("[{\"tag_name\":\"v1.6.0-beta.10\"},{\"tag_name\":\"v1.7.0\",\"draft\":true},{\"tag_name\":\"v1.6.0-beta.2\"}]");
            Equal("v1.6.0-beta.10",ReleaseCheck.Newest(json,"1.6.0-beta.9")); Equal(null,ReleaseCheck.Newest(json,"1.6.0"));
        });
        Test("Display options filter refresh rates and assign a game monitor from the dashboard", SplitModes);
        Test("Saving on Appearance leaves the modal dashboard open and Custom settings editable", SaveInPlace);
        Test("A test lasts ten seconds and cannot be taken over by a game", delegate {
            Fixture f = new Fixture(); string error;
            Assert(f.Controller.BeginTest("laptop",Game,delegate { return 100; },out error),error);
            Equal(Desktop,f.Recovery.Record.RestoreMode); Equal(10,f.Controller.TestSecondsLeft(100));
            f.Controller.Tick("VRChat.exe",f.Settings,10099); Assert(f.Controller.Testing,"Reverted early");
            f.Controller.Tick("VRChat.exe",f.Settings,10100); Equal(Desktop,f.Displays.Current["laptop"]);
            Assert(!f.Controller.HasSession && f.Recovery.Record == null,"Test journal retained");
        });
        Test("Keep commits only a timely choice; cancel and late keep restore", delegate {
            foreach (int choice in new[] { 0,1,2 })
            {
                Fixture f = new Fixture(); string error;
                Assert(f.Controller.BeginTest("external",Game,delegate { return 0; },out error),error);
                Assert(f.Controller.FinishTest(choice != 0,choice == 2 ? 10000 : 9000,out error),error);
                Equal(choice == 1 ? Game : new DisplayMode(2560,1440,144),f.Displays.Current["external"]);
                Equal(Desktop,f.Displays.Current["laptop"]); Assert(!f.Controller.Testing && !f.Controller.HasSession,"Still in test");
            }
        });
        Test("Trial verifies support, session ownership and recovery before applying", delegate {
            Fixture f = new Fixture(); string error;
            Assert(!f.Controller.BeginTest("laptop",new DisplayMode(777,666,55),delegate { return 0; },out error),"Unlisted mode accepted");
            f.Recovery.FailSave = true; Assert(!f.Controller.BeginTest("laptop",Game,delegate { return 0; },out error),"Missing journal ignored");
            Equal(0,f.Displays.Writes.Count);
            f.Recovery.FailSave = false; f.Controller.Tick(true,f.Settings,11000);
            Assert(!f.Controller.BeginTest("external",Game,delegate { return 12000; },out error),"Trial replaced an active game session");
            Equal("laptop",f.Recovery.Record.DisplayId);
        });
        Test("Test rollback survives unplug and restart; failed keep restores", delegate {
            Fixture f = new Fixture(); string error;
            Assert(f.Controller.BeginTest("laptop",Game,delegate { return 0; },out error),error);
            f.Displays.Current.Remove("laptop"); Assert(!f.Controller.FinishTest(false,10000,out error),"Offline monitor restored");
            SessionController next = new SessionController(f.Displays,f.Recovery);
            Equal(Desktop,next.LoadRecovery().RestoreMode); f.Displays.Current["laptop"] = Game;
            Assert(next.TryRestore(11000,out error),error); Equal(Desktop,f.Displays.Current["laptop"]);
            Assert(next.BeginTest("laptop",Game,delegate { return 12000; },out error),error);
            f.Recovery.FailClear = true; Assert(!next.FinishTest(true,12100,out error),"Unjournaled keep");
            Equal(Desktop,f.Displays.Current["laptop"]); Assert(next.HasSession,"Retry marker lost");
            f.Recovery.FailClear = false; next.Tick(false,f.Settings,22200); Assert(!next.HasSession,"Retry did not clear");
        });
        Test("Visual profiles migrate, round trip, and tolerate unknown names", delegate {
            string dir = TempFolder();
            try {
                SettingsStore store = new SettingsStore(dir);
                Equal(VisualProfile.Balanced,store.Load().Visuals);
                foreach (VisualProfile value in Enum.GetValues(typeof(VisualProfile)))
                { store.Save(new Settings { Visuals = value, DownloadArt = false }); Equal(value,store.Load().Visuals); Assert(!store.Load().DownloadArt,"Profile changed artwork consent"); }
                File.WriteAllText(store.ConfigPath,"VisualProfile=99\n"); Equal(VisualProfile.Balanced,store.Load().Visuals);
            } finally { Directory.Delete(dir,true); }
        });
        Test("Low profile skips the artwork loader; edits and theme switches are preserved", LowProfile);
        Test("Native display test button routes selection and countdown safely reverts", TestDialogFlow);
        Test("Unanswered modal test restores the simulated desktop after ten real seconds", delegate {
            Fixture f = new Fixture(); string error;
            using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
            {
                form.Show(); Application.DoEvents();
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                Func<long> now = delegate { return clock.ElapsedMilliseconds; };
                Assert(f.Controller.BeginTest("laptop",Game,now,out error),error);
                bool keep = form.ConfirmMode(Game,delegate { return f.Controller.TestSecondsLeft(now()); });
                Assert(!keep && now() >= 10000,"Unanswered confirmation ended early");
                Assert(f.Controller.FinishTest(keep,now(),out error),error);
                Equal(Desktop,f.Displays.Current["laptop"]); Equal(2,f.Displays.Writes.Count);
            }
        });
        Test("Low transitions finish immediately and visible transitions stop updating", delegate {
            using (InterfaceMotion animation = new InterfaceMotion())
            {
                int calls = 0; float progress = 0;
                Action<float> frame = delegate(float t) { progress = t; calls++; };
                animation.Play(VisualProfile.Low,frame); Equal(1,calls); Equal(1f,progress);
                animation.Play(VisualProfile.High,frame);
                WaitFor(delegate { return progress == 1; }); int finished = calls;
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 180) { Application.DoEvents(); Thread.Sleep(10); }
                Equal(finished,calls);
            }
        });
        Test("Idle never changes a display", delegate { Fixture f = new Fixture(); f.Controller.Tick(false, f.Settings, 0); Equal(0, f.Displays.Writes.Count); });
        Test("Selected external monitor only", delegate {
            Fixture f = new Fixture(); f.Settings.DisplayId = "external"; f.Enter();
            Equal(Desktop, f.Displays.Current["laptop"]); Equal(Game, f.Displays.Current["external"]);
            f.End(2000); Equal(new DisplayMode(2560, 1440, 144), f.Displays.Current["external"]);
        });
        Test("Capture actual mode at every session", delegate {
            Fixture f = new Fixture(); f.Enter(); f.End(2000);
            DisplayMode changed = new DisplayMode(1600, 900, 75); f.Displays.Current["laptop"] = changed;
            f.Controller.Tick(true, f.Settings, 30000); f.End(32000); Equal(changed, f.Displays.Current["laptop"]);
        });
        Test("Delay is respected", delegate {
            Fixture f = new Fixture(); f.Enter(); f.Controller.Tick(false, f.Settings, 2000);
            f.Controller.Tick(false, f.Settings, 11999); Assert(f.Controller.IsActive, "Restored too early");
            f.Controller.Tick(false, f.Settings, 12000); Assert(!f.Controller.HasSession, "Did not restore"); Equal(Desktop, f.Displays.Current["laptop"]);
        });
        Test("Zero restore delay", delegate { Fixture f = new Fixture(); f.Settings.DelaySeconds = 0; f.Enter(); f.Controller.Tick(false, f.Settings, 100); Assert(!f.Controller.HasSession, "Zero delay did not restore"); });
        Test("A new game can switch immediately after clean restore", delegate { Fixture f = new Fixture(); f.Enter(); f.End(2000); f.Controller.Tick(true, f.Settings, 12001); Assert(f.Controller.IsActive, "A clean restore must not apply the failure retry delay"); });
        Test("Game restarts during delay", delegate {
            Fixture f = new Fixture(); f.Enter(); f.Controller.Tick(false, f.Settings, 2000); f.Controller.Tick(true, f.Settings, 8000);
            f.Controller.Tick(true, f.Settings, 15000); Equal(1, f.Recovery.Saves); Assert(f.Controller.IsActive, "Session should still be active");
            f.End(16000); Equal(Desktop, f.Displays.Current["laptop"]);
        });
        Test("Another trigger keeps session active", delegate { Fixture f = new Fixture(); f.Enter(); f.Controller.Tick(true, f.Settings, 30000); Equal(1, f.Displays.Writes.Count); Assert(f.Controller.IsActive, "Another matching game should keep the mode"); });
        Test("Restore normal exit immediately", delegate { Fixture f = new Fixture(); f.Enter(); string e; Assert(f.Controller.TryRestore(1, out e), e); Equal(Desktop, f.Displays.Current["laptop"]); Assert(f.Recovery.Record == null, "Recovery not cleared"); });
        Test("Custom desktop preset is preserved", delegate { Fixture f = new Fixture(); f.Settings.RestoreCapturedMode = false; f.Settings.DesktopMode = new DisplayMode(2560, 1440, 144); f.Enter(); f.End(100); Equal(f.Settings.DesktopMode, f.Displays.Current["laptop"]); });
        Test("Unavailable custom restore mode blocks entry", delegate { Fixture f = new Fixture(); f.Settings.RestoreCapturedMode = false; f.Settings.DesktopMode = new DisplayMode(999, 777, 89); f.Controller.Tick(true, f.Settings, 0); Equal(0, f.Displays.Writes.Count); Assert(!f.Controller.IsActive, "Unsupported restore preset must not enter"); });
        Test("Settings changes cannot lose active session target", delegate { Fixture f = new Fixture(); f.Enter(); f.Settings.DisplayId = "external"; f.End(100); Equal(Desktop, f.Displays.Current["laptop"]); Equal(new DisplayMode(2560, 1440, 144), f.Displays.Current["external"]); });
        Test("Recovery must be saved before a mode change", delegate { Fixture f = new Fixture(); f.Recovery.FailSave = true; f.Controller.Tick(true, f.Settings, 0); Equal(0, f.Displays.Writes.Count); Assert(!f.Controller.HasSession, "Failed persistence should not own a session"); });
        Test("Failed apply does not mark active or retry tightly", delegate { Fixture f = new Fixture(); f.Displays.FailApply = true; f.Controller.Tick(true, f.Settings, 0); Assert(!f.Controller.IsActive, "Failed switch marked active"); Equal(Desktop, f.Displays.Current["laptop"]); f.Controller.Tick(true, f.Settings, 2000); Equal(1, f.Displays.Writes.Count); f.Controller.Tick(true, f.Settings, 10000); Equal(2, f.Displays.Writes.Count); });
        Test("Partly applied failed change rolls back", delegate { Fixture f = new Fixture(); f.Displays.FailApply = true; f.Displays.PartlyApply = true; f.Controller.Tick(true, f.Settings, 0); Equal(Desktop, f.Displays.Current["laptop"]); Assert(!f.Controller.HasSession, "Partial change not rolled back"); });
        Test("Failed restore retains snapshot and retries", delegate { Fixture f = new Fixture(); f.Enter(); f.Displays.FailRestore = true; f.End(2000); Assert(f.Controller.HasSession && f.Recovery.Record != null, "Restore failure lost recovery"); f.Displays.FailRestore = false; f.Controller.Tick(false, f.Settings, 22000); Equal(Desktop, f.Displays.Current["laptop"]); Assert(!f.Controller.HasSession, "Restore retry did not finish"); });
        Test("Unplugged monitor never falls back to primary", delegate {
            Fixture f = new Fixture(); f.Settings.DisplayId = "external"; f.Enter(); f.Displays.Current.Remove("external"); f.End(2000);
            Assert(f.Controller.HasSession, "Must retain disconnected monitor's snapshot"); Equal(Desktop, f.Displays.Current["laptop"]);
            f.Displays.Current["external"] = Game; f.Controller.Tick(false, f.Settings, 22000);
            Equal(new DisplayMode(2560, 1440, 144), f.Displays.Current["external"]);
        });
        Test("Missing selected monitor cannot change another", delegate { Fixture f = new Fixture(); f.Settings.DisplayId = "missing"; f.Controller.Tick(true, f.Settings, 0); Equal(0, f.Displays.Writes.Count); });
        Test("Manual restoration suppresses current game", delegate { Fixture f = new Fixture(); f.Enter(); string e; Assert(f.Controller.ManualRestore(100, out e), e); f.Controller.Tick(true, f.Settings, 20000); Equal(Desktop, f.Displays.Current["laptop"]); f.Controller.Tick(false, f.Settings, 22000); f.Controller.Tick(true, f.Settings, 24000); Assert(f.Controller.IsActive, "New game should trigger after all previous games close"); });
        Test("Manual Mog Mode holds without a game", delegate { Fixture f = new Fixture(); string e; Assert(f.Controller.TryEnter(f.Settings, true, 0, out e), e); f.Controller.Tick(false, f.Settings, 50000); Assert(f.Controller.IsActive, "Manual mode must hold"); Assert(f.Controller.ManualRestore(50001, out e), e); Equal(Desktop, f.Displays.Current["laptop"]); });
        Test("Pausing restores and resuming can re-enter", delegate { Fixture f = new Fixture(); f.Enter(); string e; Assert(f.Controller.SetPaused(true, 100, out e), e); f.Controller.Tick(true, f.Settings, 20000); Equal(Desktop, f.Displays.Current["laptop"]); f.Controller.SetPaused(false, 21000, out e); f.Controller.Tick(true, f.Settings, 22000); Assert(f.Controller.IsActive, "Resume did not re-enter"); });
        Test("Recovery from another instance preserves original", delegate { Fixture f = new Fixture(); f.Enter(); SessionController restarted = new SessionController(f.Displays, f.Recovery); Assert(restarted.LoadRecovery() != null, "Missing crash marker"); string e; Assert(restarted.TryRestore(0, out e), e); Equal(Desktop, f.Displays.Current["laptop"]); });
        Test("Declining recovery keeps current display", delegate { Fixture f = new Fixture(); f.Enter(); SessionController restarted = new SessionController(f.Displays, f.Recovery); restarted.LoadRecovery(); string e; Assert(restarted.DiscardRecovery(out e), e); Equal(Game, f.Displays.Current["laptop"]); Equal(1, f.Displays.Writes.Count); });
        Test("Corrupt recovery blocks changes until discarded", delegate { Fixture f = new Fixture(); f.Recovery.FailLoad = true; try { f.Controller.LoadRecovery(); } catch (IOException) { } f.Controller.Tick(true, f.Settings, 0); Equal(0, f.Displays.Writes.Count); string e; Assert(f.Controller.DiscardRecovery(out e), e); f.Controller.Tick(true, f.Settings, 1); Assert(f.Controller.IsActive, "Did not unblock"); });
        Test("A repaired recovery file can unblock restoration", delegate { Fixture f = new Fixture(); f.Enter(); SessionController restarted = new SessionController(f.Displays, f.Recovery); f.Recovery.FailLoad = true; try { restarted.LoadRecovery(); } catch (IOException) { } f.Recovery.FailLoad = false; restarted.LoadRecovery(); string e; Assert(restarted.TryRestore(100, out e), e); Assert(!restarted.RecoveryNeedsAttention, "Successful recovery stayed blocked"); Equal(Desktop, f.Displays.Current["laptop"]); });
        Test("Failed recovery discard blocks automatic restoration", delegate { Fixture f = new Fixture(); f.Enter(); SessionController restarted = new SessionController(f.Displays, f.Recovery); restarted.LoadRecovery(); f.Recovery.FailClear = true; string e; Assert(!restarted.DiscardRecovery(out e), "Expected failed discard"); restarted.Tick(false, f.Settings, 40000); Equal(Game, f.Displays.Current["laptop"]); });
        Test("Failed cleanup cannot forget restoration", delegate { Fixture f = new Fixture(); f.Enter(); f.Recovery.FailClear = true; f.End(2000); Assert(f.Controller.HasSession, "Recovery should remain pending"); int writes = f.Displays.Writes.Count; f.Recovery.FailClear = false; f.Controller.Tick(false, f.Settings, 22000); Equal(writes, f.Displays.Writes.Count); Assert(!f.Controller.HasSession, "Cleanup retry failed"); });
        Test("A named trigger uses its own mode until the session ends", delegate {
            Fixture f = new Fixture();
            DisplayMode custom = new DisplayMode(2560, 1440, 144);
            f.Settings.GameOverrides["VRChat.exe"] = custom;
            f.Controller.Tick("vrchat.exe", f.Settings, 0);
            Equal(custom, f.Displays.Current["laptop"]);
            f.Controller.Tick("Beat Saber.exe", f.Settings, 2000);
            f.Controller.Tick((string)null, f.Settings, 4000);
            f.Controller.Tick("Beat Saber.exe", f.Settings, 6000);
            Equal(1, f.Displays.Writes.Count); Equal(custom, f.Displays.Current["laptop"]);
            f.End(8000); Equal(Desktop, f.Displays.Current["laptop"]);
            f.Controller.Tick("Beat Saber.exe", f.Settings, 20000); Equal(Game, f.Displays.Current["laptop"]);
        });
        Test("Named triggers respect list order and SteamVR gating", delegate {
            Settings s = new Settings(); s.Triggers.Add("Beat Saber.exe"); s.Triggers.Add("VRChat.exe");
            HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "VRCHAT", "Beat Saber" };
            Equal("Beat Saber.exe", s.FindRunningTrigger(running)); s.SteamVROnly = true; Equal(null, s.FindRunningTrigger(running));
            running.Add("vrcompositor"); Equal("Beat Saber.exe", s.FindRunningTrigger(running));
            running.Remove("Beat Saber"); Equal("VRChat.exe", s.FindRunningTrigger(running));
        });
        Test("Manual entry uses default with overrides configured", delegate {
            Fixture f = new Fixture(); f.Settings.GameOverrides["VRChat.exe"] = Desktop;
            string error; Assert(f.Controller.TryEnter(f.Settings, true, 0, out error), error); Equal(Game, f.Displays.Current["laptop"]);
        });
        Test("An active session retains its original delay", delegate {
            Fixture f = new Fixture(); f.Enter(); f.Settings.DelaySeconds = 0;
            f.Controller.Tick(false, f.Settings, 5000); Assert(f.Controller.IsActive, "Restored too early");
            f.Controller.Tick(false, f.Settings, 15000); Equal(Desktop, f.Displays.Current["laptop"]);
        });
        Test("Theme and named overrides persist independently of copied settings", delegate {
            string folder = TempFolder();
            try {
                SettingsStore store = new SettingsStore(folder);
                Settings s = new Settings { LightTheme = true };
                s.Triggers.Add("VR=雪.exe"); s.Triggers.Add("Beat Saber.exe");
                s.GameOverrides["VR=雪.exe"] = Desktop; s.Copy().GameOverrides.Clear(); store.Save(s);
                Settings loaded = store.Load(); Assert(loaded.LightTheme, "Theme lost"); Equal(Desktop, loaded.ModeFor("vr=雪.exe"));
                Equal(loaded.GameMode, loaded.ModeFor("Beat Saber.exe"));
                loaded.Triggers.RemoveAt(0); store.Save(loaded); Equal(0, store.Load().GameOverrides.Count);
            } finally { Directory.Delete(folder, true); }
        });
        Test("Legacy settings migrate with deduplicated processes", LegacyConfig);
        Test("Settings and recovery round trip", StorageRoundTrip);
        Test("Invalid persisted settings are reported", InvalidConfig);
        Test("Recovery parse errors are reported", InvalidRecovery);
        Test("Unicode Win32 struct sizes", delegate { Equal(220, NativeDisplayService.DevModeSize); Equal(840, NativeDisplayService.DisplayDeviceSize); });
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            Test("Read-only Windows display probe", delegate { NativeDisplayService d = new NativeDisplayService(); foreach (DisplayTarget t in d.GetDisplays()) { DisplayMode m; string e; Assert(d.TryGetCurrent(t.Id, out m, out e), e); Assert(d.GetModes(t.Id).Contains(m), "Current mode missing from supported list"); } });
        else Console.WriteLine("SKIP Read-only Windows display probe (requires Windows)");
        Test("First launch prepares two games and never writes a display", delegate {
            Fixture f = new Fixture(); Settings first = new Settings();
            Assert(FirstLaunch.Configure(first, f.Displays), "Auto-setup failed"); Equal("laptop", first.DisplayId);
            Equal(Desktop, first.DesktopMode); Equal(Game, first.GameMode); Equal(2, first.Triggers.Count); Equal(0, f.Displays.Writes.Count);
            Settings fallback = new Settings { GameMode = new DisplayMode(222, 222, 45) };
            Assert(FirstLaunch.Configure(fallback, f.Displays), "Fallback failed"); Equal(Desktop, fallback.GameMode);
            f.Displays.Current.Clear(); Assert(!FirstLaunch.Configure(new Settings(), f.Displays), "Configured a missing monitor");
        });
        Test("Arbitrary RGB, Steam identity and offline preference round trip", delegate {
            string dir = TempFolder();
            try
            {
                Settings s = new Settings { AccentRgb = 0x102abc, DownloadArt = false }; s.Triggers.Add("launch.exe");
                s.SteamIds["launch.exe"] = 123; s.GameTitles["launch.exe"] = "A = 雪";
                SettingsStore store = new SettingsStore(dir); store.Save(s); Settings read = store.Load();
                Equal(s.AccentRgb, read.AccentRgb); Equal(false, read.DownloadArt);
                Equal("A = 雪", SteamGame.ForTrigger("LAUNCH.exe", read).Title);
                read.Copy().SteamIds.Clear(); Equal(123, read.SteamIds["launch.exe"]);
            } finally { Directory.Delete(dir, true); }
        });
        Test("Steam search accepts only an unambiguous exact title", delegate {
            string docs = "{\"items\":[{\"id\":9,\"name\":\"Game demo\"},{\"id\":7,\"name\":\"Game!\"}]}";
            Equal(7, ArtworkStore.ExactResult("game", Encoding.UTF8.GetBytes(docs)).Id);
            Assert(ArtworkStore.ExactResult("unrelated", Encoding.UTF8.GetBytes(docs)) == null, "Selected wrong game");
            Assert(ArtworkStore.ExactResult("game", Encoding.UTF8.GetBytes(docs.Replace("Game demo","GAME"))) == null, "Ambiguous result used");
        });
        Test("Steam manifest maps an executable and exact installed title", ManifestMatch);
        Test("Hashed local artwork is bounded and skips network and disk writes", LocalArtwork);
        Test("Remote art cache supports an offline revisit and enforces its budget", CachedArtwork);
        Test("One-click accent samples solid and grayscale artwork", delegate {
            using (Bitmap b = new Bitmap(30,20))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(100,200,100)); Equal(Color.FromArgb(100,200,100).ToArgb(),Accent.FromArtwork(b).ToArgb());
                g.Clear(Color.Black); Color neutral = Accent.FromArtwork(b); Equal(neutral.R,neutral.B);
            }
        });
        Test("Decorative artwork handles corrupt and oversized images", delegate {
            byte[] invalid = new byte[32]; invalid[0] = 137; invalid[1] = 80; invalid[16] = 127; invalid[20] = 127;
            using (MemoryStream stream = new MemoryStream(invalid)) Assert(ArtworkStore.Thumbnail(stream, false) == null, "Oversized input accepted");
            using (MemoryStream stream = new MemoryStream(new byte[10])) Assert(ArtworkStore.Thumbnail(stream, true) == null, "Truncated input accepted");
        });
        Test("Artwork cancels on navigation and cannot replace a newer selection", ArtworkCancellation);
        Test("First dashboard offers the welcome once, independently of settings and recovery files", WelcomePersistence);
        Test("Status reflects monitor availability, setup, paused automation and a failed game check", Readiness);
        Test("Status distinguishes an active mode, a normal delay and a failed restore", SessionStates);
        Test("Status text survives theme and accent changes, with readable colors in both palettes", StatusPalette);
        Test("Accent presets expose names, respond to keyboard selection and preserve a custom RGB", AccentPresets);
        Test("Accent grid reflows without hiding or overlapping rectangular color targets", AccentLayout);
        Test("First-run tour skips or finishes without saving or switching", Tour);
        Test("Process name prefilter includes SteamVR, media, mixed case and Unicode", delegate {
            Settings s = new Settings(); s.Triggers.Add("Beat Saber.exe");
            GameWatcher.ProcessScan scan = new GameWatcher.ProcessScan(s);
            Assert(scan.MayMatch('b') && scan.MayMatch('B') && !scan.MayMatch('x'),"ASCII prefilter");
            Assert(!scan.MayMatch('V'),"Unwanted VR checks");
            s.ShareMedia = true; Assert(new GameWatcher.ProcessScan(s).MayMatch('v'),"Media missing");
            s.ShareMedia = false; s.SteamVROnly = true;
            Assert(new GameWatcher.ProcessScan(s).MayMatch('V'),"SteamVR missing");
            s.Triggers.Add("遊戲.exe"); scan = new GameWatcher.ProcessScan(s);
            Assert(scan.MayMatch('遊') && scan.MayMatch('B'),"Lost non-ASCII title");
        });
        Test("The preview preserves pixel area and aspect ratio in both directions", delegate {
            RectangleF box = new RectangleF(20,40,300,150);
            RectangleF a = DisplayDiagram.Fit(Desktop,Game,box), b = DisplayDiagram.Fit(Game,Desktop,box);
            Assert(box.Contains(a) && a.Contains(b),"Unexpected preview bounds");
            Assert(Math.Abs(b.Width*b.Height/(a.Width*a.Height)-4.0/9) < .0001,"Incorrect pixel ratio");
            DisplayMode portrait = new DisplayMode(1080,1920,60);
            RectangleF rotated = DisplayDiagram.Fit(portrait,Desktop,box);
            Assert(box.Contains(rotated) && Math.Abs(rotated.Width/rotated.Height-9.0/16)<.0001,"Portrait stretched");
            Assert(DisplayDiagram.Fit(null,Desktop,box).IsEmpty,"Missing display drew a frame");
        });
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            Test("Windows game handle skips repeated process snapshots", delegate {
                using (GameWatcher watcher = new GameWatcher())
                {
                    string exe = Path.GetFileName(Application.ExecutablePath); Settings s = new Settings(); s.Triggers.Add(exe);
                    GameWatcher.ProcessScan scan = new GameWatcher.ProcessScan(s);
                    Equal(exe,watcher.Match(s,false,scan));
                    Assert(scan.NamesDecoded >= 1,"No executable was decoded");
                    scan.BeginPoll(); Equal(exe,watcher.Match(s,true,scan)); Equal(1,scan.SnapshotCount);
                }
            });
            Test("Two monitor watchers and media share one process snapshot per idle poll", delegate {
                string dir = TempFolder(); Fixture f = new Fixture();
                Settings s = f.Settings;
                s.Triggers.Add("Absent-game-17425.exe"); s.Triggers.Add("Absent-game-14725.exe");
                s.GameDisplays[s.Triggers[1]] = "external"; s.ShareMedia = true;
                Settings chat = new Settings(); chat.Triggers.Add("VRChat.exe");
                try
                {
                    using (MonitorSessions fleet = new MonitorSessions(f.Displays,dir))
                    using (GameWatcher media = new GameWatcher())
                    {
                        fleet.Configure(s);
                        Equal(2,fleet.Slots.Count());
                        fleet.Poll(false,0); Equal(0,fleet.Scan.SnapshotCount);
                        for (int i = 1; i <= 12; i++)
                        {
                            Equal(null,fleet.Poll(true,i*5000));
                            media.Match(chat,false,fleet.Scan);
                            Equal(i,fleet.Scan.SnapshotCount);
                        }
                        Equal(0,f.Displays.Writes.Count);
                        Console.WriteLine("12 idle polls, two monitors and media: " + fleet.Scan.SnapshotCount + " snapshots");
                    }
                }
                finally { Directory.Delete(dir,true); }
            });
            Test("Idle VRChat and Beat Saber filter skips unrelated Windows process names",delegate {
                Settings s = new Settings(); s.Triggers.Add("VRChat.exe"); s.Triggers.Add("Beat Saber.exe");
                GameWatcher.ProcessScan scan = new GameWatcher.ProcessScan(s);
                using (GameWatcher watcher = new GameWatcher())
                {
                    for (int i=0;i<12;i++) { scan.BeginPoll(); watcher.Match(s,false,scan); }
                    Equal(12,scan.SnapshotCount);
                    Assert(scan.EntriesVisited > scan.NamesDecoded,"Expected to skip unrelated Windows process names");
                    Console.WriteLine("Default profile, 12 idle polls: " + scan.NamesDecoded + " of " + scan.EntriesVisited + " names decoded");
                }
            });
            Test("Shared snapshot keeps trigger ordering, SteamVR gating and media independent", delegate {
                string exe = Path.GetFileName(Application.ExecutablePath);
                Settings s = new Settings(); s.Triggers.Add(exe.ToUpperInvariant()); s.Triggers.Add("explorer.exe");
                Settings media = new Settings(); media.Triggers.Add(exe);
                GameWatcher.ProcessScan scan = new GameWatcher.ProcessScan(s);
                using (GameWatcher a = new GameWatcher())
                using (GameWatcher b = new GameWatcher())
                {
                    Equal(s.Triggers[0],a.Match(s,false,scan));
                    s.SteamVROnly = true;
                    Equal(null,a.Match(s,false,scan));
                    Equal(exe,b.Match(media,false,scan));
                    Equal(1,scan.SnapshotCount);
                }
            });
        }
        else Console.WriteLine("SKIP Windows process-handle probe (requires Windows)");
        Test("1.3 settings and unfinished session load without rewriting either file", ExistingFiles);
        Test("Custom restoration fields follow the switch and preserve the chosen mode", delegate {
            Fixture f = new Fixture(); f.Settings.DesktopMode = new DisplayMode(2560,1440,144);
            using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
            {
                form.Show(); ButtonNamed(form,"PagePreferences").PerformClick();
                CheckBox capture = (CheckBox)form.Controls.Find("RestoreCaptured",true)[0];
                ModePicker picker = (ModePicker)form.Controls.Find("Custom desktop mode",true)[0];
                Assert(!picker.Visible,"Custom mode shown while automatic restoration is selected");
                capture.Checked = false; Assert(picker.Visible,"Custom mode unavailable");
                Equal(f.Settings.DesktopMode,picker.SelectedMode);
                capture.Checked = true; Assert(!picker.Visible,"Inactive controls still visible");
                capture.Checked = false; Equal(f.Settings.DesktopMode,picker.SelectedMode); Equal(0,f.Displays.Writes.Count);
            }
        });
        Test("Refresh choices follow supported resolutions, including inherited and empty modes", delegate {
            using (ModePicker picker = new ModePicker("Profile",true))
            {
                var fast = new DisplayMode(1280,720,144);
                ComboBox rate = (ComboBox)picker.Controls.Find("Profile refresh rate",true)[0];
                ComboBox resolution = (ComboBox)picker.Controls.Find("Profile resolution",true)[0];
                picker.SetModes(new[]{fast,Desktop,Game,Game},null);
                Equal(null,picker.SelectedMode); Assert(!rate.Enabled,"Auto exposed a manual rate");
                resolution.SelectedIndex = 1; Equal(2,rate.Items.Count); Equal(Game,picker.SelectedMode);
                rate.SelectedIndex = 1; Equal(fast,picker.SelectedMode);
                picker.SetModes(new[]{Desktop},Desktop); Equal(1,rate.Items.Count); Equal(Desktop,picker.SelectedMode);
                picker.SetModes(new DisplayMode[0],null); Equal(null,picker.SelectedMode); Equal(1,resolution.Items.Count);
            }
        });
        Test("Studio illustration stays off in Low and is released when the dashboard changes page",delegate {
            Fixture f = new Fixture(); f.Settings.Visuals = VisualProfile.High; f.Settings.Triggers.Add("VRChat.exe");
            using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
            {
                form.Show(); Application.DoEvents();
                ModePreview hero = (ModePreview)form.Controls.Find("ModePreview",true)[0];
                Assert(hero.HasStudio,"High did not load the embedded illustration");
                ButtonNamed(form,"PageAppearance").PerformClick(); Assert(!hero.HasStudio,"Hidden page retained illustration");
                ComboBox profiles = (ComboBox)form.Controls.Find("Visual profile",true)[0];
                profiles.SelectedIndex = (int)VisualProfile.Low;
                ButtonNamed(form,"PageDisplay").PerformClick();
                Assert(!hero.HasStudio && !hero.HasHero,"Low decoded artwork");
            }
        });
        if (Environment.OSVersion.Platform == PlatformID.Win32NT && !SystemInformation.HighContrast)
            Test("Integrated frame supports resizing, drag, zoom, restore and close",delegate {
                Fixture f = new Fixture();
                using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
                {
                    form.Show(); Application.DoEvents();
                    Console.WriteLine("Dashboard typeface: " + form.Font.Name);
                    Equal(13,form.FrameHit(new Point(1,1)));
                    Equal(2,form.FrameHit(new Point(40,30)));
                    Button zoom = ButtonNamed(form,"WindowMaximize");
                    Equal(1,form.FrameHit(form.PointToClient(zoom.PointToScreen(new Point(12,12)))));
                    zoom.PerformClick(); Application.DoEvents(); Equal(FormWindowState.Maximized,form.WindowState);
                    zoom.PerformClick(); Application.DoEvents(); Equal(FormWindowState.Normal,form.WindowState);
                    ButtonNamed(form,"WindowMinimize").PerformClick(); Application.DoEvents(); Equal(FormWindowState.Minimized,form.WindowState);
                    form.WindowState = FormWindowState.Normal; Application.DoEvents();
                    ButtonNamed(form,"WindowClosewindow").PerformClick(); Application.DoEvents(); Assert(!form.Visible,"Close left the form visible");
                }
            });
        foreach (VisualProfile profile in Enum.GetValues(typeof(VisualProfile)))
            Test(profile + " uses the native frame and settles at idle", delegate { DashboardIdle(profile); });
        Test("Windows path layout and retained desktop paths", DisplayLayout);
        Test("Only opted-in extra displays disconnect and restore on last exit", ExtraSessions);
        Test("Trial modes and pinned targets never turn off their own display", ExtraTests);
        Test("Refused secondary switch rolls back and failed restore keeps recovery", ExtraRecovery);
        Test("Interrupted display session waits for an explicit recovery answer", ExtraRestart);
        Test("Secondary screens are local, opt-in and hidden on a single display", ExtraSettings);
        Test("Settings window layout and screenshot", UiScreenshot);
        Test("Mog Mode switch follows live sessions without saving or replacing edits", MasterSwitchFlow);
        Test("Master switch restores every target, handles failure and respects test mode", MasterSessions);
        Test("Window commands, status and page header occupy separate rows above the slim footer", DashboardRows);
        Test("Game fields and action buttons have clear gaps on wide and narrow layouts", FieldSpacing);
        Test("Dashboard reflows across sizes and keeps the credit and actions visible", ResponsiveDashboard);
        Test("Dashboard preview, quick-add, override, theme and save", DashboardEdits);
        Test("Dashboard cancel leaves saved settings untouched", DashboardCancel);
        Test("Disconnected display disables Save and Compare", delegate {
            Fixture f = new Fixture(); f.Displays.Current.Remove("laptop");
            using (SettingsForm form = new SettingsForm(f.Settings, f.Displays, delegate(Settings value) { return null; }, SystemIcons.Application))
            {
                form.Show(); Application.DoEvents();
                Assert(!ButtonNamed(form, "Save").Enabled && !ButtonNamed(form, "CompareMode").Enabled, "Missing monitor was editable");
                Equal(0, f.Displays.Writes.Count); form.Close();
            }
        });
        Console.WriteLine("\n" + passed + " passed; " + failed + " failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void WaitFor(Func<bool> ready)
    {
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && clock.ElapsedMilliseconds < 3500) { Application.DoEvents(); Thread.Sleep(10); }
        Assert(ready(), "Timed out waiting for dashboard state");
    }
    private static byte[] Picture(int width, int height, ImageFormat format)
    {
        using (Bitmap b = new Bitmap(width, height))
        using (MemoryStream stream = new MemoryStream())
        { using (Graphics g = Graphics.FromImage(b)) g.Clear(Color.CornflowerBlue); b.Save(stream, format); return stream.ToArray(); }
    }
    private static void ManifestMatch()
    {
        string dir = TempFolder();
        try
        {
            string apps = Path.Combine(dir, "steamapps"), gameDir = Path.Combine(apps, "common", "Any Folder", "Binaries");
            Directory.CreateDirectory(gameDir);
            File.WriteAllText(Path.Combine(apps, "appmanifest_42.acf"), "\"appid\" \"42\"\n\"name\" \"Sample Game\"\n\"installdir\" \"Any Folder\"");
            Equal("Sample Game", SteamGame.FromExecutable(Path.Combine(gameDir,"shipping.exe")).Title);
            Equal(42, SteamGame.FromInstalledTitle(dir, "SampleGame", CancellationToken.None).Id);
        } finally { Directory.Delete(dir, true); }
    }
    private static void LocalArtwork()
    {
        string dir = TempFolder();
        try
        {
            string cache = Path.Combine(dir,"art"), folder = Path.Combine(dir,"appcache","librarycache","42","abc123");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder,"library_hero.jpg"), Picture(1920,620,ImageFormat.Jpeg));
            File.WriteAllBytes(Path.Combine(folder,"logo.png"), Picture(800,300,ImageFormat.Png));
            ArtworkStore store = new ArtworkStore(dir,cache,delegate { throw new Exception("Unexpected network access"); });
            using (GameArtwork art = store.Load(new SteamGame(42,"Example"),true,CancellationToken.None))
            { Equal(960,art.Hero.Width); Equal(310,art.Hero.Height); Assert(art.Logo.Width <= 240 && art.Logo.Height <= 88,"Logo bounds"); }
            Assert(!Directory.Exists(cache), "Local artwork was copied to disk");
        } finally { Directory.Delete(dir,true); }
    }
    private static void CachedArtwork()
    {
        string dir = TempFolder();
        try
        {
            string cache = Path.Combine(dir,"art"); Directory.CreateDirectory(cache);
            File.WriteAllBytes(Path.Combine(cache,"99.vra"), new byte[ArtworkStore.CacheBudget]);
            int requests = 0;
            ArtworkStore store = new ArtworkStore("",cache,delegate(string url,int limit,CancellationToken token) {
                requests++;
                if (url.Contains("steampowered.com")) return null;
                return url.EndsWith(".png") ? Picture(500,240,ImageFormat.Png) : Picture(1000,500,ImageFormat.Jpeg);
            });
            using (GameArtwork art = store.Load(new SteamGame(42,"Sample"),true,CancellationToken.None)) Assert(art.Hero != null && art.Logo != null,"Fetch failed");
            Equal(3, requests); Assert(!File.Exists(Path.Combine(cache,"99.vra")), "Old artwork was not evicted");
            using (GameArtwork art = store.Load(new SteamGame(42,"Sample"),false,CancellationToken.None)) Assert(art.Hero != null && art.Logo != null,"Offline cache failed");
            Equal(3, requests); File.WriteAllBytes(Path.Combine(cache,"42.vra"),new byte[25]);
            using (GameArtwork art = store.Load(new SteamGame(42,"Sample"),false,CancellationToken.None)) Assert(art.Hero == null,"Bad cache accepted");
        } finally { Directory.Delete(dir,true); }
    }
    private static void ArtworkCancellation()
    {
        Fixture f = new Fixture(); f.Settings.DownloadArt = true; f.Settings.Triggers.Add("VRChat.exe"); f.Settings.Triggers.Add("Beat Saber.exe");
        string dir = TempFolder();
        using (ManualResetEventSlim started = new ManualResetEventSlim())
        using (ManualResetEventSlim stopped = new ManualResetEventSlim())
        try
        {
            ArtworkStore store = new ArtworkStore("",dir,delegate(string url,int limit,CancellationToken token) {
                if (url.Contains("steampowered.com")) return null;
                if (url.Contains("/438100/"))
                { started.Set(); token.WaitHandle.WaitOne(3000); stopped.Set(); token.ThrowIfCancellationRequested(); }
                return Picture(32,24,url.EndsWith(".png") ? ImageFormat.Png : ImageFormat.Jpeg);
            });
            using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application,false,null,"",dir,store))
            {
                form.Show(); WaitFor(delegate { return started.IsSet; });
                ((ComboBox)form.Controls.Find("Preview game",true)[0]).SelectedIndex = 1;
                ModePreview hero = (ModePreview)form.Controls.Find("ModePreview",true)[0];
                WaitFor(delegate { return stopped.IsSet && hero.HasHero && hero.HasLogo; });
                Assert(hero.AccessibleName.StartsWith("Beat Saber"), "Stale result replaced selected game");
                Assert(hero.ShowingArtwork,"Game artwork was hidden");
                ButtonNamed(form,"CompareMode").PerformClick();
                Assert(!hero.ShowingArtwork && hero.HasHero && hero.HasLogo,"Desktop comparison should replace artwork without reloading it");
                ButtonNamed(form,"CompareMode").PerformClick();
                Assert(hero.ShowingArtwork,"Comparison lost the selected game artwork");
                ButtonNamed(form,"PageGames").PerformClick(); Assert(!hero.HasHero && !hero.HasLogo,"Hidden page retained images"); form.Close();
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void WelcomePersistence()
    {
        string dir = TempFolder();
        try {
            SettingsStore store = new SettingsStore(dir); store.Save(new Settings()); string original = File.ReadAllText(store.ConfigPath);
            Assert(FirstLaunch.ShouldOfferWelcome(dir),"Existing settings incorrectly suppressed the redesigned welcome");
            FirstLaunch.RememberWelcome(dir); FirstLaunch.RememberWelcome(dir);
            Assert(!FirstLaunch.ShouldOfferWelcome(dir),"Welcome would repeat"); Equal(original,File.ReadAllText(store.ConfigPath));
            Equal(0,Directory.GetFiles(dir,"*.recovery").Length);
        } finally { Directory.Delete(dir,true); }
    }
    private static void Tour()
    {
        Fixture f = new Fixture(); int saves = 0, dismissals = 0;
        for (int choice = 0; choice < 3; choice++)
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { saves++; return null; },SystemIcons.Application,true,null))
        using (System.Windows.Forms.Timer pick = new System.Windows.Forms.Timer { Interval = 90 })
        {
            form.WelcomeDismissed = delegate { dismissals++; };
            Exception failure = null;
            pick.Tick += delegate {
                Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(w => w.Name == "WelcomeDialog");
                if (dialog == null) return;
                pick.Stop();
                try {
                    Assert(dialog.Owner == form && dialog.Modal,"Welcome was not an owned popup");
                    Button take = ButtonNamed(dialog,"TakeTour"), skip = ButtonNamed(dialog,"LookAround");
                    Assert(take.Visible && skip.Visible && dialog.CancelButton == skip,"Missing welcome actions or Escape");
                    CheckControls(dialog,dialog.RectangleToScreen(dialog.ClientRectangle));
                    foreach (Button b in new[] { take,skip })
                        Assert(b.Width >= TextRenderer.MeasureText(b.Text,b.Font).Width && b.Height >= b.Font.Height+2,"Clipped welcome action");
                    if (choice == 0)
                    {
                        string output = Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
                        Control sheet = dialog.Controls[0];
                        using (Bitmap bitmap = new Bitmap(sheet.Width,sheet.Height))
                        {
                            sheet.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                            bitmap.Save(Path.Combine(output,"welcome-preview.png"),ImageFormat.Png);
                        }
                    }
                    if (choice == 0) skip.PerformClick(); else if (choice == 1) take.PerformClick(); else dialog.Close();
                } catch (Exception ex) { failure = ex; dialog.Close(); }
            };
            pick.Start(); form.Show(); Application.DoEvents(); if (failure != null) throw failure;
            Assert(form.Visible && form.Enabled,"Welcome dismissal hid the dashboard"); Equal(choice+1,dismissals);
            Equal(choice == 1,ButtonNamed(form,"SkipTour").Visible);
            if (choice == 1) { ButtonNamed(form,"TourNext").PerformClick(); ButtonNamed(form,"TourNext").PerformClick(); }
            ButtonNamed(form,"PageAppearance").PerformClick(); ButtonNamed(form,"StartTour").PerformClick();
            Assert(ButtonNamed(form,"SkipTour").Visible,"Tour replay failed");
            ButtonNamed(form,"SkipTour").PerformClick(); Assert(!ButtonNamed(form,"SkipTour").Visible,"Skip failed");
            Equal(0,saves); Equal(0,f.Displays.Writes.Count); form.Close();
        }
    }
    private static void Readiness()
    {
        string dir = TempFolder(); Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe");
        try {
            using (MonitorSessions fleet = new MonitorSessions(f.Displays,dir))
            {
                fleet.Configure(f.Settings); Equal(AutomationStatus.Ready,fleet.Describe(false,true,null));
                Equal(AutomationStatus.NoGames,fleet.Describe(false,false,null)); Equal(AutomationStatus.Setup,fleet.Describe(true,true,null));
                bool connected;
                Equal(null,MonitorSessions.CheckTargets(f.Settings,f.Displays)); f.Settings.GameDisplays["VRChat.exe"] = "lost";
                Equal(AutomationStatus.PartialConnection,MonitorSessions.CheckTargets(f.Settings,f.Displays,out connected));
                Assert(connected,"Missing game monitor blocked a connected default");
                Equal(AutomationStatus.PartialConnection,fleet.Describe(false,true,AutomationStatus.PartialConnection));
                f.Displays.Current.Remove("laptop");
                f.Settings.GameDisplays["VRChat.exe"]="external";
                Equal(AutomationStatus.PartialConnection,MonitorSessions.CheckTargets(f.Settings,f.Displays,out connected));
                Assert(!connected,"Missing default was switchable");
                f.Settings.GameDisplays.Clear();
                Equal(AutomationStatus.Disconnected,MonitorSessions.CheckTargets(f.Settings,f.Displays));
                f.Displays.Current.Add("laptop",Desktop);
                Equal(AutomationStatus.Disconnected,fleet.Describe(false,true,AutomationStatus.Disconnected));
                string error; fleet.SetPaused(true,0,out error); Equal(AutomationStatus.Paused,fleet.Describe(false,true,null));
                fleet.SetPaused(false,0,out error); fleet.Poll(true,0,delegate { throw new IOException("Read error"); });
                Equal(AutomationStatus.WatchFailed,fleet.Describe(false,true,null));
                fleet.Poll(true,5,delegate { return null; }); Equal(AutomationStatus.Ready,fleet.Describe(false,true,null));
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void SessionStates()
    {
        Fixture f = new Fixture(); string error; f.Enter(); Equal(AutomationStatus.Active,f.Controller.State);
        f.Controller.Tick(false,f.Settings,1); Equal(AutomationStatus.RestoreDelay,f.Controller.State);
        f.Displays.FailRestore = true; f.Controller.Tick(false,f.Settings,10002);
        Equal(AutomationStatus.RestoreFailed,f.Controller.State);
        f.Displays.FailRestore = false; f.Controller.Tick(false,f.Settings,30000); Equal(AutomationStatus.Ready,f.Controller.State);
        f.Displays.FailApply = true; Assert(!f.Controller.TryEnter(f.Settings,true,50000,out error),"Expected a manual switch failure");
        Equal(AutomationStatus.ModeFailed,f.Controller.State); f.Displays.FailApply = false;
        Assert(f.Controller.TryEnter(f.Settings,true,60000,out error),error); Equal(AutomationStatus.Manual,f.Controller.State);
        f.Controller.TryRestore(60001,out error); Assert(f.Controller.BeginTest("laptop",Game,delegate { return 70000; },out error),error);
        Equal(AutomationStatus.Testing,f.Controller.State); f.Controller.FinishTest(false,70001,out error);
        f.Recovery.FailLoad = true; try { f.Controller.LoadRecovery(); } catch (IOException) { }
        Equal(AutomationStatus.Recovery,f.Controller.State);
    }
    private static void PaletteKey(AccentSwatch swatch, Keys key)
    {
        Assert(swatch.Focus(),"Could not focus the swatch");
        Message message = Message.Create(swatch.Handle,0x100,(IntPtr)(int)key,IntPtr.Zero);
        Assert(swatch.PreProcessMessage(ref message),"Palette did not handle " + key);
    }

    private static void AccentPresets()
    {
        Fixture f = new Fixture(); f.Settings.AccentRgb = 0x135b70; Settings saved = null;
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate(Settings s) { saved = s.Copy(); return null; },SystemIcons.Application))
        {
            form.Show(); ButtonNamed(form,"PageAppearance").PerformClick(); Application.DoEvents();
            AccentSwatch first = SwatchNamed(form,"Mint");
            AccentSwatch[] swatches = first.Parent.Controls.Cast<AccentSwatch>().ToArray();
            Equal(16,swatches.Length); Equal(16,swatches.Select(s => s.SwatchColor.ToArgb()).Distinct().Count());
            Equal(16,swatches.Select(s => s.AccessibleName).Distinct().Count());
            foreach (AccentSwatch s in swatches)
            {
                Equal(AccessibleRole.RadioButton,s.AccessibilityObject.Role);
                using (Bitmap pixels = new Bitmap(s.Width,s.Height))
                {
                    s.DrawToBitmap(pixels,s.ClientRectangle);
                    Equal(s.SwatchColor.ToArgb(),pixels.GetPixel(s.Width/2,s.Height/2).ToArgb());
                }
                Equal(s.AccessibleName,s.AccessibilityObject.Name);
                Equal(s.AccessibleDescription,s.AccessibilityObject.Description);
                Equal("#"+(s.SwatchColor.ToArgb() & 0xffffff).ToString("X6"),s.AccessibleDescription);
                Assert(Contrast(s.SwatchColor,Accent.Ink(s.SwatchColor)) >= 4.5,"Unreadable check on " + s.AccessibleName);
            }
            first.Focus(); ButtonNamed(form,"Theme").PerformClick();
            Equal(0,swatches.Count(s => s.Checked)); Equal(1,swatches.Count(s => s.TabStop));
            Assert(ButtonNamed(form,"ChooseAccent").AccessibleDescription.Contains("#135B70"),"Focusing the palette replaced the custom color");
            PaletteKey(first,Keys.Right);
            AccentSwatch jade = SwatchNamed(form,"Jade"); Assert(jade.Checked && jade.Focused,"Right did not select Jade");
            PaletteKey(jade,Keys.Down); Assert(SwatchNamed(form,"Ruby").Checked,"Down did not move a row");
            PaletteKey(SwatchNamed(form,"Ruby"),Keys.End);
            AccentSwatch last = SwatchNamed(form,"Graphite");
            Assert(last.Checked && last.TabStop && last.Focused,"End did not select the last preset");
            Equal(1,swatches.Count(s => s.Checked)); Equal(1,swatches.Count(s => s.TabStop));
            Assert((last.AccessibilityObject.State & AccessibleStates.Checked) != 0,"Selected color is missing its accessible checked state");
            PaletteKey(last,Keys.Home); Assert(first.Checked,"Home did not return to Mint");
            last.AccessibilityObject.DoDefaultAction(); Assert(last.Checked,"Accessible selection did not apply the color");
            ButtonNamed(form,"PageDisplay").PerformClick(); ButtonNamed(form,"PageAppearance").PerformClick();
            Assert(last.Checked,"The selected preset was lost on navigation"); Equal(null,saved);
            ButtonNamed(form,"Save").PerformClick(); Equal(0x424b5a,saved.AccentRgb); form.Close();
        }
        using (SettingsForm reopened = new SettingsForm(saved,f.Displays,delegate { return null; },SystemIcons.Application))
        {
            reopened.Show(); ButtonNamed(reopened,"PageAppearance").PerformClick();
            Assert(SwatchNamed(reopened,"Graphite").Checked,"Saved selection was not restored");
        }
    }

    private static void AccentLayout()
    {
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe");
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
        {
            form.Show(); ButtonNamed(form,"PageAppearance").PerformClick(); Application.DoEvents();
            AccentPalette grid = (AccentPalette)form.Controls.Find("AccentPalette",true)[0];
            float dpi; using (Graphics g = form.CreateGraphics()) dpi = g.DpiX / 96f;
            foreach (int width in new[] { 1120,454,1120 })
            {
                form.ClientSize = new Size((int)(width*dpi),(int)(700*dpi)); Application.DoEvents();
                int columns = width == 454 ? 4 : 8;
                Equal(columns,grid.ColumnCount);
                List<Rectangle> bounds = new List<Rectangle>();
                foreach (AccentSwatch swatch in grid.Controls)
                {
                    Assert(grid.ClientRectangle.Contains(swatch.Bounds),"Clipped " + swatch.AccessibleName);
                    Assert(swatch.Width > swatch.Height && swatch.Height >= 28*dpi,"Small accent target at width " + width);
                    Assert(!bounds.Any(b => b.IntersectsWith(swatch.Bounds)),"Overlapping accent targets");
                    bounds.Add(swatch.Bounds);
                }
                Equal(16/columns,bounds.Select(b => b.Top).Distinct().Count());
                PaletteKey(SwatchNamed(form,"Mint"),Keys.Down);
                Assert(SwatchNamed(form,columns == 4 ? "Azure" : "Rose").Checked,"Keyboard navigation did not follow the visible rows");
            }
            string output = Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
            ButtonNamed(form,"Theme").PerformClick(); Application.DoEvents();
            SavePreview(form,output,"accent-light-preview.png");
        }
    }
    private static void StatusPalette()
    {
        Fixture f = new Fixture();
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
        {
            form.Show(); Control readout = form.Controls.Find("AutomationStatus",true)[0];
            foreach (AutomationStatus state in new[] { AutomationStatus.Ready,AutomationStatus.Paused,AutomationStatus.Setup })
            {
                form.SetStatus(state); Equal(state.Label,readout.Text); Equal(state.Summary,readout.AccessibleName);
                ButtonNamed(form,"PageAppearance").PerformClick(); SwatchNamed(form,"Coral").PerformClick();
                ButtonNamed(form,"Theme").PerformClick(); Equal(state.Label,readout.Text); Equal(state.Summary,readout.AccessibleName);
                foreach (bool light in new[] { false,true })
                {
                    Color ink = state.Ink(light);
                    if (state.Tone == StatusTone.Ready) Assert(ink.G > ink.R && ink.G > ink.B,"Ready was not green");
                    if (state.Tone == StatusTone.NotReady) Assert(ink.R > ink.G && ink.R > ink.B,"Not ready was not red");
                    if (state.Tone == StatusTone.Attention) Assert(ink.G > ink.B && ink.R > ink.B,"Action required was not amber");
                    Color panel = light ? Color.FromArgb(239,240,243) : Color.FromArgb(16,17,19);
                    Color fill = Accent.Mix(panel,ink,light ? .095 : .13);
                    Assert(Contrast(ink,fill) >= 4.5,"Status contrast was below 4.5:1");
                }
            }
        }
    }
    private static double Contrast(Color a,Color b)
    {
        Func<byte,double> linear = n => n/255.0 <= .04045 ? n/255.0/12.92 : Math.Pow((n/255.0+.055)/1.055,2.4);
        Func<Color,double> luminance = c => .2126*linear(c.R)+.7152*linear(c.G)+.0722*linear(c.B);
        double x = luminance(a)+.05,y = luminance(b)+.05; return Math.Max(x,y)/Math.Min(x,y);
    }
    private static string TempFolder() { string p = Path.Combine(Path.GetTempPath(), "VRMoggerTests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(p); return p; }
    private static void LegacyConfig()
    {
        string folder = TempFolder();
        try {
            File.WriteAllText(Path.Combine(folder, "config.ini"), "MogWidth=1280\nMogHeight=720\nMogHz=60\nDeskWidth=1920\nDeskHeight=1080\nDeskHz=165\nDelay=10\nTriggers=VRChat.exe|vrchat.EXE|Beat Saber.exe\nAutostart=True\nSteamVROnly=1\n");
            Settings s = new SettingsStore(folder).Load(); Equal(2, s.Triggers.Count); Equal(Desktop, s.DesktopMode); Assert(s.RestoreCapturedMode && s.Autostart && s.SteamVROnly, "Legacy options lost");
        } finally { Directory.Delete(folder, true); }
    }
    private static void StorageRoundTrip()
    {
        string folder = TempFolder();
        try {
            SettingsStore settings = new SettingsStore(folder); Settings s = new Settings { DisplayId = "monitor:example=ID/雪", GameMode = Game, DesktopMode = Desktop, DelaySeconds = 0 };
            s.Triggers.Add("VRChat.exe"); settings.Save(s); settings.Save(s); Settings read = settings.Load(); Equal(s.DisplayId, read.DisplayId); Equal(Game, read.GameMode); Equal(0, read.DelaySeconds);
            FileRecoveryStore recovery = new FileRecoveryStore(Path.Combine(folder, "recovery.ini")); recovery.Save(new RecoveryRecord(s.DisplayId, Desktop, Game)); RecoveryRecord r = recovery.Load(); Equal(Desktop, r.OriginalMode); Equal(Game, r.RestoreMode); Equal(s.DisplayId, r.DisplayId); recovery.Clear(); Assert(recovery.Load() == null, "Recovery did not clear");
        } finally { Directory.Delete(folder, true); }
    }
    private static void InvalidConfig()
    {
        string folder = TempFolder(); try { File.WriteAllText(Path.Combine(folder, "config.ini"), "MogWidth=wrong\n"); bool threw = false; try { new SettingsStore(folder).Load(); } catch (FormatException) { threw = true; } Assert(threw, "Bad settings silently ignored"); } finally { Directory.Delete(folder, true); }
    }
    private static void InvalidRecovery()
    {
        string folder = TempFolder(); try { string path = Path.Combine(folder, "recovery.ini"); File.WriteAllText(path, "Version=999\n"); bool threw = false; try { new FileRecoveryStore(path).Load(); } catch (FormatException) { threw = true; } Assert(threw, "Bad recovery silently ignored"); } finally { Directory.Delete(folder, true); }
    }
    private static void MultiMonitor()
    {
        string folder = TempFolder(); Fixture f = new Fixture();
        try {
            Settings settings = f.Settings; settings.Triggers.AddRange(new[] { "VRChat.exe","Beat Saber.exe" });
            settings.GameDisplays["Beat Saber.exe"] = "external"; settings.DelaySeconds = 2;
            HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "VRChat","Beat Saber" };
            Func<MonitorSessions.Slot,string> match = slot => slot.Profile.FindRunningTrigger(running);
            using (MonitorSessions fleet = new MonitorSessions(f.Displays,folder))
            {
                fleet.Configure(settings); fleet.Poll(true,0,match);
                Equal(Game,f.Displays.Current["external"]); Equal(Game,f.Displays.Current["laptop"]);
                Equal(2,Directory.GetFiles(folder,"*.recovery").Length);
                running.Remove("VRChat"); fleet.Poll(true,100,match); fleet.Poll(true,2099,match); Equal(Game,f.Displays.Current["laptop"]);
                fleet.Poll(true,2100,match); Equal(Desktop,f.Displays.Current["laptop"]); Equal(Game,f.Displays.Current["external"]);
                Equal(1,Directory.GetFiles(folder,"*.recovery").Length);
            }
            using (MonitorSessions reboot = new MonitorSessions(f.Displays,folder))
            {
                Assert(reboot.HasSession,"Second monitor journal not recovered"); string error; Assert(reboot.TryRestore(3000,out error),error);
                Equal(new DisplayMode(2560,1440,144),f.Displays.Current["external"]); Equal(0,Directory.GetFiles(folder,"*.recovery").Length);
            }
        } finally { Directory.Delete(folder,true); }
    }
    private static void TransferRoundTrip()
    {
        string folder = TempFolder();
        try {
            SettingsStore store = new SettingsStore(folder); Settings s = new Settings { ShareMedia = true };
            s.Triggers.Add("VRChat.exe"); s.GameDisplays["VRChat.exe"] = "external"; s.Banners["VRChat.exe"] = "banner.png";
            s.Favorites.Add(new FavoriteMode("external",Desktop)); s.Visuals = VisualProfile.Low; s.ChooseVisualProfile(VisualProfile.Custom);
            s.CustomArtwork = true; s.CustomSmooth = true; s.CustomFlyby = true; store.Save(s);
            Settings r = store.Load(); Assert(r.ShowGameArtwork && r.FlybyPace == VisualProfile.High && r.TransitionPace == VisualProfile.Low,"Mixed custom profile was lost");
            Assert(r.ShareMedia && r.Favorites[0].Matches("external",Desktop),"Pin or sharing preference lost");
            Equal("external",r.DisplayFor("VRChat.exe")); Equal("banner.png",r.Banners["VRChat.exe"]);
            Settings x = SettingsStore.ReadSettings(store.ConfigPath,true); Equal(0,x.Banners.Count);
            var f = new Fixture(); Settings saved = null;
            x.DisplayId = "laptop"; using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate(Settings value) { saved = value; return null; },SystemIcons.Application))
            {
                form.Show(); form.ApplyImport(x); Equal(null,saved); ButtonNamed(form,"Save").PerformClick();
                Assert(saved != null && !saved.ShareMedia && saved.ShowGameArtwork,"Import silently enabled sharing or lost artwork options");
            }
        } finally { Directory.Delete(folder,true); }
    }
    private static void ChatboxLoopback()
    {
        string text = Chatbox.Format("  Midnight\nDrive ","星\tGirl"); Equal("Midnight Drive — 星 Girl",text);
        Equal("",Chatbox.Format("","Artist")); Equal("Song",Chatbox.Format("Song",null));
        string clipped = Chatbox.Format(new string('a',142) + "🎵tail",""); Assert(clipped.Length <= 144 && !char.IsSurrogate(clipped[clipped.Length-2]),"Split a surrogate pair");
        using (UdpClient receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
        {
            IPEndPoint endpoint = (IPEndPoint)receiver.Client.LocalEndPoint; receiver.Client.ReceiveTimeout = 1500;
            Chatbox.Send(text,endpoint); IPEndPoint sender = null; byte[] packet = receiver.Receive(ref sender);
            Equal(0,packet.Length % 4); int offset = 0;
            foreach (string field in new[] { "/chatbox/input",",sTF",text })
            {
                int end = Array.IndexOf(packet,(byte)0,offset); Equal(field,Encoding.UTF8.GetString(packet,offset,end-offset));
                do { Equal((byte)0,packet[end++]); } while (end % 4 != 0); offset = end;
            }
            Equal(packet.Length,offset);
        }
    }
    private static void ScanInstalled()
    {
        string root = TempFolder();
        try {
            string apps = Path.Combine(root,"steamapps"), lib = Path.Combine(root,"Library2"), second = Path.Combine(lib,"steamapps");
            Directory.CreateDirectory(apps); Directory.CreateDirectory(Path.Combine(root,"config"));
            File.WriteAllText(Path.Combine(apps,"libraryfolders.vdf"),"\"path\" \"" + lib.Replace("\\","\\\\") + "\"");
            Directory.CreateDirectory(Path.Combine(second,"common","VR Game")); Directory.CreateDirectory(Path.Combine(apps,"common","Flat"));
            File.WriteAllText(Path.Combine(second,"appmanifest_100.acf"),"\"appid\" \"100\" \"name\" \"VR Game\" \"installdir\" \"VR Game\"");
            File.WriteAllText(Path.Combine(apps,"appmanifest_200.acf"),"\"appid\" \"200\" \"name\" \"Flat\" \"installdir\" \"Flat\"");
            File.WriteAllText(Path.Combine(root,"config","steamapps.vrmanifest"),"{\"applications\":[{\"app_key\":\"steam.app.100\"}]}");
            var found = SteamGame.Scan(root,CancellationToken.None); Equal(2,found.Count);
            Equal(100,found.Single(g => g.IsVR).Game.Id); Equal(null,found.Single(g => g.IsVR).Executable);
        } finally { Directory.Delete(root,true); }
    }
    private static void CustomArt()
    {
        string folder = TempFolder();
        try {
            string file = Path.Combine(folder,"image.png");
            using (Bitmap b = new Bitmap(480,160)) b.Save(file,ImageFormat.Png);
            ArtworkStore source = new ArtworkStore("",folder,delegate { throw new Exception("Custom art triggered HTTP"); });
            using (GameArtwork art = source.Load(new SteamGame(0,"Custom"),false,CancellationToken.None,file,file))
            { Equal(480,art.Hero.Width); Equal(240,art.Logo.Width); }
        } finally { Directory.Delete(folder,true); }
    }
    private static void SplitModes()
    {
        DisplayMode fast = new DisplayMode(1280,720,144);
        using (ModePicker picker = new ModePicker("Sample",false))
        {
            picker.SetModes(new[] { fast,Game,Desktop },fast);
            ComboBox rate = (ComboBox)picker.Controls.Find("Sample refresh rate",true)[0];
            Equal(2,rate.Items.Count); Equal(fast,picker.SelectedMode);
            ((ComboBox)picker.Controls.Find("Sample resolution",true)[0]).SelectedItem = "1920 × 1080";
            Equal(1,rate.Items.Count); Equal(Desktop,picker.SelectedMode);
        }
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe"); Settings saved = null;
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate(Settings v) { saved = v; return null; },SystemIcons.Application))
        {
            form.Show(); ButtonNamed(form,"PinMode").PerformClick(); ButtonNamed(form,"PageGames").PerformClick();
            ComboBox box = (ComboBox)form.Controls.Find("Monitor for this game",true)[0];
            box.SelectedItem = box.Items.OfType<DisplayTarget>().Single(x => x.Id == "external");
            string id = null; form.TestRequested = delegate(string monitor,DisplayMode m) { id = monitor; };
            form.SetTestAvailable(true); ButtonNamed(form,"TestOverride").PerformClick(); Equal("external",id);
            ButtonNamed(form,"Save").PerformClick(); Equal("external",saved.DisplayFor("VRChat.exe")); Assert(saved.Favorites[0].Matches("laptop",Game),"Dashboard pin was lost");
        }
    }
    private static void SaveInPlace()
    {
        Fixture f = new Fixture(); Settings saved = null; Exception failure = null;
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate(Settings value) { saved = value; return null; },SystemIcons.Application))
        {
            form.Shown += delegate { form.BeginInvoke((Action)delegate {
                try {
                    ButtonNamed(form,"PageAppearance").PerformClick(); var box = (ComboBox)form.Controls.Find("Visual profile",true)[0];
                    box.SelectedIndex = (int)VisualProfile.Custom;
                    CheckBox motion = FindCheck(form,"Animate buttons and switches"); motion.Checked = false;
                    ButtonNamed(form,"Save").PerformClick(); Application.DoEvents();
                    Assert(form.Visible && box.Visible && form.DialogResult == DialogResult.None && form.CanCloseForUpdate,"Save left the modal appearance page");
                    Assert(saved.ShowGameArtwork && saved.TransitionPace == VisualProfile.Low,"Static art mix was not applied");
                    motion.Checked = true; Assert(!form.CanCloseForUpdate,"Follow-up edit was discarded"); ButtonNamed(form,"Save").PerformClick();
                    Equal(VisualProfile.Balanced,saved.TransitionPace);
                    string output = Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
                    SavePreview(form,output,"custom-preview.png");
                } catch (Exception ex) { failure = ex; } finally { form.Close(); }
            }); };
            form.ShowDialog(); if (failure != null) throw failure;
        }
    }
    private static CheckBox FindCheck(Control group,string label)
    {
        foreach (Control child in group.Controls)
        {
            CheckBox found = child as CheckBox;
            if (found != null && found.Text == label) return found;
            found = FindCheck(child,label); if (found != null) return found;
        }
        return null;
    }

    private static void LowProfile()
    {
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe"); f.Settings.Visuals = VisualProfile.Low;
        f.Settings.DownloadArt = true; Settings saved = null;
        string folder = TempFolder(); int requests = 0;
        try
        {
            ArtworkStore art = new ArtworkStore("",folder,delegate { Interlocked.Increment(ref requests); return null; });
            using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate(Settings s) { saved = s; return null; },
                SystemIcons.Application,false,null,"",folder,art))
            {
                form.Show(); Application.DoEvents(); Assert(form.CanCloseForUpdate,"A clean dashboard blocked upgrade");
                Assert(!ButtonNamed(form,"ArtworkOptions").Visible,"Low profile left artwork actions visible");
                Equal(Color.Black.ToArgb(),form.BackColor.ToArgb());
                ButtonNamed(form,"PageAppearance").PerformClick(); Application.DoEvents();
                CheckBox online = (CheckBox)form.Controls.Find("DownloadArt",true)[0];
                Assert(online is StudioSwitch && online.Checked && !online.Enabled,"Low profile lost original download choice");
                Equal(0,requests); ComboBox profiles = (ComboBox)form.Controls.Find("Visual profile",true)[0];
                profiles.SelectedIndex = (int)VisualProfile.High; Assert(online.Enabled,"Switch stayed disabled");
                ButtonNamed(form,"Theme").PerformClick(); Assert(!form.CanCloseForUpdate,"Upgrade could discard edits");
                Equal("Switch to dark theme",ButtonNamed(form,"Theme").AccessibleName);
                online.Checked = false; ButtonNamed(form,"Save").PerformClick();
                Assert(saved != null && saved.LightTheme && !saved.DownloadArt && saved.Visuals == VisualProfile.High,"Profile and switches did not save");
                Equal(VisualProfile.Low,f.Settings.Visuals);
            }
        } finally { Directory.Delete(folder,true); }
    }

    private static void TestDialogFlow()
    {
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe");
        f.Settings.GameOverrides["VRChat.exe"] = new DisplayMode(2560,1440,144);
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
        {
            form.Show(); Application.DoEvents();
            DisplayMode requested = null; string target = null;
            form.TestRequested = delegate(string id, DisplayMode mode) { target = id; requested = mode; };
            form.SetTestAvailable(true); ButtonNamed(form,"TestMode").PerformClick(); Equal(Game,requested); Equal("laptop",target);
            ButtonNamed(form,"PageGames").PerformClick(); ButtonNamed(form,"TestOverride").PerformClick();
            Equal(new DisplayMode(2560,1440,144),requested);
            form.SetTestAvailable(false); Assert(!ButtonNamed(form,"TestOverride").Enabled,"Active session exposed a trial button");
            int calls = 0;
            Assert(!form.ConfirmMode(Game,delegate { return ++calls < 3 ? 1 : 0; }),"Countdown kept the mode");
            using (System.Windows.Forms.Timer click = new System.Windows.Forms.Timer { Interval = 60 })
            {
                click.Tick += delegate {
                    foreach (Form dialog in Application.OpenForms)
                    {
                        Control[] found = dialog.Controls.Find("KeepDesktop",true);
                        if (found.Length == 0) continue;
                        click.Stop(); ((Button)found[0]).PerformClick(); break;
                    }
                };
                click.Start(); Assert(form.ConfirmMode(Game,delegate { return 8; }),"Explicit keep ignored");
            }
            Equal(0,f.Displays.Writes.Count);
        }
    }
    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    private static void CheckWindowCorners(Form form)
    {
        Assert(form.Region == null && !form.AllowTransparency, "Dashboard uses a custom mask or layered window");
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
        // The runner can report the requested policy even when its virtual desktop draws square edges.
        int preference;
        int result = DwmGetWindowAttribute(form.Handle, 33, out preference, sizeof(int));
        if (result < 0)
        {
            Console.WriteLine("DWM corner readback unavailable (0x{0:X8}), using system behavior", result);
            return;
        }
        Console.WriteLine("DWM corner preference: {0}", preference);
        Equal(2,preference);
    }

    private static void DashboardIdle(VisualProfile profile)
    {
        Fixture f=new Fixture(); f.Settings.Visuals=profile; f.Settings.DownloadArt=false;
        f.Settings.Triggers.Add("VRChat.exe");
        using (SettingsForm form=new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
        using (System.Diagnostics.Process process=System.Diagnostics.Process.GetCurrentProcess())
        {
            form.Show(); Application.DoEvents();
            CheckWindowCorners(form);
            ModePreview hero=(ModePreview)form.Controls.Find("ModePreview",true)[0];
            int paints=0, framePaints=0;
            hero.Paint+=delegate { paints++; };
            form.Paint+=delegate { framePaints++; };
            foreach (FormWindowState state in new[] { FormWindowState.Normal, FormWindowState.Minimized })
            {
                form.WindowState=state;
                for (int i=0;i<10;i++) { Application.DoEvents(); Thread.Sleep(50); }
                Equal(profile==VisualProfile.High && state==FormWindowState.Normal,hero.HasStudio);
                paints=framePaints=0; process.Refresh();
                TimeSpan start=process.TotalProcessorTime;
                var sample=System.Diagnostics.Stopwatch.StartNew();
                while (sample.ElapsedMilliseconds<5000) { Application.DoEvents(); Thread.Sleep(50); }
                sample.Stop(); process.Refresh();
                Console.WriteLine("{0} dashboard {1} | {2} ms | test process CPU {3:F1} ms | preview paints {4} | form paints {5}",
                    profile,state,sample.ElapsedMilliseconds,(process.TotalProcessorTime-start).TotalMilliseconds,paints,framePaints);
                // A desktop exposure can cause a few legitimate paints. Continuous rendering cannot.
                Assert(paints<20 && framePaints<20,"Unexpected idle rendering loop");
            }
            form.WindowState=FormWindowState.Normal; Application.DoEvents();
            Equal(profile==VisualProfile.High,hero.HasStudio);
            ButtonNamed(form,"Theme").PerformClick(); Application.DoEvents();
            CheckWindowCorners(form);
        }
    }

    private sealed class FakeOutputs : IOutputControl
    {
        public int Switches, Restores;
        public Dictionary<string,string> Last;
        public bool Refuse, FailRestore;
        public void TurnOff(Dictionary<string,string> devices)
        {
            Last=devices; Switches++;
            if (Refuse) throw new InvalidOperationException("Driver refused the layout");
        }
        public void Restore()
        {
            Restores++;
            if (FailRestore) throw new InvalidOperationException("Reconnect your monitor");
        }
    }

    private static void DisplayLayout()
    {
        Equal(72,Marshal.SizeOf(typeof(DesktopLayout.Route)));
        Equal(64,Marshal.SizeOf(typeof(DesktopLayout.Mode)));
        Equal(84,Marshal.SizeOf(typeof(DesktopLayout.SourceName)));
        DesktopLayout layout=new DesktopLayout(new[] {
            new DesktopLayout.Route { SourceIndex=0,TargetIndex=2,Target=4 },
            new DesktopLayout.Route { SourceIndex=1,TargetIndex=3,Target=7 }
        },new DesktopLayout.Mode[4],new[]{"FIRST","SECOND"});
        DesktopLayout reduced=layout.Without(new HashSet<string>{"FIRST"});
        Equal(1,reduced.Sources.Length); Equal("SECOND",reduced.Sources[0]);
        Assert(layout.Contains(reduced) && !reduced.Contains(layout),"Wrong display retained");
        foreach (var set in new[] { new HashSet<string>{"FIRST","SECOND"},new HashSet<string>{"MISSING"} })
        {
            bool blocked=false;
            try { layout.Without(set); } catch (InvalidOperationException) { blocked=true; }
            Assert(blocked,"A missing or last screen was accepted");
        }
        Assert(!OtherDisplays.Eligible(new DisplayTarget("adapter:fake","DISPLAY2","Unknown",false),"laptop",new string[0]),"Unstable ID accepted");
    }

    private static void ExtraSessions()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); FakeOutputs outputs=new FakeOutputs();
        try
        {
            f.Displays.Current["side"]=Desktop;
            f.Settings.Triggers.AddRange(new[]{"VRChat.exe","Beat Saber.exe"});
            f.Settings.GameDisplays["Beat Saber.exe"]="external";
            f.Settings.OffDisplays.UnionWith(new[]{"laptop","EXTERNAL","side","missing"});
            using (MonitorSessions fleet=new MonitorSessions(f.Displays,dir,outputs))
            {
                fleet.Configure(f.Settings);
                fleet.Poll(true,0,slot=>slot.Profile.Triggers[0]);
                Equal(1,outputs.Switches); Equal(1,outputs.Last.Count); Equal("side",outputs.Last["DISPLAY3"]);
                fleet.Poll(true,1,slot=>slot.Id=="external" ? "Beat Saber.exe" : null);
                fleet.Poll(true,11001,slot=>slot.Id=="external" ? "Beat Saber.exe" : null);
                Equal(0,outputs.Restores); Equal(Desktop,f.Displays.Current["laptop"]);
                fleet.Poll(true,12000,delegate { return null; }); Equal(0,outputs.Restores);
                fleet.Poll(true,23000,delegate { return null; }); Equal(1,outputs.Restores);
                Assert(!fleet.Other.Pending && !fleet.HasSession,"Session stayed active");
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void ExtraTests()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); FakeOutputs outputs=new FakeOutputs(); string error;
        try
        {
            using (MonitorSessions fleet=new MonitorSessions(f.Displays,dir,outputs))
            {
                fleet.Configure(f.Settings);
                Assert(fleet.TryEnter(f.Settings,true,0,out error),error);
                Assert(fleet.ManualRestore(1,out error),error); Equal(0,outputs.Switches);
                f.Settings.OffDisplays.Add("external");
                Assert(fleet.BeginTest("laptop",Game,delegate { return 2L; },out error),error);
                Assert(fleet.FinishTest(false,3,out error),error); Equal(0,outputs.Switches);
                Settings pin=f.Settings.Copy(); pin.DisplayId="external";
                Assert(fleet.TryEnter(pin,true,4,out error),error); Equal(0,outputs.Switches);
                Assert(fleet.ManualRestore(5,out error),error);
                Assert(fleet.TryEnter(f.Settings,true,6,out error),error); Equal(1,outputs.Switches);
                Assert(fleet.SetPaused(true,7,out error),error); Equal(1,outputs.Restores);
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void ExtraRecovery()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); FakeOutputs outputs=new FakeOutputs(); string error;
        try
        {
            f.Settings.OffDisplays.Add("external");
            using (MonitorSessions fleet=new MonitorSessions(f.Displays,dir,outputs))
            {
                fleet.Configure(f.Settings); outputs.Refuse=true;
                Assert(fleet.TryEnter(f.Settings,true,0,out error),error);
                Equal(1,outputs.Restores); Assert(!fleet.Other.Pending,"Secondary rollback failed");
                Assert(fleet.ManualRestore(1,out error),error);
                outputs.Refuse=false; f.Displays.FailApply=true;
                Assert(!fleet.TryEnter(f.Settings,true,2,out error),"Rejected mode accepted"); Equal(2,outputs.Restores);
                f.Displays.FailApply=false;
                Assert(fleet.TryEnter(f.Settings,true,3,out error),error); outputs.FailRestore=true;
                Assert(!fleet.ManualRestore(4,out error),"False restore success");
                Assert(fleet.Other.NeedsRecovery && fleet.HasSession,"Lost the retry journal");
                outputs.FailRestore=false; fleet.Poll(false,15000,delegate { return null; });
                Equal(4,outputs.Restores); Assert(!fleet.HasSession && !fleet.Other.Pending,"Retry failed");
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void ExtraRestart()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); FakeOutputs outputs=new FakeOutputs(); string error;
        try
        {
            f.Settings.OffDisplays.Add("external");
            using (MonitorSessions fleet=new MonitorSessions(f.Displays,dir,outputs))
            {
                fleet.Configure(f.Settings); Assert(fleet.TryEnter(f.Settings,true,0,out error),error);
            }
            using (MonitorSessions next=new MonitorSessions(f.Displays,dir,outputs))
            {
                next.Configure(f.Settings); Assert(next.Other.AwaitingDecision,"Missing recovery prompt");
                Equal(MogModeState.Unavailable,next.MasterSwitch(true));
                next.Poll(false,1000); next.TryRestore(3000,out error); Equal(0,outputs.Restores);
                Equal(Game,f.Displays.Current["laptop"]);
                Assert(next.Other.Restore(out error),error); Assert(next.TryRestore(4000,out error),error);
                Equal(1,outputs.Restores); Equal(Desktop,f.Displays.Current["laptop"]);
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void ExtraSettings()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); Settings saved=null;
        f.Settings.Visuals=VisualProfile.High; f.Settings.Triggers.Add("VRChat.exe");
        try
        {
            using (SettingsForm form=new SettingsForm(f.Settings,f.Displays,delegate(Settings value) { saved=value; return null; },SystemIcons.Application))
            {
                form.Show(); Application.DoEvents();
                ButtonNamed(form,"OtherDisplays").PerformClick(); Application.DoEvents();
                CheckBox option=(CheckBox)form.Controls.Find("OffDisplay1",true)[0];
                Assert(option.Visible && !option.Checked,"Missing opt-in");
                Equal(0,form.Controls.Find("OffDisplay0",true).Length);
                Equal("Turn off",option.Text);
                Assert(option.Width-2*option.Font.Height-12 >= TextRenderer.MeasureText(option.Text,option.Font).Width,
                    "Secondary display switch caption would wrap");
                Assert(option.Parent.ClientRectangle.Contains(option.Bounds),"Secondary display toggle clipped by its row");
                CheckControls(form,form.RectangleToScreen(form.ClientRectangle));
                option.Checked=true; Application.DoEvents();
                for (int i=0;i<10;i++) { Thread.Sleep(20); Application.DoEvents(); }
                string output = Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
                Directory.CreateDirectory(output); SavePreview(form,output,"other-displays-preview.png");
                ButtonNamed(form,"DoneDisplays").PerformClick(); ButtonNamed(form,"Save").PerformClick();
                Equal(0,f.Settings.OffDisplays.Count); Equal(0,f.Displays.Writes.Count);
                Assert(saved.OffDisplays.SetEquals(new[]{"external"}),"Wrong screen saved");
                SettingsStore store=new SettingsStore(dir); store.Save(saved);
                Equal(1,store.Load().OffDisplays.Count); Equal(0,SettingsStore.ReadSettings(store.ConfigPath,true).OffDisplays.Count);
            }
            f.Displays.Current.Remove("external");
            using (SettingsForm form=new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
            {
                form.Show(); Application.DoEvents();
                Assert(!ButtonNamed(form,"OtherDisplays").Visible,"Second monitor control on single screen");
            }
        } finally { Directory.Delete(dir,true); }
    }

    private static void MasterSwitchFlow()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); int saves=0, clicks=0;
        f.Settings.Visuals=VisualProfile.High;
        try
        {
            using (MonitorSessions fleet=new MonitorSessions(f.Displays,dir,new FakeOutputs()))
            using (SettingsForm form=new SettingsForm(f.Settings,f.Displays,delegate { saves++; return null; },SystemIcons.Application))
            {
                fleet.Configure(f.Settings);
                form.TestRequested=delegate { };
                fleet.Changed=delegate {
                    form.SetStatus(fleet.Describe(false,f.Settings.Triggers.Count>0,null));
                    form.SetMogMode(fleet.MasterSwitch(true));
                    form.SetTestAvailable(!fleet.HasSession);
                };
                form.MogModeRequested=delegate {
                    clicks++;
                    string problem;
                    if (fleet.HasSession) fleet.ManualRestore(clicks,out problem);
                    else fleet.TryEnter(f.Settings,true,clicks,out problem);
                    fleet.Changed();
                };
                fleet.Changed(); form.Show(); Application.DoEvents();
                CheckBox master=FindCheck(form,"Mog Mode");
                Assert(master.Visible && master.Enabled && !master.Checked && !master.AutoCheck,"No usable switch without watched games");
                Assert(!form.Controls.Find("Preview game",true)[0].Visible,"Empty picker visible");
                master.AccessibilityObject.DoDefaultAction(); Application.DoEvents();
                Equal(1,clicks); Equal(Game,f.Displays.Current["laptop"]);
                Assert(master.Checked && form.Visible && form.CanCloseForUpdate,"Switch was treated as a draft edit");
                Assert(!ButtonNamed(form,"TestMode").Enabled,"Mode test available during Mog Mode");
                Assert(form.Controls.Find("CurrentDesktop",true)[0].Text.Contains("1280"),"Stale desktop mode");
                master.AccessibilityObject.DoDefaultAction(); Application.DoEvents();
                Equal(2,clicks); Equal(Desktop,f.Displays.Current["laptop"]); Assert(!master.Checked,"Off still checked");
                f.Settings.Triggers.Add("VRChat.exe"); fleet.Configure(f.Settings);
                fleet.Poll(true,10,delegate { return "VRChat.exe"; });
                Assert(master.Checked,"Automatic entry did not update the switch"); Equal(2,clicks);
                fleet.Poll(true,20,delegate { return null; });
                Assert(master.Checked,"Restore delay dropped live state early");
                fleet.Poll(true,10021,delegate { return null; });
                Assert(!master.Checked,"Restore did not update the switch"); Equal(2,clicks);
                ComboBox sizes=(ComboBox)form.Controls.Find("Default Mog Mode resolution",true)[0];
                sizes.SelectedItem="2560 × 1440"; ButtonNamed(form,"Theme").PerformClick();
                f.Displays.FailApply=true; master.AccessibilityObject.DoDefaultAction();
                Assert(!master.Checked,"Driver rejection left switch on"); Equal(Desktop,f.Displays.Current["laptop"]);
                f.Displays.FailApply=false; master.AccessibilityObject.DoDefaultAction();
                Equal(Game,f.Displays.Current["laptop"]); Equal("2560 × 1440",sizes.SelectedItem);
                f.Displays.FailRestore=true; master.AccessibilityObject.DoDefaultAction();
                Equal(CheckState.Indeterminate,master.CheckState);
                f.Displays.FailRestore=false; master.AccessibilityObject.DoDefaultAction();
                Assert(!master.Checked && master.Enabled && !form.CanCloseForUpdate,"Retry lost editor state");
                Equal(6,clicks); Equal(0,saves); Equal("2560 × 1440",sizes.SelectedItem);
                Equal(Desktop,f.Displays.Current["laptop"]);
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void MasterSessions()
    {
        string dir=TempFolder(); Fixture f=new Fixture(); FakeOutputs outputs=new FakeOutputs(); string error;
        try
        {
            using (MonitorSessions fleet=new MonitorSessions(f.Displays,dir,outputs))
            {
                DisplayMode second=f.Displays.Current["external"];
                f.Displays.Current["side"]=Desktop; f.Settings.OffDisplays.Add("side");
                f.Settings.Triggers.AddRange(new[]{"VRChat.exe","Beat Saber.exe"});
                f.Settings.GameDisplays["Beat Saber.exe"]="external";
                fleet.Configure(f.Settings); Equal(MogModeState.Unavailable,fleet.MasterSwitch(false));
                Assert(fleet.BeginTest("laptop",Game,delegate { return 0L; },out error),error);
                Equal(MogModeState.Unavailable,fleet.MasterSwitch(true));
                Assert(fleet.FinishTest(false,1,out error),error);
                Equal(MogModeState.Off,fleet.MasterSwitch(true));
                fleet.Poll(true,2,slot=>slot.Profile.Triggers[0]);
                Equal(MogModeState.On,fleet.MasterSwitch(false)); Equal(1,outputs.Switches);
                Assert(fleet.ManualRestore(3,out error),error); Equal(1,outputs.Restores);
                fleet.Poll(true,4,slot=>slot.Profile.Triggers[0]);
                Equal(MogModeState.Off,fleet.MasterSwitch(true));
                Equal(Desktop,f.Displays.Current["laptop"]); Equal(second,f.Displays.Current["external"]);
                fleet.Poll(true,5,delegate { return null; });
                fleet.Poll(true,6,slot=>slot.Profile.Triggers[0]); Equal(MogModeState.On,fleet.MasterSwitch(true));
                f.Displays.FailRestore=true; Assert(!fleet.ManualRestore(7,out error),"Restore failure not reported");
                Equal(MogModeState.RestorePending,fleet.MasterSwitch(false));
                f.Displays.FailRestore=false; Assert(fleet.ManualRestore(8,out error),error);
                Equal(MogModeState.Off,fleet.MasterSwitch(true));
            }
        } finally { Directory.Delete(dir,true); }
    }
    private static void UiScreenshot()
    {
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe"); f.Settings.Triggers.Add("Beat Saber.exe");
        f.Settings.GameOverrides["Beat Saber.exe"] = new DisplayMode(2560, 1440, 144);
        string sample = Environment.GetEnvironmentVariable("VRMOGGER_PREVIEW_STEAM");
        if (string.IsNullOrEmpty(sample)) f.Settings.Visuals = VisualProfile.High;
        using (SettingsForm form = new SettingsForm(f.Settings, f.Displays, delegate(Settings s) { return null; }, SystemIcons.Application, false, null, sample))
        {
            form.Show(); Application.DoEvents();
            if (!string.IsNullOrEmpty(sample)) WaitFor(delegate { return ((ModePreview)form.Controls.Find("ModePreview", true)[0]).HasLogo; });
            Console.WriteLine("Settings dimensions: " + form.Width + " x " + form.Height + "; client " + form.ClientSize + "; content " + form.Controls[0].Size);
            string output = Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
            Directory.CreateDirectory(output);
            form.MogModeRequested=delegate { }; form.SetMogMode(MogModeState.Off);
            form.TestRequested = delegate { }; form.SetTestAvailable(true); Application.DoEvents();
            SavePreview(form, output, "settings-preview.png");
            string error;
            Assert(f.Controller.TryEnter(f.Settings,true,0,out error),error);
            form.SetStatus(f.Controller.State); form.SetMogMode(MogModeState.On); form.SetTestAvailable(false);
            for (int i=0;i<12;i++) { Thread.Sleep(20); Application.DoEvents(); }
            SavePreview(form,output,"mog-on-preview.png");
            Assert(f.Controller.ManualRestore(1,out error),error);
            form.SetStatus(f.Controller.State); form.SetMogMode(MogModeState.Off); form.SetTestAvailable(true);
            for (int i=0;i<12;i++) { Thread.Sleep(20); Application.DoEvents(); }
            ButtonNamed(form,"CompareMode").PerformClick(); Application.DoEvents();
            SavePreview(form, output, "desktop-preview.png");
            ButtonNamed(form,"CompareMode").PerformClick(); Application.DoEvents();
            Assert(form.Width >= 600 && form.Height > 400, "Unexpectedly small settings window");
            CheckControls(form,form.RectangleToScreen(form.ClientRectangle));
            foreach (string page in new[] { "Games", "Preferences", "Appearance" })
            {
                ButtonNamed(form, "Page" + page).PerformClick(); Application.DoEvents();
                CheckControls(form,form.RectangleToScreen(form.ClientRectangle));
                SavePreview(form, output, page.ToLowerInvariant() + "-preview.png");
                if (page == "Appearance")
                {
                    Control card = form.Controls.Find("AccentPalette",true)[0].Parent;
                    using (Bitmap bitmap = new Bitmap(card.Width,card.Height))
                    {
                        card.DrawToBitmap(bitmap,card.ClientRectangle);
                        bitmap.Save(Path.Combine(output,"accent-preview.png"),ImageFormat.Png);
                    }
                }
            }
            SwatchNamed(form,"Orchid").PerformClick();
            ButtonNamed(form,"PageDisplay").PerformClick();
            ((ComboBox)form.Controls.Find("Preview game",true)[0]).SelectedIndex = 1;
            ModePreview banner = (ModePreview)form.Controls.Find("ModePreview",true)[0];
            if (!string.IsNullOrEmpty(sample)) WaitFor(delegate { return banner.HasLogo && banner.HasHero; });
            if (!string.IsNullOrEmpty(sample))
            {
                ArtworkOption(form,"MatchAccent");
                Assert(ButtonNamed(form,"Save").BackColor != Color.FromArgb(197,154,255),"Match did not apply a banner color");
                ButtonNamed(form,"PageAppearance").PerformClick(); SwatchNamed(form,"Orchid").PerformClick();
                ButtonNamed(form,"PageDisplay").PerformClick(); WaitFor(delegate { return banner.HasHero && banner.HasLogo; });
            }
            Assert(banner.AccessibleName.Contains("Beat Saber") && banner.AccessibleName.Contains("144 Hz"), "Selected game preview ignored override");
            Equal(Color.FromArgb(197,154,255), ButtonNamed(form,"Save").BackColor);
            SavePreview(form, output, "beat-saber-preview.png");
            form.Close();
        }
    }
    private static void ExistingFiles()
    {
        string folder = TempFolder();
        try
        {
            SettingsStore store = new SettingsStore(folder);
            FileRecoveryStore recovery = new FileRecoveryStore(Path.Combine(folder,"recovery.ini"));
            string config = "Version=4\nDisplayId64=bGFwdG9w\nTriggers=VRChat.exe|Beat Saber.exe|\n" +
                "Accent=137DB2\nGameMode.5652434841542E455845=1280,720,60\n";
            string record = "Version=1\nDisplayId64=bGFwdG9w\nOriginal=1920,1080,165\nRestore=1920,1080,165\n";
            File.WriteAllText(store.ConfigPath,config); File.WriteAllText(recovery.PathName,record);
            Settings loaded = store.Load(); RecoveryRecord pending = recovery.Load();
            Equal(2,loaded.Triggers.Count); Equal(0x137db2,loaded.AccentRgb);
            Equal(new DisplayMode(1280,720,60),loaded.GameOverrides["VRChat.exe"]);
            Equal(new DisplayMode(1920,1080,165),pending.RestoreMode);
            Equal(config,File.ReadAllText(store.ConfigPath)); Equal(record,File.ReadAllText(recovery.PathName));
        }
        finally { Directory.Delete(folder,true); }
    }

    private static Rectangle BoundsOf(Form form,string name)
    {
        Control item = form.Controls.Find(name,true)[0];
        Assert(item.Visible,name+" is hidden");
        return form.RectangleToClient(item.RectangleToScreen(item.ClientRectangle));
    }
    private static void DashboardRows()
    {
        Fixture f=new Fixture(); f.Settings.Triggers.Add("VRChat.exe");
        using (SettingsForm form=new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
        {
            form.Show(); Application.DoEvents();
            float dpi; using (Graphics g=form.CreateGraphics()) dpi=g.DpiX/96f;
            foreach (int width in new[] { 1010,790,805,545,454,1100 })
            {
                form.ClientSize=new Size((int)(width*dpi),(int)(680*dpi));
                foreach (string page in new[] { "Display","Games","Preferences","Appearance" })
                {
                    ButtonNamed(form,"Page"+page).PerformClick(); Application.DoEvents();
                    Rectangle status=BoundsOf(form,"AutomationStatus"), tools=BoundsOf(form,"FrameTools");
                    Rectangle heading=BoundsOf(form,"PageTitle"), rail=BoundsOf(form,"Navigation");
                    Assert(status.Right<=tools.Left && status.Top<tools.Bottom && status.Bottom>tools.Top,
                        "Status collided with title buttons at "+width);
                    Assert(!status.IntersectsWith(rail) && Math.Abs(status.Left-heading.Left)<=2 &&
                        heading.Top>=tools.Bottom+6*dpi,"Page heading / status alignment at "+width+" on "+page);
                    if (page=="Display")
                    {
                        Rectangle picker=BoundsOf(form,"Preview game");
                        Rectangle master=BoundsOf(form,"MogMode");
                        Assert(picker.Top>=tools.Bottom+6*dpi && picker.Left>=heading.Right+8*dpi &&
                            master.Left>=picker.Right+12*dpi && Math.Abs(master.Right-tools.Right)<=2 &&
                            Math.Abs(master.Top+master.Bottom-picker.Top-picker.Bottom)<=4 &&
                            master.Top>=tools.Bottom+6*dpi && master.Bottom+8*dpi<=BoundsOf(form,"ModePreview").Top,
                            "Crowded Display header at "+width+": "+heading+" "+picker+" "+master+" "+tools);
                        CheckBox toggle=FindCheck(form,"Mog Mode");
                        Assert(toggle.Width>=toggle.GetPreferredSize(Size.Empty).Width,"Mog Mode text clipped");
                    }
                    else Assert(!FindCheck(form,"Mog Mode").Visible,"Master switch visible on "+page);
                    Rectangle footer=BoundsOf(form,"Footer"), close=BoundsOf(form,"CloseDashboard");
                    Rectangle save=BoundsOf(form,"Save"), credit=BoundsOf(form,"StudioCredit");
                    Assert(footer.Contains(credit) && footer.Contains(close) && footer.Contains(save) &&
                        footer.Height<=save.Height+20*dpi && Math.Abs(credit.Top+credit.Bottom-save.Top-save.Bottom)<=4 &&
                        close.Left>=credit.Right+6*dpi && save.Left>=close.Right+8*dpi,
                        "Footer spacing at "+width+": "+footer+" / "+credit+" / "+close+" / "+save);
                }
            }
        }
    }
    private static void CheckChoice(Form form,string name)
    {
        Control choice=form.Controls.Find(name,true)[0];
        Rectangle area=choice.RectangleToScreen(choice.ClientRectangle);
        for (Control parent=choice.Parent;parent!=null;parent=parent.Parent)
        {
            Panel viewport=parent as Panel;
            if (viewport!=null && viewport.AutoScroll) break;
            Rectangle box=parent.RectangleToScreen(parent.ClientRectangle);
            Assert(box.Contains(area),name+" clipped by "+parent.GetType().Name+" "+parent.Name+" at "+area+" / "+box);
        }
    }
    private static void FieldSpacing()
    {
        Fixture f=new Fixture(); f.Settings.Visuals=VisualProfile.High; f.Settings.LightTheme=true;
        f.Settings.Triggers.Add("VRChat.exe"); f.Settings.Triggers.Add("Beat Saber.exe");
        string output=Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
        Directory.CreateDirectory(output);
        using (SettingsForm form=new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application))
        {
            form.Show(); form.TestRequested=delegate { }; form.SetTestAvailable(true); Application.DoEvents();
            float dpi; using (Graphics g=form.CreateGraphics()) dpi=g.DpiX/96f;
            foreach (int width in new[] { 1100,805,545,454,1010 })
            {
                form.ClientSize=new Size((int)(width*dpi),(int)(720*dpi));
                ButtonNamed(form,"PageGames").PerformClick(); Application.DoEvents();
                if (width==1100 || width==545)
                    SavePreview(form,output,width==1100 ? "games-light-preview.png" : "games-small-preview.png");
                Rectangle monitor=BoundsOf(form,"Monitor for this game"), resolution=BoundsOf(form,"Game override resolution");
                Rectangle rate=BoundsOf(form,"Game override refresh rate"), test=BoundsOf(form,"TestOverride");
                foreach (string field in new[] { "Monitor for this game","Game override resolution","Game override refresh rate" })
                    CheckChoice(form,field);
                Assert(rate.Left-resolution.Right>=9*dpi && Math.Abs(rate.Top-resolution.Top)<=1,
                    "Refresh rate crowds the resolution at "+width);
                Assert(width>=1000 ? resolution.Left-monitor.Right>=9*dpi && Math.Abs(monitor.Top-resolution.Top)<=2 :
                    resolution.Top-monitor.Bottom>=12*dpi,"Unexpected monitor arrangement at "+width+" "+monitor+" / "+resolution);
                Assert(test.Top-Math.Max(rate.Bottom,resolution.Bottom)>=10*dpi &&
                    monitor.Top-BoundsOf(form,"LinkArt").Bottom>=12*dpi,"Game actions too close to selectors at "+width);
                Assert(BoundsOf(form,"ImportSteam").Top-BoundsOf(form,"TriggerList").Bottom>=8*dpi,"Import button touches game list");
                ButtonNamed(form,"PageDisplay").PerformClick(); Application.DoEvents();
                foreach (string field in new[] { "Target monitor","Default Mog Mode resolution","Default Mog Mode refresh rate" })
                    CheckChoice(form,field);
                Assert(BoundsOf(form,"TestMode").Left-BoundsOf(form,"PinMode").Right>=8*dpi,"Mode buttons crowded at "+width);
                ButtonNamed(form,"PagePreferences").PerformClick();
                CheckBox captured=(CheckBox)form.Controls.Find("RestoreCaptured",true)[0];
                captured.Checked=false; Application.DoEvents();
                CheckChoice(form,"Custom desktop mode resolution"); CheckChoice(form,"Custom desktop mode refresh rate");
                captured.Checked=true;
            }
        }
    }
    private static void ResponsiveDashboard()
    {
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe"); f.Settings.DownloadArt = false;
        string sample = Environment.GetEnvironmentVariable("VRMOGGER_PREVIEW_STEAM");
        if (string.IsNullOrEmpty(sample)) f.Settings.Visuals = VisualProfile.High;
        string output = Environment.GetEnvironmentVariable("VRMOGGER_TEST_OUTPUT") ?? Path.GetDirectoryName(Application.ExecutablePath);
        using (SettingsForm form = new SettingsForm(f.Settings,f.Displays,delegate { return null; },SystemIcons.Application,false,null,sample))
        {
            form.MogModeRequested=delegate { }; form.SetMogMode(MogModeState.Off);
            form.Show(); Application.DoEvents();
            if (!string.IsNullOrEmpty(sample)) WaitFor(delegate { return ((ModePreview)form.Controls.Find("ModePreview",true)[0]).HasHero; });
            float dpi; using (Graphics g = form.CreateGraphics()) dpi = g.DpiX / 96f;
            foreach (Size size in new[] { new Size(1100,710), new Size(805,595), new Size(545,640), new Size(454,410), new Size(1010,662) })
            {
                form.ClientSize = new Size((int)(size.Width*dpi),(int)(size.Height*dpi)); Application.DoEvents();
                bool compact = size.Width < 790;
                Control rail = form.Controls.Find("Navigation",true)[0];
                Equal(compact ? DockStyle.Top : DockStyle.Left,rail.Dock);
                Button display = ButtonNamed(form,"PageDisplay"), appearance = ButtonNamed(form,"PageAppearance");
                Equal(compact,display.Top == appearance.Top);
                foreach (string page in new[] { "Display","Games","Preferences","Appearance" })
                {
                    Button tab = ButtonNamed(form,"Page"+page);
                    Assert(TextRenderer.MeasureText(tab.Text,tab.Font).Width <= tab.Width, "Truncated navigation: " + page);
                    tab.PerformClick(); Application.DoEvents();
                    Control credit = form.Controls.Find("StudioCredit",true)[0], save = ButtonNamed(form,"Save");
                    Rectangle brand = form.RectangleToClient(credit.RectangleToScreen(credit.ClientRectangle));
                    Rectangle action = form.RectangleToClient(save.RectangleToScreen(save.ClientRectangle));
                    Equal("KELLY LABEL STUDIO x MK2XX2",credit.Text);
                    Assert(credit.Width >= TextRenderer.MeasureText(credit.Text,credit.Font).Width, "Studio credit wrapped or truncated at "+size);
                    Assert(form.ClientRectangle.Contains(brand) && form.ClientRectangle.Contains(action) && brand.Right <= action.Left, "Footer clipped at "+size+" "+page+" client "+form.ClientRectangle+" brand "+brand+" action "+action);
                    if (size.Width == 454)
                    {
                        Control target;
                        switch (page)
                        {
                            case "Display": target = form.Controls.Find("Default Mog Mode resolution",true)[0]; break;
                            case "Games": target = form.Controls.Find("Game override resolution",true)[0]; break;
                            case "Preferences": target = form.Controls.Find("DebugLogging",true)[0]; break;
                            default: target = ButtonNamed(form,"StartTour"); break;
                        }
                        Control ancestor = target.Parent;
                        while (ancestor != null && !(ancestor is Panel && ((Panel)ancestor).AutoScroll)) ancestor = ancestor.Parent;
                        Panel viewport = (Panel)ancestor;
                        Assert(viewport != null && !viewport.HorizontalScroll.Visible,"Unexpected horizontal scroll on "+page);
                        Assert(target.Focus(),"Could not focus "+target.Name); Application.DoEvents();
                        Assert(viewport.RectangleToScreen(viewport.ClientRectangle).Contains(target.RectangleToScreen(target.ClientRectangle)),
                            "Unreachable "+page+" control "+target.RectangleToScreen(target.ClientRectangle)+" in "+viewport.RectangleToScreen(viewport.ClientRectangle));
                        viewport.AutoScrollPosition = Point.Empty; Application.DoEvents();
                    }
                    if (page != "Display") continue;
                    Control monitor = form.Controls.Find("MonitorCard",true)[0], mode = form.Controls.Find("ModeCard",true)[0];
                    Rectangle first = monitor.RectangleToScreen(monitor.ClientRectangle);
                    Rectangle second = mode.RectangleToScreen(mode.ClientRectangle);
                    if (size.Width >= 1000 && size.Height >= 660)
                    {
                        Panel pageView = monitor.Parent.Parent.Parent as Panel;
                        Assert(pageView != null && pageView.AutoScroll && !pageView.VerticalScroll.Visible,
                            "Desktop display page should fit without a scrollbar at " + size);
                    }
                    bool sideBySide = size.Width - (compact ? 0 : 195) >= 735;
                    Assert(sideBySide ? second.Left >= first.Right : second.Top >= first.Bottom, "Display fields overlap at "+size);
                }
                display.PerformClick(); Application.DoEvents();
                if (size.Width == 545 || size.Width == 454)
                {
                    if (!string.IsNullOrEmpty(sample)) WaitFor(delegate { return ((ModePreview)form.Controls.Find("ModePreview",true)[0]).HasHero; });
                    SavePreview(form,output,size.Width == 545 ? "compact-preview.png" : "minimum-preview.png");
                }
                if (size.Width == 1010)
                {
                    ButtonNamed(form,"Theme").PerformClick(); Application.DoEvents();
                    if (!string.IsNullOrEmpty(sample)) WaitFor(delegate { return ((ModePreview)form.Controls.Find("ModePreview",true)[0]).HasHero; });
                    SavePreview(form,output,"light-preview.png");
                }
            }
        }
    }

    private static void SavePreview(Form form, string output, string file)
    {
        Control surface = form.Controls[0];
        using (Bitmap bitmap = new Bitmap(surface.Width, surface.Height))
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                surface.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            else
            {
                // Mono DrawToBitmap traverses hidden pages with zero-sized child controls.
                using (Graphics g = Graphics.FromImage(bitmap))
                    g.CopyFromScreen(surface.PointToScreen(Point.Empty), Point.Empty, bitmap.Size);
            }
            bitmap.Save(Path.Combine(output, file), System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    private static void ArtworkOption(Form form, string name)
    {
        Button options = ButtonNamed(form,"ArtworkOptions"); options.PerformClick(); Application.DoEvents();
        Assert(options.ContextMenuStrip.Visible && options.ContextMenuStrip.Items[name].Enabled,"Unavailable artwork action: "+name);
        options.ContextMenuStrip.Items[name].PerformClick(); options.ContextMenuStrip.Close();
    }
    private static AccentSwatch SwatchNamed(Form form, string name) { return (AccentSwatch)form.Controls.Find("Accent"+name,true)[0]; }
    private static Button ButtonNamed(Form form, string name) { return (Button)form.Controls.Find(name, true)[0]; }
    private static void DashboardEdits()
    {
        Fixture f = new Fixture(); Settings saved = null;
        using (SettingsForm form = new SettingsForm(f.Settings, f.Displays, delegate(Settings value) { saved = value; return null; }, SystemIcons.Application))
        {
            form.Show(); Application.DoEvents();
            Button compare = ButtonNamed(form, "CompareMode"); compare.PerformClick();
            Assert(compare.Text.Contains("Mog Mode"), "Desktop comparison was not shown");
            if (InterfaceMotion.Allowed(VisualProfile.Balanced)) ArtworkOption(form,"Flyby");
            ButtonNamed(form, "Theme").PerformClick();
            ButtonNamed(form, "PageGames").PerformClick(); ButtonNamed(form,"AddGame").PerformClick(); ButtonNamed(form, "AddVRChat").PerformClick();
            ButtonNamed(form, "AddVRChat").PerformClick(); ButtonNamed(form, "AddBeatSaber").PerformClick();
            ComboBox size = (ComboBox)form.Controls.Find("Game override resolution", true)[0]; size.SelectedItem = "1920 × 1080";
            ComboBox rate = (ComboBox)form.Controls.Find("Game override refresh rate",true)[0]; rate.SelectedItem = Desktop;
            ButtonNamed(form, "Save").PerformClick();
            Assert(saved != null && saved.LightTheme, "Theme or save failed"); Equal(2, saved.Triggers.Count);
            Equal(Game, saved.ModeFor("VRChat.exe")); Equal(Desktop, saved.ModeFor("Beat Saber.exe")); Equal(0, f.Displays.Writes.Count);
        }
    }
    private static void DashboardCancel()
    {
        Fixture f = new Fixture(); f.Settings.Triggers.Add("VRChat.exe"); f.Settings.GameOverrides["VRChat.exe"] = Desktop;
        bool saved = false;
        using (SettingsForm form = new SettingsForm(f.Settings, f.Displays, delegate(Settings value) { saved = true; return null; }, SystemIcons.Application))
        {
            form.Show(); Application.DoEvents(); ButtonNamed(form, "Theme").PerformClick();
            ButtonNamed(form, "PageGames").PerformClick(); ButtonNamed(form, "Remove").PerformClick();
            ((Button)form.CancelButton).PerformClick();
            Assert(!saved && !f.Settings.LightTheme, "Cancel committed edits"); Equal(1, f.Settings.Triggers.Count);
            Equal(Desktop, f.Settings.ModeFor("VRChat.exe")); Equal(0, f.Displays.Writes.Count);
        }
    }
    private static void CheckControls(Control root, Rectangle available)
    {
        Panel scroll = root as Panel;
        if (scroll != null && scroll.AutoScroll)
        {
            Assert(!scroll.HorizontalScroll.Visible,"Unexpected horizontal scrolling on " + scroll.Name);
            Rectangle viewport = scroll.RectangleToScreen(scroll.ClientRectangle);
            Rectangle content = scroll.RectangleToScreen(scroll.DisplayRectangle);
            available = new Rectangle(viewport.Left,content.Top,viewport.Width,content.Height);
        }
        Rectangle tolerance = Rectangle.Inflate(available,2,2);
        foreach (Control c in root.Controls)
        {
            if (!c.Visible) continue;
            Rectangle rect = c.RectangleToScreen(c.ClientRectangle);
            Assert(tolerance.Contains(rect),"Control clipped: " + c.GetType().Name + " " + c.Name + " " + c.Text + " at " + rect + " within " + available);
            CheckControls(c,available);
        }
    }
}
