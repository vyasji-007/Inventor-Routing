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

    internal static void Mark(ComponentOccurrence item,string kind,CatalogMember? member=null)
    {
        var sets=item.AttributeSets;
        var set=Marked(sets) ? sets[Tag] : sets.Add(Tag);
        void Put(string name,string value)
        {
            if(set.NameIsUsed[name]) set[name].Value=value;
            else set.Add(name,ValueTypeEnum.kStringType,value);
        }
        Put("Kind",kind);
        if(member?.FamilyId!=null)
        {
            Put("Family",member.FamilyId);
            Put("Row",member.RowId!);
        }
    }

    internal static string[] Tail(string start,IEnumerable<(string From,string To)> links)
    {
        var edges=links.ToArray();
        if(edges.GroupBy(e=>e.From).Any(g=>g.Count()!=1) || edges.GroupBy(e=>e.To).Any(g=>g.Count()!=1))
            throw new InvalidOperationException("Cannot trim a branched route.");
        var next=edges.ToDictionary(e=>e.From,e=>e.To);
        var heads=next.Keys.Except(next.Values).ToArray();
        var chain=new List<string>();
        if(heads.Length==1)
        {
            var current=heads[0];
            chain.Add(current);
            while(next.TryGetValue(current,out var target)) chain.Add(current=target);
        }
        int index=chain.IndexOf(start);
        if(chain.Count!=edges.Length+1 || index<0 || index==chain.Count-1)
            throw new InvalidOperationException("Select the last part to keep in a connected route with a downstream fitting or Straight.");
        return chain.Skip(index+1).ToArray();
    }

    internal static void MarkAssembly(AssemblyDocument doc) =>
        doc.AttributeSets.Add(Tag).Add("Version",ValueTypeEnum.kIntegerType,1);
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

    internal RouteRun(Application app,AssemblyDocument parent,AssemblyDocument existing,ComponentOccurrence owner,Action trim)
    {
        this.app=app;
        this.parent=parent;
        file=existing.FullFileName;
        route=existing;
        instance=owner;
        Frame=owner.Transformation.Copy();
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

    private (string Organization, string Family, string Row) standard = ("", "", "");
    private void ReadStandard(Connection source)
    {
        try
        {
            var edge = source.CheckedEdge();
            var definition = edge.ContainingOccurrence.Definition;
            var part = (Document)definition.Document;
            var properties = part.PropertySets["Design Tracking Properties"];
            var value = properties.ItemByPropId[(int)PropertiesForDesignTrackingPropertiesEnum.kStandardsOrganizationDesignTrackingProperties];
            if (value.Value is string name && !string.IsNullOrWhiteSpace(name))
            {
                standard = (name.Trim(), "", "");
                if (definition is PartComponentDefinition component && component.IsContentMember)
                {
                    var metadata = part.PropertySets["Content Library Component Properties"];
                    standard = (name.Trim(), Convert.ToString(metadata["FamilyId"].Value) ?? "",
                        Convert.ToString(metadata["MemberId"].Value) ?? "");
                }
            }
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
    }

    internal readonly List<(string Name,string Kind,string File,(string Organization,string Family,string Row) Standard)> Pending=new();
    internal int Unavailable { get; private set; }

    private Connection Track(Connection outlet,string kind)
    {
        if(Fit.Eligible(kind))
        {
            // Placement is already committed. A stale proxy must not cause the user to place it twice.
            try
            {
                var occurrence=outlet.CheckedEdge().ContainingOccurrence;
                Pending.Add((occurrence.Name,kind,((Document)occurrence.Definition.Document).FullFileName,standard));
            }
            catch(Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); Unavailable++; }
        }
        return outlet;
    }

    internal Replacement Resolve((string Name,string Kind,string File,(string Organization,string Family,string Row) Standard) request)
    {
        CheckFrame();
        var target=new Replacement(route!.ComponentDefinition.Occurrences.ItemByName[request.Name],request.Kind,request.Standard);
        if(target.Path!=request.File)throw new InvalidOperationException("Fitting replaced during routing.");
        return target;
    }

    internal void Substitute(Replacement target,CatalogMember member,Fit fit)
    {
        CheckFrame();
        if(app.ActiveDocument!=(_Document)parent || app.ActiveEditDocument!=app.ActiveDocument ||
           route!.ReferencingDocuments.Count!=1 || parent.ComponentDefinition.Occurrences.AllReferencedOccurrences[route].Count!=1)
            throw new InvalidOperationException("Return to the unshared route in the main assembly.");
        target.Apply(app,parent,route,instance!,member,fit,CheckFrame);
    }

    internal Connection Add(Segment segment)
    {
        string path=RouteBuilder.NextPath(Path.GetDirectoryName(file)!,segment.Prefix);
        return Track(Append(segment.Inlet,segment.Inlet.OD!.Value,(doc,first)=>new RouteBuilder(app,trim).Create(doc,segment,path,first)),segment.Prefix);
    }

    internal Connection Add(CatalogPlacement plan,string kind="")
    {
        var outlet = Track(Append(plan.Source,plan.Inlet.OD,(doc,first)=>new RouteBuilder(app,trim).PlaceCatalog(doc,plan,first)),
            plan.Member.FamilyId==null ? kind : "");
        if (plan.Member.FamilyId != null) ReadStandard(outlet);
        return outlet;
    }

    private Connection Append(Connection source,double inletOD,Func<AssemblyDocument,bool,Connection> place)
    {
        if (route == null || trim != null) ReadStandard(source);
        if(!parent.IsModifiable || (parent.RequiresUpdate && !parent.Update2(false)))
            throw new InvalidOperationException("Update the parent assembly and check edit access.");
        if(route!=null)
        {
            CheckFrame();
            if(trim!=null && (route.Dirty || route.ComponentDefinition.ModelGeometryVersion!=originalVersion))
                throw new InvalidOperationException("Route changed. Restart Reroute From.");
            var result=place(route,false);
            trim=null;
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
            return outlet;
        }
        catch { doc.Close(true); throw; }
    }

    private void CheckFrame()
    {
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
        updateFailed=true;
        if((route.RequiresUpdate && !route.Update2(false)) || (parent.RequiresUpdate && !parent.Update2(false)))
            throw new InvalidOperationException("Check the route constraints before continuing.");
        CheckFrame();
        if(save && route.Dirty) route.Save2(false);
        updateFailed=false;
    }

    public void Dispose()
    {
        if(route==null) return;
        try { if(trim==null && !updateFailed && route.Dirty) Update(true); }
        finally { if(Frame==null) route.ReleaseReference(); route=null; }
    }
}
