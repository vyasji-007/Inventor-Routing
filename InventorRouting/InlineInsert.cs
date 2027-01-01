using System;
using System.Collections.Generic;
using System.Linq;
using Inventor;

namespace Routing;

public sealed partial class Server
{
    // The two constraints that RouteRun creates between the main assembly and the first routed part.
    private sealed record Anchor(ComponentOccurrence Owner,InsertConstraint Insert,AngleConstraint Turn,EdgeProxy Source);
    // A pipe that can be cut at a distance. Direction and lengths are in route coordinates (cm).
    private sealed record Pipe(XYZ Start,XYZ Direction,double Length,double OD,double ID,InsertConstraint? Next);
    // A place on a routed part where a component can go. Without a joint, anchor or pipe it is an open end.
    private sealed record InsertPoint(string Label,Connection Port,InsertConstraint? Joint=null,Anchor? Start=null,Pipe? Cut=null,bool FromEnd=false)
    {
        internal bool Open=>Joint==null && Start==null && Cut==null;
    }

    private static ComponentOccurrence? Holder(object? entity)=>entity switch
    {
        EdgeProxy edge=>edge.ContainingOccurrence,
        FaceProxy face=>face.ContainingOccurrence,
        SurfaceBodyProxy body=>body.ContainingOccurrence,
        VertexProxy vertex=>vertex.ContainingOccurrence,
        WorkAxisProxy axis=>axis.ContainingOccurrence,
        WorkPlaneProxy plane=>plane.ContainingOccurrence,
        ComponentOccurrence occurrence=>occurrence,
        _=>null
    };

    // Inventor defines ParentOccurrence only below the top level.
    private static ComponentOccurrence? Above(ComponentOccurrence part)
    {
        try { return part.ParentOccurrence; }
        catch(System.Runtime.InteropServices.COMException) { return null; }
    }

    // A pick inside a routed valve assembly belongs to the whole valve.
    private static ComponentOccurrence? Routed(object entity)
    {
        for(var part=Holder(entity);part!=null;part=Above(part))
        {
            var native=part is ComponentOccurrenceProxy proxy ? proxy.NativeObject : part;
            if(Kind(native)!="") return native;
        }
        return null;
    }

    private static bool On(object? entity,ComponentOccurrence item)
    {
        for(var part=Holder(entity);part!=null;part=Above(part))
            if((part is ComponentOccurrenceProxy proxy ? proxy.NativeObject : part)==item) return true;
        return false;
    }

    // The route's occurrence in the main assembly, or null when the route itself is open.
    private static ComponentOccurrence? OwnerOf(AssemblyDocument top,AssemblyDocument route)
    {
        if(top==route) return null;
        var owners=top.ComponentDefinition.Occurrences.AllReferencedOccurrences[route];
        if(owners.Count!=1 || route.ReferencingDocuments.Count!=1 || owners[1].Suppressed || owners[1].Parent!=top.ComponentDefinition)
            throw new InvalidOperationException("Select a single unshared route directly in the main assembly.");
        return owners[1];
    }

    private static Anchor? FindAnchor(ComponentOccurrence owner,ComponentOccurrence item)
    {
        var links=owner.Constraints.Cast<AssemblyConstraint>().ToArray();
        var inserts=links.OfType<InsertConstraint>().Where(c=>On(c.EntityTwo,item) && !On(c.EntityOne,item)).ToArray();
        var turns=links.OfType<AngleConstraint>().Where(c=>
            c.SolutionType==AngleConstraintSolutionTypeEnum.kReferenceVectorSolution && On(c.ReferenceVectorEntity,item)).ToArray();
        if(inserts.Length!=1 || turns.Length!=1) return null;
        var (insert,turn)=(inserts[0],turns[0]);
        if(insert.Suppressed || turn.Suppressed || Unsolved((AssemblyConstraint)insert) || Unsolved((AssemblyConstraint)turn) ||
            Math.Abs((double)insert.Distance.Value)>1e-5 || insert.EntityOne is not EdgeProxy source) return null;
        return new Anchor(owner,insert,turn,source);
    }

    private XYZ Move(XYZ point,Matrix matrix)
    {
        var p=app.TransientGeometry.CreatePoint(point.X,point.Y,point.Z);
        p.TransformBy(matrix);
        return new XYZ(p);
    }

    // Library members publish their connection points. Ignore other flat rings on them.
    private XYZ[]? Published(ComponentOccurrence item)
    {
        if(item.Definition is not PartComponentDefinition { IsContentMember: true } def) return null;
        try
        {
            var member=new CatalogMember(((Document)def.Document).FullFileName,def,true);
            return member.Ports.Select(p=>Move(p.Center,item.Transformation)).ToArray();
        }
        catch(Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); return null; }
    }

    private static bool Same(XYZ a,XYZ b)=>(a-b).Length<1e-5;

    // Every place on this part where a component can go: joints, the route start, open ends and along a pipe.
    private List<InsertPoint> InsertPoints(ComponentOccurrence? owner,ComponentOccurrence item)
    {
        var joints=new List<InsertPoint>();
        var before=new List<InsertPoint>();
        var ends=new List<InsertPoint>();
        var used=new List<XYZ>();
        // An olet hangs on its pipe, so its only end leads outward.
        bool incoming=Kind(item)=="Olet";
        string Size(Connection port)=>$"   ·   OD {port.OD*10:0.###} mm";
        foreach(var joint in item.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>().Where(c=>!c.Suppressed))
        {
            bool outgoing=joint.AffectedOccurrenceOne.Name==item.Name;
            incoming|=!outgoing;
            used.Add(Connection.Read(outgoing ? joint.EntityOne : joint.EntityTwo,true).Center);
            var source=Connection.Read(joint.EntityOne,true);
            if(source.CanCreate && joint.AxesOpposed && Math.Abs((double)joint.Distance.Value)<=1e-5)
                (outgoing ? joints : before).Add(new InsertPoint(
                    $"Between {joint.AffectedOccurrenceOne.Name} and {joint.AffectedOccurrenceTwo.Name}"+Size(source),source,joint));
        }
        // Ends that the main assembly or another route already uses.
        var outside=new List<XYZ>();
        if(owner!=null)
        {
            var inverse=owner.Transformation.Copy();
            inverse.Invert();
            foreach(var link in owner.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>().Where(c=>!c.Suppressed))
                foreach(var entity in new[]{link.EntityOne,link.EntityTwo})
                    if(On(entity,item) && entity is EdgeProxy { Geometry: Circle circle }) outside.Add(Move(new XYZ(circle.Center),inverse));
        }
        used.AddRange(outside);
        var rings=OpenEnds.Measure(item);
        Connection? End(Ring ring)
        {
            try
            {
                var end=Connection.Read(RouteBuilder.RimAt(item,ring.Center,ring.OD,ring.Normal),true);
                return end.CanCreate ? end : null;
            }
            catch(InvalidOperationException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); return null; }
        }
        var anchor=incoming || owner==null ? null : FindAnchor(owner,item);
        if(anchor!=null)
        {
            var inverse=anchor.Owner.Transformation.Copy();
            inverse.Invert();
            var inlet=Move(Connection.Read(anchor.Insert.EntityTwo,true).Center,inverse);
            var ring=rings.FirstOrDefault(r=>Same(r.Center,inlet));
            if(ring!=null && End(ring) is Connection start)
                before.Add(new InsertPoint($"Route start, before {item.Name}"+Size(start),start,null,anchor));
        }
        var outer=OpenEnds.Outer(rings);
        var published=Published(item);
        if(published!=null && outer.Any(r=>published.Any(p=>Same(p,r.Center))))
            outer=outer.Where(r=>published.Any(p=>Same(p,r.Center))).ToArray();
        foreach(var ring in outer)
        {
            if(used.Any(p=>Same(p,ring.Center)) || End(ring) is not Connection end) continue;
            used.Add(end.Center);
            end.Joint=FaceJoint(item,rings,end);
            // The first part has an inlet too. Without its connection to the main assembly the two ends look alike.
            ends.Add(new InsertPoint($"Open end of {item.Name}"+Size(end)+(incoming || anchor!=null ? "" : "   ·   can be the route start"),end));
        }
        var along=new List<InsertPoint>();
        if(PipeOf(item,rings,outside) is Pipe pipe && End(new Ring(pipe.Start,pipe.Direction*(-1),pipe.OD,pipe.ID)) is Connection inletEnd)
        {
            string first=before.Count>0 && before[0].Joint!=null ? before[0].Joint!.AffectedOccurrenceOne.Name : "its start";
            string last=pipe.Next!=null ? pipe.Next.AffectedOccurrenceTwo.Name : "its free end";
            along.Add(new InsertPoint($"Along {item.Name}, distance from {first}",inletEnd,Cut:pipe));
            along.Add(new InsertPoint($"Along {item.Name}, distance from {last}",inletEnd,Cut:pipe,FromEnd:true));
        }
        return joints.Concat(ends).Concat(along).Concat(before).ToList();
    }

    // A fabricated Straight runs from its origin along Z. Returns null when it cannot be cut.
    private Pipe? PipeOf(ComponentOccurrence item,Ring[] rings,List<XYZ> outside)
    {
        if(Kind(item)!="Straight" || item.Definition is not PartComponentDefinition def) return null;
        var length=def.Parameters.Cast<Parameter>().FirstOrDefault(p=>p.Name=="StraightLength");
        if(length==null) return null;
        double size=(double)length.Value;
        XYZ start=Move(default,item.Transformation),end=Move(new XYZ(0,0,size),item.Transformation),direction=(end-start).Unit();
        var ring=rings.FirstOrDefault(r=>Same(r.Center,end) && Same(r.Normal,direction));
        if(ring==null || !rings.Any(r=>Same(r.Center,start)) || outside.Any(p=>Same(p,end))) return null;
        var next=item.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>().Where(c=>!c.Suppressed &&
            Same(Connection.Read(c.AffectedOccurrenceOne.Name==item.Name ? c.EntityOne : c.EntityTwo,true).Center,end)).ToArray();
        if(next.Length>1 || (next.Length==1 && (next[0].AffectedOccurrenceOne.Name!=item.Name || !next[0].AxesOpposed ||
            Math.Abs((double)next[0].Distance.Value)>1e-5))) return null;
        return new Pipe(start,direction,size,ring.OD,ring.ID,next.FirstOrDefault());
    }

    // After a flange or gasket the next part has to close the joint.
    private Joint? FaceJoint(ComponentOccurrence item,Ring[] rings,Connection end)
    {
        double od=end.OD!.Value*10,bore=end.ID!.Value*10;
        string kind=Kind(item),type=kind;
        if(kind=="Content")
        {
            string id=RouteInfo.Read(item,"Family");
            type=Saved().Families.FirstOrDefault(f=>f.Id==id)?.Type ?? "";
        }
        if(type=="Gasket") return new Joint(od,bore,null,null,true);
        if(kind=="Flange" && item.Definition is PartComponentDefinition flange)
            return Math.Abs((double)flange.Parameters["FlangeOD"].Value*10-od)<1e-3 ?
                Table.Face(od,bore) ?? new Joint(od,bore,(double)flange.Parameters["PipeOD"].Value*10) : null;
        return OpenEnds.Flange(rings,end.Center,end.Direction,end.OD.Value,kind=="Content",type=="Flange");
    }

    private void ContinueRoute(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence item)
    {
        if(string.IsNullOrEmpty(route.FullFileName)) throw new InvalidOperationException("Save the route assembly first.");
        var owner=OwnerOf(top,route);
        var ends=InsertPoints(owner,item).Where(p=>p.Open).ToArray();
        if(ends.Length==0)
            throw new InvalidOperationException($"{item.Name} has no open end. Select the part at the free end of the route, or a Tee with a free branch. Use Insert Inline to add a component in between.");
        int index=0;
        if(ends.Length>1)
        {
            using var dialog=new RouteDialog(top,"Continue Route",270);
            index=dialog.Choose(this,"Choose the end to continue from",ends.Select(p=>p.Label).ToArray(),false,"Continue");
            if(index<0) return;
        }
        StartRun(new RouteRun(app,top,route,owner),ends[index].Port);
    }

    private void InsertComponent(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence item)
    {
        var points=InsertPoints(OwnerOf(top,route),item);
        if(points.Count==0)
            throw new InvalidOperationException("This part has no face-to-face connection and no open circular end.");
        int place;
        double distance;
        bool keep;
        using(var choose=new RouteDialog(top,"Insert Inline",290))
            if(!choose.Position(this,points.Select(p=>p.Label).ToArray(),points.Select(p=>p.Cut?.Length*10).ToArray(),out place,out distance,out keep)) return;
        var point=points[place];
        if(point.Cut!=null) CheckPipe(route,item);
        var file=ChooseComponent(this);
        if(file==null) return;
        var member=CatalogMember.OpenComponent(app,file,point.Port);
        var next=point.Joint!=null ? Connection.Read(point.Joint.EntityTwo,true) :
            point.Start!=null ? Connection.Read(point.Start.Source,true) :
            // Both sides of a cut have the size of the pipe.
            point.Cut!=null ? point.Port : null;
        using var dialog=new RouteDialog(top,"Insert Inline",440);
        string effect=point.Start!=null ? "The whole route moves so that this component meets the starting edge." :
            point.Joint!=null || (point.Cut?.Next!=null && !keep) ? "Downstream components move by the face-to-face distance." :
            point.Cut!=null && keep ? "The component takes its length out of the pipe. Everything after it stays in place." : "Existing components stay in place.";
        var placement=dialog.Insert(this,point.Port,member,next,!point.Open && point.Start==null,point.Start!=null,effect);
        if(placement==null) return;
        if(point.Joint!=null) InsertAtJoint(top,route,point.Joint,placement);
        else if(point.Start!=null) InsertAtStart(top,route,item,point.Start,placement);
        else if(point.Cut!=null) InsertInPipe(top,route,item,point.Cut,placement,Segment.Cut(point.Cut.Length,placement.Length,distance/10,point.FromEnd,keep),keep);
        else Modify(top,route,"Add component at open end",()=>new RouteBuilder(app).PlaceCatalog(route,placement));
    }

    private void InsertAtJoint(AssemblyDocument top,AssemblyDocument route,InsertConstraint joint,CatalogPlacement placement) =>
        Modify(top,route,"Insert inline component",()=>Reconnect(route,joint,new RouteBuilder(app).PlaceCatalog(route,placement)));

    // Moves an existing joint, with everything after it, to a new outlet.
    private static Connection Reconnect(AssemblyDocument route,InsertConstraint joint,Connection outlet)
    {
        var converted=joint.ConvertToInsertConstraint2(outlet.CheckedEdge(),joint.EntityTwo,true,0d,joint.LockRotation);
        if(!route.Update2(false) || converted.HealthStatus!=HealthStatusEnum.kUpToDateHealth)
            throw new InvalidOperationException("The downstream joint could not be reconnected.");
        var next=Connection.Read(converted.EntityTwo,true);
        if(!next.CanCreate || !Same(next.Center,outlet.Center) || !Same(next.Direction*(-1),outlet.Direction))
            throw new InvalidOperationException("The downstream inlet does not match the new outlet.");
        return next;
    }

    private static PartDocument CheckPipe(AssemblyDocument route,ComponentOccurrence straight)
    {
        var part=(PartDocument)straight.Definition.Document;
        if(!part.IsModifiable) throw new InvalidOperationException("The part is not editable.");
        if(part.ReferencingDocuments.Count>1 || route.ComponentDefinition.Occurrences.AllReferencedOccurrences[part].Count>1)
            throw new InvalidOperationException("This pipe's file is used more than once, so cutting it would change the other places too. Save a copy of the pipe under its own name first.");
        if(string.IsNullOrEmpty(route.FullFileName)) throw new InvalidOperationException("Save the route assembly first.");
        return part;
    }

    // Shortens the pipe, places the component at the cut and adds the rest of the pipe after it.
    private void InsertInPipe(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence straight,Pipe pipe,CatalogPlacement placement,
        (double First,double Second) cut,bool keep)
    {
        var part=CheckPipe(route,straight);
        var moved=SeatsOn(route,straight).Select(s=>(Seat:s,At:AfterCut(pipe.Length,cut.First,cut.Second,s.Distance,s.Radius,s.Item.Name)))
            .Where(s=>s.At!=null).ToArray();
        var builder=new RouteBuilder(app);
        var path=RouteBuilder.NextPath(System.IO.Path.GetDirectoryName(route.FullFileName)!,"Straight");
        // Saving a file inside the assembly transaction is not safe, so the rest of the pipe is created first.
        var rest=builder.MakeFile(Segment.Rest(placement.Source,cut.Second,pipe.OD,pipe.ID),path);
        bool placed=false;
        try
        {
            placed=Modify(top,route,"Insert in pipe",()=>{
                bool olets=SeatsOn(route,straight).Length>0;
                if(olets) Holes.Close(app,straight);
                var length=((PartComponentDefinition)straight.Definition).Parameters["StraightLength"];
                length.Value=cut.First;
                if(!part.Update2(false) || !route.Update2(false)) throw new InvalidOperationException("The pipe could not be shortened.");
                var end=Connection.Read(RouteBuilder.RimAt(straight,pipe.Start+pipe.Direction*cut.First,pipe.OD,pipe.Direction),true);
                var outlet=builder.PlaceCatalog(route,placement.On(end));
                var tail=builder.Place(route,Segment.Rest(outlet,cut.Second,pipe.OD,pipe.ID),path,false);
                var second=tail.CheckedEdge().ContainingOccurrence;
                foreach(var (seat,at) in moved) Rehost(route,seat,second,at!.Value);
                if(pipe.Next!=null) Reconnect(route,pipe.Next,tail);
                if(olets)
                {
                    Holes.Sync(app,route,straight);
                    Holes.Sync(app,route,second);
                }
                if(keep && !Same(tail.Center,pipe.Start+pipe.Direction*pipe.Length))
                    throw new InvalidOperationException("The end of the pipe moved.");
            });
        }
        finally { RouteBuilder.Release(rest,placed); }
    }

    // The new part goes upstream of the first routed part and takes over its connection to the main assembly.
    // The route then moves so that the new part meets the original starting edge.
    private void InsertAtStart(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence first,Anchor anchor,CatalogPlacement placement)
    {
        var def=route.ComponentDefinition;
        var main=top.ComponentDefinition;
        var source=Connection.Read(anchor.Source,true);
        if(!source.CanCreate) throw new InvalidOperationException("The starting connection is unavailable.");
        bool opposed=anchor.Insert.AxesOpposed;
        var facing=opposed ? source.Direction*(-1) : source.Direction;
        int parts=def.Occurrences.Count,inner=def.Constraints.Count,links=main.Constraints.Count;
        var broken=main.Constraints.Cast<AssemblyConstraint>().Count(Unsolved);
        var tx=app.TransactionManager.StartTransaction((_Document)top,"Insert at route start");
        try
        {
            anchor.Turn.Delete();
            anchor.Insert.Delete();
            var end=new RouteBuilder(app).PlaceCatalog(route,placement,false,(_Document)top);
            var rim=end.CheckedOuterEdge();
            var part=rim.ContainingOccurrence;
            while(Above(part) is ComponentOccurrence outer) part=outer;
            // Keep constraint order in flow direction. Reroute From reads the route from it.
            var joint=part.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>().Single();
            joint.ConvertToInsertConstraint2(joint.EntityTwo,joint.EntityOne,joint.AxesOpposed,0d,joint.LockRotation);
            part.Grounded=true;
            first.Grounded=false;
            if(!route.Update2(false)) throw new InvalidOperationException("The route did not update.");
            end.CheckedEdge();
            anchor.Owner.Transformation=Relocate(anchor.Owner.Transformation,end.Center,end.Direction,source.Center,facing);
            anchor.Owner.CreateGeometryProxy(rim,out object proxy);
            main.Constraints.AddInsertConstraint(anchor.Source,proxy,opposed,0);
            RouteBuilder.OrientFitting(main,anchor.Source.ContainingOccurrence,anchor.Owner,0,(Edge)proxy);
            if(!top.Update2(false) || def.Occurrences.Count!=parts+1 || def.Constraints.Count!=inner+2 ||
                main.Constraints.Count!=links || def.Constraints.Cast<AssemblyConstraint>().Any(Unsolved) ||
                main.Constraints.Cast<AssemblyConstraint>().Count(Unsolved)>broken)
                throw new InvalidOperationException("The route could not be reconnected to its starting part.");
            source.CheckedEdge();
            tx.End();
        }
        catch { tx.Abort(); throw; }
        app.ActiveView.Update();
    }

    private static bool Unsolved(AssemblyConstraint c)=>!c.Suppressed && c.HealthStatus!=HealthStatusEnum.kUpToDateHealth;

    private Matrix Relocate(Matrix pose,XYZ point,XYZ direction,XYZ target,XYZ facing)
    {
        XYZ Column(int i)=>new(pose.Cell[1,i],pose.Cell[2,i],pose.Cell[3,i]);
        var axes=new[]{Column(1),Column(2),Column(3)};
        XYZ Apply(XYZ v)=>axes[0]*v.X+axes[1]*v.Y+axes[2]*v.Z;
        var now=Apply(direction);
        for(int i=0;i<3;i++) axes[i]=Turn(axes[i],now,facing);
        var origin=target-Apply(point);
        var tg=app.TransientGeometry;
        Vector Vector(XYZ v)=>tg.CreateVector(v.X,v.Y,v.Z);
        var result=tg.CreateMatrix();
        result.SetCoordinateSystem(tg.CreatePoint(origin.X,origin.Y,origin.Z),Vector(axes[0]),Vector(axes[1]),Vector(axes[2]));
        return result;
    }

    // Shortest rotation that takes one direction to another, applied to v.
    internal static XYZ Turn(XYZ v,XYZ from,XYZ to)
    {
        double c=from.Dot(to);
        if(c<-1+1e-9)
        {
            var u=Segment.Transverse(from,0);
            return u*(2*u.Dot(v))-v;
        }
        var k=from.Cross(to);
        return v*c+k.Cross(v)+k*(k.Dot(v)/(1+c));
    }
}
