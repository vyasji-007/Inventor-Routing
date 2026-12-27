using System;
using System.Collections.Generic;
using System.Linq;
using Inventor;

namespace Routing;

internal sealed class Replacement
{
    internal readonly string Name, Kind, Path;
    internal readonly (string Organization, string Family, string Row) Standard;
    internal readonly CatalogPort[] Ports;
    internal Replacement(ComponentOccurrence item, string kind, (string Organization, string Family, string Row) standard)
    {
        Standard = standard;
        Name = item.Name; Kind = kind;
        Path = ((Document)item.Definition.Document).FullFileName;
        Ports = Measure(item);
        if (Ports.Length < 2) throw new InvalidOperationException("Cannot verify both fitting ends.");
    }

    private static CatalogPort[] Measure(ComponentOccurrence item)
    {
        var ports = new List<CatalogPort>();
        foreach (var body in RouteBuilder.Bodies(item))
            foreach (Face face in body.Faces)
            {
                if (!Connection.TryAnnulus(face, true, out var center, out var od, out var id)) continue;
                ports.Add(new CatalogPort(center, Connection.Normal(face).Unit(), od, id, 0, ports.Count + 1));
            }
        return ports.ToArray();
    }

    private sealed class Joint
    {
        internal readonly EdgeProxy Other;
        internal readonly bool Incoming, Locked, Opposed;
        internal readonly Connection End;
        internal Joint(InsertConstraint joint, ComponentOccurrence item)
        {
            if (Math.Abs((double)joint.Distance.Value) > 1e-6 || joint.EntityOne is not EdgeProxy left ||
               joint.EntityTwo is not EdgeProxy right || !joint.AxesOpposed)
                throw new InvalidOperationException("Unsupported insert constraint.");
            Incoming = right.ContainingOccurrence == item;
            Other = Incoming ? left : right;
            End = Connection.Read(Incoming ? right : left, true);
            if (!End.CanCreate || Other.ContainingOccurrence == item) throw new InvalidOperationException("Invalid port.");
            Locked = joint.LockRotation;
            Opposed = joint.AxesOpposed;
        }
        internal void Restore(AssemblyComponentDefinition def, ComponentOccurrence item, bool angle)
        {
            var rim = RouteBuilder.RimAt(item, End.Center, End.OD!.Value, End.Direction);
            EdgeProxy left = Incoming ? Other : (EdgeProxy)rim;
            EdgeProxy right = Incoming ? (EdgeProxy)rim : Other;
            def.Constraints.AddInsertConstraint2(left, right, Opposed, 0, Locked);
            if (angle) RouteBuilder.OrientFitting(def, left.ContainingOccurrence, right.ContainingOccurrence, 0, (Edge)right);
        }
    }

    internal void Apply(Application app, AssemblyDocument parent, AssemblyDocument route, ComponentOccurrence owner,
        CatalogMember member, Fit fit, Action checkFrame)
    {
        member.VerifyFile();
        var def = route.ComponentDefinition;
        var item = def.Occurrences.ItemByName[Name];
        if (!route.IsModifiable || !parent.IsModifiable || item.Suppressed ||
           ((Document)item.Definition.Document).FullFileName != Path ||
           !Fit.Coincident(Ports, Measure(item)) || (RouteInfo.Read(item, "Kind") != Kind && RouteInfo.Read(item, "Kind") != "Inline"))
            throw new InvalidOperationException("The fitting changed.");
        if (string.Equals(Path, member.FileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Already using this file.");
        var links = item.Constraints.Cast<AssemblyConstraint>().ToArray();
        if (links.Any(c => c.Suppressed || c.HealthStatus != HealthStatusEnum.kUpToDateHealth ||
            c is not (InsertConstraint or AngleConstraint))) throw new InvalidOperationException("External constraints.");
        var inserts = links.OfType<InsertConstraint>().ToArray();
        var joints = inserts.Select(j => new Joint(j, item)).ToArray();
        bool grounded = item.Grounded;
        var angles = links.OfType<AngleConstraint>().ToArray();
        if (links.Length != inserts.Length + angles.Length || joints.Count(j => j.Incoming) != (grounded ? 0 : 1) || joints.Count(j => !j.Locked) != angles.Length)
            throw new InvalidOperationException("Unexpected connection graph.");
        int count = def.Constraints.Count, attachments = owner.Constraints.Count;
        var neighbors = joints.Select(j => j.Other.ContainingOccurrence).Distinct()
            .Select(n => (Item: n, Pose: n.Transformation.Copy())).ToArray();
        var tx = app.TransactionManager.StartTransaction((_Document)route, "Match " + Kind + " to library");
        try
        {
            foreach (var turn in angles) turn.Delete();
            foreach (var joint in inserts) joint.Delete();
            item.Replace2(member.FileName, false, false, false);
            if (!string.Equals(((Document)item.Definition.Document).FullFileName, member.FileName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected file resolution.");
            item.Grounded = false;
            item.Transformation = fit.Matrix(app.TransientGeometry);
            item.Grounded = grounded;
            foreach (var joint in joints.OrderByDescending(j => j.Incoming)) joint.Restore(def, item, !joint.Locked);
            RouteInfo.Mark(item, member.FamilyId == null ? "Inline" : "Content", member);
            if (!route.Update2(false) || !parent.Update2(false) || def.Constraints.Count != count ||
                owner.Constraints.Count != attachments || !Fit.Coincident(Ports, Measure(item)) ||
                def.Constraints.Cast<AssemblyConstraint>().Concat(owner.Constraints.Cast<AssemblyConstraint>())
                .Any(c => !c.Suppressed && c.HealthStatus != HealthStatusEnum.kUpToDateHealth))
                throw new InvalidOperationException("Unable to preserve all connections.");
            foreach (var n in neighbors)
            {
                var m = n.Item.Transformation;
                // Generated Straights run along local Z. Roll does not change either end.
                int firstColumn = RouteInfo.Read(n.Item, "Kind") == "Straight" ? 3 : 1;
                for (int i = 1; i <= 3; i++) for (int j = firstColumn; j <= 4; j++)
                    if (Math.Abs(m.Cell[i, j] - n.Pose.Cell[i, j]) > 1e-5) throw new InvalidOperationException("Neighbor moved.");
            }
            checkFrame();
            tx.End();
        }
        catch { tx.Abort(); throw; }
    }
}
