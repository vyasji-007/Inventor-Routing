using System;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Inventor;
using Path=System.IO.Path;

namespace Routing;

internal static class CatalogTests
{
    private static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidOperationException(message);
    }

    internal static void Run(Application app,AssemblyDocument doc)
    {
        var catalog=new ContentCatalog(app);
        CatalogMember Load(string name,string category)
        {
            var node=catalog.Categories.First(n=>n.InternalName==category);
            var family=catalog.Families(node).Single(f=>f.Name==name);
            var row=family.Members().First();
            Console.WriteLine(family.Name+" "+row);
            var member=catalog.Inspect(row);
            Console.WriteLine(string.Join(" / ",member.Ports));
            return member;
        }
        var elbow=Load("DIN 2605 90 Deg Elbow Type 5",ContentCatalog.Elbows);
        var tee=Load("DIN 2615-1 Tee",ContentCatalog.Tees);
        var reducer=Load("DIN 2616 Concentric Reducer (K)",ContentCatalog.Reducers);
        var flange=Load("DIN 2633 Welding Neck Flange Type C Series 1 (ISO) - PN 16",ContentCatalog.Flanges);

        var asme=Load("ASME B16.5 Flanged Elbow - Class 600",ContentCatalog.Elbows);
        var iso=Load("ISO 2531 Double-flanged duckfoot 90º (1/4) bends - PN 10",ContentCatalog.Elbows);
        var builder=new RouteBuilder(app);
        Check(tee.Ports.Count==3 && elbow.Ports.Count==2 && reducer.Ports.Count==2,"Unexpected connection count.");
        var asm=doc.ComponentDefinition;
        Connection Seed(CatalogMember member,int index)
        {
            var xform=app.TransientGeometry.CreateMatrix();
            xform.SetTranslation(app.TransientGeometry.CreateVector(15,20,30));
            var seed=asm.Occurrences.Add(member.FileName,xform);
            seed.Grounded=true;
            var inlet=member.Ports[index];
            return seed.SurfaceBodies[1].Edges.Cast<Edge>().Where(e=>e.Geometry is Circle)
                .Select(e=>Connection.Read(e,true)).First(p=>p.CanCreate &&
                    (p.Center-inlet.Center-new XYZ(15,20,30)).Length<1e-5 && Math.Abs(p.SelectedDiameter-inlet.OD)<1e-5);
        }
        Connection Add(Connection source,CatalogMember part,int enter,int leave,double roll)
        {
            var plan=new CatalogPlacement(source,part,part.Ports[enter],part.Ports[leave],roll);
            Console.WriteLine($"Place {Path.GetFileName(part.FileName)}, {enter+1} to {leave+1} at {roll}°");
            var next=builder.PlaceCatalog(doc,plan);
            Check((next.Center-plan.End).Length<1e-5 && (next.Direction-plan.Direction).Length<1e-5,"Outlet mismatch.");
            return next;
        }
        string folder=System.IO.Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Catalog-"+Guid.NewGuid().ToString("N"))).FullName;
        string file=Path.Combine(folder,"Catalog.iam");
        var end=Seed(elbow,1);
        try
        {
            var mismatch=new CatalogPlacement(end,flange,flange.Ports[0],flange.Ports[1],0);
            throw new Exception("Diameter mismatch was accepted.");
        }
        catch(InvalidOperationException) { }
        Check(asm.Occurrences.Count==1,"Mismatch changed the assembly.");
        end=Add(end,elbow,0,1,90);
        end=Add(end,tee,0,2,37);
        end=Add(end,tee,1,0,90);
        end=Add(end,reducer,1,0,0);
        end=Add(end,reducer,0,1,180);
        Console.WriteLine("PASS DIN elbow, tee branch, through run and both reducer directions.");
        foreach(var item in new[]{flange,asme,iso})
        {
            var source=Seed(item,0);
            Add(source,item,0,1,45);
        }
        var path=RouteBuilder.NextPath(folder,"Straight");
        var custom=builder.Create(doc,Segment.Straight(end,125),path);
        Add(custom,elbow,1,0,23);
        int count=asm.Occurrences.Count;
        doc.SaveAs(file,false);
        doc.Close(true);
        var saved=(AssemblyDocument)app.Documents.Open(file,false);
        var def=saved.ComponentDefinition;
        Check(saved.Update2(false) && def.Occurrences.Count==count,"Failed to reopen mixed route.");
        Check(def.Occurrences.Cast<ComponentOccurrence>().Count(o=>((PartComponentDefinition)o.Definition).IsContentMember)==count-1,
            "Content Center membership was lost.");
        Check(def.Constraints.Cast<AssemblyConstraint>().All(c=>c.HealthStatus==HealthStatusEnum.kUpToDateHealth),
            "Reopened connection constraints are not healthy.");
        Console.WriteLine($"PASS {count-1} standard occurrences, one custom Straight, save, reopen, membership, and constraints.");
        saved.Close(true);
        System.IO.File.Delete(file);
        System.IO.File.Delete(path);
        if(!System.IO.Directory.EnumerateFileSystemEntries(folder).Any()) System.IO.Directory.Delete(folder);
    }

    internal static void Panel(Application app,AssemblyDocument doc)
    {
        var catalog=new ContentCatalog(app);
        const string name="DIN 2605 90 Deg Elbow Type 5";
        var family=catalog.Families(catalog.Categories.First(c=>c.InternalName==ContentCatalog.Elbows)).Single(f=>f.Name==name);
        var seed=catalog.Inspect(family.Members().First());
        var def=doc.ComponentDefinition;
        var occ=def.Occurrences.Add(seed.FileName,app.TransientGeometry.CreateMatrix());
        occ.Grounded=true;
        doc.Update2(false);
        var camera=app.ActiveView.Camera;
        camera.ViewOrientationType=ViewOrientationTypeEnum.kIsoTopRightViewOrientation;
        camera.Fit(); camera.ApplyWithoutTransition();
        var edge=occ.SurfaceBodies[1].Edges.Cast<Edge>().First(e=>e.Geometry is Circle c &&
            (new XYZ(c.Center)-seed.Ports[1].Center).Length<1e-5);
        var frame=AutomationElement.FromHandle(new IntPtr(app.MainFrameHWND));
        AutomationElement Find(AutomationElement parent,string label)
        {
            for(int i=0;i<80;i++)
            {
                var result=parent.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,label));
                if(result!=null) return result;
                Thread.Sleep(200);
            }
            throw new Exception("Missing "+label+" among "+string.Join(" | ",parent.FindAll(TreeScope.Children,Condition.TrueCondition)
                .Cast<AutomationElement>().Select(e=>e.Current.Name)));
        }
        void Click(AutomationElement window,string label)
        {
            Console.WriteLine("Click "+label);
            var button=Find(window,label);
            Check(button.Current.IsEnabled,label+" is disabled");
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(450);
        }
        void Type(AutomationElement window,string label,string value)
        {
            var field=Find(window,label);
            ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue(value);
            Thread.Sleep(300);
        }
        doc.SelectSet.Select(edge);
        app.CommandManager.ControlDefinitions["Routing.Start"].Execute();
        var panel=Find(frame,"Routing — Start point");
        void Enlarge(AutomationElement window)
        {
            var bounds=window.Current.BoundingRectangle;
            var transform=(TransformPattern)window.GetCurrentPattern(TransformPattern.Pattern);
            Check(transform.Current.CanResize,"Window is fixed.");
            if(transform.Current.CanMove)
                transform.Move(Math.Max(0,bounds.X-120),Math.Max(0,bounds.Y-60));
            transform.Resize(bounds.Width+120,bounds.Height+60);
            Thread.Sleep(400);
            var resized=window.Current.BoundingRectangle;
            Check(resized.Width>bounds.Width && resized.Height>bounds.Height,"Resize failed.");
            Console.WriteLine($"Resized {window.Current.Name} from {bounds} to {resized}");
        }
        var before=Find(panel,"Confirm direction").Current.BoundingRectangle;
        Enlarge(panel);
        var panelWidth=panel.Current.BoundingRectangle.Width;
        Check(Find(panel,"Confirm direction").Current.BoundingRectangle.Width>before.Width,"Button did not expand.");
        Click(panel,"Confirm direction");
        Check(panel.Current.BoundingRectangle.Width==panelWidth,"Width reset after direction confirmation.");
        Find(panel,"Custom/Fabricated");
        Click(panel,"Content Center");
        var browser=Find(frame,"Routing — Content Center");
        var searchWidth=Find(browser,"Find family").Current.BoundingRectangle.Width;
        var rowsHeight=Find(browser,"Member rows").Current.BoundingRectangle.Height;
        Enlarge(browser);
        Check(Find(browser,"Find family").Current.BoundingRectangle.Width>searchWidth,"Filter did not expand.");
        Check(Find(browser,"Member rows").Current.BoundingRectangle.Height>rowsHeight,"Rows did not expand.");
        Click(browser,"Cancel");
        Check(def.Occurrences.Count==1,"Cancel changed the assembly.");
        Click(panel,"Content Center");
        browser=Find(frame,"Routing — Content Center");
        Type(browser,"Find family",name);
        Click(browser,"Show sizes");
        Type(browser,"Find member","#1 ");
        var list=Find(browser,"Member rows");
        var row=list.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
        ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Click(browser,"Check ports");
        Check(panel.Current.BoundingRectangle.Width==panelWidth,"Width reset on fitting selection.");
        foreach(var label in new[]{"Matching inlet","Continue from","Roll (degrees)","Place fitting"})
        {
            var field=Find(panel,label).Current;
            Check(!field.IsOffscreen && panel.Current.BoundingRectangle.Contains(field.BoundingRectangle),label+" clipped.");
        }
        Click(panel,"+90°");
        Click(panel,"Place fitting");
        Find(panel,"Finish");
        Check(def.Occurrences.Count==2 && ((PartComponentDefinition)def.Occurrences[2].Definition).IsContentMember,"Not a standard member.");
        Click(panel,"Straight");
        var length=Find(panel,"Straight length (mm)").Current.BoundingRectangle;
        Enlarge(panel);
        Check(Find(panel,"Straight length (mm)").Current.BoundingRectangle.Width>length.Width,"Length field did not expand.");
        Click(panel,"Back");
        Click(panel,"Finish");
        doc.Close(true);
        Console.WriteLine("PASS catalog browser, cancellation, size selection, roll, standard member and return to Custom/Fabricated.");
    }
}
