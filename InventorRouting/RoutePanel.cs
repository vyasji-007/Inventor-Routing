using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

// The routing window. Fitting pages start from a row of the dimension table. Typing any other value makes it a custom dimension.
internal sealed class RoutePanel : RoutingWindow
{
    private enum Step { Start, Next, Fitting, Member }
    private enum Entry { Length, Angle, Radius, StraightEnd, OutletOD, Run, Height, PipeOD, Bore, FlangeOD, Thickness, GasketID, GasketOD, Distance, BaseOD }
    internal const string Custom = "Custom dimension";
    private static readonly Color Ink = Color.FromArgb(24, 46, 62), Accent = Color.FromArgb(0, 95, 123);
    private static readonly double[] Angles = { 22.5, 30, 45, 60, 90, 135, 180 };

    private readonly Expressions fx;
    private readonly Label outer, inner, message, sizeLabel, rollLabel, routeLabel, connectLabel, continueLabel, note, memberName, inletLabel, exitLabel;
    private readonly Dictionary<Entry, (Label Label, TextBox Box)> fields = new();
    private readonly TextBox roll, routeName;
    private readonly ComboBox sizes = List("Size"), inlets = List("Inlet"), exits = List("Continue from");
    private readonly Button primary, back, rotate, undo, finish, cancel, parameter, left, right, shortRadius, longRadius;
    private readonly Button[] angles, connect, proceed;
    private readonly Dictionary<Kind, Button> kinds = new();
    private readonly CheckBox center = new() { Text = "Use Content Center", AccessibleName = "Use Content Center" };
    private readonly CheckBox swap = new() { Text = "Replace fittings from Content Center on Finish", AccessibleName = "Replace on Finish", Checked = true };
    internal bool ReplaceOnFinish => swap.Checked;
    private readonly Button otherPart;
    private readonly Label specLabel;
    private readonly ComboBox spec = List("Pipe specification");
    private Library? saved;
    private bool locked;
    // The standards that this route may use. It is fixed once the route has its first part.
    internal PipeSpec Specification => spec.SelectedItem as PipeSpec ?? Specifications.Standard;
    internal bool SpecificationLocked => locked;
    private TextBox? lastField;

    private Step step;
    private Kind kind;
    private Connection? port;
    private CatalogMember? member;
    private string memberWarning = "";
    private bool filling, eccentric, faceFirst;
    private int from = 1, to = 2;
    private string lastLength = "";
    private bool ownHeight;

    internal event Action? FinishRequested, FlipRequested, PreviewChanged, UndoRequested;
    internal event Action<Segment>? CreateRequested;
    // True keeps the free end of the route where it is.
    internal event Action<Segment, bool>? OletRequested;
    // The pipe at the free end, when an olet can go on it.
    internal HostPipe? Host { get; set; }
    // Add Olet starts here instead of at a free end.
    internal Connection? OnlyOlet { get; set; }
    private bool Single => port != null && ReferenceEquals(port, OnlyOlet);
    internal bool Paused { get; private set; }
    private string title = "";
    internal event Action<string>? CenterRequested;
    internal event Action<CatalogPlacement>? PlaceRequested;
    internal bool Continuing { get; private set; }
    internal Segment? Preview { get; private set; }
    internal CatalogPlacement? Placement { get; private set; }
    internal string Note { get; set; } = "";
    internal string RouteName => routeName.Text.Trim();
    internal bool CanUndo { set => undo.Enabled = value; }
    internal void ResetName() => routeName.Clear();

    private static ComboBox List(string name) => new() { AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 560, MaxDropDownItems = 16 };

    internal RoutePanel(Expressions fx)
    {
        this.fx = fx;
        Text = "Routing";
        ForeColor = Ink;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        var small = new Font(Font.FontFamily, 9);
        var odLabel = Caption("OD");
        var idLabel = Caption("ID");
        odLabel.ForeColor = idLabel.ForeColor = Accent;
        odLabel.SetBounds(16, 12, 155, 21);
        idLabel.SetBounds(188, 12, 108, 21);
        outer = Caption("—");
        inner = Caption("—");
        outer.SetBounds(14, 31, 170, 34);
        inner.SetBounds(186, 31, 116, 34);
        outer.Font = inner.Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
        parameter = Action("fx", () =>
        {
            var field = fields.Values.Select(f => f.Box).Append(roll!).Where(b => b.Visible && b.Enabled).OrderBy(b => b != lastField).FirstOrDefault();
            fx.Edit(this, field);
        });
        parameter.AccessibleName = "Edit or insert assembly parameter";
        parameter.SetBounds(302, 12, 42, 32);

        message = Caption("");
        note = Caption("");
        message.Font = note.Font = small;
        routeLabel = Caption("Route name");
        routeName = new TextBox { AccessibleName = "Route name", PlaceholderText = "Auto (Route-001)", MaxLength = 100 };
        Controls.Add(routeName);

        specLabel = Caption("Specification");
        Controls.Add(spec);
        spec.Items.Add(Specifications.Standard);
        spec.SelectedIndex = 0;
        spec.SelectedIndexChanged += (_, _) => Safe.Run(this, () => { if (!filling && step is Step.Start or Step.Next) About(); });

        // Tab order follows the order below.
        sizeLabel = Caption("Size");
        Controls.Add(sizes);
        left = Action("", () => Side(false));
        right = Action("", () => Side(true));
        connectLabel = Caption("Connect at port");
        connect = Ports("Connect at port ", n => SelectPorts(n, to));
        continueLabel = Caption("Continue from port");
        proceed = Ports("Continue from port ", n => SelectPorts(from, n));
        foreach (Entry entry in Enum.GetValues<Entry>())
        {
            var label = Caption("");
            var box = new TextBox();
            fx.Attach(box);
            box.Enter += (_, _) => Safe.Run(this, () => lastField = box);
            box.TextChanged += (_, _) => Safe.Run(this, () => Typed(entry));
            Controls.Add(box);
            fields.Add(entry, (label, box));
        }
        angles = Angles.Select(a =>
        {
            var button = Action(a.ToString(CultureInfo.CurrentCulture) + "°", () => PickAngle(a));
            button.Font = small;
            return button;
        }).ToArray();
        shortRadius = Action("Short · 1 × OD", () => PickRadius(1));
        longRadius = Action("Long · 1.5 × OD", () => PickRadius(1.5));
        rollLabel = Caption("Roll (°)");
        roll = new TextBox { AccessibleName = "Roll (degrees)", Text = "0" };
        Controls.Add(roll);
        fx.Attach(roll);
        roll.Enter += (_, _) => Safe.Run(this, () => lastField = roll);
        roll.TextChanged += (_, _) => Safe.Run(this, () => Recalculate());
        rotate = Action("+90°", () => { if (Roll(out double r)) roll.Text = ((r + 90) % 360).ToString(CultureInfo.CurrentCulture); });

        memberName = Caption("");
        memberName.AutoEllipsis = true;
        memberName.Font = new Font(small, FontStyle.Bold);
        inletLabel = Caption("Inlet");
        Controls.Add(inlets);
        exitLabel = Caption("Continue from");
        Controls.Add(exits);

        foreach (Kind k in Enum.GetValues<Kind>()) kinds.Add(k, Action(k.ToString(), () => Choose(k)));
        undo = Action("Undo", () => UndoRequested?.Invoke());
        otherPart = Action("Other Content Center part…", () => { Note = ""; CenterRequested?.Invoke(Rules.OtherType); });
        Controls.Add(center);
        Controls.Add(swap);
        back = Action("Back", () =>
        {
            if (step == Step.Start) FlipRequested?.Invoke();
            else if (Single) Close();
            else Show(step == Step.Next ? Step.Start : Step.Next);
        });
        primary = Action("", Advance);
        primary.FlatStyle = FlatStyle.Flat;
        finish = Action("Finish", () => FinishRequested?.Invoke());
        cancel = Action("Cancel", Close);
        undo.Enabled = false;

        sizes.SelectedIndexChanged += (_, _) => Safe.Run(this, () => { if (!filling) Apply(sizes.SelectedItem as Option); });
        inlets.SelectedIndexChanged += (_, _) => Safe.Run(this, () => RefreshExits());
        exits.SelectedIndexChanged += (_, _) => Safe.Run(this, () => Recalculate());
        AcceptButton = primary;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && ActiveControl is not ComboBox { DroppedDown: true }) { e.SuppressKeyPress = true; Close(); } };
        CaptureLayout(360, 404, 460);
        ResetPreview("Select a circular edge on a flat, hollow end.");
    }

    // Enter presses the focused button. When that button was pressed already, such as 90°, Enter goes on and creates the part.
    private Button? pressed;
    protected override bool ProcessDialogKey(Keys key)
    {
        if (key == Keys.Enter && step is Step.Fitting or Step.Member && ActiveControl is Button button && button == pressed && button != back)
        {
            primary.PerformClick();
            return true;
        }
        return base.ProcessDialogKey(key);
    }

    // Lets the keyboard work in this window at once, after a click or a new part in the model.
    internal void TakeFocus()
    {
        if (!IsHandleCreated || IsDisposed) return;
        Safe.Later(this, () =>
        {
            if (IsDisposed || !Visible || Paused) return;
            Activate();
            ActiveControl?.Focus();
        });
    }

    internal void Offer(PipeSpec[] choices, PipeSpec chosen, bool locked, Library library)
    {
        saved = library;
        filling = true;
        spec.Items.Clear();
        spec.Items.AddRange(choices.Any(c => c.Name == chosen.Name) ? choices : choices.Append(chosen).ToArray());
        spec.SelectedItem = spec.Items.Cast<PipeSpec>().First(c => c.Name == chosen.Name);
        filling = false;
        LockSpecification(locked);
        About();
    }
    internal void LockSpecification(bool value) { locked = value; spec.Enabled = !value; }

    // Says what the specification can replace, before the route is made.
    private void About()
    {
        note.ForeColor = Accent;
        note.Text = "";
        if (saved == null) return;
        otherPart.Enabled = port?.CanCreate == true && saved.Families.Any(f => f.Other);
        var missing = Specifications.Missing(saved, Specification);
        bool gone = locked && Specification is { Company: true, Lines.Length: 0 };
        if (gone || missing.Length == Rules.Types.Length && saved.Families.Count > 0) note.ForeColor = Color.Firebrick;
        note.Text = gone ? "This specification is not on this computer. Fittings of the route stay fabricated." :
            missing.Length == 0 ? "Fittings are replaced from this specification only." :
            missing.Length == Rules.Types.Length ? "Nothing is saved for this specification, so fittings stay fabricated." :
            "Not in your Content Center for this specification: " + string.Join(", ", missing).ToLowerInvariant() + ". These stay fabricated.";
    }

    private Button[] Ports(string name, Action<int> pick) => Enumerable.Range(1, 3).Select(n =>
    {
        var button = Action(n.ToString(CultureInfo.InvariantCulture), () => pick(n));
        button.AccessibleName = name + n;
        return button;
    }).ToArray();

    private Button Action(string text, Action click)
    {
        var button = new Button { Text = text, UseMnemonic = false };
        button.Click += (_, _) => Safe.Run(this, () => { pressed = button; click(); });
        Controls.Add(button);
        return button;
    }

    private Label Caption(string text)
    {
        var label = new Label { Text = text, UseMnemonic = false };
        Controls.Add(label);
        return label;
    }

    protected override void Expand(Control control, Rectangle rect, int extra, ref int top, ref int height)
    {
        if (rect.Top >= bottom) top += extra;
        else if (control == message || control == note) height += extra;
    }
    private int bottom = int.MaxValue;

    // Rows are placed from top to bottom. Everything that is not placed stays hidden.
    private void Show(Step next)
    {
        filling = true;
        step = next;
        Preview = null;
        Placement = null;
        if (step != Step.Member) member = null;
        var used = new HashSet<Control>();
        int y = 68;
        void Put(Control control, int x, int width, int height = 28, int drop = 0) { Position(control, x, y + drop, width, height); used.Add(control); }
        void Row(params (Control Control, int X, int Width)[] items) { foreach (var i in items) Put(i.Control, i.X, i.Width, 34); y += 40; }
        void Input(Label label, Control box, int x = 198) { Put(label, 16, x - 20, 24, 3); Put(box, x, 344 - x, 26); y += 34; }
        void Turning() { Put(rollLabel, 16, 90, 24, 4); Put(roll, 115, 110, 26, 1); Put(rotate, 235, 109, 32); y += 38; }

        switch (step)
        {
            case Step.Start:
                Put(message, 16, 328, 44); y += 48;
                bottom = y;
                Input(routeLabel, routeName, 125); y += 4;
                Input(specLabel, spec, 125); y += 4;
                Put(note, 16, 328, 70); y += 74;
                Row((back, 16, 130), (primary, 155, 189));
                Row((cancel, 249, 95));
                back.Text = "Flip direction";
                primary.Text = "Confirm direction";
                Text = "Routing — Start point";
                break;
            case Step.Next:
                Put(message, 16, 328, 52); y += 56;
                bottom = y;
                Row((kinds[Kind.Straight], 16, 106), (kinds[Kind.Elbow], 127, 106), (kinds[Kind.Reducer], 238, 106));
                Row((kinds[Kind.Tee], 16, 79), (kinds[Kind.Flange], 99, 79), (kinds[Kind.Gasket], 182, 79), (kinds[Kind.Olet], 265, 79));
                Put(center, 16, 220, 28, 2); Put(undo, 238, 106, 34); y += 44;
                if (Continuing) { Put(swap, 16, 328, 28); y += 34; }
                Put(otherPart, 16, 328, 32); y += 40;
                Input(specLabel, spec, 125); y += 4;
                Put(note, 16, 328, 70); y += 74;
                if (Continuing) Row((finish, 153, 91), (cancel, 249, 95)); else Row((back, 16, 106), (cancel, 249, 95));
                back.Text = "Back";
                Text = "Routing — " + (Continuing ? "Free end" : "First component");
                break;
            case Step.Fitting:
                Put(sizeLabel, 16, 50, 24, 3); Put(sizes, 68, 276, 28); y += 36;
                if (kind is Kind.Reducer or Kind.Flange)
                {
                    left.Text = kind == Kind.Reducer ? "Concentric" : "Weld to pipe";
                    right.Text = kind == Kind.Reducer ? "Eccentric" : "Face to face";
                    Row((left, 16, 160), (right, 184, 160));
                }
                if (kind == Kind.Tee)
                    foreach (var (label, buttons) in new[] { (connectLabel, connect), (continueLabel, proceed) })
                    {
                        Put(label, 16, 150, 24, 5);
                        for (int i = 0; i < 3; i++) Put(buttons[i], 172 + 60 * i, 52, 32);
                        y += 37;
                    }
                foreach (var (entry, text) in Entries())
                {
                    var (label, box) = fields[entry];
                    label.Text = box.AccessibleName = text;
                    Input(label, box);
                    if (entry == Entry.Angle)
                    {
                        for (int i = 0; i < angles.Length; i++) Put(angles[i], i == 0 ? 16 : 71 + (i - 1) * 46, i == 0 ? 52 : 43, 30);
                        y += 36;
                    }
                    if (entry == Entry.Radius) { Put(shortRadius, 16, 160, 30); Put(longRadius, 184, 160, 30); y += 38; }
                }
                if (kind is Kind.Elbow or Kind.Reducer or Kind.Tee or Kind.Olet) Turning();
                rollLabel.Text = kind == Kind.Olet ? "Angle (°)" : "Roll (°)";
                Put(note, 16, 328, 52); y += 56;
                bottom = y;
                Row((back, 16, 130), (primary, 155, 189));
                back.Text = Single ? "Cancel" : "Back";
                primary.Text = "Create " + (kind == Kind.Straight ? "Straight" : kind.ToString().ToLowerInvariant());
                Text = "Routing — " + kind;
                break;
            case Step.Member:
                Put(memberName, 16, 328, 38); y += 40;
                Put(inletLabel, 16, 328, 21); y += 22; Put(inlets, 16, 328); y += 36;
                Put(exitLabel, 16, 328, 21); y += 22; Put(exits, 16, 328); y += 36;
                Turning();
                rollLabel.Text = "Roll (°)";
                Put(note, 16, 328, 86); y += 90;
                bottom = y;
                Row((back, 16, 130), (primary, 155, 189));
                back.Text = "Back";
                Text = "Routing — Content Center";
                break;
        }
        foreach (var control in new Control[] { message, note, routeLabel, routeName, sizeLabel, sizes, left, right, connectLabel, continueLabel, shortRadius, longRadius, rollLabel, roll, rotate,
                memberName, inletLabel, inlets, exitLabel, exits, undo, center, swap, otherPart, specLabel, spec, back, primary, finish, cancel }
            .Concat(connect).Concat(proceed).Concat(angles).Concat(kinds.Values).Concat(fields.Values.SelectMany(f => new Control[] { f.Label, f.Box })))
            control.Visible = used.Contains(control);
        OrderTabs(used.Concat(new[] { parameter }), primary, back, finish, cancel, parameter);
        pressed = null;
        title = Text;
        ShowTitle();
        FitPage(y + 8);

        primary.Enabled = port?.CanCreate == true;
        back.Enabled = port != null;
        // A pipe or bend cannot follow a flange face directly.
        foreach (var (k, button) in kinds) button.Enabled = port?.CanCreate == true && !Single && (k == Kind.Olet ? Host != null : port.Joint == null || k is Kind.Flange or Kind.Gasket);
        roll.Text = "0";
        if (step == Step.Fitting) Begin();
        if (step == Step.Member) BeginMember();
        filling = false;
        if (step is Step.Start or Step.Next) About();
        if (step == Step.Fitting) Offer();
        else if (step == Step.Member) RefreshExits();
        else
        {
            (step == Step.Start ? primary : kinds.Values.FirstOrDefault(b => b.Enabled) ?? cancel).Focus();
            if (port != null) PreviewChanged?.Invoke();
        }
        Highlight(primary, true);
    }

    private (Entry, string)[] Entries() => kind switch
    {
        Kind.Elbow => new[] { (Entry.Angle, "Bend angle (°)"), (Entry.Radius, "Centerline radius (mm)"), (Entry.StraightEnd, "Straight ends (mm)") },
        Kind.Reducer => new[] { (Entry.OutletOD, "Outlet OD (mm)"), (Entry.Length, "Axial length (mm)") },
        Kind.Tee => new[] { (Entry.OutletOD, from == 3 ? "Run OD (mm)" : "Branch OD (mm)"), (Entry.Run, "Run length (mm)"), (Entry.Height, "Branch height (mm)") },
        Kind.Flange => new[] { (Entry.PipeOD, "Pipe OD (mm)"), (Entry.Bore, "Bore (mm)"), (Entry.FlangeOD, "Flange OD (mm)"), (Entry.Length, "Overall length (mm)"), (Entry.Thickness, "Flange thickness (mm)") },
        Kind.Gasket => new[] { (Entry.GasketID, "Gasket ID (mm)"), (Entry.GasketOD, "Gasket OD (mm)"), (Entry.Thickness, "Thickness (mm)") },
        Kind.Olet => new[] { (Entry.Distance, "Distance along pipe (mm)"), (Entry.OutletOD, "Olet OD (mm)"), (Entry.Bore, "Olet ID (mm)"), (Entry.BaseOD, "Base OD on pipe (mm)"), (Entry.Height, "Height above pipe (mm)") },
        _ => new[] { (Entry.Length, "Length (mm)"), (Entry.PipeOD, "Pipe OD (mm)"), (Entry.Bore, "Pipe ID (mm)") }
    };

    private double OD => port!.OD!.Value * 10;
    private double ID => port!.ID!.Value * 10;
    private static string Text1(double v) => v.ToString("0.###", CultureInfo.CurrentCulture);
    private void Set(Entry entry, double? value) => fields[entry].Box.Text = value is double v ? Text1(v) : "";
    private double Read(Entry entry)
    {
        var box = fields[entry].Box;
        bool ok = fx.Try(box.Text, entry == Entry.Angle ? "deg" : "mm", out double v);
        // An empty straight end means none.
        if (entry == Entry.StraightEnd && box.Text.Trim().Length == 0) { ok = true; v = 0; }
        return ok ? v : double.NaN;
    }
    private bool Roll(out double value)
    {
        bool ok = fx.Try(roll.Text, "deg", out value) && Math.Abs(value) <= 360;
        roll.BackColor = ok ? SystemColors.Window : Color.MistyRose;
        return ok;
    }

    // Starting values for a page. The table replaces them when it has a fitting row.
    private void Begin()
    {
        foreach (var f in fields.Values) f.Box.Clear();
        from = 1;
        to = 2;
        eccentric = false;
        faceFirst = kind == Kind.Flange && port!.Joint != null;
        switch (kind)
        {
            case Kind.Straight: fields[Entry.Length].Box.Text = lastLength; break;
            case Kind.Elbow: Set(Entry.Angle, 90); Set(Entry.Radius, OD * 1.5); Set(Entry.StraightEnd, 0); break;
            case Kind.Tee: Set(Entry.OutletOD, OD); Set(Entry.Run, OD * 2); Set(Entry.Height, OD); break;
            case Kind.Olet: Set(Entry.Distance, Host!.Length * 5); ownHeight = false; break;
            case Kind.Gasket: Set(Entry.GasketID, ID); Set(Entry.GasketOD, OD); break;
        }
    }

    private Option[] Options() => kind switch
    {
        Kind.Elbow => Table.Elbows(OD, ID),
        Kind.Reducer => Table.Reducers(OD, eccentric),
        Kind.Tee => Table.Tees(OD),
        Kind.Flange => Table.Flanges(OD, faceFirst ? port!.Joint ?? new Joint(OD, ID) : null),
        Kind.Gasket => Table.Gaskets(OD, ID, port!.Joint),
        Kind.Olet => Table.Olets(Host!.Start.OD!.Value * 10, Host.Start.ID!.Value * 10),
        _ => Pipes()
    };

    // The pipe sizes of the chosen standards come before those of the dimension table.
    private Option[] Pipes()
    {
        var table = Table.Pipes(OD, ID);
        if (saved == null || Specification.Body == PipeSpec.Table) return table;
        return table.Take(1).Concat(Specifications.Pipes(saved, Specification)).Concat(table.Skip(1)).ToArray();
    }

    // Fill the list with the rows that fit the connected end and start from the first one.
    private void Offer()
    {
        filling = true;
        sizes.Items.Clear();
        sizes.Items.AddRange(Options());
        sizes.Items.Add(Custom);
        sizes.SelectedIndex = 0;
        filling = false;
        Apply(sizes.SelectedItem as Option);
        if (kind == Kind.Straight) { fields[Entry.Length].Box.Focus(); fields[Entry.Length].Box.SelectAll(); }
        else if (kind == Kind.Olet) { fields[Entry.Distance].Box.Focus(); fields[Entry.Distance].Box.SelectAll(); }
        else sizes.Focus();
    }

    private Option? Selected => sizes.SelectedItem as Option;
    // The table wall, or the wall of the connected pipe when the table has none.
    private double Inside(Option option) => option.Wall is double t ? option.OD - 2 * t : Segment.Bore(kind == Kind.Olet ? Host!.Start : port!, option.OD / 10) * 10;
    private static bool Clamp(Fitting row) => row.Standard == "DIN 32676";

    private void Apply(Option? option)
    {
        filling = true;
        if (option != null)
        {
            var row = option.Row;
            switch (kind)
            {
                case Kind.Elbow: Set(Entry.Angle, row.Angle); Set(Entry.Radius, row.Radius); Set(Entry.StraightEnd, row.StraightEnd); break;
                case Kind.Reducer: Set(Entry.OutletOD, option.OD2); Set(Entry.Length, row.Length); break;
                case Kind.Tee:
                    if (option.Turned) { from = 3; if (to == 3) to = 1; }
                    else if (from == 3 && row.DN != row.DN2) { from = 1; if (to == 1) to = 2; }
                    Set(Entry.OutletOD, option.OD2); Set(Entry.Run, row.Length); Set(Entry.Height, row.Height);
                    break;
                case Kind.Flange:
                    Set(Entry.PipeOD, faceFirst ? port!.Joint?.PipeOD ?? option.OD : OD);
                    Set(Entry.Bore, row.Inner); Set(Entry.FlangeOD, row.Outer); Set(Entry.Length, row.Length);
                    // The sheet has no disc thickness. This starting value changes only the look.
                    Set(Entry.Thickness, row.Thickness ?? (Clamp(row) ? 3 : 10));
                    break;
                case Kind.Straight: Set(Entry.PipeOD, option.OD); Set(Entry.Bore, Inside(option)); break;
                case Kind.Olet: 
                    Set(Entry.OutletOD, option.OD); Set(Entry.Bore, Inside(option)); Set(Entry.BaseOD, Segment.OletBase(Host!.Start.OD!.Value * 10, option.OD));
                    // The height grows with the size until the user enters one.
                    if (!ownHeight) Set(Entry.Height, Math.Max(25, Math.Round(option.OD)));
                    break;
                case Kind.Gasket: Set(Entry.GasketID, row.Inner); Set(Entry.GasketOD, row.Outer); Set(Entry.Thickness, row.Thickness ?? 2); break;
            }
        }
        else if (kind == Kind.Flange && fields[Entry.PipeOD].Box.TextLength == 0)
        {
            Set(Entry.PipeOD, faceFirst ? port!.Joint?.PipeOD : OD);
            Set(Entry.Bore, faceFirst ? port!.Joint?.Bore ?? ID : ID);
            Set(Entry.FlangeOD, faceFirst ? port!.Joint?.FlangeOD ?? OD : null);
        }
        filling = false;
        Recalculate();
    }

    // Values that no table row sets, so that typing them does not make the size a custom one.
    private bool Missing(Entry entry) => kind == Kind.Straight && entry == Entry.Length || kind == Kind.Olet && entry is Entry.Distance or Entry.Height or Entry.BaseOD || entry == Entry.Thickness && Selected is Option o && o.Row.Thickness == null;

    // A typed value that differs from the table turns the page into a custom dimension and keeps the other values.
    private void Typed(Entry entry)
    {
        if (filling || step != Step.Fitting) return;
        if (!Missing(entry)) MakeCustom();
        if (entry == Entry.Height) ownHeight = true;
        Recalculate();
    }
    private void MakeCustom()
    {
        if (Selected == null) return;
        filling = true;
        sizes.SelectedItem = Custom;
        filling = false;
    }

    private void PickAngle(double angle)
    {
        var match = sizes.Items.OfType<Option>().Where(o => o.Row.Angle == angle)
            .OrderBy(o => o.Row.Standard != Selected?.Row.Standard).ThenBy(o => o.Row.Radius != Selected?.Row.Radius).FirstOrDefault();
        if (Selected != null && match != null) sizes.SelectedItem = match;
        else Set(Entry.Angle, angle);
    }
    private void PickRadius(double factor) => Set(Entry.Radius, OD * factor);

    private void Side(bool second)
    {
        if (kind == Kind.Reducer) eccentric = second;
        else faceFirst = second;
        if (kind == Kind.Flange) { filling = true; foreach (var f in fields.Values) f.Box.Clear(); filling = false; }
        bool custom = Selected == null && sizes.Items.Count > 1 && kind == Kind.Reducer;
        if (!custom) { Offer(); return; }
        filling = true;
        sizes.Items.Clear();
        sizes.Items.AddRange(Options());
        sizes.Items.Add(Custom);
        sizes.SelectedItem = Custom;
        filling = false;
        Recalculate();
    }

    // Turning the tee round changes the meaning of the other OD, from branch to run or back.
    private void SelectPorts(int inlet, int outlet)
    {
        if (inlet == outlet) outlet = inlet == from ? to : from;
        bool turned = (inlet == 3) != (from == 3);
        from = inlet;
        to = outlet;
        if (turned && Selected is Option o && o.Row.DN != o.Row.DN2)
        {
            // The same pipe now meets the other side of the tee, so look for a row that has it there.
            var other = sizes.Items.OfType<Option>().FirstOrDefault(x => x.Row.DN != x.Row.DN2 && x.Turned == (from == 3) && x.Row.Variant == o.Row.Variant);
            if (other != null) { sizes.SelectedItem = other; return; }
            MakeCustom();
        }
        Recalculate();
    }

    private static void Highlight(Button button, bool selected)
    {
        button.BackColor = selected ? Accent : Color.White;
        button.ForeColor = selected ? Color.White : Ink;
    }

    private Segment Build()
    {
        var option = Selected;
        double? wall = option?.Wall, wall2 = option?.Wall2;
        if (!Roll(out double turn)) throw new ArgumentException("Check the roll expression.");
        return kind switch
        {
            Kind.Elbow => Segment.Elbow(port!, Read(Entry.Radius), Read(Entry.Angle), Read(Entry.StraightEnd), wall, turn),
            Kind.Reducer => Segment.Reducer(port!, Read(Entry.Length), Read(Entry.OutletOD), wall, wall2, eccentric, turn),
            Kind.Tee => Segment.Tee(port!, Read(Entry.Run), Read(Entry.Height), Read(Entry.OutletOD), wall, wall2, from, to, turn),
            Kind.Flange => Segment.Flange(port!, Read(Entry.PipeOD), Read(Entry.Bore), Read(Entry.FlangeOD), Read(Entry.Length), Read(Entry.Thickness), faceFirst, option?.Row),
            Kind.Gasket => Segment.Gasket(port!, Read(Entry.GasketID), Read(Entry.GasketOD), Read(Entry.Thickness)),
            Kind.Olet => Segment.Olet(Host!.Start, Host.Length * 10, Read(Entry.Distance), turn, Read(Entry.OutletOD), Read(Entry.Bore), Read(Entry.Height), Read(Entry.BaseOD)),
            _ => Segment.Straight(port!, Read(Entry.Length), Read(Entry.PipeOD), Read(Entry.Bore))
        };
    }

    private void Recalculate()
    {
        if (filling || port == null) return;
        if (step == Step.Member) { UpdateMember(); return; }
        if (step != Step.Fitting) return;
        string? error = null;
        try { Preview = Build(); if (kind is not (Kind.Straight or Kind.Olet)) Preview.Standard = Selected?.Row.Standard is string s && Specification.Names(s) ? s : ""; }
        catch (ArgumentException ex) { Preview = null; error = ex.Message; }
        primary.Enabled = Preview != null;

        double angle = Read(Entry.Angle), radius = Read(Entry.Radius);
        for (int i = 0; i < angles.Length; i++) Highlight(angles[i], angle == Angles[i]);
        Highlight(shortRadius, Math.Abs(radius - OD) < .01);
        Highlight(longRadius, Math.Abs(radius - OD * 1.5) < .01);
        bool second = kind == Kind.Reducer ? eccentric : faceFirst;
        Highlight(left, !second);
        Highlight(right, second);
        roll.Enabled = rotate.Enabled = kind != Kind.Reducer || eccentric;
        fields[Entry.PipeOD].Box.ReadOnly = kind == Kind.Flange && !faceFirst;
        if (kind == Kind.Tee) fields[Entry.OutletOD].Label.Text = fields[Entry.OutletOD].Box.AccessibleName = from == 3 ? "Run OD (mm)" : "Branch OD (mm)";
        for (int i = 0; i < 3; i++)
        {
            Highlight(connect[i], i + 1 == from);
            Highlight(proceed[i], i + 1 == to);
            proceed[i].Enabled = i + 1 != from;
        }
        bool mismatch = error == null && kind == Kind.Straight && !Connection.MatchingOD(Preview!.InletOD, port.OD!.Value);
        note.ForeColor = error == null && !mismatch ? Accent : Color.Firebrick;
        note.Text = error ?? (mismatch ? $"OD CHANGE   {Mm(port.OD)} → {Mm(Preview!.InletOD)}. {(Preview.Touches ? "The pipes meet with a step." : "The pipe walls do not touch.")} Place a Reducer first for a proper joint." : Hint());
        PreviewChanged?.Invoke();
    }

    private string Hint()
    {
        var row = Selected?.Row;
        if (kind == Kind.Straight) return "";
        if (kind == Kind.Olet) return $"The distance runs from the marked start of {Host!.Name} to the olet center. The pipe gets a hole with the olet ID, and the base closes it all around.";
        string size = row != null ? "From your table. Type any other value to make it custom. " :
            sizes.Items.Count == 1 ? "Your table has no row for this end. Enter your own dimensions. " : "Custom dimension. ";
        return size + kind switch
        {
            Kind.Flange when row?.Thickness == null => row == null ? "Bolt holes are not drawn." : "Check the flange thickness, because your table does not list it.",
            Kind.Gasket when row != null && row.Variant.StartsWith("O-ring", StringComparison.Ordinal) => "An O-ring sits in its groove. This flat ring adds its thickness to the route.",
            Kind.Gasket when row != null && row.Thickness == null => "Check the thickness, because your table does not list it.",
            Kind.Gasket when port!.Joint == null => "A gasket normally follows a flange.",
            Kind.Reducer when Preview!.Offset > 0 => $"Outlet offset {Text1(Preview.Offset * 10)} mm.",
            _ => ""
        };
    }

    private void Choose(Kind next)
    {
        if (port?.CanCreate != true) return;
        Note = "";
        if (center.Checked && next is not (Kind.Straight or Kind.Olet))
        {
            // Return to the Inventor message loop before opening a modal window.
            Safe.Later(this, () => { if (!IsDisposed && step == Step.Next) CenterRequested?.Invoke(next.ToString()); });
            return;
        }
        kind = next;
        Show(Step.Fitting);
    }

    private void Advance()
    {
        if (port?.CanCreate != true) return;
        if (step == Step.Start) { Note = ""; Show(Step.Next); return; }
        Recalculate();
        if (step == Step.Member) { if (Placement != null) PlaceRequested?.Invoke(Placement); return; }
        if (step != Step.Fitting || Preview == null) return;
        if (kind == Kind.Straight) lastLength = fields[Entry.Length].Box.Text;
        if (kind == Kind.Olet) OletRequested?.Invoke(Preview, !Single);
        else CreateRequested?.Invoke(Preview);
    }

    internal void DisplayMember(CatalogMember selected, string warning = "")
    {
        member = selected;
        memberWarning = warning;
        Show(Step.Member);
    }

    private void BeginMember()
    {
        memberName.Text = System.IO.Path.GetFileNameWithoutExtension(member!.FileName);
        inlets.Items.Clear();
        foreach (var end in member.Ports.OrderByDescending(p => p.Fits(port!))) inlets.Items.Add(end);
        if (inlets.Items.Count > 0) inlets.SelectedIndex = 0;
    }

    private void RefreshExits()
    {
        if (filling || step != Step.Member || member == null || inlets.SelectedItem is not CatalogPort inlet) return;
        filling = true;
        exits.Items.Clear();
        foreach (var outlet in Outlets(inlet)) exits.Items.Add(new CatalogPlacement(port!, member, inlet, outlet, 0).Describe(outlet));
        if (exits.Items.Count > 0) exits.SelectedIndex = 0;
        filling = false;
        bool mismatch = !inlet.Fits(port!);
        note.ForeColor = mismatch || memberWarning.Length > 0 ? Color.Firebrick : Accent;
        string warning = memberWarning.Length > 0 ? "WARNING   " + memberWarning : "";
        note.Text = mismatch ? $"OD MISMATCH   {Mm(port!.OD)} → {Mm(inlet.OD)}. Check the joint before placing." + (warning.Length > 0 ? "\n" + warning : "") : warning.Length > 0 ? warning : "Rings mark the ends. The arrow shows the next routing direction.";
        primary.Text = mismatch ? "Place anyway" : "Place fitting";
        Recalculate();
    }
    private List<CatalogPort> Outlets(CatalogPort inlet) => member!.Ports.FindAll(p => (p.Center - inlet.Center).Length > 1e-5);

    private void UpdateMember()
    {
        Placement = null;
        if (member != null && inlets.SelectedItem is CatalogPort inlet && exits.SelectedIndex >= 0 && Roll(out double turn))
            Placement = new CatalogPlacement(port!, member, inlet, Outlets(inlet)[exits.SelectedIndex], turn);
        primary.Enabled = Placement != null;
        PreviewChanged?.Invoke();
    }

    internal void ResetPreview(string reason)
    {
        port = null;
        Continuing = false;
        outer.Text = inner.Text = "—";
        message.Text = reason;
        Show(Step.Start);
    }

    private static string Mm(double? cm) => cm.HasValue ? Text1(cm.Value * 10) + " mm" : "—";

    internal void Display(Connection connection, bool continuing)
    {
        port = connection;
        Continuing = continuing;
        outer.Text = Mm(port.OD);
        inner.Text = Mm(port.ID);
        if (Single && Host != null)
        {
            kind = Kind.Olet;
            Show(Step.Fitting);
        }
        else Show(continuing ? Step.Next : Step.Start);
    }

    // While paused, Inventor belongs to the user. Every value stays in the window.
    internal void Pause(bool paused)
    {
        if (Paused == paused || IsDisposed) return;
        Paused = paused;
        ShowTitle();
        if (!paused && port == null) message.Text = "Select a circular edge on a flat, hollow end.";
    }
    private const string Waiting = "Paused. Measure or work in Inventor. Click this window to continue.";
    private void ShowTitle()
    {
        Text = title + (Paused ? "  (paused)" : "");
        if (Paused) message.Text = Waiting;
    }

    internal void Legend(string legend)
    {
        if (port == null) return;
        message.Text = Note.Length > 0 ? Note : Paused ? Waiting :
            !port.CanCreate ? "Select an end with two concentric circular edges." :
            step == Step.Next && port.Joint != null ? (port.Joint.Gasketed ? "Gasket face. Choose Flange to close the joint." : "Flange face. Choose Gasket or the mating Flange.") :
            step == Step.Next && !Continuing ? "Choose a Straight or a fitting." :
            port.Flipped ? "Flipped. Check clearance before placing." :
            legend.Length > 0 ? legend : Continuing ? "Choose the next component or finish." : "Check the arrow, then confirm.";
    }
}
