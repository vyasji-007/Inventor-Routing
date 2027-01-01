using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Routing;

internal sealed record Column(string Key, string Heading, string Units)
{
    public override string ToString() => Heading.Length == 0 || Heading == Key ? Key : $"{Heading}  ({Key})";
}
internal sealed record SizeRow(string Id, string[] Values);
internal sealed record SizeTable(Column[] Columns, SizeRow[] Rows);
// The table column that holds each value. An empty key means the family has no such column.
internal sealed record ColumnMap(string DN = "", string DN2 = "", string OD = "", string OD2 = "", string Wall = "", string Schedule = "")
{
    internal IEnumerable<string> Used => new[] { DN, DN2, OD, OD2, Wall, Schedule }.Where(k => k.Length > 0);
}
internal sealed record FittingSize(string Id, int? DN, int? DN2, double? OD, double? OD2, double? Wall, string Schedule);

// Every company names its columns differently. Headings give a hint and the known pipe sizes confirm it.
internal static class Columns
{
    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex DNName = Rule(@"^\W*(?:(?:branch|outlet|run|inlet|main|abgang|abzweig|small|large)[\s_\-]*)?(?:DN|NW|ND|Nennweite|Nominal[\s_]*(?:Diameter|Size|Pipe[\s_]*Size|Width|Bore)?)(?![A-Za-z])");
    // Headings that stock tables use for the DN when no column is called DN, and the text that names a size.
    private static readonly Regex DNMore = Rule(@"^\W*(?:NND|SIZE_SEL|Dy)(?![A-Za-z])"), SizeText = Rule(@"^\W*(?:Size[\s_]*(?:Designation)?|DESIGNATION)\W*$"), NotSize = Rule(@"length|bolt|thick|press|thread|weight|angle");
    private static readonly Regex ODName = Rule(@"^\W*(?:(?:branch|outlet|run|inlet|main|abgang|abzweig|small|large)[\s_\-]*)?(?:OD|O\.D\.?|D_?a|Pipe[\s_]*OD|Tube[\s_]*OD|Outside[\s_]*Dia\w*|Outer[\s_]*Dia\w*|Rohr[\s_\-]*(?:au(?:ß|ss)en)?durchmesser|Au(?:ß|ss)en(?:durchmesser|[\s\-]*Ø))(?![A-Za-z])");
    private static readonly Regex WallName = Rule(@"wall|wand(?:dicke|st)|^\W*[ts][\s_]?[12a]?\W*$|pipe[\s_]*thick");
    private static readonly Regex OtherThickness = Rule(@"flange|flansch|plate|blatt|gasket|dichtung");
    private static readonly Regex ScheduleName = Rule(@"^\W*sch(?:edule)?(?![A-Za-z])|^\s*SN\s*$");
    private static readonly Regex Second = Rule(@"2|branch|outlet|small|abgang|abzweig|klein");
    private static readonly Regex Whole = Rule(@"\d+(?:[.,]\d+)?");

    private static bool Named(Regex rule, Column c) => rule.IsMatch(c.Heading) || rule.IsMatch(c.Key);
    private static bool IsSecond(Column c) => Second.IsMatch(c.Heading) || (c.Heading.Length == 0 && Second.IsMatch(c.Key));
    private static double Share(int count, int total) => total == 0 ? 0 : (double)count / total;

    // Millimetres, whatever unit the column uses.
    private static double? Length(string text, string units) => Sizes.Number(text) * units.Trim().ToLowerInvariant() switch
    { "cm" => 10, "m" => 1000, "in" or "inch" or "\"" => 25.4, "ft" => 304.8, _ => 1 };
    internal static double? Millimetres(string text, string units) => Length(text, units) is double v ? Math.Round(v, 3) : null;

    private static readonly Regex Inch = Rule(@"(?:(\d+)[\s\-]+)?(\d+)/(\d+)|\d+(?:[.,]\d+)?");
    private static bool IsInch(string units) => units.Trim().ToLowerInvariant() is "in" or "inch" or "\"";
    // ASME tables give the nominal size in inches, such as 1 1/2. A 2 is then DN 50, and a 20 is DN 500.
    private static readonly Regex Metric = Rule(@"^\s*(?:M|DN)\s*\d");
    private static bool Nominal(IReadOnlyCollection<string> texts, string units) => !texts.All(t => t.Length == 0 || Metric.IsMatch(t)) && (IsInch(units) || texts.Any(t => t.Contains('/') && Regex.IsMatch(t, @"(?<!\d)[1-9]/(?:2|4|8|16)(?!\d)")) ||
        texts.Count(t => DN(t, 0, true, true) != null) > texts.Count(t => DN(t, 0, false, true) != null));

    // "50", "DN 50", "DN50/40" and "50x40" all start with the main DN.
    // A table can have sizes that no pipe of Routing has, such as DN 1400 or 63. Strict leaves those out.
    private static int? DN(string text, int position, bool inch = false, bool strict = false)
    {
        if (inch)
        {
            var sizes = Inch.Matches(text);
            if (sizes.Count <= position) return null;
            var m = sizes[position];
            double N(int i) => m.Groups[i].Success && double.TryParse(m.Groups[i].Value, out double n) ? n : 0;
            int? dn = m.Groups[3].Success ? N(3) > 0 ? Sizes.Nominal(N(1) + N(2) / N(3)) : null : Sizes.Number(m.Value) is double whole ? Sizes.Nominal(whole) : null;
            return strict && dn is int d && !Sizes.IsDN(d) ? null : dn;
        }
        var numbers = Whole.Matches(text);
        if (numbers.Count <= position || Sizes.Number(numbers[position].Value) is not double v || v != Math.Floor(v)) return null;
        return Sizes.IsDN((int)v) || !strict && v is >= 3 and <= 4000 ? (int)v : null;
    }

    internal static ColumnMap Guess(SizeTable table, string type)
    {
        int count = table.Rows.Length;
        if (count == 0) return new ColumnMap();
        static bool Size(Column c) => (Named(DNName, c) || Named(DNMore, c) || Named(SizeText, c)) && !Named(NotSize, c);
        var all = table.Columns.Select((c, i) => (Column: c, Text: table.Rows.Select(r => r.Values[i]).ToArray(), Inch: false))
            .Select(c => Size(c.Column) ? c with { Inch = Nominal(c.Text, c.Column.Units) } : c).ToArray();
        bool two = type is "Reducer" or "Tee";

        // A column of known sizes is better than one that only holds whole numbers.
        var named = all.Where(c => Named(DNName, c.Column) && Size(c.Column) && Share(c.Text.Count(t => DN(t, 0, c.Inch) != null), count) >= .8)
            .OrderBy(c => Share(c.Text.Count(t => DN(t, 0, c.Inch, true) != null), count) < .3).ThenBy(c => IsSecond(c.Column)).ToArray();
        if (named.Length == 0) named = all.Where(c => Named(DNMore, c.Column) && Size(c.Column) && Share(c.Text.Count(t => DN(t, 0, c.Inch) != null), count) >= .8).Take(1).ToArray();
        if (named.Length == 0) named = all.Where(c => Named(SizeText, c.Column) && Share(c.Text.Count(t => DN(t, 0, c.Inch, true) != null), count) >= .6).Take(1).ToArray();
        // Some tables keep another number under DN. A column with more known sizes is then the real one.
        double Strict((Column Column, string[] Text, bool Inch) c) => Share(c.Text.Count(t => DN(t, 0, c.Inch, true) != null), count);
        var more = all.Where(c => Named(DNMore, c.Column) && Size(c.Column)).OrderByDescending(Strict).FirstOrDefault();
        if (named.Length > 0 && more.Text != null && Strict(more) > Strict(named[0]) + .2) named = new[] { more };
        var dn = named.FirstOrDefault();
        var dn2 = two ? named.Skip(1).FirstOrDefault(c => !c.Text.SequenceEqual(dn.Text)) : default;
        int?[] main = table.Rows.Select((_, i) => dn.Text == null ? null : DN(dn.Text[i], 0, dn.Inch)).ToArray();
        int?[] side = table.Rows.Select((_, i) => dn2.Text != null ? DN(dn2.Text[i], 0, dn2.Inch) : dn.Text == null || !two ? null : DN(dn.Text[i], 1, dn.Inch)).ToArray();

        // A second DN column that repeats the first is still a DN, never an outside diameter.
        var lengths = all.Where(c => named.All(d => d.Column != c.Column))
            .Select(c => (c.Column, MM: c.Text.Select(t => Millimetres(t, c.Column.Units)).ToArray()))
            .Where(c => c.MM.Count(v => v > 0) >= count * .8).ToArray();
        // Known sizes weigh more than the heading. A flange also has a large diameter called D.
        double Score((Column Column, double?[] MM) c, int?[] dns)
        {
            int known = dns.Count(d => d is int n && Sizes.IsDN(n));
            double fit = known > 0 ? Share(Enumerable.Range(0, count).Count(i => dns[i] is int d && Sizes.IsDN(d) && c.MM[i] is double v && Sizes.Fits(d, v)), known) :
                Share(c.MM.Count(v => v is double d && Sizes.Known(d)), count);
            bool name = Named(ODName, c.Column);
            return fit >= .6 || (name && c.MM.Count(v => v is double d && Sizes.Known(d)) >= count * .5) ? 2 * fit + (name ? 1 : 0) :
                // A clear heading is enough for a size that Routing does not know. A flange has more than one outside diameter.
                name && type != "Flange" ? .6 : 0;
        }
        // Plastic pipe and instrument tube: the size is the outside diameter, and another column repeats it.
        Column? Repeats((Column Column, string[] Text, bool Inch) size, int position)
        {
            if (size.Text == null || type == "Gasket") return null;
            var named = size.Text.Select(t => Exact(t, position, size.Inch)).ToArray();
            bool tube = named.Count(v => v is double d && (size.Inch ? Sizes.Tube.Contains(d) : Sizes.Plastic.Any(p => p == d))) >= Math.Max(1, count * .15);
            return tube ? lengths.Where(c => Enumerable.Range(0, count).Count(i => named[i] is double d && c.MM[i] is double v && Math.Abs(v - d * (size.Inch ? 25.4 : 1)) <= .03) >= count * .9).Select(c => c.Column).FirstOrDefault() : null;
        }
        var od = type == "Gasket" ? default : lengths.Select(c => (c.Column, c.MM, Score: Score(c, main) - (two && IsSecond(c.Column) ? .1 : 0)))
            .Where(c => c.Score > .5).OrderByDescending(c => c.Score).FirstOrDefault();
        if (all.Where(c => Size(c.Column)).OrderBy(c => IsSecond(c.Column)).Select(c => (Size: c, Column: Repeats(c, 0))).FirstOrDefault(c => c.Column != null) is { Column: Column repeated } found)
        {
            od = lengths.Where(c => c.Column == repeated).Select(c => (c.Column, c.MM, 1d)).First();
            if (found.Size.Inch) dn = default;
        }
        (Column Column, double?[] MM) od2 = default;
        if (two && od.Column != null)
        {
            bool sized = side.Any(d => d is int n && Sizes.IsDN(n));
            od2 = lengths.Where(c => c.Column != od.Column && !c.MM.SequenceEqual(od.MM))
                .Select(c => (c.Column, c.MM, Score: Score(c, sized ? side : new int?[count]) + (IsSecond(c.Column) ? .5 : 0)))
                // A length can equal a pipe size by chance. Without a second DN, ask for a matching heading too.
                .Where(c => c.Score > .5 && (sized && c.Score >= 1.2 || Named(ODName, c.Column) || IsSecond(c.Column) && c.Score >= 1.7))
                .OrderByDescending(c => c.Score).Select(c => (c.Column, c.MM)).FirstOrDefault();
            // The larger end comes first when the headings do not say which is which.
            if (od2.Column != null && dn.Column == null && od.MM.Zip(od2.MM, (a, b) => a < b).Count(x => x) > count / 2)
            {
                var swap = (od.Column, od.MM);
                od = (od2.Column, od2.MM, 1);
                od2 = swap;
            }
        }
        var wall = lengths.Where(c => type != "Gasket" && c.Column != od.Column && c.Column != od2.Column && Named(WallName, c.Column) && !Named(OtherThickness, c.Column) &&
                c.MM.Select((v, i) => v is double t && t >= .5 && (od.MM == null || od.MM[i] is not double d || t < d / 3)).Count(x => x) >= count * .8)
            .OrderBy(c => IsSecond(c.Column)).Select(c => c.Column).FirstOrDefault();
        var schedule = all.Where(c => Named(ScheduleName, c.Column)).OrderBy(c => IsSecond(c.Column)).Select(c => c.Column).FirstOrDefault();
        return new ColumnMap(dn.Column?.Key ?? "", dn2.Column?.Key ?? "", od.Column?.Key ?? "", od2.Column?.Key ?? "", wall?.Key ?? "", schedule?.Key ?? "");
    }

    // The number itself, such as 0.3125 for 5/16.
    private static double? Exact(string text, int position, bool inch)
    {
        var found = Inch.Matches(text);
        if (found.Count <= position) return null;
        var m = found[position];
        if (!m.Groups[3].Success) return Sizes.Number(m.Value);
        double N(int i) => m.Groups[i].Success && double.TryParse(m.Groups[i].Value, out double n) ? n : 0;
        return N(3) > 0 ? N(1) + N(2) / N(3) : null;
    }

    private static readonly Regex Reducing = Rule(@"reduc|reduzier|unequal|ungleich");
    internal static bool IsReducing(string type, string name) => type == "Reducer" || type == "Tee" && Reducing.IsMatch(name);
    // Many flanged, threaded and socket fittings give only the DN. Finish then compares the DN, and the model of the part confirms the OD.
    internal static bool Complete(ColumnMap map, string type) => type.Length > 0 && (map.DN.Length > 0 || map.OD.Length > 0);

    internal static IEnumerable<FittingSize> Read(SizeTable table, ColumnMap map, string type)
    {
        int At(string key) => key.Length == 0 ? -1 : Array.FindIndex(table.Columns, c => c.Key == key);
        int dn = At(map.DN), dn2 = At(map.DN2), od = At(map.OD), od2 = At(map.OD2), wall = At(map.Wall), schedule = At(map.Schedule);
        bool two = type is "Reducer" or "Tee";
        bool InchAt(int i) => i >= 0 && Nominal(table.Rows.Select(r => r.Values[i]).ToArray(), table.Columns[i].Units);
        bool inch = InchAt(dn), inch2 = InchAt(dn2);
        foreach (var row in table.Rows)
        {
            double? Value(int i) => i < 0 ? null : Millimetres(row.Values[i], table.Columns[i].Units);
            double? first = Value(od), second = two ? Value(od2) : null;
            yield return new FittingSize(row.Id,
                dn >= 0 ? DN(row.Values[dn], 0, inch) : first is double a && type != "Gasket" ? Sizes.DN(a) : null,
                !two ? null : dn2 >= 0 ? DN(row.Values[dn2], 0, inch2) : dn >= 0 && DN(row.Values[dn], 1, inch) is int n ? n : second is double b ? Sizes.DN(b) : null,
                first, second, Value(wall), schedule < 0 ? "" : row.Values[schedule]);
        }
    }
}
