using System;
using System.Drawing;

namespace VRMogger
{
    internal enum StatusTone { Ready, Working, NotReady, Attention }

    internal sealed class AutomationStatus
    {
        internal readonly StatusTone Tone;
        internal readonly string Label, Detail, Summary;
        internal AutomationStatus(StatusTone tone,string label,string detail)
        { Tone = tone; Label = label; Detail = detail; Summary = label + " · " + detail; }

        internal static readonly AutomationStatus Ready = new AutomationStatus(StatusTone.Ready,"Ready","Watching for your games");
        internal static readonly AutomationStatus Active = Working("In game","Game display mode is active");
        internal static readonly AutomationStatus Manual = Working("Manual mode","Turn off Mog Mode to restore the desktop");
        internal static readonly AutomationStatus Testing = Working("Testing","Confirm the display mode or let it revert");
        internal static readonly AutomationStatus RestoreDelay = Working("Restoring soon","Waiting for the restore delay");
        internal static readonly AutomationStatus Held = Working("Desktop restored","Waiting for the current games to close");
        internal static readonly AutomationStatus Recovery = Attention("Resolve the saved recovery record from the tray");
        internal static readonly AutomationStatus RestoreFailed = Attention("Desktop restoration is pending. Check the monitor connection");
        internal static readonly AutomationStatus Setup = Attention("Review Display and save your settings");
        internal static readonly AutomationStatus NoGames = Attention("Add a watched game in Games");
        internal static readonly AutomationStatus Paused = Blocked("Automation is paused");
        internal static readonly AutomationStatus Disconnected = Blocked("No configured monitor is connected");
        internal static readonly AutomationStatus PartialConnection = Attention("A configured monitor is disconnected");
        internal static readonly AutomationStatus DisplayError = Blocked("Windows could not list the monitors");
        internal static readonly AutomationStatus ModeFailed = Blocked("Display switch failed. Check the monitor and its selected mode");
        internal static readonly AutomationStatus WatchFailed = Blocked("Windows could not check for running games");
        internal static AutomationStatus Working(string label,string detail) { return new AutomationStatus(StatusTone.Working,label,detail); }
        private static AutomationStatus Attention(string detail) { return new AutomationStatus(StatusTone.Attention,"Action required",detail); }
        private static AutomationStatus Blocked(string detail) { return new AutomationStatus(StatusTone.NotReady,"Not ready",detail); }
        internal Color Ink(bool light)
        {
            switch (Tone)
            {
                case StatusTone.Ready: return Color.FromArgb(unchecked((int)(light ? 0xff006735u : 0xff71e4a3u)));
                case StatusTone.NotReady: return Color.FromArgb(unchecked((int)(light ? 0xffac2136u : 0xffff9298u)));
                case StatusTone.Attention: return Color.FromArgb(unchecked((int)(light ? 0xff805700u : 0xffffd76bu)));
                default: return Color.FromArgb(unchecked((int)(light ? 0xff245a9bu : 0xff94c9ffu)));
            }
        }
    }
}
