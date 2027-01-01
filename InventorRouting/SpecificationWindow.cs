using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

// Makes the pipe specifications of a company from the standards that are saved on this computer.
internal sealed class SpecificationWindow : Form
{
    private sealed record Choice(string Standard, int Families)
    {
        public override string ToString() => Standard + (Families == 0 ? "   (not saved on this computer)" : Families == 1 ? "   (1 family)" : $"   ({Families:N0} families)");
    }
    private readonly Library library;
    private readonly Specifications specs;
    private readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Company specifications" };
    private readonly ComboBox source = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Start from" };
    private readonly Button create = Button("New"), delete = Button("Delete"), save = Button("Save"), close = Button("Close"), all = Button("Check all"), none = Button("Clear all");
    private readonly TextBox name = new() { Dock = DockStyle.Fill, MaxLength = 80, AccessibleName = "Name" }, words = new() { Dock = DockStyle.Fill, MaxLength = 80, AccessibleName = "Family name contains", PlaceholderText = "Optional, such as Class 150 or PN 16" };
    private readonly ComboBox type = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Part" };
    private readonly CheckedListBox standards = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, AccessibleName = "Standards" };
    private readonly Label status = new() { Dock = DockStyle.Fill, UseMnemonic = false, AutoEllipsis = true };
    private readonly Dictionary<string, SpecLine> lines = new();
    private string? opened;
    private bool filling, changed;

    private static Button Button(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 3, 6, 3), UseMnemonic = false };

    internal SpecificationWindow(Library library, Specifications specs)
    {
        (this.library, this.specs) = (library, specs);
        Text = "Pipe Specifications";
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(900, 560);
        MinimumSize = new Size(760, 460);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;
        static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 7, 3, 3), UseMnemonic = false };
        static FlowLayoutPanel Buttons(params Button[] buttons) { var p = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true }; p.Controls.AddRange(buttons); return p; }

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
        left.RowStyles.Add(new RowStyle());
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) left.RowStyles.Add(new RowStyle());
        left.Controls.AddRange(new Control[] { Caption("Company specifications"), list, Caption("Start a new one from"), source, Buttons(create, delete) });

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(8) };
        right.ColumnStyles.Add(new ColumnStyle());
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (label, control, grow) in new (string, Control, bool)[] { ("Name", name, false), ("Part", type, false), ("Standards", standards, true), ("", Buttons(all, none), false), ("Family name contains", words, false) })
        {
            right.RowStyles.Add(grow ? new RowStyle(SizeType.Percent, 100) : new RowStyle());
            right.Controls.Add(Caption(label));
            right.Controls.Add(control);
        }
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        right.Controls.Add(status);
        right.SetColumnSpan(status, 2);
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        split.Controls.Add(left);
        split.Controls.Add(right);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        actions.Controls.AddRange(new Control[] { close, save });
        Controls.Add(split);
        Controls.Add(actions);

        type.Items.AddRange(Rules.Types);
        type.SelectedIndex = 0;
        source.Items.Add("Empty");
        source.Items.AddRange(specs.All(library).Where(s => !s.Company).ToArray());
        source.SelectedIndex = source.Items.Count > 2 ? 2 : 0;
        list.SelectedIndexChanged += (_, _) => Safe.Run(this, () => { if (!filling && list.SelectedItem is PipeSpec s && s.Name != opened) { if (MayLeave()) Open(s, s.Name); else Select(opened); } });
        create.Click += (_, _) => Safe.Run(this, () => { if (MayLeave()) New(source.SelectedItem as PipeSpec); });
        delete.Click += (_, _) => Safe.Run(this, () => Delete());
        save.Click += (_, _) => Safe.Run(this, () => Save());
        close.Click += (_, _) => Close();
        name.TextChanged += (_, _) => Safe.Run(this, () => Changed());
        type.SelectedIndexChanged += (_, _) => Safe.Run(this, () => ShowType());
        words.TextChanged += (_, _) => Safe.Run(this, () => Keep());
        // The box is checked only after this event.
        standards.ItemCheck += (_, e) => Safe.Run(this, () => { if (!filling) Keep(e.Index, e.NewValue == CheckState.Checked); });
        all.Click += (_, _) => Safe.Run(this, () => Every(true));
        none.Click += (_, _) => Safe.Run(this, () => Every(false));
        FormClosing += (_, e) => Safe.Run(this, () => { if (!MayLeave()) e.Cancel = true; });
        Reload(null);
    }

    private void Reload(string? keep)
    {
        filling = true;
        list.Items.Clear();
        list.Items.AddRange(specs.Company.ToArray());
        filling = false;
        var first = specs.Company.FirstOrDefault(s => s.Name == keep) ?? specs.Company.FirstOrDefault();
        if (first != null) { Select(first.Name); Open(first, first.Name); }
        else New(source.SelectedItem as PipeSpec);
    }
    private void Select(string? wanted)
    {
        filling = true;
        list.SelectedIndex = wanted == null ? -1 : list.Items.Cast<PipeSpec>().ToList().FindIndex(s => s.Name == wanted);
        filling = false;
    }

    // A new one starts with every standard of one body, so that the user only removes what the company does not use.
    private void New(PipeSpec? from)
    {
        var filled = Rules.Types.Select(t => new SpecLine(t, from == null ? Array.Empty<string>() : library.Families.Where(f => f.Type == t && from.Allows(f)).Select(f => f.Exact).Distinct().ToArray())).ToArray();
        string title = from == null ? "Company specification" : "Company " + (from.Body == PipeSpec.Table ? "EN DIN" : from.Body), free = title;
        for (int i = 2; specs.Find(free) != null; i++) free = $"{title} {i}";
        Select(null);
        Open(new PipeSpec(free, "", filled), null);
        name.Focus();
        name.SelectAll();
    }

    private void Open(PipeSpec spec, string? saved)
    {
        opened = saved;
        lines.Clear();
        foreach (string t in Rules.Types) lines[t] = spec.Lines.FirstOrDefault(l => l.Type == t) ?? new SpecLine(t, Array.Empty<string>());
        filling = true;
        name.Text = spec.Name;
        // Routes remember the name, so a saved name stays as it is.
        name.ReadOnly = saved != null;
        filling = false;
        changed = false;
        delete.Enabled = saved != null;
        ShowType();
    }

    private string Type => (string)type.SelectedItem!;
    private void ShowType()
    {
        filling = true;
        var line = lines[Type];
        var found = library.Families.Where(f => f.Type == Type).GroupBy(f => f.Exact).Select(g => new Choice(g.Key, g.Count())).ToList();
        found.AddRange(line.Standards.Where(s => found.All(c => c.Standard != s)).Select(s => new Choice(s, 0)).ToArray());
        standards.Items.Clear();
        foreach (var choice in found.OrderBy(c => c.Standard, StringComparer.CurrentCultureIgnoreCase)) standards.Items.Add(choice, line.Standards.Contains(choice.Standard));
        words.Text = line.Words;
        filling = false;
        Describe();
    }

    private void Keep(int index = -1, bool on = false)
    {
        if (filling) return;
        lines[Type] = new SpecLine(Type, standards.Items.Cast<Choice>().Where((_, i) => i == index ? on : standards.GetItemChecked(i)).Select(c => c.Standard).ToArray(), words.Text.Trim());
        Changed();
    }
    private void Every(bool on)
    {
        filling = true;
        for (int i = 0; i < standards.Items.Count; i++) standards.SetItemChecked(i, on);
        filling = false;
        Keep();
    }
    private void Changed()
    {
        if (filling) return;
        changed = true;
        Describe();
    }

    private PipeSpec Current => new(name.Text.Trim(), "", lines.Values.ToArray());
    private void Describe()
    {
        var spec = Current;
        var counts = Rules.Types.Select(t => $"{t} {library.Families.Count(f => f.Type == t && f.Ready && spec.Allows(f)):N0}");
        status.Text = "Usable families in this specification: " + string.Join("  ·  ", counts) + "\nA part with 0 stays fabricated on Finish.";
        save.Enabled = changed || opened == null;
    }

    private bool Save()
    {
        try { specs.Save(Current, opened); }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException) { MessageBox.Show(this, ex.Message, Text); return false; }
        changed = false;
        Reload(Current.Name);
        return true;
    }

    // Routes keep the name only, so the user hears what deleting does to them.
    private void Delete()
    {
        if (opened == null || specs.Company.FirstOrDefault(s => s.Name == opened) is not PipeSpec spec) return;
        if (MessageBox.Show(this, $"Delete {opened}? Fittings in routes that use it then stay fabricated.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        specs.Delete(spec);
        changed = false;
        Reload(null);
    }

    private bool MayLeave()
    {
        if (!changed) return true;
        var answer = MessageBox.Show(this, $"Save the changes to {name.Text.Trim()}?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return answer == DialogResult.No || answer == DialogResult.Yes && Save();
    }
}
