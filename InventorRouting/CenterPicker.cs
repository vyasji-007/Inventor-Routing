using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using App = Inventor.Application;

namespace Routing;

// Lists saved Content Center sizes that fit the connected end, or every saved size. It reads the saved list only.
internal sealed class CenterPicker : Form
{
    private const int Limit = 2000;
    private sealed record Line(Family Family, FittingSize Size, bool Turned, bool Fits, string Warning, string Values)
    {
        private readonly string text = Describe(Family, Size, Warning, Values);
        private static string Describe(Family family, FittingSize size, string warning, string values)
        {
            static string N(double? v) => v?.ToString("0.###") ?? "";
            string two = size.DN2 != null || size.OD2 != null ? $" × {(size.DN2 != null ? "DN " + size.DN2 : "OD " + N(size.OD2))}" : "";
            // Without recognised columns, the table's own values tell the sizes apart.
            string main = size.DN != null ? "DN " + size.DN : size.OD != null ? "OD " + N(size.OD) : values;
            return main + two + (size.Wall != null ? $"  ·  Wall {N(size.Wall)}" : "") + (size.Schedule.Length > 0 ? "  ·  Sch " + size.Schedule : "") +
                $"  ·  {family.Exact}  ·  {family.Name}" + (warning.Length > 0 ? "  ·  ⚠ " + warning : "");
        }
        public override string ToString() => text;
    }
    private readonly Library library;
    private readonly string type;
    private readonly string? family;
    private readonly double? pipe;
    private readonly List<Line> lines = new();
    private bool complete, filling;
    private readonly ComboBox standard = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, AccessibleName = "Standard" };
    private readonly TextBox search = new() { Width = 150, AccessibleName = "Search", PlaceholderText = "Search" };
    private readonly CheckBox every = new() { Text = "Show every saved size", AutoSize = true, Margin = new Padding(8, 5, 3, 3) };
    private readonly Label caption = new() { Dock = DockStyle.Top, AutoSize = false, Height = 34, Padding = new Padding(4, 8, 4, 4), UseMnemonic = false };
    private readonly Label warning = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 44, Padding = new Padding(4), UseMnemonic = false, AutoEllipsis = true, ForeColor = Color.Firebrick, AccessibleName = "Warning" };
    private readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "Sizes" };
    private readonly Button place = new() { Text = "Use this size", AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
    internal (Family Family, string Row)? Selected => list.SelectedItem is Line line ? (line.Family, line.Size.Id) : null;
    // What differs from the user's list, for the Route window.
    internal string Warning => (list.SelectedItem as Line)?.Warning ?? "";
    internal int Count => lines.Count(l => l.Fits);

    internal CenterPicker(Library library, string type, double od, Joint? joint, string? family = null, PipeSpec? spec = null)
    {
        (this.library, this.type, this.family) = (library, type, family);
        Text = "Content Center — " + type + (spec == null || type == Rules.OtherType ? "" : " — " + spec.Name);
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(760, 460);
        MinimumSize = new Size(560, 340);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;
        // At a flange face the pipe size comes from the flange, not from the face.
        pipe = joint == null ? od : joint.PipeOD;
        Read(f => family != null ? f.Id == family : f.Ready && f.Type == type && (f.Other || spec?.Allows(f) != false));
        complete = family != null;
        every.Visible = family == null && type != Rules.OtherType;
        every.CheckedChanged += (_, _) => Safe.Run(this, () =>
        {
            if (!complete) Read(f => !f.Ready && f.Type == type && spec?.Allows(f) != false);
            complete = true;
            Standards();
            Fill();
        });
        standard.SelectedIndexChanged += (_, _) => Safe.Run(this, () => { if (!filling) Fill(); });
        search.TextChanged += (_, _) => Safe.Run(this, () => Fill());
        list.SelectedIndexChanged += (_, _) => Safe.Run(this, () => { place.Enabled = list.SelectedIndex >= 0; warning.Text = Warning.Length > 0 ? "Warning: " + Warning : ""; });
        list.DoubleClick += (_, _) => Safe.Run(this, () => place.PerformClick());
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.AddRange(new Control[] { cancel, place });
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        filters.Controls.AddRange(new Control[] { standard, search, every });
        Controls.AddRange(new Control[] { list, filters, caption, warning, actions });
        AcceptButton = place;
        CancelButton = cancel;
        Standards();
        Fill();
    }

    private void Read(Func<Family, bool> wanted)
    {
        int[] dns = pipe is double p ? Sizes.All.Where(s => Sizes.Fits(s.DN, p)).Select(s => s.DN).ToArray() : Array.Empty<int>();
        foreach (var f in library.Families.Where(wanted))
        {
            SizeTable table;
            try { table = library.Table(f); }
            catch (IOException) { continue; }
            foreach (var (row, size) in table.Rows.Zip(Columns.Read(table, f.Map, f.Type)))
            {
                bool first = pipe is double a && size.OD is double x && Math.Abs(a - x) <= .06, second = pipe is double b && size.OD2 is double y && Math.Abs(b - y) <= .06;
                bool gasket = f.Type == "Gasket" && size.OD == null && size.DN is int n && dns.Contains(n);
                bool fits = family != null || f.Ready && (pipe == null || f.Other || first || second || gasket);
                var notes = new[] { f.Warning, Rules.SizeWarning(table, row) ?? "", fits ? "" : size.OD == null ? "OD is not known" : "OD does not fit" };
                lines.Add(new Line(f, size, !first && second, fits, string.Join("; ", notes.Where(w => w.Length > 0)), string.Join(" / ", row.Values.Where(v => v.Length > 0).Take(3))));
            }
        }
    }

    private IEnumerable<Line> Listed => lines.Where(l => l.Fits || every.Checked);
    private void Standards()
    {
        filling = true;
        string? keep = standard.SelectedItem as string;
        standard.Items.Clear();
        standard.Items.Add("All standards");
        standard.Items.AddRange(Listed.Select(l => l.Family.Exact).Distinct().OrderBy(s => s).ToArray());
        standard.SelectedIndex = Math.Max(0, keep == null ? 0 : standard.Items.IndexOf(keep));
        filling = false;
    }

    private void Fill()
    {
        string[] words = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = Listed.Where(l => (standard.SelectedIndex == 0 || l.Family.Exact == (string)standard.SelectedItem!) && words.All(w => l.ToString().Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(l => !l.Fits).ThenBy(l => l.Turned).ThenBy(l => l.Warning.Length > 0).ThenBy(l => l.Family.Standard).ThenBy(l => l.Size.DN2).ToArray();
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange(found.Take(Limit).ToArray());
        list.EndUpdate();
        caption.Text = found.Length > Limit ? $"First {Limit:N0} of {found.Length:N0} sizes. Use Search to find others." : family != null ? "All sizes of this family" : type == Rules.OtherType ? "Other parts that you added in Routing Library" :
            every.Checked ? "Every saved size. Sizes that fit come first." : Count > 0 ? $"Saved sizes that fit OD {pipe:0.###} mm" : "No saved size fits this end. Check Show every saved size to choose one anyway.";
        if (list.Items.Count > 0) list.SelectedIndex = 0; else { place.Enabled = false; warning.Text = ""; }
    }

    // Inventor returns the existing file when this member was already created.
    internal static CatalogMember Retrieve(App app, string familyId, string rowId, Dictionary<string, Inventor.ContentFamily>? opened = null)
    {
        if (opened == null || !opened.TryGetValue(familyId, out var family))
        {
            family = app.ContentCenter.GetContentObject(familyId) as Inventor.ContentFamily ??
                throw new InvalidOperationException("This family is not in the Content Center of the active project.");
            opened?.Add(familyId, family);
        }
        // Asking for the row directly avoids reading a long size table.
        Inventor.ContentTableRow? row = null;
        try { row = app.ContentCenter.GetContentObject(rowId) as Inventor.ContentTableRow; }
        catch (System.Runtime.InteropServices.COMException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        if (row != null && row.ContentIdentifier != rowId) row = null;
        if (row == null)
            foreach (Inventor.ContentTableRow r in family.TableRows)
                if (r.ContentIdentifier == rowId) { row = r; break; }
        if (row == null || row.IsSuppressed) throw new InvalidOperationException("This size changed in Content Center. Click Update Content Center.");
        string file = family.CreateMember(row, out var failure, out string message, Inventor.ContentMemberRefreshEnum.kDoNotRefreshOutOfDateParts, false);
        if (failure != Inventor.MemberManagerErrorsEnum.kMemberManagerNoError || string.IsNullOrEmpty(file))
            throw new InvalidOperationException($"Content Center could not create this part ({failure}). {message}");
        CadPath.Existing(file, ".ipt");
        var document = app.Documents.Open(file, false);
        try
        {
            if (document is not Inventor.PartDocument part || !string.Equals(document.FullFileName, file, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Inventor opened a different part. Check the project library folders.");
            return new CatalogMember(file, part.ComponentDefinition, false, familyId, rowId);
        }
        finally { document.ReleaseReference(); }
    }
}
