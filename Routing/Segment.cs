using System;

namespace Routing;

// Millimetres at the UI boundary, centimetres in the assembly and the part.
internal sealed class Segment
{
    internal Connection Inlet { get; }
    internal double Size { get; }
    internal double AngleRadians { get; }
    internal bool IsElbow => AngleRadians > 0;
    internal bool IsReducer { get; }
    internal double OutletOD { get; }
    internal double OutletID { get; }
    internal double Offset { get; }
    internal bool RequiresRoll => IsElbow || Offset > 0;
    internal XYZ LocalX { get; }
    internal XYZ OutletDirection => Inlet.Direction*Math.Cos(AngleRadians) + LocalX*Math.Sin(AngleRadians);
    internal XYZ End => IsElbow ? ArcPoint(AngleRadians) : Inlet.Center + Inlet.Direction*Size + LocalX*Offset;
    internal double Length => IsElbow ? Size*AngleRadians : Size;
    internal string Prefix => IsElbow ? "Elbow" : IsReducer ? "Reducer" : "Straight";

    internal static Segment Straight(Connection inlet,double lengthMm) => new(inlet,lengthMm,0,0);
    internal static Segment Elbow(Connection inlet,double radiusMm,double angleDegrees,double rollDegrees)
    {
        if (!(angleDegrees>0 && angleDegrees<=180))
            throw new ArgumentOutOfRangeException(nameof(angleDegrees),"Bend angle must be greater than 0° and at most 180°.");
        if (!(radiusMm/10 > inlet.OD.GetValueOrDefault()/2))
            throw new ArgumentOutOfRangeException(nameof(radiusMm),"Centerline radius must exceed half the OD.");
        return new Segment(inlet,radiusMm,angleDegrees*Math.PI/180,rollDegrees);
    }

    internal static string? ReducerError(Connection inlet,double lengthMm,double odMm,double idMm)
    {
        if (!(lengthMm>0) || double.IsInfinity(lengthMm)) return "Enter a positive length.";
        if (!(odMm>0) || double.IsInfinity(odMm)) return "Enter a positive outlet OD.";
        if (Math.Abs(odMm/10-inlet.OD!.Value)<=1e-5) return "Choose a different outlet OD.";
        if (!(idMm>0 && (odMm-idMm)/10>1e-5)) return "Outlet ID must be positive and smaller than OD.";
        return null;
    }

    internal static Segment Reducer(Connection inlet,double lengthMm,double odMm,double idMm,bool eccentric,double roll)
    {
        var error = ReducerError(inlet,lengthMm,odMm,idMm);
        if (error!=null) throw new ArgumentException(error);
        return new Segment(inlet,lengthMm,0,eccentric ? roll : 0,odMm/10,idMm/10,eccentric);
    }

    private Segment(Connection inlet,double mm,double angleRadians,double roll,
        double? outletOD=null,double? outletID=null,bool eccentric=false)
    {
        if (!inlet.CanCreate) throw new InvalidOperationException("Select a flat annular end.");
        if (!(mm/10 > 0) || double.IsInfinity(mm)) throw new ArgumentOutOfRangeException(nameof(mm));
        if (double.IsNaN(roll) || double.IsInfinity(roll)) throw new ArgumentOutOfRangeException(nameof(roll));
        Inlet = inlet;
        IsReducer = outletOD.HasValue;
        OutletOD = outletOD ?? inlet.OD!.Value;
        OutletID = outletID ?? inlet.ID!.Value;
        Offset = eccentric ? Math.Abs(inlet.OD!.Value-OutletOD)/2 : 0;
        AngleRadians = angleRadians;
        Size = mm/10;
        LocalX = Transverse(inlet.Direction,roll);
    }

    internal static XYZ Transverse(XYZ z,double roll)
    {
        var reference = Math.Abs(z.Z)<0.999999 ? new XYZ(0,0,1) : new XYZ(1,0,0);
        var x = (reference-z*reference.Dot(z)).Unit();
        double a = (roll%360)*Math.PI/180;
        return x*Math.Cos(a)+z.Cross(x)*Math.Sin(a);
    }

    internal XYZ ArcPoint(double radians) => Inlet.Center +
        Inlet.Direction*(Size*Math.Sin(radians)) + LocalX*(Size*(1-Math.Cos(radians)));
}
