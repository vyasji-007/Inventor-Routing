using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

// Shows what is saved and lets the user correct the type or columns of a family. It reads Content Center only to include a family that was left out.
internal sealed class LibraryWindow : Form
{
    private const string All = "All", None = "(none)";
    private readonly Library library;
    private readonly ComboBox type = Box(), standard = Box(), editType = Box();
    private readonly CheckBox attention = new() { Text = "Only with a warning", AutoSize = true, Margin = new Padding(12, 6, 3, 3) };
    private readonly CheckBox leftOut = new() { AutoSize = true, Margin = new Padding(12, 6, 3, 3), AccessibleName = "Left out" };
    // Other parts have a list of their own, so that they never mix with the fittings.
    private readonly CheckBox others = new() { AutoSize = true, Margin = new Padding(12, 6, 3, 3), AccessibleName = "Other parts" };
    private readonly Button include = new() { Text = "Include selected", AutoSize = true }, includeAll = new() { Text = "Include all shown", AutoSize = true }, exclude = new() { Text = "Leave out", AutoSize = true };
    private readonly Action<IWin32Window, IReadOnlyList<Family>>? reader;
    private readonly DataGridView families = Grid(), sizes = Grid();
    private readonly Label title = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 6, 3, 6) };
    private readonly (string Label, ComboBox Box)[] columns = new[] { "DN", "Second DN", "Pipe OD", "Second OD", "Wall", "Schedule" }.Select(n => (n, Box())).ToArray();
    private readonly Button save = new() { Text = "Save correction", AutoSize = true, Enabled = false };
    private readonly SplitContainer split = new() { Dock = DockStyle.Fill, FixedPanel = FixedPanel.None };
    private readonly Label summary = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 78, Padding = new Padding(12, 8, 12, 4), UseMnemonic = false };
    private readonly string notice;
    private bool filling;
    private Family? current;
    private SizeTable? table;

    private static ComboBox Box() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private static DataGridView Grid() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.Fixed3D,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
    };

    internal LibraryWindow(Library library, string notice = "", Action<IWin32Window, IReadOnlyList<Family>>? reader = null)
    {
        this.library = library;
        this.reader = reader;
        Text = "Routing Library";
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new System.Drawing.Size(1120, 640);
        MinimumSize = new System.Drawing.Size(900, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 6, 8, 2), WrapContents = true };
        Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 7, 0, 3) };
        top.Controls.AddRange(new Control[] { Caption("Type"), type, Caption("Standard"), standard, attention, leftOut, others, include, includeAll, exclude });
        this.notice = notice;

        families.Columns.Add("Status", "Status");
        families.Columns.Add("Type", "Type");
        families.Columns.Add("Standard", "Standard");
        families.Columns.Add("Family", "Family");
        families.Columns.Add("Sizes", "Sizes");
        families.Columns.Add("Warning", "Warning");
        families.MultiSelect = true;
        foreach (var (column, weight) in families.Columns.Cast<DataGridViewColumn>().Zip(new[] { 70, 50, 75, 150, 35, 150 }, (c, w) => (c, w))) column.FillWeight = weight;
        split.Panel1.Controls.Add(families);

        var editor = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(4) };
        editor.Controls.Add(title, 0, 0);
        editor.SetColumnSpan(title, 4);
        int cell = 4;
        foreach (var (label, box) in new[] { ("Type", editType) }.Concat(columns))
        {
            editor.Controls.Add(Caption(label), cell % 4, cell / 4);
            editor.Controls.Add(box, cell % 4 + 1, cell / 4);
            box.AccessibleName = label;
            cell += 2;
        }
        editor.Controls.Add(save, 3, cell / 4);
        foreach (string heading in new[] { "DN", "OD", "Second DN", "Second OD", "Wall", "Schedule" }) sizes.Columns.Add(heading, heading);
        split.Panel2.Controls.Add(sizes);
        split.Panel2.Controls.Add(editor);
        Controls.Add(split);
        Controls.Add(top);
        Controls.Add(summary);

        type.Items.Add(All);
        type.Items.AddRange(Rules.Types);
        standard.Items.Add(All);
        standard.Items.AddRange(library.Families.Concat(library.LeftOut).Concat(library.OtherParts).Select(f => f.Exact).Distinct().OrderBy(s => s).ToArray());
        standard.DropDownWidth = 320;
        type.SelectedIndex = standard.SelectedIndex = 0;
        type.SelectedIndexChanged += (_, _) => Safe.Run(this, () => Fill());
        standard.SelectedIndexChanged += (_, _) => Safe.Run(this, () => Fill());
        attention.CheckedChanged += (_, _) => Safe.Run(this, () => Fill());
        leftOut.CheckedChanged += (_, _) => Safe.Run(this, () => { if (leftOut.Checked) others.Checked = false; Fill(); });
        others.CheckedChanged += (_, _) => Safe.Run(this, () => { if (others.Checked) leftOut.Checked = false; Fill(); });
        include.Click += (_, _) => Safe.Run(this, () => Include(families.SelectedRows.Cast<DataGridViewRow>()));
        includeAll.Click += (_, _) => Safe.Run(this, () => Include(families.Rows.Cast<DataGridViewRow>()));
        exclude.Click += (_, _) => Safe.Run(this, () => { if (current != null) Try(() => library.Exclude(current)); });
        // After an update the user first sees what is missing when nothing else was saved.
        leftOut.Checked = library.Families.Count == 0 && library.LeftOut.Count > 0;
        // The selection can change before the current row does. Then this opens the row that was clicked.
        families.CurrentCellChanged += (_, _) => Safe.Run(this, () => { if (!filling && families.CurrentRow?.Tag is Family f && !ReferenceEquals(f, current)) Open(f); });
        families.SelectionChanged += (_, _) => Safe.Run(this, () => { if (!filling) Open(families.CurrentRow?.Tag as Family); });
        editType.SelectedIndexChanged += (_, _) => Safe.Run(this, () => Changed(true));
        foreach (var (_, box) in columns) box.SelectedIndexChanged += (_, _) => Safe.Run(this, () => Changed(false));
        save.Click += (_, _) => Safe.Run(this, () => SaveCorrection());
        Load += (_, _) => Safe.Run(this, () => { split.SplitterDistance = split.Width * 52 / 100; Fill(); });
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        Fill();
    }

    private void Include(IEnumerable<DataGridViewRow> rows)
    {
        // Only the five kinds may enter the library. The user says which one it is when the name does not.
        var chosen = rows.Select(r => (Family)r.Tag!).Select(f => (f.Type.Length == 0 || f.Other) && f == current && Type.Length > 0 ? f with { Type = Type } : f).Where(f => f.Type.Length > 0 && (!f.Other || f.Table.Length == 0)).ToArray();
        if (reader == null) return;
        if (chosen.Length == 0 && others.Checked) { MessageBox.Show(this, "These parts are already added.", Text); return; }
        if (chosen.Length == 0) { MessageBox.Show(this, "First choose under Type whether this part is an elbow, tee, reducer, flange or gasket.", Text); return; }
        Try(() =>
        {
            reader(this, chosen);
            if (library.LeftOut.Count == 0) leftOut.Checked = false;
            if (library.Failures > 0) MessageBox.Show(this, $"{library.Failures} families could not be read and were not added.", Text);
        });
    }

    private string Summary()
    {
        var fittings = library.Families.Where(f => !f.Other).ToArray();
        var bodies = fittings.GroupBy(f => Rules.Body(f.Exact, f.Library)).OrderByDescending(g => g.Count()).Select(g => $"{(g.Key.Length > 0 ? g.Key : "other")} {g.Count():N0}");
        int added = library.Families.Count - fittings.Length;
        int warned = fittings.Count(f => f.Ready && f.Warnings.Length > 0);
        int check = fittings.Count(f => !f.Ready);
        return $"{fittings.Length:N0} families of fittings with {fittings.Sum(f => f.Sizes):N0} sizes are saved on this computer, {library.Updated:g}." +
            (library.LeftOut.Count > 0 ? $" {library.LeftOut.Count:N0} left out. Check Left out to see why, or to include them." : "") +
            (warned > 0 ? $" {warned:N0} have a warning and can still be used." : "") +
            (check > 0 ? $" {check:N0} need a type or columns." : "") +
            (added > 0 ? $" {added:N0} other parts added." : "") +
            (fittings.Length > 0 ? "\nFamilies by standard: " + string.Join(", ", bodies) + "." : "") + (notice.Length > 0 ? "\n" + notice : "");
    }

    private void Fill()
    {
        summary.Text = Summary();
        bool left = leftOut.Checked, other = others.Checked;
        others.Text = $"Other parts ({library.OtherParts.Count:N0})";
        others.Enabled = library.OtherParts.Count > 0;
        type.Enabled = !other;
        include.Text = other ? "Add selected" : "Include selected";
        includeAll.Text = other ? "Add all shown" : "Include all shown";
        leftOut.Text = $"Left out ({library.LeftOut.Count:N0})";
        attention.Enabled = !left && !other;
        include.Visible = includeAll.Visible = left || other;
        exclude.Visible = !left;
        families.Columns[4].HeaderText = left ? "Reason" : "Sizes";
        families.Columns[4].FillWeight = left ? 220 : 40;
        families.Columns[0].Visible = !left;
        families.Columns[5].Visible = !left && !other;
        string? keep = current?.Id;
        filling = true;
        families.Rows.Clear();
        foreach (var f in (other ? library.OtherParts : left ? library.LeftOut : library.Families.Where(f => !f.Other)).Where(f => (other || type.SelectedIndex == 0 || f.Type == (string)type.SelectedItem!) &&
            (standard.SelectedIndex == 0 || f.Exact == (string)standard.SelectedItem!) && (left || other || !attention.Checked || !f.Ready || f.Warnings.Length > 0)))
        {
            int i = families.Rows.Add(f.Status, f.Type, f.Exact, f.Name, left ? f.Reason : f.Sizes, f.Warnings);
            families.Rows[i].Tag = f;
            families.Rows[i].Cells[3].ToolTipText = f.Library + "\n" + f.Folder;
            families.Rows[i].Cells[5].ToolTipText = f.Warnings;
            if (!left && !other && !f.Ready) families.Rows[i].DefaultCellStyle.BackColor = Color.LightGoldenrodYellow;
            else if (!left && !other && f.Warnings.Length > 0) families.Rows[i].DefaultCellStyle.BackColor = Color.Moccasin;
        }
        var row = families.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => ((Family)r.Tag!).Id == keep) ?? families.Rows.Cast<DataGridViewRow>().FirstOrDefault();
        if (row != null) families.CurrentCell = row.Cells[1];
        includeAll.Enabled = include.Enabled = row != null;
        filling = false;
        Open(row?.Tag as Family);
    }

    private void Open(Family? family)
    {
        current = family;
        table = null;
        filling = true;
        try
        {
            title.Text = family == null ? "No family in this list." : family.Name + (family.Warnings.Length > 0 ? "\nWarning: " + family.Warnings : "");
            editType.Items.Clear();
            foreach (var (_, box) in columns) box.Items.Clear();
            if (family == null) return;
            if (family.Table.Length == 0)
            {
                title.Text = family.Other ? family.Name + "\nNot added. If it is a fitting, choose its type before you add it." : $"{family.Name}\nLeft out, because {family.Reason}.";
                if (family.Other) { editType.Items.AddRange(Rules.Types); return; }
                if (family.Type.Length == 0) { title.Text += " To add it, choose its type first."; editType.Items.AddRange(Rules.Types); }
                return;
            }
            if (family.Other) title.Text += "\nAdded. Use Other Content Center part in the Routing window to place it.";
            try { table = library.Table(family); }
            catch (Exception ex) { title.Text = ex.Message; return; }
            editType.Items.AddRange(Rules.Types);
            editType.SelectedItem = family.Type;
            var map = family.Map;
            foreach (var ((_, box), key) in columns.Zip(new[] { map.DN, map.DN2, map.OD, map.OD2, map.Wall, map.Schedule }, (c, k) => (c, k)))
            {
                box.Items.Add(None);
                box.Items.AddRange(table.Columns);
                box.SelectedItem = table.Columns.FirstOrDefault(c => c.Key == key) ?? (object)None;
                box.DropDownWidth = 320;
            }
        }
        finally
        {
            filling = false;
            save.Enabled = false;
            Preview();
        }
    }

    private string Type => editType.SelectedItem as string ?? "";
    private ColumnMap Map()
    {
        var keys = columns.Select(c => (c.Box.SelectedItem as Column)?.Key ?? "").ToArray();
        return new ColumnMap(keys[0], keys[1], keys[2], keys[3], keys[4], keys[5]);
    }

    private void Changed(bool newType)
    {
        if (filling || table == null) return;
        if (newType && !Columns.Complete(Map(), Type, current!.Name))
        {
            filling = true;
            var map = Columns.Guess(table, Type);
            foreach (var ((_, box), key) in columns.Zip(new[] { map.DN, map.DN2, map.OD, map.OD2, map.Wall, map.Schedule }, (c, k) => (c, k)))
                box.SelectedItem = table.Columns.FirstOrDefault(c => c.Key == key) ?? (object)None;
            filling = false;
        }
        save.Enabled = Type.Length > 0;
        Preview();
    }

    private void Preview()
    {
        sizes.Rows.Clear();
        if (table == null) return;
        static string Text(double? v) => v?.ToString("0.###") ?? "";
        foreach (var s in Columns.Read(table, Map(), Type).Take(2000))
            sizes.Rows.Add(s.DN?.ToString() ?? "", Text(s.OD), s.DN2?.ToString() ?? "", Text(s.OD2), Text(s.Wall), s.Schedule);
        bool two = Type is "Reducer" or "Tee";
        sizes.Columns[2].Visible = sizes.Columns[3].Visible = two;
    }

    private void SaveCorrection()
    {
        if (current == null || Type.Length == 0) return;
        try
        {
            current = library.Correct(current, Type, Map());
            Fill();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
    }
}
