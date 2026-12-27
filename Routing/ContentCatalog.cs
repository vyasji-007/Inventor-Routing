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

internal sealed class ContentCatalog
{
    private readonly Application app;
    internal AssemblyDocument Assembly => (AssemblyDocument)app.ActiveDocument;
    internal string? LastCategory { get; set; }
    internal ContentCatalog(Application app) { this.app=app; }

    internal string? ProjectCache()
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