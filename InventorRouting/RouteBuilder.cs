using System;
using System.Globalization;
using System.Linq;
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

    private readonly Action? beforeCommit;
    internal RouteBuilder(Application app,Action? beforeCommit=null)
    {
        this.beforeCommit=beforeCommit;
        this.app = app;
        tg = app.TransientGeometry;
    }

    internal static string NextPath(string folder,string prefix,string extension=".ipt")
    {
        for (int i = 1; ; i++)
        {
            string path = Path.Combine(folder, prefix + "-" + i.ToString("D3", CultureInfo.InvariantCulture) + extension);
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
        }
    }

    internal Connection Create(AssemblyDocument assembly, Segment segment, string path,bool first=false)
    {
        var port = segment.Inlet;
        if (!assembly.IsModifiable) throw new InvalidOperationException("The assembly is not editable.");
        CadPath.NewFile(path,".ipt");
        if (assembly.RequiresUpdate && !assembly.Update2(false))
            throw new InvalidOperationException("Update the assembly before routing.");
        port.CheckedEdge();
        var part = MakeFile(segment,path);
        bool placed = false;
        try
        {
            var outlet = Place(assembly,segment,path,first);
            placed = true;
            return outlet;
        }
        finally { Release(part,placed); }
    }

    // An inserted occurrence holds the part open. Release only our invisible document.
    internal static void Release(PartDocument part,bool placed)
    {
        if (placed) part.ReleaseReference();
        else part.Close(true); // Never delete a path that another process could have replaced.
    }

    internal PartDocument MakeFile(Segment segment,string path)
    {
        CadPath.NewFile(path,".ipt");
        var template = app.FileManager.GetTemplateFile(DocumentTypeEnum.kPartDocumentObject,
            SystemOfMeasureEnum.kMetricSystemOfMeasure);
        var part = (PartDocument)app.Documents.Add(DocumentTypeEnum.kPartDocumentObject, template, false);
        try
        {
            BuildPart(part,segment);
            CadPath.NewFile(path,".ipt");
            part.SaveAs(path,false);
            return part;
        }
        catch { part.Close(true); throw; }
    }

    private void BuildPart(PartDocument part,Segment segment)
    {
        var def = part.ComponentDefinition;
        if (def.SurfaceBodies.Count != 0)
            throw new InvalidOperationException("The default metric part template must be empty.");
        part.UnitsOfMeasure.LengthUnits = UnitsTypeEnum.kMillimeterLengthUnits;
        var feature = segment.Kind switch
        {
            Kind.Tee => BuildTee(def,segment),
            Kind.Reducer => BuildReducer(def,segment),
            Kind.Elbow => BuildElbow(def,segment),
            Kind.Flange => BuildFlange(def,segment),
            _ => BuildRing(def,segment)
        };
        if (!part.Update2(false) || feature.HealthStatus != HealthStatusEnum.kUpToDateHealth ||
            def.SurfaceBodies.Count != 1 || !def.SurfaceBodies[1].IsSolid)
            throw new InvalidOperationException("The hollow part failed to regenerate.");
        if (segment.Volume is double expected && Math.Abs(def.MassProperties.Volume-expected) > expected*1e-5)
            throw new InvalidOperationException("The part volume does not match the selected dimensions.");
        CheckEnds(def,segment);
    }

    // Local Z enters at the connected port. The other passage crosses it along local X.
    private PartFeature BuildTee(PartComponentDefinition def,Segment segment)
    {
        bool side = segment.EntersBranch;
        var extrusions = def.Features.ExtrudeFeatures;
        ExtrudeFeature Cylinder(string name,double diameter,bool across,object distance,PartFeatureOperationEnum operation)
        {
            var sketch = def.Sketches.Add(def.WorkPlanes[across ? 1 : 3],false);
            sketch.Name = name+" section";
            var origin = (SketchPoint)sketch.AddByProjectingEntity(def.WorkPoints[1]);
            SketchCircle circle;
            if (across)
            {
                // Sketch axes on this plane depend on Inventor, so convert from model space.
                var middle = sketch.ModelToSketchSpace(tg.CreatePoint(0,0,segment.Crossing));
                circle = sketch.SketchCircles.AddByCenterRadius(middle,diameter/2);
                var center = circle.CenterSketchPoint;
                double dx = middle.X-origin.Geometry.X, dy = middle.Y-origin.Geometry.Y;
                bool horizontal = Math.Abs(dx)>Math.Abs(dy);
                if (horizontal) sketch.GeometricConstraints.AddHorizontalAlign(origin,center);
                else sketch.GeometricConstraints.AddVerticalAlign(origin,center);
                sketch.DimensionConstraints.AddTwoPointDistance(origin,center,
                    horizontal ? DimensionOrientationEnum.kHorizontalDim : DimensionOrientationEnum.kVerticalDim,
                    tg.CreatePoint2d(middle.X+diameter,middle.Y+diameter)).Parameter.Expression = side ? "BranchHeight" : "TeeLength / 2";
            }
            else circle = sketch.SketchCircles.AddByCenterRadius(origin,diameter/2);
            var at = circle.CenterSketchPoint.Geometry;
            var size = sketch.DimensionConstraints.AddDiameter((SketchEntity)circle,
                tg.CreatePoint2d(at.X+diameter*0.65,at.Y+diameter*0.35)).Parameter;
            size.Name = name;
            size.Value = diameter;
            var normal = sketch.PlanarEntityGeometry.Normal;
            bool forward = (across ? normal.X : normal.Z)>0;
            var definition = extrusions.CreateExtrudeDefinition(sketch.Profiles.AddForSolid(true),operation);
            definition.SetDistanceExtent(distance,across && side ? PartFeatureExtentDirectionEnum.kSymmetricExtentDirection : forward ? PartFeatureExtentDirectionEnum.kPositiveExtentDirection
                : PartFeatureExtentDirectionEnum.kNegativeExtentDirection);
            var feature = extrusions.Add(definition);
            feature.Name = name;
            return feature;
        }
        void Name(ExtrudeFeature feature,string name) => ((DistanceExtent)feature.Extent).Distance.Name = name;
        const PartFeatureOperationEnum join = PartFeatureOperationEnum.kJoinOperation, cut = PartFeatureOperationEnum.kCutOperation;
        // Both bores come last so that neither wall blocks the other passage.
        // The passage along local Z comes first because the other one is dimensioned from it.
        void Run() => Name(Cylinder("TeeOD",segment.RunOD,side,segment.Size,join),"TeeLength");
        void Branch() => Name(Cylinder("BranchOD",segment.BranchOD,!side,segment.BranchHeight,join),"BranchHeight");
        if (side) { Branch(); Run(); } else { Run(); Branch(); }
        Cylinder("TeeID",segment.RunID,side,"TeeLength",cut);
        return (PartFeature)Cylinder("BranchID",segment.BranchID,!side,"BranchHeight",cut);
    }

    // Every end must be at its calculated place before the part goes into the assembly.
    private static void CheckEnds(PartComponentDefinition def,Segment segment)
    {
        var expected = segment.Ends;
        var found = new int[expected.Length];
        foreach (Face face in def.SurfaceBodies[1].Faces)
        {
            if (!Connection.TryAnnulus(face,false,out var center,out var od,out var id)) continue;
            var normal = Connection.Normal(face).Unit();
            for (int i=0;i<expected.Length;i++)
                if ((center-expected[i].Center).Length<Tolerance && (normal-expected[i].Normal).Length<Tolerance &&
                    Math.Abs(od-expected[i].OD)<Tolerance && Math.Abs(id-expected[i].ID)<Tolerance) found[i]++;
        }
        if (found.Any(n => n!=1)) throw new InvalidOperationException("The part ends do not match the selected dimensions.");
    }

    private PartFeature BuildReducer(PartComponentDefinition def,Segment segment)
    {
        var inlet = def.WorkPlanes[3];
        var outlet = def.WorkPlanes.AddByPlaneAndOffset(inlet,segment.Size);
        ((PlaneAndOffsetWorkPlaneDef)outlet.Definition).Offset.Name = "ReducerLength";
        outlet.Visible = false;
        Profile Section(WorkPlane plane,string name,double diameter,bool offset)
        {
            var sketch = def.Sketches.Add(plane,false);
            sketch.Name = name+" section";
            var circle = sketch.SketchCircles.AddByCenterRadius(tg.CreatePoint2d(offset ? segment.Offset : 0,0),diameter/2);
            var center = circle.CenterSketchPoint;
            // A fixed local datum forces diameter changes to move both outlet circles.
            var origin = offset ? sketch.SketchPoints.Add(tg.CreatePoint2d(0,0),false) : center;
            sketch.GeometricConstraints.AddGround((SketchEntity)origin);
            var dim = sketch.DimensionConstraints.AddDiameter((SketchEntity)circle,
                tg.CreatePoint2d(center.Geometry.X+diameter*0.65,diameter*0.35)).Parameter;
            dim.Name = name;
            dim.Value = diameter;
            if (offset)
            {
                sketch.GeometricConstraints.AddHorizontalAlign(origin,center);
                var shift = sketch.DimensionConstraints.AddTwoPointDistance(origin,center,
                    DimensionOrientationEnum.kHorizontalDim,tg.CreatePoint2d(segment.Offset/2,-diameter*0.7)).Parameter;
                if (name=="OutletOD")
                {
                    shift.Name = "ReducerOffset";
                    shift.Expression = "abs(InletOD - OutletOD) / 2";
                }
                else shift.Expression = "ReducerOffset";
            }
            return sketch.Profiles.AddForSolid(true);
        }
        var lofts = def.Features.LoftFeatures;
        LoftFeature Loft(string suffix,double from,double to,PartFeatureOperationEnum operation)
        {
            var sections = app.TransientObjects.CreateObjectCollection();
            sections.Add(Section(inlet,"Inlet"+suffix,from,false));
            sections.Add(Section(outlet,"Outlet"+suffix,to,segment.Offset>0));
            return lofts.Add(lofts.CreateLoftDefinition(sections,operation));
        }
        var body = Loft("OD",segment.InletOD,segment.OutletOD,PartFeatureOperationEnum.kJoinOperation);
        body.Name = segment.Offset>0 ? "Eccentric reducer" : "Concentric reducer";
        var bore = Loft("ID",segment.InletID,segment.OutletID,PartFeatureOperationEnum.kCutOperation);
        bore.Name = "Reducer bore";
        return (PartFeature)bore;
    }

    // An annulus centred on the part origin. Both diameters are named parameters.
    private Profile Ring(PartComponentDefinition def,PlanarSketch sketch,string outer,double od,string inner,double id,out SketchPoint origin)
    {
        origin = (SketchPoint)sketch.AddByProjectingEntity(def.WorkPoints[1]);
        var center = origin;
        void Rim(string name,double diameter,double side)
        {
            var circle = sketch.SketchCircles.AddByCenterRadius(center,diameter/2);
            var size = sketch.DimensionConstraints.AddDiameter((SketchEntity)circle,tg.CreatePoint2d(side*od*0.65,od*0.35)).Parameter;
            // A name that already exists links this section to the first one.
            if (name.StartsWith("=")) { size.Expression = name.Substring(1); return; }
            size.Name = name;
            size.Value = diameter;
        }
        Rim(outer,od,1);
        Rim(inner,id,-1);
        return sketch.Profiles.AddForSolid(true);
    }

    private static ExtrudeFeature Extrude(PartComponentDefinition def,Profile profile,object distance,bool forward,string name)
    {
        var extrusions = def.Features.ExtrudeFeatures;
        var definition = extrusions.CreateExtrudeDefinition(profile,PartFeatureOperationEnum.kJoinOperation);
        definition.SetDistanceExtent(distance,forward ? PartFeatureExtentDirectionEnum.kPositiveExtentDirection : PartFeatureExtentDirectionEnum.kNegativeExtentDirection);
        var feature = extrusions.Add(definition);
        feature.Name = name;
        return feature;
    }
    private static Parameter Distance(ExtrudeFeature feature) => ((DistanceExtent)feature.Extent).Distance;

    private static WorkPlane PlaneAt(PartComponentDefinition def,double distance,string expression)
    {
        var plane = def.WorkPlanes.AddByPlaneAndOffset(def.WorkPlanes[3],distance);
        plane.Visible = false;
        ((PlaneAndOffsetWorkPlaneDef)plane.Definition).Offset.Expression = expression;
        return plane;
    }

    // Straight pipe and flat gasket.
    private PartFeature BuildRing(PartComponentDefinition def,Segment segment)
    {
        string name = segment.Prefix;
        var profile = Ring(def,def.Sketches.Add(def.WorkPlanes[3],false),name+"OD",segment.InletOD,name+"ID",segment.InletID,out _);
        var feature = Extrude(def,profile,segment.Size,true,name);
        Distance(feature).Name = segment.Kind==Kind.Gasket ? "GasketThickness" : "StraightLength";
        return (PartFeature)feature;
    }

    // The neck runs the whole length. The disc sits at the face end.
    private PartFeature BuildFlange(PartComponentDefinition def,Segment segment)
    {
        double neck = Math.Min(segment.InletOD,segment.OutletOD), disc = Math.Max(segment.InletOD,segment.OutletOD);
        var feature = Extrude(def,Ring(def,def.Sketches.Add(def.WorkPlanes[3],false),"PipeOD",neck,"FlangeID",segment.InletID,out _),segment.Size,true,"Neck");
        Distance(feature).Name = "FlangeLength";
        var plane = segment.FaceFirst ? def.WorkPlanes[3] : PlaneAt(def,segment.Size,"FlangeLength");
        var plate = Extrude(def,Ring(def,def.Sketches.Add(plane,false),"FlangeOD",disc,"=FlangeID",segment.InletID,out _),segment.Thickness,segment.FaceFirst,"Flange");
        Distance(plate).Name = "FlangeThickness";
        return (PartFeature)plate;
    }

    private PartFeature BuildElbow(PartComponentDefinition def,Segment segment)
    {
        double od = segment.InletOD, id = segment.InletID, radius = segment.Size, straight = segment.StraightEnd;
        var plane = def.WorkPlanes[3];
        if (straight>0)
        {
            var start = Extrude(def,Ring(def,def.Sketches.Add(plane,false),"ElbowOD",od,"ElbowID",id,out _),straight,true,"Inlet end");
            Distance(start).Name = "ElbowStraight";
            plane = PlaneAt(def,straight,"ElbowStraight");
        }
        var sketch = def.Sketches.Add(plane,false);
        sketch.Name = "Elbow section";
        var profile = Ring(def,sketch,straight>0 ? "=ElbowOD" : "ElbowOD",od,straight>0 ? "=ElbowID" : "ElbowID",id,out var origin);
        var axis = sketch.SketchLines.AddByTwoPoints(tg.CreatePoint2d(radius,0),tg.CreatePoint2d(radius,od));
        axis.Construction = true;
        sketch.GeometricConstraints.AddVertical((SketchEntity)axis);
        sketch.GeometricConstraints.AddHorizontalAlign(origin,axis.StartSketchPoint);
        var distance = sketch.DimensionConstraints.AddTwoPointDistance(origin,axis.StartSketchPoint,
            DimensionOrientationEnum.kHorizontalDim,tg.CreatePoint2d(radius/2,-od*0.8)).Parameter;
        distance.Name = "BendRadius";
        distance.Value = radius;
        sketch.DimensionConstraints.AddTwoPointDistance(axis.StartSketchPoint,axis.EndSketchPoint,
            DimensionOrientationEnum.kVerticalDim,tg.CreatePoint2d(radius+od/2,od/2)).Parameter.Expression = "ElbowOD";
        var bend = def.Features.RevolveFeatures.AddByAngle(profile,axis,segment.AngleRadians,
            PartFeatureExtentDirectionEnum.kPositiveExtentDirection,PartFeatureOperationEnum.kJoinOperation);
        ((AngleExtent)bend.Extent).Angle.Name = "BendAngle";
        bend.Name = "Elbow";
        if (!(straight>0)) return (PartFeature)bend;

        // Continue from the flat end of the bend, so the outlet follows a later change of angle or radius.
        double a = segment.AngleRadians;
        var normal = new XYZ(Math.Sin(a),0,Math.Cos(a));
        var middle = new XYZ(radius*(1-Math.Cos(a)),0,straight+radius*Math.Sin(a));
        Face? end = null;
        foreach (Face face in def.SurfaceBodies[1].Faces)
            if (Connection.TryAnnulus(face,false,out var center,out _,out _) && (center-middle).Length<Tolerance &&
                (Connection.Normal(face).Unit()-normal).Length<Tolerance) end = face;
        if (end==null) throw new InvalidOperationException("The bend end could not be found.");
        var section = def.Sketches.Add(end,false);
        foreach (Edge edge in end.Edges) section.AddByProjectingEntity(edge);
        bool outward = new XYZ(section.PlanarEntityGeometry.Normal).Dot(normal)>0;
        var last = Extrude(def,section.Profiles.AddForSolid(true),straight,outward,"Outlet end");
        Distance(last).Expression = "ElbowStraight";
        return (PartFeature)last;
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

    internal Connection Place(AssemblyDocument assembly,Segment segment,string path,bool first)
    {
        var port = segment.Inlet;
        var source = port.CheckedOuterEdge();
        var def = assembly.ComponentDefinition;
        var tx = app.TransactionManager.StartTransaction((_Document)assembly,"Place "+segment.Prefix);
        try
        {
            var part = def.Occurrences.Add(path,Placement(segment));
            var start = RimAt(part,port.Center,segment.InletOD);
            if(RouteInfo.Marked(assembly.AttributeSets)) RouteInfo.Mark(part,segment.Prefix,null,segment.Standard);
            part.Grounded=first;
            var insert = first ? null : def.Constraints.AddInsertConstraint2(source,start,!port.Flipped,0.0,!segment.RequiresRoll);
            var turn = !first && segment.RequiresRoll ? OrientFitting(def,source.ContainingOccurrence,part,3) : null;
            if (!assembly.Update2(false) || (insert!=null && insert.HealthStatus != HealthStatusEnum.kUpToDateHealth) ||
                (turn != null && turn.HealthStatus != HealthStatusEnum.kUpToDateHealth))
                throw new InvalidOperationException("Inventor could not solve the connection.");
            port.CheckedEdge();
            if(start.Geometry is not Circle solved || (new XYZ(solved.Center)-port.Center).Length>Tolerance ||
                !Connection.MatchingOD(2*solved.Radius,segment.InletOD))
                throw new InvalidOperationException("The inlet moved during placement.");
            var outlet = Connection.Read(RimAt(part,segment.End,segment.OutletOD));
            if (!outlet.CanCreate || Math.Abs(outlet.OD!.Value-segment.OutletOD)>Tolerance ||
                Math.Abs(outlet.ID!.Value-segment.OutletID)>Tolerance ||
                (outlet.Direction-segment.OutletDirection).Length>Tolerance)
                throw new InvalidOperationException("The new outlet does not match the preview.");
            beforeCommit?.Invoke();
            tx.End();
            return outlet;
        }
        catch
        {
            tx.Abort();
            throw;
        }
    }

    internal Connection PlaceCatalog(AssemblyDocument assembly,CatalogPlacement plan,bool first=false,_Document? scope=null)
    {
        if (!assembly.IsModifiable || (assembly.RequiresUpdate && !assembly.Update2(false)))
            throw new InvalidOperationException("Update the assembly and check edit access before routing.");
        var port=plan.Source;
        plan.Member.VerifyFile();
        var source=port.CheckedOuterEdge();
        var def=assembly.ComponentDefinition;
        var tx=app.TransactionManager.StartTransaction(scope ?? (_Document)assembly,"Place component");
        try
        {
            var part=def.Occurrences.Add(plan.Member.FileName,plan.Transform(tg));
            if(!plan.Member.IsCustom && (part.Definition is not PartComponentDefinition definition || !definition.IsContentMember))
                throw new InvalidOperationException("The inserted part is not a standard Content Center member.");
            if(RouteInfo.Marked(assembly.AttributeSets))
                RouteInfo.Mark(part,plan.Member.FamilyId==null ? "Inline" : "Content",plan.Member);
            part.Grounded=first;
            var start=RimAt(part,port.Center,plan.Inlet.OD,port.Direction*(-1));
            var insert=first ? null : def.Constraints.AddInsertConstraint(source,start,!port.Flipped,0.0);
            var turn=first ? null : OrientFitting(def,source.ContainingOccurrence,part,plan.Inlet.Axis,start);
            if(!assembly.Update2(false) || (insert!=null && insert.HealthStatus!=HealthStatusEnum.kUpToDateHealth) ||
                (turn!=null && turn.HealthStatus!=HealthStatusEnum.kUpToDateHealth))
                throw new InvalidOperationException("Inventor could not constrain this fitting.");
            port.CheckedEdge();
            // Traverse occurrence geometry once after the solver, irrespective of the number of ports.
            var ends=plan.Member.FamilyId==null ? new[]{plan.Inlet,plan.Outlet} : plan.Member.Ports.ToArray();
            var centers=ends.Select(p=>plan.Position(p.Center)).ToArray();
            var normals=ends.Select(p=>plan.Rotate(p.Normal)).ToArray();
            var verified=new Connection?[ends.Length];
            foreach(var body in Bodies(part))
            foreach(Edge edge in body.Edges)
            {
                if(edge.GeometryType!=CurveTypeEnum.kCircleCurve || edge.Geometry is not Circle circle) continue;
                var center=new XYZ(circle.Center);
                double diameter=2*circle.Radius;
                for(int i=0;i<ends.Length;i++)
                {
                    if(!Connection.MatchingOD(diameter,ends[i].OD) || (center-centers[i]).Length>=Tolerance) continue;
                    var live=Connection.Read(edge,true);
                    if(!live.CanCreate || (live.Direction-normals[i]).Length>Tolerance) continue;
                    if(verified[i]!=null || Math.Abs(live.ID!.Value-ends[i].ID)>Tolerance)
                        throw new InvalidOperationException("Ambiguous or changed connection. Inspect the member again.");
                    verified[i]=live;
                }
            }
            if(verified.Any(c=>c==null)) throw new InvalidOperationException("The catalog connections changed. Inspect the member again.");
            var outlet=verified[Array.IndexOf(ends,plan.Outlet)];
            if(outlet==null) throw new InvalidOperationException("The selected outlet could not be verified.");
            beforeCommit?.Invoke();
            tx.End();
            return outlet;
        }
        catch { tx.Abort(); throw; }
    }

    // LockRotation would align circular seams and discard the selected roll.
    // Measure the angle about the fitting's actual inlet axis, which need not be local Z.
    internal static AngleConstraint OrientFitting(AssemblyComponentDefinition def, ComponentOccurrence previous,
        ComponentOccurrence fitting, int normalIndex,Edge? inlet=null)
    {
        WorkAxisProxy Axis(ComponentOccurrence occurrence,int index)
        {
            var axes = occurrence.Definition is AssemblyComponentDefinition assembly
                ? assembly.WorkAxes : ((PartComponentDefinition)occurrence.Definition).WorkAxes;
            occurrence.CreateGeometryProxy(axes[index],out object proxy);
            return (WorkAxisProxy)proxy;
        }
        object normal;
        XYZ n;
        if(normalIndex>0)
        {
            var axis=Axis(fitting,normalIndex);
            normal=axis;
            n=new XYZ(axis.Line.Direction);
        }
        else
        {
            // A planar inlet is a valid Inventor angle-constraint reference vector.
            Face? reference=null;
            foreach(Face face in inlet!.Faces)
                if(face.SurfaceType==SurfaceTypeEnum.kPlaneSurface) reference=face;
            if(reference==null) throw new InvalidOperationException("The inlet plane is unavailable.");
            normal=reference;
            n=Connection.Normal(reference).Unit();
        }
        WorkAxisProxy Transverse(ComponentOccurrence part,int preferred)
        {
            var best=Axis(part,preferred);
            double alignment=Math.Abs(new XYZ(best.Line.Direction).Dot(n));
            for(int i=1;i<=3 && alignment>1e-7;i++)
            {
                if(i==preferred) continue;
                var candidate=Axis(part,i);
                double score=Math.Abs(new XYZ(candidate.Line.Direction).Dot(n));
                if(score<alignment) { best=candidate; alignment=score; }
            }
            return best;
        }
        var from=Transverse(previous,2);
        var to=Transverse(fitting,1);
        var a=new XYZ(from.Line.Direction);
        var b=new XYZ(to.Line.Direction);
        double roll=Math.Atan2(n.Dot(a.Cross(b)),a.Dot(b)-a.Dot(n)*b.Dot(n));
        if (roll < -1e-9) roll += 2*Math.PI;
        if (Math.Abs(roll)<1e-9) roll = 0;
        return def.Constraints.AddAngleConstraint(from,to,roll,
            AngleConstraintSolutionTypeEnum.kReferenceVectorSolution,normal);
    }

    internal static System.Collections.Generic.IEnumerable<SurfaceBody> Bodies(ComponentOccurrence part)
    {
        if(part.Suppressed) yield break;
        if(part.DefinitionDocumentType==DocumentTypeEnum.kAssemblyDocumentObject)
        {
            foreach(ComponentOccurrence child in part.SubOccurrences)
                foreach(var body in Bodies(child)) yield return body;
        }
        else if(part.DefinitionDocumentType==DocumentTypeEnum.kPartDocumentObject)
        {
            foreach(SurfaceBody body in part.SurfaceBodies)
                if(body.IsSolid) yield return body;
        }
    }

    internal static Edge RimAt(ComponentOccurrence part,XYZ center,double diameter,XYZ? outward=null)
    {
        Edge? match=null;
        foreach(var body in Bodies(part))
        foreach (Edge rim in body.Edges)
            if (rim.GeometryType==CurveTypeEnum.kCircleCurve && rim.Geometry is Circle c &&
                Connection.MatchingOD(2*c.Radius,diameter) && (new XYZ(c.Center)-center).Length<Tolerance)
            {
                if(outward.HasValue)
                {
                    var end=Connection.Read(rim,true);
                    if(!end.CanCreate || (end.Direction-outward.Value).Length>Tolerance) continue;
                }
                if(match!=null)
                    throw new InvalidOperationException("Multiple edges match this connection. Choose an unambiguous port.");
                match=rim;
            }
        return match ?? throw new InvalidOperationException("The part does not match the confirmed position or direction.");
    }
}