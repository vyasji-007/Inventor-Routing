using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Inventor;
using Routing;
using Columns = Routing.Columns;

// Finish: choosing Content Center sizes from the saved list, and placing them without moving the route.
internal static class ReplaceTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Near(double want, double got, string text) => Check(Math.Abs(want - got) < 1e-6, $"{text}: expected {want}, got {got}");

    // Every elbow, tee and reducer of the table must find its own standard, size and angle in a library with the same families.
    internal static void Matches(Library library)
    {
        var clock = Stopwatch.StartNew();
        int count = 0, exact = 0;
        foreach (var r in Table.All.Where(r => r.Type is "Elbow" or "Tee" or "Reducer" && r.OD != null))
        {
            double other = r.OD2 ?? r.OD!.Value, od = Math.Max(r.OD!.Value, other), od2 = Math.Min(r.OD.Value, other);
            double[][] sizes = r.Type switch
            {
                "Elbow" => new[] { new[] { r.Radius!.Value, r.Radius.Value * Math.Tan(Math.Min(r.Angle!.Value, 170) * Math.PI / 360) + r.StraightEnd } },
                "Tee" => new[] { new[] { r.Length!.Value, r.Length.Value / 2 }, new[] { r.Height!.Value } },
                _ => new[] { new[] { r.Length!.Value } }
            };
            var want = new Want(r.Type, od, od2, r.Wall ?? 2, r.Angle ?? 0, r.Eccentric, new[] { r.Standard }, sizes);
            var found = Matcher.Rank(library, want);
            Check(found.Length > 0, "No match for " + want + " row " + r.Row + ": " + string.Join("; ", library.Families.Where(f => f.Type == r.Type && r.Standard.StartsWith(f.Standard)).Select(f => f.Name + " " + f.Map + " " + string.Join(" / ", Columns.Read(library.Table(f), f.Map, f.Type).Take(3)))));
            var best = found[0];
            var size = Columns.Read(library.Table(best.Family), best.Family.Map, best.Family.Type).Single(s => s.Id == best.Row);
            Check(Math.Abs(size.OD!.Value - od) < .061 && Math.Abs((size.OD2 ?? size.OD.Value) - od2) < .061, $"Wrong OD for {want}: {size}");
            Check(best.Family.Name.Contains(r.Standard), $"Wrong standard for {want}: {best.Family.Name}");
            if (r.Type == "Elbow") Check(best.Family.Name.Contains(r.Angle + "°"), $"Wrong angle for {want}: {best.Family.Name}");
            if (r.Type == "Reducer") Check(!best.Family.Name.Contains(r.Eccentric ? "Concentric" : "Eccentric"), $"Wrong shape for {want}: {best.Family.Name}");
            // Some stand-in families list no radius. When a row with the best wall does have it, that row comes first.
            bool Sized(Candidate c)
            {
                var table = library.Table(c.Family);
                return table.Rows.Single(x => x.Id == c.Row).Values.Select((v, i) => Columns.Millimetres(v, table.Columns[i].Units)).Any(v => v is double d && sizes[0].Any(s => Math.Abs(s - d) <= .6));
            }
            Check(Sized(best) || !found.Any(c => c.Wall == best.Wall && Sized(c) && c.Family.Name.Contains(r.Standard)), $"A better size exists for {want}: {best.Family.Name}");
            if (Sized(best)) exact++;
            count++;
        }
        Check(Matcher.Rank(library, new Want("Elbow", 61.7, 61.7, 2, 90, false, new string[0], new[] { new[] { 76d } })).Length == 0, "An unknown OD matches nothing");
        Check(Matcher.Rank(library, new Want("Elbow", 60.3, 60.3, 2, 37, false, new string[0], new[] { new[] { 76d } })).Length == 0, "An unknown angle matches nothing");
        Console.WriteLine($"PASS {count} fittings, {exact} with their exact length, matched with the saved list in {clock.ElapsedMilliseconds} ms.");
    }

    private static readonly XYZ Z = new(0, 0, 1);
    private static Connection Port(double od, double id, XYZ center, XYZ direction)
    {
        var port = (Connection)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Connection));
        void Put(string name, object value) => (typeof(Connection).GetField(name, Any) ?? typeof(Connection).GetField($"<{name}>k__BackingField", Any))!.SetValue(port, value);
        Put("Center", center); Put("Direction", direction); Put("OD", od / 10); Put("ID", id / 10); Put("OutwardKnown", true);
        return port;
    }
    private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

    // The fabricated part in the route, and the library part in its own, differently turned coordinates.
    // Stand-ins for a flange in the main assembly, with its pipe end at x = 10 cm.
    private static void Meets()
    {
        Point P(double x, double y, double z) => Fake.Make<Point>("Point", ("X", () => x), ("Y", () => y), ("Z", () => z));
        UnitVector V(double x, double y, double z) => Fake.Make<UnitVector>("Vector", ("X", () => x), ("Y", () => y), ("Z", () => z));
        ComponentOccurrence Part(double at, UnitVector normal)
        {
            var circle = Fake.Make<Circle>("Circle", ("Center", () => P(at, 0, 0)), ("Normal", () => normal));
            var body = Fake.Make<SurfaceBody>("Body", ("IsSolid", () => true), ("Edges", () => Fake.List<Edges>(new[] { Fake.Make<Edge>("Edge", ("Geometry", () => circle)) })));
            return Fake.Make<ComponentOccurrence>("Flange", ("Suppressed", () => false), ("DefinitionDocumentType", () => DocumentTypeEnum.kPartDocumentObject),
                ("RangeBox", () => Fake.Make<Box>("Box", ("MinPoint", () => P(10, -9, -9)), ("MaxPoint", () => P(18, 9, 9)))), ("SurfaceBodies", () => Fake.List<SurfaceBodies>(new[] { body })));
        }
        XYZ x = new(1, 0, 0);
        Check(OpenEnds.Meets(Part(10, V(-1, 0, 0)), new XYZ(10, 0, 0), x) && OpenEnds.Meets(Part(10, V(1, 0, 0)), new XYZ(9.995, 0, 0), x), "The end touches the flange");
        Check(!OpenEnds.Meets(Part(10, V(-1, 0, 0)), new XYZ(8.76, 0, 0), x), "12.4 mm away");
        Check(!OpenEnds.Meets(Part(12, V(1, 0, 0)), new XYZ(10, 0, 0), x) && !OpenEnds.Meets(Part(10, V(0, 1, 0)), new XYZ(10, 0, 0), x), "Another circle");
    }
    private static FitEnd[] Need(Segment s, params bool[] free)
    {
        var ends = s.Ends;
        return ends.Select((e, i) => new FitEnd(s.World(e.Center), s.Turn(e.Normal), e.OD, free[i])).ToArray();
    }
    private static CatalogPort[] Have(Segment s) => s.Ends.Reverse().Select((e, i) => new CatalogPort(s.World(e.Center), s.Turn(e.Normal), e.OD, e.ID, 0, i + 1)).ToArray();

    internal static void Swaps()
    {
        var here = Port(60.3, 56.3, new XYZ(3, -4, 12), new XYZ(1, 2, -2).Unit());
        var there = Port(60.3, 56.3, new XYZ(0, 7, 1), new XYZ(0, 1, 0));
        void Is(Swap? swap, FitEnd[] need, string text, params double[] shift)
        {
            Check(swap != null, text + ": nothing found");
            for (int i = 0; i < need.Length; i++)
            {
                Near(shift[i], swap!.Shift[i], $"{text}: end {i + 1}");
                Check((swap.At(swap.Ports[i].Center) - need[i].Center - need[i].Normal * shift[i]).Length < 1e-6 && (swap.Rotate(swap.Ports[i].Normal) - need[i].Normal).Length < 1e-6, text + ": position");
            }
            Near(1, swap!.Rotate(new XYZ(1, 0, 0)).Cross(swap.Rotate(new XYZ(0, 1, 0))).Dot(swap.Rotate(Z)), text + ": not mirrored");
        }
        Segment Elbow(Connection port, double radius, double angle, double roll) => Segment.Elbow(port, radius, angle, 0, 2, roll);

        var need = Need(Elbow(here, 76, 90, 35), true, true);
        Is(Swap.Find(need, Have(Elbow(there, 76, 90, 110)), out _), need, "Same elbow", 0, 0);
        Is(Swap.Find(need, Have(Elbow(there, 90, 90, 110)), out _), need, "Longer elbow", 1.4, 1.4);
        need = Need(Elbow(here, 76, 45, 35), true, true);
        double less = -1.6 * Math.Tan(Math.PI / 8);
        Is(Swap.Find(need, Have(Elbow(there, 60, 45, 10)), out _), need, "Shorter 45° elbow", less, less);
        Check(Swap.Find(need, Have(Elbow(there, 60, 90, 10)), out bool shape) == null && !shape, "Another angle is another shape");
        Check(Swap.Find(Need(Elbow(here, 76, 45, 35), true, false), Have(Elbow(there, 60, 45, 10)), out shape) == null && shape, "A flange next to the elbow cannot move");
        need = Need(Elbow(here, 76, 45, 35), false, false);
        Is(Swap.Find(need, Have(Elbow(there, 76, 45, 10)), out _), need, "The same length fits between flanges", 0, 0);
        need = Need(Elbow(here, 76, 180, 35), true, true);
        Is(Swap.Find(need, Have(Elbow(there, 76, 180, 10)), out _), need, "U-bend", 0, 0);
        Check(Swap.Find(need, Have(Elbow(there, 90, 180, 10)), out _) == null, "A wider U-bend would move the route");

        foreach (bool eccentric in new[] { false, true })
        {
            Segment Reducer(Connection port, double length, double roll) => Segment.Reducer(port, length, 48.3, 2, 2, eccentric, roll);
            need = Need(Reducer(here, 70, 50), true, true);
            Is(Swap.Find(need, Have(Reducer(there, 80, 5)), out _), need, "Reducer, pipe after it", 0, 1);
            need = Need(Reducer(here, 70, 50), true, false);
            Is(Swap.Find(need, Have(Reducer(there, 80, 5)), out _), need, "Reducer, pipe before it", 1, 0);
            Check(Swap.Find(Need(Reducer(here, 70, 50), false, false), Have(Reducer(there, 80, 5)), out shape) == null && shape, "Reducer between flanges");
        }
        Check(Swap.Find(Need(Segment.Reducer(here, 70, 48.3, 2, 2, true, 0), true, true), Have(Segment.Reducer(there, 70, 48.3, 2, 2, false, 0)), out _) == null, "Concentric does not replace eccentric");

        // An automatic route from OD 73 to OD 114.3: the fabricated reducer is 114 mm long and the one of Content Center 101.6 mm.
        // At the target the end stays, and the pipe before it grows by 12.4 mm.
        need = Need(Segment.Reducer(here, 114, 114.3, 5, 6, false, 0), true, false);
        Is(Swap.Find(need, Have(Segment.Reducer(there, 101.6, 114.3, 5, 6, false, 0)), out _), need, "Reducer at the target", -1.24, 0);
        Meets();

        foreach (var (from, to) in new[] { (1, 2), (1, 3), (3, 1) })
        {
            Segment Tee(Connection port, double run, double height, double roll) => Segment.Tee(port, run, height, 60.3, 2, 2, from, to, roll);
            need = Need(Tee(here, 128, 64, 20), true, true, true);
            Is(Swap.Find(need, Have(Tee(there, 128, 64, 70)), out _), need, "Tee " + from + to, 0, 0, 0);
            var swap = Swap.Find(need, Have(Tee(there, 140, 64, 70)), out _);
            Check(swap != null, "Longer tee " + from + to);
            Near(1.2, swap!.Shift.Sum(), "Both run ends of a longer tee move");
        }
        var small = Segment.Tee(here, 128, 57, 48.3, 2, 2, 1, 2, 20);
        need = Need(small, true, true, true);
        Is(Swap.Find(need, Have(Segment.Tee(there, 128, 57, 48.3, 2, 2, 1, 3, 200)), out _), need, "Reducing tee", 0, 0, 0);
        Check(Swap.Find(need, Have(Segment.Tee(there, 128, 57, 60.3, 2, 2, 1, 2, 0)), out _) == null, "An equal tee does not replace a reducing tee");
        Console.WriteLine("PASS replacements keep every axis, and only a pipe next to them changes its length.");
    }
}
