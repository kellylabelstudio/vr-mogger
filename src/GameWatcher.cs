using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace VRMogger
{
    // Scan names only while looking for a game. Once matched, poll the original process handle.
    internal sealed class GameWatcher : IDisposable
    {
        private const uint SnapshotProcesses = 2, QueryAndSynchronize = 0x101000, WaitTimeout = 258;
        private SafeFileHandle game, steam;
        private string trigger;
        internal int SnapshotCount { get; private set; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Entry
        {
            internal uint size, usage, pid;
            internal UIntPtr heap;
            internal uint module, threads, parent;
            internal int priority;
            internal uint flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string name;
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern bool Process32FirstW(SafeFileHandle handle, ref Entry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern bool Process32NextW(SafeFileHandle handle, ref Entry entry);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeFileHandle handle, uint timeout);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool QueryFullProcessImageNameW(SafeFileHandle handle, int flags, StringBuilder path, ref int size);

        private static bool Alive(SafeFileHandle handle)
        { return handle != null && !handle.IsInvalid && WaitForSingleObject(handle, 0) == WaitTimeout; }

        private static SafeFileHandle Pin(uint pid, string name)
        {
            SafeFileHandle handle = OpenProcess(QueryAndSynchronize, false, pid);
            int size = 1024; StringBuilder path = new StringBuilder(size);
            if (Alive(handle) && QueryFullProcessImageNameW(handle, 0, path, ref size) &&
                string.Equals(Path.GetFileName(path.ToString()), name, StringComparison.OrdinalIgnoreCase)) return handle;
            handle.Dispose(); return null;
        }

        internal string Match(Settings settings, bool sessionActive)
        {
            if (sessionActive && Alive(game) && (!settings.SteamVROnly || Alive(steam))) return trigger;
            Dispose();
            using (SafeFileHandle snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0))
            {
                if (snapshot.IsInvalid) throw new Win32Exception();
                SnapshotCount++;
                Entry entry = new Entry { size = (uint)Marshal.SizeOf(typeof(Entry)) };
                if (!Process32FirstW(snapshot, ref entry)) throw new Win32Exception();
                int best = settings.Triggers.Count; uint gamePid = 0, steamPid = 0; string steamName = null;
                while (true)
                {
                    for (int i = 0; i < best; i++)
                        if (string.Equals(entry.name, settings.Triggers[i], StringComparison.OrdinalIgnoreCase))
                        { best = i; gamePid = entry.pid; break; }
                    if (settings.SteamVROnly && (string.Equals(entry.name, "vrserver.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(entry.name, "vrcompositor.exe", StringComparison.OrdinalIgnoreCase)))
                    { steamPid = entry.pid; steamName = entry.name; }
                    if (best == 0 && (!settings.SteamVROnly || steamPid != 0)) break;
                    if (!Process32NextW(snapshot, ref entry))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error != 18) throw new Win32Exception(error);
                        break;
                    }
                }
                if (best == settings.Triggers.Count || (settings.SteamVROnly && steamPid == 0)) return null;
                trigger = settings.Triggers[best]; game = Pin(gamePid, trigger);
                if (settings.SteamVROnly) steam = Pin(steamPid, steamName);
                return trigger;
            }
        }

        public void Dispose()
        {
            if (game != null) { game.Dispose(); game = null; }
            if (steam != null) { steam.Dispose(); steam = null; }
            trigger = null;
        }
    }
}
