using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    internal string Name { get; }
    internal string Standard => Family.Standard;
    internal string Organization { get; }
    internal string Library => Family.LibraryName;
    internal CatalogFamily(ContentFamily family)
    {
        Family=family;
        Name=family.DisplayName;
        Organization=family.StandardOrganization;
    }
    public override string ToString() => Name;

    internal IEnumerable<CatalogRow> Members()
    {
        if(Family.IsCustom) throw new InvalidOperationException("This family requires custom input. Choose a standard family.");
        var columns=Family.TableColumns.Cast<ContentTableColumn>()
            .Where(c=>c.KeyColumnOrder>0 || c.InternalName=="MATERIAL" || c.InternalName=="DESIGNATION")
            .OrderBy(c=>c.InternalName=="DESIGNATION" ? -1 : c.KeyColumnOrder>0 ? c.KeyColumnOrder : int.MaxValue)
            .Select(c=>(key:c.InternalName,label:c.DisplayHeading)).ToArray();
        var rows=Family.TableRows;
        foreach(ContentTableRow row in rows)
        {
            if(row.IsSuppressed) continue;
            string text=string.Join("   ·   ",columns.Select(c=>c.label+" "+row[c.key].Value));
            if(columns.Length==0) text=Family.GetMemberFileName(row);
            yield return new CatalogRow(row,"#"+row.Index+"   "+text);
        }
    }
}

internal sealed class ContentCatalog
{
    // Inventor internal category IDs are language independent.
    private const string Root="4347fa0f-2144-441d-94cd-e3e15c92b736";
    private const string Fittings="ed6b26c4-72b8-4f31-9b63-f85ae8f932e4";
    internal const string Elbows="d634b27c-b107-44eb-a6d6-89e046173c17";
    internal const string Tees="63457372-9f68-4568-9fa2-68fa0de1b1dd";
    internal const string Flanges="77d2c0aa-3125-426d-b447-5c3546f42b82";
    internal const string Reducers="bd3956ee-3594-4ce8-983d-a514222bf0e8";
    private readonly Application app;
    private readonly Dictionary<string,CatalogFamily[]> loaded=new();
    internal List<ContentTreeViewNode> Categories { get; }=new();

    internal ContentCatalog(Application app)
    {
        this.app=app;
        var root=app.ContentCenter.TreeViewTopNode.ChildNodes.Cast<ContentTreeViewNode>()
            .FirstOrDefault(n=>n.InternalName==Root);
        var fittings=root?.ChildNodes.Cast<ContentTreeViewNode>().FirstOrDefault(n=>n.InternalName==Fittings);
        void Collect(ContentTreeViewNode node)
        {
            if(node.Families.Count>0) Categories.Add(node);
            foreach(ContentTreeViewNode child in node.ChildNodes) Collect(child);
        }
        if(fittings!=null)
            foreach(ContentTreeViewNode category in fittings.ChildNodes)
                if(new[]{Elbows,Reducers,Tees,Flanges}.Contains(category.InternalName)) Collect(category);
        if(Categories.Count==0)
            throw new InvalidOperationException("No supported fitting categories are available. Check the active project's Content Center libraries.");
    }

    internal CatalogFamily[] Families(ContentTreeViewNode category)
    {
        string key=category.InternalName;
        if(!loaded.TryGetValue(key,out var families))
        {
            families=category.Families.Cast<ContentFamily>()
                .Select(f=>new CatalogFamily(f)).OrderBy(f=>f.Name).ToArray();
            loaded.Add(key,families);
        }
        return families;
    }

    internal CatalogMember Inspect(CatalogRow choice)
    {
        var row=choice.Row;
        if(row.IsSuppressed || row.Parent.IsCustom)
            throw new InvalidOperationException("Select a current standard member.");
        string file=row.Parent.CreateMember(row,out var failure,out string message,
            ContentMemberRefreshEnum.kDoNotRefreshOutOfDateParts,false);
        if(failure!=MemberManagerErrorsEnum.kMemberManagerNoError || string.IsNullOrEmpty(file))
            throw new InvalidOperationException($"Content Center could not retrieve this member ({failure}). {message}");
        if(!System.IO.Path.IsPathRooted(file) || !string.Equals(System.IO.Path.GetExtension(file),".ipt",StringComparison.OrdinalIgnoreCase)
            || !System.IO.File.Exists(file)) throw new IOException("The catalog member is unavailable.");
        var part=(PartDocument)app.Documents.Open(file,false);
        try { return new CatalogMember(file,part.ComponentDefinition); }
        finally { part.ReleaseReference(); }
    }
}
