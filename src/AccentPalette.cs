using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VRMogger
{
    internal sealed class AccentPalette : TableLayoutPanel
    {
        internal AccentPalette(ToolTip tips, Action<Color> choose)
        {
            Name = "AccentPalette"; AccessibleName = "Accent color presets"; AccessibleRole = AccessibleRole.Grouping;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; TabStop = false;
            SuspendLayout();
            SetColumns(8);
            AddSwatch("Mint", 0x91efca, tips, choose);
            AddSwatch("Jade", 0x37be78, tips, choose);
            AddSwatch("Teal", 0x0b938d, tips, choose);
            AddSwatch("Ice", 0x7dcbff, tips, choose);
            AddSwatch("Azure", 0x377cdd, tips, choose);
            AddSwatch("Indigo", 0x5354ae, tips, choose);
            AddSwatch("Orchid", 0xc59aff, tips, choose);
            AddSwatch("Violet", 0x8f52d1, tips, choose);
            AddSwatch("Rose", 0xf58cb7, tips, choose);
            AddSwatch("Ruby", 0xcd3856, tips, choose);
            AddSwatch("Coral", 0xff9584, tips, choose);
            AddSwatch("Tangerine", 0xf48136, tips, choose);
            AddSwatch("Amber", 0xe8ac32, tips, choose);
            AddSwatch("Lemon", 0xf2e782, tips, choose);
            AddSwatch("Silver", 0xc6ccd6, tips, choose);
            AddSwatch("Graphite", 0x424b5a, tips, choose);
            ResumeLayout();
        }

        private void AddSwatch(string name, int rgb, ToolTip tips, Action<Color> choose)
        {
            Color color = Color.FromArgb(255, rgb >> 16, (rgb >> 8) & 255, rgb & 255);
            AccentSwatch swatch = new AccentSwatch(name, color) { TabIndex = Controls.Count };
            swatch.Click += delegate { choose(color); };
            tips.SetToolTip(swatch, name + " · " + swatch.AccessibleDescription);
            Controls.Add(swatch);
        }

        internal void SetColumns(int columns)
        {
            if (ColumnCount == columns) return;
            SuspendLayout();
            ColumnStyles.Clear(); ColumnCount = columns;
            for (int i = 0; i < columns; i++) ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
            ResumeLayout(true);
        }

        internal void ShowColor(Color color)
        {
            AccentSwatch tabEntry = (AccentSwatch)Controls[0];
            foreach (AccentSwatch swatch in Controls)
            {
                swatch.Checked = swatch.SwatchColor == color;
                if (swatch.Checked) tabEntry = swatch;
            }
            foreach (AccentSwatch swatch in Controls) swatch.TabStop = swatch == tabEntry;
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            foreach (AccentSwatch origin in Controls)
            {
                if (!origin.Focused) continue;
                int index = origin.TabIndex;
                switch (keys)
                {
                    case Keys.Left: index--; break;
                    case Keys.Right: index++; break;
                    case Keys.Up: index -= ColumnCount; break;
                    case Keys.Down: index += ColumnCount; break;
                    case Keys.Home: index = 0; break;
                    case Keys.End: index = Controls.Count - 1; break;
                    case Keys.Enter: break;
                    default: return base.ProcessCmdKey(ref message, keys);
                }
                var next = (AccentSwatch)Controls[(index + Controls.Count) % Controls.Count];
                next.Focus(); next.PerformClick();
                return true;
            }
            return base.ProcessCmdKey(ref message, keys);
        }
    }

    internal sealed class AccentSwatch : RadioButton
    {
        internal Color SwatchColor { get; private set; }
        private bool entering;

        internal AccentSwatch(string name, Color color)
        {
            Name = "Accent" + name; AccessibleName = name; AccessibleDescription = "#" + (color.ToArgb() & 0xffffff).ToString("X6");
            AccessibleRole = AccessibleRole.RadioButton; SwatchColor = color;
            // A saved custom color may leave all presets unchecked. Tabbing into the group must preserve it.
            AutoCheck = false; AutoSize = false; Height = 36; Width = 42;
            Dock = DockStyle.Fill; Margin = new Padding(1); Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnEnter(EventArgs e)
        {
            // Windows RadioButton can raise Click from OnEnter when focus moves programmatically.
            // The palette handles arrow selection explicitly. Focus alone preserves a custom accent.
            entering = true;
            try { base.OnEnter(e); }
            finally { entering = false; }
        }

        protected override void OnClick(EventArgs e)
        {
            if (!entering) base.OnClick(e);
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        { return new SwatchAccessibleObject(this); }

        private sealed class SwatchAccessibleObject : RadioButtonAccessibleObject
        {
            private readonly AccentSwatch swatch;
            internal SwatchAccessibleObject(AccentSwatch owner) : base(owner) { swatch = owner; }
            public override string Name
            {
                get { return swatch.AccessibleName; }
                set { swatch.AccessibleName = value; }
            }
            public override string Description { get { return swatch.AccessibleDescription; } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float scale = g.DpiX / 96f, inset = 4 * scale;
            g.Clear(BackColor);
            if (Width <= 2 * inset || Height <= 2 * inset) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF bounds = new RectangleF(inset, inset, Width - 2 * inset, Height - 2 * inset);
            Color outline = SystemInformation.HighContrast ? SystemColors.WindowText : Accent.Mix(BackColor, Accent.Ink(BackColor), .48);
            using (GraphicsPath face = StudioShape.Rounded(bounds, 5 * scale))
            using (Brush fill = new SolidBrush(SwatchColor))
            using (Pen edge = new Pen(outline, scale))
            {
                g.FillPath(fill, face); g.DrawPath(edge, face);
            }
            if (Checked)
            {
                float x = Width / 2f, y = Height / 2f;
                using (Pen check = new Pen(Accent.Ink(SwatchColor), 2.4f * scale))
                {
                    check.StartCap = check.EndCap = LineCap.Round; check.LineJoin = LineJoin.Round;
                    g.DrawLines(check, new[] { new PointF(x-6*scale, y), new PointF(x-2*scale, y+4*scale), new PointF(x+6*scale, y-5*scale) });
                }
            }
            if (Focused && ShowFocusCues)
            {
                bounds.Inflate(2.4f * scale, 2.4f * scale);
                using (GraphicsPath ring = StudioShape.Rounded(bounds, 7 * scale))
                using (Pen focus = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : Accent.Ink(BackColor), 2 * scale))
                    g.DrawPath(focus, ring);
            }
        }
    }
}
