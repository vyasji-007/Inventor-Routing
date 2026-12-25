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
    private readonly EdgeProxy edge;
    internal XYZ Direction { get; private set; }
    internal bool OutwardKnown { get; private set; }
    internal bool Flipped { get; private set; }
    internal double? OD { get; private set; }
    internal double? ID { get; private set; }

    private Connection(Circle circle, EdgeProxy edge)
    {
        Center = new XYZ(circle.Center);
        Direction = new XYZ(circle.Normal).Unit();
        SelectedDiameter = 2*circle.Radius;
        this.edge = edge;
    }

    internal void Flip()
    {
        Direction = Direction * -1;
        Flipped = !Flipped;
    }

    internal static Connection Read(object selected)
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

        // Sample inside the trimmed face. The circle centre is normally in empty space.
        var point = end.PointOnFace;
        double[] coordinates = {point.X,point.Y,point.Z};
        double[] normal = new double[3];
        end.Evaluator.GetNormalAtPoint(ref coordinates,ref normal);
        var outward = new XYZ(normal[0],normal[1],normal[2]);
        if (outward.Length < 1e-10 || Math.Abs(result.Direction.Dot(outward.Unit())) < Alignment)
            return result;
        result.Direction = outward.Unit();
        result.OutwardKnown = true;
        result.ReadAnnulus(end);
        return result;
    }

    internal bool CanCreate => OutwardKnown && OD.HasValue && ID.HasValue;

    internal EdgeProxy CheckedEdge()
    {
        if (!CanCreate) throw new InvalidOperationException("Select a flat end with two concentric circular edges.");
        var live = Read(edge);
        if (Flipped) live.Flip();
        if (!live.CanCreate || (Center-live.Center).Length > DistanceTolerance ||
            (Direction-live.Direction).Length > DistanceTolerance ||
            Math.Abs(SelectedDiameter-live.SelectedDiameter) > DistanceTolerance ||
            Math.Abs(OD.GetValueOrDefault()-live.OD.GetValueOrDefault()) > DistanceTolerance ||
            Math.Abs(ID.GetValueOrDefault()-live.ID.GetValueOrDefault()) > DistanceTolerance)
            throw new InvalidOperationException("The selected connection changed. Select the edge again.");
        return edge;
    }

    private void ReadAnnulus(Face end)
    {
        // Extra loops, split edges and eccentric openings have no unique OD/ID pair here.
        if (end.EdgeLoops.Count != 2) return;
        double outer = 0, inner = 0;
        foreach (EdgeLoop loop in end.EdgeLoops)
        {
            if (loop.Edges.Count != 1) return;
            Edge rim = loop.Edges[1];
            if (rim.GeometryType != CurveTypeEnum.kCircleCurve || rim.Geometry is not Circle c ||
                (new XYZ(c.Center)-Center).Length > DistanceTolerance ||
                Math.Abs(new XYZ(c.Normal).Dot(Direction)) < Alignment) return;
            if (loop.IsOuterEdgeLoop) outer = c.Radius*2;
            else inner = c.Radius*2;
        }
        if (inner <= 0 || outer-inner <= DistanceTolerance ||
            Math.Min(Math.Abs(outer-SelectedDiameter),Math.Abs(inner-SelectedDiameter)) > DistanceTolerance) return;
        OD = outer;
        ID = inner;
    }
}
