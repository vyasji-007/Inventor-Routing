using System;
using System.Collections.Generic;
using System.Linq;
using Inventor;

namespace Routing;

// A flat ring on a component, in the coordinates of its assembly (cm).
internal sealed record Ring(XYZ Center, XYZ Normal, double OD, double ID, bool Bolted = false);

// Finds the ends of a component where another part can connect.
internal static class OpenEnds
{
    private const double Tolerance = 1e-5;

    internal static Ring[] Measure(ComponentOccurrence item)
    {
        var rings = new List<Ring>();
        foreach (var body in RouteBuilder.Bodies(item))
            foreach (Face face in body.Faces)
                if (Connection.TryAnnulus(face, true, out var center, out double od, out double id))
                    rings.Add(new Ring(center, Connection.Normal(face).Unit(), od, id, face.EdgeLoops.Count > 2));
        return rings.ToArray();
    }

    // Distance from one ring to another along a shared axis and direction, or null.
    private static double? Ahead(Ring from, XYZ center, XYZ normal)
    {
        if ((from.Normal - normal).Length > Tolerance) return null;
        var delta = center - from.Center;
        double along = delta.Dot(normal);
        return (delta - normal * along).Length <= Tolerance ? along : null;
    }

    // Shoulders, bolting faces and joints inside a valve lie behind the real end on the same axis.
    internal static Ring[] Outer(IReadOnlyList<Ring> rings) => rings
        .Where(r => !rings.Any(s => Ahead(r, s.Center, s.Normal) > Tolerance))
        .OrderByDescending(r => r.OD).ToArray();

    // Highest raised face or tongue, and how far its bolting face may start outside it.
    private const double Raised = .8, Step = .6;

    // Returns the joint when this end is a flange face. Its bolting face may lie just behind a raised face.
    internal static Joint? Flange(IReadOnlyList<Ring> rings, XYZ center, XYZ normal, double od, bool part, bool named)
    {
        var axis = rings.Select(r => (Ring: r, Depth: Ahead(r, center, normal))).Where(r => r.Depth != null).ToArray();
        var level = axis.Where(r => Math.Abs(r.Depth!.Value) <= Tolerance).ToArray();
        if (level.Length == 0) return null;
        double bore = level.Min(r => r.Ring.ID);
        var disc = axis.Where(r => r.Ring.Bolted && r.Depth >= -Tolerance && r.Depth <= Raised && r.Ring.ID <= od + Step)
            .Select(r => r.Ring).OrderByDescending(r => r.OD).FirstOrDefault();
        // The other end of a flange carries the pipe size. A valve has a second flange there instead.
        var pipe = part ? Outer(rings).FirstOrDefault(r => (r.Normal + normal).Length <= Tolerance && !r.Bolted && r.OD < (disc?.OD ?? od) - 1e-3) : null;
        if (disc == null && !(named && pipe != null)) return null;
        double outer = (disc?.OD ?? od) * 10;
        return Table.Face(outer, bore * 10) ?? new Joint(outer, bore * 10, pipe?.OD * 10);
    }
}
