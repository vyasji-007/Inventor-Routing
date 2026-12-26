using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

// Small modal editors for existing route occurrences. No model changes until Apply.
internal sealed class RouteDialog : Form
{
    private readonly TableLayoutPanel layout=new() { Dock=DockStyle.Fill,ColumnCount=1,AutoScroll=true,Padding=new Padding(12) };
    private readonly Button apply=new() {Text="Apply",AutoSize=true,DialogResult=DialogResult.OK};

    internal RouteDialog(string title,int height=224)
    {
        Text="Routing — "+title;
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=MinimizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Segoe UI",10);
        ClientSize=new Size(530,height);
        MinimumSize=new Size(400,210);
        var cancel=new Button {Text="Cancel",AutoSize=true,DialogResult=DialogResult.Cancel};
        var actions=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
        actions.Controls.Add(cancel);
        actions.Controls.Add(apply);
        CancelButton=cancel;
        AcceptButton=apply;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        Controls.Add(layout);
        Controls.Add(actions);
    }

    private T Add<T>(T control,bool fill=false) where T:Control
    {
        control.Dock=fill ? DockStyle.Fill : DockStyle.Top;
        layout.RowStyles.Add(new RowStyle(fill ? SizeType.Percent : SizeType.AutoSize,100));
        layout.Controls.Add(control,0,layout.RowCount++);
        return control;
    }

    private void Caption(string text) => Add(new Label {AutoSize=true,Text=text,UseMnemonic=false});

    internal TextBox Measure(string label,double value)
    {
        Caption(label);
        return Add(new TextBox {AccessibleName=label,Text=value.ToString("G15",CultureInfo.CurrentCulture),MaxLength=32});
    }

    internal static double Positive(TextBox field)
    {
        if(double.TryParse(field.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out double value) && double.IsFinite(value) && value>0) return value;
        throw new ArgumentException("Enter a positive number for "+field.AccessibleName+".");
    }

    internal CatalogRow? SelectSize(IWin32Window owner,CatalogFamily family,string current)
    {
        Caption(family.Name+"  ·  "+family.Library);
        Caption("Check the mating sizes after replacement. Adjacent diameters are unchanged.");
        var rows=family.Members();
        var previous=rows.FirstOrDefault(r=>r.Row.ContentIdentifier==current);
        if(previous!=null) Caption($"Current row #{previous.Row.Index}");
        Caption("Find a size, designation or material");
        var filter=Add(new TextBox {AccessibleName="Find size"});
        var list=Add(new ListBox {AccessibleName="Sizes",HorizontalScrollbar=true,IntegralHeight=false,Height=180},true);
        void Search()
        {
            list.Items.Clear();
            list.Items.AddRange(rows.Where(r=>r.ToString().Contains(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray());
            if(list.Items.Count==1) list.SelectedIndex=0;
            apply.Enabled=list.SelectedIndex>=0;
        }
        list.SelectedIndexChanged+=(_,_)=>apply.Enabled=list.SelectedIndex>=0;
        filter.TextChanged+=(_,_)=>Search();
        Search();
        return ShowDialog(owner)==DialogResult.OK ? list.SelectedItem as CatalogRow : null;
    }

    internal CatalogPlacement? Insert(IWin32Window owner,Connection source,CatalogMember member)
    {
        Caption(System.IO.Path.GetFileName(member.FileName));
        Caption("Inlet • select the mating end");
        var inlet=Add(new ComboBox {AccessibleName="Inlet",DropDownStyle=ComboBoxStyle.DropDownList});
        Caption("Outlet • same bore and axis as the existing Straight");
        var outlet=Add(new ComboBox {AccessibleName="Outlet",DropDownStyle=ComboBoxStyle.DropDownList});
        inlet.DropDownWidth=outlet.DropDownWidth=700;
        Caption("Roll (degrees)");
        var roll=Add(new NumericUpDown {Minimum=-360,Maximum=360,DecimalPlaces=2,Increment=15});
        Caption("Downstream components will move by the face-to-face distance.");
        bool Pair(CatalogPort from,CatalogPort to)
        {
            var delta=to.Center-from.Center;
            return to.Fits(source) && (to.Normal+from.Normal).Length<1e-5 &&
                delta.Dot(to.Normal)>1e-5 && delta.Cross(to.Normal).Length<1e-5;
        }
        inlet.SelectedIndexChanged+=(_,_)=>{
            outlet.Items.Clear();
            if(inlet.SelectedItem is not CatalogPort from) return;
            outlet.Items.AddRange(member.Ports.Where(to=>Pair(from,to)).ToArray());
            if(outlet.Items.Count==1) outlet.SelectedIndex=0;
            apply.Enabled=outlet.SelectedIndex>=0;
        };
        outlet.SelectedIndexChanged+=(_,_)=>apply.Enabled=outlet.SelectedIndex>=0;
        inlet.Items.AddRange(member.Ports.Where(p=>p.Fits(source) && member.Ports.Any(to=>Pair(p,to))).ToArray());
        if(inlet.Items.Count==0)
            throw new InvalidOperationException("Insert Inline needs two matching, opposite ports on the same axis.");
        inlet.SelectedIndex=0;
        if(ShowDialog(owner)!=DialogResult.OK) return null;
        return new CatalogPlacement(source,member,(CatalogPort)inlet.SelectedItem!,
            (CatalogPort)outlet.SelectedItem!,(double)roll.Value);
    }
}
