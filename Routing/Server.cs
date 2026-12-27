using System;
using System.IO;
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
    private PreviewPanel? panel;
    private Connection? port;
    private ContentCatalog? catalog;
    private RouteRun? run;
    private bool stopping;
    private FinishSources sources=new();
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

    private RoutingLibrary? library;
    private ButtonDefinition updateCenter=null!,customLibrary=null!;
    private void ManageCustom(NameValueMap context)
    {
        if(panel!=null || creating)return;
        creating=true;
        try{using var box=new CustomLibrary(Library(),false);box.ShowDialog(this);}
        catch(Exception ex){ShowError(ex);}
        finally{creating=false;}
    }
    private RoutingLibrary Library()
    {
        catalog??=new ContentCatalog(app);
        var key=catalog.ProjectCache() ?? throw new InvalidOperationException("Choose an active Inventor project before using Routing Library.");
        if(library?.Key!=key) library=new RoutingLibrary(app,key);
        return library;
    }
    private void UpdateCenter(NameValueMap context)
    {
        if(panel!=null || creating) return;
        creating=true;
        try
        {
            var lib=Library();
            if(lib.Ensure(this,true))
            {
                catalog=null;
                app.StatusBarText=$"Routing library updated. {lib.Families.Length:N0} families.";
            }
        }
        catch(Exception ex){ShowError(ex);}
        finally {creating=false;}
    }

    private void Register()
    {
        command = Button("Route Start","Start",
            "Choose a Straight or fitting and continue at the free end.");
        command.OnExecute += Start;
        customLibrary=Button("Custom Library","CustomLibrary","Choose or update a custom component folder for Insert Inline.");
        customLibrary.OnExecute+=ManageCustom;
        updateCenter=Button("Update Content Center","UpdateCenter","Rebuild the active project's Routing library.");
        updateCenter.OnExecute+=UpdateCenter;
        RegisterEditors();
        ribbonEvents = app.UserInterfaceManager.UserInterfaceEvents;
        ribbonEvents.OnResetRibbonInterface += ResetRibbon;
        documentEvents = app.ApplicationEvents;
        documentEvents.OnDeactivateDocument += OnDeactivate;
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
        foreach(var button in new[]{command,editPart,changeSize,insertInline,reroute,updateCenter,customLibrary})
        {
            bool present=false;
            foreach(CommandControl item in group.CommandControls)
                if(item.InternalName==button.InternalName) { present=true; break; }
            if(!present) group.CommandControls.AddButton(button,button==command,true);
        }
    }

    private void Start(NameValueMap context) => StartRun(null,null);

    private void StartRun(RouteRun? existing,Connection? start)
    {
        if (interaction != null || stopping || (creating && existing==null)) return;
        try
        {
            if (app.ActiveDocument is not AssemblyDocument doc || app.ActiveEditDocument != app.ActiveDocument)
                throw new InvalidOperationException("Start Routing from the top-level assembly.");
            var set = doc.SelectSet;
            object? previous = set.Count==1 ? set[1] : null;
            run=existing;
            port=start;
            BeginInteraction(existing!=null);
            if (interaction==null) return;
            sources=new FinishSources();
            panel = new PreviewPanel(new Expressions(doc));
            panel.FinishRequested+=CompleteRoute;
            panel.SourcesRequested+=EditSources;
            panel.FlipRequested += Flip;
            panel.PreviewChanged += Resume;
            panel.CreateRequested += Create;
            panel.BrowseRequested += Browse;
            panel.UndoRequested += Undo;
            panel.PlaceRequested += Place;
            panel.FormClosed += Closed;
            var area = Forms.Screen.FromHandle(new IntPtr(app.MainFrameHWND)).WorkingArea;
            panel.Left = Math.Max(area.Left,Math.Min(area.Right,app.Left+app.Width)-panel.Width-36);
            panel.Top = Math.Max(area.Top,Math.Min(area.Bottom-panel.Height,app.Top+190));
            panel.Show(this);
            if(start!=null) { panel.Display(start,true); Resume(); }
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
            "Choose a Straight or fitting. Finish or Esc keeps placed parts." :
            "Select a circular edge and confirm the arrow. Esc to close.";
        interaction.Start();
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
            port = Connection.Read(edge);
            panel?.Display(port,false);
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
        if(drawing || stopping || interaction==null || panel==null || port==null)return;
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
        port?.Flip();
        Resume();
    }

    private void EditSources() => WithAssembly(port,(doc,current,palette)=>
    {
        sources.Index=Library();
        sources.Edit(palette,app,current,catalog!);
        return null;
    });

    private void CompleteRoute()
    {
        if(stopping || creating || panel==null || run==null)return;
        creating=true;
        string notice="";
        bool failed=false;
        AssemblyDocument? reviewDocument=null;
        var review=new System.Collections.Generic.List<(string Name,string Reason,object[] Edges)>();
        try
        {
            EndInteraction(true);
            run.Update(true);
            if(run.Unavailable>0)notice=$"Kept {run.Unavailable} fittings with unavailable references. ";
            if(run.Pending.Count>0)
            {
                using var dialog=new FinishDialog(run,catalog??=new ContentCatalog(app),sources);
                dialog.ShowDialog(panel);
                notice+=dialog.Notice;
                run.Update(true);
                reviewDocument=(AssemblyDocument)app.ActiveDocument;
                foreach(var failure in dialog.Failures)
                {
                    object[] edges=Array.Empty<object>();
                    try { edges=run.MatingEdges(failure.Name); }
                    catch(Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
                    review.Add((failure.Name,failure.Reason,edges));
                }
                app.StatusBarText=$"Routing — {dialog.Changed} library replacements. "+notice;
            }
        }
        catch(Exception ex){failed=true;notice="Check the route before closing. "+ex.Message;}
        finally
        {
            creating=false;
            Finish(false);
            Disconnect(() =>
            {
                if (app.CommandManager.ActiveCommand == "Routing.Start")
                    app.CommandManager.StopActiveCommand();
            });
        }
        if(failed)Forms.MessageBox.Show(this,notice,"Routing",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);
        else if(reviewDocument!=null && review.Count>0)
            Disconnect(()=>new FinishReview(reviewDocument,review).Show(this));
        else if(notice.Length>0)Disconnect(()=>FinishDialog.Warn(this,notice));
    }

    private void Browse(string kind) => WithAssembly(port,(doc,current,palette)=>
    {
        var lib=Library();
        if(!lib.Ensure(palette))return null;
        sources.Index=lib;
        using var browser=new FittingPicker(lib,catalog!,kind,current,run?.Organization??RouteRun.ReadOrganization(current));
        if(browser.ShowDialog(palette)!=Forms.DialogResult.OK)return null;
        current.CheckedEdge();
        if(browser.Fabricate)palette.Fabricate(kind);
        else if(browser.Selected!=null)palette.DisplayMember(browser.Selected);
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
            app.StatusBarText="Route removed. Saved files retained. Choose a new name or leave it blank.";
        }
        return prior;
    });

    private string? ChooseComponent(Forms.IWin32Window owner)
    {
        using var dialog=new CustomLibrary(Library(),true);
        return dialog.ShowDialog(owner)==Forms.DialogResult.OK ? dialog.Selected : null;
    }

    private void Place(CatalogPlacement plan) => Append(plan.Source,r=>r.Add(plan,panel?.FittingType??""));
    private void Create(Segment segment) => Append(segment.Inlet,r=>r.Add(segment));

    private void Append(Connection source,Func<RouteRun,Connection> place) => WithAssembly(source,(doc,_,palette)=>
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
                return next;
            }
            catch { created.Dispose(); throw; }
        }
        return place(run);
    });

    private void WithAssembly(Connection? expected,Func<AssemblyDocument,Connection,PreviewPanel,Connection?> action)
    {
        if(creating || stopping || expected==null || expected!=port || !expected.CanCreate || panel==null) return;
        creating=true;
        try
        {
            if(app.ActiveDocument is not AssemblyDocument doc || app.ActiveEditDocument!=app.ActiveDocument)
                throw new InvalidOperationException("Return to the top-level assembly and select the connection again.");
            EndInteraction(true);
            try
            {
                expected.CheckedEdge();
                var outlet=action(doc,expected,panel);
                if(panel==null || outlet==null) return;
                port=outlet;
                panel.CanUndo=run?.CanUndo==true;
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
                }
                else Finish(false);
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
        if (interaction != null && timing == EventTimingEnum.kBefore) Finish(true);
    }

    private void Closed(object? sender, Forms.FormClosedEventArgs args) => Finish(true);
    private void Terminated() => Finish(false);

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
                panel.SourcesRequested-=EditSources;
                panel.FormClosed -= Closed;
                panel.FlipRequested -= Flip;
                panel.PreviewChanged -= Resume;
                panel.CreateRequested -= Create;
                panel.BrowseRequested -= Browse;
                panel.UndoRequested -= Undo;
                panel.PlaceRequested -= Place;
                Disconnect(panel.Dispose);
            }
            panel = null;
            sources=new FinishSources();
            try { run?.Dispose(); }
            catch(Exception ex) { Forms.MessageBox.Show(this,ex.Message,"Save route assembly"); }
            run=null;
            port = null;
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
        catalog=null;
        if(documentEvents!=null) Disconnect(()=>documentEvents.OnDeactivateDocument -= OnDeactivate);
        if(ribbonEvents!=null) Disconnect(()=>ribbonEvents.OnResetRibbonInterface -= ResetRibbon);
        if(customLibrary!=null) Disconnect(()=>customLibrary.OnExecute-=ManageCustom);
        if(updateCenter!=null) Disconnect(()=>updateCenter.OnExecute-=UpdateCenter);
        library=null;
        UnregisterEditors();
        if(command!=null) Disconnect(()=>command.OnExecute -= Start);
        documentEvents = null!;
        ribbonEvents = null!;
        command = null!;
        app = null!;
    }

    public object? Automation => null;
    public void ExecuteCommand(int commandID) { }
}
