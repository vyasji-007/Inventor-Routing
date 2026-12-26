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
    private Forms.Timer? scanTimer;
    private RouteRun? run;
    private bool stopping;
    private bool creating;
    IntPtr Forms.IWin32Window.Handle => new(app.MainFrameHWND);

    public void Activate(ApplicationAddInSite site, bool firstTime)
    {
        app = site.Application;
        command = app.CommandManager.ControlDefinitions.AddButtonDefinition(
            "Route Start","Routing.Start",CommandTypesEnum.kShapeEditCmdType,Client,
            "Use Content Center or Custom/Fabricated parts and continue from each free end.");
        command.OnExecute += Start;
        RegisterEditors();
        ribbonEvents = app.UserInterfaceManager.UserInterfaceEvents;
        ribbonEvents.OnResetRibbonInterface += BuildRibbon;
        documentEvents = app.ApplicationEvents;
        documentEvents.OnDeactivateDocument += OnDeactivate;
        BuildRibbon(null);
    }

    private void BuildRibbon(NameValueMap? context)
    {
        var tab = app.UserInterfaceManager.Ribbons["Assembly"].RibbonTabs["id_TabAssemble"];
        RibbonPanel? group = null;
        foreach (RibbonPanel item in tab.RibbonPanels)
            if (item.InternalName == PanelName) { group = item; break; }
        group ??= tab.RibbonPanels.Add("Routing",PanelName,Client);
        foreach(var button in new[]{command,editPart,changeSize,insertInline})
        {
            bool present=false;
            foreach(CommandControl item in group.CommandControls)
                if(item.InternalName==button.InternalName) { present=true; break; }
            if(!present) group.CommandControls.AddButton(button,false,true);
        }
    }

    private void Start(NameValueMap context)
    {
        if (interaction != null || stopping || creating) return;
        if (app.ActiveDocument is not AssemblyDocument doc || app.ActiveEditDocument != app.ActiveDocument)
        {
            app.StatusBarText = "Start Routing from the top-level assembly.";
            return;
        }
        try
        {
            var set = doc.SelectSet;
            object? previous = set.Count==1 ? set[1] : null;
            BeginInteraction(false);
            if (interaction==null) return;
            panel = new PreviewPanel();
            panel.FlipRequested += Flip;
            panel.PreviewChanged += Resume;
            panel.CreateRequested += Create;
            panel.BrowseRequested += Browse;
            panel.ComponentRequested += BrowseComponent;
            panel.PlaceRequested += Place;
            panel.FormClosed += Closed;
            var area = Forms.Screen.FromHandle(new IntPtr(app.MainFrameHWND)).WorkingArea;
            panel.Left = Math.Max(area.Left,Math.Min(area.Right,app.Left+app.Width)-panel.Width-36);
            panel.Top = Math.Max(area.Top,Math.Min(area.Bottom-panel.Height,app.Top+190));
            panel.Show(this);
            if (previous != null) Inspect(previous,app.ActiveView);
            if (panel != null)
            {
                catalog=new ContentCatalog(app);
                scanTimer=new Forms.Timer { Interval=15 };
                scanTimer.Tick+=ScanCatalog;
                scanTimer.Start();
            }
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
            "Choose a Content Center or Custom/Fabricated part. Finish or Esc keeps placed parts." :
            "Select a circular edge and confirm the arrow. Esc to close.";
        interaction.Start();
    }

    private void Selected(ObjectsEnumerator entities,SelectionDeviceEnum device,Point point,Point2d screen,View view)
    {
        if (entities.Count>0 && !stopping && !creating && panel?.Continuing==false) Inspect(entities[1],view);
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
        arrow ??= new DirectionArrow(interaction.InteractionGraphics);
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

    private void Resume()
    {
        try { Draw(app.ActiveView); }
        catch (Exception ex) { Reject(ex.Message,app.ActiveView); }
    }

    private void Flip()
    {
        port?.Flip();
        Resume();
    }

    private void ScanCatalog(object? sender,EventArgs args)
    {
        var current=catalog;
        if(current==null || sender!=scanTimer) return;
        scanTimer!.Stop();
        current.ScanSlice();
        if(current!=catalog) return;
        if(!current.Complete) scanTimer.Start();
    }

    private void Browse() => WithAssembly(port,(doc,current,palette)=>
    {
        if(catalog==null) return null;
        using var browser=new CatalogBrowser(catalog,current);
        if(browser.ShowDialog(this)==Forms.DialogResult.OK && browser.Selected!=null)
        {
            current.CheckedEdge();
            palette.DisplayMember(browser.Selected);
        }
        return null;
    });

    private string? ChooseComponent(Forms.IWin32Window owner)
    {
        using var dialog=new Forms.OpenFileDialog {
            Title="Choose a valve, instrument or other inline component",
            Filter="Inventor components (*.ipt, *.iam)|*.ipt;*.iam",RestoreDirectory=true
        };
        return dialog.ShowDialog(owner)==Forms.DialogResult.OK ? dialog.FileName : null;
    }

    private void BrowseComponent() => WithAssembly(port,(doc,current,palette)=>
    {
        var path=ChooseComponent(palette);
        if(path==null) return null;
        var member=CatalogMember.OpenComponent(app,path,current);
        current.CheckedEdge();
        palette.DisplayMember(member);
        return null;
    });

    private void Place(CatalogPlacement plan) => Append(plan.Source,r=>r.Add(plan));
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
                panel.Display(outlet,true);
                run?.Update();
                var view=app.ActiveView;
                var p=outlet.Center;
                var camera=view.Camera;
                var screen=camera.ModelToViewSpace(app.TransientGeometry.CreatePoint(p.X,p.Y,p.Z));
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
        if (selection!=null) selection.OnSelect -= Selected;
        selection = null;
        current.OnResume -= Resume;
        current.OnTerminate -= Terminated;
        if (stopCommand) current.Stop();
    }

    private void Finish(bool stopCommand)
    {
        if (stopping) return;
        stopping = true;
        try { EndInteraction(stopCommand); }
        catch (COMException ex) { System.Diagnostics.Trace.WriteLine(ex); }
        finally
        {
            if (panel != null)
            {
                panel.FormClosed -= Closed;
                panel.FlipRequested -= Flip;
                panel.PreviewChanged -= Resume;
                panel.CreateRequested -= Create;
                panel.BrowseRequested -= Browse;
                panel.ComponentRequested -= BrowseComponent;
                panel.PlaceRequested -= Place;
                panel.Dispose();
            }
            panel = null;
            try { run?.Dispose(); }
            catch(Exception ex) { Forms.MessageBox.Show(this,ex.Message,"Save route assembly"); }
            run=null;
            scanTimer?.Dispose();
            scanTimer = null;
            catalog?.Dispose();
            catalog = null;
            port = null;
            selection = null;
            arrow = null;
            interaction = null;
            stopping = false;
        }
    }

    public void Deactivate()
    {
        Finish(true);
        documentEvents.OnDeactivateDocument -= OnDeactivate;
        ribbonEvents.OnResetRibbonInterface -= BuildRibbon;
        UnregisterEditors();
        command.OnExecute -= Start;
        documentEvents = null!;
        ribbonEvents = null!;
        command = null!;
        app = null!;
    }

    public object? Automation => null;
    public void ExecuteCommand(int commandID) { }
}
