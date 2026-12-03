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
        private bool showCurrent;
        private readonly Button compare, flyby;
        private readonly Timer flightTimer = new Timer { Interval = 33 };
        private readonly Stopwatch flight = new Stopwatch();
        private readonly Font eyebrow = new Font("Segoe UI", 9, FontStyle.Bold);
        private readonly Font readout = new Font("Segoe UI", 24, FontStyle.Bold);
        private readonly Font detail = new Font("Segoe UI", 10);
        private static readonly Color Lime = Color.FromArgb(205, 249, 111);
        private static readonly Color Ice = Color.FromArgb(151, 221, 255);

        public ModePreview()
        {
            Name = "ModePreview";
            AccessibleRole = AccessibleRole.Grouping;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Height = 186;
            Dock = DockStyle.Top;
            BackColor = Color.FromArgb(19, 29, 37);
            compare = new Button { Name = "CompareMode", Text = "Compare desktop", AutoSize = true,
                FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(34, 46, 56),
                Cursor = Cursors.Hand, Padding = new Padding(8, 1, 8, 1), UseVisualStyleBackColor = false };
            compare.FlatAppearance.BorderColor = Color.FromArgb(84, 104, 112);
            compare.FlatAppearance.MouseOverBackColor = Color.FromArgb(55, 69, 80);
            compare.Click += delegate { showCurrent = !showCurrent; UpdateView(); };
            flyby = new Button { Name = "Flyby", Text = "Flyby", AccessibleName = "Play headset flyby",
                AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = compare.BackColor, ForeColor = Color.White,
                Cursor = Cursors.Hand, Padding = new Padding(4, 0, 4, 0), UseVisualStyleBackColor = false };
            flyby.FlatAppearance.BorderColor = compare.FlatAppearance.BorderColor;
            flyby.Click += delegate { flight.Restart(); flightTimer.Start(); Invalidate(); };
            flightTimer.Tick += delegate { if (flight.ElapsedMilliseconds >= 2300) StopFlight(); Invalidate(); };
            VisibleChanged += delegate { if (!Visible) StopFlight(); };
            Controls.Add(compare); Controls.Add(flyby);
        }

        private void StopFlight() { flightTimer.Stop(); flight.Reset(); }

        public void SetModes(DisplayMode desktop, DisplayMode game)
        {
            current = desktop; mog = game;
            if (desktop == null || game == null) showCurrent = false;
            UpdateView();
        }

        private void UpdateView()
        {
            compare.Enabled = current != null && mog != null;
            compare.Text = showCurrent ? "Preview Mog Mode" : "Compare desktop";
            DisplayMode mode = showCurrent ? current : mog;
            AccessibleName = (showCurrent ? "Current desktop preview" : "Mog Mode preview") + (mode == null ? ", unavailable" : ", " + mode + ", " + Comparison());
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
            if (flyby != null) flyby.Location = new Point(Width - flyby.Width - (int)(12 * unit), (int)(10 * unit));
            compare.Location = new Point((int)(20 * unit), Height - compare.Height - (int)(14 * unit));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width <= 0 || Height <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color accent = showCurrent ? Ice : Lime;
            using (LinearGradientBrush sky = new LinearGradientBrush(ClientRectangle, Color.FromArgb(19, 26, 35),
                showCurrent ? Color.FromArgb(26, 57, 80) : Color.FromArgb(39, 64, 62), 10f)) g.FillRectangle(sky, ClientRectangle);

            GraphicsState state = g.Save();
            g.TranslateTransform(Width * 0.43f, 0);
            g.ScaleTransform(Width * 0.57f / 330f, Height / 180f);
            using (Brush stars = new SolidBrush(Color.FromArgb(100, 217, 240, 238)))
                for (int i = 0; i < 31; i++) g.FillEllipse(stars, (i * 83) % 329, (i * 43) % 63, 1.3f, 1.3f);
            DrawTerrain(g, accent, showCurrent);
            g.Restore(state);
            using (LinearGradientBrush fade = new LinearGradientBrush(new RectangleF(0, 0, Width * .78f, Height),
                Color.FromArgb(255, 19, 26, 35), Color.FromArgb(0, 19, 26, 35), 0f))
                g.FillRectangle(fade, 0, 0, Width * .78f, Height);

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
            DisplayMode mode = showCurrent ? current : mog;
            float unit = Math.Max(1f, Font.Height / 17f);
            float x = 20 * unit, y = 15 * unit;
            using (Brush accentBrush = new SolidBrush(accent))
            {
                g.FillRectangle(accentBrush, x, y + 5 * unit, 7 * unit, 7 * unit);
                g.DrawString(showCurrent ? "DESKTOP PREVIEW" : "MOG MODE PREVIEW", eyebrow, accentBrush, x + 13 * unit, y);
            }
            string dimensions = mode == null ? "No signal" : mode.Width + " × " + mode.Height;
            g.DrawString(dimensions, readout, Brushes.White, x - 2, y + 24 * unit);
            string refresh = mode == null ? "" : (mode.Refresh > 1 ? mode.Refresh + " Hz" : "Default refresh") + "   /   ";
            using (Brush muted = new SolidBrush(Color.FromArgb(208, 221, 222)))
                g.DrawString(refresh + Comparison(), detail, muted, x, y + 73 * unit);
            SettingsForm.RoundCorners(this, g);
        }

        // Perspective mesh with a single ridgeline. Both previews use the same landscape.
        private static void DrawTerrain(Graphics g, Color accent, bool desktop)
        {
            const int across = 36, depth = 23;
            PointF[] near = new PointF[across + 1];
            PointF[] far = new PointF[across + 1];
            for (int z = 0; z <= depth; z++)
            {
                double v = z / (double)depth;
                for (int i = 0; i <= across; i++)
                {
                    double u = i / (double)across;
                    double ridge = .35 + .15 * Math.Sin(u * 8.5) + .10 * Math.Cos(u * 15.0);
                    double amplitude = 66 + 24 * Math.Sin(u * 14.0) + 16 * Math.Cos(u * 9.0);
                    double height = amplitude * Math.Exp(-Math.Pow((v - ridge) * 4.8, 2))
                        + 13 * Math.Sin(u * 20 + v * 9) * Math.Sin(Math.PI * v);
                    far[i] = new PointF((float)(u * 407 - 47 + (u - .54) * v * 110),
                        (float)(96 + v * 106 - height + (desktop ? 5 : 0)));
                }
                if (z > 0)
                {
                    using (Brush face = new SolidBrush(Color.FromArgb(21 + z / 3, 43 + z / 3, 48 + z / 3)))
                    using (Pen wire = new Pen(Color.FromArgb(85 + z * 4, accent), .85f))
                    {
                        PointF[] strip = new PointF[2 * (across + 1)];
                        Array.Copy(near, strip, near.Length);
                        for (int i = 0; i <= across; i++) strip[across + 1 + i] = far[across - i];
                        g.FillPolygon(face, strip);
                        g.DrawLines(wire, far);
                        for (int i = 0; i <= across; i++) g.DrawLine(wire, near[i], far[i]);
                    }
                }
                PointF[] swap = near; near = far; far = swap;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { flightTimer.Dispose(); eyebrow.Dispose(); readout.Dispose(); detail.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
