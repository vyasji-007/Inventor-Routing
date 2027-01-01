using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Routing;

// One row of the Pipe Fitting Dimensions sheet, in millimetres. Row is the row number in that sheet.
internal sealed record Fitting(string Type, string Standard, string Variant, int? DN, int? DN2, double? OD, double? OD2, double? ChartOD, double? ChartOD2,
    double? Wall, double? Wall2, double? Angle, double? Radius, double StraightEnd, double? Length, double? Height, bool Eccentric,
    double? Outer, double? Inner, double? Thickness, int Row);

// A row that fits the connected end. OD and OD2 are the pipe sizes at the connected end and at the other end.
internal sealed record Option(Fitting Row, double OD, double OD2, bool Turned = false)
{
    internal double? Wall => Turned ? Row.Wall2 : Row.Wall;
    internal double? Wall2 => Turned ? Row.Wall : Row.Wall2;
    private static string N(double? v) => v?.ToString("0.###", CultureInfo.CurrentCulture) ?? "";
    private string Second => (Turned ? Row.DN : Row.DN2) is int dn ? "DN " + dn : N(OD2);
    public override string ToString()
    {
        string dn = (Turned ? Row.DN2 : Row.DN) is int n ? "DN " + n + "  ·  " : "";
        return Row.Type switch
        {
            "Elbow" => $"{dn}{Row.Variant.Replace(" / ", " ")}  ·  R {N(Row.Radius)}{(Row.StraightEnd > 0 ? " + " + N(Row.StraightEnd) : "")}  ·  {Row.Standard}",
            "Reducer" => $"{dn.Replace("  ·  ", "")} → {Second}  ·  OD {N(OD2)}  ·  L {N(Row.Length)}  ·  {Row.Standard}{Series}",
            "Tee" => $"DN {Row.DN} × {Row.DN2}  ·  {Row.Variant.Replace(" / ", " ")}  ·  F {N(Row.Height)}  ·  {Row.Standard}",
            "Flange" => $"{dn}{Row.Variant.Replace(" / ", " ")}  ·  D {N(Row.Outer)}  ·  L {N(Row.Length)}  ·  {Row.Standard}",
            "Pipe" when Row.Variant.Length > 0 => Row.Variant,
            "Pipe" => $"{dn}OD {N(Row.OD)}{(Row.Wall != null ? " × " + N(Row.Wall) : "  ·  wall of the connected pipe")}  ·  {Row.Standard}",
            _ => $"{dn}{Row.Variant.Replace("Clamp / ", "")}  ·  {N(Row.Inner)} / {N(Row.Outer)}{(Row.Thickness != null ? " × " + N(Row.Thickness) : "")}  ·  {Row.Standard}"
        };
    }
    private string Series => Row.Variant.Contains("series") ? "  ·  " + Row.Variant.Substring(Row.Variant.IndexOf("series", StringComparison.Ordinal)) : "";
}

// What a flange or gasket passes on to the part that closes the joint. Millimetres.
internal sealed record Joint(double FlangeOD, double Bore, double? PipeOD = null, Fitting? Row = null, bool Gasketed = false);

// The fabricated sizes. To correct one, edit Dimensions.csv and rebuild.
internal static class Table
{
    internal static readonly Fitting[] All = Load();
    private const double Tolerance = .06;
    private static bool Near(double? a, double? b) => a is double x && b is double y && Math.Abs(x - y) <= Tolerance;

    private static Fitting[] Load()
    {
        using var stream = typeof(Table).Assembly.GetManifestResourceStream("Dimensions.csv") ?? throw new IOException("The dimension table is missing.");
        using var reader = new StreamReader(stream);
        reader.ReadLine();
        var rows = new List<Fitting>();
        while (reader.ReadLine() is string line)
        {
            if (line.Length == 0) continue;
            var c = line.Split(',');
            double? D(int i) => c[i].Length == 0 ? null : double.Parse(c[i], CultureInfo.InvariantCulture);
            int? I(int i) => c[i].Length == 0 ? null : int.Parse(c[i], CultureInfo.InvariantCulture);
            rows.Add(new Fitting(c[0], c[1], c[2], I(3), I(4), D(5), D(6), D(7), D(8), D(9), D(10), D(11), D(12), D(13) ?? 0, D(14), D(15), c[16] == "1", D(17), D(18), D(19), I(20) ?? 0));
        }
        return rows.ToArray();
    }

    // Uses the EN outside diameters of the sheet, or those of the DN chart when only they fit the pipe.
    private static Option? Fit(Fitting row, double od)
    {
        bool two = row.OD2 != null;
        if (Near(row.OD, od)) return new(row, od, row.OD2 ?? od);
        if (Near(row.ChartOD, od)) return new(row, od, row.ChartOD2 ?? od);
        if (two && Near(row.OD2, od)) return new(row, od, row.OD!.Value, true);
        if (two && Near(row.ChartOD2, od)) return new(row, od, row.ChartOD!.Value, true);
        return null;
    }

    internal static Option[] Elbows(double od, double id) => Fits("Elbow", od)
        .OrderBy(o => o.Row.Angle == 90 ? 0 : 1).ThenBy(o => o.Row.Angle).ThenBy(o => o.Row.Variant.Contains("3D") ? 0 : 1)
        // Prefer a row with the wall of the pipe, or one that takes over the pipe's wall.
        .ThenBy(o => o.Wall is double t ? Math.Round(Math.Abs(t - (od - id) / 2), 2) : 0).ToArray();
    internal static Option[] Reducers(double od, bool eccentric) => Fits("Reducer", od).Where(o => o.Row.Eccentric == eccentric)
        .OrderBy(o => o.Turned).ThenBy(o => o.Turned ? o.OD2 : -o.OD2).ToArray();
    internal static Option[] Tees(double od) => Fits("Tee", od).OrderBy(o => o.Turned).ThenBy(o => o.Row.DN != o.Row.DN2).ThenBy(o => -o.OD2).ToArray();
    private static IEnumerable<Option> Fits(string type, double od) => All.Where(r => r.Type == type).Select(r => Fit(r, od)).OfType<Option>();

    // The pipe sizes behind the elbows of the sheet, smallest first.
    private static readonly Fitting[] pipes = All.Where(r => r.Type == "Elbow" && r.OD != null).GroupBy(r => (r.DN, r.OD, r.Wall))
        .OrderBy(g => g.Key.OD).ThenBy(g => g.Key.Wall ?? double.MaxValue)
        .Select(g => Size(g.Key.DN, g.Key.OD!.Value, g.Key.Wall, string.Join(" / ", g.Select(r => r.Standard).Distinct()), "")).ToArray();
    private static Fitting Size(int? dn, double od, double? wall, string standard, string variant) =>
        new("Pipe", standard, variant, dn, null, od, null, null, null, wall, null, null, null, 0, null, null, false, null, null, null, 0);
    // The size of the connected end comes first, so that a pipe keeps its diameter unless another one is chosen.
    internal static Option[] Pipes(double od, double id) => pipes.Prepend(Size(null, od, (od - id) / 2, "", "Same as the connected end"))
        .Select(r => new Option(r, r.OD!.Value, r.OD.Value)).ToArray();
    // Sizes from the standard of the pipe come first, starting at DN 15 when the pipe is large enough for it.
    internal static Option[] Olets(double pipe, double inside)
    {
        var standards = pipes.Where(r => Near(r.OD, pipe)).SelectMany(r => r.Standard.Split(" / ")).ToHashSet();
        double wall = (pipe - inside) / 2;
        return pipes.Where(r => r.OD <= pipe * Segment.LargestOlet && r.OD - 2 * (r.Wall ?? wall) <= inside * Segment.LargestOlet).OrderBy(r => !r.Standard.Split(" / ").Any(standards.Contains)).ThenBy(r => r.DN < 15)
            .Select(r => new Option(r, r.OD!.Value, r.OD.Value)).ToArray();
    }

    // Without a joint the flange welds to the pipe. With one it closes the joint face to face.
    internal static Option[] Flanges(double od, Joint? joint)
    {
        if (joint == null) return Fits("Flange", od).ToArray();
        var rows = All.Where(r => r.Type == "Flange");
        var row = joint.Row;
        if (row != null) rows = rows.Where(r => r.Standard == row.Standard && r.DN == row.DN)
            // A collar flange closes against a groove flange.
            .OrderBy(r => row.Variant.StartsWith("Collar", StringComparison.Ordinal) ? !r.Variant.StartsWith("Groove", StringComparison.Ordinal) :
                row.Variant.StartsWith("Groove", StringComparison.Ordinal) ? !r.Variant.StartsWith("Collar", StringComparison.Ordinal) : r.Variant != row.Variant);
        else rows = rows.Where(r => joint.PipeOD != null ? Near(r.OD, joint.PipeOD) : Near(r.Outer, joint.FlangeOD))
            .OrderBy(r => !Near(r.Outer, joint.FlangeOD)).ThenBy(r => Math.Abs(r.Inner!.Value - joint.Bore));
        return rows.Select(r => new Option(r, r.OD!.Value, r.OD!.Value)).ToArray();
    }

    internal static Option[] Gaskets(double od, double bore, Joint? joint)
    {
        var rows = All.Where(r => r.Type == "Gasket");
        var row = joint?.Row;
        double? pipe = joint == null ? od : joint.PipeOD ?? row?.OD;
        bool Clamp(Fitting r) => r.Standard == "ISO 2852" && Near(r.Outer, joint?.FlangeOD ?? od) && Math.Abs(r.Inner!.Value - (joint?.Bore ?? bore)) <= 1.5;
        rows = row != null ? rows.Where(r => row.Standard.StartsWith(r.Standard, StringComparison.Ordinal) && r.DN == row.DN || row.Standard == "DIN 32676" && Clamp(r))
            : rows.Where(r => Near(r.OD, pipe) || Clamp(r));
        return rows.Select(r => new Option(r, r.Outer!.Value, r.Outer!.Value)).ToArray();
    }

    // The standards whose table rows have these dimensions. Length is a radius, a reducer length or a run length.
    internal static string[] StandardsOf(string type, double od, double od2, double angle, double length) => All.Where(r => r.Type == type &&
            (Near(r.OD, od) || Near(r.ChartOD, od)) && (type == "Elbow" || Near(r.OD2, od2) || Near(r.ChartOD2, od2)) && (type != "Elbow" || Near(r.Angle, angle)) &&
            Near(type == "Elbow" ? r.Radius : r.Length, length)).Select(r => r.Standard).Distinct().ToArray();

    // Recognises a flange of the table when its face is selected in the model.
    internal static Joint? Face(double od, double id)
    {
        var row = All.FirstOrDefault(r => r.Type == "Flange" && Near(r.Outer, od) && Near(r.Inner, id));
        return row == null ? null : new Joint(od, id, row.OD, row);
    }
}
