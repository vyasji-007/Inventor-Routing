using System;
using System.Linq;
using Inventor;
using Forms=System.Windows.Forms;

namespace Routing;

public sealed partial class Server
{
    private void Restart(AssemblyDocument top,AssemblyDocument route,ComponentOccurrence kept)
    {
        var def=route.ComponentDefinition;
        var owners=top.ComponentDefinition.Occurrences.AllReferencedOccurrences[route];
        if(top==route || owners.Count!=1 || owners[1].Parent!=top.ComponentDefinition ||
            route.ReferencingDocuments.Count!=1 || owners[1].Suppressed)
            throw new InvalidOperationException("Select a single unshared route directly in the main assembly.");
        if(route.Dirty || route.RequiresUpdate || top.RequiresUpdate || string.IsNullOrEmpty(route.FullFileName))
            throw new InvalidOperationException("Update and save the route and main assembly before rerouting.");
        var parts=def.Occurrences.Cast<ComponentOccurrence>().ToDictionary(o=>o.Name);
        var constraints=def.Constraints.Cast<AssemblyConstraint>().ToArray();
        var inserts=constraints.OfType<InsertConstraint>().ToArray();
        if(parts.Values.Any(p=>!Known.Contains(Kind(p))) ||
            inserts.Length!=parts.Count-1 || def.Joints.Count!=0 ||
            constraints.Any(c=>c.Suppressed || c.HealthStatus!=HealthStatusEnum.kUpToDateHealth ||
                c is not (InsertConstraint or AngleConstraint)))
            throw new InvalidOperationException("Use a connected, unsuppressed route with only Routing parts and constraints.");
        var links=inserts.Select(c=>(From:c.AffectedOccurrenceOne.Name,To:c.AffectedOccurrenceTwo.Name)).ToArray();
        if(links.Any(e=>!parts.ContainsKey(e.From) || !parts.ContainsKey(e.To)))
            throw new InvalidOperationException("Unresolved route joint.");
        var names=RouteInfo.Tail(kept.Name,links);
        var tail=names.Select(name=>parts[name]).ToArray();
        var joint=inserts.Single(c=>c.AffectedOccurrenceOne.Name==kept.Name);
        var outlet=Connection.Read(joint.EntityOne,true);
        if(!outlet.CanCreate || !joint.AxesOpposed || Math.Abs((double)joint.Distance.Value)>1e-5)
            throw new InvalidOperationException("Choose a circular, zero-gap outlet.");
        outlet=Connection.Read(RouteBuilder.RimAt(kept,outlet.Center,outlet.OD!.Value,outlet.Direction),true);
        // After a kept flange or gasket the next part has to close the joint.
        string last=Kind(kept);
        double od=outlet.OD!.Value*10,bore=outlet.ID!.Value*10;
        if(last=="Gasket") outlet.Joint=new Joint(od,bore,null,null,true);
        else if(last=="Flange" && kept.Definition is PartComponentDefinition flange &&
            Math.Abs((double)flange.Parameters["FlangeOD"].Value*10-od)<1e-3)
            outlet.Joint=Table.Face(od,bore) ?? new Joint(od,bore,(double)flange.Parameters["PipeOD"].Value*10);
        using var dialog=new RouteDialog(top,"Reroute From",390);
        if(dialog.Choose(this,$"Keep {kept.Name}. Placing the first replacement removes these {tail.Length} occurrences from {route.DisplayName}. Files stay on disk. Finish without placing to cancel.",names,true)<0) return;
        var owner=owners[1];
        int attachments=owner.Constraints.Count;
        void Trim()
        {
            if(route.ReferencingDocuments.Count!=1 || top.ComponentDefinition.Occurrences.AllReferencedOccurrences[route].Count!=1 ||
                tail.Where((p,i)=>p.Name!=names[i] || Kind(p)=="").Any())
                throw new InvalidOperationException("The route changed. Restart Reroute From.");
            for(int i=tail.Length-1;i>=0;i--) tail[i].Delete2(true);
            if(!route.Update2(false) || !top.Update2(false) || def.Occurrences.Count!=parts.Count-tail.Length+1 ||
                owner.Constraints.Count!=attachments ||
                def.Constraints.Cast<AssemblyConstraint>().Concat(owner.Constraints.Cast<AssemblyConstraint>())
                    .Any(c=>!c.Suppressed && c.HealthStatus!=HealthStatusEnum.kUpToDateHealth))
                throw new InvalidOperationException("Cannot solve the replacement without disturbing route constraints.");
        }
        StartRun(new RouteRun(app,top,route,owner,Trim),outlet);
    }
}