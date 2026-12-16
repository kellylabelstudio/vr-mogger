using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VRMogger
{
    internal static class WindowCaption
    {
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static int ColorRef(Color color) { return color.R | (color.G << 8) | (color.B << 16); }

        internal static void Initialize(Form form, bool light, Color background, Color foreground)
        {
            if (!form.IsHandleCreated || Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            // Once per HWND. Windows owns the radius and the square edges when snapped or maximized.
            // An unsupported attribute leaves the system frame intact.
            int corners = DWMWCP_ROUND;
            DwmSetWindowAttribute(form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));
            ApplyColors(form, light, background, foreground);
        }

        internal static void ApplyColors(Form form, bool light, Color background, Color foreground)
        {
            if (!form.IsHandleCreated || Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            bool system = SystemInformation.HighContrast;
            int dark = !system && !light ? 1 : 0;
            int caption = system ? -1 : ColorRef(background);
            int text = system ? -1 : ColorRef(foreground);
            // Older versions of DWM ignore attributes they do not implement.
            if (DwmSetWindowAttribute(form.Handle, 20, ref dark, 4) < 0)
                DwmSetWindowAttribute(form.Handle, 19, ref dark, 4);
            DwmSetWindowAttribute(form.Handle, 35, ref caption, 4);
            DwmSetWindowAttribute(form.Handle, 36, ref text, 4);
        }
    }

    internal sealed class StudioMenu : ProfessionalColorTable
    {
        private readonly Color surface, selection, border;
        private StudioMenu(bool light, Color accent)
        {
            surface = light ? Color.FromArgb(248,248,249) : Color.FromArgb(39,41,45);
            selection = Accent.Mix(surface,accent,.18);
            border = Accent.Mix(surface,light ? Color.Black : Color.White,.17);
        }
        public override Color ToolStripDropDownBackground { get { return surface; } }
        public override Color MenuItemSelected { get { return selection; } }
        public override Color MenuItemBorder { get { return selection; } }
        public override Color MenuBorder { get { return border; } }
        public override Color SeparatorDark { get { return border; } }
        public override Color SeparatorLight { get { return surface; } }
        public override Color ImageMarginGradientBegin { get { return surface; } }
        public override Color ImageMarginGradientMiddle { get { return surface; } }
        public override Color ImageMarginGradientEnd { get { return surface; } }
        internal static void Apply(ContextMenuStrip menu, bool light, Color accent)
        {
            if (SystemInformation.HighContrast) return;
            StudioMenu colors = new StudioMenu(light,accent);
            menu.BackColor = colors.surface;
            menu.ForeColor = light ? Color.FromArgb(32,35,39) : Color.FromArgb(242,243,244);
            menu.Renderer = new ToolStripProfessionalRenderer(colors) { RoundedEdges = false };
        }
    }

    // Native Button keeps keyboard, accessibility, mnemonic and dialog semantics.
    internal sealed class StudioButton : Button
    {
        internal int Glyph = -1, MarkerDirection = 1;
        internal bool ShowGlyph = true, SelectedPage, Rich;
        internal float Transition = 1;

        private bool hovered, pressed;

        internal StudioButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ClipBannerButton();
        }
        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            ClipBannerButton();
        }
        private void ClipBannerButton()
        {
            if (!(Parent is ModePreview) || Width < 10 || Height < 10) return;
            int d = Math.Min(Font.Height,Math.Min(Width,Height));
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(0,0,d,d,180,90); path.AddArc(Width-d,0,d,d,270,90);
                path.AddArc(Width-d,Height-d,d,d,0,90); path.AddArc(0,Height-d,d,d,90,90); path.CloseFigure();
                Region previous = Region; Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 3 || Height < 3) return;
            Graphics g = e.Graphics;
            float scale = g.DpiX / 96f;
            Color parent = Parent == null ? BackColor : Parent.BackColor;
            Color fill = Enabled && (hovered || pressed) ? Accent.Mix(BackColor, ForeColor, pressed ? .18 : .09) : BackColor;
            Color ink = Enabled ? ForeColor : Accent.Mix(ForeColor, fill, .5);
            // Artwork-backed buttons must leave the image intact outside their rounded face.
            g.Clear(parent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = Math.Min(18 * scale, Math.Min(Width - 2, Height - 2));
            using (GraphicsPath path = new GraphicsPath())
            {
                float w = Width - 1.5f, h = Height - 1.5f;
                path.AddArc(.5f, .5f, d, d, 180, 90); path.AddArc(w-d, .5f, d, d, 270, 90);
                path.AddArc(w-d,h-d,d,d,0,90); path.AddArc(.5f,h-d,d,d,90,90); path.CloseFigure();
                if (Rich && Enabled && (SelectedPage || (Tag as string) == "primary") && !SystemInformation.HighContrast)
                {
                    Color end = SelectedPage ? Accent.Mix(fill,parent,.57) : Accent.Mix(fill,Color.White,.18);
                    using (Brush gloss = new LinearGradientBrush(ClientRectangle,fill,end,18f)) g.FillPath(gloss,path);
                    using (Pen rim = new Pen(Accent.Mix(fill,ink,.15))) g.DrawPath(rim,path);
                }
                else using (Brush brush = new SolidBrush(fill)) g.FillPath(brush,path);
                if (FlatAppearance.BorderSize > 0)
                    using (Pen pen = new Pen(FlatAppearance.BorderColor)) g.DrawPath(pen,path);
            }
            Rectangle textBounds = ClientRectangle;
            TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (SelectedPage)
            {
                float length = (8 + 8 * Transition) * scale;
                float offset = MarkerDirection * 7 * (1-Transition) * scale;
                using (Pen marker = new Pen(ink,2*scale))
                {
                    marker.StartCap = marker.EndCap = LineCap.Round;
                    if (ShowGlyph) g.DrawLine(marker,3*scale,(Height-length)/2+offset,3*scale,(Height+length)/2+offset);
                    else g.DrawLine(marker,(Width-length)/2+offset,Height-3*scale,(Width+length)/2+offset,Height-3*scale);
                }
            }
            if (Glyph >= 0 && ShowGlyph)
            {
                GraphicsState saved = g.Save();
                g.TranslateTransform(13 * scale, (Height - 18 * scale) / 2f); g.ScaleTransform(scale,scale);
                using (Pen pen = new Pen(ink, 1.45f))
                {
                    pen.LineJoin = LineJoin.Round; pen.StartCap = pen.EndCap = LineCap.Round;
                    DrawGlyph(g,pen,Glyph);
                }
                g.Restore(saved);
                textBounds.X += (int)(40 * scale); textBounds.Width -= (int)(45 * scale); flags |= TextFormatFlags.Left;
            }
            else flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g,Text,Font,textBounds,ink,flags);
            if (Focused && ShowFocusCues)
            {
                Rectangle focus = ClientRectangle; focus.Inflate(-4, -4);
                ControlPaint.DrawFocusRectangle(g,focus,ink,fill);
            }
        }
        internal static void DrawGlyph(Graphics g, Pen p, int glyph)
        {
            switch (glyph)
            {
                case 0:
                    g.DrawRectangle(p,1,2,16,11); g.DrawLine(p,9,13,9,16); g.DrawLine(p,5,16,13,16); break;
                case 1:
                    g.DrawRectangle(p,1,3,4,12); g.DrawRectangle(p,8,3,3,12); g.DrawLine(p,14,4,17,15); break;
                case 2:
                    g.DrawLine(p,1,5,16,5); g.DrawLine(p,1,13,16,13); g.DrawEllipse(p,4,3,4,4); g.DrawEllipse(p,10,11,4,4); break;
                case 4:
                    g.DrawLines(p,new[] { new PointF(2,2),new PointF(16,2),new PointF(16,12),new PointF(9,12),
                        new PointF(5,16),new PointF(5,12),new PointF(2,12),new PointF(2,2) });
                    g.DrawLine(p,5,7,12,7); break;
                case 5:
                    g.DrawArc(p,2,2,14,14,-65,288); g.DrawLine(p,2,1,2,5); g.DrawLine(p,2,5,6,5); break;
                case 3:
                    g.DrawEllipse(p,1,1,15,15);
                    using (Brush brush = new SolidBrush(p.Color)) g.FillPie(brush,1,1,15,15,270,180); break;
            }
        }
    }

    internal sealed class ThemePill : Button
    {
        internal bool Light;
        internal float Progress = 1;
        internal ThemePill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer,true);
            FlatStyle = FlatStyle.Flat; Cursor = Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Height < 8 || Width < Height) return;
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            float d = Height-2, left = Height*.52f, right = Width-left, y = Height*.5f;
            Color surface = Light ? Color.FromArgb(244,243,238) : Color.FromArgb(24,26,32);
            using (GraphicsPath path = new GraphicsPath())
            using (Brush rail = new SolidBrush(surface))
            using (Pen edge = new Pen(Accent.Mix(surface,ForeColor,.25)))
            {
                path.AddArc(1,1,d,d,90,180); path.AddArc(Width-d-1,1,d,d,270,180); path.CloseFigure();
                g.FillPath(rail,path); g.DrawPath(edge,path);
            }
            float step = Light ? Progress : 1-Progress;
            float cx = right + (left-right)*step;
            float radius = d*.42f;
            using (Brush active = new SolidBrush(Light ? Color.FromArgb(255,227,155) : Color.FromArgb(47,64,100)))
                g.FillEllipse(active,cx-radius,y-radius,2*radius,2*radius);
            GraphicsState state = g.Save(); g.TranslateTransform(left,y); g.ScaleTransform(d/31,d/31);
            using (Pen sun = new Pen(Light ? Color.FromArgb(125,76,8) : Color.FromArgb(191,169,116),1.4f))
            {
                g.DrawEllipse(sun,-3.4f,-3.4f,6.8f,6.8f);
                for (int i=0;i<8;i++) { g.DrawLine(sun,0,-5.2f,0,-7.4f); g.RotateTransform(45); }
            }
            g.Restore(state); state = g.Save(); g.TranslateTransform(right,y); g.ScaleTransform(d/31,d/31);
            using (Pen moon = new Pen(Light ? Color.FromArgb(100,107,123) : Color.FromArgb(222,235,255),1.65f))
            using (GraphicsPath arc = new GraphicsPath())
            {
                arc.AddBezier(-2,-7,-8,-6,-9,2,-4,6);
                arc.AddBezier(-4,6,0,10,7,6,8,2); arc.AddBezier(8,2,1,5,-4,0,-2,-7);
                g.DrawPath(moon,arc);
            }
            g.Restore(state);
            if (Focused && ShowFocusCues) { Rectangle r = ClientRectangle; r.Inflate(-3,-3); ControlPaint.DrawFocusRectangle(g,r,ForeColor,surface); }
        }
    }

    internal sealed class StudioChoice : ComboBox
    {
        internal Color SelectionColor = SystemColors.Highlight;
        internal StudioChoice() { DrawMode = DrawMode.OwnerDrawFixed; SetMetrics(); }

        // A DropDownList can display taller than the size WinForms remembers for an auto row.
        // Give the table an ordinary panel with the full height of the native edit surface.
        internal static Panel Field(ComboBox choice)
        {
            Panel row = new Panel { Width = 1, Dock = DockStyle.Top, Margin = Padding.Empty, TabStop = false };
            choice.Dock = DockStyle.Top;
            row.Controls.Add(choice);
            EventHandler measure = delegate {
                int height = Math.Max(choice.MinimumSize.Height,choice.Height);
                if (row.Height != height && !row.Disposing) row.Height = height;
            };
            choice.SizeChanged += measure;
            choice.FontChanged += measure;
            choice.HandleCreated += measure;
            measure(null,EventArgs.Empty);
            return row;
        }
        private void SetMetrics()
        {
            ItemHeight = Font.Height + Math.Max(6,Font.Height/2);
            MinimumSize = new Size(0,ItemHeight + 2 * SystemInformation.Border3DSize.Height + 4);
        }
        public override Size GetPreferredSize(Size proposed)
        {
            Size size = base.GetPreferredSize(proposed);
            size.Height = Math.Max(size.Height,Math.Max(MinimumSize.Height,Height));
            return size;
        }
        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            SetMetrics();
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int PaintWindow = 0x000F, Print = 0x0317, PrintClient = 0x0318;
            bool printing = (m.Msg == Print || m.Msg == PrintClient) && m.WParam != IntPtr.Zero;
            if ((!printing && m.Msg != PaintWindow) || !IsHandleCreated || SystemInformation.HighContrast || Width < 20) return;
            using (Graphics g = printing ? Graphics.FromHdc(m.WParam) : Graphics.FromHwnd(Handle))
            {
                float scale = g.DpiX / 96f;
                int pad = Math.Max(4,(int)(8 * scale));
                Color ink = Enabled ? ForeColor : Accent.Mix(ForeColor,BackColor,.42);
                using (Brush surface = new SolidBrush(Parent == null ? BackColor : Parent.BackColor)) g.FillRectangle(surface,ClientRectangle);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath face = StudioShape.Rounded(new RectangleF(.5f,.5f,Width-1,Height-1),7*scale))
                using (Brush fill = new SolidBrush(BackColor))
                using (Pen border = new Pen(Focused ? Accent.Legible(SelectionColor,BackColor) : Accent.Mix(BackColor,ForeColor,.15)))
                { g.FillPath(fill,face); g.DrawPath(border,face); }
                Rectangle r = new Rectangle(pad,0,Math.Max(0,Width-4*pad),Height);
                TextRenderer.DrawText(g,Text,Font,r,ink,TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                float x = Width - 1.65f*pad, y = Height/2f;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen pen = new Pen(ink,1.4f*scale))
                    g.DrawLines(pen,new[] { new PointF(x-3.5f*scale,y-1.5f*scale),new PointF(x,y+2*scale),new PointF(x+3.5f*scale,y-1.5f*scale) });
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            Color bg = selected ? Accent.Mix(BackColor,SelectionColor,.23) : BackColor;
            Color fg = selected ? Accent.Legible(SelectionColor,bg) : ForeColor;
            using (Brush brush = new SolidBrush(bg)) e.Graphics.FillRectangle(brush,e.Bounds);
            Rectangle r = e.Bounds; r.X += 5; r.Width -= 5;
            TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,r,fg,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        }
    }
}
