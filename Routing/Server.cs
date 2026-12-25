using System;
using System.IO;
using System.Runtime.InteropServices;
using Inventor;
using Path = System.IO.Path;
using Forms = System.Windows.Forms;

namespace Routing;

[ComVisible(true), Guid("C7304D5A-8893-4717-B3FA-5CED37B8BFAA"), ClassInterface(ClassInterfaceType.None)]
public sealed class Server : ApplicationAddInServer, Forms.IWin32Window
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
    private string? routeFolder;
    private bool stopping;
    private bool creating;
    IntPtr Forms.IWin32Window.Handle => new(app.MainFrameHWND);

    public void Activate(ApplicationAddInSite site, bool firstTime)
    {
        app = site.Application;
        command = app.CommandManager.ControlDefinitions.AddButtonDefinition(
            "Route Start","Routing.Start",CommandTypesEnum.kShapeEditCmdType,Client,
            "Route connected straight spools and adjustable elbows from a circular edge.");
        command.OnExecute += Start;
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
        foreach (CommandControl item in group.CommandControls)
            if (item.InternalName == command.InternalName) return;
        group.CommandControls.AddButton(command,false,true);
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
            panel.FormClosed += Closed;
            var area = Forms.Screen.FromHandle(new IntPtr(app.MainFrameHWND)).WorkingArea;
            panel.Left = Math.Max(area.Left,Math.Min(area.Right,app.Left+app.Width)-panel.Width-36);
            panel.Top = Math.Max(area.Top,Math.Min(area.Bottom-panel.Height,app.Top+190));
            panel.Show(this);
            if (previous != null) Inspect(previous,app.ActiveView);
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
            "Add a spool or elbow. Finish or Esc ends routing and keeps placed parts." :
            "Select a circular edge, confirm the arrow and enter the length. Esc to close.";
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
        panel.Legend(arrow.Show(port,view,panel.Preview));
    }

    private void Reject(string error,View view)
    {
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

    private void Create(Segment segment)
    {
        if (creating || stopping || port != segment.Inlet || !port.CanCreate || panel == null) return;
        creating = true;
        try
        {
            if (app.ActiveDocument is not AssemblyDocument doc || app.ActiveEditDocument != app.ActiveDocument)
                throw new InvalidOperationException("Return to the top-level assembly and select the connection again.");
            string? folder = routeFolder ?? Path.GetDirectoryName(doc.FullFileName);
            string path;
            if (!string.IsNullOrEmpty(folder))
                path = RouteBuilder.NextPath(folder,segment.Prefix);
            else
            {
                using var picker = new Forms.SaveFileDialog {
                    Title="Save first spool", Filter="Inventor part (*.ipt)|*.ipt",
                    DefaultExt="ipt", FileName="Spool-001.ipt", RestoreDirectory=true
                };
                if (picker.ShowDialog(panel) != Forms.DialogResult.OK) return;
                path = picker.FileName;
            }

            if (port != segment.Inlet || app.ActiveDocument != (_Document)doc)
                throw new InvalidOperationException("The active connection changed. Select the edge again.");
            // Inventor can terminate the selection interaction when a part is inserted.
            // Keep the same modeless panel while the document transaction runs.
            EndInteraction(true);
            try
            {
                var outlet = new RouteBuilder(app).Create(doc,segment,path);
                if (panel==null) return;
                routeFolder = Path.GetDirectoryName(path);
                port = outlet;
                panel.Display(outlet,true);
                var view = app.ActiveView;
                var p = outlet.Center;
                var camera = view.Camera;
                var screen = camera.ModelToViewSpace(app.TransientGeometry.CreatePoint(p.X,p.Y,p.Z));
                if (screen.X<40 || screen.Y<40 || screen.X>view.Width-40 || screen.Y>view.Height-40)
                {
                    camera.Fit();
                    camera.ApplyWithoutTransition();
                }
                else view.Update();
            }
            finally
            {
                if (panel!=null && app.ActiveDocument==(_Document)doc)
                {
                    BeginInteraction(panel.Continuing);
                    Resume();
                }
                else Finish(false);
            }
        }
        catch (Exception ex)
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
                panel.Dispose();
            }
            panel = null;
            routeFolder = null;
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
        command.OnExecute -= Start;
        documentEvents = null!;
        ribbonEvents = null!;
        command = null!;
        app = null!;
    }

    public object? Automation => null;
    public void ExecuteCommand(int commandID) { }
}
