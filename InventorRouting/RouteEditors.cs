using System;
using System.Linq;
using Inventor;
using Forms=System.Windows.Forms;

namespace Routing;

public sealed partial class Server
{
    private UserInputEvents input=null!;
    private ButtonDefinition editPart=null!,insertInline=null!,reroute=null!;
    private enum Operation { Edit, Insert, Reroute }

    private ButtonDefinition Button(string title,string id,string help) =>
        app.CommandManager.ControlDefinitions.AddButtonDefinition(title,"Routing."+id,
            CommandTypesEnum.kShapeEditCmdType,Client,help,help,RibbonIcons.Make(id,16),RibbonIcons.Make(id,32));

    private void RegisterEditors()
    {
        reroute=Button("Reroute From","Reroute","Keep the selected part and replace downstream components in this route.");
        reroute.OnExecute+=RerouteSelected;
        editPart=Button("Edit Route Part","Edit","Change the dimensions of a routed part, or the size of a Content Center part.");
        insertInline=Button("Insert Inline","Inline","Insert a component at the joint after a routed Straight.");
        editPart.OnExecute+=EditSelected;
        insertInline.OnExecute+=InsertSelected;
        input=app.CommandManager.UserInputEvents;
        input.OnDoubleClick+=DoubleClick;
    }

    private void UnregisterEditors()
    {
        if(reroute!=null) Disconnect(()=>reroute.OnExecute-=RerouteSelected);
        if(input!=null) Disconnect(()=>input.OnDoubleClick-=DoubleClick);
        if(editPart!=null) Disconnect(()=>editPart.OnExecute-=EditSelected);
        if(insertInline!=null) Disconnect(()=>insertInline.OnExecute-=InsertSelected);
        input=null!;
        editPart=insertInline=reroute=null!;
    }

    private void RerouteSelected(NameValueMap _) => SelectedPart(Operation.Reroute);
    private void EditSelected(NameValueMap _) => SelectedPart(Operation.Edit);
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

    // The dimensions that Edit Route Part offers, with their names in the part file.
    private static readonly System.Collections.Generic.Dictionary<string,(string Name,string Label)[]> Dimensions=new()
    {
        ["Straight"]=new[]{("StraightLength","Length (mm)")},
        ["Elbow"]=new[]{("BendRadius","Centerline radius (mm)"),("BendAngle","Bend angle (°)"),("ElbowStraight","Straight ends (mm)")},
        ["Reducer"]=new[]{("ReducerLength","Axial length (mm)")},
        ["Tee"]=new[]{("TeeLength","Run length (mm)"),("BranchHeight","Branch height (mm)")},
        ["Flange"]=new[]{("FlangeLength","Overall length (mm)"),("FlangeThickness","Flange thickness (mm)")},
        ["Gasket"]=new[]{("GasketThickness","Thickness (mm)")}
    };
    private static readonly string[] Known=Dimensions.Keys.Append("Content").Append("Inline").ToArray();
    private static bool Editable(string kind)=>kind=="Content" || Dimensions.ContainsKey(kind);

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
                        .Where(p=>Editable(Kind(p))).ToArray();
                    using var dialog=new RouteDialog(top,"Edit "+item.Name,380);
                    int index=dialog.Choose(this,"Choose a route part to edit",parts.Select(p=>p.Name).ToArray());
                    if(index<0) return;
                    hit=parts[index];
                }
                item=hit;
            }
            if(!Editable(Kind(item))) return;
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
            else if(Dimensions.ContainsKey(kind)) EditDimensions(top,route,item,kind);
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
        var named=def.Parameters.Cast<Parameter>().GroupBy(p=>p.Name).ToDictionary(g=>g.Key,g=>g.First());
        var choices=Dimensions[kind].Where(d=>named.ContainsKey(d.Name)).ToArray();
        double Now(string name)=>named.TryGetValue(name,out var p) ? (double)p.Value : 0;
        using var dialog=new RouteDialog(top,"Edit "+item.Name,170+52*choices.Length);
        var boxes=choices.Select(d=>dialog.Measure(d.Label,d.Name=="BendAngle" ? Now(d.Name)*180/Math.PI : Now(d.Name)*10)).ToArray();
        if(dialog.ShowDialog(this)!=Forms.DialogResult.OK) return;
        // Inventor stores centimetres and radians.
        var next=choices.Select((d,i)=>(d.Name,Value:d.Name=="BendAngle" ? dialog.Positive(boxes[i],"deg")*Math.PI/180 : dialog.Positive(boxes[i])/10))
            .ToDictionary(v=>v.Name,v=>v.Value);
        double New(string name)=>next.TryGetValue(name,out double v) ? v : Now(name);
        string? wrong=kind switch
        {
            "Elbow" when New("BendAngle")>Math.PI+1e-9 || New("BendRadius")<=Now("ElbowOD")/2 => "Use an angle up to 180° and a radius greater than half the OD.",
            "Tee" when New("TeeLength")<=Now("BranchOD") || New("BranchHeight")<=Now("TeeOD")/2 => "The run must be longer than the branch OD, and the branch higher than half the run OD.",
            "Flange" when New("FlangeThickness")>=New("FlangeLength") => "The flange thickness must be smaller than the length.",
            _=>null
        };
        if(wrong!=null) throw new ArgumentException(wrong);
        Modify(top,route,"Edit "+kind,()=>{
            foreach(var (name,value) in next) if(Math.Abs(Now(name)-value)>1e-9) named[name].Value=value;
            if(!part.Update2(false) || def.SurfaceBodies.Count!=1 || !def.SurfaceBodies[1].IsSolid)
                throw new InvalidOperationException("The edited part failed to regenerate.");
        });
    }

    private void ResizeMember(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence item)
    {
        string id=RouteInfo.Read(item,"Family");
        if(id.Length==0 || !Saved().Families.Any(f=>f.Id==id && f.Ready))
            throw new InvalidOperationException("This family is not in the saved list. Click Update Content Center first.");
        using var picker=new CenterPicker(Saved(),"Change size",0,null,id);
        if(picker.ShowDialog(this)!=Forms.DialogResult.OK || picker.Selected is not var (family,row)) return;
        var member=CenterPicker.Retrieve(app,family.Id,row);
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