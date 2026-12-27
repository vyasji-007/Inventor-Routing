using System;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Inventor;
using Path=System.IO.Path;

namespace Routing;

internal static class Program
{
    static void Check(bool valid,string problem)
    {
        if (!valid) throw new InvalidOperationException(problem);
    }
    static bool Near(double a,double b) => Math.Abs(a-b)<1e-6;

    internal static void WaitForFinish(AutomationElement panel,Application app)
    {
        for(int i=0;i<600;i++)
        {
            bool closed;
            try { closed=panel.Current.NativeWindowHandle==0; }
            catch(ElementNotAvailableException) { closed=true; }
            if(closed && app.CommandManager.ActiveCommand!="Routing.Start") return;
            Thread.Sleep(200);
        }
        throw new TimeoutException("Routing did not release the command after Finish.");
    }

    [STAThread] static int Main(string[] args)
    {
        if(args.Contains("--offline"))
        {
            FinishTests.Run();
            var chain=Enumerable.Range(1,9).Select(i=>(i.ToString(),(i+1).ToString())).Reverse();
            Check(RouteInfo.Tail("6",chain).SequenceEqual(new[]{"7","8","9","10"}),"Incorrect tail.");
            foreach(var invalid in new[]{chain.Concat(new[]{("5","11")}),chain.Concat(new[]{("10","1")}),chain.Where(p=>p.Item1!="4")})
            {
                try { RouteInfo.Tail("6",invalid); }
                catch(InvalidOperationException) { continue; }
                throw new Exception("Ambiguous route accepted.");
            }
            Console.WriteLine("PASS keep 1–6 and replace 7–10. Branch, cycle and disconnected route rejected.");
            var valve=new CatalogPort(default,default,4.24,3.72,0,1);
            var large=new CatalogPort(default,default,4.24,3.60,0,1);
            var small=new CatalogPort(default,default,2.13,1.81,0,2);
            Check(large.FitsOD(valve.OD) && valve.FitsOD(large.OD),"Different wall thickness blocked an OD match.");
            Check(!small.FitsOD(valve.OD) && !large.FitsOD(4.25),"Different ODs accepted.");
            Check(!Connection.MatchingOD(0,0) && !Connection.MatchingOD(double.NaN,4.24),"Invalid OD accepted.");
            Console.WriteLine("PASS 42.4 mm valve to 42.4 mm reducer with different IDs. Detected 21.3 mm mismatch.");
            string root=System.IO.Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Routing-"+Guid.NewGuid().ToString("N"))).FullName;
            string first=Path.Combine(root,"Route-001.iam");
            try
            {
                var key=CatalogIndex.Key("Project","Folder","Vault A");
                Check(key!=CatalogIndex.Key("Project","Folder","Vault B"),"Project cache collision");
                Console.WriteLine("PASS Content Center project separation.");
                Check(RouteRun.FileName(root,"  ")==first,"Default name");
                System.IO.Directory.CreateDirectory(first);
                Check(RouteRun.FileName(root,"")==Path.Combine(root,"Route-002.iam"),"Default name collision");
                Check(RouteRun.FileName(root," Supply 01.IAM ")==Path.Combine(root,"Supply 01.iam"),"Custom name");
                foreach(var name in new[]{"..","../escape","bad:part","LPT1","CON.iam",".iam","bad."})
                {
                    try { RouteRun.FileName(root,name); throw new Exception("Accepted "+name); }
                    catch(ArgumentException) {}
                }
                foreach(var unsafePath in new[]{@"C:\..\x.ipt",@"C:\a.ipt:other.ipt",@"\\?\C:\file.ipt",
                    @"C:\folder\NUL.ipt",@"\\.\pipe\x.ipt",@"C:foo.ipt",@"C:\a.exe","a.ipt"})
                {
                    try { CadPath.Check(unsafePath,".ipt"); throw new Exception("Unsafe path accepted"); }
                    catch(ArgumentException) {}
                    catch(System.IO.IOException) {}
                }
                CadPath.Check(@"\\server\projects\Engineering\Valve A.ipt",".ipt");
                CadPath.Check(@"D:\Werk\Überlauf 01.iam",".iam");
                CadPath.NewFile(Path.Combine(root,"New.iam"),".iam");
                try { CadPath.NewFile(first,".iam"); throw new Exception("Overwrite accepted"); }
                catch(System.IO.IOException) {}
                Console.WriteLine("PASS route filenames, collisions, UNC shares, Unicode and unsafe paths.");
            }
            finally
            {
                if(System.IO.Directory.Exists(first)) System.IO.Directory.Delete(first);
                System.IO.Directory.Delete(root);
            }
            return 0;
        }
        var app=(Application)Activator.CreateInstance(Type.GetTypeFromProgID("Inventor.Application"));
        if (app.Visible || app.Documents.Count != 0 || app.SoftwareVersion.DisplayVersion != "2026")
            throw new Exception("Requires an isolated empty Inventor 2026 instance.");
        try
        {
            app.SilentOperation=true;
            bool checkStartup=args.Contains("--startup");
            bool reducers=args.Contains("--reducers");
            bool ui=args.Contains("--library") || args.Contains("--ui") || checkStartup || reducers || args.Contains("--catalog-ui") || args.Contains("--finish-ui") || args.Contains("--finish-negative");
            if(checkStartup) app.SilentOperation=false;
            if (ui) app.Visible=true;
            var doc=(AssemblyDocument)app.Documents.Add(DocumentTypeEnum.kAssemblyDocumentObject,
                app.FileManager.GetTemplateFile(DocumentTypeEnum.kAssemblyDocumentObject),ui);
            if(args.Contains("--library"))
            {
                var watch=System.Diagnostics.Stopwatch.StartNew();
                string root=Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),"InventorRouting","Library-v1");
                var start=DateTime.UtcNow;
                app.CommandManager.ControlDefinitions["Routing.UpdateCenter"].Execute();
                Thread.Sleep(1000);
                Console.WriteLine(app.StatusBarText+" "+watch.Elapsed);
                Check(System.IO.Directory.Exists(root) && System.IO.Directory.EnumerateFiles(root,"Families.json",System.IO.SearchOption.AllDirectories)
                    .Any(p=>System.IO.File.GetLastWriteTimeUtc(p)>=start && new System.IO.FileInfo(p).Length>100),"No successful update");
                doc.Close(true);
                return 0;
            }
            if(args.Contains("--finish-negative")) { CatalogTests.Panel(app,doc,true,true); return 0; }
            if(args.Contains("--finish-ui")) { CatalogTests.Panel(app,doc,true); return 0; }
            if(args.Contains("--catalog-ui")) { CatalogTests.Panel(app,doc); return 0; }
            if(args.Contains("--custom")) { CatalogTests.Custom(app,doc); return 0; }
            if(args.Contains("--catalog")) { CatalogTests.Run(app,doc); return 0; }
            var tg=app.TransientGeometry;
            var transform=tg.CreateMatrix();
            transform.SetToRotation(Math.PI/2,tg.CreateVector(0,1,0),tg.CreatePoint());
            transform.SetTranslation(tg.CreateVector(12,23,34));
            var occ=doc.ComponentDefinition.Occurrences.Add(
                Path.GetFullPath(@"Inventor Samples\Hydraulic Rod Gland.ipt"),transform);
            Check(doc.Update2(false),"Assembly update failed.");
            var circles=occ.SurfaceBodies[1].Edges.Cast<Edge>().Where(e=>e.GeometryType==CurveTypeEnum.kCircleCurve)
                .Select(e=>(edge:e,port:Connection.Read(e))).ToList();
            var top=circles.Where(t=>Near(t.port.Center.X,15)).ToList();
            var bottom=circles.Where(t=>Near(t.port.Center.X,9.8)).ToList();
            Check(top.Count==2 && bottom.Count==2,"Expected two pairs of circular rims.");
            foreach(var item in top.Concat(bottom))
            {
                var r=item.port;
                bool positive=Near(r.Center.X,15);
                Check(Near(r.Center.Y,23) && Near(r.Center.Z,34),"Center mismatch.");
                Check(Near(r.OD??0,positive?6.2:7.6) && Near(r.ID??0,positive?4.4:3.2),"Rim mismatch.");
                Check(r.OutwardKnown && Near(r.Direction.X,positive?1:-1),"Outward direction mismatch.");
                var initial=r.Direction;
                r.Flip();
                Check((r.Direction+initial).Length<1e-8,"Flip mismatch.");
                r.Flip();
                Check((r.Direction-initial).Length<1e-8,"Second flip mismatch.");
            }
            Check(circles.Any(t=>Near(t.port.SelectedDiameter,1)&&t.port.OD==null&&t.port.ID==null),"Ambiguous hole misclassified.");
            Console.WriteLine("PASS assembly transforms, OD/ID, outward normals, flip, ambiguous holes");
            if (!ui)
            {
                string folder = System.IO.Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Routing-"+Guid.NewGuid().ToString("N"))).FullName;
                Console.WriteLine(folder);
                try
                {
                    var builder = new RouteBuilder(app);
                    var ambiguous = circles.First(t=>Near(t.port.SelectedDiameter,1)).port;
                    try {Segment.Straight(ambiguous,100);throw new Exception("Ambiguous edge accepted.");}
                    catch (InvalidOperationException) { }
                    foreach(bool eccentric in new[] {false,true})
                    {
                        var start = Connection.Read(top.First(t=>Near(t.port.SelectedDiameter,eccentric ? 4.4 : 6.2)).edge);
                        foreach(var invalid in new[]{(0,40,32),(100,62,50),(100,40,40),(100,40,41),(100,40,0)})
                        {
                            try {Segment.Reducer(start,invalid.Item1,invalid.Item2,invalid.Item3,eccentric,0);throw new Exception("Bad size accepted.");}
                            catch (ArgumentException) { }
                        }
                        Console.WriteLine($"Testing reducer first, eccentric={eccentric}");
                        Connection Add(Segment segment) => builder.Create(doc,segment,RouteBuilder.NextPath(folder,segment.Prefix));
                        var small=Add(Segment.Reducer(start,100,40,32,eccentric,90));
                        var target=new XYZ(25,eccentric ? 21.9 : 23,34);
                        Check((small.Center-target).Length<1e-6 && Near(small.Direction.X,1) &&
                            Near(small.OD!.Value,4) && Near(small.ID!.Value,3.2),"Wrong reducer exit.");
                        var part=(PartComponentDefinition)doc.ComponentDefinition.Occurrences[2].Definition;
                        Check(part.Features.LoftFeatures.Count==2 && Near((double)part.Parameters["ReducerLength"].Value,10),"Invalid reducer features.");
                        Check(part.Sketches.Cast<PlanarSketch>().All(sk=>sk.ConstraintStatus==ConstraintStatusEnum.kFullyConstrainedConstraintStatus),
                            "Reducer sketches must be fully constrained.");
                        var run=Add(Segment.Straight(small,130));
                        var branch=Add(Segment.Elbow(run,60,45,37));
                        var large=Add(Segment.Reducer(branch,130,80,72,!eccentric,58));
                        Check(Near(large.OD!.Value,8) && Near(large.ID!.Value,7.2) &&
                            (large.Direction-branch.Direction).Length<1e-6,"Reversed reducer failed.");
                        var end=Add(Segment.Straight(large,150));
                        Check(Near(end.OD!.Value,8) && Near(end.ID!.Value,7.2),"Outlet size did not propagate.");
                        for(int i=6;i>=2;i--) doc.ComponentDefinition.Occurrences[i].Delete();
                        Console.WriteLine("PASS reducer, Straight, elbow, reversed reducer, Straight.");
                    }
                    var angles = new[] {22.5,30,45,60,90,135,180,73.25};
                    var rims = top.Concat(bottom).ToArray();
                    foreach (double bad in new[] {0.0,-1,180.01,double.NaN,double.PositiveInfinity})
                    {
                        try {Segment.Elbow(rims[0].port,100,bad,0);throw new Exception("Invalid angle accepted.");}
                        catch (ArgumentOutOfRangeException) { }
                    }
                    for (int index=0;index<angles.Length;index++)
                    {
                        var r=Connection.Read(rims[index%rims.Length].edge);
                        if(Near(r.SelectedDiameter,r.ID!.Value)) r.Flip();
                        string output = RouteBuilder.NextPath(folder,"Straight");
                        Console.WriteLine($"Build OD {r.OD} ID {r.ID} from {r.SelectedDiameter}, flip {r.Flipped}");
                        var outlet = builder.Create(doc,Segment.Straight(r,241.75),output);
                        var straight = doc.ComponentDefinition.Occurrences[2];
                        var def = (PartComponentDefinition)straight.Definition;
                        Check(def.Features.ExtrudeFeatures.Count==1 && def.Sketches.Count==1,"Native features missing.");
                        Check(Near((double)def.Parameters["StraightLength"].Value,24.175),"Wrong length.");
                        Check(Near((double)def.Parameters["StraightOD"].Value,r.OD!.Value) && Near((double)def.Parameters["StraightID"].Value,r.ID.Value),"Wrong diameters.");
                        var farEnd=r.Center+r.Direction*24.175;
                        Check(straight.SurfaceBodies[1].Edges.Cast<Edge>().Count(e=>e.Geometry is Circle c && (new XYZ(c.Center)-farEnd).Length<1e-6)==2,"Wrong endpoint.");
                        Check(doc.ComponentDefinition.Constraints.Count==1,"Missing connection.");
                        Console.WriteLine($"PASS {output} {def.MassProperties.Volume} cm3");
                        int roll = index%4 * 90;
                        double angle = angles[index], radians = angle*Math.PI/180;
                        double radius = index==7 ? 10.125 : r.OD.Value * (index%2==0 ? 1 : 1.5);
                        Console.WriteLine($"Testing {angle}° R{radius*10} mm at {roll}° roll");
                        var elbow = Segment.Elbow(outlet,radius*10,angle,roll);
                        var exit = builder.Create(doc,elbow,RouteBuilder.NextPath(folder,"Elbow"));
                        var turn = new XYZ(0,-r.Direction.X*Math.Sin(roll*Math.PI/180),Math.Cos(roll*Math.PI/180));
                        var expected = farEnd + r.Direction*(radius*Math.Sin(radians)) + turn*(radius*(1-Math.Cos(radians)));
                        Check((exit.Center-expected).Length<1e-6 && Near(r.Direction.Dot(exit.Direction),Math.Cos(radians)) &&
                            Near(turn.Dot(exit.Direction),Math.Sin(radians)),"Unexpected elbow outlet.");
                        Check(Near(exit.OD!.Value,r.OD.Value) && Near(exit.ID!.Value,r.ID.Value),"Outlet diameters changed.");
                        var bend = (PartComponentDefinition)doc.ComponentDefinition.Occurrences[3].Definition;
                        Check(bend.Features.RevolveFeatures.Count==1 && Near((double)bend.Parameters["BendRadius"].Value,radius)
                            && Near((double)bend.Parameters["BendAngle"].Value,radians),"Wrong elbow.");
                        var another = builder.Create(doc,Segment.Elbow(exit,120,angles[angles.Length-1-index],37),RouteBuilder.NextPath(folder,"Elbow"));
                        builder.Create(doc,Segment.Straight(another,120),RouteBuilder.NextPath(folder,"Straight"));
                        Console.WriteLine($"PASS chain with {roll}° and 37° roll and terminal Straight");
                        for(int i=5;i>=3;i--) doc.ComponentDefinition.Occurrences[i].Delete();
                        straight.Delete();
                        Check(doc.ComponentDefinition.Occurrences.Count==1,"Occurrence cleanup failed.");
                    }
                }
                finally
                {
                    doc.Close(true);
                    foreach (var path in System.IO.Directory.GetFiles(folder,"*.ipt"))
                        System.IO.File.Delete(path);
                    if (!System.IO.Directory.EnumerateFileSystemEntries(folder).Any()) System.IO.Directory.Delete(folder);
                }
                return 0;
            }
            if(ui)
            {
                for (int i=0;i<50 && !app.Ready;i++)Thread.Sleep(100);
                var plugin=app.ApplicationAddIns.ItemById["{C7304D5A-8893-4717-B3FA-5CED37B8BFAA}"];
                Console.WriteLine($"Routing loaded {plugin.Activated}, auto {plugin.LoadAutomatically}, behavior {plugin.LoadBehavior} at {plugin.Location}");
                if(checkStartup)
                {
                    app.SilentOperation=true;
                    string scratch = Path.GetFullPath(Path.Combine("Inventor Samples", "RoutingCheck-"+Guid.NewGuid().ToString("N")+".iam"));
                    doc.SaveAs(scratch,false);
                    doc.Close(true);
                    try
                    {
                        var opened = app.Documents.Open(scratch,true);
                        Thread.Sleep(1000);
                        bool loaded=plugin.Activated;
                        Console.WriteLine("Automatic activation after opening a saved assembly: "+loaded);
                        opened.Close(true);
                        return loaded ? 0 : 2;
                    }
                    finally { System.IO.File.Delete(scratch); }
                }
                Check(plugin.Activated,"Routing did not load automatically.");
                Check(plugin.Location.EndsWith("InventorRouting.dll",StringComparison.OrdinalIgnoreCase),"Wrong build loaded.");
                string folder = System.IO.Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Session-"+Guid.NewGuid().ToString("N"))).FullName;
                string file = Path.Combine(folder,"Test.iam");
                Console.WriteLine("UI test "+folder);
                doc.SaveAs(file,false);
                var camera=app.ActiveView.Camera;
                camera.ViewOrientationType=ViewOrientationTypeEnum.kIsoTopRightViewOrientation;
                camera.Fit();camera.ApplyWithoutTransition();
                var command=app.CommandManager.ControlDefinitions["Routing.Start"];
                var panel=app.UserInterfaceManager.Ribbons["Assembly"].RibbonTabs["id_TabAssemble"].RibbonPanels["Routing.Assembly"];
                Check(panel.CommandControls.Count==7 && command.Enabled,"Ribbon commands unavailable.");
                doc.Dirty=false;
                doc.SelectSet.Select(top.First(t=>Near(t.port.SelectedDiameter,6.2)).edge);
                Console.WriteLine($"Preselected {doc.SelectSet.Count}. Starting.");
                command.Execute();
                Thread.Sleep(800);
                Console.WriteLine("Command "+app.CommandManager.ActiveCommand+" Status "+app.StatusBarText);
                var frame=AutomationElement.FromHandle(new IntPtr(app.MainFrameHWND));
                var byName=new PropertyCondition(AutomationElement.NameProperty,"Routing — Start point");
                var dialog=frame.FindFirst(TreeScope.Children,byName);
                if(dialog==null) throw new Exception("No Routing panel.");
                string Text() => string.Join(" | ",dialog.FindAll(TreeScope.Children,Condition.TrueCondition)
                    .Cast<AutomationElement>().Select(e=>e.Current.Name));
                void Press(string caption)
                {
                    var button=dialog.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,caption));
                    if(button==null)throw new Exception("Missing "+caption+" in "+Text());
                    ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    Thread.Sleep(500);
                    if(caption=="Elbow" || caption=="Reducer") CatalogTests.Push(CatalogTests.Picker(frame,caption),"Fabricated");
                    if(caption=="Finish") WaitForFinish(dialog,app);
                }
                string routeName=reducers ? "Reducer route" : "Route-001";
                if(reducers)
                {
                    var nameBox=dialog.FindFirst(TreeScope.Children,new AndCondition(new PropertyCondition(AutomationElement.NameProperty,"Route name"),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit)));
                    ((ValuePattern)nameBox.GetCurrentPattern(ValuePattern.Pattern)).SetValue(routeName);
                }
                AssemblyComponentDefinition Route(AssemblyDocument parent)
                {
                    Check(parent.ComponentDefinition.Occurrences.Count==2,"Expected one source and one route.");
                    var sub=(AssemblyComponentDefinition)parent.ComponentDefinition.Occurrences[2].Definition;
                    var nested=(AssemblyDocument)sub.Document;
                    Check(RouteInfo.Marked(nested.AttributeSets) && Path.GetFileNameWithoutExtension(nested.FullFileName)==routeName,
                        "Missing route metadata or incorrect IAM name.");
                    return sub;
                }
                string before=Text();
                Console.WriteLine(before);
                Check(!before.Contains("Assembly center") && !before.Contains("Routing direction") &&
                    before.Contains("62 mm") && before.Contains("44 mm"),"Unexpected initial reading.");
                Press("Flip direction");
                string after=Text();
                Console.WriteLine(after);
                Check(after.Contains("Flipped"),"Flip failed.");
                Press("Confirm direction");
                Press("Back");
                Press("Flip direction");
                Press("Confirm direction");
                void CleanTestFiles()
                {
                    foreach (string name in new[]{"Straight-001.ipt","Straight-002.ipt","Straight-003.ipt","Elbow-001.ipt","Reducer-001.ipt","Reducer-002.ipt"})
                        System.IO.File.Delete(Path.Combine(folder,name));
                    System.IO.File.Delete(file);
                    System.IO.File.Delete(Path.Combine(folder,routeName+".iam"));
                    var history = Path.Combine(folder,"OldVersions");
                    if (System.IO.Directory.Exists(history))
                    {
                        System.IO.File.Delete(Path.Combine(history,"Test.0001.iam"));
                        foreach(var revision in System.IO.Directory.GetFiles(history,routeName+".*.iam"))
                            System.IO.File.Delete(revision);
                        if(!System.IO.Directory.EnumerateFileSystemEntries(history).Any()) System.IO.Directory.Delete(history);
                    }
                    if(!System.IO.Directory.EnumerateFileSystemEntries(folder).Any()) System.IO.Directory.Delete(folder);
                }
                void CheckInputs(params string[] labels)
                {
                    var bounds=dialog.Current.BoundingRectangle;
                    var edits=dialog.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit))
                        .Cast<AutomationElement>().ToArray();
                    double bottom=0;
                    foreach(string label in labels)
                    {
                        var input=edits.Single(e=>e.Current.Name==label).Current;
                        var box=input.BoundingRectangle;
                        Check(!input.IsOffscreen && bounds.Contains(box) && box.Width>0 && box.Height>0 &&
                            box.Top>=bottom,label+" is clipped or overlaps another input.");
                        bottom=box.Bottom;
                    }
                }
                if(reducers)
                {
                    const string axial = "Axial length (mm)", od = "Outlet OD (mm)", id = "Outlet ID (mm)";
                    Press("Reducer");
                    Press("Eccentric");
                    CheckInputs(axial,od,id);
                    SetSize(axial,"100");
                    SetSize(od,"40");
                    SetSize(id,"41");
                    var create=dialog.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,"Create reducer"));
                    Check(!create.Current.IsEnabled && !doc.Dirty,"Invalid reducer accepted.");
                    SetSize(id,"32");
                    Press("+90°");
                    Check(Text().Contains("11 mm"),"Incorrect preview offset.");
                    Press("Create reducer");
                    CheckContinue(2);
                    Check(Text().Contains("40 mm") && Text().Contains("32 mm"),"Inlet measurements did not update.");
                    Press("Reducer");
                    Press("Concentric");
                    SetSize(axial,"120");
                    SetSize(od,"54");
                    SetSize(id,"45");
                    Press("Create reducer");
                    CheckContinue(3);
                    Check(Text().Contains("54 mm") && Text().Contains("45 mm"),"Second outlet mismatch.");
                    Press("Straight");
                    SetSize("Straight length (mm)","150");
                    Press("Create Straight");
                    CheckContinue(4);
                    Press("Finish");
                    doc.Save();
                    doc.Close(true);
                    var saved=(AssemblyDocument)app.Documents.Open(file,false);
                    var items=Route(saved).Occurrences.Cast<ComponentOccurrence>().ToArray();
                    var first=(PartComponentDefinition)items.Single(o=>o.Name.StartsWith("Reducer-001")).Definition;
                    var last=items.Single(o=>o.Name.StartsWith("Straight-001"));
                    bool AtTip(double x,double y) => last.SurfaceBodies[1].Edges.Cast<Edge>().Count(e=>
                        e.Geometry is Circle c && (new XYZ(c.Center)-new XYZ(x,y,34)).Length<1e-6 &&
                        Near(Connection.Read(e).OD!.Value,5.4) && Near(Connection.Read(e).ID!.Value,4.5))==2;
                    Check(saved.Update2(false) && AtTip(52,21.9),"Wrong terminal position after reopen.");
                    first.Parameters["ReducerLength"].Value=12;
                    Check(saved.Update2(false) && AtTip(54,21.9),"Reducer length change did not propagate.");
                    first.Parameters["OutletOD"].Value=4.2;
                    Check(saved.Update2(false) && Near((double)first.Parameters["ReducerOffset"].Value,1) &&
                        AtTip(54,22),"Offset did not follow diameter edit.");
                    saved.Close(true);
                    CleanTestFiles();
                    Console.WriteLine("PASS first eccentric, concentric continuation, renamed Straight, reopen and reducer parameter edits.");
                    return 0;
                }
                Press("Straight");
                var field=dialog.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,"Straight length (mm)"));
                var value=(ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern);
                value.SetValue("0");
                Press("Create Straight");
                Check(Text().Contains("Enter mm > 0") && !doc.Dirty,"Invalid length accepted.");
                value.SetValue("241.75");
                Press("Create Straight");
                for(int i=0;i<70 && !System.IO.File.Exists(Path.Combine(folder,"Straight-001.ipt"));i++) Thread.Sleep(200);
                Console.WriteLine(app.StatusBarText);
                Check(doc.Dirty && doc.ComponentDefinition.Occurrences.Count==2,"Missing occurrence.");
                Check(doc.ComponentDefinition.Constraints.Count==2 && Route(doc).Occurrences[1].Grounded,"Route anchor missing.");
                void CheckContinue(int count)
                {
                    Console.WriteLine("Current command "+app.CommandManager.ActiveCommand+" "+Text());
                    Check(app.CommandManager.ActiveCommand=="Routing.Start" && Text().Contains("Straight") &&
                        Text().Contains("Elbow") && Text().Contains("Reducer") && Route(doc).Occurrences.Count==count-1,"Continuation failed.");
                }
                void SetSize(string name,string input)
                {
                    var box=dialog.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,name));
                    ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(input);
                }
                double Input(string name)
                {
                    var box=dialog.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,name));
                    string number=((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
                    return double.Parse(number.Replace(',','.'),System.Globalization.CultureInfo.InvariantCulture);
                }
                const string angleBox = "Bend angle (degrees)";
                const string radiusBox = "Centerline radius (mm)";
                CheckContinue(2);
                Press("Straight");
                SetSize("Straight length (mm)","100");
                Press("Create Straight");
                CheckContinue(3);
                Press("Elbow");
                CheckInputs(angleBox,radiusBox);
                Check(Near(Input(angleBox),90) && Near(Input(radiusBox),93),"Unexpected defaults.");
                foreach(double degrees in new[] {22.5,30,45,60,90,135,180})
                {
                    Press(degrees.ToString(System.Globalization.CultureInfo.InvariantCulture)+"°");
                    Check(Near(Input(angleBox),degrees),"Preset did not set angle.");
                }
                SetSize(angleBox,"30+15");
                Check(Text().Contains("45°"),"Arithmetic angle failed.");
                Press("Short · 1 × OD");
                Check(Near(Input(radiusBox),62),"Wrong short radius.");
                Press("Long · 1.5 × OD");
                Check(Near(Input(radiusBox),93),"Wrong long radius.");
                foreach(string invalid in new[]{"0","181","-45","1/0"})
                {
                    SetSize(angleBox,invalid);
                    var create=dialog.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.NameProperty,"Create elbow"));
                    Check(!create.Current.IsEnabled,"Invalid angle accepted.");
                }
                Press("45°");
                SetSize(radiusBox,"31");
                Check(Text().Contains("Radius must be") && Route(doc).Occurrences.Count==2,"Invalid radius accepted.");
                Press("Back");
                CheckContinue(3);
                Press("Elbow");
                Check(Near(Input(angleBox),90) && Near(Input(radiusBox),93),"Back did not discard preview.");
                SetSize(angleBox,"73,25");
                SetSize(radiusBox,"100");
                Press("+90°");
                Press("Create elbow");
                CheckContinue(4);
                Press("Straight");
                SetSize("Straight length (mm)","150");
                Press("Create Straight");
                CheckContinue(5);
                Press("Finish");
                Check(app.CommandManager.ActiveCommand!="Routing.Start","Command still running.");
                Check(Route(doc).Constraints.Count==4,"Expected three inserts and a roll constraint inside the route.");
                doc.Save();
                doc.Close(true);
                var reopened=(AssemblyDocument)app.Documents.Open(file,false);
                Check(reopened.Update2(false),"Reopen failed.");
                var added=Route(reopened).Occurrences.Cast<ComponentOccurrence>().Single(o=>o.Name.StartsWith("Straight-001"));
                var terminal = Route(reopened).Occurrences.Cast<ComponentOccurrence>().Single(o=>o.Name.StartsWith("Straight-003"));
                var bendPart = Route(reopened).Occurrences.Cast<ComponentOccurrence>().Single(o=>o.Name.StartsWith("Elbow-001"));
                bool EndOfRun(XYZ expected) => terminal.SurfaceBodies[1].Edges.Cast<Edge>()
                    .Count(e=>e.Geometry is Circle c && (new XYZ(c.Center)-expected).Length<1e-6 && Near(Connection.Read(e).Direction.Y,-1))==2;
                var elbowDef = (PartComponentDefinition)bendPart.Definition;
                double custom = 73.25*Math.PI/180;
                Check(Near((double)elbowDef.Parameters["BendAngle"].Value,custom),"Custom angle lost after reopen.");
                var tip = new XYZ(49.175+10*Math.Sin(custom)+15*Math.Cos(custom),23-10*(1-Math.Cos(custom))-15*Math.Sin(custom),34);
                Check(terminal.SurfaceBodies[1].Edges.Cast<Edge>().Count(e=>e.Geometry is Circle c &&
                    (new XYZ(c.Center)-tip).Length<1e-6)==2,"Wrong custom elbow run after reopen.");
                elbowDef.Parameters["BendAngle"].Value=Math.PI/2;
                Check(reopened.Update2(false) && EndOfRun(new XYZ(59.175,-2,34)),"Bend angle edit failed.");
                var pd=(PartComponentDefinition)added.Definition;
                Check(pd.Features.ExtrudeFeatures.Count==1 && pd.Sketches.Count==1,"Native features missing.");
                Check(Near((double)pd.Parameters["StraightLength"].Value,24.175),"Saved length.");
                var end=top.First().port.Center+top.First().port.Direction*24.175;
                bool AtEnd(XYZ expected) => added.SurfaceBodies[1].Edges.Cast<Edge>()
                    .Count(e=>e.Geometry is Circle c && (new XYZ(c.Center)-expected).Length<1e-6)==2;
                Check(AtEnd(end),"Unexpected placement after reopen.");
                pd.Parameters["StraightLength"].Value=30.0;
                Check(reopened.Update2(false) && AtEnd(new XYZ(45,23,34)),"Failed parametric update.");
                Check(EndOfRun(new XYZ(65,-2,34)),"Downstream run did not follow edit.");
                elbowDef.Parameters["BendRadius"].Value=12.0;
                Check(reopened.Update2(false) && EndOfRun(new XYZ(67,-4,34)),"Bend radius edit failed.");
                var outlet = added.SurfaceBodies[1].Edges.Cast<Edge>().First(e=>e.Geometry is Circle c &&
                    (new XYZ(c.Center)-new XYZ(45,23,34)).Length<1e-6);
                var next = Connection.Read(outlet);
                Check(next.CanCreate && Near(next.OD!.Value,6.2) && Near(next.ID!.Value,4.4) &&
                    Near(next.Direction.X,1),"Straight outlet is not reusable.");
                Check(Path.GetFileName(RouteBuilder.NextPath(folder,"Straight"))=="Straight-004.ipt","Duplicate filename.");
                pd.Parameters["StraightOD"].Value=6.4;
                pd.Parameters["StraightID"].Value=4.6;
                Check(reopened.Update2(false) && AtEnd(new XYZ(45,23,34)),"Diameter edit failed.");
                double volume = Math.PI*(6.4*6.4-4.6*4.6)*30/4;
                Check(Near(pd.MassProperties.Volume,volume),"Updated volume mismatch.");
                Console.WriteLine("PASS all angle and radius buttons, invalid input, Back, 73.25° run, Finish, reopen, angle/radius/length edits, OD/ID and reusable outlet.");
                reopened.Close(true);
                CleanTestFiles();
                return 0;
            }
            doc.Close(true);
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
        finally {app.Quit();}
    }
}
