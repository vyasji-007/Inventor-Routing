using System;
using System.Drawing;
using System.Linq;
using System.Globalization;
using System.Windows.Forms;

namespace Routing;

internal sealed class PreviewPanel : RoutingWindow
{
    private enum Step { Start, Next, Straight, Bend, Reducer, Member }
    private readonly Label outer, inner, message, dimension, rollLabel;
    private static readonly double[] PresetAngles = {22.5,30,45,60,90,135,180};
    private readonly Button[] angleButtons = new Button[PresetAngles.Length];
    private readonly Button shortRadius,longRadius;
    private readonly Label angleLabel;
    private readonly Label outletODLabel, outletIDLabel, reducerNote;
    private readonly TextBox outletOD, outletID;
    private readonly Button reducer, concentric, eccentric;
    private bool isEccentric;
    private readonly Button tee,flange,elbow,undo;
    internal bool CanUndo { set=>undo.Enabled=value; }
    internal event Action? UndoRequested;
    private readonly Label routeLabel;
    private readonly TextBox routeName;
    internal void ResetName()=>routeName.Clear();
    internal string RouteName => routeName.Text.Trim();
    private readonly Label memberName,inletLabel,exitLabel,memberNote;
    private readonly ComboBox inlets,exits;
    private CatalogMember? member;
    internal event Action<string>? BrowseRequested;
    internal event Action<CatalogPlacement>? PlaceRequested;
    internal CatalogPlacement? Placement { get; private set; }
    private readonly TextBox size,angle;
    private readonly TextBox roll;
    private readonly Expressions fx;
    private TextBox? lastField;
    private readonly Button parameterButton;
    private string memberHint="";
    private readonly Button secondary, primary, finish, rotate, cancel, sources;
    private readonly ComboBox fittingType=new() {DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Replacement type"};
    internal string FittingType=>step==Step.Member && fittingType.Visible && fittingType.SelectedIndex>0
        ? fittingType.Text : "";
    internal event Action? FinishRequested, SourcesRequested;
    private Step step;
    private Connection? port;
    private string lastLength = "", lastRadius = "", lastAngle = "90";
    private string lastRoll="0";
    private bool updating;
    private static readonly Color Ink = Color.FromArgb(24,46,62);
    private static readonly Color Accent = Color.FromArgb(0,95,123);
    internal event Action? FlipRequested;
    internal event Action? PreviewChanged;
    internal event Action<Segment>? CreateRequested;
    internal bool Continuing { get; private set; }
    internal Segment? Preview { get; private set; }

    internal PreviewPanel(Expressions fx)
    {
        this.fx=fx;
        Text = "Routing — Start point";
        ForeColor = Ink;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        Caption("OD",16,12,155,21).ForeColor = Accent;
        Caption("ID",188,12,108,21).ForeColor = Accent;
        outer = Caption("—",14,31,170,34);
        inner = Caption("—",186,31,116,34);
        outer.Font = inner.Font = new Font(Font.FontFamily,14,FontStyle.Bold);
        message = Caption("",16,68,328,44);
        message.Font = new Font(Font.FontFamily,9);
        angleLabel = Caption("Bend angle (°)",16,76,177,26);
        angle = new TextBox {AccessibleName="Bend angle (degrees)",Location=new Point(198,73),Width=146,MaxLength=12};
        Controls.Add(angle);
        for(int i=0;i<PresetAngles.Length;i++)
        {
            double degrees = PresetAngles[i];
            var button = ActionButton(degrees.ToString(CultureInfo.InvariantCulture)+"°",
                (_,_)=>angle.Text=degrees.ToString(CultureInfo.CurrentCulture));
            button.Font = new Font(Font.FontFamily,9);
            button.SetBounds(i==0 ? 16 : 71+(i-1)*46,106,i==0 ? 52 : 43,32);
            angleButtons[i] = button;
        }
        dimension = Caption("",16,76,177,26);
        shortRadius = ActionButton("Short · 1 × OD",(_,_)=>SetRadius(1));
        longRadius = ActionButton("Long · 1.5 × OD",(_,_)=>SetRadius(1.5));
        shortRadius.SetBounds(16,185,160,32);
        longRadius.SetBounds(184,185,160,32);
        size = new TextBox {Location=new Point(198,73),Width=146,MaxLength=16};
        rollLabel = Caption("Roll (°)",16,235,90,26);
        roll = new TextBox {AccessibleName="Roll (degrees)",Location=new Point(115,232),Width=110,Text="0"};
        Controls.Add(size);
        Controls.Add(roll);
        Button Pick(string kind)=>ActionButton(kind,(_,_)=>BeginInvoke(new Action(()=>
        {
            if(!IsDisposed && step==Step.Next) BrowseRequested?.Invoke(kind);
        })));
        reducer=Pick("Reducer");elbow=Pick("Elbow");tee=Pick("Tee");flange=Pick("Flange");
        undo=ActionButton("Undo",(_,_)=>UndoRequested?.Invoke());
        undo.Enabled=false;
        concentric = ActionButton("Concentric",(_,_)=>SelectReducer(false));
        eccentric = ActionButton("Eccentric",(_,_)=>SelectReducer(true));
        concentric.SetBounds(16,68,160,32);
        eccentric.SetBounds(184,68,160,32);
        outletODLabel = Caption("Outlet OD (mm)",16,148,177,26);
        outletIDLabel = Caption("Outlet ID (mm)",16,184,177,26);
        outletOD = new TextBox {AccessibleName="Outlet OD (mm)",Location=new Point(198,145),Width=146,MaxLength=16};
        outletID = new TextBox {AccessibleName="Outlet ID (mm)",Location=new Point(198,181),Width=146,MaxLength=16};
        Controls.Add(outletOD);
        Controls.Add(outletID);
        reducerNote = Caption("",16,266,328,37);
        reducerNote.Font = new Font(Font.FontFamily,9);
        outletOD.TextChanged += (_,_)=>UpdateReducer();
        outletID.TextChanged += (_,_)=>UpdateReducer();
        rotate = ActionButton("+90°",(_,_)=>{ if(ReadRoll(out var r)) roll.Text=((r+90)%360).ToString(CultureInfo.CurrentCulture); });
        primary = ActionButton("",(_,_)=>Advance());
        primary.BackColor = Accent;
        primary.ForeColor = Color.White;
        primary.FlatStyle = FlatStyle.Flat;
        secondary = ActionButton("",(_,_)=>{
            if (step==Step.Start) FlipRequested?.Invoke();
            else if (step==Step.Next) ShowStep(Step.Start);
            else ShowStep(Step.Next);
        });
        routeLabel=Caption("Route name",16,114,110,25);
        routeName=new TextBox {AccessibleName="Route name",PlaceholderText="Auto (Route-001)",MaxLength=100};
        routeName.SetBounds(125,111,219,26);
        Controls.Add(routeName);
        memberName = Caption("",16,67,328,41);
        memberName.AutoEllipsis=true;
        memberName.Font = new Font(Font.FontFamily,9,FontStyle.Bold);
        inletLabel = Caption("Inlet",16,108,328,21);
        exitLabel = Caption("Continue from",16,166,328,21);
        inlets = new ComboBox {AccessibleName="Inlet",DropDownStyle=ComboBoxStyle.DropDownList};
        exits = new ComboBox {AccessibleName="Continue from",DropDownStyle=ComboBoxStyle.DropDownList};
        inlets.SetBounds(16,130,328,28);
        exits.SetBounds(16,188,328,28);
        inlets.DropDownWidth=exits.DropDownWidth=700;
        Controls.Add(inlets);
        Controls.Add(exits);
        memberNote = Caption("Orange rings mark the ends. The arrow shows the next routing direction.",16,266,328,40);
        memberNote.Font = new Font(Font.FontFamily,9);
        inlets.SelectedIndexChanged += (_,_)=>RefreshExits();
        exits.SelectedIndexChanged += (_,_)=>UpdatePreview();
        finish = ActionButton("Finish",(_,_)=>FinishRequested?.Invoke());
        cancel = ActionButton("Cancel",(_,_)=>Close());
        sources = ActionButton("Finish parts…",(_,_)=>SourcesRequested?.Invoke());
        fittingType.Items.Add("Keep custom part");
        fittingType.Items.AddRange(FinishSources.Kinds);
        Controls.Add(fittingType);
        angle.TextChanged += (_,_)=>UpdateBend();
        size.TextChanged += (_,_)=>UpdatePreview();
        roll.TextChanged += (_,_)=>UpdatePreview();
        AcceptButton = primary;
        KeyDown += (_,e)=> { if (e.KeyCode==Keys.Escape) { e.SuppressKeyPress=true; Close(); } };
        foreach(var input in new[]{size,angle,roll,outletOD,outletID}) fx.Attach(input);
        var parameter=ActionButton("fx",(_,_)=>{
            var field=new[]{size,angle,outletOD,outletID,roll}.FirstOrDefault(b=>b.Visible && b.Enabled && b==lastField)
                ?? new[]{angle,size,roll}.FirstOrDefault(b=>b.Visible && b.Enabled);
            fx.Edit(this,field);
            if(!IsDisposed && port!=null)UpdatePreview();
        });
        parameter.AccessibleName="Edit or insert assembly parameter";
        parameter.SetBounds(302,12,42,32);
        parameterButton=parameter;
        foreach(var field in new[]{size,angle,roll,outletOD,outletID}) field.Enter+=(_,_)=>lastField=field;
        CaptureLayout(360,404,448);
        ResetPreview("Select a circular edge on a flat, hollow end.");
    }

    protected override void Expand(Control control,Rectangle rect,int extra,ref int top,ref int height)
    {
        if (control == elbow || control == primary || control == secondary || control == reducer || control == finish || control==cancel || control==sources || control==fittingType)
            top += extra;
        else if (control==routeLabel || control==routeName)
            top += extra;
        else if (step == Step.Member && rect.Top >= 108)
            top += extra;
        else if (step == Step.Next && rect.Top >= 104)
            top += extra;
        else if (control == message || control == memberName || control == reducerNote)
            height += extra;
    }

    private Button ActionButton(string text,EventHandler click)
    {
        var button = new Button {Text=text};
        button.Click += click;
        Controls.Add(button);
        return button;
    }

    private Label Caption(string text,int x,int y,int w,int h)
    {
        var label = new Label { Text=text, UseMnemonic=false, Location=new Point(x,y), Size=new Size(w,h) };
        Controls.Add(label);
        return label;
    }

    private void ShowStep(Step next)
    {
        updating = true;
        step = next;
        Preview = null;
        Placement = null;
        bool standard = step==Step.Member;
        if(!standard) member=null;
        bool choice = step==Step.Next, bend = step==Step.Bend, straight = step==Step.Straight;
        bool reducing = step==Step.Reducer;
        int row = reducing || standard ? 312 : choice ? 106 : bend ? 273 : step==Step.Start ? 149 : 116;
        Position(primary,choice?16:155,row,choice?106:189,37);
        Position(secondary,16,choice ? row+88 : row,choice?106:130,37);
        Position(reducer,127,row,106,37);
        Position(elbow,238,row,106,37);
        Position(tee,16,row+44,106,37);
        Position(flange,127,row+44,106,37);
        Position(undo,238,row+44,106,37);
        secondary.Visible=!choice || !Continuing;
        bool custom=standard && member?.FamilyId==null;
        fittingType.Visible=custom;
        if(custom) fittingType.SelectedIndex=0;
        Position(fittingType,16,row+45,328,30);
        int footer=row+(choice?88:custom?83:44);
        Position(sources,16,footer,132,37);
        Position(finish,153,footer,91,37);
        Position(cancel,249,footer,95,37);
        sources.Visible=choice && Continuing;
        Position(rotate,235,229,109,32);
        finish.Visible = choice && Continuing;
        tee.Visible=flange.Visible=elbow.Visible=undo.Visible=choice;
        routeLabel.Visible=routeName.Visible=step==Step.Start;
        memberName.Visible = inletLabel.Visible = exitLabel.Visible = standard;
        memberNote.Visible = inlets.Visible = exits.Visible = standard;
        Position(message,16,68,328,choice ? 35 : 44);
        reducer.Visible = choice;
        concentric.Visible = eccentric.Visible = reducing;
        outletODLabel.Visible = outletIDLabel.Visible = outletOD.Visible = outletID.Visible = reducing;
        reducerNote.Visible = reducing;
        angleLabel.Visible = angle.Visible = shortRadius.Visible = longRadius.Visible = bend;
        foreach (var button in angleButtons) button.Visible = bend;
        int inputTop = reducing ? 109 : bend ? 152 : 73;
        Position(dimension,16,inputTop+3,177,26);
        Position(size,198,inputTop,146,26);
        rollLabel.Visible = roll.Visible = rotate.Visible = bend || reducing || standard;
        dimension.Visible = size.Visible = straight || bend || reducing;
        message.Visible = step==Step.Start || choice;
        Text = "Routing — "+(choice ? (Continuing ? "Free end" : "First component") :
            standard ? (member!.FamilyId==null ? "Custom component" : "Content Center") : reducing ? "Reducer" : bend ? "Elbow" : straight ? "Straight" : "Start point");
        primary.Text = standard ? (member!.FamilyId==null ? "Place component" : "Place fitting") : choice ? "Straight" : reducing ? "Create reducer" :
            bend ? "Create elbow" : straight ? "Create Straight" : "Confirm direction";
        secondary.Text = step==Step.Start ? "Flip direction" : "Back";
        primary.Enabled = port?.CanCreate == true;
        secondary.Enabled = port!=null;
        dimension.ForeColor = Ink;
        dimension.Text = reducing ? "Axial length (mm)" : bend ? "Centerline radius (mm)" : "Length (mm)";
        size.AccessibleName = reducing ? "Axial length (mm)" : bend ? "Centerline radius (mm)" : "Straight length (mm)";
        parameterButton.Visible=true;
        roll.Enabled = rotate.Enabled = true;
        FitPage(footer+51);
        if (standard)
        {
            memberName.Text=System.IO.Path.GetFileNameWithoutExtension(member!.FileName);
            roll.Text="0";
            inlets.Items.Clear();
            foreach(var end in member.Ports.OrderByDescending(p=>p.Fits(port!)))
                inlets.Items.Add(end);
            if(inlets.Items.Count!=0) inlets.SelectedIndex=0;
            primary.Enabled=false;
        }
        else if (reducing)
        {
            isEccentric = false;
            size.Clear();
            outletOD.Clear();
            outletID.Clear();
            roll.Text = "0";
            size.Focus();
        }
        else if (bend || straight)
        {
            size.Text = bend ? lastRadius : lastLength;
            if (bend)
            {
                if (size.Text.Length==0) SetRadius(1.5);
                angle.Text = lastAngle;
                roll.Text = lastRoll;
            }
            var field = bend ? angle : size;
            field.Focus();
            field.SelectAll();
        }
        else primary.Focus();
        updating = false;
        if (standard) RefreshExits();
        else if (reducing) SelectReducer(false);
        else if (bend) UpdateBend();
        else if (port!=null) PreviewChanged?.Invoke();
    }

    internal void Fabricate(string kind)=>ShowStep(kind=="Reducer"?Step.Reducer:Step.Bend);

    internal void DisplayMember(CatalogMember selected)
    {
        member=selected;
        memberHint=selected.Ports.Exists(p=>p.FromGeometry)
            ? "Check the marked ends before placing. Geometry can also identify shoulders or recesses."
            : "Orange rings mark the ends. The arrow shows the next routing direction.";
        ShowStep(Step.Member);
    }

    private void RefreshExits()
    {
        if(updating || step!=Step.Member || port==null || member==null || inlets.SelectedItem is not CatalogPort from) return;
        bool mismatch=!from.Fits(port);
        memberNote.BackColor=mismatch ? Color.FromArgb(255,220,128) : Color.White;
        memberNote.ForeColor=mismatch ? Color.DarkRed : Ink;
        memberNote.Text=mismatch ? $"OD MISMATCH   {Mm(port.OD)} → {Mm(from.OD)}. Check the joint before placing." : memberHint;
        primary.Text=mismatch ? "Place anyway" : member.FamilyId==null ? "Place component" : "Place fitting";
        updating=true;
        exits.Items.Clear();
        foreach(var to in member.Ports)
        {
            if((from.Center-to.Center).Length<=1e-5) continue;
            var plan=new CatalogPlacement(port,member,from,to,0);
            exits.Items.Add(plan.Describe(to));
        }
        if(exits.Items.Count!=0) exits.SelectedIndex=0;
        updating=false;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if(updating) return;
        if(step==Step.Member)
        {
            Placement=null;
            primary.Enabled=false;
            if(port==null || member==null || inlets.SelectedItem is not CatalogPort from || exits.SelectedIndex<0) return;
            var outlet=member.Ports.FindAll(p=>(p.Center-from.Center).Length>1e-5)[exits.SelectedIndex];
            primary.Enabled=ReadRoll(out double rotation);
            Placement=primary.Enabled ? new CatalogPlacement(port,member,from,outlet,rotation) : null;
            PreviewChanged?.Invoke();
        }
        else if (step==Step.Reducer) UpdateReducer();
        else UpdateBend();
    }

    private void SelectReducer(bool offset)
    {
        isEccentric = offset;
        Highlight(concentric,!offset);
        Highlight(eccentric,offset);
        roll.Enabled = rotate.Enabled = offset;
        UpdateReducer();
    }

    private void UpdateReducer()
    {
        if (updating || step!=Step.Reducer || port==null) return;
        ReadPositive(size,out double length);
        ReadPositive(outletOD,out double od);
        ReadPositive(outletID,out double id);
        var error = Segment.ReducerError(port,length,od,id);
        if(!ReadRoll(out double rotation)) error="Check the roll expression.";
        primary.Enabled = error==null;
        Preview = error==null ? Segment.Reducer(port,length,od,id,isEccentric,rotation) : null;
        bool incomplete = size.TextLength==0 || outletOD.TextLength==0 || outletID.TextLength==0;
        reducerNote.ForeColor = error==null ? Accent : incomplete ? Ink : Color.Firebrick;
        reducerNote.Text = incomplete ? "Enter axial length and both outlet diameters." :
            error ?? (isEccentric ? "Outlet offset  "+Mm(Preview!.Offset)+"   •   Roll sets direction" : "Inlet and outlet share the same axis.");
        PreviewChanged?.Invoke();
    }

    private void SetRadius(double factor)
    {
        if (port?.OD is double diameter)
            size.Text = (diameter*10*factor).ToString("0.#########",CultureInfo.CurrentCulture);
    }

    private bool ReadPositive(TextBox box,out double number)
    {
        if(fx.Try(box.Text,box==angle ? "deg" : "mm",out number) && number>0) return true;
        number=0;
        return false;
    }

    private bool ReadRoll(out double number)
    {
        number=0;
        bool valid=!roll.Enabled || (fx.Try(roll.Text,"deg",out number) && Math.Abs(number)<=360);
        roll.BackColor=valid ? SystemColors.Window : Color.MistyRose;
        return valid;
    }

    private static void Highlight(Button button,bool selected)
    {
        button.BackColor = selected ? Accent : Color.White;
        button.ForeColor = selected ? Color.White : Ink;
    }

    private void UpdateBend()
    {
        if (updating || step!=Step.Bend || port==null) return;
        double od = port.OD!.Value*10;
        bool angleOK = ReadPositive(angle,out double degrees) && degrees<=180;
        bool radiusOK = ReadPositive(size,out double mm) && mm/10>port.OD.Value/2;
        angleLabel.ForeColor = angleOK ? Ink : Color.Firebrick;
        angleLabel.Text = angleOK ? "Bend angle (°)" : "Enter 0° < angle ≤ 180°";
        dimension.ForeColor = radiusOK ? Ink : Color.Firebrick;
        dimension.Text = radiusOK ? "Centerline radius (mm)" : "Radius must be > OD/2";
        for (int i=0;i<angleButtons.Length;i++)
            Highlight(angleButtons[i],angleOK && degrees==PresetAngles[i]);
        Highlight(shortRadius,radiusOK && Math.Abs(mm-od)<1e-8);
        Highlight(longRadius,radiusOK && Math.Abs(mm-od*1.5)<1e-8);
        bool rollOK=ReadRoll(out double rotation);
        primary.Enabled = angleOK && radiusOK && rollOK;
        Preview = primary.Enabled ? Segment.Elbow(port,mm,degrees,rotation) : null;
        PreviewChanged?.Invoke();
    }

    private void Advance()
    {
        if (port==null || !port.CanCreate) return;
        if(step is Step.Bend or Step.Member or Step.Reducer) UpdatePreview();
        if(step==Step.Member)
        {
            if(Placement!=null) PlaceRequested?.Invoke(Placement);
            return;
        }
        if (step==Step.Start) { ShowStep(Step.Next); return; }
        if (step==Step.Next) { ShowStep(Step.Straight); return; }
        if (step==Step.Reducer)
        {
            if (Preview!=null) CreateRequested?.Invoke(Preview);
            return;
        }
        if (step==Step.Bend)
        {
            if (Preview==null) return;
            lastAngle = angle.Text;
            lastRoll = roll.Text;
            lastRadius = size.Text;
            CreateRequested?.Invoke(Preview);
            return;
        }
        if (!ReadPositive(size,out double mm))
        {
            dimension.Text = "Enter mm > 0";
            dimension.ForeColor = Color.Firebrick;
            size.Focus();
            size.SelectAll();
            return;
        }
        lastLength = size.Text;
        CreateRequested?.Invoke(Segment.Straight(port,mm));
    }

    internal void ResetPreview(string reason)
    {
        port = null;
        Continuing = false;
        outer.Text = inner.Text = "—";
        message.Text = reason;
        ShowStep(Step.Start);
    }

    private static string Mm(double? cm) => cm.HasValue
        ? (cm.Value*10).ToString("0.###",CultureInfo.CurrentCulture)+" mm" : "—";

    internal void Display(Connection connection,bool continuing)
    {
        if (port?.OD is double previous && connection.OD is double current && Math.Abs(previous-current)>1e-5)
            lastRadius = "";
        port = connection;
        Continuing = continuing;
        outer.Text = Mm(port.OD);
        inner.Text = Mm(port.ID);
        ShowStep(continuing ? Step.Next : Step.Start);
    }

    internal void Legend(string legend)
    {
        if (port==null) return;
        message.Text = !port.CanCreate ? "Select an end with two concentric circular edges." :
            step==Step.Next && !Continuing ? "Choose a Straight or a library fitting." :
            port.Flipped ? "Flipped. Check clearance before placing." :
            legend.Length>0 ? legend : Continuing ? "Choose the next component or finish." : "Check the arrow, then confirm.";
    }
}
