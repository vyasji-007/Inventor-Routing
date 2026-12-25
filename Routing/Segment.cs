using System;

namespace Routing;

// Millimetres at the UI boundary, centimetres in the assembly and the part.
internal sealed class Segment
{
    internal Connection Inlet { get; }
    internal double Size { get; }
    internal bool IsElbow { get; }
    internal XYZ LocalX { get; }
    internal XYZ OutletDirection => IsElbow ? LocalX : Inlet.Direction;
    internal XYZ End => IsElbow ? ArcPoint(Math.PI/2) : Inlet.Center + Inlet.Direction*Size;
    internal double Length => IsElbow ? Size*Math.PI/2 : Size;
    internal string Prefix => IsElbow ? "Elbow" : "Spool";

    internal static Segment Straight(Connection inlet,double lengthMm) => new(inlet,lengthMm,false,0);
    internal static Segment Elbow(Connection inlet,double radiusMm,double rollDegrees) =>
        new(inlet,radiusMm,true,rollDegrees);

    private Segment(Connection inlet,double mm,bool elbow,double roll)
    {
        if (!inlet.CanCreate) throw new InvalidOperationException("Select a flat annular end.");
        if (!(mm/10 > 0) || double.IsInfinity(mm)) throw new ArgumentOutOfRangeException(nameof(mm));
        if (elbow && mm/10 <= inlet.OD!.Value/2)
            throw new ArgumentOutOfRangeException(nameof(mm),"Centerline radius must exceed half the OD.");
        if (double.IsNaN(roll) || double.IsInfinity(roll)) throw new ArgumentOutOfRangeException(nameof(roll));
        Inlet = inlet;
        IsElbow = elbow;
        Size = mm/10;
        var z = inlet.Direction;
        var reference = Math.Abs(z.Z)<0.999999 ? new XYZ(0,0,1) : new XYZ(1,0,0);
        var x = (reference-z*reference.Dot(z)).Unit();
        double a = (roll%360)*Math.PI/180;
        LocalX = x*Math.Cos(a)+z.Cross(x)*Math.Sin(a);
    }

    internal XYZ ArcPoint(double radians) => Inlet.Center +
        Inlet.Direction*(Size*Math.Sin(radians)) + LocalX*(Size*(1-Math.Cos(radians)));
}
