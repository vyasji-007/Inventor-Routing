using System;
using Inventor;

namespace Routing;

// All calculations use Inventor database units (cm) and assembly-space coordinates.
internal readonly struct XYZ
{
    public readonly double X, Y, Z;
    public XYZ(double x, double y, double z) { X=x; Y=y; Z=z; }
    public XYZ(Point p) : this(p.X,p.Y,p.Z) { }
    public XYZ(UnitVector v) : this(v.X,v.Y,v.Z) { }
    public static XYZ operator +(XYZ a, XYZ b) => new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static XYZ operator -(XYZ a, XYZ b) => new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static XYZ operator *(XYZ a, double k) => new(a.X*k,a.Y*k,a.Z*k);
    public double Dot(XYZ b) => X*b.X+Y*b.Y+Z*b.Z;
    public XYZ Cross(XYZ b) => new(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
    public double Length => Math.Sqrt(Dot(this));
    public XYZ Unit()
    {
        double n = Length;
        if (!(n > 1e-10)) throw new InvalidOperationException("Indeterminate direction.");
        return this * (1/n);
    }
}

internal sealed class Connection
{
    private const double DistanceTolerance = 1e-5;
    private const double Alignment = 0.999999;
    internal readonly XYZ Center;
    internal readonly double SelectedDiameter;
    private EdgeProxy edge;
    private bool allowBoltHoles;
    internal XYZ Direction { get; private set; }
    internal bool OutwardKnown { get; private set; }
    internal bool Flipped { get; private set; }
    internal double? OD { get; private set; }
    internal double? ID { get; private set; }
    // Set when this end is a flange face or gasket, so the next part can close the joint.
    internal Joint? Joint { get; set; }
    internal bool HasBoltHoles { get; private set; }

    private Connection(Circle circle, EdgeProxy edge)
    {
        Center = new XYZ(circle.Center);
        Direction = new XYZ(circle.Normal).Unit();
        SelectedDiameter = 2*circle.Radius;
        this.edge = edge;
    }

    // A changed part has new edge objects. This end is still the same one, so it only takes over the new edge.
    internal void Rebind(ComponentOccurrence part) =>
        edge = (EdgeProxy)RouteBuilder.RimAt(part,Center,OD!.Value,Flipped ? Direction*(-1) : Direction);

    internal void Flip()
    {
        Direction = Direction * -1;
        Flipped = !Flipped;
    }

    internal static Connection Read(object selected,bool catalogEnd=false)
    {
        // The proxy already includes the full occurrence transform. Never apply it twice.
        if (selected is not EdgeProxy edge || edge.GeometryType != CurveTypeEnum.kCircleCurve ||
            edge.Geometry is not Circle circle || circle.Radius <= 0)
            throw new ArgumentException("Pick a full circular edge on an assembly component.");

        var result = new Connection(circle, edge);
        Face? end = null;
        foreach (Face face in edge.Faces)
        {
            if (face.SurfaceType != SurfaceTypeEnum.kPlaneSurface) continue;
            if (end != null) return result;
            end = face;
        }
        if (end == null || !end.SurfaceBody.IsSolid) return result;

        result.allowBoltHoles=catalogEnd;
        var outward=Normal(end);
        if (outward.Length < 1e-10 || Math.Abs(result.Direction.Dot(outward.Unit())) < Alignment)
            return result;
        result.Direction=outward.Unit();
        result.OutwardKnown=true;
        if (TryAnnulus(end,catalogEnd,out var center,out double od,out double id) &&
            (center-result.Center).Length <= DistanceTolerance &&
            Math.Min(Math.Abs(od-result.SelectedDiameter),Math.Abs(id-result.SelectedDiameter))<=DistanceTolerance)
        {
            result.OD=od;
            result.ID=id;
            result.HasBoltHoles=end.EdgeLoops.Count>2;
        }
        return result;
    }

    internal static XYZ Normal(Face end)
    {
        // Sample inside the trimmed face. The circle centre is normally in empty space.
        var point = end.PointOnFace;
        double[] coordinates = {point.X,point.Y,point.Z};
        double[] normal = new double[3];
        end.Evaluator.GetNormalAtPoint(ref coordinates,ref normal);
        return new XYZ(normal[0],normal[1],normal[2]);
    }

    internal bool CanCreate => OutwardKnown && OD.HasValue && ID.HasValue;

    // Inter-component compatibility uses outside diameters only (Inventor units are cm).
    internal static bool MatchingOD(double first,double second) =>
        first>0 && second>0 && Math.Abs(first-second)<=DistanceTolerance;

    internal EdgeProxy CheckedOuterEdge()
    {
        var selected=CheckedEdge();
        if(MatchingOD(SelectedDiameter,OD!.Value)) return selected;
        // Picking the bore must not make the next part look for the same bore diameter.
        foreach(Face face in selected.Faces)
        {
            if(face.SurfaceType!=SurfaceTypeEnum.kPlaneSurface) continue;
            foreach(EdgeLoop loop in face.EdgeLoops)
                if(loop.IsOuterEdgeLoop && loop.Edges.Count==1 && loop.Edges[1] is EdgeProxy rim &&
                    rim.Geometry is Circle circle && MatchingOD(2*circle.Radius,OD.Value) &&
                    (new XYZ(circle.Center)-Center).Length<=DistanceTolerance) return rim;
        }
        throw new InvalidOperationException("Select the outside circular rim of the connection.");
    }

    internal EdgeProxy CheckedEdge()
    {
        if (!CanCreate) throw new InvalidOperationException("Select a flat end with two concentric circular edges.");
        var live = Read(edge,allowBoltHoles);
        if (Flipped) live.Flip();
        if (!live.CanCreate || (Center-live.Center).Length > DistanceTolerance ||
            (Direction-live.Direction).Length > DistanceTolerance ||
            Math.Abs(SelectedDiameter-live.SelectedDiameter) > DistanceTolerance ||
            Math.Abs(OD.GetValueOrDefault()-live.OD.GetValueOrDefault()) > DistanceTolerance ||
            Math.Abs(ID.GetValueOrDefault()-live.ID.GetValueOrDefault()) > DistanceTolerance)
            throw new InvalidOperationException("The selected connection changed. Select the edge again.");
        return edge;
    }

    internal static bool TryAnnulus(Face face,bool allowBoltHoles,out XYZ center,out double od,out double id)
    {
        center=default;
        od=id=0;
        if(face.SurfaceType!=SurfaceTypeEnum.kPlaneSurface || face.EdgeLoops.Count<2 ||
           (!allowBoltHoles && face.EdgeLoops.Count!=2)) return false;
        foreach(EdgeLoop loop in face.EdgeLoops)
        {
            if(!loop.IsOuterEdgeLoop) continue;
            if(loop.Edges.Count!=1 || loop.Edges[1].Geometry is not Circle outer) return false;
            center=new XYZ(outer.Center);
            od=outer.Radius*2;
        }
        foreach(EdgeLoop loop in face.EdgeLoops)
        {
            if(loop.IsOuterEdgeLoop) continue;
            if(loop.Edges.Count!=1 || loop.Edges[1].Geometry is not Circle inner) return false;
            if((new XYZ(inner.Center)-center).Length>DistanceTolerance)
            {
                if(allowBoltHoles) continue;
                return false;
            }
            if(id>0) return false;
            id=inner.Radius*2;
        }
        return id>0 && od-id>DistanceTolerance;
    }
}
