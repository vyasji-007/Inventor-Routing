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
        using var catalog=new ContentCatalog(app);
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

    internal static void Panel(Application app,AssemblyDocument doc,bool finishOnly=false)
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
            double radius=10*(seed.Ports[0].Center-seed.Ports[1].Center).Length/Math.Sqrt(2);
            Type(panel,"Centerline radius (mm)",radius.ToString("0.#######",System.Globalization.CultureInfo.InvariantCulture));
            Click(panel,"Create elbow");
            Find(panel,"Finish");
            Straight("210");
            Click(panel,"Finish");
            Program.WaitForFinish(panel,app);
            doc.Save();
            doc.Close(true);
            var saved=(AssemblyDocument)app.Documents.Open(parentFile,true);
            var route=(AssemblyComponentDefinition)saved.ComponentDefinition.Occurrences[2].Definition;
            Check(saved.Update2(false) && route.Constraints.Count==3 &&
                route.Constraints.Cast<AssemblyConstraint>().All(c=>c.HealthStatus==HealthStatusEnum.kUpToDateHealth),"Unhealthy route");
            var parts=route.Occurrences.Cast<ComponentOccurrence>().ToArray();
            Check(parts.Length==3 && parts.Count(o=>RouteInfo.Read(o,"Kind")=="Straight")==2 &&
                parts.Count(o=>RouteInfo.Read(o,"Family")==seed.FamilyId && RouteInfo.Read(o,"Row")==seed.RowId)==1,
                "Expected the original DIN member between both Straights");
            saved.Close(true);
            Console.WriteLine("PASS automatic DIN selection, Straight roll, Finish command release and reopen.");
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
        var watch=System.Diagnostics.Stopwatch.StartNew();
        string state="";
        while(watch.Elapsed.TotalSeconds<120)
        {
            state=string.Join(" | ",browser.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
                .Cast<AutomationElement>().Select(e=>e.Current.Name));
            if(state.Contains(" libraries") || state.Contains("Partial results")) break;
            Thread.Sleep(400);
        }
        Console.WriteLine("Catalog after "+watch.Elapsed+" "+state);
        Check(state.Contains(" libraries") && !state.Contains(" 0 libraries "),"Discovery failed.");
        void SelectFilter(string filter,string value)
        {
            var combo=browser.FindFirst(TreeScope.Children,new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ComboBox),
                new PropertyCondition(AutomationElement.NameProperty,filter)));
            var expand=(ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            expand.Expand();
            Thread.Sleep(300);
            var item=combo.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,value));
            Check(item!=null,"Unavailable "+filter+" "+value);
            ((SelectionItemPattern)item!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            if(expand.Current.ExpandCollapseState==ExpandCollapseState.Expanded) expand.Collapse();
            Thread.Sleep(300);
            var field=Find(browser,"Find family");
            for(int i=0;i<300 && !field.Current.IsEnabled;i++)Thread.Sleep(200);
            Check(field.Current.IsEnabled,"Family metadata unavailable");
            Console.WriteLine("Selected "+filter+" "+value+" at "+watch.Elapsed);
        }
        SelectFilter("Category","Structural Shapes:Round Tubes");
        Type(browser,"Find family","NF A 49-004");
        Click(browser,"Show sizes");
        Type(browser,"Find member","10.2 x 1.6;Steel");
        var tubeRows=Find(browser,"Member rows");
        var first=tubeRows.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
        ((SelectionItemPattern)first.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Click(browser,"Check ports");
        var parameters=Find(browser,"Routing — Custom member");
        Find(parameters,"Custom parameters");
        foreach(string caption in new[]{"Choose IPT file…","Cancel"})
        {
            var action=parameters.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,caption));
            Check(action!=null && !action.Current.IsOffscreen && parameters.Current.BoundingRectangle.Contains(action.Current.BoundingRectangle),
                "Missing or clipped custom action "+caption);
            if(caption=="Cancel") ((InvokePattern)action!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }
        Thread.Sleep(500);
        Check(def.Occurrences.Count==1,"Parameter cancellation changed the assembly.");
        SelectFilter("Category","Tube & Pipe:Fittings:Elbows");
        SelectFilter("Library",family.Library);
        SelectFilter("Organization",family.Organization);
        Type(browser,"Find family",name);
        Click(browser,"Show sizes");
        Type(browser,"Find member","#1 ");
        var list=Find(browser,"Member rows");
        var row=list.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
        ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Click(browser,"Check ports");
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
        Click(panel,"Back");
        Click(panel,"Finish");
        doc.Close(true);
        System.IO.File.Delete(parentFile);
        System.IO.File.Delete(Path.Combine(folder,"Route-001.iam"));
        if(!System.IO.Directory.EnumerateFileSystemEntries(folder).Any()) System.IO.Directory.Delete(folder);
        Console.WriteLine("PASS catalog browser, cancellation, size selection, roll, standard member and return to Custom/Fabricated.");
    }
}