using System;
using System.Collections.Generic;
using System.Linq;
using Inventor;

namespace Routing;

// All distances are in Inventor database units. No nominal size or wall thickness assumptions.
internal sealed class Fit
{
    private const double Tol = 1e-5;
    private readonly XYZ origin, target, x, y, z, u, v, w;

    private Fit(CatalogPort from, CatalogPort to, XYZ lateral, XYZ mapped)
    {
        origin = from.Center;
        target = to.Center;
        z = from.Normal.Unit();
        w = to.Normal.Unit();
        x = lateral.Unit();
        u = mapped.Unit();
        y = z.Cross(x).Unit();
        v = w.Cross(u).Unit();
    }
    internal XYZ Rotate(XYZ p) => u * p.Dot(x) + v * p.Dot(y) + w * p.Dot(z);
    internal XYZ At(XYZ p) => target + Rotate(p - origin);
    internal Matrix Matrix(TransientGeometry tg)
    {
        Vector Axis(XYZ p) { var d = Rotate(p); return tg.CreateVector(d.X, d.Y, d.Z); }
        var o = At(default);
        var m = tg.CreateMatrix();
        m.SetCoordinateSystem(tg.CreatePoint(o.X, o.Y, o.Z), Axis(new XYZ(1, 0, 0)), Axis(new XYZ(0, 1, 0)), Axis(new XYZ(0, 0, 1)));
        return m;
    }

    internal static bool Eligible(string kind) => kind is "Elbow" or "Reducer" or "Tee" or "Flange" or "Wye" or "Bend" or "Cross";
    internal static bool Same(CatalogPort p, CatalogPort q) => p.FitsOD(q.OD) &&
        (p.Center - q.Center).Length < Tol && (p.Normal - q.Normal).Length < Tol;
    internal static bool Coincident(IReadOnlyList<CatalogPort> first, IReadOnlyList<CatalogPort> second) =>
        first.Count == second.Count && first.All(p => second.Count(q => Same(p, q)) == 1) &&
        second.All(q => first.Count(p => Same(p, q)) == 1);

    // Align the axes first, then determine roll from the farthest off-axis port.
    // A collinear reducer has no distinguished roll.
    internal static Fit? Find(IReadOnlyList<CatalogPort> candidate, IReadOnlyList<CatalogPort> required, bool matchBore = false)
    {
        if (required.Count < 2 || candidate.Count != required.Count || candidate.Concat(required).Any(p =>
            !(p.OD > 0 && p.OD < double.PositiveInfinity && Math.Abs(p.Normal.Length - 1) < Tol))) return null;
        var to = required[0];
        XYZ Side(CatalogPort end, CatalogPort reference)
        {
            var d = end.Center - reference.Center;
            return d - reference.Normal * d.Dot(reference.Normal);
        }
        foreach (var from in candidate.Where(p => p.FitsOD(to.OD)))
        {
            var pivot = candidate.Where(p => p != from).OrderByDescending(p => Side(p, from).Length).FirstOrDefault();
            if (pivot == null || !((pivot.Center - from.Center).Length > Tol)) continue;
            var original = Side(pivot, from);
            foreach (var other in required.Skip(1).Where(p => p.FitsOD(pivot.OD)))
            {
                var side = original;
                var desired = Side(other, to);
                if (!(Math.Abs(side.Length - desired.Length) < Tol)) continue;
                if (side.Length < Tol && ((pivot.Normal.Cross(from.Normal)).Length > Tol ||
                    (other.Normal.Cross(to.Normal)).Length > Tol))
                {
                    side = from.Normal.Cross(pivot.Normal);
                    desired = to.Normal.Cross(other.Normal);
                    if (side.Length < Tol || desired.Length < Tol) continue;
                }
                var fit = new Fit(from, to, side.Length < Tol ? Segment.Transverse(from.Normal, 0) : side,
                    desired.Length < Tol ? Segment.Transverse(to.Normal, 0) : desired);
                var transformed = candidate.Select(p => new CatalogPort(fit.At(p.Center), fit.Rotate(p.Normal), p.OD, p.ID, 0, p.Number)).ToArray();
                if (Coincident(transformed, required) && (!matchBore ||
                    transformed.All(p => required.Any(q => Same(p, q) && Math.Abs(p.ID - q.ID) <= Tol))))
                    return fit;
            }
        }
        return null;
    }
}

internal static class FinishPolicy
{
    internal static bool Allow(bool explicitFinish, bool cancelled, int matches, bool complete) =>
        explicitFinish && !cancelled && complete && matches == 1;
    internal static bool ValidInput(string expression) => !string.IsNullOrWhiteSpace(expression) &&
        expression.Length <= 512 && !expression.Any(char.IsControl);
    internal static bool Relevant(string organization, string candidate) =>
        organization.Length == 0 || string.Equals(organization, candidate.Trim(), StringComparison.OrdinalIgnoreCase);
    internal static bool Category(string path, string kind)
    {
        var parts = path.Split(':','/','\\').Select(s=>s.Trim()).ToArray();
        if (CatalogIndex.ExcludedPath(path)) return false;
        return parts.Any(p=>p.Equals(kind,StringComparison.OrdinalIgnoreCase) ||
            p.Equals(kind+"s",StringComparison.OrdinalIgnoreCase) ||
            (kind=="Cross" && p.Equals("Crosses",StringComparison.OrdinalIgnoreCase)));
    }
}
