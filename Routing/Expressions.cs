using System;
using System.Globalization;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Parameter=Inventor.Parameter;
using AssemblyDocument=Inventor.AssemblyDocument;
using UnitsTypeEnum=Inventor.UnitsTypeEnum;
using TextBox=System.Windows.Forms.TextBox;
using Button=System.Windows.Forms.Button;

namespace Routing;

internal sealed class Expressions
{
    private readonly AssemblyDocument document;
    internal Expressions(AssemblyDocument document) => this.document=document;

    // Evaluate only in Inventor's parameter engine. Convert cm/radians back to the field units.
    internal bool Try(string text,string units,out double value)
    {
        value=0;
        string input=text.Trim();
        if(input.StartsWith("=")) input=input.Substring(1).Trim();
        if(input.Length==0 || input.Length>512 || input.Any(char.IsControl)) return false;
        if(double.TryParse(input.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out value))
            return double.IsFinite(value);
        try
        {
            var parameters=document.ComponentDefinition.Parameters;
            if(input.All(c=>char.IsDigit(c) || "+-*/^()., ".Contains(c)))
            {
                value=(double)parameters.GetValueFromExpression(input,UnitsTypeEnum.kUnitlessUnits);
            }
            else if(string.IsNullOrWhiteSpace(units))
                value=(double)parameters.GetValueFromExpression(input,UnitsTypeEnum.kUnitlessUnits);
            else
            {
                var scale=(double)document.UnitsOfMeasure.GetValueFromExpression("1 "+units,units);
                value=(double)parameters.GetValueFromExpression(input,units)/scale;
            }
            return double.IsFinite(value);
        }
        catch(Exception) { value=0; return false; }
    }

    internal void Attach(TextBox field)
    {
        field.MaxLength=512;
        var menu=new ContextMenuStrip();
        menu.Items.Add("fx   Insert assembly parameter…   F2",null,(_,_)=>Pick(field));
        menu.Items.Add("Cut",null,(_,_)=>field.Cut());
        menu.Items.Add("Copy",null,(_,_)=>field.Copy());
        menu.Items.Add("Paste",null,(_,_)=>field.Paste());
        field.ContextMenuStrip=menu;
        field.Disposed+=(_,_)=>menu.Dispose();
        field.KeyDown+=(_,e)=>{
            if(e.KeyCode!=Keys.F2) return;
            e.SuppressKeyPress=true;
            Pick(field);
        };
    }

    internal void Pick(TextBox field)
    {
        try
        {
            var items=document.ComponentDefinition.Parameters.Cast<Parameter>()
                .Where(p=>p.Value is double || p.Value is int)
                .Select(p=>new { Name=p.Name, Display=p.Name+"     ·     "+p.Expression })
                .OrderBy(p=>p.Name).ToArray();
            using var form=new Form {Text="fx — Insert assembly parameter",StartPosition=FormStartPosition.CenterParent,
                ShowInTaskbar=false,Size=new Size(490,430),MinimumSize=new Size(350,260),Font=field.Font};
            var search=new TextBox {Dock=DockStyle.Top,PlaceholderText="Find a numeric parameter"};
            var list=new ListBox {Dock=DockStyle.Fill,DisplayMember="Display",HorizontalScrollbar=true,IntegralHeight=false};
            var insert=new Button {Text="Insert",Dock=DockStyle.Bottom,AutoSize=true,DialogResult=DialogResult.OK};
            void Filter()
            {
                list.DataSource=items.Where(p=>p.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
                insert.Enabled=list.Items.Count>0;
            }
            form.Controls.Add(list); form.Controls.Add(search); form.Controls.Add(insert);
            form.AcceptButton=insert;
            search.TextChanged+=(_,_)=>Filter();
            list.DoubleClick+=(_,_)=>insert.PerformClick();
            Filter();
            if(form.ShowDialog(field)!=DialogResult.OK || list.SelectedItem==null) return;
            var chosen=items.First(p=>ReferenceEquals(p,list.SelectedItem));
            field.SelectedText=chosen.Name;
            field.Focus();
        }
        catch(Exception ex) { MessageBox.Show(field,ex.Message,"Assembly parameters"); }
    }
}