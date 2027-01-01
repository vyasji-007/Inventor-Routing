using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Routing;

internal static class RouteTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Near(double want, double got, string text) => Check(Math.Abs(want - got) < 1e-6, $"{text}: expected {want}, got {got}");
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static Connection Port(double od, double id, Joint? joint = null, XYZ center = default, XYZ? direction = null)
    {
        var port = (Connection)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Connection));
        void Put(string name, object? value) => (typeof(Connection).GetField(name, Any) ?? typeof(Connection).GetField($"<{name}>k__BackingField", Any))!.SetValue(port, value);
        Put("Center", center); Put("Direction", direction ?? new XYZ(0, 0, 1)); Put("OutwardKnown", true);
        Put("OD", (double?)(od / 10)); Put("ID", (double?)(id / 10)); Put("Joint", joint);
        return port;
    }
    private static IEnumerable<Control> Shown(RoutePanel p) => p.Controls.Cast<Control>().Where(c => c.Visible);
    internal static T Find<T>(RoutePanel p, string name) where T : Control => Shown(p).OfType<T>().Single(c => c.Text == name && c is not TextBox and not ComboBox || c.AccessibleName == name);
    internal static void Click(RoutePanel p, string text) { var b = Find<Button>(p, text); Check(b.Enabled, text + " is disabled"); b.PerformClick(); }
    private static ComboBox Sizes(RoutePanel p) => Find<ComboBox>(p, "Size");
    private static string Box(RoutePanel p, string name) => Find<TextBox>(p, name).Text;
    internal static Label NoteOf(RoutePanel p) => (Label)typeof(RoutePanel).GetField("note", Any)!.GetValue(p)!;
    internal static void Shot(RoutePanel p, string folder, string name)
    {
        if (folder.Length == 0) return;
        p.Location = default;
        for (int i = 0; i < 12; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
        using var image = new System.Drawing.Bitmap(p.Width, p.Height);
        using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(p.Left, p.Top, 0, 0, image.Size);
        image.Save(System.IO.Path.Combine(folder, name + ".png"));
    }
    internal static void Layout(RoutePanel p, string page)
    {
        var all = Shown(p).ToArray();
        foreach (var c in all)
        {
            Check(c.Left >= 0 && c.Right <= p.ClientSize.Width && c.Bottom <= p.ClientSize.Height, $"{page}: {c.AccessibleName ?? c.Text} is outside the window");
            foreach (var d in all) if (c != d && c is not Label && d is not Label) Check(!c.Bounds.IntersectsWith(d.Bounds), $"{page}: {c.Text} overlaps {d.Text}");
        }
    }

    internal static void Run(string folder)
    {
        Check(Table.All.Length == 751, "Rows: " + Table.All.Length);
        Check(Table.All.All(r => Rules.Standards.Any(s => r.Standard.StartsWith(s))), "A standard outside the list");
        using var panel = new RoutePanel(new Expressions(null!)) { Location = default };
        panel.Show();
        Segment? made = null;
        string asked = "";
        panel.CreateRequested += s => made = s;
        panel.CenterRequested += k => asked = k;
        void Open(Connection port, string kind) { panel.Display(port, true); Click(panel, kind); }

        // Every row appears for its pipe and makes a valid part with the row's own numbers.
        var used = new Dictionary<int, int>();
        int built = 0;
        void All(string kind, Connection port)
        {
            Open(port, kind);
            foreach (string side in kind == "Reducer" ? new[] { "Concentric", "Eccentric" } : new[] { "" })
            {
                if (side.Length > 0) Click(panel, side);
                foreach (var o in Sizes(panel).Items.OfType<Option>().ToArray())
                {
                    Sizes(panel).SelectedItem = o;
                    var s = panel.Preview;
                    Check(s != null, $"{kind} OD {port.OD * 10}: {o}: {NoteOf(panel).Text}");
                    Check(ReferenceEquals(Sizes(panel).SelectedItem, o), "The row did not stay selected: " + o);
                    used[o.Row.Row] = used.GetValueOrDefault(o.Row.Row) + 1;
                    built++;
                    var r = o.Row;
                    var exit = s!.Exit;
                    switch (kind)
                    {
                        case "Elbow":
                            Near(r.Radius!.Value / 10, s.Size, "Radius"); Near(r.Angle!.Value, s.AngleRadians * 180 / Math.PI, "Angle");
                            // Centre to end = straight end + R tan(angle / 2), measured from the two end planes.
                            if (r.Angle < 180) Near(r.StraightEnd / 10 + r.Radius.Value / 10 * Math.Tan(r.Angle.Value * Math.PI / 360), (s.End - (s.Inlet.Center + s.Inlet.Direction * (r.StraightEnd / 10 + r.Radius.Value / 10 * Math.Tan(r.Angle.Value * Math.PI / 360)))).Length, "Centre to end " + o);
                            break;
                        case "Reducer": Near(r.Length!.Value / 10, exit.Center.Z, "Length"); Near(o.OD2 / 10, exit.OD, "Outlet"); if (r.Eccentric) Near(Math.Abs(o.OD - o.OD2) / 20, exit.Center.X, "Offset"); break;
                        case "Tee": Near(r.Length!.Value / 10, s.Size, "Run"); Near(r.Height!.Value / 10, s.BranchHeight, "Height"); Check(s.FromPort == 3 == o.Turned, "Port of " + o); break;
                        case "Flange": Near(r.Outer!.Value / 10, exit.OD, "Flange OD"); Near(r.Inner!.Value / 10, exit.ID, "Bore"); break;
                        case "Gasket": Near(r.Outer!.Value / 10, exit.OD, "Gasket OD"); Near((r.Thickness ?? 2) / 10, exit.Center.Z, "Thickness"); break;
                    }
                    if (r.Wall is double wall && kind is "Elbow" or "Reducer" && !o.Turned && r.Wall != null) Near((o.OD - 2 * r.Wall.Value) / 10, s.InletID, "Inlet ID");
                }
            }
        }
        foreach (string kind in new[] { "Elbow", "Reducer", "Tee", "Flange" })
            foreach (double od in Table.All.Where(r => r.Type == kind).SelectMany(r => new[] { r.OD, r.OD2, r.ChartOD, r.ChartOD2 }).OfType<double>().Distinct())
                All(kind, Port(od, od * .9));
        foreach (var f in Table.All.Where(r => r.Type == "Flange")) All("Gasket", Port(f.Outer!.Value, f.Inner!.Value, new Joint(f.Outer.Value, f.Inner.Value, f.OD, f)));
        foreach (double od in Table.All.Where(r => r.Type == "Gasket").Select(r => r.OD).OfType<double>().Distinct()) All("Gasket", Port(od + 30, od - 3, new Joint(od + 30, od - 3, od)));
        foreach (var g in Table.All.Where(r => r.Standard == "ISO 2852")) All("Gasket", Port(g.Outer!.Value, g.Inner!.Value));
        var missing = Table.All.Where(r => !used.ContainsKey(r.Row)).ToArray();
        Console.WriteLine($"{built} selections, rows used: {used.Count} of 751. Not reachable: " + string.Join("; ", missing.Select(r => $"{r.Row} {r.Standard} {r.Variant} DN {r.DN}")));

        // The first row is ready at once. Any typed value makes it custom and keeps the rest.
        Open(Port(60.3, 54.5), "Elbow");
Check(Sizes(panel).SelectedItem is Option { Row: { Standard: "EN 10253-2", Angle: 90 } }, "First elbow: " + Sizes(panel).SelectedItem);
        Near(5.45, panel.Preview!.InletID, "The elbow takes over the pipe wall");
        string before = Box(panel, "Centerline radius (mm)");
        Shot(panel, folder, "elbow"); Layout(panel, "Elbow");
        Find<TextBox>(panel, "Bend angle (°)").Text = "37";
        Check((string)Sizes(panel).SelectedItem! == RoutePanel.Custom && Box(panel, "Centerline radius (mm)") == before && panel.Preview != null, "Custom elbow");
        Near(37, panel.Preview!.AngleRadians * 180 / Math.PI, "Typed angle");
        Near(5.45, panel.Preview.InletID, "Custom keeps the pipe bore");
        Shot(panel, folder, "elbow custom");
        Find<TextBox>(panel, "Centerline radius (mm)").Text = "10";
        Check(panel.Preview == null && !Find<Button>(panel, "Create elbow").Enabled, "A radius below OD/2 was accepted");
        Sizes(panel).SelectedIndex = 0;
        Check(panel.Preview != null && Box(panel, "Bend angle (°)") == "90", "Back to the table");
        Click(panel, "45°");
        Check(panel.Preview != null && Box(panel, "Bend angle (°)") == "45" && (string)Sizes(panel).SelectedItem! == RoutePanel.Custom, "45° has no EN 10253 row");
        Click(panel, "Create elbow");
        Check(made?.Kind == Kind.Elbow, "Create");
        Open(Port(53, 50), "Elbow");
        Click(panel, "45°");
        Check(Sizes(panel).SelectedItem is Option { Row.Angle: 45 }, "45° has a hygienic row");

        // A pipe without rows starts as custom.
        Open(Port(77.7, 70), "Elbow");
        Check(Sizes(panel).Items.Count == 1 && panel.Preview != null, "Unknown pipe");
        Open(Port(60.3, 54.5), "Reducer");
        Shot(panel, folder, "reducer"); Layout(panel, "Reducer");
        Find<TextBox>(panel, "Outlet OD (mm)").Text = "50";
        Click(panel, "Eccentric");
        Check((string)Sizes(panel).SelectedItem! == RoutePanel.Custom && Box(panel, "Outlet OD (mm)") == "50" && panel.Preview!.Offset > 0, "Custom eccentric reducer");

        // Tee ports. A reducing row turns round only when the pipe fits the other side.
        Open(Port(41, 38), "Tee");
        Shot(panel, folder, "tee"); Layout(panel, "Tee");
        var reducing = Sizes(panel).Items.OfType<Option>().First(o => o.Row.DN != o.Row.DN2 && !o.Turned);
        Sizes(panel).SelectedItem = reducing;
        foreach (int from in new[] { 1, 2, 3 }) foreach (int to in new[] { 1, 2, 3 })
            if (from != to)
            {
                Sizes(panel).SelectedIndex = 0;
                Click(panel, "Connect at port " + from);
                Click(panel, "Continue from port " + to);
                Check(panel.Preview is { } t && t.FromPort == from && t.ToPort == to, $"Ports {from} to {to}");
                Near(panel.Preview!.Exit.OD, 4.1, "Equal tee");
            }

        // Weld flange, gasket, mating flange.
        Open(Port(53, 50), "Flange");
        Shot(panel, folder, "flange"); Layout(panel, "Flange");
        Check(panel.Preview!.Next is { PipeOD: 53, Row: not null }, "Joint");
        Find<TextBox>(panel, "Flange thickness (mm)").Text = "12";
        Check(Sizes(panel).SelectedItem is Option && panel.Preview!.Thickness == 1.2, "Thickness is not in the table, so the row stays selected");
        var joint = panel.Preview!.Next!;
        var face = Port(joint.FlangeOD, joint.Bore, joint);
        panel.Display(face, true);
        foreach (string k in new[] { "Straight", "Elbow", "Reducer", "Tee" }) Check(!Find<Button>(panel, k).Enabled, k + " at a flange face");
        panel.Legend(""); Shot(panel, folder, "flange face"); Layout(panel, "Next");
        Click(panel, "Gasket");
        Check(Sizes(panel).SelectedItem is Option g1 && joint.Row!.Standard.StartsWith(g1.Row.Standard) && g1.Row.DN == 50, "Gasket pairing " + Sizes(panel).SelectedItem);
        Shot(panel, folder, "gasket"); Layout(panel, "Gasket");
        var next = panel.Preview!.Next!;
        Check(next.Gasketed && next.Row == joint.Row, "The gasket passes the joint on");
        Open(Port(71, 50, next), "Flange");
        Check(panel.Preview is { FaceFirst: true, Next: null } m && Math.Abs(m.Exit.OD - 5.3) < 1e-9 && Math.Abs(m.InletOD - joint.FlangeOD / 10) < 1e-9, "Mating flange");
        Check(Sizes(panel).SelectedItem is Option g2 && g2.Row.Standard == joint.Row!.Standard && g2.Row.Variant.Split(' ')[0] != joint.Row.Variant.Split(' ')[0], "Collar with groove " + Sizes(panel).SelectedItem);
        Check(Table.Face(joint.FlangeOD, joint.Bore)?.Row?.DN == 50, "Face recognised");
        Open(Port(60.3, 54.5), "Flange");
        Check(Sizes(panel).Items.Count == 1 && Box(panel, "Pipe OD (mm)") == "60.3" && panel.Preview == null, "EN 1092 is not in the table, so only custom remains");
        Find<TextBox>(panel, "Flange OD (mm)").Text = "165"; Find<TextBox>(panel, "Overall length (mm)").Text = "45"; Find<TextBox>(panel, "Flange thickness (mm)").Text = "18";
        Check(panel.Preview?.Next is { PipeOD: 60.3, Row: null }, "Custom flange " + NoteOf(panel).Text);
        Open(Port(165, 54.5, panel.Preview!.Next), "Flange");
        Check(Box(panel, "Pipe OD (mm)") == "60.3" && Box(panel, "Flange OD (mm)") == "165", "Custom mating flange keeps the joint sizes");

        // Content Center is off until the user checks it.
        panel.Display(Port(60.3, 54.5), true);
        panel.Legend(""); Shot(panel, folder, "next"); Layout(panel, "Free end");
        var center = Find<CheckBox>(panel, "Use Content Center");
        Check(!center.Checked, "Off by default");
        center.Checked = true;
        Click(panel, "Tee"); Application.DoEvents();
        Check(asked == "Tee", "Content Center request");
        center.Checked = false;
        // The window repeats the warning of the chosen part, next to an OD mismatch.
        string file = System.IO.Path.GetTempFileName();
        try
        {
            var member = (CatalogMember)Activator.CreateInstance(typeof(CatalogMember), Any, null, new object[] { file }, null)!;
            member.Ports.Add(new CatalogPort(default, new XYZ(0, 0, -1), 6.03, 5.45, 0, 1));
            member.Ports.Add(new CatalogPort(new XYZ(7.6, 0, 7.6), new XYZ(1, 0, 0), 6.03, 5.45, 0, 2));
            panel.DisplayMember(member);
            Check(NoteOf(panel).Text.StartsWith("Rings"), "No warning");
            panel.DisplayMember(member, "standard is not on your list; name or standard contains “Threaded”");
            Check(NoteOf(panel).Text.StartsWith("WARNING   standard is not") && panel.Placement != null, "Warning");
            panel.Display(Port(76.1, 72), true);
            panel.DisplayMember(member, "standard is not on your list; name or standard contains “Threaded”");
            Check(NoteOf(panel).Text.StartsWith("OD MISMATCH") && NoteOf(panel).Text.Contains("WARNING") && Find<Button>(panel, "Place anyway").Enabled, "Both warnings");
            Shot(panel, folder, "warning"); Layout(panel, "Warning");
        }
        finally { System.IO.File.Delete(file); }
        panel.Display(Port(60.3, 54.5), false); panel.Legend(""); Shot(panel, folder, "start"); Layout(panel, "Start");

        // A turned pipe direction gives the same part in the model.
        var tilted = Port(53, 50, null, new XYZ(1, 2, 3), new XYZ(1, 1, 0).Unit());
        var bend = Segment.Elbow(tilted, 70, 90, 40, 1.5, 30);
        Near(0, bend.OutletDirection.Dot(tilted.Direction), "90° outlet");
        Near(11 * Math.Sqrt(2), (bend.End - tilted.Center).Length, "End of a 90° bend with straight ends");
        Console.WriteLine("Routing window: every reachable row makes a valid part. Custom values, tee ports, flange joints and the Content Center checkbox work.");
        panel.Close();
    }
}
