using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VRMogger
{
    // The outlines share a pixel scale, even across different aspect ratios.
    // They describe desktop output pixels, not the headset render resolution.
    internal static class DisplayDiagram
    {
        internal static RectangleF Fit(DisplayMode mode, DisplayMode other, RectangleF bounds)
        {
            if (mode == null) return RectangleF.Empty;
            if (other == null) other = mode;
            float scale = Math.Min(bounds.Width / Math.Max(mode.Width,other.Width),
                bounds.Height / Math.Max(mode.Height,other.Height));
            float w = mode.Width * scale, h = mode.Height * scale;
            return new RectangleF(bounds.X+(bounds.Width-w)/2,bounds.Y+(bounds.Height-h)/2,w,h);
        }

        internal static void Draw(Graphics g, RectangleF box, DisplayMode focus, DisplayMode reference,
            Color accent, Color muted, Font label, bool desktop, bool light, bool simple)
        {
            if (focus == null || box.Width < 70 || box.Height < 50) return;
            float u = g.DpiX / 96f;
            bool legend = box.Width >= 176*u && box.Height >= 130*u && reference != null;
            RectangleF area = box;
            if (legend) area.Height -= label.Height + 14*u;
            RectangleF front = Fit(focus,reference,area), back = Fit(reference,focus,area);
            Color line = Color.FromArgb(light ? 156 : 142,muted);
            if (!simple)
            {
                // Tile one dot rather than sending hundreds of individual GDI+ calls.
                int step = Math.Max(1,(int)Math.Round(12*u));
                using (Bitmap tile = new Bitmap(step,step))
                {
                    using (Graphics dot = Graphics.FromImage(tile))
                    using (Brush ink = new SolidBrush(Color.FromArgb(light ? 48 : 54,muted)))
                        dot.FillRectangle(ink,1,1,Math.Max(1,(int)Math.Round(u)),Math.Max(1,(int)Math.Round(u)));
                    using (TextureBrush pattern = new TextureBrush(tile))
                        g.FillRectangle(pattern,RectangleF.Inflate(area,16*u,8*u));
                }
            }
            if (!back.IsEmpty && back != front)
            {
                using (GraphicsPath path = StudioShape.Rounded(back,8*u))
                using (Brush fill = new SolidBrush(Color.FromArgb(16,muted)))
                { g.FillPath(fill,path); }
            }
            using (GraphicsPath face = StudioShape.Rounded(front,6*u))
            using (Brush fill = new SolidBrush(Color.FromArgb(light ? 55 : 44,accent)))
            using (Pen outline = new Pen(accent,1.6f*u))
            {
                g.FillPath(fill,face);
                if (!simple && front.Width > 12 && front.Height > 8)
                {
                    GraphicsState saved = g.Save();
                    g.SetClip(face,CombineMode.Intersect);
                    using (Pen wave = new Pen(Color.FromArgb(light ? 116 : 154,accent),1.1f*u))
                    {
                        float x=front.Left, y=front.Top, w=front.Width, h=front.Height;
                        for (int i=0; i<14; i++)
                        {
                            float t = i/13f;
                            g.DrawBezier(wave,x,y+h*(.48f+t*.59f), x+w*.36f,y+h*(1.12f-t*.57f),
                                x+w*.53f,y+h*(t*1.12f-.30f), x+w,y+h*(.24f+t*.62f));
                        }
                    }
                    g.Restore(saved);
                }
                g.DrawPath(outline,face);
            }
            if (!back.IsEmpty && back != front)
            {
                using (GraphicsPath path = StudioShape.Rounded(back,8*u))
                using (Pen pen = new Pen(line,1.25f*u) { DashStyle = DashStyle.Dash })
                    g.DrawPath(pen,path);
            }
            if (!legend) return;
            int mid=(int)(box.Left+box.Width/2), top=(int)(box.Bottom-label.Height-1);
            Key(g,mid-(int)(81*u),top,"Game",label,muted,desktop ? line : accent,desktop,u);
            Key(g,mid-(int)(7*u),top,"Desktop",label,muted,desktop ? accent : line,!desktop,u);
        }

        private static void Key(Graphics g,int x,int y,string text,Font font,Color ink,Color color,bool dashed,float u)
        {
            using (Pen stroke = new Pen(color,2*u) { DashStyle = dashed ? DashStyle.Dash : DashStyle.Solid })
                g.DrawLine(stroke,x,y+font.Height/2,x+14*u,y+font.Height/2);
            TextRenderer.DrawText(g,text,font,new Point(x+(int)(19*u),y),ink,TextFormatFlags.NoPadding);
        }
    }
}
