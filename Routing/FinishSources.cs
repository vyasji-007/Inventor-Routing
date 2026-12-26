using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System.Globalization;
using Inventor;
using App = Inventor.Application;
using Button = System.Windows.Forms.Button;
using ComboBox = System.Windows.Forms.ComboBox;
using Label = System.Windows.Forms.Label;

namespace Routing;

internal sealed class FinishSources
{
    internal static readonly string[] Kinds = { "Elbow", "Reducer", "Tee", "Flange", "Wye", "Bend", "Cross" };
    private readonly List<(string Kind, CatalogMember Member)> selected = new();
    private readonly Dictionary<string, CatalogFamily> preferred = new();
    internal void Edit(IWin32Window owner, App app, Connection source, ContentCatalog catalog)
    {
        var choices = selected.ToList();
        var families = new Dictionary<string, CatalogFamily>(preferred);
        using var box = new Form
        {
            Text = "Routing — Finish parts",
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            ShowInTaskbar = false,
            Font = new Font("Segoe UI", 10),
            MinimumSize = new Size(690, 360),
            Size = new Size(740, 450)
        };
        var note = new Label
        {
            Dock = DockStyle.Top,
            Height = 78,
            Padding = new Padding(8),
            Text = "Select approved replacements by fitting type. A type with no selections uses automatic Content Center lookup. Only one matching part may qualify."
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Height = 52, Padding = new Padding(5) };
        var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 115 };
        kind.Items.AddRange(Kinds); kind.SelectedIndex = 0;
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
        void Refresh()
        {
            list.Items.Clear();
            foreach (var pair in families) list.Items.Add(pair.Key + "    " + pair.Value);
            foreach (var entry in choices) list.Items.Add(entry.Kind + "    " + entry.Member.FileName);
        }
        void Add(CatalogMember part)
        {
            string type = (string)kind.SelectedItem!;
            families.Remove(type);
            if (!choices.Any(e => e.Kind == type && string.Equals(part.FileName, e.Member.FileName, StringComparison.OrdinalIgnoreCase)))
                choices.Add((type, part));
            Refresh();
        }
        void Option(string name, Action action)
        {
            var button = new Button { Text = name, AutoSize = true };
            button.Click += (_, _) => { try { action(); } catch (Exception ex) { MessageBox.Show(box, ex.Message, "Finish parts"); } };
            actions.Controls.Add(button);
        }
        actions.Controls.Add(kind);
        Option("Content Center…", () =>
        {
            catalog.Prepare();
            using var browser = new CatalogBrowser(catalog, source, true);
            if (browser.ShowDialog(box) != DialogResult.OK) return;
            if (browser.Selected != null) Add(browser.Selected);
            else if (browser.Preferred != null)
            {
                choices.RemoveAll(p => p.Kind == kind.Text);
                families[kind.Text] = browser.Preferred;
                Refresh();
            }
        });
        Option("Company IPTs…", () =>
        {
            using var files = new OpenFileDialog { Filter = "Inventor parts|*.ipt", Multiselect = true, RestoreDirectory = true };
            if (files.ShowDialog(box) != DialogResult.OK) return;
            foreach (var path in files.FileNames) Add(CatalogMember.OpenComponent(app, path, source));
        });
        Option("Remove", () =>
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            if (i < families.Count) families.Remove(families.Keys.ElementAt(i));
            else choices.RemoveAt(i - families.Count);
            Refresh();
        });
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(5) };
        var ok = new Button { Text = "Apply", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        bottom.Controls.AddRange(new Control[] { ok, cancel }); box.CancelButton = cancel;
        box.Controls.AddRange(new Control[] { list, actions, note, bottom });
        Refresh();
        if (box.ShowDialog(owner) == DialogResult.OK)
        {
            selected.Clear(); selected.AddRange(choices);
            preferred.Clear(); foreach (var pair in families) preferred.Add(pair.Key, pair.Value);
        }
    }

    // The table narrows the search only. Inspect native geometry before touching a route.
    private static bool Candidate(ContentTableRow row, (string Key, string Units)[] cols, CatalogPort[] ports)
    {
        var numbers = new List<double>();
        foreach (var c in cols)
        {
            string value = row[c.Key].Value;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out double number) &&
               !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) continue;
            string units = c.Units;
            double scale = units switch { "cm" => 1, "m" => 100, "in" or "inch" => 2.54, _ => .1 };
            numbers.Add(number * scale);
        }
        return ports.All(p => numbers.Any(d => Connection.MatchingOD(p.OD, d)));
    }

    internal IEnumerable<string> Search(ContentCatalog catalog, Replacement target, Action<CatalogMember> accept)
    {
        var pinned = selected.Where(p => p.Kind == target.Kind).ToArray();
        if (pinned.Length > 0)
        {
            foreach (var p in pinned) { yield return "Checking approved " + target.Kind; p.Member.VerifyFile(); accept(p.Member); }
            yield break;
        }
        bool scoped = preferred.TryGetValue(target.Kind, out var chosen);
        if (!scoped) catalog.Prepare();
        while (!scoped && !catalog.Complete) { yield return "Reading Content Center categories…"; catalog.ScanSlice(); }
        if (!scoped && (catalog.Error != null || catalog.Skipped != 0)) throw new InvalidOperationException("Library index incomplete");
        var possible = new List<CatalogRow>();
        var paths = scoped ? new[] { chosen!.Category } :
            catalog.Categories.Select(c => c.Category).Distinct().Where(p => FinishPolicy.Category(p, target.Kind));
        foreach (string path in paths)
        {
            yield return "Checking " + path;
            foreach (var family in scoped ? new[] { chosen! } : catalog.Load(path))
            {
                // Custom rows need explicit approval and input values through Finish parts.
                if (family.Family.IsCustom) continue;
                yield return family.Name;
                var cols = family.Family.TableColumns.Cast<ContentTableColumn>()
                    .Where(c => c.DataType != ValueTypeEnum.kBooleanType)
                    .Select(c => (Key: c.InternalName, Units: Convert.ToString(c.Units)?.Trim().ToLowerInvariant() ?? "")).ToArray();
                int i = 0;
                foreach (ContentTableRow row in family.Family.TableRows)
                {
                    if (++i % 16 == 0) yield return family.Name;
                    if (row.IsSuppressed || !Candidate(row, cols, target.Ports)) continue;
                    possible.Add(new CatalogRow(row, family.Name));
                    if (possible.Count > 12) throw new InvalidOperationException("Multiple specifications. Use Finish parts");
                }
            }
        }
        if (!scoped && catalog.Skipped != 0) throw new InvalidOperationException("Library index incomplete");
        foreach (var row in possible)
        {
            yield return "Inspecting " + row;
            accept(catalog.Inspect(row));
        }
    }
}
