using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Routing;

internal sealed class PreviewPanel : Form
{
    private enum Step { Start, Next, Straight, Bend }
    private readonly Label outer, inner, message, dimension, rollLabel;
    private static readonly double[] PresetAngles = {22.5,30,45,60,90,135,180};
    private readonly Button[] angleButtons = new Button[PresetAngles.Length];
    private readonly Button shortRadius,longRadius;
    private readonly Label angleLabel;
    private readonly TextBox size,angle;
    private readonly NumericUpDown roll;
    private readonly Button secondary, primary, finish, rotate;
    private Step step;
    private Connection? port;
    private string lastLength = "", lastRadius = "", lastAngle = "90";
    private decimal lastRoll;
    private bool updating;
    private static readonly Color Ink = Color.FromArgb(24,46,62);
    private static readonly Color Accent = Color.FromArgb(0,95,123);
    internal event Action? FlipRequested;
    internal event Action? PreviewChanged;
    internal event Action<Segment>? CreateRequested;
    internal bool Continuing { get; private set; }
    internal Segment? Preview { get; private set; }

    internal PreviewPanel()
    {
        Text = "Routing — Start point";
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI",10);
        ForeColor = Ink;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        ClientSize = new Size(360,168);
        KeyPreview = true;
        Caption("OD",16,12,155,21).ForeColor = Accent;
        Caption("ID",188,12,155,21).ForeColor = Accent;
        outer = Caption("—",14,31,170,34);
        inner = Caption("—",186,31,170,34);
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
        roll = new NumericUpDown {AccessibleName="Roll (degrees)",Location=new Point(115,232),
            Width=110,Minimum=-360,Maximum=360,Increment=15,DecimalPlaces=2};
        Controls.Add(size);
        Controls.Add(roll);
        rotate = ActionButton("+90°",(_,_)=>roll.Value=(roll.Value+90)%360);
        primary = ActionButton("",(_,_)=>Advance());
        primary.BackColor = Accent;
        primary.ForeColor = Color.White;
        primary.FlatStyle = FlatStyle.Flat;
        secondary = ActionButton("",(_,_)=>{
            if (step==Step.Start) FlipRequested?.Invoke();
            else if (step==Step.Next) ShowStep(Step.Bend);
            else ShowStep(Continuing ? Step.Next : Step.Start);
        });
        finish = ActionButton("Finish",(_,_)=>Close());
        angle.TextChanged += (_,_)=>UpdateBend();
        size.TextChanged += (_,_)=>UpdateBend();
        roll.ValueChanged += (_,_)=>UpdateBend();
        AcceptButton = primary;
        KeyDown += (_,e)=> { if (e.KeyCode==Keys.Escape) { e.SuppressKeyPress=true; Close(); } };
        ResetPreview("Select a circular edge on a flat, hollow end.");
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
        bool choice = step==Step.Next, bend = step==Step.Bend, straight = step==Step.Straight;
        int ScalePx(int n) => (int)Math.Round(n*DeviceDpi/96.0);
        int row = ScalePx(bend ? 273 : 116);
        ClientSize = new Size(ScalePx(360),row+ScalePx(52));
        if (Visible)
        {
            var area = Screen.FromControl(this).WorkingArea;
            Top = Math.Max(area.Top,Math.Min(Top,area.Bottom-Height));
        }
        primary.SetBounds(ScalePx(choice?228:155),row,ScalePx(choice?116:189),ScalePx(37));
        secondary.SetBounds(ScalePx(choice?104:16),row,ScalePx(choice?116:130),ScalePx(37));
        finish.SetBounds(ScalePx(16),row,ScalePx(80),ScalePx(37));
        rotate.SetBounds(ScalePx(235),ScalePx(229),ScalePx(109),ScalePx(32));
        finish.Visible = choice;
        angleLabel.Visible = angle.Visible = shortRadius.Visible = longRadius.Visible = bend;
        foreach (var button in angleButtons) button.Visible = bend;
        dimension.Top = ScalePx(bend ? 155 : 76);
        size.Top = ScalePx(bend ? 152 : 73);
        rollLabel.Visible = roll.Visible = rotate.Visible = bend;
        dimension.Visible = size.Visible = straight || bend;
        message.Visible = !straight && !bend;
        Text = "Routing — "+(choice ? "Free end" : bend ? "Elbow" : straight ? "Straight spool" : "Start point");
        primary.Text = choice ? "Add spool" : bend ? "Create elbow" : straight ? "Create spool" : "Confirm direction";
        secondary.Text = choice ? "Add elbow" : step==Step.Start ? "Flip direction" : "Back";
        primary.Enabled = port?.CanCreate == true;
        secondary.Enabled = port!=null;
        dimension.ForeColor = Ink;
        dimension.Text = bend ? "Centerline radius (mm)" : "Length (mm)";
        size.AccessibleName = bend ? "Centerline radius (mm)" : "Spool length (mm)";
        if (bend || straight)
        {
            size.Text = bend ? lastRadius : lastLength;
            if (bend)
            {
                if (size.Text.Length==0) SetRadius(1.5);
                angle.Text = lastAngle;
                roll.Value = lastRoll;
            }
            var field = bend ? angle : size;
            field.Focus();
            field.SelectAll();
        }
        else primary.Focus();
        updating = false;
        if (bend) UpdateBend();
        else if (port!=null) PreviewChanged?.Invoke();
    }

    private void SetRadius(double factor)
    {
        if (port?.OD is double diameter)
            size.Text = (diameter*10*factor).ToString("0.#########",CultureInfo.CurrentCulture);
    }

    private static bool ReadPositive(TextBox box,out double number) =>
        double.TryParse(box.Text.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out number) && number>0 && !double.IsInfinity(number);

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
        primary.Enabled = angleOK && radiusOK;
        Preview = primary.Enabled ? Segment.Elbow(port,mm,degrees,(double)roll.Value) : null;
        PreviewChanged?.Invoke();
    }

    private void Advance()
    {
        if (port==null || !port.CanCreate) return;
        if (step==Step.Start || step==Step.Next) { ShowStep(Step.Straight); return; }
        if (step==Step.Bend)
        {
            if (Preview==null) return;
            lastAngle = angle.Text;
            lastRoll = roll.Value;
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
            port.Flipped ? "Flipped. Check clearance before placing." :
            legend.Length>0 ? legend : Continuing ? "Continue from the free end or finish the route." : "Check the arrow, then confirm.";
    }
}
