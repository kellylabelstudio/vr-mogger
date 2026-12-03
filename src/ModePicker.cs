using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VRMogger
{
    internal sealed class ModePicker : TableLayoutPanel
    {
        private readonly ComboBox resolution, rate;
        private readonly bool inherit;
        private bool filling;
        private List<DisplayMode> modes = new List<DisplayMode>();
        internal IList<DisplayMode> Modes { get { return modes.AsReadOnly(); } }
        internal DisplayMode SelectedMode { get { return rate.SelectedItem as DisplayMode; } }
        internal event Action Changed, Edited;

        internal ModePicker(string name, bool allowDefault)
        {
            Name = name; inherit = allowDefault; AutoSize = true; Margin = Padding.Empty;
            ColumnCount = 2; RowCount = 2;
            RowStyles.Add(new RowStyle(SizeType.AutoSize)); RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,63));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,37));
            resolution = Box(name + " resolution"); rate = Box(name + " refresh rate");
            rate.Margin = new Padding(6,0,0,0); rate.FormattingEnabled = true;
            rate.Format += delegate(object sender,ListControlConvertEventArgs e) {
                DisplayMode mode = e.ListItem as DisplayMode; e.Value = mode == null ? "Auto" : mode.Refresh > 1 ? mode.Refresh + " Hz" : "Default Hz";
            };
            Controls.Add(Caption("Resolution",0),0,0); Controls.Add(Caption("Refresh rate",6),1,0);
            Controls.Add(resolution,0,1); Controls.Add(rate,1,1);
            resolution.SelectedIndexChanged += delegate {
                if (filling) return;
                FillRates(SelectedMode); NotifyChange();
            };
            rate.SelectedIndexChanged += delegate { if (!filling) NotifyChange(); };
            resolution.SelectionChangeCommitted += EditedByUser; rate.SelectionChangeCommitted += EditedByUser;
        }
        private static Label Caption(string title,int indent)
        { return new Label { Text = title, AutoSize = true, Tag = "muted", Margin = new Padding(indent,0,0,3) }; }
        private static ComboBox Box(string label)
        {
            return new StudioChoice { Name = label, AccessibleName = label, Dock = DockStyle.Top, Margin = Padding.Empty,
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, IntegralHeight = false, DropDownHeight = 250 };
        }
        private void EditedByUser(object sender,EventArgs e) { if (Edited != null) Edited(); }
        private void NotifyChange() { if (Changed != null) Changed(); }
        private static string SizeText(DisplayMode mode) { return mode.Width + " × " + mode.Height; }
        internal void SetModes(IEnumerable<DisplayMode> supported, DisplayMode preferred)
        {
            modes = supported.Distinct().ToList();
            filling = true;
            try
            {
                resolution.Items.Clear();
                if (inherit) resolution.Items.Add("Use default");
                foreach (string size in modes.Select(SizeText).Distinct()) resolution.Items.Add(size);
                int index = preferred == null ? -1 : resolution.Items.IndexOf(SizeText(preferred));
                resolution.SelectedIndex = index >= 0 ? index : (resolution.Items.Count == 0 ? -1 : 0);
            }
            finally { filling = false; }
            FillRates(preferred); NotifyChange();
        }
        private void FillRates(DisplayMode previous)
        {
            filling = true;
            try
            {
                string size = resolution.SelectedItem as string;
                rate.Items.Clear();
                foreach (DisplayMode mode in modes.Where(m => SizeText(m) == size).OrderBy(m => m.Refresh))
                    rate.Items.Add(mode);
                DisplayMode preferred = previous == null ? null : rate.Items.Cast<DisplayMode>().FirstOrDefault(m => m.Refresh == previous.Refresh);
                rate.SelectedIndex = preferred != null ? rate.Items.IndexOf(preferred) : (rate.Items.Count == 0 ? -1 : 0);
                bool hasRates = rate.Items.Count > 0;
                if (!hasRates && inherit) { rate.Items.Add("Auto"); rate.SelectedIndex = 0; }
                rate.Enabled = hasRates;
            }
            finally { filling = false; }
        }
    }
}
