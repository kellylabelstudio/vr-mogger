using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace VRMogger
{
    // WinForms uses GDI for TextRenderer and GDI+ for measurement. Register both privately.
    internal sealed class StudioFont : IDisposable
    {
        [DllImport("gdi32.dll")] private static extern IntPtr AddFontMemResourceEx(IntPtr data,uint length,IntPtr reserved,out uint count);
        [DllImport("gdi32.dll")] private static extern bool RemoveFontMemResourceEx(IntPtr handle);
        private readonly List<IntPtr> memory = new List<IntPtr>(), handles = new List<IntPtr>();
        private readonly PrivateFontCollection fonts = new PrivateFontCollection();
        private FontFamily family;
        internal StudioFont()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try
            {
                foreach (string style in new[] { "Regular","Bold" })
                using (Stream source = typeof(StudioFont).Assembly.GetManifestResourceStream("VRMogger."+style+".ttf"))
                {
                    if (source == null) return;
                    byte[] data = new byte[source.Length];
                    int n = 0;
                    while (n < data.Length)
                    {
                        int read = source.Read(data,n,data.Length-n);
                        if (read == 0) return;
                        n += read;
                    }
                    IntPtr buffer = Marshal.AllocCoTaskMem(n);
                    memory.Add(buffer); Marshal.Copy(data,0,buffer,n);
                    uint count;
                    IntPtr token = AddFontMemResourceEx(buffer,(uint)n,IntPtr.Zero,out count);
                    if (token == IntPtr.Zero) return;
                    handles.Add(token); fonts.AddMemoryFont(buffer,n);
                }
                FontFamily[] loaded = fonts.Families;
                if (loaded.Length > 0) family = loaded[0];
                for (int i=1;i<loaded.Length;i++) loaded[i].Dispose();
            }
            catch (ArgumentException) { }
            catch (ExternalException) { }
        }
        internal Font Make(float size,FontStyle style = FontStyle.Regular)
        {
            return family != null && family.IsStyleAvailable(style) ? new Font(family,size,style) : new Font("Segoe UI",size,style);
        }
        public void Dispose()
        {
            if (family != null) family.Dispose();
            fonts.Dispose();
            foreach (IntPtr handle in handles) RemoveFontMemResourceEx(handle);
            foreach (IntPtr buffer in memory) Marshal.FreeCoTaskMem(buffer);
            memory.Clear(); handles.Clear();
        }
    }
}
