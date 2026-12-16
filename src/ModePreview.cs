using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VRMogger
{
    // An illustration of the selected desktop mode. All interaction stays inside this control.
    internal sealed class ModePreview : Panel
    {
        private DisplayMode current, mog;
        private bool showCurrent, lightTheme, simple;
        private readonly Button compare, artOptions;
        private readonly ContextMenuStrip artMenu;
        private VisualProfile motionProfile = VisualProfile.Balanced;
        private readonly ToolStripItem match;
        internal event Action<Color> AccentMatched;
        private readonly Timer flightTimer = new Timer { Interval = 33 };
        private readonly Stopwatch flight = new Stopwatch();
        private readonly Font eyebrow, readout, metric, detail, caption;
        private Color themeAccent = Color.FromArgb(145, 239, 202);
        private Bitmap studio;
        internal bool HasStudio { get { return studio != null; } }
        internal void UseStudio(bool value)
        {
            if (HasStudio == value) return;
            if (studio != null) { studio.Dispose(); studio = null; }
            if (value)
            {
                using (System.IO.Stream stream = typeof(ModePreview).Assembly.GetManifestResourceStream("VRMogger.Visor.jpg"))
                using (Image original = Image.FromStream(stream))
                {
                    studio = new Bitmap(896,504,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(studio))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(original,0,0,896,504);
                    }
                }
            }
            UpdateSurface();
        }
        private GameArtwork artwork;
        internal bool HasHero { get { return artwork != null && artwork.Hero != null; } }
        internal bool HasLogo { get { return artwork != null && artwork.Logo != null; } }
        internal bool ShowingArtwork { get { return !showCurrent && (HasHero || HasLogo); } }
        private string gameTitle = "";
        internal void SetTheme(Color color, bool light)
        {
            themeAccent = color; lightTheme = light;
            StudioMenu.Apply(artMenu,light,color);
            UpdateSurface();
        }
        private void UpdateSurface()
        {
            bool paper = lightTheme && ((!HasHero && !HasStudio) || showCurrent);
            BackColor = paper ? Color.FromArgb(249,252,253) : Color.FromArgb(13,17,22);
            ForeColor = paper ? Color.FromArgb(16,32,43) : Color.FromArgb(247,250,253);
            foreach (Button button in new[] { compare,artOptions })
            {
                button.BackColor = paper ? Color.White : Color.FromArgb(33,39,46);
                button.ForeColor = ForeColor;
                button.FlatAppearance.BorderColor = Accent.Mix(button.BackColor,ForeColor,.16);
            }
            Invalidate();
        }
        internal void SetArtwork(string title, GameArtwork value)
        {
            if (artwork != null) artwork.Dispose();
            artwork = value; gameTitle = value == null ? title : value.Title;
            UpdateSurface();
            UpdateView();
        }

        internal ModePreview(StudioFont type)
        {
            eyebrow = type.Make(9,FontStyle.Bold); readout = type.Make(25,FontStyle.Bold);
            metric = type.Make(14,FontStyle.Bold); detail = type.Make(9.5f); caption = type.Make(9);
            Name = "ModePreview";
            AccessibleRole = AccessibleRole.Grouping;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Height = 188;
            Dock = DockStyle.Top;
            BackColor = Color.FromArgb(29, 31, 35);
            compare = new StudioButton { Name = "CompareMode", Text = "Compare desktop", AutoSize = true,
                FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(42, 45, 50),
                Cursor = Cursors.Hand, Padding = new Padding(8, 1, 8, 1), UseVisualStyleBackColor = false };
            compare.FlatAppearance.BorderColor = Color.FromArgb(87, 90, 96);
            compare.FlatAppearance.MouseOverBackColor = Color.FromArgb(55, 69, 80);
            compare.Click += delegate { showCurrent = !showCurrent; UpdateSurface(); UpdateView(); };
            artOptions = new StudioButton { Name = "ArtworkOptions", Text = "Artwork  ▾", AccessibleName = "Artwork options",
                AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = compare.BackColor, ForeColor = Color.White,
                Cursor = Cursors.Hand, Padding = compare.Padding, UseVisualStyleBackColor = false };
            artOptions.FlatAppearance.BorderColor = compare.FlatAppearance.BorderColor;
            artMenu = new ContextMenuStrip { ShowImageMargin = false };
            match = artMenu.Items.Add("Match accent to game",null,delegate {
                if (HasHero && AccentMatched != null) AccentMatched(Accent.FromArtwork(artwork.Hero));
            });
            match.Name = "MatchAccent"; match.Enabled = false;
            artMenu.Items.Add("Play headset flyby",null,delegate { flight.Restart(); flightTimer.Start(); Invalidate(); }).Name = "Flyby";
            artMenu.Opening += delegate { artMenu.Items["Flyby"].Enabled = InterfaceMotion.Allowed(motionProfile); };
            StudioMenu.Apply(artMenu,false,themeAccent);
            artOptions.ContextMenuStrip = artMenu;
            artOptions.Click += delegate { artMenu.Show(artOptions,new Point(0,artOptions.Height)); };
            flightTimer.Tick += delegate { if (flight.ElapsedMilliseconds >= 2300) StopFlight(); Invalidate(); };
            VisibleChanged += delegate { if (!Visible) StopFlight(); };
            Controls.Add(compare); Controls.Add(artOptions);
        }

        internal void SetMotion(VisualProfile profile, bool showArt)
        {
            simple = !showArt;
            motionProfile = profile;
            artOptions.Visible = showArt || InterfaceMotion.Allowed(profile);
            bool allowed = InterfaceMotion.Allowed(profile);
            if (!allowed) StopFlight();
            flightTimer.Interval = profile == VisualProfile.High ? 16 : 33;
            artMenu.Items["Flyby"].Enabled = allowed;
        }
        internal void StopFlight() { flightTimer.Stop(); flight.Reset(); }

        public void SetModes(DisplayMode desktop, DisplayMode game)
        {
            if (object.Equals(current,desktop) && object.Equals(mog,game) && AccessibleName != null) return;
            current = desktop; mog = game;
            if ((desktop == null || game == null) && showCurrent) { showCurrent = false; UpdateSurface(); }
            UpdateView();
        }

        private void UpdateView()
        {
            match.Enabled = HasHero;
            compare.Enabled = current != null && mog != null;
            compare.Text = showCurrent ? "Preview Mog Mode" : "Compare desktop";
            DisplayMode mode = showCurrent ? current : mog;
            AccessibleName = gameTitle + " " + (showCurrent ? "Current desktop preview" : "Mog Mode preview") + (mode == null ? ", unavailable" : ", " + mode + ", " + Comparison());
            Invalidate();
        }

        private string Comparison()
        {
            if (current == null || mog == null) return "Choose a connected display";
            if (showCurrent) return "Current Windows desktop";
            double ratio = (double)mog.Width * mog.Height / ((double)current.Width * current.Height);
            if (ratio == 1) return "Same desktop pixel count";
            double change = 100 * Math.Abs(1 - ratio);
            return (change < 1 ? "<1" : change.ToString("0")) + "% " + (ratio < 1 ? "fewer" : "more") + " desktop pixels";
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (compare == null) return;
            float unit = Math.Max(1f, Font.Height / 17f);
            compare.Location = new Point((int)(22 * unit), Height - compare.Height - (int)(18 * unit));
            if (artOptions != null) artOptions.Location = new Point(compare.Right + (int)(6 * unit), compare.Top);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width <= 0 || Height <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float unit = g.DpiX / 96f;
            bool paper = lightTheme && ((!HasHero && !HasStudio) || showCurrent);
            Color accent = Accent.Legible(themeAccent,BackColor);
            Color muted = paper ? Color.FromArgb(65,82,99) : Color.FromArgb(183,196,207);
            DisplayMode mode = showCurrent ? current : mog;
            bool wide = Width >= 660*unit && Height >= 212*unit;
            bool showDiagram = (!HasStudio || showCurrent) && !ShowingArtwork && mode != null && Width >= 386*unit;
            float diagramWidth = Math.Min(330*unit,Width*(wide ? .34f : .31f));
            float diagramX = Width-diagramWidth-30*unit;
            if (HasStudio && !showCurrent)
            {
                g.Clear(Color.FromArgb(3,7,15));
                float w = Math.Min(Width*(wide ? .54f : .61f),Height*1.87f);
                float h = w*9/16;
                float start = Width-w;
                g.DrawImage(studio,start,(Height-h)*.45f,w,h);
                int edge = (int)Math.Min(Width-1,start+w*.34f);
                using (LinearGradientBrush overlay = new LinearGradientBrush(new Rectangle(0,0,edge,Height),
                    Color.FromArgb(255,12,18,30),Color.FromArgb(0,3,7,15),0f))
                {
                    overlay.Blend = new Blend { Positions = new[] { 0f,.68f,1f }, Factors = new[] { 0f,.22f,1f } };
                    g.FillRectangle(overlay,0,0,edge,Height);
                }
            }
            else if (HasHero && !showCurrent)
            {
                Bitmap hero = artwork.Hero;
                float ratio = Math.Max(Width/(float)hero.Width,Height/(float)hero.Height);
                float w = hero.Width*ratio, h = hero.Height*ratio;
                g.DrawImage(hero,(Width-w)/2,(Height-h)/2,w,h);
                using (LinearGradientBrush fade = new LinearGradientBrush(ClientRectangle,
                    Color.FromArgb(252,9,12,17), Color.FromArgb(30,9,12,17), 0f))
                {
                    fade.Blend = new Blend { Positions = new float[] { 0,.43f,.68f,1 }, Factors = new float[] { 0,.08f,.50f,1 } };
                    g.FillRectangle(fade,ClientRectangle);
                }
            }
            else
            {
                if (!simple)
                {
                    Color end = Accent.Mix(BackColor,themeAccent,paper ? .22 : .18);
                    using (LinearGradientBrush sky = new LinearGradientBrush(ClientRectangle,BackColor,end,8f))
                        g.FillRectangle(sky,ClientRectangle);
                }
                if (showDiagram)
                {
                    RectangleF box = new RectangleF(diagramX,26*unit,diagramWidth,Height-48*unit);
                    if (!wide) box.Height = Math.Min(box.Height, compare.Top-36*unit);
                    DisplayDiagram.Draw(g,box,mode,showCurrent ? mog : current,accent,muted,caption,showCurrent,paper,simple);
                }
            }
            if (!showCurrent && HasLogo && Width > 340*unit)
            {
                Bitmap logo = artwork.Logo;
                float scale = Math.Min(1f,Math.Min(Width*.25f/logo.Width,Height*.29f/logo.Height));
                float w = logo.Width*scale, h = logo.Height*scale;
                g.DrawImage(logo,Width-w-18*unit,!wide ? (Height-h)*.45f : Height-h-17*unit,w,h);
            }

            if (flight.IsRunning)
            {
                float t = Math.Min(1f, flight.ElapsedMilliseconds / 2300f);
                GraphicsState flightState = g.Save();
                g.TranslateTransform(Width * (1.07f - .70f * t), Height * (.47f - .22f * (float)Math.Sin(Math.PI * t)));
                g.ScaleTransform(Height / 186f, Height / 186f);
                g.RotateTransform(-9 + 15 * (float)Math.Sin(Math.PI * 2 * t));
                using (Brush visor = new SolidBrush(accent))
                using (Pen line = new Pen(accent, 1.7f))
                {
                    g.FillPolygon(visor, new PointF[] { new PointF(-15,-6), new PointF(12,-6), new PointF(15,-2), new PointF(12,6),
                        new PointF(5,7), new PointF(0,3), new PointF(-4,7), new PointF(-12,6) });
                    g.DrawArc(line, -10,-11,20,14,185,155); g.DrawLine(line,19,-2,32,-2); g.DrawLine(line,19,3,26,3);
                }
                g.Restore(flightState);
            }
            int x=(int)(22*unit), top=(int)((wide ? 21 : 14)*unit);
            TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            string context = showCurrent ? "CURRENT DESKTOP" : "GAME PREVIEW";
            int safeWidth = Math.Max(1,showDiagram ? (int)diagramX-x-(int)(10*unit) : !showCurrent && HasLogo ? (int)(Width*.69f)-x : Width-2*x);
            if (HasStudio && !showCurrent) safeWidth = (int)(Width*.55f)-x;
            TextRenderer.DrawText(g,context,eyebrow,new Rectangle(x,top,safeWidth,eyebrow.Height+3),accent,flags);
            string dimensions = mode == null ? "Unavailable" : mode.Width + " × " + mode.Height;
            string hz = mode == null ? "—" : mode.Refresh <= 1 ? "Default" : mode.Refresh + " Hz";
            string name = string.IsNullOrEmpty(gameTitle) ? (showCurrent ? "Current desktop" : "Default game mode") : gameTitle;
            int titleTop = top + eyebrow.Height + (int)(4*unit);
            TextRenderer.DrawText(g,name,readout,new Rectangle(x,titleTop,safeWidth,readout.Height+4),ForeColor,flags);
            int metricsTop = titleTop + readout.Height + (int)((wide ? (Height >= 250*unit ? 26 : 15) : 6)*unit);
            if (wide)
            {
                int col1=(int)(146*unit), col2=(int)(106*unit);
                int available = Math.Max((int)(112*unit),Math.Min(safeWidth-col1-col2,(int)(180*unit)));
                using (Pen line = new Pen(Color.FromArgb(65,muted)))
                    foreach (int divider in new[] { x+col1, x+col1+col2 })
                        g.DrawLine(line,divider-15*unit,metricsTop+2*unit,divider-15*unit,metricsTop+40*unit);
                Metric(g,x,metricsTop,col1-(int)(12*unit),"Resolution",dimensions,muted,flags);
                Metric(g,x+col1,metricsTop,col2-(int)(12*unit),"Refresh rate",hz,muted,flags);
                string pixels = current == null || mog == null ? "—" : showCurrent ? ((long)current.Width*current.Height/1000000.0).ToString("0.##")+" MP" :
                    Comparison().Replace(" desktop pixels","").Replace("Same desktop pixel count","Unchanged");
                Metric(g,x+col1+col2,metricsTop,available,"Desktop pixels",pixels,muted,flags);
            }
            else
            {
                TextRenderer.DrawText(g,dimensions + "   ·   " + hz,detail,new Rectangle(x,metricsTop,safeWidth,detail.Height+3),ForeColor,flags);
                if (metricsTop+2*detail.Height+4 < compare.Top)
                    TextRenderer.DrawText(g,Comparison(),detail,new Rectangle(x,metricsTop+detail.Height+3,safeWidth,detail.Height+2),muted,flags);
            }
            SettingsForm.RoundCorners(this, g);
        }

        private void Metric(Graphics graphics,int x,int y,int width,string label,string value,Color muted,TextFormatFlags flags)
        {
            TextRenderer.DrawText(graphics,label,detail,new Rectangle(x,y,width-4,detail.Height+2),muted,flags);
            TextRenderer.DrawText(graphics,value,metric,new Rectangle(x,y+detail.Height+3,width-4,metric.Height+2),label == "Desktop pixels" && !showCurrent ? Accent.Legible(themeAccent,BackColor) : ForeColor,flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (studio != null) studio.Dispose(); artMenu.Dispose(); if (artwork != null) artwork.Dispose(); flightTimer.Dispose(); caption.Dispose(); eyebrow.Dispose(); readout.Dispose(); metric.Dispose(); detail.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
