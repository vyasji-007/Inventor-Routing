using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Inventor;
using Forms = System.Windows.Forms;

namespace Routing;

// A rigid move that takes one frame (two square directions and a point) to another.
internal sealed class Motion
{
    private readonly XYZ a1, a2, a3, b1, b2, b3, from, to;
    internal Motion(XYZ point, XYZ along, XYZ across, XYZ newPoint, XYZ newAlong, XYZ newAcross)
    {
        (from, to, a1, b1) = (point, newPoint, along.Unit(), newAlong.Unit());
        a2 = (across - a1 * across.Dot(a1)).Unit();
        b2 = (newAcross - b1 * newAcross.Dot(b1)).Unit();
        (a3, b3) = (a1.Cross(a2), b1.Cross(b2));
    }
    internal XYZ Rotate(XYZ v) => b1 * v.Dot(a1) + b2 * v.Dot(a2) + b3 * v.Dot(a3);
    internal XYZ At(XYZ p) => to + Rotate(p - from);
}

// One end of a fitting. Tee ports 1 and 2 are the run and 3 is the branch. Other fittings have inlet 1 and outlet 2.
internal sealed record FittingEnd(int Number, XYZ Center, XYZ Normal, double OD);

// The ends of a fitting that can be turned. The connected end comes first.
internal sealed class Turnable
{
    internal readonly FittingEnd[] Ends;
    internal bool Tee => Ends.Length == 3;
    internal Turnable(FittingEnd[] ends) => Ends = ends;
    private FittingEnd Port(int number) => Ends.First(e => e.Number == number);

    // Roll 0 and its direction are the same as in the Route window.
    private XYZ Side(int inlet)
    {
        var flow = Port(inlet).Normal * -1;
        var side = Tee ? Port(inlet == 3 ? 2 : 3).Normal : Ends[1].Center - Ends[0].Center;
        return (side - flow * side.Dot(flow)).Unit();
    }
    internal double Roll
    {
        get
        {
            XYZ flow = Ends[0].Normal * -1, zero = Segment.Transverse(flow, 0), side = Side(Ends[0].Number);
            double roll = Math.Atan2(flow.Dot(zero.Cross(side)), zero.Dot(side)) * 180 / Math.PI;
            roll = Math.Round(roll, 6);
            return roll <= -180 ? roll + 360 : roll == 0 ? 0 : roll;
        }
    }

    // How the fitting moves so that this port meets the connected part at the given roll.
    internal Motion Turn(int inlet, double roll)
    {
        var port = Port(inlet);
        return new Motion(port.Center, port.Normal, Side(inlet), Ends[0].Center, Ends[0].Normal, Segment.Transverse(Ends[0].Normal * -1, roll));
    }

    // How the parts on one port move along, when they go to another port of the turned tee. They stay in the plane of the tee.
    internal Motion Follow(Motion turn, int was, int now)
    {
        if (was == now) return turn;
        FittingEnd old = Port(was), next = Port(now);
        var plane = Port(1).Normal.Cross(Port(3).Normal);
        return new Motion(old.Center, old.Normal, plane, turn.At(next.Center), turn.Rotate(next.Normal), turn.Rotate(plane));
    }

    // Numbers the flat ends of a part, or null when it cannot be turned. The first ring is the connected one.
    // First is the direction of port 1 as saved before. Without it the connected end of the run is 1.
    internal static Turnable? Read(IReadOnlyList<(XYZ Center, XYZ Normal, double OD)> rings, XYZ? first, XYZ partX)
    {
        bool Square(int i, int j) => Math.Abs(rings[i].Normal.Dot(rings[j].Normal)) < 1e-3;
        FittingEnd End(int i, int number) => new(number, rings[i].Center, rings[i].Normal, rings[i].OD);
        if (rings.Count == 2)
        {
            var across = rings[1].Center - rings[0].Center;
            bool bent = (rings[0].Normal + rings[1].Normal).Length > 1e-3 && across.Cross(rings[0].Normal).Length > 1e-3;
            return bent ? new Turnable(new[] { End(0, 1), End(1, 2) }) : null;
        }
        if (rings.Count != 3) return null;
        int branch = Enumerable.Range(0, 3).Where(i => Enumerable.Range(0, 3).All(j => j == i || Square(i, j))).DefaultIfEmpty(-1).First();
        if (branch < 0) return null;
        var run = Enumerable.Range(0, 3).Where(i => i != branch).ToArray();
        if ((rings[run[0]].Normal + rings[run[1]].Normal).Length > 1e-3) return null;
        int one = first is XYZ saved && run.Any(i => (rings[i].Normal - saved).Length < 1e-3) ? run.First(i => (rings[i].Normal - saved).Length < 1e-3) :
            branch == 0 ? run.OrderBy(i => rings[i].Normal.Dot(partX)).First() : 0;
        return new Turnable(Enumerable.Range(0, 3).Select(i => End(i, i == branch ? 3 : i == one ? 1 : 2)).ToArray());
    }
}

public sealed partial class Server
{
    private Turnable? Turning(Target target)
    {
        var item = target.Item;
        XYZ x = RouteBuilder.Column(item, 1).Unit(), y = RouteBuilder.Column(item, 2).Unit(), z = RouteBuilder.Column(item, 3).Unit();
        XYZ? first = null;
        var saved = RouteInfo.Read(item, "Port1").Split(';');
        if (saved.Length == 3)
        {
            var v = saved.Select(s => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : 0).ToArray();
            first = x * v[0] + y * v[1] + z * v[2];
        }
        return Turnable.Read(target.Ends.Select(e => (e.Center, e.Normal, e.OD)).ToArray(), first, x);
    }

    // Without a part before it a fitting has nothing to turn around.
    private Target Turnables(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence? owner, ComponentOccurrence item)
    {
        var target = Inspect(top, route, owner, item);
        if (target.Anchor == null && target.Links[0]?.Down.Part != item.Name) throw new InvalidOperationException("it is the first part of the route and is not connected to another part");
        return target;
    }

    private static (int Number, Link Link)[] Followers(Target target, Turnable ends) =>
        ends.Ends.Select((e, i) => (e.Number, Link: i == 0 ? null : target.Links[i])).Where(l => l.Link != null).Select(l => (l.Number, l.Link!)).ToArray();

    // Connects another port, continues from another port or turns the fitting. Everything after it moves along.
    // Runs inside a transaction. The assemblies must be up to date.
    private void Rejoin(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence? owner, ComponentOccurrence item, int connect, int proceed, double roll)
    {
        var target = Turnables(top, route, owner, item);
        var ends = Turning(target) ?? throw new InvalidOperationException("The ends of this part could not be read.");
        var def = route.ComponentDefinition;
        var parts = def.Occurrences.Cast<ComponentOccurrence>().ToDictionary(o => o.Name);
        var seats = parts.Values.Select(SeatOf).OfType<FlushConstraint>();
        var tree = def.Constraints.Cast<AssemblyConstraint>().OfType<InsertConstraint>().Select(c => (c.AffectedOccurrenceOne.Name, c.AffectedOccurrenceTwo.Name))
            .Concat(seats.Select(c => (c.AffectedOccurrenceOne.Name, c.AffectedOccurrenceTwo.Name))).ToArray();
        var turn = ends.Turn(connect, roll);
        var moves = new Dictionary<string, Motion> { [item.Name] = turn };
        var followers = Followers(target, ends);
        var after = new List<(Link Link, int Port)>();
        foreach (var (number, link) in followers)
        {
            // The first follower takes the chosen port and a second one takes the port that is left.
            int port = !ends.Tee ? number : after.Count == 0 ? proceed : 6 - connect - proceed;
            after.Add((link, port));
            var move = ends.Follow(turn, number, port);
            foreach (string name in RouteInfo.Tail(link.Down.Part, tree)) moves[name] = move;
        }
        var removed = target.Turns.Select(t => t.Name).Concat(target.Links.OfType<Link>().Select(l => l.Name)).ToHashSet();
        foreach (AssemblyConstraint c in def.Constraints)
            if (!removed.Contains(c.Name) && !c.Suppressed && c.AffectedOccurrenceOne is ComponentOccurrence one && c.AffectedOccurrenceTwo is ComponentOccurrence two &&
                (moves.GetValueOrDefault(one.Name) != moves.GetValueOrDefault(two.Name)))
                throw new InvalidOperationException($"{one.Name} and {two.Name} are also constrained to each other, so the fitting cannot be turned.");

        var origins = parts.ToDictionary(p => p.Key, p => { var o = Move(default, p.Value.Transformation); return moves.TryGetValue(p.Key, out var m) ? m.At(o) : o; });
        bool opposed = target.Anchor?.Insert.AxesOpposed ?? true;
        target.Anchor?.Turn.Delete();
        target.Anchor?.Insert.Delete();
        foreach (var angle in target.Turns) angle.Delete();
        foreach (var link in target.Links.OfType<Link>()) link.Joint.Delete();

        var moved = app.TransientObjects.CreateObjectCollection();
        var poses = app.TransientObjects.CreateObjectCollection();
        var grounded = moves.Keys.Where(n => parts[n].Grounded).ToArray();
        foreach (string name in grounded) parts[name].Grounded = false;
        foreach (var (name, move) in moves) { moved.Add(parts[name]); poses.Add(Posed(parts[name].Transformation, move)); }
        def.TransformOccurrences(moved, poses, true);
        foreach (string name in grounded) parts[name].Grounded = true;
        if (!route.Update2(false)) throw new InvalidOperationException("The route did not update.");

        Edge Rim(ComponentOccurrence part, int port, bool outward)
        {
            var end = ends.Ends.First(e => e.Number == port);
            return RouteBuilder.RimAt(part, turn.At(end.Center), end.OD, turn.Rotate(end.Normal) * (outward ? 1 : -1));
        }
        void Join(Edge up, Edge down, ComponentOccurrence before, ComponentOccurrence next, bool locked)
        {
            def.Constraints.AddInsertConstraint2(up, down, true, 0d, locked);
            if (!locked) RouteBuilder.OrientFitting(def, before, next, 0, down);
        }
        if (target.Links[0] is Link incoming) Join((Edge)incoming.Up.Edge, Rim(item, connect, true), parts[incoming.Up.Part], item, incoming.Locked);
        foreach (var (link, port) in after)
        {
            var end = ends.Ends.First(e => e.Number == port);
            var next = parts[link.Down.Part];
            var down = RouteBuilder.RimAt(next, turn.At(end.Center), link.Down.End.OD!.Value, turn.Rotate(end.Normal) * -1);
            Join(Rim(item, port, true), down, item, next, link.Locked);
        }
        if (target.Anchor is Anchor anchor)
        {
            var rim = Rim(item, connect, true);
            anchor.Owner.CreateGeometryProxy(rim, out object proxy);
            top.ComponentDefinition.Constraints.AddInsertConstraint(anchor.Source, proxy, opposed, 0);
            RouteBuilder.OrientFitting(top.ComponentDefinition, anchor.Source.ContainingOccurrence, anchor.Owner, 0, (Edge)proxy);
        }
        if (!route.Update2(false) || (top != route && !top.Update2(false))) throw new InvalidOperationException("The route did not update.");
        if (parts.Any(p => (Move(default, p.Value.Transformation) - origins[p.Key]).Length > 1e-4)) throw new InvalidOperationException("Another part of the route moved.");
        if (ends.Tee)
        {
            // Saved in the part's own directions, so that the ports keep their numbers.
            var one = turn.Rotate(ends.Ends.First(e => e.Number == 1).Normal);
            RouteInfo.Port(item, new XYZ(one.Dot(RouteBuilder.Column(item, 1).Unit()), one.Dot(RouteBuilder.Column(item, 2).Unit()), one.Dot(RouteBuilder.Column(item, 3).Unit())));
        }
    }

    private Matrix Posed(Matrix pose, Motion move)
    {
        var tg = app.TransientGeometry;
        Vector Axis(int i) { var v = move.Rotate(new XYZ(pose.Cell[1, i], pose.Cell[2, i], pose.Cell[3, i])); return tg.CreateVector(v.X, v.Y, v.Z); }
        var origin = move.At(new XYZ(pose.Cell[1, 4], pose.Cell[2, 4], pose.Cell[3, 4]));
        var result = tg.CreateMatrix();
        result.SetCoordinateSystem(tg.CreatePoint(origin.X, origin.Y, origin.Z), Axis(1), Axis(2), Axis(3));
        return result;
    }

    // What can be turned on this part, or the reason why nothing can.
    private (ComponentOccurrence? Owner, Target? Target, Turnable? Ends, string? Reason) Turnables(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence item)
    {
        try
        {
            var owner = OwnerOf(top, route);
            var target = Turnables(top, route, owner, item);
            var ends = Turning(target);
            return (owner, target, ends, ends == null ? "its ends could not be read" : null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { return (null, null, null, ex.Message.TrimEnd('.')); }
    }

    private static int Height(Turnable? ends, string? reason) => ends != null ? (ends.Tee ? 104 : 0) + 96 : reason != null ? 50 : 0;

    // The port and roll fields of the Edit window.
    private sealed record Turner(int Connect, int Proceed, double Now, Forms.ComboBox? From, Forms.ComboBox? To, Forms.TextBox Angle);

    private static Turner TurnFields(RouteDialog dialog, Target target, Turnable ends)
    {
        int now = ends.Ends[0].Number;
        var followers = Followers(target, ends);
        int then = followers.Length > 0 ? followers[0].Number : now == 1 ? 2 : 1;
        Forms.ComboBox? from = null, to = null;
        if (ends.Tee)
        {
            var (first, second) = dialog.Ports(ends, followers.Length > 0 ? followers[0].Link.Down.Part : null, now, then);
            (from, to) = (first, second);
        }
        return new Turner(now, then, ends.Roll, from, to, dialog.Roll("Roll (°)", ends.Roll));
    }

    // The chosen ports and roll, or null when nothing changed.
    private static (int Connect, int Proceed, double Roll, bool Ports)? Wanted(RouteDialog dialog, Turner turner)
    {
        int connect = turner.From == null ? turner.Connect : turner.From.SelectedIndex + 1, proceed = turner.To == null ? turner.Proceed : turner.To.SelectedIndex + 1;
        double roll = dialog.Angle(turner.Angle);
        bool ports = connect != turner.Connect || turner.To?.Enabled == true && proceed != turner.Proceed;
        return ports || Math.Abs(roll - turner.Now) > 1e-5 ? (connect, proceed, roll, ports) : null;
    }
}
