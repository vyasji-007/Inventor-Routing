using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

internal sealed class CatalogBrowser : RoutingWindow
{
    private readonly ContentCatalog catalog;
    private readonly Connection source;
    private readonly ComboBox category,standard;
    private readonly ListBox families,rows;
    private readonly TextBox familyFilter,rowFilter;
    private readonly Label status,library;
    private readonly Button inspect,load;
    private CatalogFamily[] choices=Array.Empty<CatalogFamily>();
    private CatalogRow[] members=Array.Empty<CatalogRow>();
    internal CatalogMember? Selected { get; private set; }

    internal CatalogBrowser(ContentCatalog catalog,Connection source)
    {
        this.catalog=catalog;
        this.source=source;
        ForeColor=Color.FromArgb(24,46,62);
        BackColor=Color.White;
        Text="Routing — Content Center";
        StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.Sizable;
        Label Caption(string text,int x,int y,int w,int h=24)
        {
            var label=new Label {Text=text, UseMnemonic=false, AutoEllipsis=true};
            label.SetBounds(x,y,w,h);
            Controls.Add(label);
            return label;
        }
        T Input<T>(string name,int x,int y,int w,int h=28) where T:Control,new()
        {
            var field=new T {AccessibleName=name};
            field.SetBounds(x,y,w,h);
            Controls.Add(field);
            return field;
        }
        Caption($"Connection    OD {source.OD*10:0.###} mm     ID {source.ID*10:0.###} mm",18,14,684).ForeColor=Color.FromArgb(0,95,123);
        Caption("Category",18,46,180);
        Caption("Standard organization",274,46,189);
        Caption("Family or standard",472,46,230);
        category=Input<ComboBox>("Category",18,70,245);
        standard=Input<ComboBox>("Standard organization",274,70,187);
        category.DropDownStyle=standard.DropDownStyle=ComboBoxStyle.DropDownList;
        familyFilter=Input<TextBox>("Find family",472,70,230);
        families=Input<ListBox>("Fitting families",18,109,684,128);
        families.IntegralHeight=false;
        families.Height=128;
        families.HorizontalScrollbar=true;
        library=Caption("",18,244,535,41);
        library.Font=new Font(Font.FontFamily,9);
        load=Input<Button>("Show sizes",558,240,144,35);
        load.Text="Show sizes";
        Caption("Filter by size, designation or material",18,290,336);
        rowFilter=Input<TextBox>("Find member",358,286,344);
        rows=Input<ListBox>("Member rows",18,322,684,152);
        rows.IntegralHeight=false;
        rows.Height=152;
        rows.HorizontalScrollbar=true;
        status=Caption("",18,475,684,52);
        status.Font=new Font(Font.FontFamily,9);
        var cancel=Input<Button>("Cancel",411,530,115,38);
        cancel.Text="Cancel";
        cancel.DialogResult=DialogResult.Cancel;
        CancelButton=cancel;
        inspect=Input<Button>("Check ports",536,530,166,38);
        inspect.Text="Check ports";
        inspect.BackColor=Color.FromArgb(0,95,123);
        inspect.ForeColor=Color.White;
        inspect.FlatStyle=FlatStyle.Flat;
        foreach(var node in catalog.Categories)
            category.Items.Add(node.DisplayName);
        category.SelectedIndexChanged+=(_,_)=>Run(LoadCategory);
        standard.SelectedIndexChanged+=(_,_)=>FilterFamilies();
        familyFilter.TextChanged+=(_,_)=>FilterFamilies();
        families.SelectedIndexChanged+=(_,_)=>Run(ResetRows);
        load.Click+=(_,_)=>Run(LoadRows);
        families.DoubleClick+=(_,_)=>Run(LoadRows);
        rowFilter.TextChanged+=(_,_)=>FilterRows();
        rows.SelectedIndexChanged+=(_,_)=>inspect.Enabled=rows.SelectedItem!=null;
        inspect.Click+=(_,_)=>Run(Inspect);
        rows.DoubleClick+=(_,_)=>Run(Inspect);
        CaptureLayout(720,720,800);
        FitPage(587);
        int preferred=catalog.Categories.FindIndex(n=>n.InternalName==ContentCatalog.Elbows);
        category.SelectedIndex=Math.Max(0,preferred);
    }

    protected override void Expand(Control control,Rectangle rect,int extra,ref int top,ref int height)
    {
        int split = extra/2;
        if (rect.Top > 322) top += extra;
        else if (rect.Top > 109) top += split;
        if (control == families) height += split;
        if (control == rows) height += extra-split;
    }

    private void Run(Action action)
    {
        try { UseWaitCursor=true; action(); }
        catch(Exception ex) { status.ForeColor=Color.Firebrick; status.Text=ex.Message; }
        finally { UseWaitCursor=false; }
    }

    private void LoadCategory()
    {
        choices=Array.Empty<CatalogFamily>();
        standard.Items.Clear();
        FilterFamilies();
        choices=catalog.Families(catalog.Categories[category.SelectedIndex]);
        standard.Items.Add("All standards");
        foreach(string name in choices.Select(f=>f.Organization).Where(s=>!string.IsNullOrEmpty(s)).Distinct().OrderBy(s=>s))
            standard.Items.Add(name);
        familyFilter.Clear();
        standard.SelectedIndex=0;
    }

    private static bool Match(string text,TextBox field) =>
        text.IndexOf(field.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0;

    private void FilterFamilies()
    {
        families.Items.Clear();
        ResetRows();
        families.Items.AddRange(choices.Where(f=>(standard.SelectedIndex<=0 || f.Organization==standard.Text)
            && Match(f.Name+" "+f.Organization,familyFilter)).ToArray());
        if(families.Items.Count==1) families.SelectedIndex=0;
        else status.Text=$"{families.Items.Count} families. Select one and choose Show sizes.";
    }

    private void ResetRows()
    {
        members=Array.Empty<CatalogRow>();
        rowFilter.Clear();
        rows.Items.Clear();
        load.Enabled=inspect.Enabled=false;
        library.Text="";
        status.ForeColor=ForeColor;
        if(families.SelectedItem is not CatalogFamily f) return;
        library.Text=f.Standard+"   ·   "+f.Library;
        load.Enabled=true;
        status.Text="Choose Show sizes to load the family table.";
    }

    private void LoadRows()
    {
        ResetRows();
        if(families.SelectedItem is not CatalogFamily f) return;
        members=f.Members().ToArray();
        FilterRows();
    }

    private void FilterRows()
    {
        rows.Items.Clear();
        inspect.Enabled=false;
        rows.Items.AddRange(members.Where(r=>Match(r.ToString(),rowFilter)).ToArray());
        if(rows.Items.Count==1) rows.SelectedIndex=0;
        status.ForeColor=ForeColor;
        status.Text=$"{rows.Items.Count} members. Check ports retrieves the standard IPT in the Content Center cache. Verify the specification and end treatment before placement.";
    }

    private void Inspect()
    {
        if(rows.SelectedItem is not CatalogRow choice) return;
        var member=catalog.Inspect(choice);
        if(!member.Ports.Any(p=>p.Fits(source)))
        {
            status.ForeColor=Color.Firebrick;
            status.Text="No matching inlet. Measured OD / ID (mm)    "+string.Join("    •    ",
                member.Ports.Select(p=>$"{p.OD*10:0.###} / {p.ID*10:0.###}").Distinct());
            return;
        }
        Selected=member;
        DialogResult=DialogResult.OK;
    }
}
