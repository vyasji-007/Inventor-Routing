using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Routing;

// Olets, pipe diameters and the paused window.
internal static class OletTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Near(double want, double got, string text) => Check(Math.Abs(want - got) < 1e-6, $"{text}: expected {want}, got {got}");
    private static string Error(Action action) { try { action(); } catch (ArgumentException ex) { return ex.Message; } return ""; }

    internal static void Run(string folder)
    {
        // Every angle and direction: the olet starts on the pipe axis, points square to it and ends at radius + height.
        foreach (var along in new[] { new XYZ(0, 0, 1), new XYZ(1, 0, 0), new XYZ(0, -1, 0), new XYZ(1, 2, -3).Unit() })
            foreach (double angle in new[] { 0d, 37, 90, 180, 270, -45, 360 })
            {
                // The rim at the start of a pipe points backwards, out of the pipe.
                var start = RouteTest.Port(60.3, 54.5, null, new XYZ(5, 6, 7), along * -1);
                var o = Segment.Olet(start, 500, 120, angle, 21.3, 18.1, 25, 32);
                Near(0, o.OutletDirection.Dot(along), "Square to the pipe");
                var seat = start.Center + along * 12;
                Near(0, (o.Origin - seat).Length, "Distance along the pipe");
                Near(3.015 + 2.5, (o.End - seat).Length, "Height");
                Near(1, (o.End - seat).Unit().Dot(o.OutletDirection), "Outward");
                var turned = Segment.Olet(start, 500, 120, angle + 90, 21.3, 18.1, 25, 32);
                Near(0, turned.OutletDirection.Dot(o.OutletDirection), "Quarter turn");
                Near(1, o.OutletDirection.Cross(turned.OutletDirection).Dot(along), "Turns the same way as Edit Route Part");
            }
        var pipe = RouteTest.Port(60.3, 54.5);
        Check(Error(() => Segment.Olet(pipe, 500, 10, 0, 21.3, 18, 25, 32)).Contains("20.8 to 479.2"), "Over the start");
        Check(Error(() => Segment.Olet(pipe, 500, 495, 0, 21.3, 18, 25, 32)).Contains("fit on the pipe"), "Over the end");
        Check(Error(() => Segment.Olet(pipe, 500, 250, 0, 60.3, 50, 25, 60.3)).Contains("Tee"), "As large as the pipe");
        Check(Error(() => Segment.Olet(pipe, 500, 250, 0, 20, 20, 25, 30)).Contains("ID"), "No wall");
        Check(Error(() => Segment.Olet(pipe, 500, 250, 0, 20, 15, double.NaN, 30)).Contains("height"), "No height");
        Check(Error(() => Segment.Olet(pipe, 500, 250, 0, 58, 54, 25, 58)).Contains("hole in the pipe"), "Hole as large as the bore");
        Check(Error(() => Segment.Olet(pipe, 500, 250, 0, 30, 26, 25, 20)).Contains("base"), "Base smaller than the olet");
        foreach (var size in Table.Olets(60.3, 54.5))
        {
            double wide = Segment.OletBase(60.3, size.OD), inner = size.Wall is double t ? size.OD - 2 * t : Segment.Bore(pipe, size.OD / 10) * 10;
            var o = Segment.Olet(pipe, 500, 250, 0, size.OD, inner, Math.Max(25, size.OD), wide);
            Check(o.Blend > .01 && o.BaseOD / 2 + o.Blend < 3.015 && o.BaseOD >= o.OutletOD, "Shape of " + size);
            Check(o.Plain() is { Blend: 0 } p && p.Distance == o.Distance && (p.End - o.End).Length < 1e-12, "Without rounding");
        }

        // A cut pipe: olets before the cut stay, those behind it go to the second piece, one in the way stops the cut.
        Check(Server.AfterCut(100, 40, 40, 20, 1, "A") == null, "Before the cut");
        Near(20, Server.AfterCut(100, 40, 40, 80, 1, "A")!.Value, "Component takes its length out of the pipe");
        Near(40, Server.AfterCut(100, 40, 60, 80, 1, "A")!.Value, "Parts behind it move");
        Check(Error(() => Server.AfterCut(100, 40, 40, 50, 1, "Olet-001")).Contains("Olet-001"), "In the way");
        Check(Error(() => Server.AfterCut(100, 40, 40, 40, 1, "A")).Length > 0 && Error(() => Server.AfterCut(100, 40, 60, 40.5, 1, "A")).Length > 0, "On the cut");
        Check(RouteInfo.Tail("Elbow", new[] { ("Pipe", "Elbow"), ("Pipe", "Olet"), ("Elbow", "Pipe 2"), ("Pipe 2", "Olet 2"), ("Olet 2", "Valve") }).OrderBy(n => n).SequenceEqual(new[] { "Elbow", "Olet 2", "Pipe 2", "Valve" }), "Reroute keeps the olet of the kept pipe");

        // Straight: the length is typed and the diameter follows the connected end until another size is chosen.
        using var panel = new RoutePanel(new Expressions(null!)) { Location = default };
        panel.Show();
        Segment? made = null, olet = null;
        bool stay = false;
        panel.CreateRequested += s => made = s;
        panel.OletRequested += (s, k) => (olet, stay) = (s, k);
        var end = RouteTest.Port(60.3, 54.76543);
        panel.Display(end, true);
        Check(!RouteTest.Find<Button>(panel, "Olet").Enabled, "No olet without a pipe");
        RouteTest.Click(panel, "Straight");
        TextBox Field(string name) => RouteTest.Find<TextBox>(panel, name);
        ComboBox Sizes() => RouteTest.Find<ComboBox>(panel, "Size");
        string Note() => RouteTest.NoteOf(panel).Text;
        Check(panel.Preview == null && Field("Pipe OD (mm)").Text == "60.3", "Starts with the connected size");
        Field("Length (mm)").Text = "500";
        Check(Sizes().SelectedIndex == 0 && panel.Preview != null && Note() == "", "A length keeps the size: " + Note());
        Near(5.476543, panel.Preview!.InletID, "Full precision");
        RouteTest.Shot(panel, folder, "straight"); RouteTest.Layout(panel, "Straight");
        int sizes = 0;
        foreach (var o in Sizes().Items.OfType<Option>().ToArray())
        {
            Sizes().SelectedItem = o;
            Check(ReferenceEquals(Sizes().SelectedItem, o) && Field("Length (mm)").Text == "500", "Size and length stay: " + o);
            Check(panel.Preview != null, o + ": " + Note());
            Near(o.OD / 10, panel.Preview!.OutletOD, "OD of " + o);
            if (o.Wall is double t) Near(o.OD / 10 - t / 5, panel.Preview.InletID, "ID of " + o);
            Check(o.OD == 60.3 == !Note().Contains("OD CHANGE"), "Warning for " + o);
            Check((panel.Preview.InletID < 6.03 && panel.Preview.InletOD > 5.4765) != Note().Contains("not touch"), "Gap for " + o);
            sizes++;
        }
        Sizes().SelectedIndex = 0;
        Field("Pipe OD (mm)").Text = "63.5";
        Check((string)Sizes().SelectedItem! == RoutePanel.Custom && panel.Preview != null, "Custom OD");
        RouteTest.Shot(panel, folder, "straight other size"); RouteTest.Layout(panel, "Straight, other size");
        Field("Pipe ID (mm)").Text = "64";
        Check(panel.Preview == null && Note().Contains("smaller"), "ID above OD");
        Field("Pipe ID (mm)").Text = "57";
        RouteTest.Click(panel, "Create Straight");
        Near(6.35, made!.InletOD, "Created OD");
        Near(Math.PI / 4 * (6.35 * 6.35 - 5.7 * 5.7) * 50, made.Volume!.Value, "Volume");

        // The Olet button keeps the free end, even while Use Content Center is checked.
        var host = new HostPipe(RouteTest.Port(60.3, 54.5, null, new XYZ(0, 0, -50), new XYZ(0, 0, -1)), 50, "Straight-001:1");
        panel.Host = host;
        panel.Display(end, true);
        panel.Legend("");
        RouteTest.Shot(panel, folder, "next with olet"); RouteTest.Layout(panel, "Next");
        RouteTest.Find<CheckBox>(panel, "Use Content Center").Checked = true;
        RouteTest.Click(panel, "Olet");
        Check(panel.Preview is { Kind: Kind.Olet } first && Math.Abs(first.OutletOD - 2.13) < 1e-9 && Sizes().SelectedItem is Option { Row.DN: 15 }, "First olet " + Sizes().SelectedItem + Note());
        Near(25, panel.Preview!.Distance, "Middle of the pipe");
        Field("Distance along pipe (mm)").Text = "100";
        Field("Height above pipe (mm)").Text = "30";
        Field("Roll (degrees)").Text = "45";
        Check(Field("Base OD on pipe (mm)").Text == "31.95", "Base " + Field("Base OD on pipe (mm)").Text);
        Sizes().SelectedIndex = 1;
        Check(Field("Height above pipe (mm)").Text == "30", "A typed height stays");
        Sizes().SelectedIndex = 0;
        Check(Sizes().SelectedItem is Option && panel.Preview!.Distance == 10, "Place and height keep the size");
        RouteTest.Shot(panel, folder, "olet"); RouteTest.Layout(panel, "Olet");
        Field("Olet OD (mm)").Text = "20";
        Check((string)Sizes().SelectedItem! == RoutePanel.Custom && panel.Preview != null, "Custom olet");
        Field("Distance along pipe (mm)").Text = "499";
        Check(panel.Preview == null && !RouteTest.Find<Button>(panel, "Create olet").Enabled, "Off the pipe");
        Field("Distance along pipe (mm)").Text = "100";
        RouteTest.Click(panel, "Create olet");
        Check(olet?.Kind == Kind.Olet && stay && ReferenceEquals(olet.Inlet, host.Start), "The route continues from its own end");

        // While paused the values stay and can still be typed.
        panel.Pause(true);
        Check(panel.Text.EndsWith("(paused)") && Field("Distance along pipe (mm)").Text == "100", "Paused");
        Field("Distance along pipe (mm)").Text = "150";
        Near(15, panel.Preview!.Distance, "Typed while paused");
        RouteTest.Click(panel, "Back");
        Check(panel.Text.EndsWith("(paused)"), "Still paused");
        panel.Legend("");
        RouteTest.Shot(panel, folder, "paused"); RouteTest.Layout(panel, "Paused");
        panel.Pause(false);
        Check(!panel.Text.Contains("paused"), "Continues");

        // Add Olet from the ribbon goes on from the olet, and has no page behind it.
        panel.OnlyOlet = host.Start;
        panel.Display(host.Start, true);
        Check(panel.Preview?.Kind == Kind.Olet && RouteTest.Find<Button>(panel, "Cancel").Enabled, "Opens on the olet page");
        RouteTest.Layout(panel, "Add Olet");
        RouteTest.Click(panel, "Create olet");
        Check(!stay, "The route continues from the olet");
        panel.Host = null;
        panel.Display(RouteTest.Port(21.3, 18.1), true);
        Check(RouteTest.Find<Button>(panel, "Straight").Enabled && !RouteTest.Find<Button>(panel, "Olet").Enabled, "After the olet");
        panel.OnlyOlet = null;
        panel.ResetPreview("Select");
        panel.Pause(true); panel.Legend("");
        RouteTest.Shot(panel, folder, "paused start"); RouteTest.Layout(panel, "Paused start");
        panel.Close();
        Console.WriteLine($"PASS olets at every angle, {sizes} pipe sizes, custom diameters, cut pipes with olets and the paused window.");
    }
}
