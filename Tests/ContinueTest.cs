using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Inventor;
using Routing;
using Point = System.Drawing.Point;
using TextBox = System.Windows.Forms.TextBox;
using Application = System.Windows.Forms.Application;

// Continue Route and Insert Inline: open ends, flange faces, pipe cuts and branched routes.
internal static class ContinueTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Near(double want, double got, string text) => Check(Math.Abs(want - got) < 1e-6, $"{text}: expected {want}, got {got}");
    private static string Error(Action action) { try { action(); } catch (Exception ex) { return ex.Message; } return ""; }
    private static readonly XYZ Z = new(0, 0, 1), X = new(1, 0, 0);

    // Millimetres along an axis.
    private static Ring At(double z, int side, double od, double id, bool bolted = false) => new(Z * (z / 10), Z * side, od / 10, id / 10, bolted);

    internal static void Run(string? folder)
    {
        Ends();
        Faces();
        Cuts();
        Branches();
        Turns();
        Dialog(folder);
        Console.WriteLine("PASS open ends, flange faces, pipe cuts, branched routes and the Insert Inline window.");
    }

    // A weld-neck flange with a raised face, as Content Center draws it: DN 50, bore 54.5, raised face 102 x 2, disc 165 x 18.
    private static Ring[] Neck() => new[] { At(0, -1, 60.3, 54.5), At(27, -1, 74, 60.3), At(27, -1, 165, 74, true), At(43, 1, 165, 102, true), At(45, 1, 102, 54.5) };

    private static void Ends()
    {
        var pipe = OpenEnds.Outer(new[] { At(0, -1, 60.3, 54.5), At(500, 1, 60.3, 54.5) });
        Check(pipe.Length == 2, "A pipe has two ends");
        var neck = OpenEnds.Outer(Neck());
        Check(neck.Length == 2 && neck.Any(r => Math.Abs(r.OD - 10.2) < 1e-9) && neck.Any(r => Math.Abs(r.OD - 6.03) < 1e-9), "A raised-face flange has its face and its pipe end: " + string.Join(", ", neck.Select(r => r.OD)));
        // Two flanged halves bolted together inside a valve.
        var valve = OpenEnds.Outer(new[] { At(0, -1, 102, 50), At(2, -1, 165, 102, true), At(100, 1, 165, 50, true), At(100, -1, 165, 50, true), At(200, 1, 102, 50) });
        Check(valve.Length == 2 && valve.All(r => Math.Abs(r.OD - 10.2) < 1e-9), "The joint inside a valve is not an end");
        var tee = OpenEnds.Outer(new[] { At(0, -1, 60.3, 54.5), At(120, 1, 60.3, 54.5), new Ring(new XYZ(6, 0, 6), X, 6.03, 5.45) });
        Check(tee.Length == 3, "A tee has three ends");
        // Both ends of a U-bend face the same way.
        var bend = OpenEnds.Outer(new[] { At(0, -1, 60.3, 54.5), new Ring(new XYZ(15, 0, .5), Z * -1, 6.03, 5.45) });
        Check(bend.Length == 2, "A U-bend keeps both ends");
    }

    private static void Faces()
    {
        var neck = Neck();
        var face = OpenEnds.Flange(neck, Z * 4.5, Z, 10.2, true, false);
        Check(face != null, "The raised face is a flange face");
        Near(165, face!.FlangeOD, "Flange OD from the bolting face");
        Near(54.5, face.Bore, "Bore");
        Near(60.3, face.PipeOD!.Value, "Pipe OD from the other end");
        Check(OpenEnds.Flange(neck, default, Z * -1, 6.03, true, true) == null, "The pipe end of a flange takes a pipe");
        var valve = new[] { At(0, -1, 102, 50), At(2, -1, 165, 102, true), At(198, 1, 165, 102, true), At(200, 1, 102, 50) };
        var end = OpenEnds.Flange(valve, Z * 20, Z, 10.2, false, false);
        Check(end != null && end.PipeOD == null && Math.Abs(end.FlangeOD - 165) < 1e-6, "A flanged valve ends in a flange face without a pipe size");
        Check(OpenEnds.Flange(new[] { At(0, -1, 60.3, 54.5), At(500, 1, 60.3, 54.5) }, Z * 50, Z, 6.03, false, false) == null, "A pipe end is not a flange face");
        // A plate behind a long stub is not the face of the stub.
        Check(OpenEnds.Flange(new[] { At(0, -1, 165, 60.3, true), At(10, 1, 165, 60.3, true), At(60, 1, 60.3, 54.5) }, Z * 6, Z, 6.03, false, false) == null, "A stub stays a pipe end");
        // A saved flange without modelled holes, and one whose groove splits the face in two rings.
        Check(OpenEnds.Flange(new[] { At(0, -1, 60.3, 54.5), At(45, 1, 165, 54.5) }, Z * 4.5, Z, 16.5, true, true) != null, "A saved flange without holes is a flange");
        var groove = OpenEnds.Flange(new[] { At(0, -1, 53, 50), At(20, 1, 94, 70, true), At(20, 1, 60, 50) }, Z * 2, Z, 9.4, true, false);
        Check(groove != null && Math.Abs(groove.Bore - 50) < 1e-6 && Math.Abs(groove.FlangeOD - 94) < 1e-6, "A groove does not hide the bore");
    }

    private static void Cuts()
    {
        void Is(double first, double second, (double First, double Second) got, string text) { Near(first, got.First, text); Near(second, got.Second, text); }
        Is(20, 17, Segment.Cut(50, 13, 20, false, true), "From the start, parts after it stay");
        Is(17, 20, Segment.Cut(50, 13, 20, true, true), "From the end, parts after it stay");
        Is(20, 30, Segment.Cut(50, 13, 20, false, false), "From the start, parts after it move");
        Is(30, 20, Segment.Cut(50, 13, 20, true, false), "From the end, parts after it move");
        Check(Error(() => Segment.Cut(50, 13, 40, false, true)).Contains("130 mm long, but only 100 mm"), "A component that does not fit is refused");
        Is(40, 10, Segment.Cut(50, 13, 40, false, false), "The same component fits when the parts after it move");
        foreach (double d in new[] { 0, -1, 50, 60, double.NaN }) Check(Error(() => Segment.Cut(50, 1, d, false, false)).StartsWith("Enter a distance"), "Refused distance " + d);
    }

    private static void Branches()
    {
        var line = new[] { ("Pipe", "Elbow"), ("Elbow", "Tee"), ("Tee", "Run"), ("Tee", "Branch"), ("Branch", "Flange") };
        Check(RouteInfo.Tail("Branch", line).SequenceEqual(new[] { "Branch", "Flange" }), "Only one branch of the tee is replaced");
        Check(RouteInfo.Tail("Run", line).SequenceEqual(new[] { "Run" }), "The other branch");
        Check(RouteInfo.Tail("Tee", line).Length == 4, "Everything after the elbow");
        foreach (var (first, links, text) in new[] { ("Pipe", line, "first part"), ("Other", line, "unknown part"), ("B", new[] { ("A", "B"), ("B", "C"), ("C", "B") }, "loop"), ("B", new[] { ("A", "B"), ("C", "D") }, "two routes") })
            Check(Error(() => RouteInfo.Tail(first, links)).Length > 0, "Refused: " + text);
    }

    private static void Turns()
    {
        var to = new XYZ(1, 2, 3).Unit();
        foreach (var from in new[] { Z, X, to, to * -1 })
        {
            Check((Server.Turn(from, from, to) - to).Length < 1e-9, "The direction arrives");
            var side = Segment.Transverse(from, 25);
            Near(1, Server.Turn(side, from, to).Length, "Length is kept");
            Near(0, Server.Turn(side, from, to).Dot(to), "Right angle is kept");
        }
    }

    private static void Dialog(string? folder)
    {
        var top = Fake.Make<AssemblyDocument>("top");
        var places = new[] { "Between Straight-001:1 and Elbow-001:1   ·   OD 60.3 mm", "Along Straight-001:1, distance from its start", "Along Straight-001:1, distance from Elbow-001:1" };
        using var dialog = new RouteDialog(top, "Insert Inline", 290) { StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
        Exception? failure = null;
        dialog.Shown += (_, _) =>
        {
            try
            {
                System.Collections.Generic.IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(k => All(k).Prepend(k));
                var where = All(dialog).OfType<ComboBox>().Single();
                var field = All(dialog).OfType<TextBox>().Single();
                var stay = All(dialog).OfType<CheckBox>().Single();
                var go = All(dialog).OfType<Button>().Single(b => b.Text == "Continue");
                Check(go.Enabled && !field.Enabled && !stay.Enabled, "A joint needs no distance");
                where.SelectedIndex = 1;
                Check(!go.Enabled && field.Enabled && stay.Enabled && stay.Checked, "A pipe asks for a distance");
                foreach (var (text, ok) in new[] { ("0", false), ("500", false), ("abc", false), ("200", true) }) { field.Text = text; Check(go.Enabled == ok, "Distance " + text); }
                Application.DoEvents();
                foreach (var c in All(dialog).Where(c => c.Visible && c is not Panel)) Check(c.Parent!.ClientRectangle.Contains(c.Bounds), "Cut off: " + c.GetType().Name + " " + c.Text);
                if (folder != null)
                {
                    System.Threading.Thread.Sleep(150);
                    using var picture = new Bitmap(dialog.Width, dialog.Height);
                    using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(dialog.Location, Point.Empty, dialog.Size);
                    picture.Save(System.IO.Path.Combine(folder, "insert.png"), ImageFormat.Png);
                }
                go.PerformClick();
            }
            catch (Exception ex) { failure = ex; dialog.Close(); }
        };
        bool accepted = dialog.Position(null!, places, new double?[] { null, 500, 500 }, out int place, out double distance, out bool keep);
        if (failure != null) throw failure;
        Check(accepted && place == 1 && distance == 200 && keep, "The window returns the choice");
    }
}
