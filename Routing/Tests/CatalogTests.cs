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

    // Fixture paths are for the English stock libraries on the test workstation only.
    private static CatalogFamily Fixture(Application app,string path,string name)
    {
        var node=app.ContentCenter.TreeViewTopNode;
        foreach(string part in path.Split(':'))
            node=node.ChildNodes.Cast<ContentTreeViewNode>().Single(n=>n.DisplayName==part);
        return new CatalogFamily(node.Families.Cast<ContentFamily>().First(f=>f.DisplayName==name),path);
    }

    internal static void Custom(Application app,AssemblyDocument doc)
    {
        var catalog=new ContentCatalog(app);
        var folder=System.IO.Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Routing-"+Guid.NewGuid().ToString("N"))).FullName;
        var builder=new RouteBuilder(app);
        var asm=doc.ComponentDefinition;
        var files=new System.Collections.Generic.List<string>();
        CatalogMember Generate(string path,string family,string value)
        {
            var f=Fixture(app,path,family);
            Check(f.Matches(f.Library,path,f.Organization,f.Standard) && !f.Matches("missing",null,null,""),"Metadata filters");
            var rows=f.Members();
            Check(ReferenceEquals(rows,f.Members()),"Row cache missed.");
            var row=rows.First();
            var fields=MemberInput.For(row.Row);
            var input=fields.Single();
            input.Value="invalid";
            try { input.CheckedValue(); throw new Exception("Accepted invalid input"); } catch(ArgumentException) {}
            input.Value=value;
            string file=RouteBuilder.NextPath(folder,"Custom");
            var item=catalog.Inspect(row,file,fields);
            files.Add(file);
            try { catalog.Inspect(row,file,fields); throw new Exception("Overwrite accepted"); } catch(System.IO.IOException) {}
            Console.WriteLine($"{family}, {input.Key}={value}, "+string.Join(" / ",item.Ports));
            return item;
        }
        var tube=Generate("Structural Shapes:Round Tubes","NF A 49-004","175");
        Check(tube.Ports.Count==2 && tube.Ports.All(p=>p.FromGeometry),"Expected two geometric ends.");
        Check(Math.Abs((tube.Ports[1].Center-tube.Ports[0].Center).Length-17.5)<1e-5,"Custom length ignored.");
        var pipe=Generate("Tube & Pipe:Conduits:Pipes","Pipe GOST 9941-81","175");
        var bend=Generate("Tube & Pipe:Fittings:Elbows:Custom Elbows","ASME B16.9 Short Radius 90 Deg Elbow - Custom Angle","60");
        Check(Math.Abs(bend.Ports[0].Normal.Dot(bend.Ports[1].Normal)+0.5)<1e-5,"Custom bend angle ignored.");
        foreach(var item in new[]{tube,pipe,bend})
        {
            var occ=asm.Occurrences.Add(item.FileName,app.TransientGeometry.CreateMatrix());
            occ.Grounded=true;
            var seed=occ.SurfaceBodies[1].Edges.Cast<Edge>().Where(e=>e.Geometry is Circle)
                .Select(e=>Connection.Read(e,true)).First(c=>c.CanCreate && (c.Center-item.Ports[0].Center).Length<1e-5);
            var plan=new CatalogPlacement(seed,item,item.Ports[0],item.Ports[1],37);
            var next=builder.PlaceCatalog(doc,plan);
            Check((next.Center-plan.End).Length<1e-5,"Wrong custom outlet.");
        }
        var saved=Path.Combine(folder,"Check.iam");
        doc.SaveAs(saved,false);
        doc.Close(true);
        doc=(AssemblyDocument)app.Documents.Open(saved,false);
        Check(doc.Update2(false) && doc.ComponentDefinition.Constraints.Cast<AssemblyConstraint>().All(c=>c.HealthStatus==HealthStatusEnum.kUpToDateHealth),"Reopened custom constraints.");
        doc.Close(true);
        System.IO.File.Delete(saved);
        foreach(var file in files) System.IO.File.Delete(file);
        if(!System.IO.Directory.EnumerateFileSystemEntries(folder).Any()) System.IO.Directory.Delete(folder);
        Console.WriteLine("PASS custom parameters, geometry fallback, placement, save/reopen, no overwrite.");
    }

    internal static void Run(Application app,AssemblyDocument doc)
    {
        var catalog=new ContentCatalog(app);
        CatalogMember Load(string name,string category)
        {
            var family=Fixture(app,"Tube & Pipe:Fittings:"+category,name);
            var row=family.Members().First();
            Console.WriteLine(family.Name+" "+row);
            var member=catalog.Inspect(row);
            Console.WriteLine(string.Join(" / ",member.Ports));
            return member;
        }
        var elbow=Load("DIN 2605 90 Deg Elbow Type 5","Elbows");
        var tee=Load("DIN 2615-1 Tee","Tees");
        var reducer=Load("DIN 2616 Concentric Reducer (K)","Reducers");
        var flange=Load("DIN 2633 Welding Neck Flange Type C Series 1 (ISO) - PN 16","Flanges");

        var asme=Load("ASME B16.5 Flanged Elbow - Class 600","Elbows");
        var iso=Load("ISO 2531 Double-flanged duckfoot 90º (1/4) bends - PN 10","Elbows");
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
        var mismatch=new CatalogPlacement(end,flange,flange.Ports[0],flange.Ports[1],0);
        Check(!mismatch.Inlet.Fits(end),"Expected mismatched preview.");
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

    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? windowClass,string name);
    internal static AutomationElement Picker(AutomationElement frame,string kind)
    {
        var title="Routing — "+kind+" library";
        for(int i=0;i<360;i++)
        {
            var handle=FindWindow(null,title);
            if(handle!=IntPtr.Zero)
            {
                var box=AutomationElement.FromHandle(handle);
                if(box.Current.ProcessId==frame.Current.ProcessId)return box;
            }
            Thread.Sleep(250);
        }
        throw new Exception("No "+title);
    }

    internal static void Push(AutomationElement box,string text)
    {
        var action=box.FindFirst(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty,text)));
        Check(action!=null && action.Current.IsEnabled,"Unavailable "+text+" in "+string.Join(" | ",
            box.FindAll(TreeScope.Descendants,Condition.TrueCondition).Cast<AutomationElement>().Select(c=>c.Current.Name).Take(35)));
        ((InvokePattern)action!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(600);
    }

    internal static void Panel(Application app,AssemblyDocument doc,bool finishOnly=false,bool negative=false)
    {
        var catalog=new ContentCatalog(app);
        var folder=System.IO.Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Routing-"+Guid.NewGuid().ToString("N"))).FullName;
        var parentFile=Path.Combine(folder,"Parent.iam");
        doc.SaveAs(parentFile,false);
        const string name="DIN 2605 90 Deg Elbow Type 5";
        var family=Fixture(app,"Tube & Pipe:Fittings:Elbows",name);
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
        if(finishOnly)
        {
            var reducerFamily=Fixture(app,"Tube & Pipe:Fittings:Reducers","DIN 2616 Concentric Reducer (K)");
            var reducer=catalog.Inspect(reducerFamily.Members().First());
            var elbowPort=seed.Ports.OrderBy(p=>p.OD).First();
            var reducerIn=reducer.Ports.First(p=>Connection.MatchingOD(p.OD,elbowPort.OD));
            var reducerOut=reducer.Ports.Single(p=>p!=reducerIn);
            double reducerLength=(reducerOut.Center-reducerIn.Center).Length*10;
            Click(panel,"Confirm direction");
            void Straight(string length)
            {
                Click(panel,"Straight");
                Type(panel,"Straight length (mm)",length);
                Click(panel,"Create Straight");
                Find(panel,"Finish");
            }
            Straight("125");
            Click(panel,"Elbow");
            Push(Picker(frame,"Elbow"),"Fabricated");
            double radius=10*(seed.Ports[0].Center-seed.Ports[1].Center).Length/Math.Sqrt(2);
            if(negative) radius+=7;
            Type(panel,"Centerline radius (mm)",radius.ToString("0.#######",System.Globalization.CultureInfo.InvariantCulture));
            Click(panel,"Create elbow");
            Find(panel,"Finish");
            Straight("210");
            Click(panel,"Reducer");
            Push(Picker(frame,"Reducer"),"Fabricated");
            Click(panel,"Concentric");
            Type(panel,"Axial length (mm)",reducerLength.ToString("0.#######",System.Globalization.CultureInfo.InvariantCulture));
            Type(panel,"Outlet OD (mm)",(reducerOut.OD*10).ToString("0.#######",System.Globalization.CultureInfo.InvariantCulture));
            Type(panel,"Outlet ID (mm)",(reducerOut.ID*10).ToString("0.#######",System.Globalization.CultureInfo.InvariantCulture));
            Click(panel,"Create reducer");
            Find(panel,"Finish");
            Straight("150");
            Click(panel,"Finish");
            Program.WaitForFinish(panel,app);
            var reviewHandle=FindWindow(null,"Routing — Review fittings");
            if(reviewHandle!=IntPtr.Zero)
            {
                Check(negative,"Unexpected replacement failure");
                var review=AutomationElement.FromHandle(reviewHandle);
                foreach(AutomationElement child in review.FindAll(TreeScope.Descendants,Condition.TrueCondition))
                    Console.WriteLine("Review "+child.Current.Name);
                Push(review,"Close");
            }
            else Check(!negative,"Expected a review for the unmatched elbow.");
            doc.Save();
            doc.Close(true);
            var saved=(AssemblyDocument)app.Documents.Open(parentFile,true);
            var route=(AssemblyComponentDefinition)saved.ComponentDefinition.Occurrences[2].Definition;
            Check(saved.Update2(false) &&
                route.Constraints.Cast<AssemblyConstraint>().All(c=>c.HealthStatus==HealthStatusEnum.kUpToDateHealth),"Unhealthy route");
            var parts=route.Occurrences.Cast<ComponentOccurrence>().ToArray();
            foreach(var part in parts)
                Console.WriteLine(part.Name+" | "+RouteInfo.Read(part,"Kind")+" | "+((Document)part.Definition.Document).FullFileName);
            Check(parts.Length==5 && parts.Count(o=>RouteInfo.Read(o,"Kind")=="Straight")==3 &&
                parts.Count(o=>RouteInfo.Read(o,"Kind")=="Content" && ((PartComponentDefinition)o.Definition).IsContentMember)==(negative?1:2),
                "Expected two Content Center fittings and three Straights");
            saved.Close(true);
            Console.WriteLine(negative
                ? "PASS Unmatched elbow retained with review. Reducer is a Content Center member after reopen."
                : "PASS Straight, Elbow, Straight, Reducer, Straight. Both fittings are Content Center members after reopen.");
            return;
        }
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
        foreach(string option in new[]{"Straight","Reducer","Elbow","Tee","Flange","Undo"}) Find(panel,option);
        Check(!Find(panel,"Undo").Current.IsEnabled,"Undo before placement");
        foreach(string kind in new[]{"Reducer","Tee","Flange"})
        {
            Click(panel,kind);
            var box=Picker(frame,kind);
            var values=box.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ComboBox));
            Check(values.Count==3,"Missing filters for "+kind);
            Check(box.FindFirst(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                new PropertyCondition(AutomationElement.NameProperty,"Select")))?.Current.IsEnabled==true,"No available sizes for "+kind);
            Console.WriteLine(kind+" "+string.Join(" | ",box.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text)).Cast<AutomationElement>().Select(o=>o.Current.Name)));
            Push(box,"Back");
        }
        Click(panel,"Elbow");
        var picker=Picker(frame,"Elbow");
        void Select(string label,string value)
        {
            var combo=picker.FindFirst(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ComboBox),
                new PropertyCondition(AutomationElement.NameProperty,label)));
            var expand=(ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            expand.Expand();
            Thread.Sleep(300);
            var entry=combo.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,value));
            Check(entry!=null,"Missing "+value+" in "+label);
            ((SelectionItemPattern)entry!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            if(expand.Current.ExpandCollapseState==ExpandCollapseState.Expanded)expand.Collapse();
            Thread.Sleep(650);
        }
        Select("Standard",family.Standard);
        Select("Family",name+"   ·   "+family.Library);
        Console.WriteLine(string.Join(" | ",picker.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text)).Cast<AutomationElement>().Select(o=>o.Current.Name)));
        Check(picker.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"Content Center thumbnail"))!=null,
            "DIN thumbnail unavailable");
        Push(picker,"Select");
        Find(panel,"Place fitting");
        Check(panel.Current.BoundingRectangle.Width==panelWidth,"Width reset on fitting selection.");
        foreach(var label in new[]{"Inlet","Continue from","Roll (degrees)","Place fitting"})
        {
            var field=Find(panel,label).Current;
            Check(!field.IsOffscreen && panel.Current.BoundingRectangle.Contains(field.BoundingRectangle),label+" clipped.");
        }
        Click(panel,"+90°");
        Click(panel,"Place fitting");
        Find(panel,"Finish");
        Check(def.Occurrences.Count==2,"Missing route.");
        var routed=((AssemblyComponentDefinition)def.Occurrences[2].Definition).Occurrences[1];
        Check(((PartComponentDefinition)routed.Definition).IsContentMember &&
            RouteInfo.Read(routed,"Family")==family.Family.ContentIdentifier,"Missing Content Center family.");
        Click(panel,"Straight");
        var length=Find(panel,"Straight length (mm)").Current.BoundingRectangle;
        Enlarge(panel);
        Check(Find(panel,"Straight length (mm)").Current.BoundingRectangle.Width>length.Width,"Length field did not expand.");
        Type(panel,"Straight length (mm)","155");
        Click(panel,"Create Straight");
        Find(panel,"Finish");
        var routeDef=(AssemblyComponentDefinition)def.Occurrences[2].Definition;
        Check(routeDef.Occurrences.Count==2,"Straight not placed");
        Click(panel,"Undo");
        Check(routeDef.Occurrences.Count==1 && doc.Update2(false),"Undo did not restore previous end");
        Click(panel,"Undo");
        Find(panel,"Confirm direction");
        Check(def.Occurrences.Count==1 && doc.Update2(false),"First placement undo failed");
        Click(panel,"Confirm direction");
        Click(panel,"Straight");
        Type(panel,"Straight length (mm)","210");
        Click(panel,"Create Straight");
        Find(panel,"Finish");
        Click(panel,"Finish");
        Program.WaitForFinish(panel,app);
        doc.Save();doc.Close(true);
        var reopened=(AssemblyDocument)app.Documents.Open(parentFile,true);
        Check(reopened.Update2(false) && reopened.ComponentDefinition.Occurrences.Count==2,"Failed to reopen after undo");
        reopened.Close(true);
        Console.WriteLine("PASS fitting filters, size selection, roll, DIN member, Undo twice and resume.");
    }
}
