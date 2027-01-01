using System;
using System.Linq;
using Inventor;
using Forms=System.Windows.Forms;

namespace Routing;

public sealed partial class Server
{
    private UserInputEvents input=null!;
    private ButtonDefinition editPart=null!,insertInline=null!,reroute=null!,continueRoute=null!,addOlet=null!;
    private enum Operation { Edit, Insert, Reroute, Continue, Olet }

    private ButtonDefinition Button(string title,string id,string help) =>
        app.CommandManager.ControlDefinitions.AddButtonDefinition(title,"Routing."+id,
            CommandTypesEnum.kShapeEditCmdType,Client,help,help,RibbonIcons.Make(id,16),RibbonIcons.Make(id,32));

    private void RegisterEditors()
    {
        reroute=Button("Reroute From","Reroute","Keep the selected part and replace downstream components in this route.");
        reroute.OnExecute+=RerouteSelected;
        continueRoute=Button("Continue Route","Continue","Select a routed part with a free end and add more parts to the same route assembly.");
        continueRoute.OnExecute+=ContinueSelected;
        addOlet=Button("Add Olet","Olet","Place a small branch on the outside of a routed Straight, at any distance and angle, for an instrument or another fitting.");
        addOlet.OnExecute+=OletSelected;
        editPart=Button("Edit Route Part","Edit","Change the dimensions of a routed part, or the size of a Content Center part.");
        insertInline=Button("Insert Inline","Inline","Insert a component, such as a valve, after any routed part, at an open end, at the route start or at a distance along a pipe.");
        editPart.OnExecute+=EditSelected;
        insertInline.OnExecute+=InsertSelected;
        input=app.CommandManager.UserInputEvents;
        input.OnDoubleClick+=DoubleClick;
    }

    private void UnregisterEditors()
    {
        if(reroute!=null) Disconnect(()=>reroute.OnExecute-=RerouteSelected);
        if(continueRoute!=null) Disconnect(()=>continueRoute.OnExecute-=ContinueSelected);
        if(addOlet!=null) Disconnect(()=>addOlet.OnExecute-=OletSelected);
        if(input!=null) Disconnect(()=>input.OnDoubleClick-=DoubleClick);
        if(editPart!=null) Disconnect(()=>editPart.OnExecute-=EditSelected);
        if(insertInline!=null) Disconnect(()=>insertInline.OnExecute-=InsertSelected);
        input=null!;
        editPart=insertInline=reroute=continueRoute=addOlet=null!;
    }

    private void RerouteSelected(NameValueMap _) => SelectedPart(Operation.Reroute);
    private void ContinueSelected(NameValueMap _) => SelectedPart(Operation.Continue);
    private void OletSelected(NameValueMap _) => SelectedPart(Operation.Olet);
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
        ["Straight"]=new[]{("StraightLength","Length (mm)"),("StraightOD","Pipe OD (mm)"),("StraightID","Pipe ID (mm)")},
        ["Elbow"]=new[]{("BendRadius","Centerline radius (mm)"),("BendAngle","Bend angle (°)"),("ElbowStraight","Straight ends (mm)")},
        ["Reducer"]=new[]{("ReducerLength","Axial length (mm)")},
        ["Tee"]=new[]{("TeeLength","Run length (mm)"),("BranchHeight","Branch height (mm)")},
        ["Flange"]=new[]{("FlangeLength","Overall length (mm)"),("FlangeThickness","Flange thickness (mm)")},
        ["Gasket"]=new[]{("GasketThickness","Thickness (mm)")},
        ["Olet"]=new[]{("OletOD","Olet OD (mm)"),("OletID","Olet ID (mm)"),("OletBase","Base OD (mm)"),("OletHeight","Height above the pipe (mm)")}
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
            if(panel!=null) throw new InvalidOperationException("Finish the current route first. To add an olet to its last Straight, use the Olet button in the Routing window.");
            if(app.ActiveDocument is not AssemblyDocument top || app.ActiveEditDocument!=app.ActiveDocument) return;
            object? selection=top.SelectSet.Count==1 ? top.SelectSet[1] : null;
            var item=selection==null ? null : Routed(selection);
            if(Kind(item)=="")
            {
                var picked=app.CommandManager.Pick(SelectionFilterEnum.kAssemblyLeafOccurrenceFilter,
                    operation switch
                    {
                        Operation.Insert=>"Pick the routed part where the component goes.",
                        Operation.Olet=>"Pick the Straight that gets the olet.",
                        Operation.Continue=>"Pick the part at the free end of the route.",
                        _=>"Pick a routed part."
                    });
                if(picked==null) return;
                item=Routed(picked);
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
            if(operation==Operation.Continue) { ContinueRoute(top,route,item); return; }
            if(operation==Operation.Olet) { AddOlet(top,route,item); return; }
            if(operation==Operation.Insert) { InsertComponent(top,route,item); return; }
            string kind=Kind(item);
            if(kind=="Content") ResizeMember(top,route,item);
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
        var seat=SeatOf(item) is FlushConstraint joint ? new Seat(item,joint) : null;
        var spin=seat==null ? null : item.Constraints.Cast<AssemblyConstraint>().OfType<AngleConstraint>().FirstOrDefault(c=>!c.Suppressed && c.AffectedOccurrenceTwo?.Name==item.Name);
        using var dialog=new RouteDialog(top,"Edit "+item.Name,170+52*(choices.Length+(seat==null ? 0 : 2)));
        var boxes=choices.Select(d=>dialog.Measure(d.Label,d.Name=="BendAngle" ? Now(d.Name)*180/Math.PI : Now(d.Name)*10)).ToArray();
        var place=seat==null ? null : dialog.Measure("Distance from the start of the pipe (mm)",seat.Distance*10);
        var around=spin==null ? null : dialog.Measure("Turn around the pipe by (°)",0);
        if(dialog.ShowDialog(this)!=Forms.DialogResult.OK) return;
        // Inventor stores centimetres and radians.
        var next=choices.Select((d,i)=>(d.Name,Value:d.Name=="BendAngle" ? dialog.Positive(boxes[i],"deg")*Math.PI/180 : dialog.Positive(boxes[i])/10))
            .ToDictionary(v=>v.Name,v=>v.Value);
        double New(string name)=>next.TryGetValue(name,out double v) ? v : Now(name);
        // The rounding is not a field. It follows the size of the olet.
        if(kind=="Olet" && named.ContainsKey("OletBlend")) next["OletBlend"]=Math.Max(.011,Segment.Rounding(Now("PipeOD"),New("OletBase"),New("OletHeight")));
        string? wrong=kind switch
        {
            "Elbow" when New("BendAngle")>Math.PI+1e-9 || New("BendRadius")<=Now("ElbowOD")/2 => "Use an angle up to 180° and a radius greater than half the OD.",
            "Tee" when New("TeeLength")<=Now("BranchOD") || New("BranchHeight")<=Now("TeeOD")/2 => "The run must be longer than the branch OD, and the branch higher than half the run OD.",
            "Flange" when New("FlangeThickness")>=New("FlangeLength") => "The flange thickness must be smaller than the length.",
            "Straight" when named.ContainsKey("StraightOD") && New("StraightOD")-New("StraightID")<=1e-4 => "The pipe ID must be smaller than its OD.",
            "Olet" when New("OletOD")-New("OletID")<=1e-4 => "The olet ID must be smaller than its OD.",
            "Olet" when New("OletBase")<New("OletOD")-1e-6 => "The base OD cannot be smaller than the olet OD.",
            _=>null
        };
        if(wrong!=null) throw new ArgumentException(wrong);
        double distance=place==null ? 0 : dialog.Positive(place)/10,turn=around==null ? 0 : dialog.Angle(around)*Math.PI/180;
        double pipeOD=Now("PipeOD");
        if(seat!=null)
        {
            var pipe=(PartComponentDefinition)seat.Joint.AffectedOccurrenceOne.Definition;
            double length=(double)pipe.Parameters["StraightLength"].Value,radius=Reach(New);
            if(New("OletID")>(double)pipe.Parameters["StraightID"].Value*Segment.LargestOlet) throw new ArgumentException("The olet ID must be smaller than the pipe ID.");
            if(New("OletBase")>pipeOD*Segment.LargestOlet) throw new ArgumentException("The olet must be smaller than the pipe.");
            if(distance<radius-1e-6 || distance+radius>length+1e-6)
                throw new ArgumentException($"The olet must fit on the pipe. Enter a distance from {radius*10:0.###} to {(length-radius)*10:0.###} mm.");
        }
        var diameters=kind is "Straight" or "Olet" && next.Any(v=>v.Key.EndsWith("OD",StringComparison.Ordinal) && Math.Abs(Now(v.Key)-v.Value)>1e-5);
        Modify(top,route,"Edit "+kind,()=>{
            if(kind=="Straight")
                foreach(ComponentOccurrence copy in route.ComponentDefinition.Occurrences.AllReferencedOccurrences[part])
                    FitOlets(SeatsOn(route,copy),New("StraightOD"),New("StraightID"),New("StraightLength"));
            if(seat!=null && Math.Abs(seat.Distance-distance)>1e-9) seat.Move(distance);
            if(spin!=null && Math.Abs(turn)>1e-9) spin.Angle.Value=(double)spin.Angle.Value+turn;
            foreach(var (name,value) in next) if(Math.Abs(Now(name)-value)>1e-9) named[name].Value=value;
            if(!part.Update2(false) || def.SurfaceBodies.Count!=1 || !def.SurfaceBodies[1].IsSolid)
                throw new InvalidOperationException("The edited part failed to regenerate.");
            if(seat!=null)
            {
                if(!route.Update2(false)) throw new InvalidOperationException("The olet could not be moved.");
                Holes.Sync(app,route,seat.Joint.AffectedOccurrenceOne);
            }
        },diameters ? ()=>ConfirmJoints(item) : null);
    }

    // Asks once when a changed diameter no longer matches a connected part.
    private bool ConfirmJoints(ComponentOccurrence item)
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

    private void ResizeMember(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence item)
    {
        string id=RouteInfo.Read(item,"Family");
        if(id.Length==0 || !Saved().Families.Any(f=>f.Id==id))
            throw new InvalidOperationException("This family is not in the saved list. Click Update Content Center first.");
        using var picker=new CenterPicker(Saved(),"Change size",0,null,id);
        if(picker.ShowDialog(this)!=Forms.DialogResult.OK || picker.Selected is not var (family,row)) return;
        var member=CenterPicker.Retrieve(app,family.Id,row);
        member.VerifyFile();
        if(string.Equals(member.FileName,((PartDocument)item.Definition.Document).FullFileName,StringComparison.OrdinalIgnoreCase)) return;
        if(!Modify(top,route,"Change Size",()=>{
            item.Replace2(member.FileName,false,false,false);
            if(!string.Equals(((PartDocument)item.Definition.Document).FullFileName,member.FileName,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Inventor could not replace the selected member.");
            RouteInfo.Mark(item,"Content",member);
        },()=>ConfirmJoints(item))) return;
        app.StatusBarText="Size changed. Verify mating diameters, specifications and clearances before saving.";
    }
}
