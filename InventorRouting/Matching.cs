using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Routing;

// What a fabricated fitting needs from Content Center. Millimetres and degrees.
// OD2 belongs to the smaller end of a reducer or to the branch of a tee.
// Each group of sizes lists the ways a table can give the same dimension.
internal sealed record Want(string Type, double OD, double OD2, double Wall, double Angle, bool Eccentric, string[] Standards, double[][] Sizes)
{
    internal string Key => string.Join("|", new[] { Type, Eccentric ? "E" : "", string.Join(",", Standards) }
        .Concat(new[] { OD, OD2, Wall, Angle }.Concat(Sizes.SelectMany(g => g)).Select(v => v.ToString("0.##", CultureInfo.InvariantCulture))));
    private static string N(double v) => v.ToString("0.##", CultureInfo.CurrentCulture);
    public override string ToString() => $"{Type} OD {N(OD)}{(Math.Abs(OD - OD2) > .1 ? " / " + N(OD2) : "")}{(Type == "Elbow" ? $", {N(Angle)}°" : "")}{(Standards.Length > 0 ? ", " + string.Join(" or ", Standards) : "")}";
}

internal sealed record Candidate(Family Family, string Row, double? Wall, string Warning = "");

// Ranks the saved sizes. It reads only the saved list, never Content Center.
internal static class Matcher
{
    private const double SameOD = .06, SameSize = .6;
    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex Degrees = Rule(@"(?<![\d.,])(\d{2,3}(?:[.,]\d+)?)\s*(?:°|deg|grad(?![a-z]))"), Named = Rule(@"(?:elbows?|bends?|b(?:o|ö|oe)gen)[^\d]{0,6}(22[.,]5|30|45|60|90|135|180)(?![\d.,])");
    private static readonly Regex AngleName = Rule(@"angle|winkel"), Off = Rule(@"(?<![a-z])(?:ecc|exz|ecz)"), Even = Rule(@"(?<![a-z])(?:conc|konz)");

    private static double? AngleOf(string name)
    {
        var found = Degrees.Matches(name).Concat(Named.Matches(name)).Select(m => Sizes.Number(m.Groups[1].Value)).Distinct().ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    internal static Candidate[] Rank(Library library, Want want)
    {
        var result = new List<(Candidate Item, int Level, double Part, double Wall, int Angle, int Size)>();
        foreach (var family in library.Families.Where(f => f.Ready && f.Type == want.Type))
        {
            // Another standard or a warning is only a second choice. It never comes before a part without one.
            bool same = want.Standards.Length == 0 || want.Standards.Any(s => s.StartsWith(family.Standard, StringComparison.Ordinal));
            if (want.Type == "Reducer" && (want.Eccentric ? Even : Off).IsMatch(family.Name)) continue;
            double? named = want.Type == "Elbow" ? AngleOf(family.Name) : null;
            if (named is double a && Math.Abs(a - want.Angle) > .1) continue;
            SizeTable table;
            try { table = library.Table(family); }
            catch (System.IO.IOException) { continue; }
            // EN 10253-2 and EN 10253-4 are different materials with the same sizes.
            var parts = want.Standards.Select(s => s.Substring(family.Standard.Length * (s.StartsWith(family.Standard, StringComparison.Ordinal) ? 1 : 0))).Where(p => p.StartsWith("-", StringComparison.Ordinal)).ToArray();
            string number = family.Standard.Split(' ')[^1];
            double part = parts.Length == 0 || parts.Any(p => family.Name.Contains(number + p, StringComparison.Ordinal)) ? 0 : family.Name.Contains(number + "-", StringComparison.Ordinal) ? 2 : 1;
            int angleColumn = Array.FindIndex(table.Columns, c => AngleName.IsMatch(c.Heading) || AngleName.IsMatch(c.Key));
            foreach (var (row, size) in table.Rows.Zip(Columns.Read(table, family.Map, family.Type)))
            {
                if (size.OD is not double od || Math.Abs(od - want.OD) > SameOD) continue;
                if (want.Type != "Elbow" && Math.Abs((size.OD2 ?? od) - want.OD2) > SameOD) continue;
                double? angle = named ?? (want.Type == "Elbow" && angleColumn >= 0 ? Sizes.Number(row.Values[angleColumn].TrimEnd('°', ' ')) : null);
                if (angle is double g && g > 0 && Math.Abs(g - want.Angle) > .1) continue;
                var values = row.Values.Select((v, i) => Columns.Millimetres(v, table.Columns[i].Units)).OfType<double>().ToArray();
                int missing = want.Sizes.Count(group => !group.Any(s => values.Any(v => Math.Abs(v - s) <= SameSize)));
                double wall = size.Wall is double w ? Math.Round(Math.Abs(w - want.Wall), 1) : .5;
                string warning = string.Join("; ", new[] { same || !Rules.Listed(family.Standard) ? "" : "standard is " + family.Standard, family.Warning, Rules.SizeWarning(table, row) ?? "" }.Where(w => w.Length > 0));
                int level = family.Warning.Length > 0 ? 2 : warning.Length > 0 ? 1 : 0;
                result.Add((new Candidate(family, row.Id, size.Wall, warning), level, part, wall, angle == null && want.Type == "Elbow" ? 1 : 0, missing));
            }
        }
        return result.OrderBy(r => r.Level).ThenBy(r => r.Part).ThenBy(r => r.Wall).ThenBy(r => r.Angle).ThenBy(r => r.Size).Select(r => r.Item).ToArray();
    }
}

// One end of a fitting that is to be replaced. Free ends may slide along their axis, because a pipe or nothing follows them.
internal sealed record FitEnd(XYZ Center, XYZ Normal, double OD, bool Free);

// Where the replacement goes. Shift is how far each end moves outward along its own axis (cm).
internal sealed class Swap
{
    private const double Tolerance = 1e-5, SameOD = .006;
    internal CatalogPort[] Ports { get; private init; } = Array.Empty<CatalogPort>();
    internal double[] Shift { get; private init; } = Array.Empty<double>();
    private XYZ a1, a2, a3, b1, b2, b3, from, to;
    internal XYZ Rotate(XYZ v) => b1 * v.Dot(a1) + b2 * v.Dot(a2) + b3 * v.Dot(a3);
    internal XYZ At(XYZ p) => to + Rotate(p - from);

    // Shape says whether the ends have the right diameters and directions at all, whatever their lengths.
    internal static Swap? Find(IReadOnlyList<FitEnd> need, IReadOnlyList<CatalogPort> have, out bool shape)
    {
        shape = false;
        Swap? best = null;
        foreach (var ports in Assign(need, have, Array.Empty<CatalogPort>()))
        {
            var swap = Try(need, ports, ref shape);
            if (swap != null && (best == null || swap.Shift.Sum(Math.Abs) < best.Shift.Sum(Math.Abs) - Tolerance)) best = swap;
        }
        return best;
    }

    private static IEnumerable<CatalogPort[]> Assign(IReadOnlyList<FitEnd> need, IReadOnlyList<CatalogPort> have, CatalogPort[] chosen)
    {
        if (chosen.Length == need.Count) { yield return chosen; yield break; }
        foreach (var port in have.Where(p => !chosen.Contains(p) && Math.Abs(p.OD - need[chosen.Length].OD) <= SameOD))
            foreach (var full in Assign(need, have, chosen.Append(port).ToArray())) yield return full;
    }

    private static Swap? Try(IReadOnlyList<FitEnd> need, CatalogPort[] ports, ref bool shape)
    {
        int n = need.Count;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                if (Math.Abs(need[i].Normal.Dot(need[j].Normal) - ports[i].Normal.Dot(ports[j].Normal)) > Tolerance) return null;
        int other = Enumerable.Range(1, n - 1).FirstOrDefault(i => Math.Abs(need[0].Normal.Dot(need[i].Normal)) < 1 - 1e-6);
        XYZ side, wanted, from, to;
        XYZ z = ports[0].Normal, w = need[0].Normal;
        if (other > 0)
        {
            side = ports[other].Normal - z * z.Dot(ports[other].Normal);
            wanted = need[other].Normal - w * w.Dot(need[other].Normal);
            // The axes cross at the centre of the bend or tee. That point stays where it is.
            if (Cross(ports[0].Center, z, ports[other].Center, ports[other].Normal) is not XYZ a ||
                Cross(need[0].Center, w, need[other].Center, need[other].Normal) is not XYZ b) return null;
            (from, to) = (a, b);
        }
        else
        {
            var d = ports[1].Center - ports[0].Center;
            var e = need[1].Center - need[0].Center;
            side = d - z * d.Dot(z);
            wanted = e - w * e.Dot(w);
            if (side.Length < Tolerance != wanted.Length < Tolerance) return null;
            if (side.Length < Tolerance) { side = Segment.Transverse(z, 0); wanted = Segment.Transverse(w, 0); }
            (from, to) = (ports[0].Center, need[0].Center);
        }
        XYZ x = side.Unit(), u = wanted.Unit();
        Swap Make(XYZ target, double[] shift) => new() { Ports = ports, Shift = shift, a1 = x, a2 = z.Cross(x), a3 = z, b1 = u, b2 = w.Cross(u), b3 = w, from = from, to = target };
        double[]? Shifts(Swap s)
        {
            var result = new double[n];
            for (int i = 0; i < n; i++)
            {
                var move = s.At(ports[i].Center) - need[i].Center;
                result[i] = move.Dot(need[i].Normal);
                if ((move - need[i].Normal * result[i]).Length > Tolerance || (s.Rotate(ports[i].Normal) - need[i].Normal).Length > Tolerance) return null;
            }
            return result;
        }
        var placed = Make(to, Array.Empty<double>());
        if (Enumerable.Range(0, n).Any(i => (placed.Rotate(ports[i].Normal) - need[i].Normal).Length > Tolerance)) return null;
        shape = true;
        if (Shifts(placed) is not double[] shift) return null;
        if (other == 0)
        {
            // On a single axis the part can slide until the fixed end meets its neighbour.
            int fixedEnd = Enumerable.Range(0, n).FirstOrDefault(i => !need[i].Free);
            to += need[fixedEnd].Normal * -shift[fixedEnd];
            placed = Make(to, Array.Empty<double>());
            if (Shifts(placed) is not double[] slid) return null;
            shift = slid;
        }
        return Enumerable.Range(0, n).Any(i => !need[i].Free && Math.Abs(shift[i]) > Tolerance) ? null : Make(to, shift);
    }

    // The point where two axes meet, or null when they miss each other.
    private static XYZ? Cross(XYZ p, XYZ d, XYZ q, XYZ e)
    {
        double c = d.Dot(e), k = 1 - c * c;
        if (k < 1e-9) return null;
        var r = q - p;
        double s = (r.Dot(d) - c * r.Dot(e)) / k, t = (c * r.Dot(d) - r.Dot(e)) / k;
        XYZ a = p + d * s, b = q + e * t;
        return (a - b).Length > 1e-4 ? null : a;
    }
}
