using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VRMogger
{
    // Keep the resizable HWND and system commands. Only the dashboard takes over the caption.
    public sealed partial class SettingsForm : Form, IMessageFilter
    {
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] private static extern IntPtr GetSystemMenu(IntPtr window,bool reset);
        [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu,int flags,int x,int y,int reserved,IntPtr owner,IntPtr bounds);
        private bool filterInstalled;
        private Control headerArea;
        private FrameAction zoom;
        private readonly bool integrated = Environment.OSVersion.Platform == PlatformID.Win32NT && !SystemInformation.HighContrast;

        private FlowLayoutPanel FrameTools()
        {
            FlowLayoutPanel tools = Flow();
            tools.Name = "FrameTools"; tools.WrapContents = false;
            theme.Anchor = AnchorStyles.Left;
            theme.Margin = new Padding(0,1,integrated ? 10 : 0,1);
            tools.Controls.Add(theme);
            if (integrated)
            {
                FrameAction minimize = new FrameAction("Minimize",0), close = new FrameAction("Close window",2);
                zoom = new FrameAction("Maximize",1);
                minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
                zoom.Click += delegate { ToggleZoom(); };
                close.Click += delegate { Close(); };
                tools.Controls.Add(minimize); tools.Controls.Add(zoom); tools.Controls.Add(close);
                Resize += delegate {
                    bool maximized = WindowState == FormWindowState.Maximized;
                    if (zoom.Restore != maximized)
                    {
                        zoom.Restore = maximized; zoom.AccessibleName = maximized ? "Restore window" : "Maximize";
                        zoom.Invalidate();
                    }
                };
            }
            return tools;
        }

        protected override void SetClientSizeCore(int width,int height)
        {
            // The entire HWND is client area. Avoid adding the stock caption and borders a second time.
            if (integrated && IsHandleCreated) Size = new Size(width,height);
            else base.SetClientSizeCore(width,height);
        }

        private void ToggleZoom()
        { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }

        internal int FrameHit(Point p)
        {
            if (WindowState == FormWindowState.Normal)
            {
                int n = Pixels(6);
                bool left = p.X < n, right = p.X >= ClientSize.Width-n;
                if (p.Y < n) return left ? 13 : right ? 14 : 12;
                if (p.Y >= ClientSize.Height-n) return left ? 16 : right ? 17 : 15;
                if (left || right) return left ? 10 : 11;
            }
            if (headerArea == null || !headerArea.IsHandleCreated) return 1;
            Point screen = PointToScreen(p);
            int limit = PointToClient(headerArea.PointToScreen(new Point(0,headerArea.Height))).Y;
            if (p.Y >= limit) return 1;
            Control child = this;
            while ((child=child.GetChildAtPoint(child.PointToClient(screen),GetChildAtPointSkip.Invisible)) != null)
                if (child is ButtonBase || child is ComboBox || child == tourRow) return 1;
            return 2;
        }
        protected override void WndProc(ref Message m)
        {
            if (integrated && m.Msg == 0x83) { m.Result = IntPtr.Zero; return; } // WM_NCCALCSIZE
            if (integrated && m.Msg == 0x84 && IsHandleCreated)
            {
                int point = unchecked((int)m.LParam.ToInt64());
                m.Result = (IntPtr)FrameHit(PointToClient(new Point((short)point,(short)(point>>16)))); return;
            }
            base.WndProc(ref m);
            if (integrated && m.Msg == 0x24 && m.LParam != IntPtr.Zero && IsHandleCreated)
            {
                // Respect taskbar and monitor origin when maximizing on a secondary screen.
                Screen currentScreen = Screen.FromHandle(Handle);
                Rectangle screen = currentScreen.Bounds, area = currentScreen.WorkingArea;
                Marshal.WriteInt32(m.LParam,8,area.Width); Marshal.WriteInt32(m.LParam,12,area.Height);
                Marshal.WriteInt32(m.LParam,16,area.Left-screen.Left); Marshal.WriteInt32(m.LParam,20,area.Top-screen.Top);
            }
        }
        bool IMessageFilter.PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x201 && m.Msg != 0x203 && m.Msg != 0x204 && m.Msg != 0x200) return false;
            if (!Visible || !Enabled || WindowState == FormWindowState.Minimized || !IsHandleCreated) return false;
            Control child = Control.FromHandle(m.HWnd);
            if (child == null || child == this || child.FindForm() != this || child.Capture) return false;
            Point screen = Cursor.Position, p = PointToClient(screen);
            if (!ClientRectangle.Contains(p)) return false;
            if (m.Msg == 0x200 && p.X > Pixels(7) && p.Y > Pixels(7) && p.X < ClientSize.Width-Pixels(7) && p.Y < ClientSize.Height-Pixels(7)) return false;
            int hit = FrameHit(p);
            if (hit == 1) return false;
            if (m.Msg == 0x200)
            {
                if (hit == 2) return false;
                Cursor.Current = (hit==10 || hit==11) ? Cursors.SizeWE : (hit==12 || hit==15) ? Cursors.SizeNS :
                    (hit==13 || hit==17) ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return true;
            }
            if (m.Msg == 0x204)
            {
                if (hit != 2) return false;
                int command = TrackPopupMenu(GetSystemMenu(Handle,false),0x102,screen.X,screen.Y,0,Handle,IntPtr.Zero);
                if (command != 0) SendMessage(Handle,0x112,(IntPtr)command,IntPtr.Zero);
            }
            else if (m.Msg == 0x203 && hit == 2) ToggleZoom();
            else
            {
                ReleaseCapture();
                SendMessage(Handle,0xA1,(IntPtr)hit,(IntPtr)((screen.X & 0xffff) | (screen.Y<<16)));
            }
            return true;
        }
        private void AttachFrame()
        {
            if (integrated && !filterInstalled) { Application.AddMessageFilter(this); filterInstalled = true; }
        }
        private void DetachFrame()
        {
            if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled = false; }
        }
    }

    internal sealed class FrameAction : Button
    {
        private readonly int kind;
        private bool over;
        internal bool Restore;
        internal FrameAction(string label,int action)
        {
            kind = action; AccessibleName = label; Name = "Window" + label.Replace(" ","");
            AccessibleRole = AccessibleRole.PushButton; FlatStyle = FlatStyle.Flat;
            Margin = Padding.Empty; Size = new Size(39,36); TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over=true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over=false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Color surface = Parent.BackColor;
            g.Clear(surface); g.SmoothingMode = SmoothingMode.AntiAlias;
            float u=g.DpiX/96f, x=Width/2f, y=Height/2f;
            if (over || (Focused && ShowFocusCues))
            {
                using (GraphicsPath hit = StudioShape.Rounded(new RectangleF(1,1,Width-2,Height-2),8*u))
                using (Brush brush = new SolidBrush(kind==2 ? Color.FromArgb(198,48,64) : Accent.Mix(surface,ForeColor,.14))) g.FillPath(brush,hit);
            }
            using (Pen p=new Pen(kind==2 && (over || (Focused && ShowFocusCues)) ? Color.White : ForeColor,1.25f*u))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                float r=5*u;
                if (kind==0) g.DrawLine(p,x-r,y,x+r,y);
                else if (kind==2) { g.DrawLine(p,x-r,y-r,x+r,y+r); g.DrawLine(p,x-r,y+r,x+r,y-r); }
                else
                {
                    if (Restore)
                    {
                        g.DrawLines(p,new[]{new PointF(x-r+2*u,y-r),new PointF(x-r+2*u,y-r-u),new PointF(x+r+u,y-r-u),new PointF(x+r+u,y+r-2*u),new PointF(x+r,y+r-2*u)});
                        x-=u; y+=u; r-=u;
                    }
                    using (GraphicsPath box=StudioShape.Rounded(new RectangleF(x-r,y-r,2*r,2*r),2*u)) g.DrawPath(p,box);
                }
            }
        }
    }
}
