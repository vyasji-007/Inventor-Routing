using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Inventor;
using Path = System.IO.Path;
using Forms = System.Windows.Forms;

namespace Routing;

[ComVisible(true), Guid("C7304D5A-8893-4717-B3FA-5CED37B8BFAA"), ClassInterface(ClassInterfaceType.None)]
public sealed partial class Server : ApplicationAddInServer, Forms.IWin32Window
{
    private const string Client = "{C7304D5A-8893-4717-B3FA-5CED37B8BFAA}";
    private const string PanelName = "Routing.Assembly";
    private Application app = null!;
    private ButtonDefinition command = null!;
    private UserInterfaceEvents ribbonEvents = null!;
    private ApplicationEvents documentEvents = null!;
    private InteractionEvents? interaction;
    private SelectEvents? selection;
    private DirectionArrow? arrow;
    private RoutePanel? panel;
    private Connection? port;
    private RouteRun? run;
    // The assembly that this route belongs to. The user can look at other documents in between.
    private AssemblyDocument? home;
    private bool stopping;
    private bool creating;
    IntPtr Forms.IWin32Window.Handle => new(app.MainFrameHWND);

    public void Activate(ApplicationAddInSite site, bool firstTime)
    {
        app = site.Application;
        if(app.SoftwareVersion.Major<30)
            throw new NotSupportedException("Routing requires Inventor 2026 or newer.");
        try { Register(); }
        catch { Deactivate(); throw; }
    }

    private Library? library;
    private Library Saved() => library ??= new Library();
    private ButtonDefinition updateCenter=null!,showLibrary=null!,specifications=null!;
    private Specifications? specs;
    private Specifications Specs() => specs ??= new Specifications();

    private void UpdateCenter(NameValueMap context) => WhileIdle(()=>
    {
        var saved=Saved();
        bool others;
        using(var options=new UpdateOptions(saved.Others))
        {
            if(options.ShowDialog(this)!=Forms.DialogResult.OK) return;
            others=options.Others;
        }
        using(var window=new UpdateWindow(saved.Update(app,others)))
        {
            var result=window.ShowDialog(this);
            if(window.Error!=null) throw window.Error;
            if(result!=Forms.DialogResult.OK) return;
        }
        ShowSaved(saved.Report.ToString());
    });

    private void ShowLibrary(NameValueMap context) => WhileIdle(()=>
    {
        if(Saved().Families.Count+Saved().LeftOut.Count+Saved().OtherParts.Count==0) throw new InvalidOperationException("Nothing is saved from Content Center yet. Click Update Content Center first. Fabricated fittings do not need it.");
        ShowSaved("");
    });

    private void ShowSpecifications(NameValueMap context) => WhileIdle(()=>
    {
        if(!Saved().Families.Any(f=>!f.Other)) throw new InvalidOperationException("A pipe specification is made from the standards in your Content Center. Click Update Content Center first.");
        using var window=new SpecificationWindow(Saved(),Specs());
        window.ShowDialog(this);
    });

    private void ShowSaved(string notice)
    {
        using var window=new LibraryWindow(Saved(),notice,Include);
        window.ShowDialog(this);
    }

    // Only when the user asks for it in the library window. Reads just the chosen families.
    private void Include(Forms.IWin32Window owner,System.Collections.Generic.IReadOnlyList<Family> families)
    {
        using var window=new UpdateWindow(Saved().Include(app,families),"Include families");
        window.ShowDialog(owner);
        if(window.Error!=null) throw window.Error;
    }

    private void WhileIdle(Action work)
    {
        if(panel!=null || creating) return;
        creating=true;
        try { work(); }
        catch(Exception ex) { ShowError(ex); }
        finally { creating=false; }
    }

    private void Register()
    {
        command = Button("Route Start","Start",
            "Start from a pipe end and add fabricated pipe, elbows, reducers, tees, flanges and gaskets.");
        command.OnExecute += Start;
        updateCenter=Button("Update Content Center","UpdateCenter","Optional. Save the elbows, tees, reducers, flanges and gaskets of every standard in your Content Center on this computer.");
        updateCenter.OnExecute+=UpdateCenter;
        showLibrary=Button("Routing Library","Library","Optional. See the saved Content Center fittings and correct their columns.");
        showLibrary.OnExecute+=ShowLibrary;
        specifications=Button("Pipe Specifications","Specification","Optional. Choose which Content Center standards each company specification uses. A route follows one specification.");
        specifications.OnExecute+=ShowSpecifications;
        RegisterEditors();
        ribbonEvents = app.UserInterfaceManager.UserInterfaceEvents;
        ribbonEvents.OnResetRibbonInterface += ResetRibbon;
        documentEvents = app.ApplicationEvents;
        documentEvents.OnDeactivateDocument += OnDeactivate;
        documentEvents.OnCloseDocument += OnClose;
        BuildRibbon(null);
    }

    private void ResetRibbon(NameValueMap context)
    {
        try { BuildRibbon(context); }
        catch(Exception ex) { ShowError(ex); }
    }

    private void BuildRibbon(NameValueMap? context)
    {
        var tab = app.UserInterfaceManager.Ribbons["Assembly"].RibbonTabs["id_TabAssemble"];
        RibbonPanel? group = null;
        foreach (RibbonPanel item in tab.RibbonPanels)
            if (item.InternalName == PanelName) { group = item; break; }
        group ??= tab.RibbonPanels.Add("Routing",PanelName,Client);
        foreach(var button in new[]{command,continueRoute,addOlet,editPart,insertInline,reroute,updateCenter,showLibrary,specifications})
        {
            bool present=false;
            foreach(CommandControl item in group.CommandControls)
                if(item.InternalName==button.InternalName) { present=true; break; }
            if(!present) group.CommandControls.AddButton(button,button==command,true);
        }
    }

    private void Start(NameValueMap context) => StartRun(null,null);

    private void StartRun(RouteRun? existing,Connection? start,HostPipe? olet=null)
    {
        // Route Start also brings back a window that waits behind Inventor.
        if(panel!=null && existing==null) { panel.Activate(); return; }
        if (interaction != null || stopping || (creating && existing==null)) return;
        try
        {
            if (app.ActiveDocument is not AssemblyDocument doc || app.ActiveEditDocument != app.ActiveDocument)
                throw new InvalidOperationException("Start Routing from the top-level assembly.");
            var set = doc.SelectSet;
            object? previous = set.Count==1 ? set[1] : null;
            run=existing;
            port=start;
            home=doc;
            BeginInteraction(existing!=null);
            if (interaction==null) return;
            panel = new RoutePanel(new Expressions(doc));
            string named=run?.Document is AssemblyDocument opened ? RouteInfo.Specification(opened) : "";
            panel.Offer(Specs().All(Saved()),named.Length>0 ? Specs().Named(named) : run!=null ? Specifications.Standard : Specs().Last,named.Length>0,Saved());
            panel.FinishRequested+=CompleteRoute;
            panel.FlipRequested += Flip;
            panel.PreviewChanged += Resume;
            panel.CreateRequested += Create;
            panel.CenterRequested += Browse;
            panel.UndoRequested += Undo;
            panel.PlaceRequested += Place;
            panel.FormClosed += Closed;
            panel.OletRequested += PlaceOlet;
            panel.Activated += Returned;
            var area = Forms.Screen.FromHandle(new IntPtr(app.MainFrameHWND)).WorkingArea;
            panel.Left = Math.Max(area.Left,Math.Min(area.Right,app.Left+app.Width)-panel.Width-36);
            panel.Top = Math.Max(area.Top,Math.Min(area.Bottom-panel.Height,app.Top+190));
            panel.Show(this);
            if(start!=null) { panel.Host=olet ?? HostAt(start); panel.OnlyOlet=olet?.Start; panel.Display(start,true); Resume(); }
            else if (previous != null) Inspect(previous,app.ActiveView);
        }
        catch (Exception ex)
        {
            Finish(true);
            Forms.MessageBox.Show(this,ex.Message,"Routing");
        }
    }

    private void BeginInteraction(bool continuing)
    {
        interaction = app.CommandManager.CreateInteractionEvents();
        interaction.Name = "Routing.Start";
        interaction.InteractionDisabled = false;
        interaction.OnTerminate += Terminated;
        interaction.OnResume += Resume;
        if (!continuing)
        {
            selection = interaction.SelectEvents;
            selection.AddSelectionFilter(SelectionFilterEnum.kPartEdgeCircularFilter);
            selection.SingleSelectEnabled = true;
            selection.OnSelect += Selected;
        }
        interaction.StatusBarText = continuing ?
            "Choose a Straight or fitting. You can measure or use other commands at any time." :
            "Select a circular edge and confirm the arrow. You can measure or use other commands at any time.";
        interaction.Start();
        panel?.Pause(false);
    }

    private void Selected(ObjectsEnumerator entities,SelectionDeviceEnum device,Point point,Point2d screen,View view)
    {
        if(stopping || creating || panel?.Continuing!=false) return;
        try { if(entities.Count>0) Inspect(entities[1],view); }
        catch(Exception ex) { Finish(true); ShowError(ex); }
    }

    private void Inspect(object edge,View view)
    {
        try
        {
            port = Connection.Read(edge,true);
            // A selected flange face continues with a gasket or mating flange, not with a pipe.
            if(port.CanCreate) port.Joint=Table.Face(port.OD!.Value*10,port.ID!.Value*10) ??
                (port.HasBoltHoles ? new Joint(port.OD.Value*10,port.ID.Value*10) : null);
            panel?.Display(port,false);
            panel?.TakeFocus();
        }
        catch (Exception ex) { Reject(ex.Message,view); }
    }

    private void Draw(View view)
    {
        if (interaction == null || port == null || panel == null || stopping) return;
        arrow ??= new DirectionArrow(interaction.InteractionGraphics,run?.Frame);
        panel.Legend(arrow.Show(port,view,panel.Preview,panel.Placement));
    }

    private void Reject(string error,View view)
    {
        if(run!=null)
        {
            Finish(true);
            app.StatusBarText=error;
            return;
        }
        port = null;
        panel?.ResetPreview(error);
        try { arrow?.Clear(view); }
        catch (COMException) { Finish(true); }
    }

    private bool drawing;
    private void Resume()
    {
        if(drawing || stopping || panel==null) return;
        if(interaction==null) { Continue(); return; }
        if(port==null) return;
        drawing=true;
        try
        {
            try { Draw(app.ActiveView); }
            catch(COMException ex) when(ex.ErrorCode==unchecked((int)0x80004005) && arrow!=null)
            {
                // Closing an undone route can invalidate Inventor's overlay after the solve.
                // Renew only the interaction graphics. Never replay a placement or deletion.
                EndInteraction(true);
                BeginInteraction(panel.Continuing);
                Draw(app.ActiveView);
            }
        }
        catch (Exception ex) { Finish(true); ShowError(ex); }
        finally { drawing=false; }
    }

    private void Flip()
    {
        if(panel!=null) panel.Note="";
        port?.Flip();
        Resume();
    }

    // Inventor ends our command when the user starts another one, such as Measure, or presses Esc in the model.
    // The route and its window stay. Only the preview goes until the user comes back.
    private void Pause(bool stopCommand)
    {
        try { EndInteraction(stopCommand); }
        catch(Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        panel?.Pause(true);
    }

    private bool AtHome()=>home!=null && app.ActiveDocument==(_Document)home && app.ActiveEditDocument==app.ActiveDocument;

    private void Returned(object? sender,EventArgs args)
    {
        // Let the click that activated the window finish before Inventor starts a command.
        if(panel is { Paused: true } window) Safe.Later(window,()=>{ if(panel==window) Continue(); });
    }

    // Shows the preview again, unless the user is still busy with another command. A value can be typed meanwhile.
    private void Continue()
    {
        if(panel is not { Paused: true } || interaction!=null || creating || stopping) return;
        try
        {
            if(!AtHome() || !string.IsNullOrEmpty(app.CommandManager.ActiveCommand)) return;
            BeginInteraction(panel.Continuing);
            Resume();
        }
        catch(COMException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); Pause(true); }
    }

    // Creating parts while another command runs is not safe, so that command ends first.
    private void StopOther()
    {
        if(interaction==null && !string.IsNullOrEmpty(app.CommandManager.ActiveCommand)) app.CommandManager.StopActiveCommand();
    }

    private void CompleteRoute()
    {
        if(stopping || creating || panel==null || run==null)return;
        if(!AtHome())
        {
            Forms.MessageBox.Show(this,"Return to the assembly of this route, then click Finish again.","Routing",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Information);
            return;
        }
        creating=true;
        string problem="";
        try
        {
            StopOther();
            EndInteraction(true);
            run.Update(true);
        }
        catch(Exception ex){problem="Check the route before closing. "+ex.Message;}
        // The fabricated route is saved first, so a problem here cannot lose it.
        if(problem.Length==0 && panel.ReplaceOnFinish && !run.Pending && run.Document!=null && app.ActiveDocument is AssemblyDocument top)
            try
            {
                if(ReplaceOnFinish(top,run.Document,panel.Specification,out var pipes))
                {
                    run.Replaced();
                    run.Update(true);
                    if(!run.Unsaved) foreach(var pipe in pipes) if(pipe.Dirty) pipe.Save2(false);
                }
            }
            catch(Exception ex){problem=ex.Message;}
        creating=false;
        Finish(false);
        Disconnect(() =>
        {
            if (app.CommandManager.ActiveCommand == "Routing.Start")
                app.CommandManager.StopActiveCommand();
        });
        if(problem.Length>0)Forms.MessageBox.Show(this,problem,"Routing",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
    }

    // Runs only while Use Content Center is checked.
    private void Browse(string kind) => WithAssembly(port,(doc,current,palette)=>
    {
        var saved=Saved();
        if(saved.Families.Count==0)
        {
            palette.Note="Nothing is saved from Content Center yet. Finish, then click Update Content Center, or clear the checkbox.";
            return null;
        }
        using var picker=new CenterPicker(saved,kind,current.OD!.Value*10,current.Joint,null,palette.Specification);
        if(picker.ShowDialog(palette)!=Forms.DialogResult.OK || picker.Selected is not var (family,row)) return null;
        var member=CenterPicker.Retrieve(app,family.Id,row);
        current.CheckedEdge();
        palette.DisplayMember(member,picker.Warning);
        return null;
    });

    private void Undo()=>WithAssembly(port,(doc,current,palette)=>
    {
        if(run?.CanUndo!=true)return null;
        var prior=run.Undo(current);
        if(run.Detached)
        {
            run.Dispose();
            run=null;
            palette.ResetName();
            palette.LockSpecification(false);
            app.StatusBarText="Route removed. Saved files retained. Choose a new name or leave it blank.";
        }
        return prior;
    });

    private string? ChooseComponent(Forms.IWin32Window owner)
    {
        using var dialog=new Forms.OpenFileDialog { Title="Choose a component, such as a valve",Filter="Inventor components|*.ipt;*.iam",CheckFileExists=true,DereferenceLinks=true };
        return dialog.ShowDialog(owner)==Forms.DialogResult.OK ? dialog.FileName : null;
    }

    private void Place(CatalogPlacement plan) => Append(plan.Source,r=>r.Add(plan));
    private void Create(Segment segment) => Append(segment.Inlet,r=>r.Add(segment));

    private void Append(Connection source,Func<RouteRun,Connection> place) => WithAssembly(source,(doc,_,palette)=>PlaceNext(doc,palette,place));

    private Connection? PlaceNext(AssemblyDocument doc,RoutePanel palette,Func<RouteRun,Connection> place)
    {
        if(run==null)
        {
            string? folder=Path.GetDirectoryName(doc.FullFileName);
            if(string.IsNullOrEmpty(folder))
            {
                using var picker=new Forms.FolderBrowserDialog { Description="Choose the route assembly folder" };
                if(picker.ShowDialog(palette)!=Forms.DialogResult.OK) return null;
                folder=picker.SelectedPath;
            }
            string file=RouteRun.FileName(folder,palette.RouteName);
            var created=new RouteRun(app,doc,file);
            try
            {
                var next=place(created);
                run=created;
                Specify(palette);
                return next;
            }
            catch { created.Dispose(); throw; }
        }
        var placed=place(run);
        Specify(palette);
        return placed;
    }

    // The first part fixes the specification of the route.
    private void Specify(RoutePanel palette)
    {
        if(palette.SpecificationLocked || run?.Document is not AssemblyDocument route) return;
        RouteInfo.Specify(route,palette.Specification.Name);
        palette.LockSpecification(true);
        // The choice for the next route is a convenience. The route itself already has it.
        try { Specs().Use(palette.Specification); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.WriteLine(ex.Message); }
    }

    private void WithAssembly(Connection? expected,Func<AssemblyDocument,Connection,RoutePanel,Connection?> action)
    {
        if(creating || stopping || expected==null || expected!=port || !expected.CanCreate || panel==null) return;
        creating=true;
        try
        {
            if(!AtHome() || home is not AssemblyDocument doc)
                throw new InvalidOperationException("Return to the assembly of this route and try again.");
            StopOther();
            EndInteraction(true);
            panel.Note="";
            try
            {
                try { expected.CheckedEdge(); }
                catch(COMException ex)
                {
                    throw new InvalidOperationException("The free end of the route was changed or deleted in Inventor. Click Finish, then use Continue Route.",ex);
                }
                var outlet=action(doc,expected,panel);
                if(panel==null || outlet==null) return;
                port=outlet;
                panel.CanUndo=run?.CanUndo==true;
                panel.Host=HostAt(outlet);
                panel.Display(outlet,run!=null);
                try { run?.Update(); }
                catch { Finish(false); throw; }
                var view=app.ActiveView;
                var p=outlet.Center;
                var camera=view.Camera;
                var world=app.TransientGeometry.CreatePoint(p.X,p.Y,p.Z);
                if(run?.Frame is Matrix frame) world.TransformBy(frame);
                var screen=camera.ModelToViewSpace(world);
                if(screen.X<40 || screen.Y<40 || screen.X>view.Width-40 || screen.Y>view.Height-40)
                {
                    camera.Fit();
                    camera.ApplyWithoutTransition();
                }
                else view.Update();
            }
            finally
            {
                if(panel!=null && app.ActiveDocument==(_Document)doc)
                {
                    BeginInteraction(panel.Continuing);
                    Resume();
                    panel?.TakeFocus();
                }
                else Pause(false);
            }
        }
        catch(Exception ex)
        {
            Forms.MessageBox.Show(this,ex.Message,"Routing",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
        }
        finally { creating=false; }
    }

    private void OnDeactivate(_Document document,EventTimingEnum timing,NameValueMap context,out HandlingCodeEnum handling)
    {
        handling = HandlingCodeEnum.kEventNotHandled;
        if (interaction != null && timing == EventTimingEnum.kBefore) Pause(true);
    }

    private void OnClose(_Document document,string name,EventTimingEnum timing,NameValueMap context,out HandlingCodeEnum handling)
    {
        handling = HandlingCodeEnum.kEventNotHandled;
        if (panel != null && timing == EventTimingEnum.kBefore && home != null && document == (_Document)home) Finish(true);
    }

    private void Closed(object? sender, Forms.FormClosedEventArgs args) => Finish(true);
    private void Terminated() => Pause(false);

    private void EndInteraction(bool stopCommand)
    {
        if (interaction==null) return;
        var current = interaction;
        interaction = null;
        arrow = null;
        var events=selection;
        selection = null;
        if(events!=null) Disconnect(()=>events.OnSelect -= Selected);
        Disconnect(()=>current.OnResume -= Resume);
        Disconnect(()=>current.OnTerminate -= Terminated);
        if (stopCommand) current.Stop();
    }

    private void Finish(bool stopCommand)
    {
        if (stopping) return;
        stopping = true;
        try { EndInteraction(stopCommand); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        finally
        {
            if (panel != null)
            {
                panel.FinishRequested-=CompleteRoute;
                    panel.FormClosed -= Closed;
                panel.FlipRequested -= Flip;
                panel.PreviewChanged -= Resume;
                panel.OletRequested -= PlaceOlet;
                panel.Activated -= Returned;
                panel.CreateRequested -= Create;
                panel.CenterRequested -= Browse;
                panel.UndoRequested -= Undo;
                    panel.PlaceRequested -= Place;
                Disconnect(panel.Dispose);
            }
            panel = null;
            bool unsaved=run?.Unsaved==true;
            try { run?.Dispose(); }
            catch(Exception ex) { Forms.MessageBox.Show(this,ex.Message,"Save route assembly"); }
            if(unsaved) Disconnect(()=>app.StatusBarText="The route had unsaved changes before you continued it. Save the assembly to keep them.");
            run=null;
            port = null;
            home = null;
            selection = null;
            arrow = null;
            interaction = null;
            stopping = false;
        }
    }

    private static void Disconnect(Action detach)
    {
        try { detach(); }
        catch(Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
    }

    public void Deactivate()
    {
        Disconnect(()=>Finish(true));
        if(documentEvents!=null) Disconnect(()=>{ documentEvents.OnDeactivateDocument -= OnDeactivate; documentEvents.OnCloseDocument -= OnClose; });
        if(ribbonEvents!=null) Disconnect(()=>ribbonEvents.OnResetRibbonInterface -= ResetRibbon);
        if(showLibrary!=null) Disconnect(()=>showLibrary.OnExecute-=ShowLibrary);
        if(updateCenter!=null) Disconnect(()=>updateCenter.OnExecute-=UpdateCenter);
        library=null;
        UnregisterEditors();
        if(command!=null) Disconnect(()=>command.OnExecute -= Start);
        documentEvents = null!;
        ribbonEvents = null!;
        command = null!;
        app = null!;
        // Lets go of every Inventor object when the add-in unloads. Releasing them one by one is not safe here, because
        // .NET shares one wrapper per COM object with the other add-ins in this process. See SECURITY.md.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    public object? Automation => null;
    public void ExecuteCommand(int commandID) { }
}
