using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VRMogger
{
    // One short-lived clock per open dashboard. Switching controls finishes the old transition.
    internal sealed class InterfaceMotion : IDisposable
    {
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        private static extern bool SystemParametersInfo(uint action, uint param, out int setting, uint flags);
        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = new Stopwatch();
        private Action<float> frame;
        internal InterfaceMotion() { timer.Tick += Tick; }
        internal static bool Allowed(VisualProfile profile)
        {
            if (profile == VisualProfile.Low || SystemInformation.HighContrast) return false;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return true;
            int enabled;
            return SystemParametersInfo(0x1042,0,out enabled,0) && enabled != 0;
        }
        internal void Play(VisualProfile profile, Action<float> draw)
        {
            Stop();
            if (!Allowed(profile)) { draw(1); return; }
            frame = draw; timer.Interval = profile == VisualProfile.High ? 15 : 25;
            clock.Restart(); draw(0); timer.Start();
        }
        private void Tick(object sender, EventArgs e)
        {
            float t = Math.Min(1,clock.ElapsedMilliseconds / 150f);
            if (t >= 1) Stop();
            else if (frame != null) frame(1 - (1-t)*(1-t)*(1-t));
        }
        internal void Stop()
        {
            timer.Stop(); clock.Reset();
            Action<float> old = frame; frame = null;
            if (old != null) old(1);
        }
        public void Dispose() { Stop(); timer.Dispose(); }
    }

    internal sealed class StudioSwitch : CheckBox
    {
        internal Color AccentColor;
        internal Action<Action<float>> Animate;
        internal bool Prominent;
        private float position;
        internal StudioSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
            Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.CheckButton; AutoSize = true;
        }
        public override Size GetPreferredSize(Size proposed)
        {
            if (Prominent)
                return new Size(TextRenderer.MeasureText(Text,Font).Width + Font.Height*4 + 6, Font.Height*2 + 2);
            int gap = Math.Max(10,Font.Height/2);
            int track = Font.Height * 2;
            int width = proposed.Width > track + gap ? proposed.Width - track - gap : 1500;
            Size text = TextRenderer.MeasureText(Text,Font,new Size(width,0),TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return new Size(track+gap+text.Width,Math.Max(Font.Height+12,text.Height+8));
        }
        protected override void OnCheckStateChanged(EventArgs e)
        {
            float from = position, to = CheckState == CheckState.Indeterminate ? .5f : Checked ? 1f : 0f;
            base.OnCheckStateChanged(e);
            if (!IsHandleCreated || !Visible || Animate == null) { position = to; Invalidate(); return; }
            Animate(delegate(float t) { position = from+(to-from)*t; Invalidate(); });
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            int inset = Prominent ? (int)(Font.Height*.6f) : 0;
            float h = Font.Height*(Prominent ? 1.1f : 1f), w = h*2, y=(Height-h)/2f;
            float x = Math.Max(1,Width-w-inset-2);
            Color surface = BackColor, ink = ForeColor;
            if (Prominent && !SystemInformation.HighContrast)
            {
                Color tint = Checked ? AccentColor : ForeColor;
                surface = Accent.Mix(BackColor,tint,Checked ? .16 : .045);
                if (Checked) ink = Accent.Legible(AccentColor,surface);
                using (GraphicsPath face = StudioShape.Rounded(new RectangleF(.5f,.5f,Width-1.1f,Height-1.1f),Font.Height*.56f))
                using (Brush fill = new SolidBrush(surface))
                using (Pen edge = new Pen(Accent.Mix(BackColor,tint,Checked ? .45 : .16)))
                { g.FillPath(fill,face); g.DrawPath(edge,face); }
            }
            Color off = Accent.Mix(surface,ForeColor,.38);
            Color track = Accent.Mix(off,AccentColor,position);
            Color knob = Prominent && Checked ? Accent.Ink(track) : Color.White;
            if (SystemInformation.HighContrast)
            {
                track = Checked ? SystemColors.Highlight : SystemColors.Window;
                knob = Checked ? SystemColors.HighlightText : SystemColors.WindowText;
            }
            if (!Enabled) track=Accent.Mix(track,BackColor,.65);
            using (GraphicsPath path = new GraphicsPath())
            using (Brush bg = new SolidBrush(track))
            using (Brush thumb = new SolidBrush(knob))
            using (Pen edge = new Pen(Accent.Mix(track,ForeColor,.45)))
            {
                path.AddArc(x,y,h,h,90,180); path.AddArc(x+w-h,y,h,h,270,180); path.CloseFigure();
                g.FillPath(bg,path); g.DrawPath(edge,path);
                float pad = Math.Max(2,h*.13f);
                RectangleF dot = new RectangleF(x+pad+(w-h)*position,y+pad,h-2*pad,h-2*pad);
                g.FillEllipse(thumb,dot);
                using (Pen rim = new Pen(Color.FromArgb(85,Color.Black))) g.DrawEllipse(rim,dot);
            }
            Rectangle text = new Rectangle(inset,0,Math.Max(0,(int)x-inset-10),Height);
            TextRenderer.DrawText(g,Text,Font,text,Enabled ? ink : SystemColors.GrayText,
                (Prominent ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak) | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,text,ink,surface);
        }
    }
}
