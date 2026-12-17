using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VRMogger
{
    public sealed partial class SettingsForm : Form
    {
        private Settings draft, lastSaved;
        private readonly IDisplayService displays;
        private readonly Func<Settings, string> save;
        private readonly StudioFont face = new StudioFont();
        private readonly Font headingFont, brandFont, strongFont, smallFont, bodyFont;
        private CheckBox useGameArt;
        private TableLayoutPanel gameFields, gameTarget;
        private readonly string[] navNames = { "Display", "Games", "Preferences", "Appearance" };
        private readonly string[] titles = { "Display", "Game library", "Preferences", "Appearance" };
        private readonly string[] subtitles = { "Set the default monitor and game mode.",
            "Choose a monitor and mode for each game.", "Manage restoration, startup and sharing.", "Adjust color, motion and game artwork." };
        private readonly Button[] nav = new Button[4];
        private readonly Panel[] pages = new Panel[4];
        private Panel rail;
        private TableLayoutPanel workspace, links, brand, fieldGrid, monitorCard, modeCard, footer;
        private PictureBox mark;
        private Label previewScope, shortcut;
        private bool themed;
        private bool? compactLayout, pairedFields;
        private bool arranging, wasMinimized, released;
        private Label title, subtitle, monitorStatus, desktopReadout, overrideHint;
        private StatusReadout status;
        private AutomationStatus automation = AutomationStatus.Ready;
        internal Action WelcomeDismissed, RefreshConnections;
        private Button theme, saveButton, remove;
        private ComboBox monitorBox, gameMonitor;
        private readonly List<DisplayMode> overrideModes = new List<DisplayMode>();
        private Button pinMode, otherDisplaysButton, finishDisplays;
        private TableLayoutPanel extraCard, extraList;
        private bool editingDisplays;
        private ModePicker gameBox, desktopBox, overrideBox;
        private CheckBox shareMedia, captured, steamOnly, autostart, startMinimized, logging;
        private ListBox triggers;
        private TextBox processInput;
        private NumericUpDown delay;
        private ModePreview preview;
        private DisplayMode current;
        private bool loadingMonitors, loadingOverride;
        private int section, tourStep;
        private readonly bool firstTour;
        private readonly string initialTrigger;
        private readonly ArtworkStore artworkStore;
        private readonly string steamRoot;
        private static readonly SemaphoreSlim ArtGate = new SemaphoreSlim(1, 1);
        private CancellationTokenSource artRequest;
        private string artKey;
        private readonly HashSet<string> missingTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool shown, syncing;
        private readonly InterfaceMotion motion = new InterfaceMotion();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly ToolTip tips = new ToolTip();
        private ComboBox profileBox;
        private Label profileHint;
        private TableLayoutPanel customVisuals;
        private CheckBox showArt, transitions, flyby, smooth;
        private bool syncingCustom;
        private Button testMode, testOverride;
        private bool edited;
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);
        internal bool CanCloseForUpdate
        {
            get
            {
                return shown && !edited && processInput.TextLength == 0 && IsHandleCreated && Enabled &&
                    (Environment.OSVersion.Platform != PlatformID.Win32NT || IsWindowEnabled(Handle));
            }
        }
        private bool trialAllowed;
        internal Action<string,DisplayMode> TestRequested;
        internal Action MogModeRequested;
        private StudioSwitch mogMode;
        private FlowLayoutPanel displayActions;
        private MogModeState? mogState;
        private ComboBox previewGame;
        private Panel previewGameField;
        private Button colorPicker, tourNext;
        private AccentPalette accentPalette;
        private Label tourText;
        private TableLayoutPanel tourRow;
        private CheckBox downloadArt;
        private Color AccentColor { get { return Color.FromArgb(unchecked((int)0xff000000) | draft.AccentRgb); } }

        public SettingsForm(Settings settings, IDisplayService service, Func<Settings, string> onSave, Icon icon)
            : this(settings, service, onSave, icon, false, null) { }

        internal SettingsForm(Settings settings, IDisplayService service, Func<Settings, string> onSave, Icon icon,
            bool offerTour, string running, string steam = null, string cache = null, ArtworkStore source = null)
        {
            firstTour = offerTour; initialTrigger = running;
            steamRoot = steam ?? SteamGame.SteamRoot();
            artworkStore = source ?? new ArtworkStore(steamRoot, cache ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VRMogger", "Artwork"));
            if (settings.Triggers.Count == 0) automation = AutomationStatus.NoGames;
            lastSaved = settings.Copy(); draft = settings.Copy(); displays = service; save = onSave;
            headingFont = face.Make(20,FontStyle.Bold); brandFont = face.Make(13,FontStyle.Bold);
            strongFont = face.Make(10,FontStyle.Bold); smallFont = face.Make(9);
            Text = "VR Mogger"; Icon = icon; Font = bodyFont = face.Make(10);
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            if (integrated) Size = new Size(1120,700); else ClientSize = new Size(1120,700);
            MinimumSize = new Size(454, 410);
            BuildUi();
            RefreshMonitors();
            SyncGamePicker();
            if (initialTrigger != null && triggers.Items.Contains(initialTrigger)) triggers.SelectedItem = initialTrigger;
            ArrangeWindow();
            foreach (Panel page in pages) TrackFocus(page,page);
            ShowSection(0);
            foreach (ComboBox field in new[] { monitorBox,profileBox })
                field.SelectionChangeCommitted += delegate { MarkEdited(); };
            foreach (ModePicker picker in new[] { gameBox, desktopBox, overrideBox }) picker.Edited += MarkEdited;
            foreach (CheckBox field in new[] { captured,steamOnly,autostart,startMinimized,logging,downloadArt,shareMedia })
                field.CheckedChanged += delegate { MarkEdited(); };
            delay.ValueChanged += delegate { MarkEdited(); };
            delay.TextChanged += delegate { if (shown) MarkEdited(); };
            Resize += delegate {
                ArrangeWindow();
                bool minimized = WindowState == FormWindowState.Minimized;
                if (minimized != wasMinimized) { if (minimized) { motion.Stop(); preview.StopFlight(); } wasMinimized = minimized; if (shown) RefreshArtwork(); }
            };
        }

        private static TableLayoutPanel Stack()
        {
            TableLayoutPanel panel = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top, ColumnCount = 1, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }
        private static void Push(TableLayoutPanel stack, Control control, int bottom)
        {
            int row = stack.RowCount++;
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); control.Dock = DockStyle.Top;
            control.Margin = new Padding(0, 0, 0, bottom); stack.Controls.Add(control, 0, row);
        }
        private static TableLayoutPanel Line(Control fill, Control trailing)
        {
            TableLayoutPanel line = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1, Dock = DockStyle.Top, Margin = Padding.Empty };
            line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fill.Anchor = AnchorStyles.Left | AnchorStyles.Right; fill.Margin = Padding.Empty;
            trailing.Anchor = AnchorStyles.Right; trailing.Margin = new Padding(10, 0, 0, 0);
            line.Controls.Add(fill, 0, 0); line.Controls.Add(trailing, 1, 0); return line;
        }
        private Label LabelFor(string text, bool strong)
        { return new Label { Text = text, AutoSize = true, Font = strong ? strongFont : smallFont, Tag = strong ? "text" : "muted", Margin = Padding.Empty }; }
        private Label SectionHeading(string text, int glyph)
        {
            Label heading = LabelFor(text,true);
            heading.Padding = new Padding(34,5,0,5);
            heading.Paint += delegate(object sender, PaintEventArgs e) {
                Graphics g = e.Graphics;
                float scale = g.DpiX / 96f;
                GraphicsState saved = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(5*scale,(heading.Height-18*scale)/2f);
                g.ScaleTransform(scale,scale);
                Color ink = SystemInformation.HighContrast ? heading.ForeColor : Accent.Legible(AccentColor,heading.BackColor);
                using (GraphicsPath bubble = StudioShape.Rounded(new RectangleF(-5,-5,27,27),8))
                using (Brush tint = new SolidBrush(Accent.Mix(heading.BackColor,AccentColor,draft.LightTheme ? .24 : .11)))
                    g.FillPath(tint,bubble);
                using (Pen pen = new Pen(ink,1.5f))
                {
                    pen.LineJoin = LineJoin.Round; pen.StartCap = pen.EndCap = LineCap.Round;
                    StudioButton.DrawGlyph(g,pen,glyph);
                }
                g.Restore(saved);
            };
            return heading;
        }

        private Button ActionButton(string text, EventHandler click)
        {
            Button button = new StudioButton { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Padding = new Padding(8, 3, 8, 3), Margin = Padding.Empty, UseVisualStyleBackColor = false };
            if (click != null) button.Click += click;
            return button;
        }
        private static ComboBox Choice(string name)
        { return new StudioChoice { Name = name, AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat, IntegralHeight = false, DropDownHeight = 250, Dock = DockStyle.Top, Margin = Padding.Empty }; }
        private CheckBox Check(string text, bool value)
        {
            return new StudioSwitch { Text = text, AccessibleName = text, Checked = value, AccentColor = AccentColor,
                Animate = Animate, MinimumSize = new Size(0,28), UseVisualStyleBackColor = false };
        }
        private void Animate(Action<float> draw)
        {
            if (!shown || WindowState == FormWindowState.Minimized) { draw(1); return; }
            motion.Play(draft.TransitionPace,draw);
        }

        private void BuildUi()
        {
            TableLayoutPanel shell = Stack(); shell.Dock = DockStyle.Fill; shell.AutoSize = false;
            shell.RowCount = 2; shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize)); Controls.Add(shell);
            Panel body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            shell.Controls.Add(body,0,0);
            workspace = Stack(); workspace.AutoSize = false; workspace.Dock = DockStyle.Fill;
            workspace.RowCount = 2; workspace.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            workspace.RowStyles.Add(new RowStyle(SizeType.Percent,100)); body.Controls.Add(workspace);
            rail = new Panel { Name = "Navigation", Tag = "rail", Dock = DockStyle.Left, Margin = Padding.Empty };
            body.Controls.Add(rail);
            brand = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1,
                Dock = DockStyle.Top, Padding = new Padding(4,0,0,24), Margin = Padding.Empty };
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); brand.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            using (Stream resource = typeof(SettingsForm).Assembly.GetManifestResourceStream("VRMogger.Mark.png"))
            using (Image source = Image.FromStream(resource))
                mark = new PictureBox { Image = new Bitmap(source), SizeMode = PictureBoxSizeMode.Zoom,
                    Size = new Size(38,38), Margin = new Padding(0,0,7,0), AccessibleName = "VR Mogger logo" };
            brand.Controls.Add(mark,0,0);
            brand.Controls.Add(new Label { Text = "VR Mogger", Font = brandFont, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty },1,0);
            links = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty };
            for (int i = 0; i < nav.Length; i++)
            {
                int index = i;
                StudioButton button = (StudioButton)ActionButton(navNames[i], delegate { EndTour(); ShowSection(index); });
                button.Glyph = i; button.Name = "Page" + navNames[i]; button.Font = strongFont;
                button.Dock = DockStyle.Fill; button.AutoSize = false; nav[i] = button;
            }
            rail.Controls.Add(links); rail.Controls.Add(brand);
            shortcut = LabelFor("Switch or restore\nCtrl + Alt + F9",false);
            shortcut.Name = "KeyboardHint"; shortcut.Dock = DockStyle.Bottom;
            shortcut.AutoSize = false; shortcut.Height = smallFont.Height*2+24;
            shortcut.Padding = new Padding(10,0,0,0);
            rail.Controls.Add(shortcut);
            TableLayoutPanel headings = Stack();
            title = new Label { Name = "PageTitle", AutoSize = true, Font = headingFont };
            subtitle = LabelFor("", false); Push(headings, title, 1); Push(headings, subtitle, 0);
            ThemePill pill = new ThemePill { Name = "Theme", Size = new Size(72,34), Light = draft.LightTheme };
            theme = pill;
            pill.Click += delegate {
                motion.Stop();
                MarkEdited(); draft.LightTheme = !draft.LightTheme; ApplyTheme();
                Animate(delegate(float t) { pill.Progress = t; pill.Invalidate(); });
            };
            previewGame = Choice("Preview game"); previewGame.FormattingEnabled = true;
            previewGame.Format += delegate(object sender, ListControlConvertEventArgs e) { e.Value = SteamGame.ForTrigger((string)e.ListItem, draft).Title; };
            previewGame.SelectedIndexChanged += delegate {
                if (!syncing && previewGame.SelectedItem != null) triggers.SelectedItem = previewGame.SelectedItem;
            };
            previewGame.AccessibleName = "Preview game";
            tips.SetToolTip(previewGame,"Preview this game’s display settings");
            // This is a live command. Only a session update can move the switch.
            mogMode = new StudioSwitch {
                Name = "MogMode", Text = "Mog Mode", AccessibleName = "Mog Mode",
                AutoCheck = false, Enabled = false, Prominent = true, Font = strongFont,
                Margin = Padding.Empty, Anchor = AnchorStyles.Left, Animate = Animate
            };
            mogMode.Click += delegate {
                if (mogMode.Enabled && MogModeRequested != null) MogModeRequested();
            };
            displayActions = Flow(); displayActions.WrapContents = false;
            previewGameField = StudioChoice.Field(previewGame);
            previewGameField.Dock = DockStyle.None; previewGameField.Anchor = AnchorStyles.Left;
            previewGameField.Margin = new Padding(0,0,16,0);
            displayActions.Controls.Add(previewGameField); displayActions.Controls.Add(mogMode);
            // Window commands stay fixed across pages. Page-specific controls have their own row.
            status = new StatusReadout { Font = smallFont, Height = smallFont.Height + 12, Tag = "muted" };
            SetStatus(automation);
            TableLayoutPanel header = Stack();
            headerArea = Line(status,FrameTools()); headerArea.Name = "TitleBar";
            Push(header,headerArea,10);
            TableLayoutPanel pageHeading = Line(headings,displayActions); pageHeading.Name = "PageHeading";
            Push(header,pageHeading,0);
            tourText = LabelFor("", false);
            Button skip = ActionButton("Skip", delegate { EndTour(); }); skip.Name = "SkipTour";
            tourNext = ActionButton("Next", delegate { if (tourStep == 1) ShowTour(2); else EndTour(); });
            tourNext.Name = "TourNext"; tourNext.Margin = new Padding(10, 0, 0, 0);
            FlowLayoutPanel tourButtons = Flow(); tourButtons.WrapContents = false; tourButtons.Controls.Add(skip); tourButtons.Controls.Add(tourNext);
            tourRow = Line(tourText, tourButtons); tourRow.Tag = "card"; tourRow.Padding = new Padding(7);
            Push(header, tourRow, 0); tourRow.Margin = new Padding(0,12,0,0); tourRow.Visible = false;
            header.Margin = new Padding(0, 0, 0, 16); workspace.Controls.Add(header, 0, 0);
            Panel viewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty }; workspace.Controls.Add(viewport, 0, 1);
            TableLayoutPanel[] contents = { DisplayPage(), GamesPage(), PreferencesPage(), AppearancePage() };
            for (int i = 0; i < pages.Length; i++)
            {
                Panel page = new Panel { AutoScroll = true, Dock = DockStyle.Fill, Visible = false };
                page.Controls.Add(contents[i]); pages[i] = page; viewport.Controls.Add(page);
            }
            FlowLayoutPanel actions = new FlowLayoutPanel { WrapContents = false, AutoSize = true, Margin = Padding.Empty };
            Button cancel = ActionButton("Close", null); cancel.Name = "CloseDashboard"; cancel.DialogResult = DialogResult.Cancel;
            saveButton = ActionButton("Save changes", delegate { SaveEdits(); }); saveButton.Tag = "primary"; saveButton.Name = "Save";
            saveButton.Margin = new Padding(12, 0, 0, 0); actions.Controls.Add(cancel); actions.Controls.Add(saveButton);
            Label credit = LabelFor("KELLY LABEL STUDIO x MK2XX2", false); credit.Name = "StudioCredit";
            credit.AutoSize = false; credit.Height = smallFont.Height + 6;
            credit.TextAlign = ContentAlignment.MiddleLeft; credit.AutoEllipsis = true; credit.UseMnemonic = false;
            footer = Line(credit, actions); footer.Name = "Footer"; footer.Tag = "rail";
            shell.Controls.Add(footer, 0, 1); AcceptButton = saveButton; CancelButton = cancel;
        }

        // Nested layout panels can leave a newly focused field below a short viewport.
        private static void TrackFocus(Panel page, Control group)
        {
            foreach (Control child in group.Controls)
            {
                Control field = child;
                if (field.TabStop || field is AccentSwatch) field.GotFocus += delegate {
                    if (!page.Visible || !page.VerticalScroll.Visible) return;
                    Rectangle bounds = page.RectangleToClient(field.RectangleToScreen(field.ClientRectangle));
                    int delta = bounds.Top < 0 ? bounds.Top : Math.Max(0,bounds.Bottom - page.ClientSize.Height);
                    if (delta != 0) page.AutoScrollPosition = new Point(0,Math.Max(0,-page.AutoScrollPosition.Y + delta));
                };
                TrackFocus(page,field);
            }
        }

        private int Pixels(int value) { return (int)Math.Round(value * CurrentAutoScaleDimensions.Width / 96f); }

        private void ArrangeWindow()
        {
            if (arranging || fieldGrid == null || ClientSize.Width <= 0 || WindowState == FormWindowState.Minimized) return;
            arranging = true;
            try
            {
                bool compact = ClientSize.Width < Pixels(790);
                if (compactLayout != compact)
                {
                    compactLayout = compact;
                    rail.SuspendLayout(); links.SuspendLayout(); workspace.SuspendLayout();
                    rail.Dock = compact ? DockStyle.Top : DockStyle.Left;
                    if (compact) rail.Height = Pixels(53); else rail.Width = Pixels(195);
                    rail.Padding = compact ? new Padding(Pixels(12),Pixels(7),Pixels(12),Pixels(7)) : new Padding(Pixels(14),Pixels(19),Pixels(14),0);
                    brand.Visible = !compact;
                    shortcut.Visible = !compact;
                    subtitle.Visible = !compact;
                    links.Controls.Clear(); links.ColumnStyles.Clear(); links.RowStyles.Clear();
                    links.ColumnCount = compact ? nav.Length : 1; links.RowCount = compact ? 1 : nav.Length;
                    for (int col = 0; col < links.ColumnCount; col++) links.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/links.ColumnCount));
                    for (int row = 0; row < links.RowCount; row++) links.RowStyles.Add(new RowStyle(SizeType.Absolute,Pixels(compact ? 38 : 48)));
                    for (int i = 0; i < nav.Length; i++)
                    {
                        ((StudioButton)nav[i]).ShowGlyph = !compact;
                        nav[i].Margin = compact ? new Padding(Pixels(2),0,Pixels(2),0) : new Padding(0,0,0,Pixels(5));
                        links.Controls.Add(nav[i], compact ? i : 0, compact ? 0 : i);
                    }
                    int pad = Pixels(compact ? 15 : 24);
                    workspace.Padding = new Padding(pad,Pixels(compact ? 6 : 10),pad,Pixels(12));
                    int inset = Pixels(compact ? 12 : 24), vertical = Pixels(compact ? 7 : 8);
                    footer.Padding = new Padding(inset,vertical,inset,vertical);
                    links.ResumeLayout(true); rail.ResumeLayout(true); workspace.ResumeLayout(true);
                }
                int contentWidth = ClientSize.Width - (compact ? 0 : rail.Width) - workspace.Padding.Horizontal;
                int pickerWidth = Pixels(contentWidth < Pixels(490) ? 122 : contentWidth < Pixels(620) ? 145 : 199);
                if (previewGameField.Width != pickerWidth) previewGameField.Width = pickerWidth;
                bool paired = ClientSize.Width - (compact ? 0 : rail.Width) >= Pixels(735);
                if (accentPalette != null) accentPalette.SetColumns(paired ? 8 : 4);
                if (pairedFields != paired)
                {
                    pairedFields = paired;
                    fieldGrid.SuspendLayout(); fieldGrid.Controls.Clear(); fieldGrid.ColumnStyles.Clear(); fieldGrid.RowStyles.Clear();
                    fieldGrid.ColumnCount = paired ? 2 : 1; fieldGrid.RowCount = paired ? 1 : 2;
                    fieldGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,paired ? 56 : 100));
                    if (paired) fieldGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,44));
                    for (int i = 0; i < fieldGrid.RowCount; i++) fieldGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    monitorCard.Margin = paired ? new Padding(0,0,Pixels(6),0) : new Padding(0,0,0,Pixels(8));
                    modeCard.Margin = paired ? new Padding(Pixels(6),0,0,0) : Padding.Empty;
                    fieldGrid.Controls.Add(monitorCard,0,0); fieldGrid.Controls.Add(modeCard,paired ? 1 : 0,paired ? 0 : 1);
                    fieldGrid.ResumeLayout(true);
                    // Keep the same controls, tab order, selections and focus across breakpoints.
                    gameFields.SuspendLayout();
                    gameFields.ColumnStyles.Clear(); gameFields.RowStyles.Clear();
                    gameFields.ColumnCount = 2; gameFields.RowCount = 2;
                    gameFields.SetCellPosition(overrideBox,paired ? new TableLayoutPanelCellPosition(1,0) : new TableLayoutPanelCellPosition(0,1));
                    gameFields.ColumnCount = paired ? 2 : 1; gameFields.RowCount = paired ? 1 : 2;
                    gameFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,paired ? 46 : 100));
                    if (paired) gameFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,54));
                    for (int i=0; i<gameFields.RowCount; i++) gameFields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    gameTarget.Margin = paired ? new Padding(0,0,Pixels(12),0) : new Padding(0,0,0,Pixels(14));
                    gameFields.ResumeLayout(true);
                }
                int heroHeight = Pixels(ClientSize.Height < Pixels(560) ? 193 : compact ? 212 : 260);
                // Leave room for both mode cards before falling back to vertical scrolling.
                if (paired && !compact)
                    heroHeight = Math.Max(Pixels(216),Math.Min(heroHeight,ClientSize.Height-Pixels(454)));
                if (preview.Height != heroHeight) preview.Height = heroHeight;
            }
            finally { arranging = false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (draft != null) WindowCaption.Initialize(this,draft.LightTheme,Tone(0x0d1014,0xeaf0f5),Tone(0xf4f5f6,0x24272b));
        }

        private TableLayoutPanel Card()
        {
            TableLayoutPanel panel = Stack();
            panel.Tag = "card"; panel.Padding = new Padding(18, 16, 18, 16);
            panel.Paint += delegate(object sender, PaintEventArgs e) { RoundCorners(panel, e.Graphics); };
            return panel;
        }
        internal static void RoundCorners(Control control, Graphics g)
        {
            if (control.Parent == null || control.Width < 20 || control.Height < 20) return;
            float d = 32 * g.DpiX / 96f;
            using (GraphicsPath mask = new GraphicsPath(FillMode.Alternate))
            using (Brush outside = new SolidBrush(control.Parent.BackColor))
            {
                // Keep the outer anti-aliased edge outside the control, including on pale themes.
                mask.AddRectangle(new Rectangle(-2,-2,control.Width+4,control.Height+4));
                mask.StartFigure();
                mask.AddArc(0, 0, d, d, 180, 90);
                mask.AddArc(control.Width - d, 0, d, d, 270, 90);
                mask.AddArc(control.Width - d, control.Height - d, d, d, 0, 90);
                mask.AddArc(0, control.Height - d, d, d, 90, 90);
                mask.CloseFigure(); g.SmoothingMode = SmoothingMode.AntiAlias; g.FillPath(outside, mask);
                using (GraphicsPath edge = StudioShape.Rounded(new RectangleF(.5f,.5f,control.Width-1.1f,control.Height-1.1f),d/2))
                using (Pen stroke = new Pen(Accent.Mix(control.BackColor,control.ForeColor,.09))) g.DrawPath(stroke,edge);
            }
        }

        private TableLayoutPanel DisplayPage()
        {
            TableLayoutPanel page = Stack();
            preview = new ModePreview(face); preview.AccentMatched += SetAccent; Push(page, preview, 16);
            TableLayoutPanel display = monitorCard = Card(); display.Name = "MonitorCard";
            monitorBox = Choice("Target monitor");
            Button refresh = ActionButton("Refresh", delegate { RefreshMonitors(); if (RefreshConnections != null) RefreshConnections(); });
            Push(display,Line(SectionHeading("Target monitor",0),refresh),18);
            Push(display,StudioChoice.Field(monitorBox),24);
            monitorStatus = LabelFor("", false); Push(display, monitorStatus, 11);
            desktopReadout = LabelFor("",true); desktopReadout.Name = "CurrentDesktop";
            otherDisplaysButton = ActionButton("Other displays",delegate { EditDisplays(true); });
            otherDisplaysButton.Name="OtherDisplays"; otherDisplaysButton.Visible=false;
            Push(display,Line(desktopReadout,otherDisplaysButton),0);
            TableLayoutPanel mode = modeCard = Card(); mode.Name = "ModeCard"; Label defaultTitle = SectionHeading("Default game mode",2);
            defaultTitle.Padding = new Padding(34,7,0,5); Push(mode,defaultTitle,12);
            gameBox = new ModePicker("Default Mog Mode",false); Push(mode, gameBox, 12);
            testMode = ActionButton("Test this mode",delegate { TestSelectedMode(gameBox.SelectedMode); });
            testMode.Name = "TestMode"; testMode.Enabled = false;
            previewScope = LabelFor("", false); Push(mode,previewScope,14);
            pinMode = ActionButton("Pin to tray",delegate {
                DisplayTarget target = monitorBox.SelectedItem as DisplayTarget; DisplayMode value = gameBox.SelectedMode;
                if (target == null || value == null) return;
                if (draft.Favorites.RemoveAll(p => p.Matches(target.Id,value)) == 0) draft.Favorites.Add(new FavoriteMode(target.Id,value));
                MarkEdited(); UpdatePin();
            }); pinMode.Name = "PinMode";
            FlowLayoutPanel modeActions = Flow(); pinMode.Margin = new Padding(0,0,10,0);
            modeActions.Controls.Add(pinMode); modeActions.Controls.Add(testMode); Push(mode,modeActions,0);
            fieldGrid = Stack(); display.Dock = mode.Dock = DockStyle.Fill; Push(page,fieldGrid,0);
            extraCard = Card(); extraCard.Name = "OtherDisplaysCard";
            finishDisplays = ActionButton("Done",delegate { EditDisplays(false); });
            finishDisplays.Name = "DoneDisplays";
            Push(extraCard,Line(SectionHeading("Other displays",0),finishDisplays),12);
            Push(extraCard,LabelFor("Turn off selected displays during Mog Mode",true),4);
            Push(extraCard,LabelFor("Windows temporarily disconnects these screens and may move open windows. They reconnect when the last session ends or you restore the desktop.",false),16);
            extraList = Stack(); Push(extraCard,extraList,12);
            Push(extraCard,LabelFor("Primary and game displays stay on. Choose Save changes to use this setup next time.",false),2);
            Push(page,extraCard,0); extraCard.Visible=false;
            monitorBox.SelectedIndexChanged += delegate { if (!loadingMonitors) LoadModes(); };
            gameBox.Changed += delegate { if (!loadingMonitors) { UpdatePin(); UpdatePreview(); UpdateOverrideHint(); } };
            return page;
        }

        private void UpdateOtherDisplays()
        {
            if (otherDisplaysButton == null) return;
            var selected = monitorBox.SelectedItem as DisplayTarget;
            int total = 0, off = 0;
            foreach (DisplayTarget target in monitorBox.Items)
            {
                if (target.DeviceName == "Missing") continue;
                total++;
                if (selected != null && OtherDisplays.Eligible(target,selected.Id,draft.GameDisplays.Values) &&
                    draft.OffDisplays.Contains(target.Id)) off++;
            }
            otherDisplaysButton.Visible = total > 1 && current != null;
            otherDisplaysButton.Text = off == 0 ? "Other displays" : "Other displays (" + off + ")";
            tips.SetToolTip(otherDisplaysButton,"Choose secondary screens to turn off during Mog Mode");
        }
        private void EditDisplays(bool open,bool navigating=false)
        {
            if (editingDisplays == open) return;
            editingDisplays=open;
            if (open)
            {
                DisplayTarget selected = monitorBox.SelectedItem as DisplayTarget;
                extraList.SuspendLayout();
                while (extraList.Controls.Count>0) extraList.Controls[0].Dispose();
                extraList.RowStyles.Clear(); extraList.RowCount=0;
                int index=0;
                foreach (DisplayTarget target in monitorBox.Items)
                {
                    if (target.DeviceName=="Missing") continue;
                    bool eligible = selected != null && OtherDisplays.Eligible(target,selected.Id,draft.GameDisplays.Values);
                    string label = target.ToString();
                    if (eligible)
                    {
                        string id=target.Id;
                        CheckBox option=Check("Turn off",draft.OffDisplays.Contains(id));
                        // Reserve the entire label plus the switch track in the trailing table column.
                        option.AutoSize=false;
                        option.Size=new Size(TextRenderer.MeasureText(option.Text,Font).Width+2*Font.Height+Pixels(24),
                            Math.Max(Font.Height+Pixels(10),Pixels(30)));
                        option.Name="OffDisplay"+index; option.AccessibleName="Turn off "+label+" in Mog Mode";
                        option.CheckedChanged+=delegate {
                            if (option.Checked) draft.OffDisplays.Add(id); else draft.OffDisplays.Remove(id);
                            MarkEdited(); UpdateOtherDisplays();
                        };
                        Push(extraList,Line(SectionHeading(label,0),option),12);
                    }
                    else
                    {
                        Label keep=LabelFor("Stays on",false);
                        Push(extraList,Line(SectionHeading(label,0),keep),12);
                    }
                    index++;
                }
                extraList.ResumeLayout(true);
                PaintControls(extraCard,BackColor);
                TrackFocus(pages[0],extraList);
            }
            preview.Visible = fieldGrid.Visible = !open;
            extraCard.Visible = open;
            displayActions.Visible = !open;
            previewGameField.Visible = !open && previewGame.Items.Count>0;
            title.Text = open ? "Displays" : titles[0];
            subtitle.Text = open ? "Manage your monitor setup." : subtitles[0];
            if (navigating) return;
            if (open) finishDisplays.Focus(); else otherDisplaysButton.Focus();
            RefreshArtwork();
        }

        private TableLayoutPanel GamesPage()
        {
            TableLayoutPanel page = Stack(), library = Card();
            TableLayoutPanel addEditor = Stack();
            Button reveal = ActionButton("Add game…",null); reveal.Name = "AddGame";
            reveal.Click += delegate {
                addEditor.Visible = !addEditor.Visible;
                reveal.Text = addEditor.Visible ? "Done adding" : "Add game…";
                if (addEditor.Visible) processInput.Focus();
            };
            Push(library,Line(SectionHeading("Watched games",1),reveal),12);
            triggers = new ListBox { Name = "TriggerList", AccessibleName = "Games to watch", DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Font.Height + 16, Height = 104,
                BorderStyle = BorderStyle.None, IntegralHeight = false, HorizontalScrollbar = true };
            triggers.DrawItem += DrawGame;
            foreach (string name in draft.Triggers) triggers.Items.Add(name);
            Push(library, triggers, 12);
            Push(addEditor, LabelFor("Executable name", false), 4);
            processInput = new TextBox { Name = "ProcessName", AccessibleName = "Executable name", BorderStyle = BorderStyle.FixedSingle };
            processInput.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddTrigger(processInput.Text); } };
            Button add = ActionButton("Add by name", delegate { AddTrigger(processInput.Text); });
            Button browse = ActionButton("Browse…", delegate {
                using (OpenFileDialog dialog = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", CheckFileExists = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK) AddTrigger(dialog.FileName);
            });
            remove = ActionButton("Remove", delegate { RemoveTrigger(); }); remove.Name = "Remove";
            browse.Margin = new Padding(10, 0, 0, 0);
            FlowLayoutPanel edits = Flow(); edits.WrapContents = false; edits.Controls.Add(add); edits.Controls.Add(browse);
            Push(addEditor, Line(processInput, edits), 12);
            FlowLayoutPanel games = Flow();
            Button vrchat = ActionButton("+ VRChat", delegate { AddTrigger("VRChat.exe"); }); vrchat.Name = "AddVRChat";
            Button saber = ActionButton("+ Beat Saber", delegate { AddTrigger("Beat Saber.exe"); }); saber.Name = "AddBeatSaber";
            saber.Margin = new Padding(10, 0, 0, 0);
            games.Controls.Add(vrchat); games.Controls.Add(saber); Push(addEditor,games,0);
            Button scan = ActionButton("Import from Steam…",null); scan.Name = "ImportSteam";
            scan.Click += delegate { ImportSteam(scan); };
            FlowLayoutPanel imports = Flow(); imports.Controls.Add(scan); scan.Margin = Padding.Empty;
            Push(library,Line(imports,remove),0);
            Push(library,addEditor,0); addEditor.Padding = new Padding(0,14,0,0); addEditor.Visible = false;
            Push(page, library, 14);
            TableLayoutPanel profile = Card();
            Button link = ActionButton("Artwork  ▾",null); link.Name = "LinkArt";
            ContextMenuStrip art = new ContextMenuStrip(); link.ContextMenuStrip = art;
            art.Items.Add("Choose banner…",null,delegate { ChooseImage(false); });
            art.Items.Add("Choose logo…",null,delegate { ChooseImage(true); });
            art.Items.Add("Use automatic artwork",null,delegate {
                string game = triggers.SelectedItem as string;
                if (game == null) return; draft.Banners.Remove(game); draft.Logos.Remove(game); MarkEdited(); artKey = null; RefreshArtwork();
            });
            art.Items.Add("Link Steam game…",null,delegate { LinkSteamGame(); });
            link.Click += delegate { if (triggers.SelectedItem != null) { StudioMenu.Apply(art,draft.LightTheme,AccentColor); art.Show(link,new Point(0,link.Height)); } };
            link.Disposed += delegate { art.Dispose(); };
            Push(profile, Line(SectionHeading("Selected game settings",2), link), 14);
            gameMonitor = Choice("Monitor for this game");
            gameFields = Stack(); gameTarget = Stack();
            Push(gameTarget,ModePicker.Caption("Monitor",0),6);
            Push(gameTarget,StudioChoice.Field(gameMonitor),0);
            gameMonitor.SelectedIndexChanged += delegate {
                string name = triggers.SelectedItem as string;
                if (loadingOverride || name == null) return;
                DisplayTarget chosen = gameMonitor.SelectedItem as DisplayTarget;
                if (chosen == null) draft.GameDisplays.Remove(name); else draft.GameDisplays[name] = chosen.Id;
                MarkEdited(); LoadOverride(); UpdatePreview();
            };
            overrideBox = new ModePicker("Game override",true);
            overrideBox.Dock = DockStyle.Top;
            gameFields.RowCount = 2;
            gameFields.Controls.Add(gameTarget,0,0); gameFields.Controls.Add(overrideBox,0,1);
            Push(profile,gameFields,16);
            overrideHint = LabelFor("", false);
            testOverride = ActionButton("Test game mode",delegate { TestSelectedMode(overrideBox.SelectedMode ?? gameBox.SelectedMode,OverrideTarget()); });
            testOverride.Name = "TestOverride"; testOverride.Enabled = false;
            Push(profile,Line(overrideHint,testOverride),0); Push(page, profile, 14);
            steamOnly = Check("Require SteamVR for automatic switching", draft.SteamVROnly); Push(page, steamOnly, 6);
            triggers.SelectedIndexChanged += delegate { LoadOverride(); SyncGamePicker(); };
            overrideBox.Changed += delegate {
                string selected = triggers.SelectedItem as string;
                if (loadingOverride || selected == null) return;
                DisplayMode mode = overrideBox.SelectedMode;
                if (mode == null) draft.GameOverrides.Remove(selected);
                else draft.GameOverrides[selected] = mode;
                UpdateOverrideHint(); UpdatePreview();
            };
            if (triggers.Items.Count > 0) triggers.SelectedIndex = 0;
            return page;
        }
        private void DrawGame(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= triggers.Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            Color bg = selected ? Accent.Mix(triggers.BackColor,AccentColor,.19) : triggers.BackColor;
            Color fg = selected ? Accent.Legible(AccentColor,bg) : triggers.ForeColor;
            using (Brush brush = new SolidBrush(bg)) e.Graphics.FillRectangle(brush,e.Bounds);
            if (selected)
                using (Brush stripe = new SolidBrush(fg)) e.Graphics.FillRectangle(stripe,e.Bounds.Left,e.Bounds.Top,Pixels(3),e.Bounds.Height);
            string file = (string)triggers.Items[e.Index];
            string name = SteamGame.ForTrigger(file,draft).Title;
            Rectangle r = e.Bounds; r.Inflate(-Pixels(8),0);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            int detailWidth = Math.Min(r.Width/2,TextRenderer.MeasureText(file,smallFont).Width);
            Rectangle detail = new Rectangle(r.Right-detailWidth,r.Top,detailWidth,r.Height);
            r.Width -= detailWidth + Pixels(6);
            TextRenderer.DrawText(e.Graphics,name,selected ? strongFont : Font,r,fg,flags);
            TextRenderer.DrawText(e.Graphics,file,smallFont,detail,Tone(0xb6c1cc,0x485563),flags | TextFormatFlags.Right);
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        }
        private static FlowLayoutPanel Flow()
        { return new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty }; }

        private TableLayoutPanel PreferencesPage()
        {
            TableLayoutPanel page = Stack(), restore = Card(), startup = Card();
            Push(restore, SectionHeading("Desktop restoration",0), 6);
            captured = Check("Restore the mode captured before gaming", draft.RestoreCapturedMode);
            Push(restore, captured, 4);
            desktopBox = new ModePicker("Custom desktop mode",false);
            Label customDesktop = LabelFor("Custom desktop mode",false);
            Push(restore,customDesktop,8); Push(restore,desktopBox,14);
            captured.Name = "RestoreCaptured";
            customDesktop.Visible = desktopBox.Visible = !captured.Checked;
            captured.CheckedChanged += delegate { customDesktop.Visible = desktopBox.Visible = !captured.Checked; };
            delay = new NumericUpDown { Minimum = 0, Maximum = 300, Value = draft.DelaySeconds,
                AccessibleName = "Restore delay in seconds", TextAlign=HorizontalAlignment.Center,
                Width=76, Font=strongFont, BorderStyle=BorderStyle.FixedSingle };
            Push(restore, Line(LabelFor("Restore delay in seconds", false), delay), 0); Push(page, restore, 10);
            Push(startup, SectionHeading("Startup and diagnostics",2), 5);
            autostart = Check("Start with Windows", draft.Autostart); Push(startup, autostart, 2);
            startMinimized = Check("Open in the tray at Windows sign-in", draft.StartMinimized); Push(startup, startMinimized, 2);
            logging = Check("Write a debug log", draft.DebugLogging); logging.Name = "DebugLogging"; Push(startup, logging, 0); Push(page, startup, 10);
            TableLayoutPanel media = Card();
            Push(media,SectionHeading("VRChat chatbox",4),6);
            shareMedia = Check("Share the playing title and artist",draft.ShareMedia); shareMedia.Name = "ShareMedia";
            Push(media,shareMedia,3);
            Push(media,LabelFor("Enable OSC in VRChat first. Browser titles can also appear in your chatbox.",false),0);
            Push(page,media,8);

            TableLayoutPanel files = Card(); Push(files,SectionHeading("Settings and updates",5),8);
            FlowLayoutPanel actions = Flow();
            actions.AutoSize = false; actions.Height = 40;
            // A hidden auto-sized flow can retain its three-row measurement after the page widens.
            EventHandler fitActions = delegate {
                if (actions.Width <= 0 || !actions.Visible || actions.Controls.Count != 3 || actions.Disposing) return;
                int bottom=0;
                foreach (Control button in actions.Controls) bottom=Math.Max(bottom,button.Bottom);
                if (bottom > 0 && actions.Height!=bottom) actions.Height=bottom;
            };
            Button export = ActionButton("Export saved settings…",delegate { Transfer(false); });
            Button import = ActionButton("Import settings…",delegate { Transfer(true); });
            Button updates = ActionButton("Check for updates",null);
            actions.VisibleChanged += fitActions;
            updates.LocationChanged += fitActions;
            updates.SizeChanged += fitActions;
            updates.Click += async delegate {
                updates.Enabled = false;
                try {
                    string tag = await Task.Run((Func<string>)ReleaseCheck.Check);
                    if (IsDisposed || Disposing) return;
                    if (tag == null) MessageBox.Show(this,"You have the newest published version or a newer private build.","VR Mogger updates");
                    else if (MessageBox.Show(this,"Version " + tag + " is available. Open the release page?","VR Mogger updates",MessageBoxButtons.YesNo) == DialogResult.Yes)
                        System.Diagnostics.Process.Start(ReleaseCheck.Page + "/tag/" + Uri.EscapeDataString(tag));
                } catch (Exception ex) { if (!IsDisposed) MessageBox.Show(this,ex.Message,"Check for updates"); }
                finally { if (!updates.IsDisposed) updates.Enabled = true; }
            };
            foreach (Button button in new[] { export, import, updates }) { button.Margin = new Padding(0,0,10,10); actions.Controls.Add(button); }
            Push(files,actions,0); Push(page,files,4);
            foreach (TableLayoutPanel group in new[] { restore,startup,media,files })
                group.Padding = new Padding(18,12,18,12);
            return page;
        }

        private void Transfer(bool import)
        {
            using (FileDialog dialog = import ? (FileDialog)new OpenFileDialog() : new SaveFileDialog { FileName = "VRMogger-settings.ini" })
            {
                dialog.Filter = "VR Mogger settings (*.ini)|*.ini";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (!import)
                    {
                        Settings copy = lastSaved.Copy(); copy.OffDisplays.Clear(); copy.Banners.Clear(); copy.Logos.Clear();
                        SettingsStore.WriteSettings(dialog.FileName,copy); return;
                    }
                    Settings incoming = SettingsStore.ReadSettings(dialog.FileName,true);
                    if (edited && MessageBox.Show(this,"Replace the unsaved edits on this dashboard with the imported settings?","Import settings",MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    ApplyImport(incoming);
                } catch (Exception ex) { MessageBox.Show(this,ex.Message,"Settings transfer"); }
            }
        }
        internal void ApplyImport(Settings incoming)
        {
            incoming = incoming.Copy();
            // Keep this PC's startup consent, chatbox consent and local artwork.
            incoming.OffDisplays = new HashSet<string>(draft.OffDisplays,StringComparer.OrdinalIgnoreCase);
            incoming.Autostart = draft.Autostart; incoming.ShareMedia = draft.ShareMedia;
            incoming.Banners = new Dictionary<string,string>(draft.Banners,StringComparer.OrdinalIgnoreCase);
            incoming.Logos = new Dictionary<string,string>(draft.Logos,StringComparer.OrdinalIgnoreCase);
            draft = incoming; useGameArt.Checked = draft.PreferGameArt;
            profileBox.SelectedIndex = (int)draft.Visuals; downloadArt.Checked = draft.DownloadArt;
            captured.Checked = draft.RestoreCapturedMode; delay.Value = draft.DelaySeconds; steamOnly.Checked = draft.SteamVROnly;
            startMinimized.Checked = draft.StartMinimized; logging.Checked = draft.DebugLogging;
            triggers.Items.Clear(); foreach (string game in draft.Triggers) triggers.Items.Add(game);
            if (triggers.Items.Count != 0) triggers.SelectedIndex = 0;
            loadingMonitors = true; monitorBox.SelectedIndex = -1; loadingMonitors = false;
            gameBox.SetModes(new DisplayMode[0],null); desktopBox.SetModes(new DisplayMode[0],null);
            RefreshMonitors(); SyncGamePicker(); ApplyProfile(); ApplyTheme(); EndTour(); ShowSection(0); MarkEdited();
            subtitle.Text = "Review your imported monitor settings, then save.";
        }

        private TableLayoutPanel AppearancePage()
        {
            TableLayoutPanel page = Stack(), palette = Card(), images = Card();
            colorPicker = ActionButton("Custom color…", delegate {
                using (ColorDialog dialog = new ColorDialog { FullOpen = true, Color = AccentColor })
                    if (dialog.ShowDialog(this) == DialogResult.OK) SetAccent(dialog.Color);
            });
            colorPicker.Name = "ChooseAccent"; colorPicker.AccessibleName = "Choose any accent color";
            Push(palette, Line(SectionHeading("Accent color",3), colorPicker), 10);
            accentPalette = new AccentPalette(tips,SetAccent);
            Push(palette,accentPalette,0); Push(page,palette,10);
            TableLayoutPanel visuals = Card();
            profileBox = Choice("Visual profile"); profileBox.Width = 138;
            profileBox.Items.AddRange(new object[] { "Low", "Balanced", "High", "Custom" }); profileBox.SelectedIndex = (int)draft.Visuals;
            profileHint = LabelFor("",false);
            Push(visuals,Line(SectionHeading("Visual profile",2), profileBox),10); Push(visuals,profileHint,0);
            customVisuals = Stack();
            showArt = Check("Show game artwork",draft.CustomArtwork);
            transitions = Check("Animate buttons and switches",draft.CustomTransitions);
            flyby = Check("Enable the manual headset flyby",draft.CustomFlyby);
            smooth = Check("Use smoother motion",draft.CustomSmooth);
            foreach (CheckBox option in new[] { showArt, transitions, flyby, smooth })
            {
                Push(customVisuals,option,2);
                option.CheckedChanged += delegate {
                    if (syncingCustom) return;
                    MarkEdited(); draft.CustomArtwork = showArt.Checked; draft.CustomTransitions = transitions.Checked;
                    draft.CustomFlyby = flyby.Checked; draft.CustomSmooth = smooth.Checked;
                    motion.Stop(); ApplyProfile(); RefreshArtwork();
                };
            }
            Push(visuals,customVisuals,0); Push(page,visuals,10);
            Push(images, SectionHeading("Game artwork",1), 4);
            downloadArt = Check("Look up game titles and download missing Steam artwork", draft.DownloadArt); downloadArt.Name = "DownloadArt";
            downloadArt.CheckedChanged += delegate { draft.DownloadArt = downloadArt.Checked; RefreshArtwork(); };
            profileBox.SelectedIndexChanged += delegate {
                if (profileBox.SelectedIndex < 0) return;
                MarkEdited(); draft.ChooseVisualProfile((VisualProfile)profileBox.SelectedIndex); motion.Stop(); ApplyProfile(); if (themed) ApplyTheme(); RefreshArtwork();
            };
            ApplyProfile();
            useGameArt = Check("Use Steam artwork instead of the VR Mogger headset",draft.PreferGameArt);
            useGameArt.Name = "PreferGameArt"; useGameArt.Visible = draft.Visuals == VisualProfile.High;
            useGameArt.CheckedChanged += delegate {
                draft.PreferGameArt = useGameArt.Checked;
                MarkEdited(); RefreshArtwork();
            };
            Push(images,useGameArt,4);
            Push(images, downloadArt, 4);
            Push(images, LabelFor("Local Steam artwork is used first. Downloaded thumbnails share an 8 MiB cache.", false), 0);
            Push(page, images, 14);
            Button tour = ActionButton("Quick tour", delegate { ShowTour(1); }); tour.Name = "StartTour";
            Push(page, Line(LabelFor("Review display and game setup.", false), tour), 0);
            return page;
        }
        private void ApplyProfile()
        {
            bool custom = draft.Visuals == VisualProfile.Custom;
            syncingCustom = true;
            try {
                showArt.Checked = draft.CustomArtwork; transitions.Checked = draft.CustomTransitions;
                flyby.Checked = draft.CustomFlyby; smooth.Checked = draft.CustomSmooth;
                smooth.Enabled = transitions.Checked || flyby.Checked; customVisuals.Visible = custom;
            } finally { syncingCustom = false; }
            bool low = draft.Visuals == VisualProfile.Low;
            if (useGameArt != null) useGameArt.Visible = draft.Visuals == VisualProfile.High;
            profileHint.Text = custom ? "Choose artwork and motion independently." : low ? "Static preview without artwork or animation."
                : draft.Visuals == VisualProfile.High ? "Studio artwork and smooth transitions while the window is open." : "Game artwork with brief transitions.";
            downloadArt.Enabled = draft.ShowGameArtwork;
            preview.SetMotion(draft.FlybyPace, draft.ShowGameArtwork);
        }
        private void AnimateButton(StudioButton button)
        { Animate(delegate(float t) { button.Transition = t; button.Invalidate(); }); }

        private void MarkEdited()
        {
            edited = true;
            if (saveButton != null) saveButton.Text = "Save changes";
            if (CancelButton != null) ((Button)CancelButton).Text = "Cancel";
        }

        private void SetAccent(Color color)
        {
            int rgb = color.ToArgb() & 0xffffff;
            if (draft.AccentRgb == rgb) return;
            MarkEdited(); draft.AccentRgb = rgb; ApplyTheme();
        }
        private void OfferWelcome()
        {
            if (IsDisposed || !Visible) return;
            using (Form dialog = new Form {
                Name = "WelcomeDialog", Text = "VR Mogger", Font = Font, Icon = Icon,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96,96),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false
            })
            {
                TableLayoutPanel sheet = Stack(); sheet.Dock = DockStyle.Fill; sheet.Padding = new Padding(26,22,26,20);
                PictureBox logo = new PictureBox { Image = mark.Image, SizeMode = PictureBoxSizeMode.Zoom,
                    AccessibleName = "VR Mogger logo", Size = new Size(54,54), Anchor = AnchorStyles.Left };
                Push(sheet,logo,12); logo.Dock = DockStyle.None; logo.Anchor = AnchorStyles.Left;
                Label heading = LabelFor("Welcome to VR Mogger",true); heading.Font = headingFont;
                Push(sheet,heading,8);
                Label intro = LabelFor("When a game starts, VR Mogger applies its display settings. When you finish, it restores your desktop.",false);
                intro.Font = Font; Push(sheet,intro,10);
                Label guide = LabelFor("Take a two-step tour to choose a monitor and set up your games.",false);
                Push(sheet,guide,18);
                Button start = ActionButton("Take the quick tour",null); start.Name = "TakeTour";
                start.Tag = "primary"; start.DialogResult = DialogResult.OK; Push(sheet,start,10);
                Button skip = ActionButton("I’ll look around myself",null); skip.Name = "LookAround";
                skip.DialogResult = DialogResult.Cancel; Push(sheet,skip,0);
                dialog.AcceptButton = start; dialog.CancelButton = skip;
                dialog.Controls.Add(sheet);
                // Size to wrapped content at the owner's DPI, including short work areas.
                int width = Math.Min(Pixels(424),Screen.FromControl(this).WorkingArea.Width - Pixels(24));
                int inner = Math.Max(100,width - Pixels(52));
                foreach (Label label in new[] { heading,intro,guide }) label.MaximumSize = new Size(inner,0);
                dialog.ClientSize = new Size(width,Math.Min(Screen.FromControl(this).WorkingArea.Height - Pixels(64),sheet.GetPreferredSize(new Size(width,0)).Height));
                dialog.AutoScroll = true; sheet.Dock = DockStyle.Top;
                PaintControls(dialog,Tone(0x141517,0xffffff));
                dialog.HandleCreated += delegate { WindowCaption.Initialize(dialog,draft.LightTheme,dialog.BackColor,dialog.ForeColor); };
                dialog.Shown += delegate { start.Focus(); };
                bool takeTour = dialog.ShowDialog(this) == DialogResult.OK;
                if (WelcomeDismissed != null) WelcomeDismissed();
                if (takeTour) ShowTour(1); else { RefreshArtwork(); nav[section].Focus(); }
            }
        }
        private void ShowTour(int step)
        {
            tourStep = step;
            tourText.Text = step == 1 ? "1 of 2   ·   Check the target monitor and preview its game mode."
                : "2 of 2   ·   Select a game to give it its own mode, or browse to add one.";
            tourNext.Text = step == 1 ? "Next" : "Done"; tourRow.Visible = true;
            ShowSection(step - 1); tourNext.Focus();
        }
        private void EndTour() { tourStep = 0; if (tourRow != null) tourRow.Visible = false; }
        private async void ImportSteam(Button scan)
        {
            scan.Enabled = false; CancellationToken token = lifetime.Token;
            try
            {
                List<SteamGame.Installed> found = await Task.Run(delegate { return SteamGame.Scan(steamRoot,token); },token);
                if (token.IsCancellationRequested) return;
                if (found.Count == 0) { MessageBox.Show(this,"No installed games were found in this Steam library. You can still use Browse to add a game.","Steam games"); return; }
                using (Form dialog = new Form { Text = "Import Steam games", Font = Font, Icon = Icon, StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(440,360), MinimumSize = new Size(330,250), ShowInTaskbar = false })
                {
                    TableLayoutPanel layout = Stack(); layout.Dock = DockStyle.Fill; layout.AutoSize = false; layout.Padding = new Padding(14);
                    Push(layout,LabelFor("Choose games to watch",true),6);
                    CheckBox all = Check("Show other installed Steam games",!found.Exists(g => g.IsVR)); Push(layout,all,5);
                    CheckedListBox list = new CheckedListBox { Dock = DockStyle.Fill,CheckOnClick = true,IntegralHeight = false,AccessibleName = "Installed games" };
                    layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.Controls.Add(list,0,layout.RowCount++);
                    HashSet<int> picked = new HashSet<int>();
                    list.ItemCheck += delegate(object sender,ItemCheckEventArgs e) {
                        int id = ((SteamGame.Installed)list.Items[e.Index]).Game.Id;
                        if (e.NewValue == CheckState.Checked) picked.Add(id); else picked.Remove(id);
                    };
                    Action fill = delegate { list.Items.Clear(); foreach (var game in found) if (game.IsVR || all.Checked) list.Items.Add(game,picked.Contains(game.Game.Id)); };
                    all.CheckedChanged += delegate { fill(); }; fill();
                    Button add = ActionButton("Add selected",null); add.DialogResult = DialogResult.OK; dialog.AcceptButton = add;
                    Push(layout,add,0); dialog.Controls.Add(layout); PaintControls(dialog,Tone(0x101010,0xf8f9fa));
                    dialog.HandleCreated += delegate { WindowCaption.Initialize(dialog,draft.LightTheme,dialog.BackColor,dialog.ForeColor); };
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    foreach (var game in found)
                    {
                        if (!picked.Contains(game.Game.Id)) continue;
                        string exe = game.Executable;
                        if (exe == null)
                        {
                            using (OpenFileDialog file = new OpenFileDialog { Title = "Choose the game executable for " + game.Game.Title,
                                InitialDirectory = game.Directory, Filter = "Game executable (*.exe)|*.exe" })
                            { if (file.ShowDialog(this) != DialogResult.OK) continue; exe = Path.GetFileName(file.FileName); }
                        }
                        draft.SteamIds[exe] = game.Game.Id; draft.GameTitles[exe] = game.Game.Title; AddTrigger(exe);
                    }
                }
            } catch (OperationCanceledException) { }
            catch (Exception ex) { if (!token.IsCancellationRequested) MessageBox.Show(this,ex.Message,"Steam games"); }
            finally { if (!scan.IsDisposed) scan.Enabled = true; }
        }
        private void ChooseImage(bool logo)
        {
            string name = triggers.SelectedItem as string;
            if (name == null) return;
            using (OpenFileDialog file = new OpenFileDialog { Filter = "Game artwork (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png" })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                using (Bitmap image = ArtworkStore.PickedImage(file.FileName,logo))
                    if (image == null) { MessageBox.Show(this,"Choose a PNG or JPEG up to 3 MiB and 6 megapixels.","Game artwork"); return; }
                (logo ? draft.Logos : draft.Banners)[name] = file.FileName; MarkEdited(); artKey = null; RefreshArtwork();
            }
        }
        private void LinkSteamGame()
        {
            string name = triggers.SelectedItem as string;
            if (name == null) { processInput.Focus(); return; }
            using (Form link = new Form { Text = "Link Steam artwork", Font = Font, StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(360, 112) })
            {
                Label label = LabelFor("Steam App ID for " + name, true); label.Location = new Point(12, 10);
                NumericUpDown id = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Width = 184, Location = new Point(12, 42),
                    Value = SteamGame.ForTrigger(name, draft).Id, AccessibleName = "Steam App ID" };
                Button apply = ActionButton("Apply", null); apply.Location = new Point(227, 40); apply.DialogResult = DialogResult.OK;
                link.Controls.Add(label); link.Controls.Add(id); link.Controls.Add(apply); link.AcceptButton = apply; PaintControls(link, BackColor);
                link.HandleCreated += delegate { WindowCaption.Initialize(link,draft.LightTheme,Tone(0x0d1014,0xeaf0f5),ForeColor); };
                if (link.ShowDialog(this) != DialogResult.OK) return;
                MarkEdited(); draft.SteamIds.Remove(name); draft.GameTitles.Remove(name);
                if (id.Value > 0) draft.SteamIds[name] = (int)id.Value;
                SyncGamePicker(); RefreshArtwork();
            }
        }
        private void SyncGamePicker()
        {
            if (previewGame == null || triggers == null || syncing) return;
            syncing = true;
            try
            {
                previewGame.BeginUpdate(); previewGame.Items.Clear();
                foreach (string n in triggers.Items) previewGame.Items.Add(n);
                previewGame.SelectedItem = triggers.SelectedItem; previewGame.Enabled = previewGame.Items.Count > 0;
                previewGameField.Visible = section == 0 && previewGame.Enabled;
            }
            finally { previewGame.EndUpdate(); syncing = false; }
            UpdatePreview(); RefreshArtwork();
        }

        private void ShowSection(int index)
        {
            if (editingDisplays) EditDisplays(false,true);
            bool changed = section != index;
            ((StudioButton)nav[index]).MarkerDirection = section < index ? -1 : 1;
            section = index;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
            pages[index].BringToFront();
            title.Text = titles[index]; subtitle.Text = subtitles[index];
            subtitle.Visible = compactLayout != true;
            displayActions.Visible = index == 0;
            previewGameField.Visible = index == 0 && previewGame.Items.Count != 0;
            if (index == 0) UpdateOtherDisplays();
            if (!themed) ApplyTheme(); else ApplyNavigation();
            RefreshArtwork();
            if (changed) AnimateButton((StudioButton)nav[index]);
        }
        private Color Tone(int dark, int light)
        {
            int rgb = draft.LightTheme ? light : dark;
            return Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        }
        private void ApplyTheme()
        {
            ((ThemePill)theme).Light = draft.LightTheme;
            theme.AccessibleName = draft.LightTheme ? "Switch to dark theme" : "Switch to light theme";
            tips.SetToolTip(theme,theme.AccessibleName); theme.Invalidate();
            colorPicker.AccessibleDescription = "Current accent #" + draft.AccentRgb.ToString("X6");
            tips.SetToolTip(colorPicker,colorPicker.AccessibleDescription);
            accentPalette.ShowColor(AccentColor);
            preview.SetTheme(AccentColor,draft.LightTheme);
            PaintControls(this, Tone(0x000000, 0xf3f6f9));
            if (draft.Visuals == VisualProfile.High && !SystemInformation.HighContrast)
            {
                Color tint = Accent.Mix(Tone(0x0b0d16, 0xeef1fa),AccentColor,draft.LightTheme ? .11 : .035);
                PaintControls(rail,tint);
                rail.BackColor = tint;
                foreach (Control child in rail.Controls) PaintControls(child,tint);
                saveButton.Font = strongFont;
            }
            else saveButton.Font = Font;
            if (status != null) status.Display(automation,draft.LightTheme);
            WindowCaption.ApplyColors(this,draft.LightTheme,Tone(0x0d1014,0xeaf0f5),ForeColor);
            themed = true;
            ApplyNavigation();
            Invalidate(true);
        }
        private void ApplyNavigation()
        {
            for (int i = 0; i < nav.Length; i++)
            {
                ((StudioButton)nav[i]).SelectedPage = i == section;
                nav[i].BackColor = i == section ? Accent.Mix(rail.BackColor, AccentColor, draft.LightTheme ? .31 : .14) : rail.BackColor;
                nav[i].ForeColor = i == section ? Accent.Legible(AccentColor, nav[i].BackColor) : Tone(0xb1bbc6, 0x485561);
                nav[i].FlatAppearance.BorderSize = 0;
                ((StudioButton)nav[i]).Rich = draft.Visuals == VisualProfile.High;
            }
        }
        private void PaintControls(Control ctl, Color surface)
        {
            if (ctl is ModePreview) return;
            string role = ctl.Tag as string;
            if (role == "rail") surface = Tone(0x0b0e14, 0xeaf1f8);
            if (role == "card") surface = Tone(0x12161e, 0xffffff);
            ctl.BackColor = surface;
            ctl.ForeColor = role == "muted" ? Tone(0xa9b5c2, 0x516173) : Tone(0xf3f4f5, 0x202327);

            Button btn = ctl as Button;
            if (btn != null)
            {
                StudioButton studioButton = btn as StudioButton;
                if (studioButton != null) studioButton.Rich = draft.Visuals == VisualProfile.High;
                btn.BackColor = role == "primary" ? AccentColor : Tone(0x1c2330, 0xf2f5f9);
                btn.ForeColor = role == "primary" ? Accent.Ink(AccentColor) : ctl.ForeColor;
                btn.FlatAppearance.BorderColor = Tone(0x303948, 0xd9e1eb);
                btn.FlatAppearance.BorderSize = role == "primary" ? 0 : 1;
            }
            StudioSwitch toggle = ctl as StudioSwitch;
            if (toggle != null) { toggle.AccentColor = AccentColor; toggle.Invalidate(); }
            StudioChoice choice = ctl as StudioChoice;
            if (choice != null) choice.SelectionColor = AccentColor;
            if (ctl is ListBox || ctl is ComboBox || ctl is TextBox || ctl is NumericUpDown) ctl.BackColor = Tone(0x090c12, 0xf5f8fc);
            foreach (Control child in ctl.Controls) PaintControls(child, ctl.BackColor);
        }

        private DisplayTarget OverrideTarget()
        { return gameMonitor.SelectedItem as DisplayTarget ?? monitorBox.SelectedItem as DisplayTarget; }
        private void UpdatePin()
        {
            DisplayTarget display = monitorBox.SelectedItem as DisplayTarget;
            if (pinMode == null) return;
            pinMode.Enabled = display != null && gameBox.SelectedMode != null;
            pinMode.Text = pinMode.Enabled && draft.Favorites.Exists(p => p.Matches(display.Id,gameBox.SelectedMode)) ? "Unpin from tray" : "Pin to tray";
        }
        private void TestSelectedMode(DisplayMode mode,DisplayTarget chosen = null)
        {
            DisplayTarget target = chosen ?? monitorBox.SelectedItem as DisplayTarget;
            if (target == null || mode == null || !trialAllowed || TestRequested == null) return;
            TestRequested(target.Id,mode); LoadModes();
        }

        internal void SetTestAvailable(bool available)
        {
            trialAllowed = available;
            testMode.Enabled = available && TestRequested != null && current != null && gameBox.SelectedMode != null;
            if (testOverride != null)
            {
                DisplayMode mode = overrideBox.SelectedMode ?? gameBox.SelectedMode;
                testOverride.Enabled = available && TestRequested != null && triggers.SelectedItem != null && overrideModes.Contains(mode);
            }
        }

        internal bool ConfirmMode(DisplayMode mode, Func<int> secondsLeft)
        {
            using (Form dialog = new Form { Text = "Keep this display mode?", Icon = Icon, Font = Font,
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.Dpi,
                ClientSize = new Size(382,155), Padding = new Padding(18) })
            using (System.Windows.Forms.Timer countdown = new System.Windows.Forms.Timer { Interval = 180 })
            {
                TableLayoutPanel content = Stack(); dialog.Controls.Add(content);
                Push(content,LabelFor(mode.ToString(),true),9);
                Label remaining = LabelFor("",false); Push(content,remaining,12);
                Button revert = ActionButton("Revert now",null); revert.DialogResult = DialogResult.Cancel;
                Button keep = ActionButton("Keep on desktop",null); keep.Tag = "primary"; keep.DialogResult = DialogResult.Yes;
                keep.Margin = new Padding(10,0,0,0);
                FlowLayoutPanel buttons = Flow(); buttons.Controls.Add(revert); buttons.Controls.Add(keep); Push(content,buttons,0);
                revert.Name = "RevertNow"; keep.Name = "KeepDesktop";
                dialog.CancelButton = revert; dialog.AcceptButton = revert;
                PaintControls(dialog,BackColor);
                dialog.HandleCreated += delegate { WindowCaption.Initialize(dialog,draft.LightTheme,Tone(0x0d1014,0xeaf0f5),ForeColor); };
                Action tick = delegate {
                    int seconds = secondsLeft();
                    if (seconds <= 0) dialog.DialogResult = DialogResult.Cancel;
                    else remaining.Text = "Your previous desktop mode returns in " + seconds + (seconds == 1 ? " second." : " seconds.");
                };
                dialog.Shown += delegate { revert.Focus(); tick(); countdown.Start(); };
                countdown.Tick += delegate { tick(); };
                return dialog.ShowDialog(this) == DialogResult.Yes && secondsLeft() > 0;
            }
        }

        internal void SetMogMode(MogModeState state)
        {
            if (mogState == state) return;
            mogState = state;
            mogMode.Enabled = state != MogModeState.Unavailable && MogModeRequested != null;
            mogMode.CheckState = state == MogModeState.On ? CheckState.Checked :
                state == MogModeState.RestorePending ? CheckState.Indeterminate : CheckState.Unchecked;
            string hint = state == MogModeState.On ? "Turn off Mog Mode and restore all active displays now." :
                state == MogModeState.RestorePending ? "Restore pending. Click to retry restoring the desktop." :
                state == MogModeState.Off ? "Turn on Mog Mode using the saved default monitor and mode. Unsaved changes stay in the editor." :
                "Finish setup, testing or recovery and connect the saved monitor to switch modes.";
            mogMode.AccessibleDescription = hint;
            tips.SetToolTip(mogMode,hint);
            if (shown) RefreshDesktopReadout();
        }

        internal void SetStatus(AutomationStatus state)
        {
            if (automation.Label != state.Label || automation.Detail != state.Detail || status.AccessibleName == null)
                tips.SetToolTip(status,state.Summary);
            automation = state; status.Display(state,draft.LightTheme);
        }

        protected override void OnShown(EventArgs e)
        {
            Rectangle work = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, work.Width), Math.Min(MinimumSize.Height, work.Height));
            Size = new Size(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
            ArrangeWindow(); CenterToScreen(); base.OnShown(e); shown = true;
            AttachFrame();
            if (firstTour) BeginInvoke((Action)OfferWelcome);
            else RefreshArtwork();
        }

        private void AddTrigger(string input)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(input)) return;
                string name = Settings.NormalizeProcess(input); MarkEdited();
                if (Path.IsPathRooted(input))
                {
                    try
                    {
                        SteamGame found = SteamGame.FromExecutable(input);
                        if (found != null) { draft.SteamIds[name] = found.Id; draft.GameTitles[name] = found.Title; }
                    }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                int index = triggers.FindStringExact(name);
                if (index < 0) index = triggers.Items.Add(name);
                triggers.SelectedIndex = index; processInput.Clear(); SyncGamePicker();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Invalid program name", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private void RemoveTrigger()
        {
            int index = triggers.SelectedIndex;
            if (index < 0) return;
            MarkEdited(); string name = (string)triggers.Items[index]; draft.SteamIds.Remove(name); draft.GameTitles.Remove(name);
            draft.Banners.Remove(name); draft.Logos.Remove(name); draft.GameDisplays.Remove(name); draft.GameOverrides.Remove(name); triggers.Items.RemoveAt(index);
            if (triggers.Items.Count > 0) triggers.SelectedIndex = Math.Min(index, triggers.Items.Count - 1);
            LoadOverride();
        }

        private void RefreshMonitors()
        {
            DisplayTarget selected = monitorBox.SelectedItem as DisplayTarget;
            string wanted = selected == null ? draft.DisplayId : selected.Id;
            string failure = null;
            try
            {
                loadingMonitors = true; monitorBox.Items.Clear();
                IList<DisplayTarget> targets = displays.GetDisplays();
                foreach (DisplayTarget target in targets)
                {
                    int index = monitorBox.Items.Add(target);
                    if (string.Equals(target.Id, wanted, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrEmpty(wanted) && target.IsPrimary))
                        monitorBox.SelectedIndex = index;
                }
                if (monitorBox.SelectedIndex < 0 && !string.IsNullOrEmpty(wanted))
                    monitorBox.SelectedIndex = monitorBox.Items.Add(new DisplayTarget(wanted, "Missing", "Saved monitor is disconnected", false));
            }
            catch (Exception ex) { failure = "Could not list monitors: " + ex.Message; }
            finally { loadingMonitors = false; }
            LoadModes();
            if (failure != null) { monitorStatus.Text = failure; saveButton.Enabled = false; }
        }
        // A live switch must not repopulate the editor or replace an unsaved selection.
        internal void RefreshDesktopReadout()
        {
            DisplayTarget target = monitorBox.SelectedItem as DisplayTarget;
            if (!shown || loadingMonitors || target == null) return;
            DisplayMode actual; string error;
            try
            {
                if (!displays.TryGetCurrent(target.Id,out actual,out error)) actual = null;
            }
            catch (Exception ex) { error = ex.Message; actual = null; }
            if (object.Equals(current,actual)) return;
            current = actual;
            monitorStatus.Text = current == null ? error : "Current desktop";
            UpdateDesktopText();
            UpdatePreview();
            UpdateOtherDisplays();
            SetTestAvailable(trialAllowed);
        }
        private void UpdateDesktopText()
        {
            desktopReadout.Text = current == null ? "" : current.Width + " × " + current.Height + "    ·    " +
                (current.Refresh > 1 ? current.Refresh + " Hz" : "Default refresh");
        }
        private void LoadModes()
        {
            DisplayMode game = gameBox.SelectedMode ?? draft.GameMode;
            DisplayMode desktop = desktopBox.SelectedMode ?? draft.DesktopMode;
            DisplayTarget target = monitorBox.SelectedItem as DisplayTarget;
            current = null; saveButton.Enabled = false; desktopReadout.Text = "";
            loadingMonitors = true;
            try
            {
                string error;
                if (target == null) monitorStatus.Text = "Connect a monitor, then click Refresh.";
                else if (!displays.TryGetCurrent(target.Id, out current, out error)) monitorStatus.Text = error;
                else
                {
                    IList<DisplayMode> modes = displays.GetModes(target.Id);
                    gameBox.SetModes(modes,modes.Contains(game) ? game : current); desktopBox.SetModes(modes,modes.Contains(desktop) ? desktop : current);
                    monitorStatus.Text = modes.Count == 0 ? "No supported modes found." : "Current desktop";
                    UpdateDesktopText();
                    saveButton.Enabled = modes.Count > 0;
                }
            }
            catch (Exception ex) { monitorStatus.Text = "Could not read display modes: " + ex.Message; }
            finally
            {
                if (!saveButton.Enabled)
                {
                    gameBox.SetModes(new DisplayMode[0],null);
                    desktopBox.SetModes(new DisplayMode[0],null);
                }
                loadingMonitors = false;
            }
            UpdatePin(); LoadOverride(); UpdatePreview(); UpdateOtherDisplays();
        }
        private void UpdatePreview()
        {
            if (gameBox == null || preview == null || loadingMonitors) return;
            string selected = triggers == null ? null : triggers.SelectedItem as string;
            DisplayMode mode;
            bool useOverride = selected != null && draft.GameOverrides.ContainsKey(selected);
            mode = useOverride ? draft.GameOverrides[selected] : gameBox.SelectedMode;
            previewScope.Text = useOverride ? "Preview uses this game’s override." : "Used by games without an override.";
            DisplayTarget alternate = gameMonitor == null ? null : gameMonitor.SelectedItem as DisplayTarget;
            DisplayMode baseline = current;
            if (alternate != null) { string ignored; displays.TryGetCurrent(alternate.Id,out baseline,out ignored); }
            preview.SetModes(baseline, mode);
        }

        private async void RefreshArtwork()
        {
            if (!shown || IsDisposed || Disposing) return;
            string trigger = triggers.SelectedItem as string;
            bool visible = section == 0 && !editingDisplays && WindowState != FormWindowState.Minimized;
            SteamGame game = SteamGame.ForTrigger(trigger, draft);
            string key = visible && trigger != null && draft.ShowGameArtwork ? trigger + "|" + game.Id + "|" + draft.DownloadArt : "";
            if (visible && trigger != null && !draft.ShowGameArtwork) key = "low|" + trigger;
            bool studio = visible && draft.Visuals == VisualProfile.High && !draft.PreferGameArt &&
                (trigger == null || (!draft.Banners.ContainsKey(trigger) && !draft.Logos.ContainsKey(trigger)));
            if (studio) key = "studio|" + trigger;
            if (artKey == key) return;
            artKey = key;
            if (artRequest != null) artRequest.Cancel();
            preview.SetArtwork(visible ? game.Title : "", null);
            preview.UseStudio(studio);
            if (studio || key.Length == 0 || !draft.ShowGameArtwork) return;
            string banner, logo; draft.Banners.TryGetValue(trigger,out banner); draft.Logos.TryGetValue(trigger,out logo);
            bool online = draft.DownloadArt;
            bool search = online && !missingTitles.Contains(trigger);
            CancellationTokenSource request = new CancellationTokenSource(); request.CancelAfter(35000); artRequest = request;
            CancellationToken token = request.Token; GameArtwork result = null;
            bool entered = false;
            try
            {
                await ArtGate.WaitAsync(token); entered = true;
                result = await Task.Run(delegate {
                    if (game.Id == 0 && (banner == null || logo == null))
                    {
                        SteamGame found = SteamGame.FromInstalledTitle(steamRoot, game.Title, token);
                        if (found == null && search) found = artworkStore.SearchTitle(game.Title, token);
                        if (found != null) game = found;
                    }
                    token.ThrowIfCancellationRequested(); return artworkStore.Load(game, online, token,banner,logo);
                }, token);
                if (!token.IsCancellationRequested && !IsDisposed && !Disposing && artKey == key)
                {
                    if (game.Id > 0 && (SteamGame.ForTrigger(trigger, draft).Id == 0 || SteamGame.ForTrigger(trigger, draft).Title != result.Title))
                    {
                        draft.SteamIds[trigger] = game.Id; draft.GameTitles[trigger] = result.Title;
                        artKey = trigger + "|" + game.Id + "|" + online;
                        SyncGamePicker();
                    }
                    else if (game.Id == 0 && search) missingTitles.Add(trigger);
                    preview.SetArtwork(result.Title, result); result = null;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // Artwork is decorative. A broken library or decoder must never interrupt a display session.
                System.Diagnostics.Debug.WriteLine("Artwork unavailable: " + ex.Message);
            }
            finally
            {
                if (result != null) result.Dispose();
                if (entered) ArtGate.Release();
                if (artRequest == request) artRequest = null;
                request.Dispose();
            }
        }
        private void LoadOverride()
        {
            string name = triggers.SelectedItem as string;
            loadingOverride = true;
            try
            {
                string id = null;
                if (name != null) draft.GameDisplays.TryGetValue(name,out id);
                gameMonitor.Items.Clear(); gameMonitor.Items.Add("Use default monitor"); gameMonitor.SelectedIndex = 0;
                foreach (DisplayTarget target in monitorBox.Items)
                {
                    int index = gameMonitor.Items.Add(target);
                    if (string.Equals(target.Id,id,StringComparison.OrdinalIgnoreCase)) gameMonitor.SelectedIndex = index;
                }
                if (!string.IsNullOrEmpty(id) && gameMonitor.SelectedIndex == 0)
                    gameMonitor.SelectedIndex = gameMonitor.Items.Add(new DisplayTarget(id,"Missing","Saved monitor disconnected",false));
                gameMonitor.Enabled = name != null;
                overrideModes.Clear(); DisplayTarget chosen = gameMonitor.SelectedItem as DisplayTarget;
                if (chosen == null) overrideModes.AddRange(gameBox.Modes);
                else try { overrideModes.AddRange(displays.GetModes(chosen.Id)); } catch (Exception) { }
                List<DisplayMode> options = new List<DisplayMode>(overrideModes);
                DisplayMode saved = null;
                if (name != null && draft.GameOverrides.TryGetValue(name,out saved) && !options.Contains(saved)) options.Add(saved);
                overrideBox.SetModes(options,saved);
                overrideBox.SetAvailable(name != null);
                remove.Enabled = name != null;
            }
            finally { loadingOverride = false; }
            UpdateOverrideHint();
        }
        private void UpdateOverrideHint()
        {
            if (overrideHint == null) return;
            SetTestAvailable(trialAllowed);
            string name = triggers.SelectedItem as string;
            DisplayMode saved;
            if (name == null) overrideHint.Text = "Add or select a game to choose its mode.";
            else if (draft.GameOverrides.TryGetValue(name, out saved) && !overrideModes.Contains(saved))
                overrideHint.Text = "This saved mode is unavailable on the selected monitor.";
            else
            {
                DisplayMode mode = overrideBox.SelectedMode ?? gameBox.SelectedMode;
                overrideHint.Text = mode == null ? "Connect a monitor to choose a display mode." : name + "   ·   " + mode;
            }
        }
        private void SaveEdits()
        {
            DisplayTarget target = monitorBox.SelectedItem as DisplayTarget;
            DisplayMode game = gameBox.SelectedMode, desktop = desktopBox.SelectedMode;
            if (target == null || game == null || desktop == null) return;
            try
            {
                IList<DisplayMode> supported = displays.GetModes(target.Id);
                if (!supported.Contains(game) || (!captured.Checked && !supported.Contains(desktop)))
                    throw new InvalidOperationException("The monitor's modes changed. Refresh the display and choose the modes again.");
                Settings candidate = draft.Copy();
                candidate.DisplayId = target.Id; candidate.GameMode = game; candidate.DesktopMode = desktop;
                Dictionary<string,IList<DisplayMode>> available = new Dictionary<string,IList<DisplayMode>>(StringComparer.OrdinalIgnoreCase);
                available[target.Id] = supported;
                candidate.Triggers.Clear();
                foreach (string name in triggers.Items)
                {
                    candidate.Triggers.Add(name);
                    DisplayMode mode;
                    string id = candidate.DisplayFor(name);
                    IList<DisplayMode> allowed;
                    if (!available.TryGetValue(id,out allowed)) available[id] = allowed = displays.GetModes(id);
                    mode = candidate.ModeFor(name);
                    bool kept = lastSaved.Triggers.Exists(t => string.Equals(t,name,StringComparison.OrdinalIgnoreCase))
                        && string.Equals(lastSaved.DisplayFor(name),id,StringComparison.OrdinalIgnoreCase) && lastSaved.ModeFor(name).Equals(mode);
                    if (!allowed.Contains(mode) && !(allowed.Count == 0 && kept))
                    {
                        ShowSection(1); triggers.SelectedItem = name;
                        throw new InvalidOperationException(name + " has an unavailable mode. Choose a supported mode or use the default.");
                    }
                }
                candidate.OffDisplays.RemoveWhere(id => string.Equals(id,target.Id,StringComparison.OrdinalIgnoreCase) ||
                    candidate.GameDisplays.Values.Contains(id,StringComparer.OrdinalIgnoreCase));
                candidate.RestoreCapturedMode = captured.Checked; candidate.DelaySeconds = (int)delay.Value;
                candidate.SteamVROnly = steamOnly.Checked; candidate.Autostart = autostart.Checked;
                candidate.StartMinimized = startMinimized.Checked; candidate.DebugLogging = logging.Checked; candidate.ShareMedia = shareMedia.Checked;
                string error = save(candidate);
                if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                lastSaved = candidate.Copy(); draft = candidate.Copy();
                edited = false; saveButton.Text = "Saved";
                ((Button)CancelButton).Text = "Close";
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Settings could not be saved", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        protected override void Dispose(bool disposing)
        {
            bool release = disposing && !released;
            if (release) { released = true; DetachFrame(); lifetime.Cancel(); lifetime.Dispose(); motion.Dispose(); tips.Dispose(); shown = false; if (artRequest != null) artRequest.Cancel(); }
            base.Dispose(disposing);
            if (release) { if (mark != null && mark.Image != null) mark.Image.Dispose(); headingFont.Dispose(); brandFont.Dispose(); strongFont.Dispose(); smallFont.Dispose(); bodyFont.Dispose(); face.Dispose(); }
        }
    }
}
