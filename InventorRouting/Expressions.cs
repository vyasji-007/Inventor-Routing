using System;
using System.Globalization;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Parameter = Inventor.Parameter;
using AssemblyDocument = Inventor.AssemblyDocument;
using UnitsTypeEnum = Inventor.UnitsTypeEnum;
using TextBox = System.Windows.Forms.TextBox;
using Button = System.Windows.Forms.Button;

namespace Routing;

internal sealed class Expressions
{
    internal static bool ValidInput(string expression) => !string.IsNullOrWhiteSpace(expression) &&
        expression.Length <= 512 && !expression.Any(char.IsControl);

    private readonly AssemblyDocument document;
    internal Expressions(AssemblyDocument document) => this.document = document;

    // Evaluate only in Inventor's parameter engine. Convert cm/radians back to the field units.
    internal bool Try(string text, string units, out double value)
    {
        value = 0;
        string input = text.Trim();
        if (input.StartsWith("=")) input = input.Substring(1).Trim();
        if (!ValidInput(input)) return false;
        if (double.TryParse(input.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return double.IsFinite(value);
        try
        {
            var parameters = document.ComponentDefinition.Parameters;
            if (input.All(c => char.IsDigit(c) || "+-*/^()., ".Contains(c)))
            {
                value = (double)parameters.GetValueFromExpression(input, UnitsTypeEnum.kUnitlessUnits);
            }
            else if (string.IsNullOrWhiteSpace(units))
                value = (double)parameters.GetValueFromExpression(input, UnitsTypeEnum.kUnitlessUnits);
            else
            {
                var scale = (double)document.UnitsOfMeasure.GetValueFromExpression("1 " + units, units);
                value = (double)parameters.GetValueFromExpression(input, units) / scale;
            }
            return double.IsFinite(value);
        }
        catch (Exception) { value = 0; return false; }
    }

    internal void Attach(TextBox field)
    {
        field.MaxLength = 512;
        var menu = new ContextMenuStrip();
        menu.Items.Add("fx   Edit or insert assembly parameter…   F2", null, (_, _) => Pick(field));
        menu.Items.Add("Cut", null, (_, _) => field.Cut());
        menu.Items.Add("Copy", null, (_, _) => field.Copy());
        menu.Items.Add("Paste", null, (_, _) => field.Paste());
        field.ContextMenuStrip = menu;
        field.Disposed += (_, _) => menu.Dispose();
        field.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.F2) return;
            e.SuppressKeyPress = true;
            Pick(field);
        };
    }

    internal void Pick(TextBox field) => Edit(field, field);

    private void Apply(string name, string before, string input)
    {
        var app = (Inventor.Application)document.ComponentDefinition.Application;
        var parameters = document.ComponentDefinition.Parameters;
        var parameter = parameters[name];
        if (app.ActiveDocument != (Inventor._Document)document || app.ActiveEditDocument != app.ActiveDocument ||
           !document.IsModifiable || parameter.ParameterType != Inventor.ParameterTypeEnum.kUserParameter ||
           parameter.Expression != before || parameter.Value is not (double or int))
            throw new InvalidOperationException("Parameter changed or is read-only. Reopen fx.");
        var expression = input.Trim().TrimStart('=').Trim();
        if (!ValidInput(expression) ||
           !double.IsFinite((double)parameters.GetValueFromExpression(expression, parameter.get_Units())))
            throw new ArgumentException("Enter an expression compatible with " + parameter.get_Units() + ".");
        var tx = app.TransactionManager.StartTransaction((Inventor._Document)document, "Edit " + name);
        try
        {
            parameter.Expression = expression;
            if (!document.Update2(false) || parameter.HealthStatus != Inventor.HealthStatusEnum.kUpToDateHealth)
                throw new InvalidOperationException("The assembly could not solve the new expression.");
            tx.End();
        }
        catch { tx.Abort(); throw; }
    }

    internal void Edit(IWin32Window owner, TextBox? field)
    {
        try
        {
            var items = document.ComponentDefinition.Parameters.Cast<Parameter>()
                .Where(p => p.Value is double or int)
                .OrderBy(p => p.Name).ToArray();
            using var form = new Form
            {
                Text = "fx — Assembly parameters",
                StartPosition = FormStartPosition.CenterParent,
                ShowInTaskbar = false,
                Size = new Size(570, 480),
                MinimumSize = new Size(470, 340),
                Font = field?.Font ?? SystemFonts.MessageBoxFont
            };
            var search = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Find a numeric parameter" };
            var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
            var expression = new TextBox { Dock = DockStyle.Bottom, MaxLength = 512, AccessibleName = "Parameter expression" };
            var note = new Label { Dock = DockStyle.Bottom, Height = 42, AutoEllipsis = true, UseMnemonic = false };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            var insert = new Button { Text = "Insert", AutoSize = true, Visible = field != null };
            var save = new Button { Text = "Apply to assembly", AutoSize = true };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            string name = "", before = "";
            Parameter[] visible = Array.Empty<Parameter>();
            void Select()
            {
                save.Enabled = insert.Enabled = false;
                expression.ReadOnly = true;
                expression.Text = "";
                note.Text = "No matching numeric parameter.";
                if (list.SelectedIndex < 0) return;
                try
                {
                    var p = visible[list.SelectedIndex];
                    name = p.Name; before = p.Expression;
                    expression.Text = before;
                    insert.Enabled = true;
                    bool writable = p.ParameterType == Inventor.ParameterTypeEnum.kUserParameter && document.IsModifiable;
                    save.Enabled = writable; expression.ReadOnly = !writable;
                    note.Text = name + " (" + p.get_Units() + ")   " + (writable ? "Apply changes the assembly and its dependents." : "Read-only. Available for insertion.");
                }
                catch (Exception ex) { note.Text = ex.Message; }
            }
            void Filter()
            {
                list.Items.Clear();
                visible = items.Where(p => p.Name.Contains(search.Text, StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var p in visible) list.Items.Add(p.Name + "     ·     " + p.Expression);
                if (visible.Length > 0) list.SelectedIndex = 0;
                else Select();
            }
            actions.Controls.AddRange(new Control[] { cancel, insert, save });
            form.Controls.AddRange(new Control[] { list, search, expression, note, actions });
            form.CancelButton = cancel;
            search.TextChanged += (_, _) => { try { Filter(); } catch (Exception ex) { note.Text = ex.Message; } };
            list.SelectedIndexChanged += (_, _) => Safe.Run(form, () => Select());
            list.DoubleClick += (_, _) => Safe.Run(form, () => { if (field != null) insert.PerformClick(); });
            insert.Click += (_, _) =>
            {
                if (expression.Text != before) { note.Text = "Apply the edit first or select the parameter again to discard it."; return; }
                form.DialogResult = DialogResult.OK;
            };
            save.Click += (_, _) =>
            {
                try
                {
                    Apply(name, before, expression.Text);
                    int index = list.SelectedIndex;
                    for (int i = 0; i < visible.Length; i++) list.Items[i] = visible[i].Name + "     ·     " + visible[i].Expression;
                    list.SelectedIndex = index;
                    Select();
                    note.Text = "Applied to assembly. Save the main assembly to keep the change.";
                }
                catch (Exception ex) { MessageBox.Show(form, ex.Message, "Parameter unchanged", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            Filter();
            if (form.ShowDialog(owner) == DialogResult.OK && field != null && !field.IsDisposed)
            {
                field.SelectedText = name;
                field.Focus();
            }
        }
        catch (Exception ex) { MessageBox.Show(owner, ex.Message, "Assembly parameters"); }
    }
}
