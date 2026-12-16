using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace VRMogger
{
    // Windows CCD. Only a validated, temporary subset of the active extended desktop.
    // QueryDisplayConfig without QDC_INCLUDE_HMD never asks for headset paths.
    internal sealed class DesktopLayout
    {
        [StructLayout(LayoutKind.Sequential,Pack=4)]
        internal struct Route
        {
            public uint SourceLow,SourceHigh,Source,SourceIndex,SourceFlags;
            public uint TargetLow,TargetHigh,Target,TargetIndex,Technology,Rotation,Scaling;
            public uint RateNumerator,RateDenominator,Ordering,Available,TargetFlags,Flags;

            internal bool SameTarget(Route other)
            { return TargetLow == other.TargetLow && TargetHigh == other.TargetHigh && Target == other.Target; }
        }
        // The CCD mode union is deliberately opaque. Pass the captured data back unchanged.
        [StructLayout(LayoutKind.Sequential)]
        internal struct Mode { public ulong A,B,C,D,E,F,G,H; }
        [StructLayout(LayoutKind.Sequential,Pack=4,CharSet=CharSet.Unicode)]
        internal struct SourceName
        {
            public uint Type,Size,Low,High,Id;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string DeviceName;
        }
        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out] Route[] routes,ref uint count,[Out] Mode[] modes,IntPtr topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref SourceName source);
        [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint paths,[In] Route[] routes,uint count,[In] Mode[] modes,uint flags);
        private const uint ActivePaths=2, Supplied=0x20, Validate=0x40, Apply=0x80, Saved=0xf;
        private readonly Route[] paths;
        private readonly Mode[] modes;
        internal readonly string[] Sources;
        private static void Check(int error)
        { if (error != 0) throw new Win32Exception(error); }

        internal DesktopLayout(Route[] routes,Mode[] values,string[] sources)
        { paths=routes; modes=values; Sources=sources; }

        internal static DesktopLayout Read()
        {
            for (int attempt=0;attempt<3;attempt++)
            {
                uint length,count;
                Check(GetDisplayConfigBufferSizes(ActivePaths,out length,out count));
                if (length == 0 || count == 0 || length > 256 || count > 1024) throw new InvalidOperationException("No supported display layout.");
                Route[] routes = new Route[length]; Mode[] values = new Mode[count];
                int error=QueryDisplayConfig(ActivePaths,ref length,routes,ref count,values,IntPtr.Zero);
                if (error == 122) continue;
                Check(error);
                Array.Resize(ref routes,(int)length); Array.Resize(ref values,(int)count);
                string[] sources = new string[length];
                for (int i=0;i<length;i++)
                {
                    Route r=routes[i];
                    if (r.Available==0 || (r.Flags&1)==0 || r.SourceIndex>=count || r.TargetIndex>=count)
                        throw new InvalidOperationException("The display connection is changing.");
                    SourceName src=new SourceName { Type=1,Size=(uint)Marshal.SizeOf(typeof(SourceName)),Low=r.SourceLow,High=r.SourceHigh,Id=r.Source };
                    Check(DisplayConfigGetDeviceInfo(ref src)); sources[i]=src.DeviceName;
                }
                if (sources.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=sources.Length)
                    throw new InvalidOperationException("Mirrored displays must stay on together.");
                return new DesktopLayout(routes,values,sources);
            }
            throw new InvalidOperationException("The display connection is changing.");
        }

        private uint CopyMode(uint index,List<Mode> compact,Dictionary<uint,uint> indexes)
        {
            uint result;
            if (!indexes.TryGetValue(index,out result))
            {
                result=(uint)compact.Count;
                compact.Add(modes[index]); indexes.Add(index,result);
            }
            return result;
        }

        internal DesktopLayout Without(HashSet<string> names)
        {
            List<Mode> compact = new List<Mode>(); Dictionary<uint,uint> indexes = new Dictionary<uint,uint>();
            List<Route> kept = new List<Route>(); List<string> sources = new List<string>();
            for (int i=0;i<paths.Length;i++)
            {
                if (names.Contains(Sources[i])) continue;
                Route route=paths[i];
                route.SourceIndex=CopyMode(route.SourceIndex,compact,indexes);
                route.TargetIndex=CopyMode(route.TargetIndex,compact,indexes);
                kept.Add(route); sources.Add(Sources[i]);
            }
            if (kept.Count == 0 || kept.Count+names.Count!=paths.Length)
                throw new InvalidOperationException("Windows could not match the selected screens.");
            return new DesktopLayout(kept.ToArray(),compact.ToArray(),sources.ToArray());
        }

        internal bool Contains(DesktopLayout other)
        { return other.paths.All(candidate=>paths.Any(saved=>saved.SameTarget(candidate))); }

        internal void Switch()
        {
            Check(SetDisplayConfig((uint)paths.Length,paths,(uint)modes.Length,modes,Supplied|Validate));
            Check(SetDisplayConfig((uint)paths.Length,paths,(uint)modes.Length,modes,Supplied|Apply));
        }

        internal static void RestoreWindows()
        {
            Check(SetDisplayConfig(0,null,0,null,Saved|Validate));
            Check(SetDisplayConfig(0,null,0,null,Saved|Apply));
        }
    }

    internal interface IOutputControl
    {
        void TurnOff(Dictionary<string,string> devices);
        void Restore();
    }
    internal sealed class WindowsOutputs : IOutputControl
    {
        private DesktopLayout original;
        private bool attempted;
        public void TurnOff(Dictionary<string,string> devices)
        {
            attempted=true;
            DesktopLayout layout=DesktopLayout.Read();
            DesktopLayout reduced=layout.Without(new HashSet<string>(devices.Keys,StringComparer.OrdinalIgnoreCase));
            // A cable change can reassign DISPLAY numbers between enumeration and CCD capture.
            IList<DisplayTarget> live=new NativeDisplayService().GetDisplays();
            foreach (var pair in devices)
                if (live.Count(d=>!d.IsPrimary && string.Equals(d.DeviceName,pair.Key,StringComparison.OrdinalIgnoreCase)
                    && string.Equals(d.Id,pair.Value,StringComparison.OrdinalIgnoreCase))!=1)
                    throw new InvalidOperationException("A screen changed during setup.");
            if (!live.Any(d=>d.IsPrimary && reduced.Sources.Contains(d.DeviceName,StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Windows could not confirm the primary screen.");
            original=layout;
            reduced.Switch();
            DesktopLayout actual=DesktopLayout.Read();
            if (!actual.Contains(reduced) || !reduced.Contains(actual))
                throw new InvalidOperationException("The driver returned a different display layout.");
        }
        public void Restore()
        {
            if (original == null) { if (!attempted) DesktopLayout.RestoreWindows(); return; }
            DesktopLayout current=DesktopLayout.Read();
            if (current.Contains(original)) { original=null; return; }
            if (!original.Contains(current))
                throw new InvalidOperationException("A different screen is now connected. Review Windows display settings.");
            if (!current.Contains(original))
            {
                original.Switch();
                if (!DesktopLayout.Read().Contains(original)) throw new InvalidOperationException("Check the connection to the other screens.");
            }
            original=null;
        }
    }

    internal sealed class OtherDisplays
    {
        private readonly IOutputControl outputs;
        private readonly string marker;
        private readonly IDisplayService displays;
        internal bool AwaitingDecision { get; private set; }
        internal bool Pending { get; private set; }
        internal bool NeedsRecovery { get; private set; }

        internal OtherDisplays(IDisplayService service,string folder,IOutputControl control)
        {
            displays=service; outputs=control;
            marker=Path.Combine(folder,"other-displays.pending");
            AwaitingDecision=Pending=NeedsRecovery=File.Exists(marker);
        }

        internal static bool Eligible(DisplayTarget target,string selected,IEnumerable<string> reserved)
        {
            return target != null && !target.IsPrimary && !string.IsNullOrEmpty(selected) &&
                !string.IsNullOrWhiteSpace(target.DeviceName) && !string.IsNullOrWhiteSpace(target.Id) &&
                !target.Id.StartsWith("adapter:",StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(target.Id,selected,StringComparison.OrdinalIgnoreCase) &&
                !reserved.Contains(target.Id,StringComparer.OrdinalIgnoreCase);
        }

        internal void Begin(Settings settings,string active)
        {
            if (Pending || settings.OffDisplays.Count == 0) return;
            IList<DisplayTarget> list=displays.GetDisplays();
            if (list.Count<2 || list.Count(d=>d.IsPrimary)!=1 ||
                list.Select(d=>d.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Count ||
                list.Select(d=>d.DeviceName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Count ||
                !list.Any(d=>string.Equals(d.Id,active,StringComparison.OrdinalIgnoreCase))) return;
            HashSet<string> reserved=new HashSet<string>(settings.GameDisplays.Values,StringComparer.OrdinalIgnoreCase);
            reserved.Add(active);
            Dictionary<string,string> devices=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (DisplayTarget t in list)
                if (settings.OffDisplays.Contains(t.Id) && Eligible(t,settings.DisplayId,reserved))
                    devices.Add(t.DeviceName,t.Id);
            if (devices.Count == 0) return;
            // Write a marker, never native structures or driver data, before modifying Windows.
            AtomicFile.Write(marker,"Temporary extended display session\n");
            Pending=true;
            try { outputs.TurnOff(devices); }
            catch
            {
                string ignored; Restore(out ignored);
                throw;
            }
        }

        internal bool Restore(out string error)
        {
            error=null;
            if (!Pending) return true;
            try { outputs.Restore(); Forget(); return true; }
            catch (Exception ex)
            {
                NeedsRecovery=true;
                error="Other displays could not be restored. Reconnect them and use Restore desktop now, or use Win+P to extend. " + ex.Message;
                return false;
            }
        }
        internal void Forget()
        {
            if (File.Exists(marker)) File.Delete(marker);
            AwaitingDecision=Pending=NeedsRecovery=false;
        }
    }
}
