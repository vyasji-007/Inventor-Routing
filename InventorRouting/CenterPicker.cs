using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using App = Inventor.Application;

namespace Routing;

// Lists saved Content Center sizes that fit the connected end. It reads the saved list only.
internal sealed class CenterPicker : Form
{
    private sealed record Line(Family Family, FittingSize Size, bool Turned)
    {
        public override string ToString()
        {
            static string N(double? v) => v?.ToString("0.###") ?? "";
            string two = Size.DN2 != null || Size.OD2 != null ? $" × {(Size.DN2 != null ? "DN " + Size.DN2 : "OD " + N(Size.OD2))}" : "";
            return $"{(Size.DN != null ? "DN " + Size.DN : "OD " + N(Size.OD))}{two}" + (Size.Wall != null ? $"  ·  Wall {N(Size.Wall)}" : "") +
                (Size.Schedule.Length > 0 ? "  ·  Sch " + Size.Schedule : "") + $"  ·  {Family.Standard}  ·  {Family.Name}" + (Family.Warnings.Length > 0 ? "  ·  ⚠ " + Family.Warnings : "");
        }
    }
    private readonly List<Line> lines = new();
    private readonly ComboBox standard = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, AccessibleName = "Standard" };
    private readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "Sizes" };
    private readonly Button place = new() { Text = "Use this size", AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
    internal (Family Family, string Row)? Selected => list.SelectedItem is Line line ? (line.Family, line.Size.Id) : null;
    internal int Count => lines.Count;

    internal CenterPicker(Library library, string type, double od, Joint? joint, string? family = null)
    {
        Text = "Content Center — " + type;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(680, 420);
        MinimumSize = new Size(480, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;
        // At a flange face the pipe size comes from the flange, not from the face.
        double? pipe = joint == null ? od : joint.PipeOD;
        int[] dns = pipe is double p ? Sizes.All.Where(s => Sizes.Fits(s.DN, p)).Select(s => s.DN).ToArray() : Array.Empty<int>();
        foreach (var f in library.Families.Where(f => f.Ready && (family != null ? f.Id == family : f.Type == type)))
        {
            SizeTable table;
            try { table = library.Table(f); }
            catch (IOException) { continue; }
            foreach (var size in Columns.Read(table, f.Map, f.Type))
            {
                bool first = pipe is double a && size.OD is double x && Math.Abs(a - x) <= .06, second = pipe is double b && size.OD2 is double y && Math.Abs(b - y) <= .06;
                bool gasket = f.Type == "Gasket" && size.OD == null && size.DN is int n && dns.Contains(n);
                if (family != null || pipe == null || first || second || gasket) lines.Add(new Line(f, size, !first && second));
            }
        }
        var caption = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 34, Padding = new Padding(4, 8, 4, 4), UseMnemonic = false,
            Text = family != null ? "All sizes of this family" : lines.Count > 0 ? $"Saved sizes that fit OD {pipe:0.###} mm" : "No saved size fits this end. Clear Use Content Center to work with your table." };
        standard.Items.Add("All standards");
        standard.Items.AddRange(lines.Select(l => l.Family.Standard).Distinct().OrderBy(s => s).ToArray());
        standard.SelectedIndex = 0;
        standard.SelectedIndexChanged += (_, _) => Fill();
        list.SelectedIndexChanged += (_, _) => place.Enabled = list.SelectedIndex >= 0;
        list.DoubleClick += (_, _) => place.PerformClick();
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.AddRange(new Control[] { cancel, place });
        Controls.AddRange(new Control[] { list, standard, caption, actions });
        AcceptButton = place;
        CancelButton = cancel;
        Fill();
    }

    private void Fill()
    {
        list.Items.Clear();
        list.Items.AddRange(lines.Where(l => standard.SelectedIndex == 0 || l.Family.Standard == (string)standard.SelectedItem!)
            .OrderBy(l => l.Turned).ThenBy(l => l.Family.Warning.Length > 0).ThenBy(l => l.Family.Standard).ThenBy(l => l.Size.DN2).ToArray());
        if (list.Items.Count > 0) list.SelectedIndex = 0;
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
