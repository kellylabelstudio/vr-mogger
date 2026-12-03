using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VRMogger
{
    internal static class Chatbox
    {
        internal static string Format(string title,string artist)
        {
            string name = Clean(title), by = Clean(artist);
            if (name.Length == 0) return "";
            string text = name + (by.Length == 0 ? "" : " — " + by);
            if (text.Length <= 144) return text;
            int keep = char.IsHighSurrogate(text[142]) ? 142 : 143;
            return text.Substring(0,keep).TrimEnd() + "…";
        }
        private static string Clean(string text)
        {
            StringBuilder value = new StringBuilder();
            bool space = false;
            foreach (char c in text ?? "")
            {
                if (char.IsControl(c) || char.IsWhiteSpace(c)) { space = value.Length != 0; continue; }
                if (space) value.Append(' ');
                value.Append(c); space = false;
            }
            return value.ToString();
        }
        internal static void Send(string text,IPEndPoint endpoint)
        {
            byte[] packet = Packet(text);
            using (UdpClient client = new UdpClient(AddressFamily.InterNetwork)) client.Send(packet,packet.Length,endpoint);
        }
        internal static byte[] Packet(string text)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                foreach (string part in new[] { "/chatbox/input", ",sTF", text })
                {
                    byte[] data = Encoding.UTF8.GetBytes(part); stream.Write(data,0,data.Length);
                    stream.WriteByte(0); while ((stream.Position & 3) != 0) stream.WriteByte(0);
                }
                return stream.ToArray();
            }
        }
    }

    // Resolve the optional Windows 10 media API only when sharing starts.
    internal sealed class NowPlaying : IDisposable
    {
        private const string Namespace = "Windows.Media.Control.";
        private const string Prefix = "GlobalSystemMediaTransportControlsSession";
        private readonly Action<string> report;
        private readonly SynchronizationContext ui;
        private readonly List<Action> managerHooks = new List<Action>(), sessionHooks = new List<Action>();
        private Type managerType, sessionType, propertiesType, playbackType;
        private MethodInfo asTask;
        private object manager, session;
        private int generation, revision;
        private bool active, reading;
        private string last = "";
        private DateTime lastSent;
        private System.Windows.Forms.Timer debounce;
        internal NowPlaying(Action<string> status)
        { report = status; ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(); }
        private static Type MediaType(string suffix)
        { return Type.GetType(Namespace + Prefix + suffix + ", Windows.Media.Control, ContentType=WindowsRuntime",true); }
        private async Task<object> AwaitResult(object operation,Type result)
        {
            Task task = (Task)asTask.MakeGenericMethod(result).Invoke(null,new[] { operation });
            await task;
            return typeof(Task<>).MakeGenericType(result).GetProperty("Result").GetValue(task,null);
        }
        internal async void SetActive(bool value)
        {
            if (active == value) return;
            Stop(); active = value;
            if (!value) return;
            int version = generation;
            try
            {
                managerType = MediaType("Manager"); sessionType = MediaType(""); propertiesType = MediaType("MediaProperties"); playbackType = MediaType("PlaybackInfo");
                Type extensions = Type.GetType("System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089",true);
                asTask = extensions.GetMethods().Single(m => m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 &&
                    m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
                object result = await AwaitResult(managerType.GetMethod("RequestAsync").Invoke(null,null),managerType);
                if (!active || version != generation) return;
                manager = result;
                Hook(manager,managerType,"CurrentSessionChanged","ManagerChanged",managerHooks);
                Hook(manager,managerType,"SessionsChanged","ManagerChanged",managerHooks);
                SelectSession();
            }
            catch (Exception ex) { if (version == generation) Fail(ex); }
        }
        private void Hook(object owner,Type type,string name,string method,List<Action> hooks)
        {
            EventInfo ev = type.GetEvent(name);
            Delegate handler = Delegate.CreateDelegate(ev.EventHandlerType,this,GetType().GetMethod(method,BindingFlags.NonPublic | BindingFlags.Instance));
            object token = ev.GetAddMethod().Invoke(owner,new object[] { handler });
            hooks.Add(delegate { ev.GetRemoveMethod().Invoke(owner,new[] { token ?? handler }); });
        }
        private static void Detach(List<Action> hooks)
        { foreach (Action remove in hooks) { try { remove(); } catch (Exception) { } } hooks.Clear(); }
        private void ManagerChanged(object sender,object args)
        { ui.Post(delegate { if (active && object.ReferenceEquals(sender,manager)) SelectSession(); },null); }
        private void SessionChanged(object sender,object args)
        { ui.Post(delegate { if (active && object.ReferenceEquals(sender,session)) Queue(); },null); }
        private void PlaybackChanged(object sender,object args)
        { ui.Post(delegate { if (active && manager != null) SelectSession(); },null); }
        private void SelectSession()
        {
            try
            {
                Detach(sessionHooks);
                object current = managerType.GetMethod("GetCurrentSession").Invoke(manager,null);
                var sources = (System.Collections.IEnumerable)managerType.GetMethod("GetSessions").Invoke(manager,null);
                session = current != null && Playing(current) ? current : null;
                foreach (object item in sources)
                {
                    Hook(item,sessionType,"PlaybackInfoChanged","PlaybackChanged",sessionHooks);
                    if (session == null && Playing(item)) session = item;
                }
                if (session != null) Hook(session,sessionType,"MediaPropertiesChanged","SessionChanged",sessionHooks);
                Queue();
            }
            catch (Exception ex) { Fail(ex); }
        }
        private void Queue()
        {
            revision++;
            if (reading || session == null) return;
            if (debounce == null)
            {
                debounce = new System.Windows.Forms.Timer();
                debounce.Tick += delegate { debounce.Stop(); ReadTrack(); };
            }
            debounce.Stop();
            debounce.Interval = (int)Math.Max(180,Math.Min(2100,2000 - (DateTime.UtcNow-lastSent).TotalMilliseconds));
            debounce.Start();
        }
        private bool Playing(object source)
        {
            object info = sessionType.GetMethod("GetPlaybackInfo").Invoke(source,null);
            return info != null && playbackType.GetProperty("PlaybackStatus").GetValue(info,null).ToString() == "Playing";
        }
        private async void ReadTrack()
        {
            object source = session; int version = generation, snapshot = revision;
            if (source == null || !active || reading) return;
            reading = true;
            try
            {
                if (!Playing(source)) return;
                object meta = await AwaitResult(sessionType.GetMethod("TryGetMediaPropertiesAsync").Invoke(source,null),propertiesType);
                if (!active || version != generation || snapshot != revision || !object.ReferenceEquals(source,session) || !Playing(source)) return;
                string text = Chatbox.Format((string)propertiesType.GetProperty("Title").GetValue(meta,null),(string)propertiesType.GetProperty("Artist").GetValue(meta,null));
                if (text.Length == 0 || text == last) return;
                Chatbox.Send(text,new IPEndPoint(IPAddress.Loopback,9000));
                last = text; lastSent = DateTime.UtcNow;
            }
            catch (Exception ex) { if (active && version == generation) report("VRChat media: " + ex.GetBaseException().Message); }
            finally { reading = false; if (active && (snapshot != revision || version != generation)) Queue(); }
        }
        private void Fail(Exception ex)
        { Stop(); active = true; report("VRChat media is unavailable. " + ex.GetBaseException().Message); }
        private void Stop()
        {
            active = false; generation++; revision++; last = "";
            if (debounce != null) { debounce.Stop(); debounce.Dispose(); debounce = null; }
            Detach(sessionHooks); Detach(managerHooks); manager = session = null;
        }
        public void Dispose() { Stop(); }
    }
}
