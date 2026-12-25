using System;

namespace Routing;

// Millimetres at the UI boundary, centimetres in the assembly and the part.
internal sealed class Segment
{
    internal Connection Inlet { get; }
    internal double Size { get; }
    internal double AngleRadians { get; }
    internal bool IsElbow => AngleRadians > 0;
    internal XYZ LocalX { get; }
    internal XYZ OutletDirection => Inlet.Direction*Math.Cos(AngleRadians) + LocalX*Math.Sin(AngleRadians);
    internal XYZ End => IsElbow ? ArcPoint(AngleRadians) : Inlet.Center + Inlet.Direction*Size;
    internal double Length => IsElbow ? Size*AngleRadians : Size;
    internal string Prefix => IsElbow ? "Elbow" : "Spool";

    internal static Segment Straight(Connection inlet,double lengthMm) => new(inlet,lengthMm,0,0);
    internal static Segment Elbow(Connection inlet,double radiusMm,double angleDegrees,double rollDegrees)
    {
        if (!(angleDegrees>0 && angleDegrees<=180))
            throw new ArgumentOutOfRangeException(nameof(angleDegrees),"Bend angle must be greater than 0° and at most 180°.");
        if (!(radiusMm/10 > inlet.OD.GetValueOrDefault()/2))
            throw new ArgumentOutOfRangeException(nameof(radiusMm),"Centerline radius must exceed half the OD.");
        return new Segment(inlet,radiusMm,angleDegrees*Math.PI/180,rollDegrees);
    }

    private Segment(Connection inlet,double mm,double angleRadians,double roll)
    {
        if (!inlet.CanCreate) throw new InvalidOperationException("Select a flat annular end.");
        if (!(mm/10 > 0) || double.IsInfinity(mm)) throw new ArgumentOutOfRangeException(nameof(mm));
        if (double.IsNaN(roll) || double.IsInfinity(roll)) throw new ArgumentOutOfRangeException(nameof(roll));
        Inlet = inlet;
        AngleRadians = angleRadians;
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
