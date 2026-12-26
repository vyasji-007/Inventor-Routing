using System;
using System.IO;
using Inventor;
using File=System.IO.File;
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

    internal RouteRun(Application app,AssemblyDocument parent,string file)
    {
        if(!Path.IsPathRooted(file) || !string.Equals(Path.GetFullPath(file),file,StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetExtension(file),".iam",StringComparison.OrdinalIgnoreCase)
            || File.Exists(file) || Directory.Exists(file))
            throw new IOException("Choose a new IAM filename.");
        this.app=app;
        this.parent=parent;
        this.file=file;
    }

    internal static string FileName(string folder,string name)
    {
        name=name.Trim();
        if(name.Length==0) return RouteBuilder.NextPath(folder,"Route",".iam");
        if(name.EndsWith(".iam",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
        if(name.Length==0 || name.EndsWith(".") || name.EndsWith(" ") || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            System.Text.RegularExpressions.Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new ArgumentException("Enter a valid route name without a folder path.");
        return Path.Combine(folder,name+".iam");
    }

    internal Connection Add(Segment segment)
    {
        string path=RouteBuilder.NextPath(Path.GetDirectoryName(file)!,segment.Prefix);
        return Append(segment.Inlet,(doc,first)=>new RouteBuilder(app).Create(doc,segment,path,first));
    }

    internal Connection Add(CatalogPlacement plan) =>
        Append(plan.Source,(doc,first)=>new RouteBuilder(app).PlaceCatalog(doc,plan,first));

    private Connection Append(Connection source,Func<AssemblyDocument,bool,Connection> place)
    {
        if(!parent.IsModifiable || !parent.Update2(false))
            throw new InvalidOperationException("Update the parent assembly and check edit access.");
        if(route!=null)
        {
            CheckFrame();
            return place(route,false);
        }

        var type=DocumentTypeEnum.kAssemblyDocumentObject;
        var doc=(AssemblyDocument)app.Documents.Add(type,app.FileManager.GetTemplateFile(type),false);
        try
        {
            var def=doc.ComponentDefinition;
            if(def.Occurrences.Count!=0) throw new InvalidOperationException("Use an empty assembly template.");
            RouteInfo.MarkAssembly(doc);
            var outlet=place(doc,true);
            var inlet=RouteBuilder.RimAt(def.Occurrences[1],source.Center,source.SelectedDiameter,source.Direction*(-1));
            if(File.Exists(file) || Directory.Exists(file)) throw new IOException("The route file already exists.");
            doc.SaveAs(file,false);
            var top=parent.ComponentDefinition;
            var tx=app.TransactionManager.StartTransaction((_Document)parent,"Connect route assembly");
            try
            {
                var start=source.CheckedEdge();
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
        var transform=instance!.Transformation;
        for(int i=1;i<=3;i++)
            for(int j=1;j<=4;j++)
                if(Math.Abs(transform.Cell[i,j]-(i==j ? 1d : 0d))>1e-5)
                    throw new InvalidOperationException("The route moved relative to its starting position. Finish and select the current outlet.");
    }

    internal void Update()
    {
        if(route==null) return;
        if(!route.Update2(false) || !parent.Update2(false))
            throw new InvalidOperationException("Check the route constraints before continuing.");
        CheckFrame();
        if(route.Dirty) route.Save2(false);
    }

    public void Dispose()
    {
        if(route==null) return;
        try { if(route.Dirty) route.Save2(false); }
        finally { route.ReleaseReference(); route=null; }
    }
}
