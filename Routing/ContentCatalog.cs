using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Inventor;
using File = System.IO.File;
using Path = System.IO.Path;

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
    private CatalogRow[]? rows;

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

    internal CatalogRow[] Members() => rows ??= ReadRows().ToArray();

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
    private MemberInput(ContentTableColumn column,ContentTableRow row)
    {
        Key=column.InternalName;
        type=column.DataType;
        Label=$"{column.DisplayHeading}  ({Key})  {column.Units}";
        Value=row[Key].Value;
    }

    internal static MemberInput[] For(ContentTableRow row) => row.Parent.TableColumns.Cast<ContentTableColumn>()
        .Where(c=>c.IsCustom).Select(c=>new MemberInput(c,row)).ToArray();

    internal string CheckedValue()
    {
        string value=Value.Trim();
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
    private readonly IEnumerator<CatalogFamily> scan;
    internal string? LastCategory { get; set; }
    internal List<CatalogFamily> Families { get; }=new();
    internal int Skipped { get; private set; }
    internal string? Error { get; private set; }
    internal bool Complete { get; private set; }

    internal ContentCatalog(Application app)
    {
        this.app=app;
        scan=Discover().GetEnumerator();
    }

    // Keep all Inventor calls on its UI thread. Yield after a short batch to allow routing.
    internal void ScanSlice()
    {
        if(Complete) return;
        var timer=Stopwatch.StartNew();
        try
        {
            do
            {
                if(!scan.MoveNext())
                {
                    Complete=true;
                    return;
                }
                Families.Add(scan.Current);
            } while(timer.ElapsedMilliseconds<32);
        }
        catch(Exception ex) { Error=ex.Message; Complete=true; }
    }

    private IEnumerable<CatalogFamily> Discover()
    {
        var pending=new Stack<ContentTreeViewNode>();
        var root=app.ContentCenter.TreeViewTopNode;
        if(root==null) yield break;
        pending.Push(root);
        while(pending.Count>0)
        {
            var node=pending.Pop();
            ContentFamiliesEnumerator families;
            string path;
            int count;
            try
            {
                foreach(ContentTreeViewNode child in node.ChildNodes) pending.Push(child);
                families=node.Families;
                count=families.Count;
                if(count==0) continue;
                path=node.FullTreeViewPath;
            }
            catch(COMException) { Skipped++; continue; }
            for(int i=1;i<=count;i++)
            {
                CatalogFamily family;
                try { family=new CatalogFamily(families[i],path); }
                catch(COMException) { Skipped++; continue; }
                yield return family;
            }
        }
    }

    public void Dispose() => scan.Dispose();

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
            if(string.IsNullOrEmpty(destination) || !Path.IsPathRooted(destination) ||
                !string.Equals(Path.GetExtension(destination),".ipt",StringComparison.OrdinalIgnoreCase) ||
                File.Exists(destination) || Directory.Exists(destination))
                throw new IOException("Choose a new IPT filename for this custom member.");
            var map=app.TransientObjects.CreateNameValueMap();
            foreach(var input in inputs ?? MemberInput.For(row)) map.Add(input.Key,input.CheckedValue());
            file=family.CreateMember(row,out failure,out message,refresh,true,destination,map);
        }
        else file=family.CreateMember(row,out failure,out message,refresh,false);
        if(failure!=MemberManagerErrorsEnum.kMemberManagerNoError || string.IsNullOrEmpty(file))
            throw new InvalidOperationException($"Content Center could not retrieve this member ({failure}). {message}");
        if(!Path.IsPathRooted(file) || !string.Equals(Path.GetExtension(file),".ipt",StringComparison.OrdinalIgnoreCase)
            || !File.Exists(file) || (custom && !string.Equals(Path.GetFullPath(file),Path.GetFullPath(destination!),StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The requested catalog member is unavailable.");
        var part=(PartDocument)app.Documents.Open(file,false);
        try { return new CatalogMember(file,part.ComponentDefinition,custom,family.ContentIdentifier,row.ContentIdentifier); }
        finally { part.ReleaseReference(); }
    }
}
