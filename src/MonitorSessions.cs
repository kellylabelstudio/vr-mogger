using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VRMogger
{
    internal enum MogModeState { Unavailable, Off, On, RestorePending }

    // Every target has its own journal, display capture and restore deadline.
    internal sealed class MonitorSessions : IDisposable
    {
        internal sealed class Slot
        {
            internal string Id;
            internal SessionController Session;
            internal Settings Profile;
            internal bool WatchFailed;
            internal readonly GameWatcher Watcher = new GameWatcher();
        }
        private readonly IDisplayService displays;
        private readonly string folder;
        internal readonly OtherDisplays Other;
        private Settings configured;
        private string customTarget;
        private DisplayMode customMode;
        private readonly List<Slot> slots = new List<Slot>();
        internal GameWatcher.ProcessScan Scan { get; private set; }
        private readonly Func<Slot,string> matchGame;
        private SessionController trial;
        private int summaryCount;
        private AutomationStatus multiStatus;
        internal Action Changed;
        internal Action<string> Error;
        internal bool IsPaused { get; private set; }
        internal IEnumerable<Slot> Slots { get { return slots.ToArray(); } }
        internal bool HasSession { get { return slots.Exists(s => s.Session.HasSession); } }
        internal bool RecoveryNeedsAttention { get { return Other.NeedsRecovery || slots.Exists(s => s.Session.RecoveryNeedsAttention); } }
        internal MogModeState MasterSwitch(bool canStart)
        {
            // A ten-second test has its own confirmation. A startup recovery requires an explicit decision.
            if (trial != null || Other.AwaitingDecision) return MogModeState.Unavailable;
            if (slots.Exists(s => s.Session.IsActive)) return MogModeState.On;
            if (HasSession || Other.NeedsRecovery) return MogModeState.RestorePending;
            return canStart && !RecoveryNeedsAttention ? MogModeState.Off : MogModeState.Unavailable;
        }

        internal AutomationStatus Describe(bool setupNeeded,bool hasGames,AutomationStatus connection)
        {
            if (RecoveryNeedsAttention) return AutomationStatus.Recovery;
            if (setupNeeded) return AutomationStatus.Setup;
            int activeCount = 0; AutomationStatus live = null, idle = AutomationStatus.Ready;
            foreach (Slot slot in slots)
            {
                AutomationStatus state = slot.Session.State;
                if (state == AutomationStatus.RestoreFailed) return state;
                if (slot.WatchFailed || state == AutomationStatus.ModeFailed)
                    idle = slot.WatchFailed ? AutomationStatus.WatchFailed : state;
                else if (slot.Profile != null && idle == AutomationStatus.Ready && state == AutomationStatus.Held) idle = state;
                if (slot.Session.HasSession) { activeCount++; live = state; }
            }
            if (connection != null && connection.Tone == StatusTone.NotReady) return connection;
            if (idle.Tone == StatusTone.NotReady) return idle;
            if (IsPaused && activeCount == 0) return AutomationStatus.Paused;
            if (connection != null) return connection;
            if (activeCount > 1)
            {
                if (activeCount != summaryCount) { summaryCount = activeCount; multiStatus = AutomationStatus.Working("In game",activeCount + " monitor sessions"); }
                return multiStatus;
            }
            if (live != null) return live;
            return hasGames ? idle : AutomationStatus.NoGames;
        }
        internal static AutomationStatus CheckTargets(Settings settings,IDisplayService displays)
        {
            bool ignored;
            return CheckTargets(settings,displays,out ignored);
        }
        internal static AutomationStatus CheckTargets(Settings settings,IDisplayService displays,out bool defaultConnected)
        {
            defaultConnected = false;
            try {
                HashSet<string> available = new HashSet<string>(displays.GetDisplays().Select(d => d.Id),StringComparer.OrdinalIgnoreCase);
                defaultConnected = available.Contains(settings.DisplayId);
                HashSet<string> targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(settings.DisplayId)) targets.Add(settings.DisplayId);
                foreach (string game in settings.Triggers)
                {
                    string id = settings.DisplayFor(game);
                    if (!string.IsNullOrEmpty(id)) targets.Add(id);
                }
                if (targets.IsSubsetOf(available)) return null;
                return targets.Overlaps(available) ? AutomationStatus.PartialConnection : AutomationStatus.Disconnected;
            }
            catch (Exception) { return AutomationStatus.DisplayError; }
        }
        internal MonitorSessions(IDisplayService displayService,string directory,IOutputControl outputs=null)
        {
            displays = displayService; folder = directory; matchGame = Match;
            Other = new OtherDisplays(displayService,directory,outputs ?? new WindowsOutputs());
            if (!Directory.Exists(folder)) return;
            List<string> paths = new List<string>(Directory.GetFiles(folder,"monitor-*.recovery"));
            string legacy = Path.Combine(folder,"recovery.ini");
            if (File.Exists(legacy)) paths.Insert(0,legacy);
            foreach (string path in paths)
            {
                Slot slot = Add(null,path);
                try { RecoveryRecord item = slot.Session.LoadRecovery(); if (item != null) slot.Id = item.DisplayId; }
                catch (Exception) { if (!slot.Session.RecoveryNeedsAttention) throw; }
            }
        }
        private Slot Add(string id,string path)
        {
            Slot slot = new Slot { Id = id, Session = new SessionController(displays,new FileRecoveryStore(path)) };
            slot.Session.BeforeApply = delegate(Settings next) {
                if (trial != null || Other.Pending || configured == null || configured.OffDisplays.Count == 0 ||
                    slots.Exists(s=>s!=slot && s.Session.HasSession)) return;
                try { Other.Begin(configured,next.DisplayId); }
                catch (Exception ex)
                {
                    if (Other.Pending) throw;
                    if (Error != null) Error("Extra screens stayed on. " + ex.Message);
                }
            };
            slot.Session.BeforeRestore = delegate {
                if (!Other.Pending) return null;
                if (slots.Exists(s=>s!=slot && s.Session.IsActive))
                {
                    // A custom preset on the default display may finish before a second session.
                    // Reapply it after restoring the original arrangement on the final exit.
                    if (slot.Session.HasCustomRestore)
                    { customTarget=slot.Id; customMode=slot.Session.PendingRestore; }
                    return null;
                }
                string error;
                if (!Other.Restore(out error)) return error;
                if (customTarget!=null && !string.Equals(customTarget,slot.Id,StringComparison.OrdinalIgnoreCase))
                {
                    string target=customTarget; customTarget=null;
                    if (!displays.TryApply(target,customMode,out error) && Error!=null) Error(error);
                }
                customTarget=null;
                return null;
            };
            slot.Session.Changed += delegate { if (Changed != null) Changed(); };
            slot.Session.Error += delegate(string message) { if (Error != null) Error(message); };
            slots.Add(slot);
            if (IsPaused) { string ignored; slot.Session.SetPaused(true,0,out ignored); }
            return slot;
        }
        private Slot ForDisplay(string id)
        {
            Slot existing = slots.FirstOrDefault(s => string.Equals(s.Id,id,StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            string hash;
            using (SHA256 sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id.ToUpperInvariant()))).Replace("-","");
            return Add(id,Path.Combine(folder,"monitor-" + hash + ".recovery"));
        }
        internal void Configure(Settings settings)
        {
            configured = settings;
            Scan = new GameWatcher.ProcessScan(settings);
            foreach (Slot slot in slots) { slot.Profile = null; slot.WatchFailed = false; slot.Session.ClearEntryFailure(); slot.Watcher.Dispose(); }
            foreach (string game in settings.Triggers)
            {
                string id = settings.DisplayFor(game);
                if (string.IsNullOrWhiteSpace(id)) continue;
                Slot slot = ForDisplay(id);
                if (slot.Profile == null)
                {
                    slot.Profile = settings.Copy(); slot.Profile.Triggers.Clear(); slot.Profile.DisplayId = id;
                    if (!string.Equals(id,settings.DisplayId,StringComparison.OrdinalIgnoreCase)) slot.Profile.RestoreCapturedMode = true;
                }
                slot.Profile.Triggers.Add(game);
            }
        }
        internal string Poll(bool watch,long now)
        { Scan.BeginPoll(); return Poll(watch,now,matchGame); }
        private string Match(Slot slot) { return slot.Watcher.Match(slot.Profile,slot.Session.IsActive,Scan); }
        internal string Poll(bool watch,long now,Func<Slot,string> match)
        {
            if (Other.AwaitingDecision) return null;
            string first = null;
            foreach (Slot slot in slots)
            {
                try {
                    string running = watch && slot.Profile != null ? match(slot) : null;
                    slot.WatchFailed = false;
                    if (first == null) first = running;
                    if (slot.Profile != null || slot.Session.HasSession) slot.Session.Tick(running,slot.Profile ?? Empty,now);
                } catch (Exception ex) { slot.WatchFailed = true; if (Error != null) Error("Monitor check failed. " + ex.Message); }
            }
            return first;
        }
        private static readonly Settings Empty = new Settings();
        internal bool GameRunning()
        {
            Scan.BeginPoll();
            foreach (Slot slot in slots)
                if (slot.Profile != null && slot.Watcher.Match(slot.Profile,false,Scan) != null) return true;
            return false;
        }
        internal bool TryEnter(Settings settings,bool manual,long now,out string error)
        {
            if (Other.NeedsRecovery) { error="Resolve other display recovery first."; return false; }
            return ForDisplay(settings.DisplayId).Session.TryEnter(settings,manual,now,out error);
        }
        internal bool BeginTest(string id,DisplayMode mode,Func<long> now,out string error)
        {
            if (HasSession || RecoveryNeedsAttention) { error = "Finish the current session first."; return false; }
            trial = ForDisplay(id).Session;
            if (trial.BeginTest(id,mode,now,out error)) return true;
            trial = null; return false;
        }
        internal int TestSecondsLeft(long now) { return trial == null ? 0 : trial.TestSecondsLeft(now); }
        internal bool FinishTest(bool keep,long now,out string error)
        { error = null; SessionController c = trial; trial = null; return c == null || c.FinishTest(keep,now,out error); }
        private delegate bool Apply(SessionController c,out string error);
        private bool Each(Apply apply,out string error)
        {
            if (Other.AwaitingDecision) { error=null; return true; }
            List<string> failures = new List<string>();
            foreach (Slot slot in slots) { string issue; if (!apply(slot.Session,out issue)) failures.Add(issue); }
            if (Other.Pending && !HasSession)
            {
                string issue; if (!Other.Restore(out issue)) failures.Add(issue);
            }
            error = string.Join(Environment.NewLine,failures.ToArray()); return failures.Count == 0;
        }
        internal bool SetPaused(bool paused,long now,out string error)
        { IsPaused = paused; return Each(delegate(SessionController c,out string e) { return c.SetPaused(paused,now,out e); },out error); }
        internal bool ManualRestore(long now,out string error)
        { return Each(delegate(SessionController c,out string e) { return c.ManualRestore(now,out e); },out error); }
        internal bool TryRestore(long now,out string error)
        { return Each(delegate(SessionController c,out string e) { return c.TryRestore(now,out e); },out error); }
        public void Dispose() { foreach (Slot slot in slots) slot.Watcher.Dispose(); }
    }
}
