using System;
using System.Linq;

namespace Routing;

internal static class FinishTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static CatalogPort Port(XYZ point, XYZ normal, double od = 4.24, double id = 3.72) =>
        new CatalogPort(point, normal, od, id, 0, 1);
    internal static void Run()
    {
        var x = new XYZ(1, 0, 0);
        var y = new XYZ(0, 1, 0);
        var z = new XYZ(0, 0, 1);
        var start = Port(default, z * (-1));
        var elbow = new[] { start, Port(new XYZ(6, 0, 6), x) };
        var reducer = new[] { start, Port(z * 10, z, 2.13, 1.81) };
        var tee = new[] { start, Port(z * 10, z), Port(new XYZ(5, 0, 5), x) };
        var flange = new[] { start, Port(z * 2, z, 8, 3.72) };
        var eccentric = new[] { start, Port(new XYZ(1.055, 0, 10), z, 2.13, 1.73) };
        Require(FinishPolicy.Relevant("DIN", " din ") && FinishPolicy.Relevant("", "ISO") &&
            !FinishPolicy.Relevant("DIN", "ISO") && !FinishPolicy.Relevant("DIN", "ASME") &&
            !FinishPolicy.Relevant("DIN", ""), "Organization filtering failed");
        int cases = 0;
        foreach (var fitting in new[] { elbow, reducer, tee, flange, eccentric })
            for (int i = 0; i < 36; i++)
            {
                var n = new XYZ(.1 + i, .3 - i, 3).Unit();
                var u = Segment.Transverse(n, i * 10);
                var v = n.Cross(u);
                XYZ Rotate(XYZ pt) => u * pt.X + v * pt.Y + n * pt.Z;
                var moved = fitting.Reverse().Select(p => Port(new XYZ(140, -70, 5) + Rotate(p.Center), Rotate(p.Normal), p.OD, p.ID - .12)).ToArray();
                var map = Fit.Find(fitting, moved);
                Require(map != null, "Compatible rotated member rejected");
                var solved = fitting.Select(p => Port(map!.At(p.Center), map.Rotate(p.Normal), p.OD, p.ID)).ToArray();
                Require(Fit.Coincident(solved, moved), "Unverified transform");
                cases++;
            }
        Console.WriteLine("PASS " + cases + " rotated fittings with reversed port order, translated centers and different IDs.");
        Require(Fit.Find(tee, elbow) == null, "Missing branch");
        Require(Fit.Find(eccentric, reducer) == null, "Eccentricity ignored");
        Require(Fit.Find(new[] { start, Port(z * 9, z, 2.13) }, reducer) == null, "Wrong spacing");
        Require(Fit.Find(new[] { start, Port(z * 10, z, 2.15) }, reducer) == null, "Wrong outlet OD");
        Require(Fit.Find(new[] { start, Port(z * 10, x, 2.13) }, reducer) == null, "Wrong outlet axis");
        Require(Fit.Find(new[] { start, Port(z * 10, z, double.NaN) }, reducer) == null, "Invalid diameter");
        Require(Fit.Find(new[] { start, Port(z * 10, z, 2.13, 1.99) }, reducer) != null, "ID used for matching");
        Require(!Fit.Coincident(new[] { start, start }, reducer), "Ambiguous port");
        Require(!Fit.Eligible("Straight") && !Fit.Eligible("Inline") && !Fit.Eligible("Valve") && !Fit.Eligible("Content"), "Protected component selected");
        Require(Fit.Eligible("Tee") && Fit.Eligible("Flange") && Fit.Eligible("Reducer") && Fit.Eligible("Elbow"), "Fitting excluded");
        Console.WriteLine("PASS branch count, offset, spacing, OD, axis and protected parts.");
        foreach (bool finish in new[] { true, false })
            foreach (bool cancel in new[] { true, false })
                foreach (bool complete in new[] { true, false })
                    foreach (int matches in new[] { 0, 1, 2 })
                        Require(FinishPolicy.Allow(finish, cancel, matches, complete) == (finish && !cancel && complete && matches == 1), "Unsafe replacement gate");
        Require(FinishPolicy.Category("Tube & Pipe:Fittings:Elbows", "Elbow") && !FinishPolicy.Category("Valves", "Tee"), "Wrong category");
        Require(FinishPolicy.Category("Tube & Pipe:Fittings:Tees:Reduced Tees","Tee") &&
            FinishPolicy.Category("Tube & Pipe:Fittings:Elbows:Street Elbows","Elbow") &&
            !FinishPolicy.Category("Structural Shapes:Tees","Tee") &&
            !FinishPolicy.Category("Fasteners:Nuts:Hex - Flanged","Flange"),"Fitting group leak");
        foreach(var name in new[]{"Fasteners","Structural Shapes","Features","IDF","Other Parts","Shaft Parts","Sheet Metal"})
            Require(CatalogIndex.ExcludedPath("Company:"+name.ToUpperInvariant()+":Elbows") &&
                !FinishPolicy.Category(name+":Elbows","Elbow"),"Excluded branch "+name);
        Require(CatalogIndex.Skip("Translated","{E4DA775C-781D-43D5-AF7C-5136215CF5A6}") &&
            !CatalogIndex.ExcludedPath("Tube & Pipe:Fittings:Tees") && !CatalogIndex.Skip("Other Parts Co."),
            "Incorrect category exclusions");
        Console.WriteLine("PASS seven excluded category branches, translated stock identifiers and exact names.");
        Require(FinishPolicy.ValidInput("Length / 2 + 10 mm") && !FinishPolicy.ValidInput(" ") &&
            !FinishPolicy.ValidInput("1\n2") && !FinishPolicy.ValidInput(new string('a', 513)), "Expression input bounds");
        Console.WriteLine("PASS explicit Finish, cancellation, ambiguous or incomplete search and fx input bounds.");
    }
}
