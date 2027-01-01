using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using Inventor;
using Routing;
using Column = Routing.Column;
using Columns = Routing.Columns;
using File = System.IO.File;

public class Fake : DispatchProxy
{
    internal Dictionary<string, Func<object?>> Values = new();
    internal static readonly List<string> Calls = new();
    internal string Name = "";
    internal Func<object, object>? Items;
    internal static T Make<T>(string name, params (string Member, Func<object?> Value)[] members) where T : class
    {
        object proxy = Create<T, Fake>();
        ((Fake)proxy).Name = name;
        foreach (var m in members) ((Fake)proxy).Values["get_" + m.Member] = m.Value;
        return (T)proxy;
    }
    internal static T List<T>(IEnumerable items) where T : class
    {
        object proxy = Create<T, Fake>();
        ((Fake)proxy).Values["GetEnumerator"] = items.GetEnumerator;
        return (T)proxy;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Calls.Add(Name + "." + method!.Name);
        if (method.Name == "get_Item" && Items != null) return Items(args![0]!);
        return Values.TryGetValue(method.Name, out var value) ? value() : throw new Exception("Unexpected call: " + Name + "." + method.Name);
    }
}

internal static class Program
{
    private sealed record Sample(string Type, string Variant, string Standard, double?[][] Rows);
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Same<T>(T want, T got, string text) => Check(Equals(want, got), $"{text}: expected {want}, got {got}");

    // Rows are text, the way Content Center returns them.
    private static ContentFamily Family(string name, string organization, string standard, (string Key, string Heading, string Units)[] columns, string[][] rows,
        string library = "Sample", string revision = "1")
    {
        var cols = columns.Select(c => Fake.Make<ContentTableColumn>(name, ("InternalName", () => c.Key), ("DisplayHeading", () => c.Heading), ("Units", () => c.Units))).ToArray();
        var lines = rows.Select((r, i) =>
        {
            var row = Fake.Make<ContentTableRow>(name, ("IsSuppressed", () => false), ("ContentIdentifier", () => name + "#" + i));
            ((Fake)(object)row).Items = key => Fake.Make<ContentTableCell>(name, ("Value", () => r[Array.FindIndex(columns, c => c.Key == (string)key)]));
            return row;
        }).ToArray();
        return Fake.Make<ContentFamily>(name, ("DisplayName", () => name), ("StandardOrganization", () => organization), ("Standard", () => standard), ("LibraryName", () => library),
            ("ContentIdentifier", () => "id " + name), ("Description", () => ""), ("RevisionId", () => revision), ("IsCustom", () => false),
            ("TableColumns", () => Fake.List<ContentTableColumns>(cols)), ("TableRows", () => Fake.List<ContentTableRows>(lines)));
    }
    private static ContentTreeViewNode Node(string name, string path, ContentFamily[] families, params ContentTreeViewNode[] children) =>
        Fake.Make<ContentTreeViewNode>(name, ("DisplayName", () => name), ("InternalName", () => name), ("FullTreeViewPath", () => path),
            ("ChildNodes", () => Fake.List<ContentTreeViewNodesEnumerator>(children)), ("Families", () => Fake.List<ContentFamiliesEnumerator>(families)));
    private static Inventor.Application App(ContentTreeViewNode top) =>
        Fake.Make<Inventor.Application>("App", ("ContentCenter", () => Fake.Make<ContentCenter>("Center", ("TreeViewTopNode", () => top))));
    private static void Run(Library library, Inventor.Application app) { foreach (var _ in library.Update(app)) { } }

    private static readonly (string Key, string Heading, string Units)[][] Styles =
    {
        new[] { ("DN", "DN", ""), ("DN2", "DN 2", ""), ("OD", "Outside Diameter", "mm"), ("OD2", "Outside Diameter 2", "mm"), ("T", "Wall Thickness", "mm"), ("L", "Length", "mm"), ("D", "Flange Diameter", "mm") },
        new[] { ("NW1", "Nennweite 1", ""), ("NW2", "Nennweite 2", ""), ("DA1", "d1", "mm"), ("DA2", "d2", "mm"), ("S", "s", "mm"), ("A", "a", "mm"), ("D9", "D", "mm") },
        new[] { ("C1", "Nominal Diameter", ""), ("C2", "Branch Nominal Diameter", ""), ("C3", "A", "cm"), ("C4", "B", "cm"), ("C5", "Wanddicke", "cm"), ("C6", "C", "cm"), ("C7", "E", "cm") }
    };

    [STAThread]
    private static int Main(string[] args)
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Routing test " + Guid.NewGuid().ToString("N"));
        try
        {
            // An optional second argument runs one half, so that both can run side by side.
            string? folder = System.IO.Path.GetDirectoryName(args.FirstOrDefault()), half = args.ElementAtOrDefault(1);
            if (half is null or "library")
            {
                RulesTest();
                SampleTest(root);
                ScanTest(root + " b", args.FirstOrDefault());
                ContinueTest.Run(folder);
                ReplaceTest.Swaps();
            }
            if (half is null or "edit") { EditTest.Ports(); EditTest.Keyboard(); EditTest.Dialog(folder ?? ""); }
            if (half is null or "security") SecurityTest.Run();
            if (half is null or "olet") OletTest.Run(folder ?? "");
            if (half is null or "window") RouteTest.Run(folder ?? "");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("FAIL " + ex); return 1; }
        finally { foreach (var f in new[] { root, root + " b" }) if (Directory.Exists(f)) Directory.Delete(f, true); }
    }

    private static void RulesTest()
    {
        foreach (var (org, std, name, folder, want) in new[]
        {
            ("DIN", "DIN EN 1092-1", "Plate Flange", "", "EN 1092"), ("", "", "Bogen 90° DIN11865-A", "", "DIN 11865"), ("EN", "10253-2", "Elbow", "", "EN 10253"),
            ("DIN", "EN10374", "T", "", "EN 10374"), ("ISO", "ISO 2852", "Seal", "", "ISO 2852"), ("DIN", "DIN 2852", "Union", "", null), ("JB", "JB/T 1092-1991", "O-ring", "", null),
            ("DIN", "DIN 2605", "Elbow", "EN 10253", null), ("", "", "Bogen 90 kurz", "Rohr:EN 10253-4:Bogen", "EN 10253"), ("ANSI", "ASME B16.9", "Elbow", "", null),
            ("DIN", "DIN 110253", "Elbow", "", null), ("DIN", "DIN EN 10357", "Tube", "DIN 11865", null), ("DIN", "DIN 32676-A", "Klemmstutzen", "", "DIN 32676"), ("", "", "Bogen 11865 Reihe A", "", "DIN 11865"), ("", "10253", "T", "", "EN 10253"), ("", "Werksnorm 10374-2", "T", "", "EN 10374"), ("", "", "Elbow 1.10253", "", null), ("", "DIN EN 1514-1", "x", "", "EN 1514")
        }) Same(want, Rules.Standard(org, std, name, folder), std + " " + name);
        foreach (var (std, name, folder, want) in new[]
        {
            ("DIN 11865", "Reduzier-T-Stück", "", "Tee"), ("EN 10253", "Reducing Tee", "Tees", "Tee"), ("EN 10253", "Concentric", "Tube & Pipe:Fittings:Reducers", "Reducer"),
            ("EN 10253", "Rohrbogen 90°", "", "Elbow"), ("EN 10253", "Cap", "Fittings", null), ("DIN 11864", "Flansch mit Nut für O-Ring", "", "Flange"), ("DIN 11864", "Dichtung für Flansch", "", "Gasket"),
            ("DIN 11864", "Flanschdichtung", "", "Gasket"), ("EN 1514", "Form IBC", "", "Gasket"), ("EN 1092", "Type 11 PN16", "", "Flange"), ("DIN 11853", "BF-A", "", ""), ("DIN 11865", "WB", "Aseptik", ""),
            ("DIN 32676", "Clamp ferrule long", "", "Flange"), ("DIN 11851", "Nutmutter", "", null), ("DIN 11864", "Elbow with flange", "", null), ("DIN 11865", "Reduzierstück konzentrisch", "", "Reducer"),
            ("EN 10253", "EN 10253-2 90 3D", "Fittings and Flanges", ""), ("EN 10253", "Type A", "Flansche:Bogen", "Elbow"), ("DIN 11865", "Bogen Dichtungsfrei", "", "Elbow")
        }) Same(want, Rules.Type(std, name, folder), std + " " + name);
        foreach (var (std, type, name, want) in new[]
        {
            ("EN 1092", "Flange", "Hubbed Threaded Flange Type 13", true), ("EN 1092", "Flange", "Hubbed Socket Welding Flange Type 14", true), ("DIN 11851", "Flange", "Gewindestutzen", false),
            ("EN 1092", "Flange", "DIN EN 1092-3 Copper alloy", true), ("EN 10253", "Elbow", "Forged elbow", true), ("EN 10253", "Elbow", "Flanged Elbow", true), ("EN 10253", "Tee", "Tee", false), ("EN 1092", "Flange", "Unthreaded", false)
        }) Same(want, Rules.Unwanted(std, type, name) != null, name);
        foreach (var (heading, want) in new[] { ("Schedule", true), ("SCH", true), ("Sch. No.", true), ("Schenkel", false), ("Schweißnaht", false) }) Same(want, Rules.IsSchedule(heading), heading);
        foreach (var (text, want) in new[] { ("5", false), ("STD", false), ("40S", false), ("SCH 80", true), ("80S", true), ("XXS", true), ("160", true), ("60", true), ("30", false) }) Same(want, Rules.HeavySchedule(text), text);
        Console.WriteLine("PASS only the listed standards, types and schedules are accepted, in English and German names.");
    }

    // Every size in the user's sheet, under three different column naming styles.
    private static void SampleTest(string root)
    {
        var samples = JsonSerializer.Deserialize<Sample[]>(File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "sample.json")))!;
        int families = 0, sizes = 0;
        var weak = new List<string>();
        for (int s = 0; s < Styles.Length; s++)
        {
            double scale = s == 2 ? .1 : 1;
            string Text(double? v, bool length) => v is not double d ? "" : (length ? Math.Round(d * scale, 5) : d).ToString(CultureInfo.InvariantCulture);
            var all = samples.Select(x => (x, Family: Family($"{x.Type} {x.Variant} {x.Standard}", "DIN", x.Standard, Styles[s],
                x.Rows.Select(r => r.Select((v, i) => Text(v, i > 1)).ToArray()).ToArray()))).ToArray();
            var library = new Library(root + s);
            try
            {
                Run(library, App(Node("Top", "", all.Select(a => a.Family).ToArray())));
                Same(samples.Length, library.Families.Count, "Families saved in style " + s);
                ReplaceTest.Matches(library);
                foreach (var (x, f) in all)
                {
                    var saved = library.Families.Single(e => e.Name == f.DisplayName);
                    Same(x.Type, saved.Type, saved.Name);
                    if (!saved.Ready) { weak.Add($"style {s}: {saved.Name} {saved.Map}"); continue; }
                    families++;
                    foreach (var (size, r) in Columns.Read(library.Table(saved), saved.Map, saved.Type).Zip(x.Rows))
                    {
                        string where = $"style {s} {saved.Name} DN {r[0]} {saved.Map}";
                        Same((int?)r[0], size.DN, where);
                        if (x.Type != "Gasket") Same(r[2], size.OD, where);
                        if (x.Type == "Reducer" || (x.Type == "Tee" && r[3] != r[2])) { Same(r[3], size.OD2, where); Same((int?)r[1], size.DN2, where); }
                        if (r[4] != null && size.Wall != null) Same(r[4], size.Wall, where);
                        sizes++;
                    }
                }
            }
            finally { if (Directory.Exists(root + s)) Directory.Delete(root + s, true); }
        }
        foreach (var w in weak) Console.WriteLine("  to check by hand: " + w);
        Console.WriteLine($"PASS {families} sample families and {sizes} sizes read correctly. {weak.Count} ask the user for columns.");
    }

    private static void ScanTest(string root, string? picture)
    {
        var columns = Styles[0];
        string[][] elbows = { new[] { "50", "", "60.3", "", "2", "76", "" }, new[] { "65", "", "76.1", "", "2", "95", "" } };
        (string, string, string)[] odd = { ("X1", "Baugröße", ""), ("X2", "Maß 1", "mm"), ("X3", "Maß 2", "mm") };
        (string, string, string)[] pipe = { ("DN", "DN", ""), ("OD", "OD", "mm"), ("SCH", "Schedule", ""), ("MAT", "Material", "") };
        ContentFamily[] Elbows(string revision) => new[] { Family("Bogen 90° EN 10253-4", "DIN", "DIN EN 10253-4", columns, elbows, revision: revision),
            Family("WB lang", "DIN", "DIN 11865", odd, new[] { new[] { "A", "53", "70" }, new[] { "B", "70", "80" } }), Family("DIN 2605 Elbow", "DIN", "DIN 2605", columns, elbows),
            Family("Elbow with schedules", "EN", "EN 10253-2", pipe, new[] { new[] { "50", "60.3", "10", "Steel" }, new[] { "50", "60.3", "80", "Steel" }, new[] { "65", "73", "STD", "Steel" }, new[] { "65", "73", "STD", "Copper" } }),
            Family("Parker EN 10253 elbow", "EN", "EN 10253", columns, elbows, "Inventor Parker"), Family("Parker elbow", "", "", columns, elbows, "Inventor Parker") };
        ContentTreeViewNode Tree(string revision) => Node("Top", "", Array.Empty<ContentFamily>(),
            Node("Tube & Pipe", "Tube & Pipe", Array.Empty<ContentFamily>(), Node("Bogen", "Tube & Pipe:Bogen", Elbows(revision))),
            Node("Flanges", "Flanges", new[] { Family("DIN EN 1092-1 Welding Neck Flange Type 11", "DIN", "DIN EN 1092-1", columns, elbows), Family("Hubbed Threaded Flange Type 13", "DIN", "DIN EN 1092-2", columns, elbows) }),
            Node("Fasteners", "Fasteners", new[] { Family("Bolt EN 1092", "EN", "EN 1092", columns, elbows) }));
        var library = new Library(root);
        Fake.Calls.Clear();
        Run(library, App(Tree("1")));
        Same("Bogen 90° EN 10253-4|DIN 2605 Elbow|DIN EN 1092-1 Welding Neck Flange Type 11|Elbow with schedules|Hubbed Threaded Flange Type 13|Parker EN 10253 elbow|WB lang", string.Join("|", library.Families.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal)), "Saved");
        foreach (var name in new[] { "Parker elbow" }) Check(!Fake.Calls.Contains(name + ".get_TableRows"), "Opened " + name);
        Check(!Fake.Calls.Any(c => c.StartsWith("Bolt") || c == "Fasteners.get_Families"), "Opened Fasteners");
        Same("1 of 4 sizes: schedule above STD; 1 of 4 sizes: contains \u201cCopper\u201d", library.Families.Single(f => f.Name == "Elbow with schedules").Warnings, "Schedules and materials");
        Same("Elbow", library.Families.Single(f => f.Name == "WB lang").Type, "Type from folder");
        Console.WriteLine("PASS supplier libraries and Fasteners are skipped before their size tables are opened.");

        // A correction survives a second update, and unchanged families are not read again.
        var odd1 = library.Families.Single(f => f.Name == "WB lang");
        library.Correct(odd1, "Elbow", new ColumnMap(OD: "X3"));
        library = new Library(root);
        Fake.Calls.Clear();
        Run(library, App(Tree("2")));
        Same("X3", library.Families.Single(f => f.Name == "WB lang").Map.OD, "Correction");
        Check(!Fake.Calls.Contains("WB lang.get_TableRows") && Fake.Calls.Contains("Bogen 90° EN 10253-4.get_TableRows"), "Reuse");
        Same(7, Directory.GetFiles(System.IO.Path.Combine(root, "Tables")).Length, "Old tables removed");
        // Stopping, or a Content Center without the standards, keeps the saved library.
        using (var half = library.Update(App(Tree("3"))).GetEnumerator()) for (int i = 0; i < 8; i++) half.MoveNext();
        try { Run(library, App(Node("Top", "", Array.Empty<ContentFamily>()))); Check(false, "Empty library accepted"); } catch (InvalidOperationException) { }
        library = new Library(root);
        Same(7, library.Families.Count, "Library kept");
        foreach (var f in library.Families) library.Table(f);
        Console.WriteLine("PASS corrections survive updates, unchanged families are not read again, and a stopped update keeps the old library.");

        // The windows, with stand-in families.
        using (var progress = new UpdateWindow(library.Update(App(Tree("4"))))) { Same(DialogResult.OK, progress.ShowDialog(), "Update window"); }
        library.Correct(library.Families.Single(f => f.Name == "WB lang"), "Elbow", new ColumnMap());
        using var window = new LibraryWindow(library, library.Report.ToString());
        window.Show();
        System.Windows.Forms.Application.DoEvents();
        IEnumerable<Control> Every(Control c) => c.Controls.Cast<Control>().SelectMany(x => Every(x).Prepend(x));
        var grids = Every(window).OfType<DataGridView>().ToArray();
        var list = grids.Single(g => g.Columns.Contains("Family"));
        var sizes = grids.Single(g => g != list);
        list.CurrentCell = list.Rows.Cast<DataGridViewRow>().Single(r => (string)r.Cells["Family"].Value == "WB lang").Cells[0];
        System.Windows.Forms.Application.DoEvents();
        Same("Choose columns", (string)list.CurrentRow!.Cells[0].Value, "Status");
        var od = Every(window).OfType<System.Windows.Forms.ComboBox>().Single(b => b.AccessibleName == "Pipe OD");
        od.SelectedItem = od.Items.OfType<Column>().Single(c => c.Key == "X2");
        Same("53", (string)sizes.Rows[0].Cells[1].Value, "Preview");
        Every(window).OfType<System.Windows.Forms.Button>().Single(b => b.Text == "Save correction").PerformClick();
        Same("Ready", (string)list.CurrentRow!.Cells[0].Value, "Saved correction");
        LeftOutTest(root + " c", picture);
        list.CurrentCell = list.Rows[0].Cells[0];
        System.Windows.Forms.Application.DoEvents();
        if (picture != null)
        {
            window.Location = new System.Drawing.Point(0, 0);
            for (int i = 0; i < 20; i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(50); }
            using var image = new System.Drawing.Bitmap(window.Width, window.Height);
            using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(0, 0, 0, 0, image.Size);
            image.Save(picture);
        }
        Console.WriteLine("PASS the library window shows sizes and saves a column correction.");
    }

    // DN and OD decide what is saved. Everything else is only a warning, and the user has the last word.
    private static void LeftOutTest(string root, string? picture)
    {
        var columns = new[] { ("DN", "DN", ""), ("OD", "Outside Diameter", "mm"), ("S", "Schenkel", "mm"), ("NOTE", "Note", "") };
        string[][] rows = { new[] { "50", "60.3", "60", "" }, new[] { "80", "88.9", "160", "" } }, mixed = { new[] { "50", "60.3", "60", "" }, new[] { "50", "60.5", "60", "" }, new[] { "80", "88.9", "160", "Copper" } }, wrong = { new[] { "50", "61.5", "60", "" } };
        ContentFamily Make(string name, string standard, string[][]? sizes = null) => Family(name, "DIN", standard, columns, sizes ?? rows);
        ContentFamily[] all = { Make("Bogen 90°", "DIN EN 10253-2"), Make("Bogen 45°", "DIN EN 10374"), Make("Bogen mit Flansch", "DIN EN 10253-2"), Make("Forged Tee", "DIN EN 10253-2"), Make("Kappe", "DIN 11865"),
            Make("Elbow 90°", "ASME B16.9", mixed), Make("Tee", "", rows), Make("Bogen 30°", "JIS B 2312", wrong), Make("Pipe", "ASME B36.10"), Make("Bogen 60°", "DIN EN 10253-4", wrong) };
        foreach (var f in all) ((Fake)(object)f).Values["get_Description"] = () => "Zum Schweißen, auch mit Gewinde, forged, Kupfer";
        var top = Node("Top", "", Array.Empty<ContentFamily>(), Node("Flansche und Gewindeteile", "Flansche und Gewindeteile", all));
        Family include = null!;
        var center = Fake.Make<ContentCenter>("Center", ("TreeViewTopNode", () => top));
        ((Fake)(object)center).Values["GetContentObject"] = () => all.Single(f => f.ContentIdentifier == include.Id);
        var app = Fake.Make<Inventor.Application>("App", ("ContentCenter", () => center));
        try
        {
            var library = new Library(root);
            Run(library, app);
            Family Of(string name) => library.Families.Single(f => f.Name == name);
            Same(7, library.Families.Count, "Saved");
            Check(Of("Bogen 90°").Warnings == "" && Of("Bogen 45°").Status == "Ready", "Folder and description give no warning");
            Check(Of("Bogen mit Flansch").Warnings.Contains("Flansch") && Of("Bogen mit Flansch").Ready && Of("Forged Tee").Warnings.Contains("Forged"), "Name warnings");
            Check(Of("Elbow 90°").Standard == "ASME B16.9" && Of("Elbow 90°").Sizes == 2 && Of("Elbow 90°").Warnings.Contains("not on your list") && Of("Elbow 90°").Warnings.Contains("Copper"), "Other standard: " + Of("Elbow 90°"));
            Check(Of("Tee").Warnings.Contains("no standard") && Of("Bogen 60°").Warnings.Contains("no DN and OD"), "More warnings");
            Family Left(string name) => library.LeftOut.Single(f => f.Name == name);
            Check(library.LeftOut.Count == 2 && Left("Bogen 30°").Reason.Contains("DN and OD") && Left("Kappe").Reason.Contains("another part"), "Left out");
            Check(library.Report.ToString().Contains("Saved: 7, with a warning: 5. Left out: 2."), "Report: " + library.Report);
            Check(!library.Report.ToString().Contains("Bogen"), "No names in the report");

            // A part without a warning always comes first. Others are used only when nothing else fits, and say why.
            var at90 = new Want("Elbow", 60.3, 60.3, 2, 90, false, new[] { "EN 10253-2" }, new[] { new[] { 60d } });
            var found = Matcher.Rank(library, at90);
            Check(found[0].Family.Name == "Bogen 90°" && found[0].Warning == "" && found.Skip(1).All(c => c.Warning.Length > 0), "Order");
            library.Exclude(Of("Bogen 90°"));
            library.Exclude(Of("Bogen mit Flansch"));
            found = Matcher.Rank(library, at90);
            Check(found.Length > 0 && found[0].Family.Name == "Elbow 90°" && found[0].Warning.Contains("not on your list"), "Second choice");

            void Include(IWin32Window owner, IReadOnlyList<Family> chosen)
            {
                foreach (var one in chosen) { include = one; foreach (var _ in library.Include(app, new[] { one })) { } }
            }
            using (var window = new LibraryWindow(library, library.Report.ToString(), Include))
            {
                window.Show();
                System.Windows.Forms.Application.DoEvents();
                IEnumerable<Control> Every(Control c) => c.Controls.Cast<Control>().SelectMany(x => Every(x).Prepend(x));
                var list = Every(window).OfType<DataGridView>().Single(g => g.Columns.Contains("Family"));
                Same(5, list.Rows.Count, "Rows");
                if (picture != null)
                {
                    window.Location = new System.Drawing.Point(0, 0);
                    for (int i = 0; i < 10; i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using var image = new System.Drawing.Bitmap(window.Width, window.Height);
                    using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(0, 0, 0, 0, image.Size);
                    image.Save(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(picture)!, "warnings.png"));
                }
                var left = Every(window).OfType<System.Windows.Forms.CheckBox>().Single(b => b.AccessibleName == "Left out");
                left.Checked = true;
                Same(4, list.Rows.Count, "Left out rows");
                Every(window).OfType<System.Windows.Forms.Button>().Single(b => b.Text == "Include all shown").PerformClick();
                Check(library.LeftOut.Single().Name == "Kappe" && library.Families.All(f => f.Type.Length > 0), "Include all takes only the five kinds");
                Every(window).OfType<System.Windows.Forms.ComboBox>().Single(b => b.AccessibleName == "Type" && b.Items.Count == 5).SelectedItem = "Reducer";
                Every(window).OfType<System.Windows.Forms.Button>().Single(b => b.Text == "Include selected").PerformClick();
                Check(library.LeftOut.Count == 0 && !left.Checked && Of("Kappe").Type == "Reducer", "Include with a type");
            }
            library = new Library(root);
            Same(9, library.Families.Count, "Included families are saved");
            Run(library, app);
            Same("Reducer", Of("Kappe").Type, "The chosen type survives an update");
            library.Exclude(Of("Kappe"));
            Fake.Calls.Clear();
            Run(library, app);
            Same("Kappe", library.LeftOut.Single().Name, "The choices survive an update");
            Check(library.Families.Count == 8 && !Fake.Calls.Any(c => c.EndsWith("get_TableRows")), "Unchanged families are not read again");

            // The option takes every size of the five kinds, and never any other part, folder or unknown name.
            var bolt = Family("M8", "ISO", "ISO 4014", new[] { ("L", "Length", "mm") }, new[] { new[] { "20" } }, "Inventor JIS");
            var code = Family("WB 7", "", "", columns, rows);
            var elbow = Family("Bend 45", "JIS", "JIS B 2312", columns, wrong, "Inventor JIS");
            var conduit = Family("Conduit elbow", "", "", columns, rows);
            var full = Node("Top", "", Array.Empty<ContentFamily>(), Node("All", "All", all), Node("Fasteners", "Fasteners", new[] { bolt }), Node("Tube & Pipe", "Tube & Pipe", new[] { bolt, code, elbow }), Node("Cable & Harness", "Cable & Harness", new[] { conduit }));
            ((Fake)(object)center).Values["get_TreeViewTopNode"] = () => full;
            library = new Library(root + " all");
            Run(library, app);
            Check(!library.Everything && library.Families.All(f => f.Name is not ("Pipe" or "M8")) && Of("Elbow 90°").Sizes == 2, "Normal mode");
            library.Exclude(Of("Forged Tee"));
            foreach (var _ in library.Update(app, true)) { }
            library = new Library(root + " all");
            Same("Bend 45|Bogen 30°|Bogen 45°|Bogen 60°|Bogen 90°|Bogen mit Flansch|Elbow 90°|Forged Tee|Tee", string.Join("|", library.Families.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal)), "Everything");
            Check(library.Everything && library.Families.All(f => Rules.Types.Contains(f.Type)) && Of("Elbow 90°").Sizes == 3, "Only the five kinds");
            Same("Kappe|M8|WB 7", string.Join("|", library.LeftOut.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal)), "Not recognised");
            using (var picker = new CenterPicker(library, "Elbow", 60.3, null))
            {
                picker.Show();
                IEnumerable<Control> Every(Control c) => c.Controls.Cast<Control>().SelectMany(x => Every(x).Prepend(x));
                var sizes = Every(picker).OfType<ListBox>().Single();
                Check(picker.Selected!.Value.Family.Name.StartsWith("Bogen") && picker.Warning == "" && sizes.Items.Cast<object>().Any(x => x.ToString()!.Contains("not on your list")), "Picker");
                int fits = sizes.Items.Count;
                Check(fits < library.Families.Sum(f => f.Sizes), "Only sizes that fit");
                Every(picker).OfType<System.Windows.Forms.CheckBox>().Single().Checked = true;
                Same(library.Families.Where(f => f.Type == "Elbow").Sum(f => f.Sizes), sizes.Items.Count, "Every elbow size");
                Every(picker).OfType<System.Windows.Forms.TextBox>().Single(t => t.AccessibleName == "Search").Text = "bend 2312";
                Check(sizes.Items.Count == 1 && picker.Warning.Contains("not on your list"), "Search");
                Every(picker).OfType<System.Windows.Forms.TextBox>().Single(t => t.AccessibleName == "Search").Text = "";
                if (picture != null)
                {
                    sizes.SelectedIndex = fits - 1;
                    picker.Location = new System.Drawing.Point(0, 0);
                    for (int i = 0; i < 10; i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using var image = new System.Drawing.Bitmap(picker.Width, picker.Height);
                    using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(0, 0, 0, 0, image.Size);
                    image.Save(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(picture)!, "picker.png"));
                }
            }
            using (var options = new UpdateOptions(library.Everything))
            {
                Check(options.Everything, "The option is remembered");
                if (picture != null)
                {
                    options.Show();
                    options.Location = new System.Drawing.Point(0, 0);
                    for (int i = 0; i < 10; i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                    using var image = new System.Drawing.Bitmap(options.Width, options.Height);
                    using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(0, 0, 0, 0, image.Size);
                    image.Save(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(picture)!, "options.png"));
                }
            }
            // Without the option, the extra parts go away again and nothing is read twice.
            Fake.Calls.Clear();
            Run(library, app);
            Check(!library.Everything && library.Families.All(f => f.Name is not ("Pipe" or "M8")) && Of("Elbow 90°").Sizes == 2 && library.LeftOut.Count == 2, "Back to normal: " + library.Report);
            Check(!Fake.Calls.Any(c => c.EndsWith("get_TableRows")), "Read again");

            // A library from an earlier build can hold other parts. They disappear at once.
            var stored = System.IO.Path.Combine(root + " all", "Families.json");
            File.WriteAllText(stored, File.ReadAllText(stored).Replace("\"Type\":\"Tee\"", "\"Type\":\"\""));
            Check(new Library(root + " all").Families.All(f => f.Type == "Elbow"), "Old parts removed");
        }
        finally { foreach (var f in new[] { root, root + " all" }) if (Directory.Exists(f)) Directory.Delete(f, true); }
        Console.WriteLine("PASS DN and OD decide what is saved, other differences give a warning, Finish prefers parts without one, and only the five kinds are ever saved.");
    }
}
