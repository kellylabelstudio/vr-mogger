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
        private readonly Label resolutionCaption;
        private readonly Panel resolutionField, rateField;
        private readonly bool inherit;
        private bool filling, available = true;
        private readonly Dictionary<string,List<DisplayMode>> rates = new Dictionary<string,List<DisplayMode>>();
        private List<DisplayMode> modes = new List<DisplayMode>();
        internal IList<DisplayMode> Modes { get { return modes.AsReadOnly(); } }
        internal DisplayMode SelectedMode { get { return rate.SelectedItem as DisplayMode; } }
        internal event Action Changed, Edited;

        internal ModePicker(string name, bool allowDefault)
        {
            Name = name; inherit = allowDefault; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Margin = Padding.Empty;
            ColumnCount = 2; RowCount = 2;
            RowStyles.Add(new RowStyle(SizeType.AutoSize)); RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));
            resolution = Box(name + " resolution"); rate = Box(name + " refresh rate");
            rate.FormattingEnabled = true;
            rate.Format += delegate(object sender,ListControlConvertEventArgs e) {
                DisplayMode mode = e.ListItem as DisplayMode; e.Value = mode == null ? "Auto" : mode.Refresh > 1 ? mode.Refresh + " Hz" : "Default Hz";
            };
            resolutionCaption = Caption("Resolution",0);
            Controls.Add(resolutionCaption,0,0); Controls.Add(Caption("Refresh rate",12),1,0);
            resolutionField = StudioChoice.Field(resolution);
            rateField = StudioChoice.Field(rate);
            rateField.Margin = new Padding(12,0,0,0);
            Controls.Add(resolutionField,0,1); Controls.Add(rateField,1,1);
            resolution.SelectedIndexChanged += delegate {
                if (filling) return;
                FillRates(SelectedMode); NotifyChange();
            };
            rate.SelectedIndexChanged += delegate { if (!filling) NotifyChange(); };
            resolution.SelectionChangeCommitted += EditedByUser; rate.SelectionChangeCommitted += EditedByUser;
        }
        public override Size GetPreferredSize(Size proposed)
        {
            Size preferred = base.GetPreferredSize(proposed);
            if (rateField == null) return preferred;
            // During nested table measurement WinForms can propose a one-pixel width and
            // count the caption once per word or letter. Both captions occupy one row.
            int labelHeight = resolutionCaption.GetPreferredSize(Size.Empty).Height + resolutionCaption.Margin.Vertical;
            int fieldsHeight = Math.Max(resolutionField.Height,rateField.Height);
            return new Size(preferred.Width,labelHeight + fieldsHeight);
        }

        internal static Label Caption(string title,int indent)
        { return new Label { Text = title, AutoSize = true, Tag = "muted", Margin = new Padding(indent,0,0,6) }; }
        private static ComboBox Box(string label)
        {
            return new StudioChoice { Name = label, AccessibleName = label, Dock = DockStyle.Top, Margin = Padding.Empty,
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, IntegralHeight = false, DropDownHeight = 250 };
        }
        private void EditedByUser(object sender,EventArgs e) { if (Edited != null) Edited(); }
        private void NotifyChange() { if (Changed != null) Changed(); }
        private static string SizeText(DisplayMode mode) { return mode.Width + " × " + mode.Height; }
        internal void SetAvailable(bool enabled)
        {
            available = enabled;
            resolution.Enabled = enabled;
            rate.Enabled = enabled && rate.SelectedItem is DisplayMode;
        }

        internal void SetModes(IEnumerable<DisplayMode> supported, DisplayMode preferred)
        {
            modes = supported.Distinct().ToList();
            rates.Clear();
            filling = true; resolution.BeginUpdate();
            try
            {
                resolution.Items.Clear();
                if (inherit) resolution.Items.Add("Use default");
                foreach (DisplayMode mode in modes)
                {
                    string key = SizeText(mode);
                    List<DisplayMode> group;
                    if (!rates.TryGetValue(key,out group))
                    {
                        group = new List<DisplayMode>(); rates.Add(key,group);
                        resolution.Items.Add(key);
                    }
                    group.Add(mode);
                }
                foreach (List<DisplayMode> group in rates.Values)
                    group.Sort((a,b) => a.Refresh.CompareTo(b.Refresh));
                int index = preferred == null ? -1 : resolution.Items.IndexOf(SizeText(preferred));
                resolution.SelectedIndex = index >= 0 ? index : (resolution.Items.Count == 0 ? -1 : 0);
            }
            finally { resolution.EndUpdate(); filling = false; }
            FillRates(preferred); NotifyChange();
        }

        // A resolution change only visits the driver's rates for that size.
        private void FillRates(DisplayMode previous)
        {
            filling = true; rate.BeginUpdate();
            try
            {
                string size = resolution.SelectedItem as string;
                rate.Items.Clear();
                List<DisplayMode> group;
                int selected = 0;
                if (size != null && rates.TryGetValue(size,out group))
                    foreach (DisplayMode mode in group)
                    {
                        int index = rate.Items.Add(mode);
                        if (previous != null && previous.Refresh == mode.Refresh) selected = index;
                    }
                bool hasRates = rate.Items.Count > 0;
                if (!hasRates && inherit) rate.Items.Add("Auto");
                rate.SelectedIndex = rate.Items.Count == 0 ? -1 : selected;
                rate.Enabled = hasRates && available;
            }
            finally { rate.EndUpdate(); filling = false; }
        }
    }
}
