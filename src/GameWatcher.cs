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
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern bool Process32FirstW(SafeFileHandle handle, [In,Out] byte[] entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern bool Process32NextW(SafeFileHandle handle, [In,Out] byte[] entry);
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

        // Only remember configured names, and only use results from the current poll.
        // Each monitor keeps its own pinned handle and independent trigger priority.
        internal sealed class ProcessScan
        {
            private readonly HashSet<string> wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string,uint> found = new Dictionary<string,uint>(StringComparer.OrdinalIgnoreCase);
            // Let the runtime calculate the native offsets for x86 and x64.
            // A single reusable buffer avoids marshalling a managed string for every process.
            private static readonly int NameOffset = Marshal.OffsetOf(typeof(Entry),"name").ToInt32();
            private static readonly int PidOffset = Marshal.OffsetOf(typeof(Entry),"pid").ToInt32();
            private readonly byte[] entry = new byte[Marshal.SizeOf(typeof(Entry))];
            private readonly bool[] initials = new bool[128];
            private bool allInitials;
            internal int NamesDecoded { get; private set; }
            internal int EntriesVisited { get; private set; }
            private bool scanned;
            private Win32Exception failure;
            internal int SnapshotCount { get; private set; }

            internal ProcessScan(Settings settings)
            {
                foreach (string name in settings.Triggers) wanted.Add(name);
                if (settings.ShareMedia) wanted.Add("VRChat.exe");
                if (settings.SteamVROnly) { wanted.Add("vrserver.exe"); wanted.Add("vrcompositor.exe"); }
                foreach (string name in wanted)
                {
                    if (string.IsNullOrEmpty(name) || name[0] >= initials.Length) { allInitials = true; break; }
                    initials[char.ToUpperInvariant(name[0])] = true;
                }
                BitConverter.GetBytes(entry.Length).CopyTo(entry,0);
            }

            internal void BeginPoll()
            {
                scanned = false; failure = null;
                if (found.Count != 0) found.Clear();
            }

            internal uint Find(string name)
            {
                if (!scanned)
                {
                    scanned = true;
                    try { ReadProcesses(); }
                    catch (Win32Exception ex) { failure = ex; }
                }
                // A failed snapshot must never look like every game just closed.
                if (failure != null) throw failure;
                uint pid;
                return found.TryGetValue(name,out pid) ? pid : 0;
            }

            internal bool MayMatch(char initial)
            { return allInitials || initial >= initials.Length || initials[char.ToUpperInvariant(initial)]; }

            private void ReadProcesses()
            {
                if (wanted.Count == 0) return;
                using (SafeFileHandle snapshot = CreateToolhelp32Snapshot(SnapshotProcesses,0))
                {
                    if (snapshot.IsInvalid) throw new Win32Exception();
                    SnapshotCount++;
                    if (!Process32FirstW(snapshot,entry)) throw new Win32Exception();
                    do
                    {
                        EntriesVisited++;
                        if (!MayMatch(BitConverter.ToChar(entry,NameOffset))) continue;
                        int end = NameOffset;
                        while (end < NameOffset + 260*2 && (entry[end] != 0 || entry[end+1] != 0)) end += 2;
                        string name = Encoding.Unicode.GetString(entry,NameOffset,end-NameOffset);
                        NamesDecoded++;
                        if (wanted.Contains(name) && !found.ContainsKey(name))
                        {
                            found.Add(name,BitConverter.ToUInt32(entry,PidOffset));
                            if (found.Count == wanted.Count) return;
                        }
                    } while (Process32NextW(snapshot,entry));
                    int error = Marshal.GetLastWin32Error();
                    if (error != 18) throw new Win32Exception(error);
                }
            }
        }

        internal string Match(Settings settings, bool sessionActive, ProcessScan scan)
        {
            if (sessionActive && Alive(game) && (!settings.SteamVROnly || Alive(steam))) return trigger;
            Dispose();
            string steamName = "vrserver.exe";
            uint steamPid = 0;
            if (settings.SteamVROnly)
            {
                steamPid = scan.Find(steamName);
                if (steamPid == 0) { steamName = "vrcompositor.exe"; steamPid = scan.Find(steamName); }
                if (steamPid == 0) return null;
            }
            foreach (string name in settings.Triggers)
            {
                uint pid = scan.Find(name);
                if (pid == 0) continue;
                trigger = name;
                game = Pin(pid,name);
                if (settings.SteamVROnly) steam = Pin(steamPid,steamName);
                return trigger;
            }
            return null;
        }

        public void Dispose()
        {
            if (game != null) { game.Dispose(); game = null; }
            if (steam != null) { steam.Dispose(); steam = null; }
            trigger = null;
        }
    }
}
