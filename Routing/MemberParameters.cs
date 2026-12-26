using System;
using System.Drawing;
using System.Windows.Forms;

namespace Routing;

internal sealed class MemberParameters : Form
{
    internal MemberParameters(MemberInput[] fields,Expressions fx)
    {
        Text="Routing — Custom member";
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=MinimizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Segoe UI",10);
        ClientSize=new Size(540,320);
        MinimumSize=new Size(410,270);
        var grid=new DataGridView {
            Dock=DockStyle.Fill, AllowUserToAddRows=false, AllowUserToDeleteRows=false,
            AllowUserToResizeRows=false, RowHeadersVisible=false,
            AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
            AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            AccessibleName="Custom parameters",EditMode=DataGridViewEditMode.EditOnEnter
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn {
            HeaderText="Parameter and units",ReadOnly=true,FillWeight=65,
            DefaultCellStyle=new DataGridViewCellStyle {WrapMode=DataGridViewTriState.True},
            SortMode=DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn {
            HeaderText="Value",FillWeight=35,MaxInputLength=1024,
            SortMode=DataGridViewColumnSortMode.NotSortable });
        foreach(var field in fields) grid.Rows.Add(field.Label,field.Value);
        if(fields.Length>0) grid.CurrentCell=grid.Rows[0].Cells[1];
        var note=new Label {Dock=DockStyle.Bottom,Height=60,Padding=new Padding(8),UseMnemonic=false,
            Text="Check the values in the listed units. A new IPT will be saved before port inspection and kept even if placement is cancelled."};
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
        var cancel=new Button {Text="Cancel",AutoSize=true,DialogResult=DialogResult.Cancel};
        var save=new Button {Text="Choose IPT file…",AutoSize=true};
        var insert=new Button {Text="fx  Parameter",AutoSize=true};
        insert.Click+=(_,_)=>{
            if(grid.CurrentRow==null || !fields[grid.CurrentRow.Index].Numeric) return;
            grid.CurrentCell=grid.CurrentRow.Cells[1];
            grid.BeginEdit(true);
            if(grid.EditingControl is TextBox editor) fx.Pick(editor);
        };
        buttons.Controls.Add(insert);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        CancelButton=cancel;
        Controls.Add(grid);
        Controls.Add(note);
        Controls.Add(buttons);
        save.Click+=(_,_)=>{
            if(!grid.EndEdit()) return;
            for(int i=0;i<fields.Length;i++)
            {
                fields[i].Value=Convert.ToString(grid.Rows[i].Cells[1].Value) ?? "";
                try
                {
                    if(fields[i].Numeric)
                    {
                        if(!fx.Try(fields[i].Value,fields[i].Units,out var number))
                            throw new ArgumentException("Check the expression for "+fields[i].Label);
                        fields[i].Value=number.ToString("G15",System.Globalization.CultureInfo.CurrentCulture);
                    }
                    fields[i].CheckedValue();
                }
                catch(ArgumentException ex)
                {
                    note.ForeColor=Color.Firebrick;
                    note.Text=ex.Message;
                    grid.CurrentCell=grid.Rows[i].Cells[1];
                    grid.Focus();
                    return;
                }
            }
            DialogResult=DialogResult.OK;
        };
    }
}