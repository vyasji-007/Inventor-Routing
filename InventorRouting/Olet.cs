using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Inventor;

namespace Routing;

// A pipe that can carry an olet. Start is the rim where its length begins, in route coordinates (length in cm).
internal sealed record HostPipe(Connection Start, double Length, string Name);

// Olets sit on the outside of a Straight. A flush constraint from the pipe's start to the olet holds the distance.
public sealed partial class Server
{
    // Half the length that an olet takes up on its pipe: its base and the rounding around it.
    private static double Reach(Func<string, double> size) => size("OletBase") / 2 + size("OletBlend");

    internal sealed record Seat(ComponentOccurrence Item, FlushConstraint Joint)
    {
        internal double Distance => Math.Abs((double)Joint.Offset.Value);
        internal double Size(string name) => ((PartComponentDefinition)Item.Definition).Parameters.Cast<Parameter>()
            .Where(p => p.Name == name).Select(p => (double)p.Value).FirstOrDefault();
        internal (double, XYZ, double) Hole(ComponentOccurrence pipe)
        {
            var outward = RouteBuilder.Column(Item, 1);
            return (Distance, new XYZ(outward.Dot(RouteBuilder.Column(pipe, 1)), outward.Dot(RouteBuilder.Column(pipe, 2)), 0).Unit(), Size("OletID"));
        }
        internal double Radius => Reach(Size);
        // Moves the olet along its pipe and keeps the side that Inventor chose for the offset.
        internal void Move(double distance) => Joint.Offset.Value = (double)Joint.Offset.Value < 0 ? -distance : distance;
    }

    // The joint that carries an olet, or null. The pipe is always the first entity.
    private static FlushConstraint? SeatOf(ComponentOccurrence olet) => Kind(olet) != "Olet" ? null :
        olet.Constraints.Cast<AssemblyConstraint>().OfType<FlushConstraint>().FirstOrDefault(c => !c.Suppressed && c.AffectedOccurrenceTwo?.Name == olet.Name);

    internal static Seat[] SeatsOn(AssemblyDocument route, ComponentOccurrence pipe) => route.ComponentDefinition.Occurrences.Cast<ComponentOccurrence>()
        .Select(o => (Item: o, Joint: SeatOf(o))).Where(s => s.Joint != null && s.Joint.AffectedOccurrenceOne?.Name == pipe.Name)
        .Select(s => new Seat(s.Item, s.Joint!)).ToArray();

    private HostPipe? HostOf(ComponentOccurrence? item)
    {
        if (item == null || Kind(item) != "Straight" || item.Definition is not PartComponentDefinition def) return null;
        var named = def.Parameters.Cast<Parameter>().Where(p => p.Name is "StraightLength" or "StraightOD").ToDictionary(p => p.Name, p => (double)p.Value);
        if (named.Count != 2) return null;
        XYZ start = Move(default, item.Transformation), along = (Move(new XYZ(0, 0, 1), item.Transformation) - start).Unit();
        var rim = Connection.Read(RouteBuilder.RimAt(item, start, named["StraightOD"], along * -1), true);
        return rim.CanCreate ? new HostPipe(rim, named["StraightLength"], item.Name) : null;
    }

    // The pipe at the free end of the running route, when an olet can go on it.
    private HostPipe? HostAt(Connection? end)
    {
        if (end == null || run?.Document == null || run.Pending) return null;
        try { return HostOf(end.CheckedEdge().ContainingOccurrence); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { System.Diagnostics.Trace.WriteLine(ex.Message); return null; }
    }

    private void AddOlet(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence item)
    {
        if (string.IsNullOrEmpty(route.FullFileName)) throw new InvalidOperationException("Save the route assembly first.");
        var pipe = HostOf(item) ?? throw new InvalidOperationException("An olet goes on a Straight that was made with Route Start. Select a Straight.");
        Holes.Check(route, item);
        StartRun(new RouteRun(app, top, route, OwnerOf(top, route)), pipe.Start, pipe);
    }

    private void PlaceOlet(Segment segment, bool stay) => WithAssembly(port, (_, current, _) => run?.AddOlet(segment, current, stay));

    // Olets keep their place on the outside of the pipe when its diameter or length changes.
    private static void FitOlets(IEnumerable<Seat> seats, double od, double id, double length)
    {
        foreach (var seat in seats)
        {
            if (seat.Size("OletBase") > od * Segment.LargestOlet || seat.Size("OletID") > id * Segment.LargestOlet) throw new ArgumentException($"{seat.Item.Name} is too large for this pipe size.");
            if (seat.Distance + seat.Radius > length + 1e-6) throw new ArgumentException($"{seat.Item.Name} sits {seat.Distance * 10:0.###} mm from the start, so the pipe cannot be this short. Move or delete the olet first.");
            var def = (PartComponentDefinition)seat.Item.Definition;
            var outside = def.Parameters["PipeOD"];
            var blend = def.Parameters.Cast<Parameter>().FirstOrDefault(p => p.Name == "OletBlend");
            if (Math.Abs((double)outside.Value - od) < 1e-9) continue;
            outside.Value = od;
            if (blend != null) blend.Value = Segment.Rounding(od, seat.Size("OletBase"), seat.Size("OletHeight"));
            if (!((PartDocument)def.Document).Update2(false)) throw new InvalidOperationException($"{seat.Item.Name} could not be fitted to the new pipe OD.");
        }
    }

    // Which olets move to the second piece when a pipe is cut, with their distance on that piece (cm).
    // First and second are the lengths of the two pieces.
    internal static double? AfterCut(double pipe, double first, double second, double distance, double radius, string name)
    {
        if (distance + radius <= first + 1e-6) return null;
        double rest = distance - (pipe - second);
        if (distance - radius >= first - 1e-6 && rest - radius >= -1e-6) return rest;
        throw new ArgumentException($"{name} sits where the component goes. Choose another distance.");
    }

    private static void Rehost(AssemblyDocument route, Seat seat, ComponentOccurrence pipe, double distance)
    {
        foreach (var joint in seat.Item.Constraints.Cast<AssemblyConstraint>().Where(c => c is MateConstraint or FlushConstraint or AngleConstraint)
            .Where(c => c.AffectedOccurrenceTwo?.Name == seat.Item.Name).ToArray()) joint.Delete();
        RouteBuilder.Attach(route, pipe, seat.Item, distance);
    }
}

// The holes that olets need in their pipe.
internal static class Holes
{
    internal static PartDocument Check(AssemblyDocument route, ComponentOccurrence pipe)
    {
        var part = (PartDocument)pipe.Definition.Document;
        if (!part.IsModifiable) throw new InvalidOperationException("The pipe is not editable, so its wall cannot be cut for an olet.");
        if (part.ReferencingDocuments.Count > 1 || route.ComponentDefinition.Occurrences.AllReferencedOccurrences[part].Count > 1)
            throw new InvalidOperationException("This pipe's file is used more than once, so a hole for the olet would appear in the other places too. Save a copy of the pipe under its own name first.");
        return part;
    }

    // Call it while the olets are in place. The ends of the pipe do not change, but their edge objects are new.
    internal static void Sync(Application app, AssemblyDocument route, ComponentOccurrence pipe)
    {
        new RouteBuilder(app).CutHoles((PartDocument)pipe.Definition.Document, Server.SeatsOn(route, pipe).Select(s => s.Hole(pipe)).ToArray());
        if (!route.Update2(false)) throw new InvalidOperationException("The route did not update after the hole was cut.");
    }

    // Before a pipe gets shorter. A hole beyond its new end would be an error.
    internal static void Close(Application app, ComponentOccurrence pipe) =>
        new RouteBuilder(app).CutHoles((PartDocument)pipe.Definition.Document, Array.Empty<(double, XYZ, double)>());
}
