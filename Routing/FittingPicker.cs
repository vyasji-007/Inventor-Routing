using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

internal sealed class FittingPicker:Form
{
    private readonly RoutingLibrary library;
    private readonly ContentCatalog catalog;
    private readonly FamilyEntry[] entries;
    private readonly ComboBox standard=Choice("Standard"),family=Choice("Family"),size=Choice("Size");
    private readonly PictureBox image=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.White};
    private readonly Label status=new(){Dock=DockStyle.Fill,UseMnemonic=false,AutoEllipsis=true};
    private readonly CheckBox hygienic=new(){Text="Hygienic standards",AutoSize=true};
    private readonly Button confirm=new(){Text="Select",Width=110,Height=36,Enabled=false};
    private readonly Button fabricated=new(){Text="Fabricated",Width=120,Height=36};
    internal bool Fabricate {get;private set;}
    internal CatalogMember? Selected {get;private set;}
    private static ComboBox Choice(string label)=>new(){AccessibleName=label,DropDownStyle=ComboBoxStyle.DropDownList,
        Dock=DockStyle.Fill,DropDownWidth=850,MaxDropDownItems=14,IntegralHeight=false,DropDownHeight=300};

    internal FittingPicker(RoutingLibrary library,ContentCatalog catalog,string kind,Connection source,string organization)
    {
        this.library=library;
        this.catalog=catalog;
        entries=library.Families.Where(f=>FinishPolicy.Category(f.Category,kind)).ToArray();
        Text="Routing — "+kind+" library";
        Font=new Font("Segoe UI",10);
        ShowInTaskbar=false; MinimizeBox=false; StartPosition=FormStartPosition.CenterParent;
        MinimumSize=new Size(570,540); Size=new Size(700,615);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=2,RowCount=7};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        foreach(int h in new[]{40,46,46,46,58,52})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        void Span(Control c,int row){layout.Controls.Add(c,0,row);layout.SetColumnSpan(c,2);}
        Span(image,0);
        layout.Controls.Add(new Label{Text=kind,AutoSize=true,Font=new Font(Font,FontStyle.Bold)},0,1);
        layout.Controls.Add(hygienic,1,1);
        int row=2;
        foreach(var c in new[]{standard,family,size})
        {
            layout.Controls.Add(new Label{Text=c.AccessibleName,AutoSize=true},0,row);
            layout.Controls.Add(c,1,row++);
        }
        Span(status,5);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
        var back=new Button{Text="Back",DialogResult=DialogResult.Cancel,Width=90,Height=36};
        actions.Controls.AddRange(new Control[]{confirm,back,fabricated});
        fabricated.Visible=kind=="Reducer" || kind=="Elbow";
        Span(actions,6);
        Controls.Add(layout);
        AcceptButton=confirm; CancelButton=back;
        fabricated.Click+=(_,_)=>{Fabricate=true;DialogResult=DialogResult.OK;};
        confirm.Click+=(_,_)=>Run(()=>
        {
            if(family.SelectedItem is not FamilyEntry f || size.SelectedItem is not SizeEntry s)return;
            Selected=CatalogBrowser.Retrieve(this,catalog,library.Row(f,s));
            if(Selected!=null)DialogResult=DialogResult.OK;
        });
        void Standards()
        {
            standard.Items.Clear();
            ResetSize();
            var available=entries.Where(e=>!hygienic.Checked || e.Hygienic)
                .OrderByDescending(e=>organization.Length>0 && FinishPolicy.Relevant(organization,e.Organization))
                .ThenBy(e=>e.Specification).Select(e=>e.Specification.Length==0?"Unspecified":e.Specification).Distinct().ToArray();
            standard.Items.AddRange(available);
            if(available.Length>0)standard.SelectedIndex=0;
            else {family.Items.Clear();ResetSize();status.Text="No matching families. Check the project or use Update Content Center.";}
        }
        standard.SelectedIndexChanged+=(_,_)=>{
            family.Items.Clear();ResetSize();
            var options=entries.Where(e=>(!hygienic.Checked||e.Hygienic) &&
                (e.Specification.Length==0?"Unspecified":e.Specification)==standard.Text).OrderBy(e=>e.Name).ToArray();
            family.Items.AddRange(options);
            if(options.Length>0) family.SelectedIndex=0;
        };
        family.SelectedIndexChanged+=(_,_)=>Run(()=>
        {
            ResetSize();
            if(family.SelectedItem is not FamilyEntry f)return;
            var resolved=library.Resolve(f);
            try{image.Image=RibbonIcons.Thumbnail(resolved.Thumbnail);}
            catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
            image.AccessibleName=image.Image==null?"Preview unavailable":"Content Center thumbnail";
            var rows=library.Sizes(f,resolved);
            size.Items.AddRange(rows);
            if(rows.Length>0)size.SelectedIndex=0;
            status.Text=$"{f.Library}    ·    {rows.Length} sizes    ·    Inlet OD {source.OD*10:0.###} mm"+
                (image.Image==null?"    ·    No thumbnail":"");
        });
        size.SelectedIndexChanged+=(_,_)=>confirm.Enabled=size.SelectedItem!=null;
        hygienic.CheckedChanged+=(_,_)=>Standards();
        Shown+=(_,_)=>Standards();
    }
    private void ResetSize()
    {
        image.Image?.Dispose();image.Image=null;image.AccessibleName="Preview unavailable";
        size.Items.Clear();confirm.Enabled=false;
    }
    private void Run(Action action)
    {
        try{UseWaitCursor=true;action();}
        catch(Exception ex){status.Text=ex.Message;}
        finally{UseWaitCursor=false;}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)image.Image?.Dispose();
        base.Dispose(disposing);
    }
}