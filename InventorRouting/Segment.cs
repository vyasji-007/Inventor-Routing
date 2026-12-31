using System;

namespace Routing;

internal enum Kind { Straight, Elbow, Reducer, Tee, Flange, Gasket }

// One end of a fabricated part in part coordinates. The normal points out of the part.
internal readonly record struct PartEnd(XYZ Center, XYZ Normal, double OD, double ID, int Number);

// The dimensions of one fabricated part. Arguments are millimetres, properties are centimetres as in Inventor.
// The part's local Z enters at the connected end. A bend, branch or offset points along local X.
internal sealed class Segment
{
    internal Kind Kind { get; }
    internal Connection Inlet { get; }
    internal XYZ LocalX { get; }
    internal double InletOD { get; private init; }
    internal double InletID { get; private init; }
    internal double OutletOD { get; private init; }
    internal double OutletID { get; private init; }
    // Length along local Z. For an elbow, the centreline radius.
    internal double Size { get; private init; }
    internal double AngleRadians { get; private init; }
    internal double StraightEnd { get; private init; }
    internal double Offset { get; private init; }
    internal double Thickness { get; private init; }
    internal bool FaceFirst { get; private init; }
    // Tee ports: 1 and 2 are the ends of the run, 3 is the branch in its middle.
    internal double BranchHeight { get; private init; }
    internal int FromPort { get; private init; } = 1;
    internal int ToPort { get; private init; } = 2;
    internal double RunOD { get; private init; }
    internal double RunID { get; private init; }
    internal double BranchOD { get; private init; }
    internal double BranchID { get; private init; }
    // For the part that closes a flange joint, or null at a pipe end.
    internal Joint? Next { get; private init; }

    // The table standard of the chosen size, for the replacement on Finish.
    internal string Standard { get; set; } = "";

    internal string Prefix => Kind.ToString();
    internal bool EntersBranch => FromPort == 3;
    internal bool RequiresRoll => Kind is Kind.Elbow or Kind.Tee || Offset > 0;
    internal double Crossing => EntersBranch ? BranchHeight : Size / 2;
    internal XYZ Turn(XYZ v) => LocalX * v.X + Inlet.Direction.Cross(LocalX) * v.Y + Inlet.Direction * v.Z;
    internal XYZ World(XYZ p) => Inlet.Center + Turn(p);
    internal XYZ End => World(Exit.Center);
    internal XYZ OutletDirection => Turn(Exit.Normal);
    internal PartEnd Exit => Kind == Kind.Tee ? Array.Find(Ends, e => e.Number == ToPort) : Ends[1];
    internal XYZ ArcPoint(double a) => World(new XYZ(Size * (1 - Math.Cos(a)), 0, StraightEnd + Size * Math.Sin(a)));

    // The first end is the inlet.
    internal PartEnd[] Ends
    {
        get
        {
            XYZ x = new(1, 0, 0), z = new(0, 0, 1);
            var inlet = new PartEnd(default, z * -1, InletOD, InletID, Kind == Kind.Tee ? FromPort : 1);
            if (Kind == Kind.Elbow)
            {
                double sin = Math.Sin(AngleRadians), cos = Math.Cos(AngleRadians);
                return new[] { inlet, new PartEnd(new XYZ(Size * (1 - cos) + StraightEnd * sin, 0, StraightEnd + Size * sin + StraightEnd * cos), new XYZ(sin, 0, cos), OutletOD, OutletID, 2) };
            }
            if (Kind != Kind.Tee) return new[] { inlet, new PartEnd(new XYZ(Offset, 0, Size), z, OutletOD, OutletID, 2) };
            if (EntersBranch) return new[] { inlet, new PartEnd(new XYZ(-Size / 2, 0, BranchHeight), x * -1, RunOD, RunID, 1), new PartEnd(new XYZ(Size / 2, 0, BranchHeight), x, RunOD, RunID, 2) };
            return new[] { inlet, new PartEnd(z * Size, z, RunOD, RunID, 3 - FromPort), new PartEnd(new XYZ(BranchHeight, 0, Size / 2), x, BranchOD, BranchID, 3) };
        }
    }

    // Volume of the solid, or null for a tee.
    internal double? Volume
    {
        get
        {
            static double Ring(double od, double id, double length) => Math.PI / 4 * (od * od - id * id) * length;
            // Parallel circular sections vary linearly along a reducer, even when offset.
            double Cone(double a, double b) => Math.PI * Size * (a * a + a * b + b * b) / 12;
            return Kind switch
            {
                Kind.Tee => null,
                Kind.Elbow => Ring(InletOD, InletID, Size * AngleRadians + 2 * StraightEnd),
                Kind.Reducer => Cone(InletOD, OutletOD) - Cone(InletID, OutletID),
                Kind.Flange => Ring(Math.Min(InletOD, OutletOD), InletID, Size - Thickness) + Ring(Math.Max(InletOD, OutletOD), InletID, Thickness),
                _ => Ring(InletOD, InletID, Size)
            };
        }
    }

    private static double Need(double mm, string name) => mm > 0 && !double.IsInfinity(mm) ? mm / 10 : throw new ArgumentException($"Enter the {name}.");
    private static void Require(bool ok, string text) { if (!ok) throw new ArgumentException(text); }

    // Bore for an end without a wall in the table: the inlet's wall, or its proportion on a much smaller end.
    private static double Bore(Connection inlet, double od)
    {
        double id = od - (inlet.OD!.Value - inlet.ID!.Value);
        return id >= od / 2 ? id : od * inlet.ID.Value / inlet.OD.Value;
    }

    private Segment(Kind kind, Connection inlet, double roll)
    {
        if (!inlet.CanCreate) throw new InvalidOperationException("Select a flat annular end.");
        if (double.IsNaN(roll) || double.IsInfinity(roll)) throw new ArgumentOutOfRangeException(nameof(roll));
        Kind = kind;
        Inlet = inlet;
        LocalX = Transverse(inlet.Direction, roll);
        InletOD = OutletOD = inlet.OD!.Value;
        InletID = OutletID = inlet.ID!.Value;
    }

    internal static Segment Straight(Connection inlet, double length) => new(Kind.Straight, inlet, 0) { Size = Need(length, "length") };

    // The rest of a pipe that Insert Inline cuts. It keeps the pipe's own diameters after any component (cm).
    internal static Segment Rest(Connection inlet, double length, double od, double id) =>
        new(Kind.Straight, inlet, 0) { Size = length, InletOD = od, OutletOD = od, InletID = id, OutletID = id };

    // Splits a pipe around a component. The distance runs from the start of the pipe, or from its end.
    // With keep, the component takes its length out of the pipe, so that the parts after it stay in place.
    internal static (double First, double Second) Cut(double pipe, double component, double distance, bool fromEnd, bool keep)
    {
        double other = pipe - distance - (keep ? component : 0);
        if (!(distance > 1e-3) || !(distance < pipe - 1e-3)) throw new ArgumentException($"Enter a distance between 0 and {pipe * 10:0.###} mm.");
        if (!(other > 1e-3)) throw new ArgumentException($"This component is {component * 10:0.###} mm long, but only {(pipe - distance) * 10:0.###} mm of pipe is left there. " +
            "Use a shorter distance, or let the parts after it move.");
        return fromEnd ? (other, distance) : (distance, other);
    }

    // Walls come from the table. Without one the part keeps the bore of the connected pipe.
    internal static Segment Elbow(Connection inlet, double radius, double angle, double straight, double? wall, double roll)
    {
        Require(angle > 0 && angle <= 180, "Enter an angle above 0° and up to 180°.");
        double size = Need(radius, "centerline radius"), id = Inside(inlet, wall);
        Require(size > inlet.OD!.Value / 2, "The centerline radius must exceed half the OD.");
        Require(straight >= 0 && !double.IsInfinity(straight), "Enter 0 or a positive straight end.");
        return new(Kind.Elbow, inlet, roll) { Size = size, AngleRadians = angle * Math.PI / 180, StraightEnd = straight / 10, InletID = id, OutletID = id };
    }
    private static double Inside(Connection inlet, double? wall) => wall is double t ? inlet.OD!.Value - t / 5 : inlet.ID!.Value;

    internal static Segment Reducer(Connection inlet, double length, double od, double? wall, double? wall2, bool eccentric, double roll)
    {
        double outlet = Need(od, "outlet OD"), size = Need(length, "axial length"), id = Inside(inlet, wall);
        Require(Math.Abs(outlet - inlet.OD!.Value) > 1e-3, "Choose an outlet OD that differs from the inlet.");
        double other = wall2 is double t ? outlet - t / 5 : Bore(inlet, outlet);
        return new(Kind.Reducer, inlet, eccentric ? roll : 0) { Size = size, InletID = id, OutletOD = outlet, OutletID = other, Offset = eccentric ? Math.Abs(inlet.OD.Value - outlet) / 2 : 0 };
    }

    // Run length is end to end. Branch height is measured from the run axis.
    // The other OD belongs to the branch, or to the run when the tee connects at its branch.
    internal static Segment Tee(Connection inlet, double run, double height, double other, double? wall, double? wall2, int from, int to, double roll)
    {
        if (from is < 1 or > 3 || to is < 1 or > 3 || from == to) throw new ArgumentOutOfRangeException(nameof(to));
        bool side = from == 3;
        double outside = Need(other, side ? "run OD" : "branch OD"), length = Need(run, "run length"), rise = Need(height, "branch height");
        double od = inlet.OD!.Value, id = Inside(inlet, wall), far = wall2 is double t ? outside - t / 5 : Bore(inlet, outside);
        double runOD = side ? outside : od, branchOD = side ? od : outside;
        Require(branchOD <= runOD + 1e-3, side ? "The run OD cannot be smaller than the branch OD." : "The branch OD cannot exceed the run OD.");
        Require(length > branchOD + 1e-4, "The run length must exceed the branch OD.");
        Require(rise > runOD / 2 + 1e-4, "The branch height must exceed half the run OD.");
        // The branch bore never exceeds the run bore.
        far = side ? Math.Max(far, id) : Math.Min(far, id);
        bool same = !side && to != 3;
        return new(Kind.Tee, inlet, roll)
        {
            Size = length, BranchHeight = rise, FromPort = from, ToPort = to, InletID = id, OutletOD = same ? od : outside, OutletID = same ? id : far,
            RunOD = runOD, RunID = side ? far : id, BranchOD = branchOD, BranchID = side ? id : far
        };
    }

    // A welding neck with a flat disc. Length is overall. Bolt holes and seal grooves are not modelled.
    internal static Segment Flange(Connection inlet, double pipe, double bore, double outer, double length, double thickness, bool faceFirst, Fitting? row)
    {
        double neck = faceFirst ? Need(pipe, "pipe OD") : inlet.OD!.Value, id = Need(bore, "bore"), disc = Need(outer, "flange OD");
        double size = Need(length, "length"), plate = Need(thickness, "flange thickness");
        Require(id < neck - 1e-3, "The bore must be smaller than the pipe OD.");
        Require(disc > neck + 1e-3, "The flange OD must exceed the pipe OD.");
        Require(plate < size - 1e-4, "The flange thickness must be smaller than the length.");
        return new(Kind.Flange, inlet, 0)
        {
            Size = size, Thickness = plate, FaceFirst = faceFirst, InletID = id, OutletID = id, InletOD = faceFirst ? disc : neck, OutletOD = faceFirst ? neck : disc,
            Next = faceFirst ? null : new Joint(outer, bore, neck * 10, row)
        };
    }

    internal static Segment Gasket(Connection inlet, double inner, double outer, double thickness)
    {
        double id = Need(inner, "gasket ID"), od = Need(outer, "gasket OD"), size = Need(thickness, "thickness");
        Require(id < od - 1e-3, "The gasket ID must be smaller than its OD.");
        var joint = inlet.Joint ?? new Joint(inlet.OD!.Value * 10, inlet.ID!.Value * 10);
        return new(Kind.Gasket, inlet, 0) { Size = size, InletOD = od, OutletOD = od, InletID = id, OutletID = id, Next = joint with { Gasketed = true } };
    }

    internal static XYZ Transverse(XYZ z, double roll)
    {
        var reference = Math.Abs(z.Z) < 0.999999 ? new XYZ(0, 0, 1) : new XYZ(1, 0, 0);
        var x = (reference - z * reference.Dot(z)).Unit();
        double a = (roll % 360) * Math.PI / 180;
        return x * Math.Cos(a) + z.Cross(x) * Math.Sin(a);
    }
}
