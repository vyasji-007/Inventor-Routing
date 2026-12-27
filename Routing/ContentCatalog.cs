using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Inventor;

namespace Routing;

internal sealed class CatalogRow
{
    internal ContentTableRow Row { get; }
    private readonly string label;
    internal CatalogRow(ContentTableRow row,string text) { Row=row; label=text; }
    public override string ToString() => label;
}

internal sealed class CatalogFamily
{
    internal ContentFamily Family { get; }
    internal string Category { get; }
    private string? name,standard,organization;
    internal string Name => name ??= Family.DisplayName ?? "";
    internal string Standard => standard ??= Family.Standard ?? "";
    internal string Organization => organization ??= Family.StandardOrganization ?? "";
    internal string Library { get; }
    private WeakReference<CatalogRow[]>? rows;

    internal CatalogFamily(ContentFamily family,string category)
    {
        Family=family;
        Category=category;
        Library=family.LibraryName ?? "";
    }

    public override string ToString() => $"{Name}   ·   {Standard}   ·   {Library}";

    internal bool Matches(string? library,string? category,string? organization,string query) =>
        (library==null || Library==library) && (category==null || Category==category) &&
        (organization==null || Organization==organization) &&
        (query.Length==0 || Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
        Standard.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
        Organization.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0);

    internal CatalogRow[] Members()
    {
        if(rows!=null && rows.TryGetTarget(out var cached)) return cached;
        var result=ReadRows().ToArray();
        rows=new WeakReference<CatalogRow[]>(result);
        return result;
    }

    private IEnumerable<CatalogRow> ReadRows()
    {
        var columns=Family.TableColumns.Cast<ContentTableColumn>()
            .Where(c=>c.KeyColumnOrder>0 || c.InternalName=="MATERIAL" || c.InternalName=="DESIGNATION" ||
                c.HasPropertyMap || c.IsCustom)
            .OrderBy(c=>c.InternalName=="DESIGNATION" ? -1 : c.KeyColumnOrder>0 ? c.KeyColumnOrder : int.MaxValue)
            .Select(c=>(key:c.InternalName,label:c.DisplayHeading)).ToArray();
        foreach(ContentTableRow row in Family.TableRows)
        {
            if(row.IsSuppressed) continue;
            string text=string.Join("   ·   ",columns.Select(c=>c.label+" "+row[c.key].Value));
            if(columns.Length==0) text=Family.GetMemberFileName(row);
            yield return new CatalogRow(row,"#"+row.Index+"   "+text);
        }
    }
}

internal sealed class MemberInput
{
    internal string Key { get; }
    internal string Label { get; }
    internal string Value { get; set; }
    private readonly ValueTypeEnum type;
    internal bool Numeric => type==ValueTypeEnum.kIntegerType || type==ValueTypeEnum.kDoubleType;
    internal string Units { get; }
    private MemberInput(ContentTableColumn column,ContentTableRow row)
    {
        Key=column.InternalName;
        type=column.DataType;
        Units=Convert.ToString(column.Units) ?? "";
        Label=$"{column.DisplayHeading}  ({Key})  {Units}";
        Value=row[Key].Value;
    }

    internal static MemberInput[] For(ContentTableRow row) => row.Parent.TableColumns.Cast<ContentTableColumn>()
        .Where(c=>c.IsCustom).Select(c=>new MemberInput(c,row)).ToArray();

    internal string CheckedValue()
    {
        string value=(Value ?? "").Trim();
        bool valid=value.Length>0 && value.Length<=1024 && !value.Any(char.IsControl);
        switch(type)
        {
            case ValueTypeEnum.kIntegerType:
                valid &= int.TryParse(value,out _);
                break;
            case ValueTypeEnum.kDoubleType:
                valid &= (double.TryParse(value,NumberStyles.Float,CultureInfo.CurrentCulture,out double d) ||
                    double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out d)) &&
                    !double.IsNaN(d) && !double.IsInfinity(d);
                break;
            case ValueTypeEnum.kBooleanType:
                valid &= bool.TryParse(value,out _) || value=="0" || value=="1";
                break;
            case ValueTypeEnum.kStringType: break;
            default: valid=false; break;
        }
        if(!valid) throw new ArgumentException("Check the value for "+Label+". Use the displayed units.");
        return value;
    }
}

internal sealed class ContentCatalog : IDisposable
{
    private readonly Application app;
    internal AssemblyDocument Assembly => (AssemblyDocument)app.ActiveDocument;
    private IEnumerator<bool>? scan;
    private readonly List<(string path,CatalogFamily[] items)> recent=new();
    private string? cacheFile;
    private DateTime expires;
    internal string? LastCategory { get; set; }
    internal List<CatalogCategory> Categories { get; }=new();
    internal int FamilyCount { get; private set; }
    internal int Skipped { get; private set; }
    internal string? Error { get; private set; }
    internal bool Complete { get; private set; }
    internal ContentCatalog(Application app) { this.app=app; }

    private string? ProjectCache()
    {
        try
        {
            var project=app.DesignProjectManager.ActiveDesignProject;
            var projectFile=project.FullFileName;
            if(string.IsNullOrEmpty(projectFile)) return null;
            string settings="",inherited="";
            try
            {
                var config=project.ContentCenterConfiguration;
                settings=config?.ConfigurationXML ?? "";
                inherited=config?.InheritedConfigurationXML ?? "";
            }
            catch(COMException ex) { Trace.WriteLine(ex.Message); }
            if(settings.Length==0 && inherited.Length==0)
                settings=System.IO.File.GetLastWriteTimeUtc(projectFile).Ticks.ToString(CultureInfo.InvariantCulture);
            var key=CatalogIndex.Key(projectFile,project.ContentCenterPath,settings,inherited,
                app.SoftwareVersion.Major.ToString(CultureInfo.InvariantCulture),app.LanguageCode);
            var root=System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(root) ? null : System.IO.Path.Combine(root,"InventorRouting","Index-v1",key+".json");
        }
        catch(Exception ex) { Trace.WriteLine(ex.Message); return null; }
    }

    internal void Prepare(bool refresh=false)
    {
        var file=ProjectCache();
        if(!refresh && file!=null && file==cacheFile && DateTime.UtcNow<expires &&
            (!Complete || (Error==null && Skipped==0 && Categories.Count>0))) return;
        Dispose();
        Categories.Clear();
        LastCategory=null;
        FamilyCount=Skipped=0;
        Error=null;
        Complete=false;
        cacheFile=file;
        expires=DateTime.UtcNow.AddDays(1);
        if(!refresh && file!=null && CatalogIndex.Read(file) is CatalogCategory[] cached)
        {
            Categories.AddRange(cached);
            expires=System.IO.File.GetLastWriteTimeUtc(file).AddDays(1);
            FamilyCount=(int)Math.Min(int.MaxValue,cached.Sum(c=>(long)c.Count));
            Complete=true;
            return;
        }
        scan=Discover().GetEnumerator();
    }

    // Only the open browser advances this iterator, always on Inventor's UI thread.
    internal void ScanSlice()
    {
        if(Complete || scan==null) return;
        var timer=Stopwatch.StartNew();
        try
        {
            do
            {
                if(scan.MoveNext()) continue;
                Complete=true;
                scan.Dispose();
                scan=null;
                if(cacheFile!=null && Skipped==0 && Categories.Count>0)
                {
                    try { CatalogIndex.Save(cacheFile,Categories.ToArray()); }
                    catch(Exception ex) { Trace.WriteLine(ex.Message); }
                }
                return;
            } while(timer.ElapsedMilliseconds<25);
        }
        catch(Exception ex) { Error=ex.Message; Complete=true; }
    }

    private IEnumerable<bool> Discover()
    {
        var pending=new Stack<(ContentTreeViewNode node,string[] ids)>();
        var root=app.ContentCenter.TreeViewTopNode;
        if(root==null) yield break;
        pending.Push((root,Array.Empty<string>()));
        while(pending.Count>0)
        {
            var (node,ids)=pending.Pop();
            yield return true;
            ContentFamiliesEnumerator families;
            string path;
            int count;
            try
            {
                foreach(ContentTreeViewNode child in node.ChildNodes)
                    pending.Push((child,ids.Concat(new[]{child.InternalName}).ToArray()));
                families=node.Families;
                count=families.Count;
                if(count==0) continue;
                path=node.FullTreeViewPath;
            }
            catch(COMException) { Skipped++; continue; }
            var libraries=new HashSet<string>();
            for(int i=1;i<=count;i++)
            {
                try { libraries.Add(families[i].LibraryName ?? ""); FamilyCount++; }
                catch(COMException) { Skipped++; }
                yield return true;
            }
            Categories.Add(new CatalogCategory { Category=path,PathIds=ids,Libraries=libraries.ToArray(),Count=count });
        }
    }

    // A cold Finish only needs matching categories. Leave full library discovery to the browser.
    private readonly Dictionary<string, CatalogFamily[]> fittingFamilies = new();
    internal IEnumerable<string> FindFittings(string kind, List<CatalogFamily> result)
    {
        Prepare();
        if (Complete && Error == null && Skipped == 0)
        {
            foreach (var path in Categories.Select(c => c.Category).Distinct().Where(p => FinishPolicy.Category(p, kind)))
            {
                yield return "Checking " + path;
                result.AddRange(Load(path));
            }
            if (Skipped != 0) throw new InvalidOperationException("Library index incomplete");
            yield break;
        }
        if (!fittingFamilies.TryGetValue(kind, out var found))
        {
            var matches = new List<CatalogFamily>();
            var pending = new Stack<ContentTreeViewNode>();
            pending.Push(app.ContentCenter.TreeViewTopNode);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                yield return "Finding " + kind + " categories…";
                foreach (ContentTreeViewNode child in node.ChildNodes) pending.Push(child);
                if (!FinishPolicy.Category(node.DisplayName, kind)) continue;
                string path = node.FullTreeViewPath;
                foreach (ContentFamily family in node.Families)
                {
                    matches.Add(new CatalogFamily(family, path));
                    yield return "Checking " + path;
                }
            }
            fittingFamilies[kind] = found = matches.ToArray();
        }
        result.AddRange(found);
    }

    internal CatalogFamily[] Load(string path)
    {
        int index=recent.FindIndex(c=>c.path==path);
        if(index>=0)
        {
            var hit=recent[index];
            recent.RemoveAt(index);
            recent.Add(hit);
            return hit.items;
        }
        var found=new List<CatalogFamily>();
        foreach(var category in Categories.Where(c=>c.Category==path))
        {
            var node=app.ContentCenter.TreeViewTopNode;
            foreach(var id in category.PathIds)
                node=node.ChildNodes.Cast<ContentTreeViewNode>().FirstOrDefault(n=>n.InternalName==id)
                    ?? throw new InvalidOperationException("Category unavailable. Refresh the library index.");
            if(node.FullTreeViewPath!=path) throw new InvalidOperationException("Category changed. Refresh the library index.");
            foreach(ContentFamily family in node.Families)
            {
                try { found.Add(new CatalogFamily(family,path)); }
                catch(COMException) { Skipped++; }
            }
        }
        var items=found.ToArray();
        if(recent.Count==3) recent.RemoveAt(0);
        recent.Add((path,items));
        return items;
    }

    public void Dispose()
    {
        scan?.Dispose();
        scan=null;
        recent.Clear();
        fittingFamilies.Clear();
    }

    internal CatalogMember Inspect(CatalogRow choice,string? destination=null,MemberInput[]? inputs=null)
    {
        var row=choice.Row;
        var family=row.Parent;
        bool custom=family.IsCustom;
        if(row.IsSuppressed) throw new InvalidOperationException("This member is suppressed.");
        const ContentMemberRefreshEnum refresh=ContentMemberRefreshEnum.kDoNotRefreshOutOfDateParts;
        MemberManagerErrorsEnum failure;
        string message,file;
        if(custom)
        {
            CadPath.NewFile(destination ?? "",".ipt");
            var map=app.TransientObjects.CreateNameValueMap();
            foreach(var input in inputs ?? MemberInput.For(row)) map.Add(input.Key,input.CheckedValue());
            file=family.CreateMember(row,out failure,out message,refresh,true,destination,map);
        }
        else file=family.CreateMember(row,out failure,out message,refresh,false);
        if(failure!=MemberManagerErrorsEnum.kMemberManagerNoError || string.IsNullOrEmpty(file))
            throw new InvalidOperationException($"Content Center could not retrieve this member ({failure}). {message}");
        CadPath.Existing(file,".ipt");
        if(custom && !string.Equals(file,destination,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The custom member was created at an unexpected location.");
        var document=app.Documents.Open(file,false);
        try
        {
            if(document is not PartDocument part || !string.Equals(document.FullFileName,file,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Inventor resolved a different member. Check the project library configuration.");
            return new CatalogMember(file,part.ComponentDefinition,custom,family.ContentIdentifier,row.ContentIdentifier);
        }
        finally { document.ReleaseReference(); }
    }
}