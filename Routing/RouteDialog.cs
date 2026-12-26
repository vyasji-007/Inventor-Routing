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

    private readonly Expressions fx;
    internal RouteDialog(Inventor.AssemblyDocument top,string title,int height=224)
    {
        fx=new Expressions(top);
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

    internal int Choose(System.Windows.Forms.IWin32Window owner,string prompt,string[] names,bool confirm=false)
    {
        Caption(prompt);
        var list=Add(new ListBox {HorizontalScrollbar=true,IntegralHeight=false},true);
        list.Items.AddRange(names);
        apply.Text=confirm ? "Continue" : "Edit";
        apply.Enabled=confirm;
        if(confirm) list.SelectionMode=SelectionMode.None;
        else
        {
            list.SelectedIndexChanged+=(_,_)=>apply.Enabled=list.SelectedIndex>=0;
            list.DoubleClick+=(_,_)=>apply.PerformClick();
        }
        return ShowDialog(owner)==DialogResult.OK ? (confirm ? 0 : list.SelectedIndex) : -1;
    }

    internal TextBox Measure(string label,double value)
    {
        Caption(label+"    ·    F2  fx");
        var field=Add(new TextBox {AccessibleName=label,Text=value.ToString("G15",CultureInfo.CurrentCulture)});
        fx.Attach(field);
        return field;
    }

    internal double Positive(TextBox field,string units="mm")
    {
        if(fx.Try(field.Text,units,out var value) && value>0) return value;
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

    internal CatalogPlacement? Insert(IWin32Window owner,Connection source,CatalogMember member,Connection downstream)
    {
        Caption(System.IO.Path.GetFileName(member.FileName));
        Caption("Inlet • select the mating end");
        var inlet=Add(new ComboBox {AccessibleName="Inlet",DropDownStyle=ComboBoxStyle.DropDownList});
        Caption("Outlet • opposite, on the same axis");
        var outlet=Add(new ComboBox {AccessibleName="Outlet",DropDownStyle=ComboBoxStyle.DropDownList});
        inlet.DropDownWidth=outlet.DropDownWidth=700;
        var roll=Measure("Roll (degrees)",0);
        var warning=Add(new Label {AutoSize=true,Padding=new Padding(5)});
        void Warn()
        {
            if(inlet.SelectedItem is not CatalogPort a || outlet.SelectedItem is not CatalogPort b) return;
            bool mismatch=!a.Fits(source) || !b.Fits(downstream);
            warning.BackColor=mismatch ? Color.FromArgb(255,220,128) : SystemColors.Control;
            warning.ForeColor=mismatch ? Color.DarkRed : SystemColors.ControlText;
            warning.Text=mismatch ? $"OD MISMATCH (mm)   {source.OD*10:0.###} → {a.OD*10:0.###}   |   {b.OD*10:0.###} → {downstream.OD*10:0.###}" :
                "Downstream components move by the face-to-face distance.";
            apply.Text=mismatch ? "Insert anyway" : "Apply";
        }
        bool Pair(CatalogPort from,CatalogPort to)
        {
            var delta=to.Center-from.Center;
            return (to.Normal+from.Normal).Length<1e-5 &&
                delta.Dot(to.Normal)>1e-5 && delta.Cross(to.Normal).Length<1e-5;
        }
        inlet.SelectedIndexChanged+=(_,_)=>{
            outlet.Items.Clear();
            if(inlet.SelectedItem is not CatalogPort from) return;
            outlet.Items.AddRange(member.Ports.Where(to=>Pair(from,to)).ToArray());
            if(outlet.Items.Count==1) outlet.SelectedIndex=0;
            apply.Enabled=outlet.SelectedIndex>=0;
        };
        outlet.SelectedIndexChanged+=(_,_)=>{ apply.Enabled=outlet.SelectedIndex>=0; Warn(); };
        inlet.Items.AddRange(member.Ports.Where(p=>member.Ports.Any(to=>Pair(p,to))).OrderByDescending(p=>p.Fits(source)).ToArray());
        if(inlet.Items.Count==0)
            throw new InvalidOperationException("Insert Inline needs two opposite ports on the same axis.");
        inlet.SelectedIndex=0;
        if(ShowDialog(owner)!=DialogResult.OK) return null;
        if(!fx.Try(roll.Text,"deg",out var rotation) || Math.Abs(rotation)>360) throw new ArgumentException("Invalid roll expression.");
        return new CatalogPlacement(source,member,(CatalogPort)inlet.SelectedItem!,
            (CatalogPort)outlet.SelectedItem!,rotation);
    }
}