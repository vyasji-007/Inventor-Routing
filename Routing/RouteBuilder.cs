using System;
using System.Globalization;
using System.IO;
using Inventor;
using File = System.IO.File;
using Path = System.IO.Path;

namespace Routing;

internal sealed class RouteBuilder
{
    private readonly Application app;
    private readonly TransientGeometry tg;
    private const double Tolerance = 1e-5;

    internal RouteBuilder(Application app)
    {
        this.app = app;
        tg = app.TransientGeometry;
    }

    internal static string NextPath(string folder,string prefix)
    {
        for (int i = 1; ; i++)
        {
            string path = Path.Combine(folder, prefix + "-" + i.ToString("D3", CultureInfo.InvariantCulture) + ".ipt");
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
        }
    }

    internal Connection Create(AssemblyDocument assembly, Segment segment, string path)
    {
        var port = segment.Inlet;
        if (!assembly.IsModifiable) throw new InvalidOperationException("The assembly is not editable.");
        if (!string.Equals(Path.GetExtension(path), ".ipt", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathRooted(path) || File.Exists(path) || Directory.Exists(path))
            throw new IOException("Choose a new IPT filename.");
        if (assembly.RequiresUpdate && !assembly.Update2(false))
            throw new InvalidOperationException("Update the assembly before routing.");
        port.CheckedEdge();
        var template = app.FileManager.GetTemplateFile(DocumentTypeEnum.kPartDocumentObject,
            SystemOfMeasureEnum.kMetricSystemOfMeasure);
        var part = (PartDocument)app.Documents.Add(DocumentTypeEnum.kPartDocumentObject, template, false);
        bool saved = false, placed = false;
        try
        {
            BuildPart(part,segment);
            if (File.Exists(path)) throw new IOException("Part filename is already in use.");
            part.SaveAs(path,false);
            saved = true;
            var outlet = Place(assembly,segment,path);
            placed = true;
            return outlet;
        }
        finally
        {
            // An inserted occurrence holds the part open. Release only our invisible document.
            if (placed) part.ReleaseReference();
            else
            {
                part.Close(true);
                if (saved) File.Delete(path);
            }
        }
    }

    private void BuildPart(PartDocument part,Segment segment)
    {
        double od = segment.Inlet.OD!.Value, id = segment.Inlet.ID!.Value;
        var def = part.ComponentDefinition;
        if (def.SurfaceBodies.Count != 0)
            throw new InvalidOperationException("The default metric part template must be empty.");
        part.UnitsOfMeasure.LengthUnits = UnitsTypeEnum.kMillimeterLengthUnits;
        var sketch = def.Sketches.Add(def.WorkPlanes[3],false);
        sketch.Name = segment.Prefix+" section";
        var origin = (SketchPoint)sketch.AddByProjectingEntity(def.WorkPoints[1]);
        void AddRim(string name,double diameter,double side)
        {
            var circle = sketch.SketchCircles.AddByCenterRadius(origin,diameter/2);
            var constraint = sketch.DimensionConstraints.AddDiameter((SketchEntity)circle,
                tg.CreatePoint2d(side*od*0.65,od*0.35));
            constraint.Parameter.Name = name;
            constraint.Parameter.Value = diameter;
        }
        AddRim(segment.Prefix+"OD",od,1);
        AddRim(segment.Prefix+"ID",id,-1);
        PartFeature feature;
        if (segment.IsElbow)
        {
            double radius = segment.Size;
            var axis = sketch.SketchLines.AddByTwoPoints(tg.CreatePoint2d(radius,0),tg.CreatePoint2d(radius,od));
            axis.Construction = true;
            sketch.GeometricConstraints.AddVertical((SketchEntity)axis);
            sketch.GeometricConstraints.AddHorizontalAlign(origin,axis.StartSketchPoint);
            var distance = sketch.DimensionConstraints.AddTwoPointDistance(origin,axis.StartSketchPoint,
                DimensionOrientationEnum.kHorizontalDim,tg.CreatePoint2d(radius/2,-od*0.8));
            distance.Parameter.Name = "BendRadius";
            distance.Parameter.Value = radius;
            sketch.DimensionConstraints.AddTwoPointDistance(axis.StartSketchPoint,axis.EndSketchPoint,
                DimensionOrientationEnum.kVerticalDim,tg.CreatePoint2d(radius+od/2,od/2)).Parameter.Expression = "ElbowOD";
            var revolve = def.Features.RevolveFeatures.AddByAngle(sketch.Profiles.AddForSolid(true),
                axis,segment.AngleRadians,PartFeatureExtentDirectionEnum.kPositiveExtentDirection,PartFeatureOperationEnum.kJoinOperation);
            ((AngleExtent)revolve.Extent).Angle.Name = "BendAngle";
            feature = (PartFeature)revolve;
            feature.Name = "Pipe elbow";
        }
        else
        {
            var extrusions = def.Features.ExtrudeFeatures;
            var definition = extrusions.CreateExtrudeDefinition(sketch.Profiles.AddForSolid(true),PartFeatureOperationEnum.kJoinOperation);
            definition.SetDistanceExtent(segment.Length,PartFeatureExtentDirectionEnum.kPositiveExtentDirection);
            var extrusion = extrusions.Add(definition);
            ((DistanceExtent)extrusion.Extent).Distance.Name = "SpoolLength";
            feature = (PartFeature)extrusion;
            feature.Name = "Straight spool";
        }
        if (!part.Update2(false) || feature.HealthStatus != HealthStatusEnum.kUpToDateHealth ||
            def.SurfaceBodies.Count != 1 || !def.SurfaceBodies[1].IsSolid)
            throw new InvalidOperationException("The hollow part failed to regenerate.");
        // A filled profile or two separate solids must never pass as a tube.
        var expected = Math.PI*(od*od-id*id)*segment.Length/4;
        if (Math.Abs(def.MassProperties.Volume-expected) > expected*1e-5)
            throw new InvalidOperationException("The part volume does not match the selected section.");
    }

    private Matrix Placement(Segment segment)
    {
        var port = segment.Inlet;
        var origin = port.Center;
        var z = port.Direction;
        var x = segment.LocalX;
        var y = z.Cross(x);
        Vector Axis(XYZ a) => tg.CreateVector(a.X,a.Y,a.Z);
        var matrix = tg.CreateMatrix();
        matrix.SetCoordinateSystem(tg.CreatePoint(origin.X,origin.Y,origin.Z),Axis(x),Axis(y),Axis(z));
        return matrix;
    }

    private Connection Place(AssemblyDocument assembly,Segment segment,string path)
    {
        var port = segment.Inlet;
        var source = port.CheckedEdge();
        var def = assembly.ComponentDefinition;
        var tx = app.TransactionManager.StartTransaction((_Document)assembly,"Place "+segment.Prefix);
        try
        {
            var part = def.Occurrences.Add(path,Placement(segment));
            var start = RimAt(part,port.Center,port.SelectedDiameter);
            var insert = def.Constraints.AddInsertConstraint2(source,start,!port.Flipped,0.0,!segment.IsElbow);
            var turn = segment.IsElbow ? OrientElbow(def,source.ContainingOccurrence,part,segment) : null;
            if (!assembly.Update2(false) || insert.HealthStatus != HealthStatusEnum.kUpToDateHealth ||
                (turn != null && turn.HealthStatus != HealthStatusEnum.kUpToDateHealth))
                throw new InvalidOperationException("Inventor could not solve the connection.");
            port.CheckedEdge();
            RimAt(part,port.Center,port.SelectedDiameter);
            var outlet = Connection.Read(RimAt(part,segment.End,port.OD!.Value));
            if (!outlet.CanCreate || Math.Abs(outlet.ID!.Value-port.ID!.Value)>Tolerance ||
                (outlet.Direction-segment.OutletDirection).Length>Tolerance)
                throw new InvalidOperationException("The new outlet does not match the preview.");
            tx.End();
            return outlet;
        }
        catch
        {
            tx.Abort();
            throw;
        }
    }

    // LockRotation aligns the circular seams and would discard the selected roll.
    // Local Y is perpendicular to both outlet types. Measure the turn relative
    // to that axis so later moves of the preceding part carry the elbow with it.
    private static AngleConstraint OrientElbow(AssemblyComponentDefinition def, ComponentOccurrence previous,
        ComponentOccurrence elbow, Segment segment)
    {
        WorkAxisProxy Axis(ComponentOccurrence occurrence,int index)
        {
            var axes = ((PartComponentDefinition)occurrence.Definition).WorkAxes;
            occurrence.CreateGeometryProxy(axes[index],out object proxy);
            return (WorkAxisProxy)proxy;
        }
        var from = Axis(previous,2);
        var to = Axis(elbow,1);
        var normal = Axis(elbow,3);
        var a = new XYZ(from.Line.Direction);
        var b = segment.LocalX;
        double roll = Math.Atan2(segment.Inlet.Direction.Dot(a.Cross(b)),a.Dot(b));
        if (roll < -1e-9) roll += 2*Math.PI;
        if (Math.Abs(roll)<1e-9) roll = 0;
        return def.Constraints.AddAngleConstraint(from,to,roll,
            AngleConstraintSolutionTypeEnum.kReferenceVectorSolution,normal);
    }

    private static Edge RimAt(ComponentOccurrence part,XYZ center,double diameter)
    {
        foreach (Edge rim in part.SurfaceBodies[1].Edges)
            if (rim.GeometryType==CurveTypeEnum.kCircleCurve && rim.Geometry is Circle c &&
                Math.Abs(2*c.Radius-diameter)<Tolerance && (new XYZ(c.Center)-center).Length<Tolerance)
                return rim;
        throw new InvalidOperationException("The part does not match the confirmed position or direction.");
    }
}
