using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Routing;

internal sealed class RibbonIcons : AxHost
{
    private RibbonIcons():base("") { }

    internal static Image? Thumbnail(object? native)
    {
        if(native==null) return null;
        using var image=GetPictureFromIPictureDisp(native);
        return image==null ? null : new Bitmap(image);
    }

    internal static object Make(string id,int size)
    {
        using var bitmap=new Bitmap(size,size);
        using(var g=Graphics.FromImage(bitmap))
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(Color.Magenta);
            g.ScaleTransform(size/32f,size/32f);
            using var pipe=new Pen(Color.FromArgb(27,92,148),8) {LineJoin=LineJoin.Round};
            using var light=new Pen(Color.LightSkyBlue,4) {LineJoin=LineJoin.Round};
            using var tool=new Pen(Color.DarkOrange,4);
            if(id is "UpdateCenter" or "CustomLibrary")
            {
                g.FillRectangle(Brushes.SteelBlue,3,6,26,23);
                g.FillRectangle(Brushes.SkyBlue,3,3,12,5);
                using var symbol=new Pen(Color.White,2.4f);
                if(id=="UpdateCenter")
                {
                    g.DrawArc(symbol,9,10,14,14,-20,285);
                    g.FillPolygon(Brushes.Orange,new[]{new Point(19,6),new Point(19,15),new Point(11,11)});
                }
                else
                {
                    g.DrawLine(symbol,16,11,16,24);
                    g.DrawLine(symbol,9,17,23,17);
                }
            }
            else
            {
            var line=new[]{new Point(2,21),new Point(15,21),new Point(15,9),new Point(26,9)};
            if(id=="Size" || id=="Inline" || id=="Edit") line=new[]{new Point(2,19),new Point(30,19)};
            g.DrawLines(pipe,line);
            g.DrawLines(light,line);
            switch(id)
            {
                case "Edit":
                    g.DrawLine(tool,11,24,28,4);
                    g.FillPolygon(Brushes.MidnightBlue,new[]{new Point(8,28),new Point(10,22),new Point(14,25)});
                    break;
                case "Size":
                    g.DrawLine(tool,16,5,16,28);
                    g.DrawLine(tool,9,5,23,5);
                    g.DrawLine(tool,9,28,23,28);
                    break;
                case "Inline":
                    g.DrawLine(tool,16,5,16,19);
                    g.DrawLine(tool,9,5,23,5);
                    g.FillPolygon(Brushes.Teal,new[]{new Point(6,10),new Point(26,28),new Point(26,10),new Point(6,28)});
                    break;
                default:
                    if(id=="Reroute") g.DrawLine(tool,15,21,29,28);
                    g.FillPolygon(Brushes.ForestGreen,new[]{new Point(21,1),new Point(31,9),new Point(21,17)});
                    break;
            }
            }
        }
        bitmap.MakeTransparent(Color.Magenta);
        return GetIPictureDispFromPicture(bitmap)!;
    }
}
