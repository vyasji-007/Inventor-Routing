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

    internal int Choose(System.Windows.Forms.IWin32Window owner,string prompt,string[] names,bool confirm=false,string action="Edit")
    {
        Caption(prompt);
        var list=Add(new ListBox {HorizontalScrollbar=true,IntegralHeight=false},true);
        list.Items.AddRange(names);
        apply.Text=confirm ? "Continue" : action;
        apply.Enabled=confirm;
        if(confirm) list.SelectionMode=SelectionMode.None;
        else
        {
            list.SelectedIndexChanged+=(_,_)=>Safe.Run(this, () => apply.Enabled=list.SelectedIndex>=0);
            list.DoubleClick+=(_,_)=>Safe.Run(this, () => apply.PerformClick());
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

    internal ComboBox List(string label,string[] items,int index)
    {
        Caption(label);
        var list=Add(new ComboBox {AccessibleName=label,DropDownStyle=ComboBoxStyle.DropDownList});
        list.Items.AddRange(items);
        list.SelectedIndex=index;
        return list;
    }

    // Follower is the part behind the tee, or null when nothing follows yet.
    internal (ComboBox From,ComboBox To) Ports(Turnable tee,string? follower,int connect,int proceed)
    {
        var names=tee.Ends.OrderBy(e=>e.Number).Select(e=>$"Port {e.Number}   ·   {(e.Number==3 ? "branch" : "run end")}, OD {e.OD*10:0.###} mm").ToArray();
        var from=List("Connect at port",names,connect-1);
        var to=List(follower==null ? "Continue from port    ·    nothing follows yet" : "Continue from port    ·    "+follower,names,proceed-1);
        to.Enabled=follower!=null;
        Apart(from,to);
        return (from,to);
    }

    // Two ports of one tee. Choosing the other list's port swaps the two.
    internal void Apart(ComboBox a,ComboBox b)
    {
        int[] last={a.SelectedIndex,b.SelectedIndex};
        void Watch(ComboBox self,int mine,ComboBox other)=>self.SelectedIndexChanged+=(_,_)=>Safe.Run(this,()=>
        {
            int before=last[mine];
            last[mine]=self.SelectedIndex;
            if(other.SelectedIndex==self.SelectedIndex) other.SelectedIndex=before;
        });
        Watch(a,0,b);
        Watch(b,1,a);
    }

    internal TextBox Roll(string label,double value)
    {
        var field=Measure(label,value);
        var turn=Add(new Button {Text="Turn by 90°",AutoSize=true});
        turn.Dock=DockStyle.None;
        turn.Click+=(_,_)=>Safe.Run(this,()=>
        {
            if(!fx.Try(field.Text,"deg",out double now)) return;
            now=Math.Round((now+90)%360,6);
            field.Text=(now>180 ? now-360 : now).ToString("G15",CultureInfo.CurrentCulture);
        });
        return field;
    }

    internal void Info(string text) => Add(new Label {AutoSize=true,Text=text,UseMnemonic=false,Padding=new Padding(0,6,0,0),MaximumSize=new Size(500,0)});

    // An extra button that closes the window with Retry.
    internal void Other(string text)
    {
        var button=new Button {Text=text,AutoSize=true,DialogResult=DialogResult.Retry};
        apply.Parent!.Controls.Add(button);
    }

    internal double Positive(TextBox field,string units="mm")
    {
        if(fx.Try(field.Text,units,out var value) && value>0) return value;
        throw new ArgumentException("Enter a positive number for "+field.AccessibleName+".");
    }

    internal double Angle(TextBox field)
    {
        if(fx.Try(field.Text,"deg",out var value) && Math.Abs(value)<=360) return value;
        throw new ArgumentException("Enter an angle up to 360° for "+field.AccessibleName+".");
    }

    // Lengths holds the pipe length in mm for places along a pipe, and null for the others.
    internal bool Position(IWin32Window owner,string[] places,double?[] lengths,out int place,out double distance,out bool keep)
    {
        Caption("Position");
        var where=Add(new ComboBox {AccessibleName="Position",DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=700});
        where.Items.AddRange(places);
        Caption("Distance along the pipe (mm)    ·    F2  fx");
        var field=Add(new TextBox {AccessibleName="Distance"});
        fx.Attach(field);
        var stay=Add(new CheckBox {AutoSize=true,Checked=true,Text="Shorten the pipe so that the parts after it stay in place"});
        var note=Add(new Label {AutoSize=true,Padding=new Padding(5)});
        double value=0;
        void Check()
        {
            double? length=lengths[where.SelectedIndex];
            field.Enabled=stay.Enabled=length!=null;
            bool ok=length==null || (fx.Try(field.Text,"mm",out value) && value>0 && value<length);
            field.BackColor=ok || field.TextLength==0 ? SystemColors.Window : Color.MistyRose;
            note.Text=length!=null ? $"The pipe is {length:0.###} mm long. The component starts or ends at this distance, on the side you measure from." :
                "Next, choose the component file.";
            apply.Enabled=ok;
        }
        where.SelectedIndexChanged+=(_,_)=>Safe.Run(this, () => { Check(); if(field.Enabled) field.Focus(); });
        field.TextChanged+=(_,_)=>Safe.Run(this, () => Check());
        apply.Text="Continue";
        where.SelectedIndex=0;
        bool accepted=ShowDialog(owner)==DialogResult.OK;
        place=where.SelectedIndex;
        distance=value;
        keep=stay.Checked;
        return accepted;
    }

    // At the route start the component's outlet mates with the first part, so its two ends swap roles.
    internal CatalogPlacement? Insert(IWin32Window owner,Connection source,CatalogMember member,Connection? neighbor,bool coaxial,bool start,string effect)
    {
        Caption(System.IO.Path.GetFileName(member.FileName));
        Caption(start ? "Outlet • mates with the first routed part" : "Inlet • select the mating end");
        var inlet=Add(new ComboBox {AccessibleName="Inlet",DropDownStyle=ComboBoxStyle.DropDownList});
        Caption(start ? "Inlet • mates with the starting edge" : coaxial ? "Outlet • opposite, on the same axis" : "Other end");
        var outlet=Add(new ComboBox {AccessibleName="Outlet",DropDownStyle=ComboBoxStyle.DropDownList});
        inlet.DropDownWidth=outlet.DropDownWidth=700;
        var roll=Measure("Roll (degrees)",0);
        var warning=Add(new Label {AutoSize=true,Padding=new Padding(5)});
        void Warn()
        {
            if(inlet.SelectedItem is not CatalogPort a || outlet.SelectedItem is not CatalogPort b) return;
            bool mismatch=!a.Fits(source) || (neighbor!=null && !b.Fits(neighbor));
            warning.BackColor=mismatch ? Color.FromArgb(255,220,128) : SystemColors.Control;
            warning.ForeColor=mismatch ? Color.DarkRed : SystemColors.ControlText;
            warning.Text=mismatch ? $"OD MISMATCH (mm)   {source.OD*10:0.###} → {a.OD*10:0.###}"+
                (neighbor==null ? "" : $"   |   {b.OD*10:0.###} → {neighbor.OD*10:0.###}") : effect;
            apply.Text=mismatch ? "Insert anyway" : "Apply";
        }
        bool Pair(CatalogPort from,CatalogPort to)
        {
            var delta=to.Center-from.Center;
            if(!coaxial) return delta.Length>1e-5;
            return (to.Normal+from.Normal).Length<1e-5 &&
                delta.Dot(to.Normal)>1e-5 && delta.Cross(to.Normal).Length<1e-5;
        }
        inlet.SelectedIndexChanged+=(_,_)=>Safe.Run(this,()=>{
            outlet.Items.Clear();
            if(inlet.SelectedItem is not CatalogPort from) return;
            outlet.Items.AddRange(member.Ports.Where(to=>Pair(from,to)).ToArray());
            if(outlet.Items.Count>0) outlet.SelectedIndex=0;
            apply.Enabled=outlet.SelectedIndex>=0;
        });
        outlet.SelectedIndexChanged+=(_,_)=>Safe.Run(this, () => { apply.Enabled=outlet.SelectedIndex>=0; Warn(); });
        inlet.Items.AddRange(member.Ports.Where(p=>member.Ports.Any(to=>Pair(p,to))).OrderByDescending(p=>p.Fits(source)).ToArray());
        if(inlet.Items.Count==0)
            throw new InvalidOperationException("This position needs a component with two opposite ends on the same axis. For another shape, insert it at an open end and use Continue Route after it.");
        inlet.SelectedIndex=0;
        if(ShowDialog(owner)!=DialogResult.OK) return null;
        if(!fx.Try(roll.Text,"deg",out var rotation) || Math.Abs(rotation)>360) throw new ArgumentException("Invalid roll expression.");
        return new CatalogPlacement(source,member,(CatalogPort)inlet.SelectedItem!,
            (CatalogPort)outlet.SelectedItem!,rotation);
    }
}