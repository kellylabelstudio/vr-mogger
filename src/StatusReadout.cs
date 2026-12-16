using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VRMogger
{
    internal sealed class StatusReadout : Control
    {
        private AutomationStatus state = AutomationStatus.Ready;
        private bool light;
        internal StatusReadout()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
            Name = "AutomationStatus"; AccessibleRole = AccessibleRole.StatusBar; TabStop = false;
        }
        internal void Display(AutomationStatus value,bool lightTheme)
        {
            bool changed = state.Tone != value.Tone || state.Label != value.Label || state.Detail != value.Detail;
            if (!changed && light == lightTheme && AccessibleName != null) return;
            state = value; light = lightTheme;
            Text = state.Label; AccessibleName = state.Summary; AccessibleDescription = state.Detail;
            if (IsHandleCreated && changed) AccessibilityNotifyClients(AccessibleEvents.NameChange,-1);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = g.DpiX/96f;
            bool highContrast = SystemInformation.HighContrast;
            Color ink = highContrast ? SystemColors.WindowText : state.Ink(light);
            Color fill = highContrast ? SystemColors.Window : Accent.Mix(BackColor,ink,light ? .095 : .13);
            int h = Math.Min(Height-2,Font.Height+(int)(8*u));
            if (h < 8 || Width < 8) return;
            int width = Math.Min(Width-1,TextRenderer.MeasureText(g,state.Label,Font,Size.Empty,TextFormatFlags.NoPadding).Width + (int)(33*u));
            Rectangle box = new Rectangle(0,(Height-h)/2,width,h);
            using (GraphicsPath pill = StudioShape.Rounded(box,h/2f))
            using (Brush background = new SolidBrush(fill)) g.FillPath(background,pill);
            float x = 11*u, y = box.Top+h/2f;
            using (Pen pen = new Pen(ink,Math.Max(1.5f,1.7f*u)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                if (state.Tone == StatusTone.Ready)
                    g.DrawLines(pen,new[] { new PointF(x-3*u,y),new PointF(x-u,y+2*u),new PointF(x+3.5f*u,y-3*u) });
                else if (state.Tone == StatusTone.Attention)
                { g.DrawLine(pen,x,y-4*u,x,y+.4f*u); g.DrawLine(pen,x,y+3*u,x+.2f*u,y+3*u); }
                else if (state.Tone == StatusTone.NotReady) g.DrawLine(pen,x-3*u,y,x+3*u,y);
                else g.DrawEllipse(pen,x-3*u,y-3*u,6*u,6*u);
            }
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g,state.Label,Font,new Rectangle((int)(19*u),box.Top,Math.Max(1,width-(int)(22*u)),h),ink,flags);
            int detailX = box.Right+(int)(9*u);
            if (Width-detailX >= TextRenderer.MeasureText(state.Detail,Font).Width)
                TextRenderer.DrawText(g,state.Detail,Font,new Rectangle(detailX,0,Width-detailX,Height),
                    highContrast ? SystemColors.WindowText : ForeColor,flags);
        }
    }

    internal static class StudioShape
    {
        internal static GraphicsPath Rounded(RectangleF bounds,float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(2*radius,Math.Min(bounds.Width,bounds.Height));
            if (d <= 1) { path.AddRectangle(bounds); return path; }
            path.AddArc(bounds.Left,bounds.Top,d,d,180,90); path.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
            path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90); path.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
            path.CloseFigure(); return path;
        }
    }
}
