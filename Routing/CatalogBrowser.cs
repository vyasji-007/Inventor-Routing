using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

internal sealed class CatalogBrowser : RoutingWindow
{
    private readonly ContentCatalog catalog;
    private readonly Connection source;
    private readonly ComboBox category,standard,libraryFilter;
    private readonly ListBox families,rows;
    private readonly TextBox familyFilter,rowFilter;
    private readonly Label status,library,scanStatus;
    private readonly Button inspect,load;
    private readonly Timer monitor=new() { Interval=15 };
    private readonly List<CatalogFamily> choices=new();
    private readonly Queue<CatalogFamily> pending=new();
    private bool indexed,resetting;
    private int failed;
    private CatalogRow[] members=Array.Empty<CatalogRow>();
    internal CatalogMember? Selected { get; private set; }

    internal CatalogFamily? Preferred {get;private set;}

    internal CatalogBrowser(ContentCatalog catalog,Connection source,bool forFinish=false)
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
        Caption($"OD {source.OD*10:0.###} mm    ID {source.ID*10:0.###} mm",18,12,287).ForeColor=Color.FromArgb(0,95,123);
        scanStatus=Caption("",288,12,414);
        var refresh=Input<Button>("Refresh libraries",18,530,175,38);
        refresh.Text="Refresh libraries";
        scanStatus.TextAlign=ContentAlignment.TopRight;
        ComboBox Filter(string caption,int x,int width,string all)
        {
            Caption(caption,x,43,width);
            var combo=Input<ComboBox>(caption,x,69,width);
            combo.DropDownStyle=ComboBoxStyle.DropDownList;
            combo.DropDownWidth=520;
            combo.Items.Add(all);
            combo.SelectedIndex=0;
            combo.Enabled=false;
            combo.SelectedIndexChanged+=FilterChanged;
            return combo;
        }
        libraryFilter=Filter("Library",18,156,"All libraries");
        category=Filter("Category",183,184,"Choose category");
        standard=Filter("Organization",376,130,"All standards");
        Caption("Family or standard",515,43,187);
        familyFilter=Input<TextBox>("Find family",515,69,187);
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
        if(forFinish)
        {
            var use=Input<Button>("Use family",204,530,185,38);
            use.Text="Use family";
            use.Click+=(_,_)=>Run(()=>{
                if(families.SelectedItem is not CatalogFamily family || family.Family.IsCustom)
                    throw new InvalidOperationException("Select a standard family. For custom families, select a row and choose Check ports.");
                Preferred=family;
                DialogResult=DialogResult.OK;
            });
        }
        var cancel=Input<Button>("Cancel",411,530,115,38);
        cancel.Text="Cancel";
        cancel.DialogResult=DialogResult.Cancel;
        CancelButton=cancel;
        inspect=Input<Button>("Check ports",536,530,166,38);
        inspect.Text="Check ports";
        inspect.BackColor=Color.FromArgb(0,95,123);
        inspect.ForeColor=Color.White;
        inspect.FlatStyle=FlatStyle.Flat;
        familyFilter.TextChanged+=(_,_)=>Run(FilterFamilies);
        families.SelectedIndexChanged+=FamilyChanged;
        load.Click+=(_,_)=>Run(LoadRows);
        families.DoubleClick+=(_,_)=>Run(LoadRows);
        rowFilter.TextChanged+=(_,_)=>FilterRows();
        rows.SelectedIndexChanged+=(_,_)=>inspect.Enabled=rows.SelectedItem!=null;
        // Return to the Inventor message loop before opening a nested modal dialog.
        void RequestInspection(object? sender,EventArgs e)
        {
            if(rows.SelectedItem is not CatalogRow selected) return;
            BeginInvoke(new Action(()=>{
                if(!IsDisposed && rows.SelectedItem==selected) Run(Inspect);
            }));
        }
        inspect.Click+=RequestInspection;
        rows.DoubleClick+=RequestInspection;
        familyFilter.Enabled=load.Enabled=inspect.Enabled=false;
        CaptureLayout(720,760,880);
        FitPage(587);
        refresh.Click+=(_,_)=>Run(()=>{
            indexed=false;
            monitor.Stop();
            pending.Clear();
            choices.Clear();
            families.Items.Clear();
            ResetRows();
            libraryFilter.Enabled=category.Enabled=standard.Enabled=familyFilter.Enabled=false;
            scanStatus.ForeColor=ForeColor;
            catalog.Prepare(true);
            monitor.Start();
            UpdateIndex();
        });
        monitor.Tick+=(_,_)=>Run(UpdateIndex);
        Shown+=(_,_)=>{ monitor.Start(); Run(UpdateIndex); };
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing) monitor.Dispose();
        base.Dispose(disposing);
    }

    private static void Fill(ComboBox box,IEnumerable<string> values)
    {
        box.BeginUpdate();
        try
        {
            while(box.Items.Count>1) box.Items.RemoveAt(box.Items.Count-1);
            box.Items.AddRange(values.Where(v=>v.Length>0).Distinct().OrderBy(v=>v).ToArray());
            box.SelectedIndex=0;
            box.Enabled=box.Items.Count>1;
        }
        finally { box.EndUpdate(); }
    }

    private static string? Value(ComboBox box) => box.SelectedIndex>0 ? box.Text : null;

    private void FilterChanged(object? sender,EventArgs args)
    {
        if(resetting || !indexed) return;
        Run(()=>{
            if(sender==standard) { FilterFamilies(); return; }
            resetting=true;
            try
            {
                if(sender==libraryFilter) LoadCategories();
                LoadCategory();
            }
            finally { resetting=false; }
        });
    }

    private void LoadCategories()
    {
        var lib=Value(libraryFilter);
        Fill(category,catalog.Categories.Where(f=>lib==null || f.Libraries.Contains(lib)).Select(f=>f.Category));
        int last=category.Items.IndexOf(catalog.LastCategory ?? "");
        if(last>0) category.SelectedIndex=last;
        else if(category.Items.Count==2) category.SelectedIndex=1;
    }

    private void UpdateIndex()
    {
        if(indexed) { ReadDetails(); return; }
        var index=catalog.Categories;
        if(!catalog.Complete) catalog.ScanSlice();
        if(!catalog.Complete)
        {
            scanStatus.Text=$"Scanning Content Center…  {catalog.FamilyCount:N0} families";
            return;
        }
        monitor.Stop();
        Fill(libraryFilter,index.SelectMany(f=>f.Libraries));
        LoadCategories();
        scanStatus.Text=$"{libraryFilter.Items.Count-1} libraries   ·   {category.Items.Count-1} categories   ·   {catalog.FamilyCount:N0} families";
        if(catalog.Skipped>0 || catalog.Error!=null)
        {
            scanStatus.ForeColor=Color.Firebrick;
            scanStatus.Text=$"Partial results. Skipped {catalog.Skipped}. "+catalog.Error;
        }
        indexed=true;
        LoadCategory();
        if(index.Count==0) status.Text="No available families. Check the active project's library configuration and access.";
    }

    private void LoadCategory()
    {
        monitor.Stop();
        pending.Clear();
        choices.Clear();
        failed=0;
        standard.Enabled=familyFilter.Enabled=false;
        familyFilter.Clear();
        families.Items.Clear();
        ResetRows();
        var path=Value(category);
        catalog.LastCategory=path;
        if(path==null)
        {
            Fill(standard,Array.Empty<string>());
            status.Text="Choose a category to load its families.";
            return;
        }
        var lib=Value(libraryFilter);
        foreach(var family in catalog.Load(path))
            if(lib==null || family.Library==lib) pending.Enqueue(family);
        monitor.Interval=20;
        ReadDetails();
    }

    private void ReadDetails()
    {
        monitor.Stop();
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(pending.Count>0 && clock.ElapsedMilliseconds<50)
        {
            var family=pending.Dequeue();
            try
            {
                _=family.Name;
                _=family.Standard;
                _=family.Organization;
                choices.Add(family);
            }
            catch(System.Runtime.InteropServices.COMException) { failed++; }
        }
        if(pending.Count>0)
        {
            status.Text=$"Loading family details…  {pending.Count:N0} remaining";
            monitor.Start();
            return;
        }
        choices.Sort((a,b)=>StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name));
        resetting=true;
        try { Fill(standard,choices.Select(f=>f.Organization)); }
        finally { resetting=false; }
        familyFilter.Enabled=true;
        FilterFamilies();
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
        catch(Exception ex) { monitor.Stop(); status.ForeColor=Color.Firebrick; status.Text=ex.Message; }
        finally { UseWaitCursor=false; }
    }

    private void FilterFamilies()
    {
        string? lib=Value(libraryFilter),path=Value(category),org=Value(standard);
        string query=familyFilter.Text.Trim();
        var found=choices.Where(f=>f.Matches(lib,path,org,query)).ToArray();
        var selected=families.SelectedItem as CatalogFamily;
        int previous=selected==null ? -1 : Array.IndexOf(found,selected);
        families.BeginUpdate();
        families.SelectedIndexChanged-=FamilyChanged;
        try
        {
            families.Items.Clear();
            families.Items.AddRange(found);
            if(previous>=0) families.SelectedIndex=previous;
            else if(found.Length==1) families.SelectedIndex=0;
        }
        finally
        {
            families.SelectedIndexChanged+=FamilyChanged;
            families.EndUpdate();
        }
        if(previous<0)
        {
            ResetRows();
            if(families.SelectedItem==null) status.Text=$"{found.Length:N0} families. Select one and choose Show sizes."+(failed>0 ? $" Skipped {failed} unavailable families." : "");
        }
    }

    private void FamilyChanged(object? sender,EventArgs e) => Run(ResetRows);

    private void ResetRows()
    {
        members=Array.Empty<CatalogRow>();
        rowFilter.Clear();
        rows.Items.Clear();
        load.Enabled=inspect.Enabled=false;
        library.Text="";
        status.ForeColor=ForeColor;
        if(families.SelectedItem is not CatalogFamily f) return;
        library.Text=f.Standard+"   ·   "+f.Library+"   ·   "+f.Category;
        load.Enabled=true;
        status.Text=f.Family.IsCustom ? "Custom family. Choose a size, enter parameters and save a new IPT." : "Choose Show sizes to load the family table.";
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
        var terms=rowFilter.Text.Trim().Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries);
        rows.Items.AddRange(members.Where(r=>terms.All(t=>r.ToString().IndexOf(t.Trim(),StringComparison.OrdinalIgnoreCase)>=0)).ToArray());
        if(rows.Items.Count==1) rows.SelectedIndex=0;
        status.ForeColor=ForeColor;
        status.Text=$"{rows.Items.Count} members. Separate search terms with a semicolon. Verify the specification and end treatment before placement.";
    }

    private void Inspect()
    {
        if(rows.SelectedItem is not CatalogRow choice) return;
        var member=Retrieve(this,catalog,choice);
        if(member==null) return;
        Selected=member;
        DialogResult=DialogResult.OK;
    }

    internal static CatalogMember? Retrieve(IWin32Window owner,ContentCatalog catalog,CatalogRow choice)
    {
        MemberInput[]? fields=null;
        string? path=null;
        if(choice.Row.Parent.IsCustom)
        {
            fields=MemberInput.For(choice.Row);
            using var parameters=new MemberParameters(fields,new Expressions(catalog.Assembly));
            if(parameters.ShowDialog(owner)!=DialogResult.OK) return null;
            using var picker=new SaveFileDialog {
                Title="Save new custom member",Filter="Inventor part (*.ipt)|*.ipt",
                DefaultExt="ipt",RestoreDirectory=true,OverwritePrompt=false,
                FileName="Custom-001.ipt"
            };
            if(picker.ShowDialog(owner)!=DialogResult.OK) return null;
            path=picker.FileName;
        }
        return catalog.Inspect(choice,path,fields);
    }
}
