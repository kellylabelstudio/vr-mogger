using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VRMogger
{
    internal static class StartupManager
    {
        private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        public static string Read()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Key, false))
                return key == null ? null : key.GetValue("VRMogger") as string;
        }
        public static void Write(string command)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (key == null) throw new IOException("Could not open your Windows startup settings.");
                if (command == null) key.DeleteValue("VRMogger", false);
                else key.SetValue("VRMogger", command, RegistryValueKind.String);
            }
        }
        public static string Command { get { return "\"" + Application.ExecutablePath + "\" --minimized"; } }
    }

    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        public Action Pressed, OpenDashboard, DisplaysChanged;
        private const int CheckDisplays = 0x8056;
        private bool checkPosted;
        private const int OpenSettings = 0x8055;
        private const string Endpoint = "VRMogger.UpdateEndpoint.1";
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindow(string type,string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(uint id);
        internal static bool Reopen()
        {
            for (int i = 0; i < 12; i++)
            {
                IntPtr target = FindWindow(null,Endpoint);
                if (target != IntPtr.Zero)
                {
                    uint id; GetWindowThreadProcessId(target,out id); AllowSetForegroundWindow(id);
                    return PostMessage(target,OpenSettings,IntPtr.Zero,IntPtr.Zero);
                }
                System.Threading.Thread.Sleep(50);
            }
            return false;
        }
        public Action SessionEnding;
        // Setup asks this window for a graceful exit. An active session or draft gets priority.
        internal const int UpdateRequest = 0x8053, FinishUpdateExit = 0x8054;
        internal Func<bool,int> PrepareUpdate;
        internal Action UpdateExit;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        public HotkeyWindow() { CreateHandle(new CreateParams { Caption = Endpoint }); }
        protected override void WndProc(ref Message message)
        {
            if ((message.Msg == 0x007e || message.Msg == 0x0219) && DisplaysChanged != null && !checkPosted)
                checkPosted = PostMessage(Handle,CheckDisplays,IntPtr.Zero,IntPtr.Zero);
            if (message.Msg == CheckDisplays) { checkPosted = false; if (DisplaysChanged != null) DisplaysChanged(); return; }
            if (message.Msg == OpenSettings && OpenDashboard != null) { OpenDashboard(); return; }
            if (message.Msg == UpdateRequest && PrepareUpdate != null)
            {
                bool close = message.WParam == new IntPtr(1);
                int status = PrepareUpdate(close);
                if (close && status == 1) PostMessage(Handle,FinishUpdateExit,IntPtr.Zero,IntPtr.Zero);
                message.Result = new IntPtr(status); return;
            }
            if (message.Msg == FinishUpdateExit && UpdateExit != null) { UpdateExit(); return; }
            if (message.Msg == 0x0312 && message.WParam.ToInt32() == 9000 && Pressed != null) Pressed();
            if (message.Msg == 0x0016 && message.WParam != IntPtr.Zero && SessionEnding != null) SessionEnding();
            base.WndProc(ref message);
        }
        public void Dispose() { DestroyHandle(); }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly NativeDisplayService displays = new NativeDisplayService();
        private readonly SettingsStore store;
        private readonly FileRecoveryStore recovery;
        private readonly MonitorSessions controller;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Icon icon;
        private NotifyIcon tray;
        private Timer timer;
        private HotkeyWindow hotkey;
        private Settings settings;
        private ToolStripMenuItem favorites, statusItem, enterItem, restoreItem, pauseItem, recoveryItem;
        private SettingsForm dashboard;

        private NowPlaying media;
        private GameWatcher mediaWatcher;
        private readonly Settings vrchatOnly = new Settings { Triggers = new List<string> { "VRChat.exe" } };
        private bool vrchatRunning;
        private string lastTrigger, shownStatus;
        private AutomationStatus connection;
        private bool offerTour, updateClosing, initialized, disposed;
        private bool settingsOpen, closing, ending, setupNeeded, defaultConnected;
        private string invalidConfigBackup, lastError;
        private long lastErrorAt;

        public TrayContext(bool login)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VRMogger");
            store = new SettingsStore(folder);
            recovery = new FileRecoveryStore(Path.Combine(folder, "recovery.ini"));
            controller = new MonitorSessions(displays,folder);
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? (Icon)SystemIcons.Application.Clone();
            bool firstRun = !File.Exists(store.ConfigPath);
            string loadError = null;
            try { settings = store.Load(); }
            catch (Exception ex)
            {
                if (!IsFileReadError(ex)) throw;
                settings = new Settings(); loadError = ex.Message;
                invalidConfigBackup = store.ConfigPath + ".unreadable-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            }
            offerTour = FirstLaunch.ShouldOfferWelcome(folder);
            if (firstRun && !File.Exists(recovery.PathName) && !controller.HasSession && !controller.RecoveryNeedsAttention)
            {
                try { if (FirstLaunch.Configure(settings, displays)) store.Save(settings); }
                catch (Exception ex) { loadError = ex.Message; }
            }
            setupNeeded = string.IsNullOrEmpty(settings.DisplayId) || loadError != null;
            if (string.IsNullOrEmpty(settings.DisplayId))
                foreach (DisplayTarget target in displays.GetDisplays()) if (target.IsPrimary) { settings.DisplayId = target.Id; break; }
            controller.Configure(settings);
            connection = MonitorSessions.CheckTargets(settings,displays,out defaultConnected);
            BuildTray();
            controller.Error += Report;
            controller.Changed += UpdateStatus;
            RecoverOnStartup();
            if (setupNeeded) { string ignored; controller.SetPaused(true, clock.ElapsedMilliseconds, out ignored); }
            if (firstRun && loadError != null) MessageBox.Show("Automatic setup could not finish. Review your monitor and save your settings.\n\n" + loadError, "VR Mogger", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (loadError != null) MessageBox.Show("Your saved settings could not be read, so automation is paused.\n\n" + loadError + "\n\nReview and save Settings to continue. The original file will be backed up before it is replaced.", "VR Mogger", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            hotkey = new HotkeyWindow { Pressed = ToggleMode, OpenDashboard = ShowSettings, DisplaysChanged = RefreshConnections, SessionEnding = OnSessionEnding, PrepareUpdate = PrepareUpdate,
                UpdateExit = delegate {
                    if (!updateClosing) return;
                    store.Log(settings,"Installer shutdown dispatched.");
                    if (dashboard != null) dashboard.Close();
                    ExitThread();
                } };
            if (!NativeMethods.RegisterHotKey(hotkey.Handle, 9000, 0x4000 | 0x0002 | 0x0001, 0x78))
                Report("Ctrl+Alt+F9 is already in use. The tray's Switch and Restore controls still work.");
            timer = new Timer { Interval = 2000 };
            timer.Tick += delegate { Poll(); };
            UpdateStatus();
            initialized = true;
            if (ShowDashboardAtLaunch(firstRun,setupNeeded,login,settings.StartMinimized)) Application.Idle += ShowInitialSettings;
            Poll();
        }

        internal static bool ShowDashboardAtLaunch(bool firstRun,bool setupNeeded,bool login,bool trayAtLogin)
        { return firstRun || setupNeeded || !login || !trayAtLogin; }

        private void ShowInitialSettings(object sender, EventArgs args)
        {
            Application.Idle -= ShowInitialSettings;
            ShowSettings();
        }

        private static bool IsFileReadError(Exception error)
        {
            return error is FormatException || error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is OverflowException || error is System.Security.SecurityException ||
                error is KeyNotFoundException;
        }

        private void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            statusItem = new ToolStripMenuItem("Ready",null,delegate { ShowSettings(); }); menu.Items.Add(statusItem);
            menu.Items.Add("Settings...", null, delegate { ShowSettings(); });
            menu.Items.Add(new ToolStripSeparator());
            enterItem = new ToolStripMenuItem("Switch to Mog Mode", null, delegate { EnterManually(); }); menu.Items.Add(enterItem);
            favorites = new ToolStripMenuItem("Pinned modes"); menu.Items.Add(favorites);
            menu.Opening += delegate { RefreshPins(); };
            restoreItem = new ToolStripMenuItem("Restore desktop now", null, delegate { RestoreManually(); }); menu.Items.Add(restoreItem);
            pauseItem = new ToolStripMenuItem("Pause automation", null, delegate {
                lock (controller) { string error; if (!controller.SetPaused(!controller.IsPaused, clock.ElapsedMilliseconds, out error)) Report(error); }
                Poll();
            }); menu.Items.Add(pauseItem);
            recoveryItem = new ToolStripMenuItem("Resolve saved recovery...", null, delegate { RecoverOnStartup(); }); menu.Items.Add(recoveryItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("About", null, delegate {
                MessageBox.Show("VR Mogger 1.7.0-beta.7\nKelly Label Studio x MK2XX2\n\nOpen source under the MIT license.\nSteam artwork downloads are optional.\n\nCtrl+Alt+F9: switch / restore\n\nA lower desktop mode does not guarantee higher VR FPS.", "About VR Mogger", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            menu.Items.Add("Exit", null, delegate { ExitSafely(); });
            StudioMenu.Apply(menu,settings.LightTheme,Color.FromArgb(unchecked((int)0xff000000) | settings.AccentRgb));
            tray = new NotifyIcon { Icon = icon, Visible = true, Text = "VR Mogger", ContextMenuStrip = menu };
            tray.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowSettings(); };
        }

        private void RefreshPins()
        {
            while (favorites.DropDownItems.Count > 0) favorites.DropDownItems[0].Dispose();
            favorites.Visible = settings.Favorites.Count != 0;
            if (!favorites.Visible) return;
            IList<DisplayTarget> monitors = displays.GetDisplays();
            Dictionary<string,IList<DisplayMode>> supported = new Dictionary<string,IList<DisplayMode>>(StringComparer.OrdinalIgnoreCase);
            foreach (FavoriteMode pin in settings.Favorites)
            {
                DisplayTarget target = System.Linq.Enumerable.FirstOrDefault(monitors,m => string.Equals(m.Id,pin.DisplayId,StringComparison.OrdinalIgnoreCase));
                ToolStripItem item = favorites.DropDownItems.Add((target == null ? "Disconnected" : target.Name) + " · " + pin.Mode);
                IList<DisplayMode> modes = null;
                if (target != null && !supported.TryGetValue(target.Id,out modes)) supported[target.Id] = modes = displays.GetModes(target.Id);
                item.Enabled = modes != null && modes.Contains(pin.Mode) && !controller.HasSession && !setupNeeded && !controller.RecoveryNeedsAttention;
                item.Click += delegate {
                    Settings manual = settings.Copy(); manual.DisplayId = pin.DisplayId; manual.GameMode = pin.Mode; manual.RestoreCapturedMode = true;
                    string error; if (!controller.TryEnter(manual,true,clock.ElapsedMilliseconds,out error)) Report(error);
                    UpdateStatus();
                };
            }
        }
        private void RecoverOnStartup()
        {
            lock (controller)
            {
                if (controller.Other.NeedsRecovery)
                {
                    DialogResult answer = MessageBox.Show("VR Mogger has an unfinished session with secondary displays turned off.\n\nYes restores the Windows display layout. No keeps the current layout and clears this reminder. Cancel keeps recovery pending.",
                        "Restore other displays",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
                    if (answer == DialogResult.Cancel) return;
                    if (answer == DialogResult.No)
                    {
                        try { controller.Other.Forget(); }
                        catch (Exception ex) { Report("Could not clear the display reminder. " + ex.Message); return; }
                    }
                    else
                    {
                        string error;
                        if (!controller.Other.Restore(out error)) { Report(error); return; }
                    }
                }
                foreach (MonitorSessions.Slot slot in controller.Slots)
                {
                    SessionController session = slot.Session;
                    if (session.IsActive || (!session.HasSession && !session.RecoveryNeedsAttention)) continue;
                    try
                    {
                        RecoveryRecord pending = session.LoadRecovery();
                        if (pending == null) continue;
                        slot.Id = pending.DisplayId;
                        DialogResult answer = MessageBox.Show("VR Mogger saved an unfinished display session.\n\nRestore " + pending.RestoreMode + " on monitor " + pending.DisplayId + "?\n\nYes: attempt restoration.\nNo: keep the current display mode and discard the recovery record.", "Restore previous display session", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
                        string error;
                        if (answer == DialogResult.Yes) { if (!session.TryRestore(clock.ElapsedMilliseconds, out error)) Report(error); }
                        else if (!session.DiscardRecovery(out error)) Report(error);
                    }
                    catch (Exception ex)
                    {
                        if (!IsFileReadError(ex)) throw;
                        if (MessageBox.Show("The recovery record could not be read. No display changes have been made.\n\n" + ex.Message + "\n\nDiscard the unreadable recovery record? Choose No to leave automation blocked.", "Recovery needs attention", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                        { string error; if (!session.DiscardRecovery(out error)) Report(error); }
                    }
                }
            }
            UpdateStatus();
        }

        private void Poll()
        {
            if (closing || ending) return;
            try
            {
                bool watch = !controller.IsPaused && !setupNeeded && !controller.RecoveryNeedsAttention;
                lock (controller) lastTrigger = controller.Poll(watch,clock.ElapsedMilliseconds);
                if (settings.ShareMedia)
                {
                    if (mediaWatcher == null) mediaWatcher = new GameWatcher();
                    vrchatRunning = mediaWatcher.Match(vrchatOnly,vrchatRunning,controller.Scan) != null;
                    if (vrchatRunning && media == null) media = new NowPlaying(Report);
                    if (media != null) media.SetActive(vrchatRunning);
                }
            }
            catch (Exception ex) { Report("Could not check the current session. " + ex.Message); }
            UpdateStatus();
        }

        private void Schedule()
        {
            if (timer == null || ending || closing) return;
            bool watch = !setupNeeded && !controller.IsPaused && settings.Triggers.Count > 0;
            timer.Enabled = settings.ShareMedia || (!controller.RecoveryNeedsAttention && watch) || (controller.HasSession && !controller.Other.AwaitingDecision);
            int interval = controller.HasSession ? 2000 : 5000;
            if (timer.Interval != interval) timer.Interval = interval;
        }
        private void EnterManually()
        {
            if (setupNeeded || controller.RecoveryNeedsAttention) { Report("Review your display settings or recovery before switching modes."); return; }
            lock (controller)
            { string error; if (!controller.TryEnter(settings, true, clock.ElapsedMilliseconds, out error)) Report(error); }
            UpdateStatus();
        }
        private void RestoreManually()
        {
            if (controller.Other.AwaitingDecision) { RecoverOnStartup(); return; }
            Poll();
            lock (controller)
            { string error; if (!controller.ManualRestore(clock.ElapsedMilliseconds, out error)) Report(error); }
            UpdateStatus();
        }
        private void ToggleMode()
        { if (controller.HasSession || controller.Other.NeedsRecovery) RestoreManually(); else EnterManually(); }

        private string SaveSettings(Settings candidate)
        {
            string previousStartup = null; bool startupRead = false, startupWritten = false;
            try
            {
                if (invalidConfigBackup != null)
                {
                    if (File.Exists(store.ConfigPath)) File.Copy(store.ConfigPath, invalidConfigBackup, false);
                    invalidConfigBackup = null;
                }
                if (candidate.Autostart != settings.Autostart || candidate.Autostart)
                {
                    previousStartup = StartupManager.Read(); startupRead = true;
                    StartupManager.Write(candidate.Autostart ? StartupManager.Command : null); startupWritten = true;
                }
                store.Save(candidate);
            }
            catch (Exception ex)
            {
                string error = ex.Message;
                if (startupRead && startupWritten)
                    try { StartupManager.Write(previousStartup); }
                    catch (Exception rollback) { error += "\nThe previous startup setting could not be restored: " + rollback.Message; }
                return error;
            }
            if (!candidate.ShareMedia) StopMedia();
            lastTrigger = null; settings = candidate; controller.Configure(settings);
            connection = MonitorSessions.CheckTargets(settings,displays,out defaultConnected); shownStatus = null;
            StudioMenu.Apply(tray.ContextMenuStrip,settings.LightTheme,Color.FromArgb(unchecked((int)0xff000000) | settings.AccentRgb));
            if (setupNeeded)
            {
                setupNeeded = false;
                lock (controller) { string error; if (!controller.SetPaused(false, clock.ElapsedMilliseconds, out error)) Report(error); }
            }
            lastError = null; UpdateStatus(); store.Log(settings, "Settings saved."); return null;
        }
        private int PrepareUpdate(bool close)
        {
            store.Log(settings,close ? "Installer requested shutdown." : "Installer queried idle state.");
            if (updateClosing) return 1;
            if (!initialized || controller.RecoveryNeedsAttention || ending) return 3;
            if (settingsOpen && (dashboard == null || !dashboard.CanCloseForUpdate)) return 3;
            if (controller.HasSession) return 2;
            // A game can launch between normal watcher ticks. Recheck on installer requests only.
            if (!setupNeeded && !controller.IsPaused && settings.Triggers.Count != 0)
            {
                try { if (controller.GameRunning()) return 2; }
                catch (Exception ex) { store.Log(settings,"Upgrade check: " + ex.Message); return 3; }
            }
            if (!close) return 1;
            updateClosing = closing = true;
            if (timer != null) timer.Stop();
            return 1;
        }

        private void TestMode(string id, DisplayMode mode)
        {
            string error;
            if (!controller.BeginTest(id,mode,delegate { return clock.ElapsedMilliseconds; },out error))
            { UpdateStatus(); MessageBox.Show(dashboard,error,"Test display mode",MessageBoxButtons.OK,MessageBoxIcon.Information); return; }
            bool keep = false;
            try { keep = dashboard.ConfirmMode(mode,delegate { return controller.TestSecondsLeft(clock.ElapsedMilliseconds); }); }
            finally
            {
                if (!controller.FinishTest(keep,clock.ElapsedMilliseconds,out error)) Report(error);
                UpdateStatus();
            }
        }
        private void ShowSettings()
        {
            if (closing || ending) return;
            if (settingsOpen)
            {
                if (dashboard != null && !dashboard.IsDisposed)
                {
                    if (dashboard.WindowState == FormWindowState.Minimized) dashboard.WindowState = FormWindowState.Normal;
                    dashboard.Activate();
                }
                return;
            }
            settingsOpen = true;
            try
            {
                using (dashboard = new SettingsForm(settings, displays, SaveSettings, icon, offerTour, lastTrigger))
                {
                    dashboard.TestRequested = TestMode; dashboard.RefreshConnections = RefreshConnections;
                    dashboard.MogModeRequested = ToggleMode;
                    RefreshConnections();
                    dashboard.WelcomeDismissed = delegate {
                        offerTour = false;
                        try { FirstLaunch.RememberWelcome(store.DirectoryPath); }
                        catch (Exception ex) { if (!IsFileReadError(ex)) throw; store.Log(settings,"Welcome preference: " + ex.Message); }
                    };
                    dashboard.ShowDialog();
                }
            }
            finally { dashboard = null; settingsOpen = false; }
            UpdateStatus();
        }
        private void StopMedia()
        {
            if (media != null) { media.Dispose(); media = null; }
            if (mediaWatcher != null) { mediaWatcher.Dispose(); mediaWatcher = null; }
            vrchatRunning = false;
        }
        private void Report(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            store.Log(settings, message);
            if ((message == lastError && clock.ElapsedMilliseconds - lastErrorAt < 30000) || ending || closing) return;
            lastError = message; lastErrorAt = clock.ElapsedMilliseconds;
            if (tray != null) tray.ShowBalloonTip(6000, "VR Mogger", message, ToolTipIcon.Warning);
        }
        private void RefreshConnections()
        {
            if (closing || ending) return;
            connection = MonitorSessions.CheckTargets(settings,displays,out defaultConnected);
            if (dashboard != null && !dashboard.IsDisposed) dashboard.RefreshDesktopReadout();
            UpdateStatus();
        }
        private void UpdateStatus()
        {
            if (tray == null || closing || ending) return;
            Schedule();
            AutomationStatus state = controller.Describe(setupNeeded,settings.Triggers.Count > 0,connection);
            string status = state.Summary;
            if (dashboard != null && !dashboard.IsDisposed)
            {
                dashboard.SetStatus(state);
                dashboard.SetMogMode(controller.MasterSwitch(defaultConnected && !setupNeeded));
                dashboard.SetTestAvailable(!controller.HasSession && !controller.RecoveryNeedsAttention && !ending);
            }
            if (shownStatus != status)
            {
                shownStatus = status;
                statusItem.Text = status;
                statusItem.ForeColor = SystemInformation.HighContrast ? SystemColors.MenuText : state.Ink(settings.LightTheme);
                string tip = "VR Mogger - " + status;
                tray.Text = tip.Substring(0, Math.Min(63, tip.Length));
            }
            enterItem.Enabled = !controller.HasSession && !controller.RecoveryNeedsAttention && !setupNeeded;
            restoreItem.Enabled = controller.HasSession || controller.Other.NeedsRecovery;
            recoveryItem.Visible = controller.RecoveryNeedsAttention;
            pauseItem.Text = controller.IsPaused ? "Resume automation" : "Pause automation";
        }
        private void ExitSafely()
        {
            lock (controller)
            {
                string error;
                if (!controller.TryRestore(clock.ElapsedMilliseconds, out error) &&
                    MessageBox.Show("The display could not be fully restored.\n\n" + error + "\n\nExit anyway? The recovery record will be kept for next launch. Choose No to keep VR Mogger running and retry.", "VR Mogger", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            closing = true; if (timer != null) timer.Stop(); ExitThread();
        }
        private void OnSessionEnding()
        {
            ending = true;
            lock (controller) { string error; if (!controller.TryRestore(clock.ElapsedMilliseconds, out error)) store.Log(settings, "Session ending: " + error); }
        }
        internal void RestoreAfterUnexpectedError()
        {
            try { lock (controller) { string ignored; controller.TryRestore(clock.ElapsedMilliseconds, out ignored); } }
            catch { /* The pre-change recovery record remains on disk. */ }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                Application.Idle -= ShowInitialSettings;
                closing = true;
                if (timer != null) { timer.Stop(); timer.Dispose(); }
                if (hotkey != null) { NativeMethods.UnregisterHotKey(hotkey.Handle, 9000); hotkey.Dispose(); }
                if (tray != null) { tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); }
                StopMedia(); controller.Dispose(); icon.Dispose(); clock.Stop();
            }
            base.Dispose(disposing);
        }
    }
}
