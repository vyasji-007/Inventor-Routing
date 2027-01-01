using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Inventor;
using Path=System.IO.Path;

namespace Routing;

internal static class RouteInfo
{
    private const string Tag="InventorRouting63";
    internal static bool Marked(AttributeSets sets) => sets.NameIsUsed[Tag];
    internal static string Read(ComponentOccurrence item,string key)
    {
        var sets=item.AttributeSets;
        if(!Marked(sets)) return "";
        var set=sets[Tag];
        return set.NameIsUsed[key] ? (string)set[key].Value : "";
    }

    internal static void Mark(ComponentOccurrence item,string kind,CatalogMember? member=null,string standard="")
    {
        var sets=item.AttributeSets;
        var set=Marked(sets) ? sets[Tag] : sets.Add(Tag);
        void Put(string name,string value)
        {
            if(set.NameIsUsed[name]) set[name].Value=value;
            else set.Add(name,ValueTypeEnum.kStringType,value);
        }
        Put("Kind",kind);
        if(standard.Length>0) Put("Standard",standard);
        if(member?.FamilyId!=null)
        {
            Put("Family",member.FamilyId);
            Put("Row",member.RowId!);
        }
    }

    // The direction of tee port 1 in the part's own coordinates, so that an edited tee keeps its port numbers.
    internal static void Port(ComponentOccurrence item,XYZ first)
    {
        var sets=item.AttributeSets;
        if(!Marked(sets)) return;
        var set=sets[Tag];
        string value=string.Join(";",new[]{first.X,first.Y,first.Z}.Select(v=>v.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture)));
        if(set.NameIsUsed["Port1"]) set["Port1"].Value=value;
        else set.Add("Port1",ValueTypeEnum.kStringType,value);
    }

    // The first removed part and everything after it, in flow order. A route can branch at a tee.
    internal static string[] Tail(string first,IEnumerable<(string From,string To)> links)
    {
        var edges=links.ToArray();
        var next=edges.ToLookup(e=>e.From,e=>e.To);
        var heads=edges.Select(e=>e.From).Except(edges.Select(e=>e.To)).ToArray();
        List<string> After(string name)
        {
            var found=new List<string> {name};
            for(int i=0;i<found.Count;i++) found.AddRange(next[found[i]].Where(n=>!found.Contains(n)));
            return found;
        }
        if(edges.GroupBy(e=>e.To).Any(g=>g.Count()!=1) || heads.Length!=1 || heads[0]==first ||
            After(heads[0]).Count!=edges.Length+1 || edges.All(e=>e.To!=first))
            throw new InvalidOperationException("Use a connected route without loops.");
        return After(first).ToArray();
    }

    internal static void MarkAssembly(AssemblyDocument doc) =>
        doc.AttributeSets.Add(Tag).Add("Version",ValueTypeEnum.kIntegerType,1);

    // The pipe specification of a route, by name. Routes from before version 2.9 have none.
    internal static string Specification(AssemblyDocument doc)
    {
        var sets=doc.AttributeSets;
        if(!Marked(sets)) return "";
        var set=sets[Tag];
        return set.NameIsUsed["Specification"] ? (string)set["Specification"].Value : "";
    }
    // It is written once and then stays with the route.
    internal static void Specify(AssemblyDocument doc,string name)
    {
        if(Specification(doc).Length==0) doc.AttributeSets[Tag].Add("Specification",ValueTypeEnum.kStringType,name);
    }
}

// The route's coordinate system coincides with the parent while the run is being built.
// Ground only the first child. Its nested inlet is constrained to the source in the parent.
internal sealed class RouteRun : IDisposable
{
    private readonly Application app;
    private readonly AssemblyDocument parent;
    private readonly string file;
    private AssemblyDocument? route;
    private ComponentOccurrence? instance;
    private bool updateFailed;

    private Action? trim;
    private readonly string? originalVersion;
    internal Matrix? Frame { get; }

    // Continue Route and Reroute From add to a finished route. Its owner is null when the route itself is open.
    private readonly bool reopened,unsaved;
    private readonly int attachments=2,references=1;
    private bool changed,replaced;
    internal void Replaced()=>replaced=true;

    internal RouteRun(Application app,AssemblyDocument parent,AssemblyDocument existing,ComponentOccurrence? owner,Action? trim=null)
    {
        reopened=true;
        unsaved=existing.Dirty;
        attachments=owner?.Constraints.Count ?? 0;
        references=existing.ReferencingDocuments.Count;
        this.app=app;
        this.parent=parent;
        file=existing.FullFileName;
        route=existing;
        instance=owner;
        Frame=owner?.Transformation.Copy();
        this.trim=trim;
        originalVersion=existing.ComponentDefinition.ModelGeometryVersion;
    }

    internal RouteRun(Application app,AssemblyDocument parent,string file)
    {
        CadPath.NewFile(file,".iam");
        this.app=app;
        this.parent=parent;
        this.file=file;
    }

    internal static string FileName(string folder,string name)
    {
        name=name.Trim();
        if(name.Length==0) return RouteBuilder.NextPath(folder,"Route",".iam");
        if(name.EndsWith(".iam",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
        CadPath.CheckName(name);
        return Path.Combine(folder,name+".iam");
    }

    // Next is where the route continues. An olet on the last pipe leaves the free end of the route as it was.
    private sealed record Placement(Connection Source,Connection Outlet,Connection Next,int Count,int Constraints);
    private readonly Stack<Placement> history=new();
    private void Remember(Connection source,Connection outlet,Connection? next=null)
    {
        var def=route!.ComponentDefinition;
        history.Push(new Placement(source,outlet,next ?? outlet,def.Occurrences.Count,def.Constraints.Count));
    }
    private readonly HashSet<PartDocument> pierced=new();
    internal bool CanUndo=>history.Count>0;
    internal AssemblyDocument? Document=>route;
    // Reroute From without a new part must leave the route untouched.
    internal bool Pending=>trim!=null;
    internal bool Detached=>route==null;
    // Finish leaves saving to the user when the route already had changes of their own.
    internal bool Unsaved=>reopened && unsaved && changed;
    private bool Standalone=>route!=null && route==parent;
    internal Connection Undo(Connection current)
    {
        if(!CanUndo || route==null || (instance==null && !Standalone))throw new InvalidOperationException("No placement to undo.");
        CheckFrame();
        var last=history.Peek();
        var def=route.ComponentDefinition;
        if(current!=last.Next || def.Occurrences.Count!=last.Count || def.Constraints.Count!=last.Constraints ||
            route.ReferencingDocuments.Count!=references ||
            (instance!=null && (parent.ComponentDefinition.Occurrences.AllReferencedOccurrences[route].Count!=1 ||
                instance.Constraints.Count!=attachments)) || def.Joints.Count!=0 || !route.IsModifiable || !parent.IsModifiable)
            throw new InvalidOperationException("Route changed or shared. Undo stopped.");
        var placed=last.Outlet.CheckedEdge().ContainingOccurrence;
        // An olet leaves a hole in its pipe, which has to be closed again.
        var pipe=RouteInfo.Read(placed,"Kind")=="Olet" ? last.Source.CheckedEdge().ContainingOccurrence : null;
        last.Source.CheckedEdge();
        bool first=last.Count==1 && !reopened;
        var tx=app.TransactionManager.StartTransaction(first?(_Document)parent:(_Document)route,"Undo routing placement");
        try
        {
            if(first) instance!.Delete2(true);
            else
            {
                placed.Delete2(true);
                if(pipe!=null)
                {
                    Holes.Sync(app,route,pipe);
                    last.Source.Rebind(pipe);
                }
                if(!route.Update2(false) || def.Occurrences.Count!=last.Count-1 ||
                    def.Constraints.Cast<AssemblyConstraint>().Any(c=>!c.Suppressed && c.HealthStatus!=HealthStatusEnum.kUpToDateHealth))
                    throw new InvalidOperationException("Could not restore the previous route end.");
                CheckFrame();
            }
            if(!parent.Update2(false))throw new InvalidOperationException("Cannot update the parent assembly.");
            last.Source.CheckedEdge();
            tx.End();
        }
        catch{tx.Abort();throw;}
        history.Pop();
        if(first)
        {
            var previous=route;
            route=null;instance=null;
            try { previous.ReleaseReference(); }
            catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
        }
        return last.Source;
    }

    internal Connection Add(Segment segment)
    {
        string path=RouteBuilder.NextPath(Path.GetDirectoryName(file)!,segment.Prefix);
        var outlet=Append(segment.Inlet,segment.InletOD,(doc,first)=>new RouteBuilder(app,trim).Create(doc,segment,path,first));
        outlet.Joint=segment.Next;
        return outlet;
    }

    // The olet branches off a pipe of this route. With stay, the route continues from the end where it was.
    internal Connection AddOlet(Segment segment,Connection end,bool stay)
    {
        if(route==null || trim!=null) throw new InvalidOperationException("Place a part of the route first.");
        CheckParent();
        CheckFrame();
        string path=RouteBuilder.NextPath(Path.GetDirectoryName(file)!,segment.Prefix);
        var pipe=end.CheckedEdge().ContainingOccurrence;
        var part=Holes.Check(route,pipe);
        var outlet=new RouteBuilder(app,()=>Holes.Sync(app,route,pipe)).Create(route,segment,path);
        pierced.Add(part);
        end.Rebind(pipe);
        Remember(end,outlet,stay ? end : outlet);
        changed=true;
        return stay ? end : outlet;
    }

    private void CheckParent()
    {
        if(!parent.IsModifiable || (parent.RequiresUpdate && !parent.Update2(false)))
            throw new InvalidOperationException("Update the parent assembly and check edit access.");
    }

    internal Connection Add(CatalogPlacement plan) =>
        Append(plan.Source,plan.Inlet.OD,(doc,first)=>new RouteBuilder(app,trim).PlaceCatalog(doc,plan,first));

    private Connection Append(Connection source,double inletOD,Func<AssemblyDocument,bool,Connection> place)
    {
        CheckParent();
        if(route!=null)
        {
            CheckFrame();
            if(trim!=null && (route.Dirty || route.ComponentDefinition.ModelGeometryVersion!=originalVersion))
                throw new InvalidOperationException("Route changed. Restart Reroute From.");
            var result=place(route,false);
            // The first reroute edit also trims the original tail. Do not undo just half of it.
            if(trim==null) Remember(source,result);
            trim=null;
            changed=true;
            return result;
        }

        var type=DocumentTypeEnum.kAssemblyDocumentObject;
        var doc=(AssemblyDocument)app.Documents.Add(type,app.FileManager.GetTemplateFile(type),false);
        try
        {
            var def=doc.ComponentDefinition;
            if(def.Occurrences.Count!=0) throw new InvalidOperationException("Use an empty assembly template.");
            RouteInfo.MarkAssembly(doc);
            var outlet=place(doc,true);
            var inlet=RouteBuilder.RimAt(def.Occurrences[1],source.Center,inletOD,source.Direction*(-1));
            CadPath.NewFile(file,".iam");
            doc.SaveAs(file,false);
            var top=parent.ComponentDefinition;
            var tx=app.TransactionManager.StartTransaction((_Document)parent,"Connect route assembly");
            try
            {
                var start=source.CheckedOuterEdge();
                instance=top.Occurrences.Add(file,app.TransientGeometry.CreateMatrix());
                instance.Grounded=false;
                instance.CreateGeometryProxy(inlet,out object proxy);
                var insert=top.Constraints.AddInsertConstraint(start,proxy,!source.Flipped,0);
                var turn=RouteBuilder.OrientFitting(top,start.ContainingOccurrence,instance,0,(Edge)proxy);
                if(!parent.Update2(false) || insert.HealthStatus!=HealthStatusEnum.kUpToDateHealth ||
                    turn.HealthStatus!=HealthStatusEnum.kUpToDateHealth)
                    throw new InvalidOperationException("Inventor could not attach the route inlet.");
                source.CheckedEdge();
                CheckFrame();
                tx.End();
            }
            catch { tx.Abort(); instance=null; throw; }
            route=doc;
            Remember(source,outlet);
            return outlet;
        }
        catch { doc.Close(true); throw; }
    }

    private void CheckFrame()
    {
        if(Standalone) return;
        if(instance==null || instance.Suppressed || (route!=null && (AssemblyDocument)instance.Definition.Document!=route))
            throw new InvalidOperationException("The active route is unavailable or was replaced.");
        var transform=instance.Transformation;
        for(int i=1;i<=3;i++)
            for(int j=1;j<=4;j++)
                if(Math.Abs(transform.Cell[i,j]-(Frame==null ? (i==j ? 1d : 0d) : Frame.Cell[i,j]))>1e-5)
                    throw new InvalidOperationException("The route moved relative to its starting position. Finish and select the current outlet.");
    }

    internal void Update(bool save=false)
    {
        if(route==null) return;
        if(save && replaced) changed=true;
        updateFailed=true;
        if((route.RequiresUpdate && !route.Update2(false)) || (parent.RequiresUpdate && !parent.Update2(false)))
            throw new InvalidOperationException("Check the route constraints before continuing.");
        CheckFrame();
        if(save && (!reopened || (changed && !unsaved)))
        {
            if(route.Dirty) route.Save2(false);
            // Saving the route does not save the pipes that were cut for an olet.
            foreach(var pipe in pierced) if(pipe.Dirty) pipe.Save2(false);
        }
        updateFailed=false;
    }

    public void Dispose()
    {
        if(route==null) return;
        try { if(trim==null && !updateFailed && route.Dirty) Update(true); }
        finally { if(!reopened) route.ReleaseReference(); route=null; }
    }
}
