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
    // Outside diameters of the same DN in ASME, JIS, GOST and older DIN and ISO tables. They only help to recognise a column.
    private static readonly Dictionary<int, double[]> Elsewhere = new()
    {
        [6] = new double[] { 10d, 10.5 }, [8] = new double[] { 13.8 }, [10] = new double[] { 14, 17.3 }, [15] = new double[] { 18, 20, 21.7 }, [20] = new double[] { 25, 26.8, 27.2 }, [25] = new double[] { 30, 32, 33.5, 34 }, [32] = new double[] { 38, 42.7 },
        [40] = new double[] { 44.5, 45, 48, 48.6 }, [50] = new double[] { 57, 60, 60.5 }, [65] = new double[] { 75.5, 76, 76.3 }, [80] = new double[] { 88.5, 89, 89.1 }, [100] = new double[] { 108, 114 }, [125] = new double[] { 133, 139.8, 140 },
        [150] = new double[] { 159, 165, 165.2, 168 }, [200] = new double[] { 216.3, 219 }, [250] = new double[] { 267.4 }, [300] = new double[] { 318.5, 325 }, [350] = new double[] { 368, 377 }, [400] = new double[] { 419, 426 }, [450] = new double[] { 457.2, 480 },
        [500] = new double[] { 530d }, [550] = new double[] { 558.8 }, [600] = new double[] { 609.6, 630 }, [650] = new double[] { 660.4 }, [700] = new double[] { 711.2, 720 }, [800] = new double[] { 812.8, 820 }, [850] = new double[] { 863.6 }, [900] = new double[] { 914.4, 920 },
        [950] = new double[] { 965.2 }, [1000] = new double[] { 1020d }, [1050] = new double[] { 1066.8 }, [1100] = new double[] { 1117.6 }, [1150] = new double[] { 1168.4 }, [1200] = new double[] { 1219.2, 1220 }
    };
    // Nominal pipe sizes in inches that are not 25 mm for each inch.
    private static readonly Dictionary<double, int> Inches = new()
    { [.125] = 6, [.25] = 8, [.375] = 10, [.5] = 15, [.75] = 20, [1] = 25, [1.25] = 32, [1.5] = 40, [2] = 50, [2.5] = 65, [3] = 80, [3.5] = 90, [4] = 100, [5] = 125, [6] = 150 };
    internal static int? Nominal(double inch) => Inches.TryGetValue(inch, out int dn) ? dn : inch is >= 8 and <= 160 && inch == Math.Floor(inch) ? (int)inch * 25 : null;
    // Tube sizes used by the inch and ISO series of the hygienic standards.
    private static readonly double[] Series = { 12, 12.7, 17.2, 19.05, 25, 25.4, 38, 38.1, 40, 50.8, 51, 63.5, 70, 76.2, 101.6, 152.4 };
    private static readonly Dictionary<int, Pipe> byDN = All.ToDictionary(p => p.DN);
    private const double Tolerance = .16;

    internal static bool IsDN(int dn) => byDN.ContainsKey(dn);
    // Plastic pipe is named after its outside diameter. These numbers are never the DN of a steel pipe.
    internal static readonly int[] Plastic = { 63, 75, 110, 140, 160, 180, 225, 280, 315, 355, 630 };
    // The same for instrument tube in inches, such as 5/16.
    internal static readonly double[] Tube = { .1875, .3125, .4375, .5625, .625, .875 };
    // Every DN that a pipe with this OD can have. Larger pipes follow the same rule as the last sizes of the chart.
    internal static int[] DNs(double od)
    {
        var found = All.Where(p => Fits(p.DN, od)).Select(p => p.DN).ToList();
        if (Plastic.FirstOrDefault(p => Math.Abs(p - od) <= Tolerance) is int same and > 0) found.Add(same);
        if (od > 1230 && (int)Math.Round(od / 101.6) * 100 is int large && Math.Abs(large * 1.016 - od) <= 8) found.Add(large);
        return found.ToArray();
    }
    internal static bool Fits(int dn, double od) => byDN.TryGetValue(dn, out var pipe) && pipe.OD.Concat(Elsewhere.GetValueOrDefault(dn, Array.Empty<double>())).Any(d => Math.Abs(d - od) <= Tolerance);
    // Without a DN beside it, a small round number can be any length. So only the larger sizes of other tables count here.
    internal static bool Known(double od) => All.Any(p => p.DN >= 50 ? Fits(p.DN, od) : p.OD.Any(d => Math.Abs(d - od) <= Tolerance)) || Series.Any(d => Math.Abs(d - od) <= Tolerance);
    // Only when a single DN has this OD.
    internal static int? DN(double od)
    {
        var found = All.Where(p => p.OD.Any(d => Math.Abs(d - od) <= Tolerance)).ToArray();
        return found.Length == 1 ? found[0].DN : null;
    }
    internal static double? Number(string? text) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;
}
