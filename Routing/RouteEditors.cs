using System;
using System.Linq;
using Inventor;
using Forms=System.Windows.Forms;

namespace Routing;

public sealed partial class Server
{
    private UserInputEvents input=null!;
    private ButtonDefinition editPart=null!,changeSize=null!,insertInline=null!,reroute=null!;
    private enum Operation { Edit, Size, Insert, Reroute }

    private ButtonDefinition Button(string title,string id,string help) =>
        app.CommandManager.ControlDefinitions.AddButtonDefinition(title,"Routing."+id,
            CommandTypesEnum.kShapeEditCmdType,Client,help,help,RibbonIcons.Make(id,16),RibbonIcons.Make(id,32));

    private void RegisterEditors()
    {
        reroute=Button("Reroute From","Reroute","Keep the selected part and replace downstream components in this route.");
        reroute.OnExecute+=RerouteSelected;
        editPart=Button("Edit Route Part","Edit","Edit a routed Straight, elbow, reducer or Content Center member.");
        changeSize=Button("Change Size","Size","Choose another row in the selected Content Center family.");
        insertInline=Button("Insert Inline","Inline","Insert a component at the joint after a routed Straight.");
        editPart.OnExecute+=EditSelected;
        changeSize.OnExecute+=SizeSelected;
        insertInline.OnExecute+=InsertSelected;
        input=app.CommandManager.UserInputEvents;
        input.OnDoubleClick+=DoubleClick;
    }

    private void UnregisterEditors()
    {
        if(reroute!=null) Disconnect(()=>reroute.OnExecute-=RerouteSelected);
        if(input!=null) Disconnect(()=>input.OnDoubleClick-=DoubleClick);
        if(editPart!=null) Disconnect(()=>editPart.OnExecute-=EditSelected);
        if(changeSize!=null) Disconnect(()=>changeSize.OnExecute-=SizeSelected);
        if(insertInline!=null) Disconnect(()=>insertInline.OnExecute-=InsertSelected);
        input=null!;
        editPart=changeSize=insertInline=reroute=null!;
    }

    private void RerouteSelected(NameValueMap _) => SelectedPart(Operation.Reroute);
    private void EditSelected(NameValueMap _) => SelectedPart(Operation.Edit);
    private void SizeSelected(NameValueMap _) => SelectedPart(Operation.Size);
    private void InsertSelected(NameValueMap _) => SelectedPart(Operation.Insert);

    private static ComponentOccurrence? Native(object entity)
    {
        var item=entity switch {
            FaceProxy f=>f.ContainingOccurrence,
            EdgeProxy edge=>edge.ContainingOccurrence,
            ComponentOccurrence occurrence=>occurrence,
            _=>null
        };
        if(item is ComponentOccurrenceProxy proxy) item=proxy.NativeObject;
        return item;
    }

    private static string Kind(ComponentOccurrence? item)
    {
        if(item==null || item.Suppressed || !RouteInfo.Marked(item.AttributeSets)) return "";
        if(item.Parent.Document is not AssemblyDocument route || !RouteInfo.Marked(route.AttributeSets)) return "";
        return RouteInfo.Read(item,"Kind");
    }

    private void DoubleClick(ObjectsEnumerator selected,SelectionDeviceEnum device,MouseButtonEnum button,
        ShiftStateEnum keys,Point point,Point2d screen,View view,NameValueMap context,out HandlingCodeEnum handling)
    {
        handling=HandlingCodeEnum.kEventNotHandled;
        if(panel!=null || creating || stopping || button!=MouseButtonEnum.kLeftMouseButton ||
            keys!=ShiftStateEnum.kShiftStateNone) return;
        try
        {
            if(selected==null || selected.Count!=1) return;
            if(app.ActiveDocument is not AssemblyDocument top || app.ActiveEditDocument!=app.ActiveDocument) return;
            var item=Native(selected[1]);
            if(item!=null && !item.Suppressed &&
                item.Definition is AssemblyComponentDefinition assembly && RouteInfo.Marked(((AssemblyDocument)assembly.Document).AttributeSets))
            {
                handling=HandlingCodeEnum.kEventHandled;
                ComponentOccurrence? hit=null;
                if(point!=null && device==SelectionDeviceEnum.kGraphicsWindowSelection)
                {
                    try
                    {
                        var filters=new[]{SelectionFilterEnum.kPartFaceFilter};
                        var hits=top.ComponentDefinition.FindUsingPoint(point,ref filters,0.0001,true);
                        var parts=hits.Cast<object>().Select(Native).Where(p=>p!=null && p.Parent==assembly).Distinct().ToArray();
                        if(parts.Length==1) hit=parts[0];
                    }
                    catch(System.Runtime.InteropServices.COMException) { /* Offer the list below. */ }
                }
                if(hit==null)
                {
                    var parts=assembly.Occurrences.Cast<ComponentOccurrence>()
                        .Where(p=>Kind(p) is "Straight" or "Reducer" or "Elbow" or "Content").ToArray();
                    using var dialog=new RouteDialog(top,"Edit "+item.Name,380);
                    int index=dialog.Choose(this,"Choose a route part to edit",parts.Select(p=>p.Name).ToArray());
                    if(index<0) return;
                    hit=parts[index];
                }
                item=hit;
            }
            if(Kind(item) is not ("Straight" or "Reducer" or "Elbow" or "Content")) return;
            handling=HandlingCodeEnum.kEventHandled;
            Edit(top,item!,Operation.Edit);
        }
        catch(Exception ex)
        {
            if(handling==HandlingCodeEnum.kEventHandled) ShowError(ex);
        }
    }

    private void SelectedPart(Operation operation)
    {
        if(creating || stopping) return;
        try
        {
            if(panel!=null) throw new InvalidOperationException("Finish the current run before editing it.");
            if(app.ActiveDocument is not AssemblyDocument top || app.ActiveEditDocument!=app.ActiveDocument) return;
            object? selection=top.SelectSet.Count==1 ? top.SelectSet[1] : null;
            var item=selection==null ? null : Native(selection);
            if(Kind(item)=="")
            {
                var picked=app.CommandManager.Pick(SelectionFilterEnum.kAssemblyLeafOccurrenceFilter,
                    operation==Operation.Insert ? "Pick the Straight before the joint." : "Pick a routed part.");
                if(picked==null) return;
                item=Native(picked);
            }
            if(Kind(item)=="") throw new InvalidOperationException("Select an individual component in a Routing assembly.");
            Edit(top,item!,operation);
        }
        catch(Exception ex) { ShowError(ex); }
    }

    private void ShowError(Exception ex) =>
        Forms.MessageBox.Show(this,ex.Message,"Routing",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Warning);

    private void Edit(AssemblyDocument top,ComponentOccurrence item,Operation operation)
    {
        creating=true;
        try
        {
            var route=(AssemblyDocument)item.Parent.Document;
            if(!route.IsModifiable || !top.IsModifiable)
                throw new InvalidOperationException("Check out the route and make sure it can be edited.");
            if(operation==Operation.Reroute) { Restart(top,route,item); return; }
            string kind=Kind(item);
            if(operation==Operation.Insert)
            {
                if(kind!="Straight") throw new InvalidOperationException("Select the Straight immediately before the joint.");
                InsertAtJoint(top,route,item);
            }
            else if(kind=="Content") ResizeMember(top,route,item);
            else if(operation==Operation.Size) throw new InvalidOperationException("Select a routed Content Center member.");
            else if(kind is "Straight" or "Elbow" or "Reducer") EditDimensions(top,route,item,kind);
            else throw new InvalidOperationException("Edit this external component in its source document.");
        }
        finally { creating=false; }
    }

    private bool Modify(AssemblyDocument top,AssemblyDocument route,string name,Action change,Func<bool>? confirm=null)
    {
        int existing=route.ComponentDefinition.Constraints.Count;
        var attached=top==route ? Array.Empty<AssemblyConstraint>() :
            top.ComponentDefinition.Constraints.Cast<AssemblyConstraint>().Where(c=>!c.Suppressed &&
                c.HealthStatus==HealthStatusEnum.kUpToDateHealth).ToArray();
        var tx=app.TransactionManager.StartTransaction((_Document)route,name);
        try
        {
            change();
            if(!route.Update2(false) || (route!=top && !top.Update2(false)) ||
                route.ComponentDefinition.Constraints.Count<existing ||
                attached.Any(c=>c.HealthStatus!=HealthStatusEnum.kUpToDateHealth) ||
                route.ComponentDefinition.Constraints.Cast<AssemblyConstraint>().Any(c=>!c.Suppressed &&
                    c.HealthStatus!=HealthStatusEnum.kUpToDateHealth))
                throw new InvalidOperationException("The change could not be solved. Check the connected components and constraints.");
            if(confirm!=null && !confirm()) { tx.Abort(); return false; }
            tx.End();
        }
        catch { tx.Abort(); throw; }
        app.ActiveView.Update();
        return true;
    }

    private void EditDimensions(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence item,string kind)
    {
        var def=(PartComponentDefinition)item.Definition;
        var part=(PartDocument)def.Document;
        if(!part.IsModifiable || def.IsContentMember) throw new InvalidOperationException("The part is not editable.");
        if((part.ReferencingDocuments.Count>1 || route.ComponentDefinition.Occurrences.AllReferencedOccurrences[part].Count>1)
            && Forms.MessageBox.Show(this,"This part is shared. Apply the edit to all of its occurrences?",
                "Edit shared part",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Warning,
                Forms.MessageBoxDefaultButton.Button2)!=Forms.DialogResult.Yes) return;
        string key=kind=="Elbow" ? "BendRadius" : kind+"Length";
        var parameter=def.Parameters[key];
        using var dialog=new RouteDialog(top,"Edit "+item.Name,kind=="Elbow" ? 270 : 220);
        var length=dialog.Measure(kind=="Elbow" ? "Centerline radius (mm)" : "Length (mm)",(double)parameter.Value*10);
        var angle=kind=="Elbow" ? dialog.Measure("Bend angle (°)",(double)def.Parameters["BendAngle"].Value*180/Math.PI) : null;
        if(dialog.ShowDialog(this)!=Forms.DialogResult.OK) return;
        double size=dialog.Positive(length)/10;
        double degrees=angle==null ? 0 : dialog.Positive(angle,"deg");
        if(angle!=null && (degrees>180 || size<=(double)def.Parameters["ElbowOD"].Value/2))
            throw new ArgumentException("Use an angle up to 180° and a radius greater than half the OD.");
        Modify(top,route,"Edit "+kind,()=>{
            parameter.Value=size;
            if(angle!=null) def.Parameters["BendAngle"].Value=degrees*Math.PI/180;
            if(!part.Update2(false) || def.SurfaceBodies.Count!=1 || !def.SurfaceBodies[1].IsSolid)
                throw new InvalidOperationException("The edited part failed to regenerate.");
        });
    }

    private void ResizeMember(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence item)
    {
        string id=RouteInfo.Read(item,"Family");
        if(string.IsNullOrEmpty(id) || app.ContentCenter.GetContentObject(id) is not ContentFamily family)
            throw new InvalidOperationException("The original Content Center family is unavailable in this project.");
        using var dialog=new RouteDialog(top,"Change Size",430);
        var row=dialog.SelectSize(this,new CatalogFamily(family,""),RouteInfo.Read(item,"Row"));
        if(row==null) return;
        using var lookup=new ContentCatalog(app);
        var member=CatalogBrowser.Retrieve(this,lookup,row);
        if(member==null) return;
        member.VerifyFile();
        if(string.Equals(member.FileName,((PartDocument)item.Definition.Document).FullFileName,StringComparison.OrdinalIgnoreCase)) return;
        bool ConfirmSize()
        {
            foreach(var joint in item.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>().Where(j=>!j.Suppressed))
            {
                var a=Connection.Read(joint.EntityOne,true);
                var b=Connection.Read(joint.EntityTwo,true);
                if(!a.CanCreate || !b.CanCreate) throw new InvalidOperationException("Cannot verify the new mating ends.");
                if(Connection.MatchingOD(a.OD!.Value,b.OD!.Value)) continue;
                return Forms.MessageBox.Show(this,$"OD MISMATCH   {a.OD*10:0.###} mm → {b.OD*10:0.###} mm. Keep this size anyway?",
                    "Routing — Check joint",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Warning,
                    Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.Yes;
            }
            return true;
        }
        if(!Modify(top,route,"Change Size",()=>{
            item.Replace2(member.FileName,false,false,false);
            if(!string.Equals(((PartDocument)item.Definition.Document).FullFileName,member.FileName,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Inventor could not replace the selected member.");
            RouteInfo.Mark(item,"Content",member);
        },ConfirmSize)) return;
        app.StatusBarText="Size changed. Verify mating diameters, specifications and clearances before saving.";
    }

    private void InsertAtJoint(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence straight)
    {
        var joints=straight.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>()
            .Where(c=>!c.Suppressed && c.EntityOne is EdgeProxy e && e.ContainingOccurrence==straight).ToArray();
        if(joints.Length!=1 || !joints[0].AxesOpposed || Math.Abs((double)joints[0].Distance.Value)>1e-5)
            throw new InvalidOperationException("Choose a Straight with one outgoing face-to-face connection.");
        var joint=joints[0];
        var source=Connection.Read(joint.EntityOne);
        if(!source.CanCreate) throw new InvalidOperationException("The selected joint is not a circular Straight outlet.");
        var file=ChooseComponent(this);
        if(file==null) return;
        var member=CatalogMember.OpenComponent(app,file,source);
        using var dialog=new RouteDialog(top,"Insert Inline",440);
        var placement=dialog.Insert(this,source,member,Connection.Read(joint.EntityTwo,true));
        if(placement==null) return;
        Modify(top,route,"Insert inline component",()=>{
            var downstream=joint.EntityTwo;
            var outlet=new RouteBuilder(app).PlaceCatalog(route,placement);
            var converted=joint.ConvertToInsertConstraint2(outlet.CheckedEdge(),downstream,true,0d,joint.LockRotation);
            if(!route.Update2(false) || converted.HealthStatus!=HealthStatusEnum.kUpToDateHealth)
                throw new InvalidOperationException("The downstream joint could not be reconnected.");
            var next=Connection.Read(converted.EntityTwo,true);
            if(!next.CanCreate || (next.Center-outlet.Center).Length>1e-5 || (next.Direction+outlet.Direction).Length>1e-5)
                throw new InvalidOperationException("The downstream inlet does not match the new outlet.");
        });
    }
}