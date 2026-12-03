using System;
using System.IO;

namespace VRMogger
{
    internal static class FirstLaunch
    {
        private static string WelcomePath(string folder) { return Path.Combine(folder,"welcome.seen"); }
        internal static bool ShouldOfferWelcome(string folder) { return !File.Exists(WelcomePath(folder)); }
        internal static void RememberWelcome(string folder) { AtomicFile.Write(WelcomePath(folder),"1"); }

        internal static bool Configure(Settings s, IDisplayService displays)
        {
            foreach (DisplayTarget monitor in displays.GetDisplays())
            {
                if (!monitor.IsPrimary) continue;
                DisplayMode current; string error;
                if (!displays.TryGetCurrent(monitor.Id, out current, out error)) return false;
                var modes = displays.GetModes(monitor.Id);
                if (!modes.Contains(s.GameMode))
                {
                    if (!modes.Contains(current)) return false;
                    s.GameMode = current;
                }
                s.DisplayId = monitor.Id; s.DesktopMode = current;
                s.Triggers.Add("VRChat.exe"); s.Triggers.Add("Beat Saber.exe");
                return true;
            }
            return false;
        }
    }
}
