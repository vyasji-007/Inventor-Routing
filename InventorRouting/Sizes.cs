using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Routing;

// Pipe sizes from the DN chart and the Pipe Fitting Dimensions sheet.
// They only help to recognise columns. The saved size always comes from Content Center.
internal static class Sizes
{
    internal sealed record Pipe(int DN, params double[] OD);
    // DN, chart OD, EN OD, then hygienic tube OD where the sheet has one. Millimetres.
    internal static readonly Pipe[] All =
    {
        new(6, 10.3, 10.2, 8),
        new(8, 13.7, 13.5, 10),
        new(10, 17.1, 17.2, 13),
        new(15, 21.3, 19),
        new(20, 26.7, 26.9, 23),
        new(25, 33.4, 33.7, 29),
        new(32, 42.2, 42.4, 35),
        new(40, 48.3, 41),
        new(50, 60.3, 53),
        new(65, 73, 76.1, 70),
        new(80, 88.9, 85),
        new(90, 101.6),
        new(100, 114.3, 104),
        new(125, 141.3, 139.7, 129),
        new(150, 168.3, 154),
        new(200, 219.1, 204),
        new(250, 273),
        new(300, 323.8, 323.9),
        new(350, 355.6),
        new(400, 406.4),
        new(450, 457),
        new(500, 508),
        new(550, 559),
        new(600, 610),
        new(650, 660),
        new(700, 711),
        new(750, 762),
        new(800, 813),
        new(850, 864),
        new(900, 914),
        new(950, 965),
        new(1000, 1016),
        new(1050, 1067),
        new(1100, 1118),
        new(1150, 1168),
        new(1200, 1219),
    };
    // Tube sizes used by the inch and ISO series of the hygienic standards.
    private static readonly double[] Series = { 12, 12.7, 17.2, 19.05, 25, 25.4, 38, 38.1, 40, 50.8, 51, 63.5, 70, 76.2, 101.6, 152.4 };
    private static readonly Dictionary<int, Pipe> byDN = All.ToDictionary(p => p.DN);
    private const double Tolerance = .16;

    internal static bool IsDN(int dn) => byDN.ContainsKey(dn);
    internal static bool Fits(int dn, double od) => byDN.TryGetValue(dn, out var pipe) && pipe.OD.Any(d => Math.Abs(d - od) <= Tolerance);
    internal static bool Known(double od) => All.Any(p => p.OD.Any(d => Math.Abs(d - od) <= Tolerance)) || Series.Any(d => Math.Abs(d - od) <= Tolerance);
    // The rule for saving a size: a known DN with the OD that belongs to it. Gaskets often list only the DN.
    internal static bool Matches(FittingSize size, bool named, string type) => size.OD is double od ?
        named ? size.DN is int dn && Fits(dn, od) : Known(od) : type == "Gasket" && named && size.DN != null;
    // Only when a single DN has this OD.
    internal static int? DN(double od)
    {
        var found = All.Where(p => Fits(p.DN, od)).ToArray();
        return found.Length == 1 ? found[0].DN : null;
    }
    internal static double? Number(string? text) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;
}
