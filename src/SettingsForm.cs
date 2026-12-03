using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VRMogger
{
    public sealed class SettingsForm : Form
    {
        private readonly Settings draft;
        private readonly IDisplayService displays;
        private readonly Func<Settings, string> save;
        private readonly Font headingFont = new Font("Segoe UI", 21, FontStyle.Bold);
        private readonly Font brandFont = new Font("Segoe UI", 18, FontStyle.Bold);
        private readonly Font strongFont = new Font("Segoe UI", 10, FontStyle.Bold);
        private readonly Font smallFont = new Font("Segoe UI", 9);
        private readonly string[] navNames = { "Display", "Games", "Preferences", "Appearance" };
        private readonly string[] titles = { "Display studio", "Game library", "Preferences", "Appearance" };
        private readonly string[] subtitles = { "Choose the monitor and default mode for your games.",
            "Choose which games start a display session.", "Set how your desktop returns after a session.", "Make the dashboard yours." };
        private readonly Button[] nav = new Button[4];
        private readonly Panel[] pages = new Panel[4];
        private Label title, subtitle, monitorStatus, status, overrideHint;
        private Button theme, saveButton, remove;
        private ComboBox monitorBox, gameBox, desktopBox, overrideBox;
        private CheckBox captured, steamOnly, autostart, startMinimized, logging;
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
        private ComboBox previewGame;
        private Button colorPicker, tourNext;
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
            draft = settings.Copy(); displays = service; save = onSave;
            Text = "VR Mogger"; Icon = icon; Font = new Font("Segoe UI", 10);
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(870, 632);
            MinimumSize = new Size(640, 430);
            BuildUi();
            RefreshMonitors();
            SyncGamePicker();
            if (initialTrigger != null && triggers.Items.Contains(initialTrigger)) triggers.SelectedItem = initialTrigger;
            ShowSection(0);
            Resize += delegate { if (shown) RefreshArtwork(); };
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
        private Button ActionButton(string text, EventHandler click)
        {
            Button button = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Padding = new Padding(8, 3, 8, 3), Margin = Padding.Empty, UseVisualStyleBackColor = false };
            if (click != null) button.Click += click;
            return button;
        }
        private static ComboBox Choice(string name)
        { return new ComboBox { Name = name, AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat, IntegralHeight = false, DropDownHeight = 250, Dock = DockStyle.Top, Margin = Padding.Empty }; }
        private static CheckBox Check(string text, bool value)
        { return new CheckBox { Text = text, Checked = value, AutoSize = true, MinimumSize = new Size(0, 25), UseVisualStyleBackColor = false }; }

        private void BuildUi()
        {
            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 162)); shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); Controls.Add(shell);
            Panel rail = new Panel { Tag = "rail", Dock = DockStyle.Fill, Padding = new Padding(12, 20, 12, 15), Margin = Padding.Empty };
            shell.Controls.Add(rail, 0, 0);
            TableLayoutPanel links = Stack();
            Label brand = new Label { Text = "VR\nMOGGER", AutoSize = true, Font = brandFont, Padding = new Padding(8, 0, 0, 0), Tag = "brand" };
            Push(links, brand, 32);
            for (int i = 0; i < nav.Length; i++)
            {
                int index = i;
                Button button = ActionButton(navNames[i], delegate { EndTour(); ShowSection(index); });
                button.Name = "Page" + navNames[i]; button.TextAlign = ContentAlignment.MiddleLeft;
                button.Padding = new Padding(10, 7, 4, 7); button.Font = strongFont;
                nav[i] = button; Push(links, button, 5);
            }
            rail.Controls.Add(links);
            Label credit = LabelFor("Kelly Label Studio\n× MK2XX2", false);
            credit.Dock = DockStyle.Bottom; credit.Padding = new Padding(8, 0, 0, 0); rail.Controls.Add(credit);

            TableLayoutPanel workspace = Stack(); workspace.AutoSize = false; workspace.Dock = DockStyle.Fill;
            workspace.Padding = new Padding(21, 15, 21, 12); workspace.RowCount = 3;
            workspace.RowStyles.Add(new RowStyle(SizeType.AutoSize)); workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            workspace.RowStyles.Add(new RowStyle(SizeType.AutoSize)); shell.Controls.Add(workspace, 1, 0);
            TableLayoutPanel headings = Stack();
            title = new Label { AutoSize = true, Font = headingFont };
            subtitle = LabelFor("", false); Push(headings, title, 1); Push(headings, subtitle, 0);
            theme = ActionButton("", delegate { draft.LightTheme = !draft.LightTheme; ApplyTheme(); }); theme.Name = "Theme";
            TableLayoutPanel header = Stack(); Push(header, Line(headings, theme), 0);
            tourText = LabelFor("", false);
            Button skip = ActionButton("Skip", delegate { EndTour(); }); skip.Name = "SkipTour";
            tourNext = ActionButton("Next", delegate { if (tourStep == 1) ShowTour(2); else EndTour(); });
            tourNext.Name = "TourNext"; tourNext.Margin = new Padding(5, 0, 0, 0);
            FlowLayoutPanel tourButtons = Flow(); tourButtons.WrapContents = false; tourButtons.Controls.Add(skip); tourButtons.Controls.Add(tourNext);
            tourRow = Line(tourText, tourButtons); tourRow.Tag = "card"; tourRow.Padding = new Padding(7);
            Push(header, tourRow, 0); tourRow.Visible = false;
            header.Margin = new Padding(0, 0, 0, 15); workspace.Controls.Add(header, 0, 0);
            Panel viewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty }; workspace.Controls.Add(viewport, 0, 1);
            TableLayoutPanel[] contents = { DisplayPage(), GamesPage(), PreferencesPage(), AppearancePage() };
            for (int i = 0; i < pages.Length; i++)
            {
                Panel page = new Panel { AutoScroll = true, Dock = DockStyle.Fill, Visible = false };
                page.Controls.Add(contents[i]); pages[i] = page; viewport.Controls.Add(page);
            }
            status = LabelFor("Ready", false); status.AutoSize = false; status.Height = 36;
            status.AutoEllipsis = true; status.TextAlign = ContentAlignment.MiddleLeft; status.AccessibleName = "Automation status";
            FlowLayoutPanel actions = new FlowLayoutPanel { WrapContents = false, AutoSize = true, Margin = Padding.Empty };
            Button cancel = ActionButton("Cancel", null); cancel.DialogResult = DialogResult.Cancel;
            saveButton = ActionButton("Save changes", delegate { SaveAndClose(); }); saveButton.Tag = "primary"; saveButton.Name = "Save";
            saveButton.Margin = new Padding(8, 0, 0, 0); actions.Controls.Add(cancel); actions.Controls.Add(saveButton);
            TableLayoutPanel footer = Line(status, actions); footer.Margin = new Padding(0, 12, 0, 0);
            workspace.Controls.Add(footer, 0, 2); AcceptButton = saveButton; CancelButton = cancel;
        }

        private TableLayoutPanel Card()
        {
            TableLayoutPanel panel = Stack();
            panel.Tag = "card"; panel.Padding = new Padding(15, 11, 15, 11);
            panel.Paint += delegate(object sender, PaintEventArgs e) { RoundCorners(panel, e.Graphics); };
            return panel;
        }
        internal static void RoundCorners(Control control, Graphics g)
        {
            if (control.Parent == null || control.Width < 20 || control.Height < 20) return;
            float d = 16 * g.DpiX / 96f;
            using (GraphicsPath mask = new GraphicsPath(FillMode.Alternate))
            using (Brush outside = new SolidBrush(control.Parent.BackColor))
            {
                mask.AddRectangle(control.ClientRectangle);
                mask.StartFigure();
                mask.AddArc(0, 0, d, d, 180, 90);
                mask.AddArc(control.Width - d, 0, d, d, 270, 90);
                mask.AddArc(control.Width - d, control.Height - d, d, d, 0, 90);
                mask.AddArc(0, control.Height - d, d, d, 90, 90);
                mask.CloseFigure(); g.SmoothingMode = SmoothingMode.AntiAlias; g.FillPath(outside, mask);
            }
        }

        private TableLayoutPanel DisplayPage()
        {
            TableLayoutPanel page = Stack();
            previewGame = Choice("Preview game"); previewGame.Width = 174; previewGame.FormattingEnabled = true;
            previewGame.Format += delegate(object sender, ListControlConvertEventArgs e) { e.Value = SteamGame.ForTrigger((string)e.ListItem, draft).Title; };
            previewGame.SelectedIndexChanged += delegate {
                if (!syncing && previewGame.SelectedItem != null) triggers.SelectedItem = previewGame.SelectedItem;
            };
            Push(page, Line(LabelFor("Preview game", true), previewGame), 5);
            preview = new ModePreview(); preview.AccentMatched += SetAccent; Push(page, preview, 12);
            TableLayoutPanel display = Card();
            monitorBox = Choice("Target monitor");
            Button refresh = ActionButton("Refresh", delegate { RefreshMonitors(); });
            Push(display, LabelFor("Target monitor", true), 5);
            Push(display, Line(monitorBox, refresh), 5);
            monitorStatus = LabelFor("", false); Push(display, monitorStatus, 0); Push(page, display, 10);
            TableLayoutPanel mode = Card(); Push(mode, LabelFor("Default Mog Mode", true), 6);
            gameBox = Choice("Default Mog Mode"); Push(mode, gameBox, 0); Push(page, mode, 0);
            monitorBox.SelectedIndexChanged += delegate { if (!loadingMonitors) LoadModes(); };
            gameBox.SelectedIndexChanged += delegate { UpdatePreview(); UpdateOverrideHint(); };
            return page;
        }

        private TableLayoutPanel GamesPage()
        {
            TableLayoutPanel page = Stack(), library = Card();
            Push(library, LabelFor("Trigger programs", true), 6);
            triggers = new ListBox { Name = "TriggerList", AccessibleName = "Trigger programs", Height = 82,
                BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, HorizontalScrollbar = true };
            foreach (string name in draft.Triggers) triggers.Items.Add(name);
            Push(library, triggers, 6);
            Push(library, LabelFor("Executable name", false), 4);
            processInput = new TextBox { Name = "ProcessName", AccessibleName = "Executable name", BorderStyle = BorderStyle.FixedSingle };
            processInput.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddTrigger(processInput.Text); } };
            Button add = ActionButton("Add name", delegate { AddTrigger(processInput.Text); });
            Button browse = ActionButton("Browse…", delegate {
                using (OpenFileDialog dialog = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", CheckFileExists = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK) AddTrigger(dialog.FileName);
            });
            remove = ActionButton("Remove", delegate { RemoveTrigger(); }); remove.Name = "Remove";
            browse.Margin = new Padding(5, 0, 0, 0);
            FlowLayoutPanel edits = Flow(); edits.WrapContents = false; edits.Controls.Add(add); edits.Controls.Add(browse);
            Push(library, Line(processInput, edits), 8);
            FlowLayoutPanel games = Flow();
            Button vrchat = ActionButton("+ VRChat", delegate { AddTrigger("VRChat.exe"); }); vrchat.Name = "AddVRChat";
            Button saber = ActionButton("+ Beat Saber", delegate { AddTrigger("Beat Saber.exe"); }); saber.Name = "AddBeatSaber";
            saber.Margin = new Padding(5, 0, 0, 0);
            games.Controls.Add(vrchat); games.Controls.Add(saber); Push(library, Line(games, remove), 0);
            Push(page, library, 10);
            TableLayoutPanel profile = Card();
            Button link = ActionButton("Link Steam artwork…", delegate { LinkSteamGame(); }); link.Name = "LinkArt";
            Push(profile, Line(LabelFor("Mode for selected game", true), link), 4);
            overrideBox = Choice("Game override"); Push(profile, overrideBox, 5);
            overrideHint = LabelFor("", false); Push(profile, overrideHint, 0); Push(page, profile, 10);
            steamOnly = Check("Require SteamVR for automatic switching", draft.SteamVROnly); Push(page, steamOnly, 6);
            triggers.SelectedIndexChanged += delegate { LoadOverride(); SyncGamePicker(); };
            overrideBox.SelectedIndexChanged += delegate {
                string selected = triggers.SelectedItem as string;
                if (loadingOverride || selected == null) return;
                DisplayMode mode = overrideBox.SelectedItem as DisplayMode;
                if (mode == null) draft.GameOverrides.Remove(selected);
                else draft.GameOverrides[selected] = mode;
                UpdateOverrideHint(); UpdatePreview();
            };
            if (triggers.Items.Count > 0) triggers.SelectedIndex = 0;
            return page;
        }
        private static FlowLayoutPanel Flow()
        { return new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty }; }

        private TableLayoutPanel PreferencesPage()
        {
            TableLayoutPanel page = Stack(), restore = Card(), startup = Card();
            Push(restore, LabelFor("Desktop restoration", true), 6);
            captured = Check("Restore the mode captured before gaming", draft.RestoreCapturedMode);
            Push(restore, captured, 4);
            desktopBox = Choice("Custom desktop mode");
            Push(restore, LabelFor("Custom desktop mode", false), 3); Push(restore, desktopBox, 8);
            desktopBox.Enabled = !captured.Checked; captured.CheckedChanged += delegate { desktopBox.Enabled = !captured.Checked; };
            delay = new NumericUpDown { Minimum = 0, Maximum = 300, Value = draft.DelaySeconds, Width = 78, AccessibleName = "Restore delay in seconds" };
            Push(restore, Line(LabelFor("Restore delay after games close (seconds)", false), delay), 0); Push(page, restore, 10);
            Push(startup, LabelFor("Startup and diagnostics", true), 5);
            autostart = Check("Start with Windows", draft.Autostart); Push(startup, autostart, 2);
            startMinimized = Check("Open in the system tray", draft.StartMinimized); Push(startup, startMinimized, 2);
            logging = Check("Write a debug log", draft.DebugLogging); Push(startup, logging, 0); Push(page, startup, 10);
            Push(page, LabelFor("Ctrl + Alt + F9   ·   Switch to Mog Mode or restore your desktop.", false), 0);
            return page;
        }

        private TableLayoutPanel AppearancePage()
        {
            TableLayoutPanel page = Stack(), palette = Card(), images = Card();
            colorPicker = ActionButton("", delegate {
                using (ColorDialog dialog = new ColorDialog { FullOpen = true, Color = AccentColor })
                    if (dialog.ShowDialog(this) == DialogResult.OK) SetAccent(dialog.Color);
            });
            colorPicker.Name = "ChooseAccent"; colorPicker.AccessibleName = "Choose any accent color";
            Push(palette, Line(LabelFor("Accent color", true), colorPicker), 10);
            FlowLayoutPanel colors = Flow();
            string[] names = { "Lime", "Ice", "Orchid", "Coral" };
            int[] values = { 0xd5f99c, 0x7dcbff, 0xc59aff, 0xff9584 };
            for (int i = 0; i < names.Length; i++)
            {
                Color color = Color.FromArgb(unchecked((int)0xff000000) | values[i]);
                Button swatch = ActionButton(names[i], delegate { SetAccent(color); });
                swatch.Tag = color; swatch.Name = "Accent" + names[i]; swatch.Margin = new Padding(0,0,6,0);
                colors.Controls.Add(swatch);
            }
            Push(palette, colors, 0); Push(page, palette, 10);
            Push(images, LabelFor("Game artwork", true), 4);
            downloadArt = Check("Look up game titles and download missing Steam artwork", draft.DownloadArt); downloadArt.Name = "DownloadArt";
            downloadArt.CheckedChanged += delegate { draft.DownloadArt = downloadArt.Checked; RefreshArtwork(); };
            Push(images, downloadArt, 4);
            Push(images, LabelFor("Local Steam artwork is used first. Downloaded thumbnails share an 8 MiB cache.", false), 0);
            Push(page, images, 10);
            Button tour = ActionButton("Quick tour", delegate { ShowTour(1); }); tour.Name = "StartTour";
            Push(page, Line(LabelFor("Two stops through display and game setup.", false), tour), 0);
            return page;
        }
        private void SetAccent(Color color)
        { draft.AccentRgb = color.ToArgb() & 0xffffff; ApplyTheme(); }
        private void ShowTour(int step)
        {
            tourStep = step;
            tourText.Text = step == 1 ? "1 of 2   ·   Check the target monitor and preview its game mode."
                : "2 of 2   ·   Select a game to give it its own mode, or browse to add one.";
            tourNext.Text = step == 1 ? "Next" : "Done"; tourRow.Visible = true;
            ShowSection(step - 1);
        }
        private void EndTour() { tourStep = 0; if (tourRow != null) tourRow.Visible = false; }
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
                if (link.ShowDialog(this) != DialogResult.OK) return;
                draft.SteamIds.Remove(name); draft.GameTitles.Remove(name);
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
            }
            finally { previewGame.EndUpdate(); syncing = false; }
            UpdatePreview(); RefreshArtwork();
        }

        private void ShowSection(int index)
        {
            section = index;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
            pages[index].BringToFront();
            title.Text = titles[index]; subtitle.Text = subtitles[index]; ApplyTheme(); RefreshArtwork();
        }
        private Color Tone(int dark, int light)
        {
            int rgb = draft.LightTheme ? light : dark;
            return Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        }
        private void ApplyTheme()
        {
            theme.Text = draft.LightTheme ? "Dark theme" : "Light theme";
            colorPicker.Text = "#" + draft.AccentRgb.ToString("X6") + "   Choose…";
            preview.SetAccent(AccentColor);
            PaintControls(this, Tone(0x111820, 0xeff2f1));
            for (int i = 0; i < nav.Length; i++)
            {
                nav[i].BackColor = i == section ? Accent.Mix(Tone(0x171f28, 0xe0e7e4), AccentColor, .24) : Tone(0x171f28, 0xe0e7e4);
                nav[i].ForeColor = i == section ? Accent.Legible(AccentColor, nav[i].BackColor) : Tone(0xc4cfd4, 0x304343);
                nav[i].FlatAppearance.BorderSize = 0;
            }
        }
        private void PaintControls(Control ctl, Color surface)
        {
            if (ctl is ModePreview) return;
            string role = ctl.Tag as string;
            if (role == "rail") surface = Tone(0x171f28, 0xe0e7e4);
            if (role == "card") surface = Tone(0x1c2630, 0xffffff);
            ctl.BackColor = surface;
            ctl.ForeColor = role == "muted" ? Tone(0xb1c1c8, 0x4a5e60) : Tone(0xf3f6f6, 0x1c2c30);
            if (role == "brand") ctl.ForeColor = Accent.Legible(AccentColor, surface);
            Button btn = ctl as Button;
            if (btn != null)
            {
                btn.BackColor = role == "primary" || btn == colorPicker ? AccentColor : Tone(0x283640, 0xe7eeea);
                btn.ForeColor = role == "primary" || btn == colorPicker ? Accent.Ink(AccentColor) : ctl.ForeColor;
                if (btn.Tag is Color) { btn.BackColor = (Color)btn.Tag; btn.ForeColor = Accent.Ink(btn.BackColor); }
                btn.FlatAppearance.BorderColor = Tone(0x485862, 0xb8c8c1);
                btn.FlatAppearance.BorderSize = role == "primary" ? 0 : 1;
            }
            if (ctl is ListBox || ctl is ComboBox || ctl is TextBox || ctl is NumericUpDown) ctl.BackColor = Tone(0x26343f, 0xf2f5f3);
            foreach (Control child in ctl.Controls) PaintControls(child, ctl.BackColor);
        }

        public void SetStatus(string text) { if (status.Text != text) status.Text = text; }

        protected override void OnShown(EventArgs e)
        {
            Rectangle work = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, work.Width), Math.Min(MinimumSize.Height, work.Height));
            Size = new Size(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
            CenterToScreen(); base.OnShown(e); shown = true;
            if (firstTour) ShowTour(1); else RefreshArtwork();
        }

        private void AddTrigger(string input)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(input)) return;
                string name = Settings.NormalizeProcess(input);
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
            string name = (string)triggers.Items[index]; draft.SteamIds.Remove(name); draft.GameTitles.Remove(name);
            draft.GameOverrides.Remove(name); triggers.Items.RemoveAt(index);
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
        private void LoadModes()
        {
            DisplayMode game = gameBox.SelectedItem as DisplayMode ?? draft.GameMode;
            DisplayMode desktop = desktopBox.SelectedItem as DisplayMode ?? draft.DesktopMode;
            DisplayTarget target = monitorBox.SelectedItem as DisplayTarget;
            current = null; gameBox.Items.Clear(); desktopBox.Items.Clear(); saveButton.Enabled = false;
            try
            {
                string error;
                if (target == null) monitorStatus.Text = "Connect a monitor, then click Refresh.";
                else if (!displays.TryGetCurrent(target.Id, out current, out error)) monitorStatus.Text = error;
                else
                {
                    IList<DisplayMode> modes = displays.GetModes(target.Id);
                    foreach (DisplayMode mode in modes) { gameBox.Items.Add(mode); desktopBox.Items.Add(mode); }
                    SelectMode(gameBox, game); SelectMode(desktopBox, desktop);
                    monitorStatus.Text = modes.Count == 0 ? "No supported modes found." : "Current desktop   ·   " + current;
                    saveButton.Enabled = modes.Count > 0;
                }
            }
            catch (Exception ex) { monitorStatus.Text = "Could not read display modes: " + ex.Message; }
            UpdatePreview(); LoadOverride();
        }
        private void UpdatePreview()
        {
            if (gameBox == null || preview == null) return;
            string selected = triggers == null ? null : triggers.SelectedItem as string;
            DisplayMode mode;
            if (selected == null || !draft.GameOverrides.TryGetValue(selected, out mode)) mode = gameBox.SelectedItem as DisplayMode;
            preview.SetModes(current, mode);
        }

        private async void RefreshArtwork()
        {
            if (!shown || IsDisposed || Disposing) return;
            string trigger = triggers.SelectedItem as string;
            bool visible = section == 0 && WindowState != FormWindowState.Minimized;
            SteamGame game = SteamGame.ForTrigger(trigger, draft);
            string key = visible && trigger != null ? trigger + "|" + game.Id + "|" + draft.DownloadArt : "";
            if (artKey == key) return;
            artKey = key;
            if (artRequest != null) artRequest.Cancel();
            preview.SetArtwork(visible ? game.Title : "", null);
            if (key.Length == 0) { preview.StopFlight(); return; }
            bool online = draft.DownloadArt;
            bool search = online && !missingTitles.Contains(trigger);
            CancellationTokenSource request = new CancellationTokenSource(); request.CancelAfter(35000); artRequest = request;
            CancellationToken token = request.Token; GameArtwork result = null;
            bool entered = false;
            try
            {
                await ArtGate.WaitAsync(token); entered = true;
                result = await Task.Run(delegate {
                    if (game.Id == 0)
                    {
                        SteamGame found = SteamGame.FromInstalledTitle(steamRoot, game.Title, token);
                        if (found == null && search) found = artworkStore.SearchTitle(game.Title, token);
                        if (found != null) game = found;
                    }
                    token.ThrowIfCancellationRequested(); return artworkStore.Load(game, online, token);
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
        private void SelectMode(ComboBox box, DisplayMode preferred)
        {
            int index = box.Items.IndexOf(preferred);
            if (index < 0) index = box.Items.IndexOf(current);
            box.SelectedIndex = index >= 0 ? index : (box.Items.Count > 0 ? 0 : -1);
        }
        private void LoadOverride()
        {
            string name = triggers.SelectedItem as string;
            loadingOverride = true;
            try
            {
                overrideBox.Items.Clear(); overrideBox.Items.Add("Use default Mog Mode");
                foreach (DisplayMode mode in gameBox.Items) overrideBox.Items.Add(mode);
                DisplayMode saved;
                if (name != null && draft.GameOverrides.TryGetValue(name, out saved))
                {
                    if (!overrideBox.Items.Contains(saved)) overrideBox.Items.Add(saved);
                    overrideBox.SelectedItem = saved;
                }
                else overrideBox.SelectedIndex = 0;
                overrideBox.Enabled = name != null && gameBox.Items.Count > 0;
                remove.Enabled = name != null;
            }
            finally { loadingOverride = false; }
            UpdateOverrideHint();
        }
        private void UpdateOverrideHint()
        {
            if (overrideHint == null) return;
            string name = triggers.SelectedItem as string;
            DisplayMode saved;
            if (name == null) overrideHint.Text = "Add or select a game to choose its mode.";
            else if (draft.GameOverrides.TryGetValue(name, out saved) && !gameBox.Items.Contains(saved))
                overrideHint.Text = "This saved mode is unavailable on the selected monitor.";
            else
            {
                DisplayMode mode = overrideBox.SelectedItem as DisplayMode ?? gameBox.SelectedItem as DisplayMode;
                overrideHint.Text = mode == null ? "Connect a monitor to choose a display mode." : name + "   ·   " + mode;
            }
        }
        private void SaveAndClose()
        {
            DisplayTarget target = monitorBox.SelectedItem as DisplayTarget;
            DisplayMode game = gameBox.SelectedItem as DisplayMode, desktop = desktopBox.SelectedItem as DisplayMode;
            if (target == null || game == null || desktop == null) return;
            try
            {
                IList<DisplayMode> supported = displays.GetModes(target.Id);
                if (!supported.Contains(game) || (!captured.Checked && !supported.Contains(desktop)))
                    throw new InvalidOperationException("The monitor's modes changed. Refresh the display and choose the modes again.");
                Settings candidate = draft.Copy();
                candidate.Triggers.Clear();
                foreach (string name in triggers.Items)
                {
                    candidate.Triggers.Add(name);
                    DisplayMode mode;
                    if (candidate.GameOverrides.TryGetValue(name, out mode) && !supported.Contains(mode))
                    {
                        ShowSection(1); triggers.SelectedItem = name;
                        throw new InvalidOperationException(name + " has an unavailable mode. Choose a supported mode or use the default.");
                    }
                }
                candidate.DisplayId = target.Id; candidate.GameMode = game; candidate.DesktopMode = desktop;
                candidate.RestoreCapturedMode = captured.Checked; candidate.DelaySeconds = (int)delay.Value;
                candidate.SteamVROnly = steamOnly.Checked; candidate.Autostart = autostart.Checked;
                candidate.StartMinimized = startMinimized.Checked; candidate.DebugLogging = logging.Checked;
                string error = save(candidate);
                if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Settings could not be saved", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { shown = false; if (artRequest != null) artRequest.Cancel(); }
            base.Dispose(disposing);
            if (disposing) { headingFont.Dispose(); brandFont.Dispose(); strongFont.Dispose(); smallFont.Dispose(); }
        }
    }
}
