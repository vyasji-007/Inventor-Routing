using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Routing;
using Column = Routing.Column;
using Columns = Routing.Columns;
using static RouteTest;

// Pipe specifications: which standards a route may use, in tables that look like those of a stock Content Center.
internal static class SpecificationTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Same<T>(T want, T got, string text) => Check(Equals(want, got), $"{text}: expected {want}, got {got}");

    private static SizeTable Table(string[] columns, params string[][] rows) =>
        new(columns.Select(c => c.Split(':')).Select(c => new Column(c[0], c[0], c.ElementAtOrDefault(1) ?? "")).ToArray(), rows.Select((r, i) => new SizeRow("row " + i, r)).ToArray());

    private static void Inches()
    {
        string Text(FittingSize s) => $"{s.DN}/{s.DN2} {s.OD:0.##}/{s.OD2:0.##} {s.Wall:0.##} {s.Schedule}";
        var reducer = Table(new[] { "DESIGNATION", "SN", "ND2", "ND1", "D1:in", "D2:in", "T1:in", "H:in" }, new[] { "3/4 x 1/2 Schedule 40", "40", "1/2", "3/4", "1.05", "0.84", "0.113", "1.5" }, new[] { "2 x 1 1/2", "40", "1 1/2", "2", "2.375", "1.9", "0.154", "3" }, new[] { "20 x 14", "STD", "14", "20", "20", "14", "0.375", "20" });
        var map = Columns.Guess(reducer, "Reducer");
        var read = Columns.Read(reducer, map, "Reducer").Select(Text).ToArray();
        Same("20/15 26.67/21.34 2.87 40|50/40 60.33/48.26 3.91 40|500/350 508/355.6 9.53 STD", string.Join("|", read), "Inch sizes " + map);
        // Whole inches only, without a unit: 6, 8 and 10 could also be a DN.
        var flange = Table(new[] { "ND", "D:in", "OD:in" }, new[] { "2", "6", "2.375" }, new[] { "4", "9", "4.5" }, new[] { "6", "11", "6.625" }, new[] { "8", "13.5", "8.625" }, new[] { "12", "19", "12.75" });
        Same("50,100,150,200,300", string.Join(",", Columns.Read(flange, Columns.Guess(flange, "Flange"), "Flange").Select(s => s.DN)), "Whole inches");
        var din = Table(new[] { "ND", "D:mm", "dd1:mm" }, new[] { "M10", "90", "17.2" }, new[] { "M15", "95", "21.3" }, new[] { "M100", "220", "114.3" });
        Same("10,15,100", string.Join(",", Columns.Read(din, Columns.Guess(din, "Flange"), "Flange").Select(s => s.DN)), "DN with a letter");
        Same("dd1", Columns.Guess(din, "Flange").OD, "Pipe OD of a DIN flange");
    }

    private static void Names()
    {
        foreach (var (standard, library, want) in new[]
        {
            ("ASME B16.9", "", "ASME"), ("ANSI/ASME B16.5", "", "ASME"), ("DIN EN 1092-1", "Inventor DIN", "EN"), ("BS EN 10253-2", "", "EN"), ("DIN 2605", "Inventor DIN", "DIN"), ("ISO 5251", "Inventor DIN", "ISO"),
            ("GOST 17375-2001", "", "GOST"), ("ГОСТ 17378", "", "GOST"), ("JIS B 2312", "Inventor JIS & GB", "JIS"), ("GB/T 12459", "Inventor JIS & GB", "GB"), ("Not given", "Inventor JIS & GB", ""), ("Not given", "AI2026_Inventor ANSI", "ASME"), ("", "Inventor ISO", "ISO")
        }) Same(want, Rules.Body(standard, library), standard + " in " + library);
        Same("ASME B16.9", Rules.Tidy("ANSI", "ANSI/ASME B16.9"), "Spelling");
        Same("ASME B16.9", Rules.Tidy("ASME", " ASME  B16.9 "), "Spaces");
        Same("DIN 2605", Rules.Tidy("DIN", "2605"), "Number only");
        foreach (var (name, want) in new[] { ("Weld Neck - Class 150", "150"), ("Type 11 - PN 16", "16"), ("JIS 10K", "10"), ("Plain", "") }) Same(want, Rules.Rating(name), name);
        foreach (var (type, name, want) in new[] { ("Elbow", "Return Bend 180", false), ("Elbow", "Y-Bend", true), ("Elbow", "Reducing Elbow", true), ("Tee", "Reducing Tee", false), ("Flange", "Blind Flange", true), ("Elbow", "Street Elbow", true) }) Same(want, Rules.Unusual(type, name), name);
    }

    // Tables as stock Content Center families have them. Many give only the DN, under several headings.
    private static void Headings(string root)
    {
        (string Type, string Name, SizeTable Table, string Want)[] all =
        {
            ("Elbow", "Threaded elbow", Table(new[] { "MD:in", "ND" }, new[] { "0.3", "1/4" }, new[] { "2.2", "2" }), "50//"),
            ("Gasket", "Flat gasket", Table(new[] { "Member", "NND", "IND1:mm", "PN" }, new[] { "1", "M50", "61", "6" }, new[] { "2", "M1400", "1422", "6" }), "1400//"),
            ("Flange", "Flange", Table(new[] { "Nominal size of bolts", "DN", "D:mm" }, new[] { "M16", "M50", "165" }, new[] { "M30", "M1400", "1630" }), "1400//"),
            ("Flange", "Neck flange", Table(new[] { "Dy", "ND" }, new[] { "50", "M58" }, new[] { "200", "M222" }, new[] { "300", "M330" }), "300//"),
            ("Elbow", "Socket bend", Table(new[] { "d:mm", "ND" }, new[] { "63", "M63" }, new[] { "110", "M110" }), "110//110"),
            ("Elbow", "Tube elbow", Table(new[] { "B:mm", "T:mm", "ND" }, new[] { "13.7", "6.35", "1/4" }, new[] { "15", "7.9375", "5/16" }, new[] { "17.1", "9.525", "3/8" }), "//9.525"),
            ("Tee", "Flanged reducing tee", Table(new[] { "ND1", "ND2" }, new[] { "M80", "M50" }, new[] { "M100", "M80" }), "100/80/"),
            ("Reducer", "Turned part", Table(new[] { "ND", "ND1" }, new[] { "M18", "M14" }, new[] { "M20", "M16" }), "20/16/")
        };
        foreach (var a in all)
        {
            var size = Columns.Read(a.Table, Columns.Guess(a.Table, a.Type), a.Type).Last();
            Same(a.Want, FormattableString.Invariant($"{size.DN}/{size.DN2}/{size.OD}"), a.Name);
        }
        Same("50|63|1400", string.Join("|", new[] { 60.3, 63, 1422.4 }.SelectMany(Sizes.DNs)), "DN of an OD");
        foreach (var (name, folder, want) in new[] { ("45 Deg Branch with Sockets for Sealing Ring", "Fittings:Y Bends", "Elbow"), ("Pipe with Socket for Sealing Ring", "Pipes", null), ("Gasket for flange", "Gaskets", "Gasket"), ("Elbow with flange", "", "Elbow") }) Same(want, Rules.AnyType(name, folder, ""), name);

        // A family without an OD is found by its DN, after one with the right OD. A reducing tee never passes for an equal one.
        try
        {
            string[] plain = { "DN", "OD:mm" };
            var saved = new[]
            {
                ("Elbow", "Elbow by DN", all[0].Table), ("Elbow", "Elbow by OD", Table(plain, new[] { "50", "60.3" })), ("Elbow", "Elbow free", Table(plain, new[] { "50", "60.3" })), ("Elbow", "Elbow without sizes", Table(new[] { "Part" }, new[] { "224-6" })),
                ("Tee", "Flanged reducing tee", all[6].Table), ("Tee", "Reducing tee without branch", Table(new[] { "DN" }, new[] { "80" }))
            }.Select((a, i) =>
            {
                string table = i.ToString("x32");
                Library.Write(Path.Combine(root, "Tables", table + ".json"), a.Item3);
                // Saved by an earlier version, so without columns.
                return new Family("id " + i, "", "", a.Item1, "ISO 1", a.Item2, "1", new ColumnMap(), a.Item3.Rows.Length, table, a.Item2 == "Elbow free");
            }).ToArray();
            Library.Write(Path.Combine(root, "Families.json"), new { Schema = 1, Updated = DateTime.Now, Families = saved });
            var library = new Library(root);
            Check(library.Families.All(f => f.Ready), "All can be used");
            string Found(Want want) => string.Join("|", Matcher.Rank(library, want).Select(c => c.Family.Name));
            Same("Elbow by OD|Elbow by DN|Elbow free", Found(new Want("Elbow", 60.3, 60.3, 3, 90, false, Array.Empty<string>(), Array.Empty<double[]>())), "Order of elbows");
            Same("Flanged reducing tee", Found(new Want("Tee", 88.9, 60.3, 3, 90, false, Array.Empty<string>(), Array.Empty<double[]>())), "Reducing tee");
            Same("", Found(new Want("Tee", 88.9, 88.9, 3, 90, false, Array.Empty<string>(), Array.Empty<double[]>())), "No equal tee");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        string file = CenterPicker.CustomName("Elbow: 45° / custom", "a", "b");
        Check(file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && file == CenterPicker.CustomName("Elbow: 45° / custom", "a", "b") && file != CenterPicker.CustomName("Elbow: 45° / custom", "a", "c"), file);
    }

    // Writes a library the way an update does, with the families of two standards for each type.
    private static Library Make(string root)
    {
        string[] fitting = { "DN", "DN2", "OD:mm", "OD2:mm", "Wall:mm", "L:mm" }, flange = { "DN", "OD:mm", "D:mm", "L:mm" }, gasket = { "DN", "Inside:mm", "Outside:mm", "Thick:mm" };
        var all = new (string Type, string Standard, string Library, string Name, SizeTable Table)[]
        {
            ("Elbow", "ASME B16.9", "ANSI", "ASME B16.9 90 Deg Elbow LR", Table(fitting, new[] { "50", "50", "60.325", "60.325", "3.91", "76.2" }, new[] { "50", "50", "60.325", "60.325", "5.54", "76.2" })),
            ("Elbow", "ASME B16.11", "ANSI", "ASME B16.11 90 Deg Elbow", Table(fitting, new[] { "50", "50", "60.325", "60.325", "3.91", "38" })),
            ("Elbow", "DIN 2605", "DIN", "DIN 2605 Elbow 90°", Table(fitting, new[] { "50", "50", "60.3", "60.3", "2.9", "76" })),
            ("Elbow", "GOST 17375", "GOST", "GOST 17375 Elbow 90°", Table(fitting, new[] { "50", "50", "57", "57", "3", "75" })),
            ("Reducer", "ASME B16.9", "ANSI", "ASME B16.9 Concentric Reducer", Table(fitting, new[] { "50", "40", "60.325", "48.26", "3.91", "76.2" })),
            ("Flange", "ASME B16.5", "ANSI", "ASME B16.5 Flange Welding Neck - Class 150", Table(flange, new[] { "50", "60.3", "152.4", "63.5" })),
            ("Flange", "ASME B16.5", "ANSI", "ASME B16.5 Flange Welding Neck - Class 1500", Table(flange, new[] { "50", "60.3", "215.9", "101.6" })),
            ("Flange", "ASME B16.5", "ANSI", "ASME B16.5 Blind Flange - Class 150", Table(flange, new[] { "50", "60.3", "152.4", "63.5" })),
            ("Flange", "DIN EN 1092-1", "DIN", "DIN EN 1092-1 Welding Neck Flange Type 11 - PN 16", Table(flange, new[] { "50", "60.3", "165", "45" })),
            ("Flange", "DIN EN 1092-1", "DIN", "DIN EN 1092-1 Welding Neck Flange Type 11 - PN 160", Table(flange, new[] { "50", "60.3", "195", "75" })),
            ("Gasket", "ASME B16.21", "ANSI", "ASME B16.21 Flat Ring - Class 150", Table(gasket, new[] { "50", "60.3", "104.8", "1.5" })),
            ("Gasket", "ASME B16.21", "ANSI", "ASME B16.21 Flat Ring - Class 300", Table(gasket, new[] { "50", "60.3", "111", "1.5" }))
        };
        Directory.CreateDirectory(Path.Combine(root, "Tables"));
        var families = all.Select((a, i) =>
        {
            string table = i.ToString("x32");
            Library.Write(Path.Combine(root, "Tables", table + ".json"), a.Table);
            string standard = Rules.Standard("", a.Standard, a.Name, "") ?? a.Standard;
            return new Family("id " + i, a.Library, "", a.Type, standard, a.Name, "1", Columns.Guess(a.Table, a.Type), a.Table.Rows.Length, table, Full: a.Standard);
        }).ToArray();
        Library.Write(Path.Combine(root, "Families.json"), new { Schema = 1, Updated = DateTime.Now, Families = families });
        var library = new Library(root);
        Same(all.Length, library.Families.Count, "Library");
        foreach (var f in library.Families) Check(f.Ready, "Columns of " + f.Name + ": " + f.Map);
        return library;
    }

    private static void Replace(Library library, Specifications specs)
    {
        PipeSpec Spec(string name) => specs.Find(name)!;
        string Best(Want want, PipeSpec spec) => Matcher.Rank(library, want, spec).FirstOrDefault()?.Family.Name ?? "none";
        var elbow = new Want("Elbow", 60.3, 60.3, 5.5, 90, false, new[] { "EN 10253-2" }, new[] { new[] { 76d } });
        Same("Routing table (EN, DIN)|ASME (all standards)|EN (all standards)|DIN (all standards)|GOST (all standards)", string.Join("|", specs.All(library).Select(s => s.Name)), "Built in");
        Same("ASME B16.9 90 Deg Elbow LR", Best(elbow, Spec("ASME (all standards)")), "ASME elbow");
        Same("row 1", Matcher.Rank(library, elbow, Spec("ASME (all standards)"))[0].Row, "The wall of the pipe decides the schedule");
        Same("DIN 2605 Elbow 90°", Best(elbow, Spec("DIN (all standards)")), "DIN elbow");
        Same("none", Best(elbow, Spec("EN (all standards)")), "EN has no elbow here");
        Same("none", Best(elbow, Spec("GOST (all standards)")), "A GOST elbow has another OD");
        Same("none", Best(elbow, Specifications.Standard), "The table takes its own standards only");
        var flange = new Want("Flange", 60.3, 60.3, 2, 0, false, new string[0], new[] { new[] { 165d }, new[] { 45d } });
        Same("ASME B16.5 Flange Welding Neck - Class 150", Best(flange, Spec("ASME (all standards)")), "ASME flange");
        Same("DIN EN 1092-1 Welding Neck Flange Type 11 - PN 16", Best(flange, Spec("EN (all standards)")), "EN flange");
        Same("DIN EN 1092-1 Welding Neck Flange Type 11 - PN 16", Best(flange, Specifications.Standard), "Table flange");
        var gasket = new Want("Gasket", 60.3, 0, 2, 0, false, new string[0], new[] { new[] { 104d }, new[] { 60d }, new[] { 2d } });
        Same("ASME B16.21 Flat Ring - Class 150", Best(gasket, Spec("ASME (all standards)")), "Nearest gasket");
        Same("ASME B16.21 Flat Ring - Class 300", Best(gasket with { Rating = "300" }, Spec("ASME (all standards)")), "Gasket of the class of its flange");

        // A company specification mixes bodies, and narrows a standard to one class.
        var mine = new PipeSpec("Company A1", "", new[] { new SpecLine("Elbow", new[] { "ASME B16.9" }), new SpecLine("Flange", new[] { "DIN EN 1092-1" }, "pn16") });
        specs.Save(mine);
        Check(mine.Names("EN 1092") && !mine.Names("EN 10253-2"), "Names of the table standards");
        Same("ASME B16.9 90 Deg Elbow LR", Best(elbow, mine), "Company elbow");
        Same(1, library.Families.Count(f => f.Type == "Flange" && new SpecLine("Flange", new[] { "DIN EN 1092-1" }, "PN 16").Allows(f)), "PN 16 is not PN 160");
        Same(1, library.Families.Count(f => f.Type == "Flange" && mine.Allows(f)), "PN16 and PN 16 are the same");
        Same("none", Best(gasket, mine), "No gasket in this specification");
        Same("Tee, Reducer, Gasket", string.Join(", ", Specifications.Missing(library, mine)), "Missing");
        Same("57 60.3", string.Join(" ", specs.All(library).SelectMany(s => Specifications.Pipes(library, s)).Select(o => o.OD).Where(o => o is 57 or 60.3).Distinct().OrderBy(o => o)), "Pipe sizes");
    }

    private static void Storage(string root, Specifications specs)
    {
        void Refused(Action action, string text) { try { action(); } catch (ArgumentException) { return; } throw new Exception(text); }
        Refused(() => specs.Save(new PipeSpec("company a1", "", new[] { new SpecLine("Elbow", new[] { "X" }) })), "The same name twice");
        Refused(() => specs.Save(new PipeSpec("ASME (all standards)", "", new[] { new SpecLine("Elbow", new[] { "X" }) })), "The name of a built-in specification");
        Refused(() => specs.Save(new PipeSpec("Empty", "", new[] { new SpecLine("Elbow", new string[0]) })), "Nothing checked");
        specs.Use(specs.Find("Company A1")!);
        var again = new Specifications(root);
        Check(again.Last.Name == "Company A1" && again.Last.Lines[1].Words == "pn16", "Saved");
        again.Delete(again.Last);
        Check(again.Last == Specifications.Standard && again.Find("Company A1") == null && !again.Named("Company A1").Lines.Any(), "A deleted specification allows nothing");
        File.WriteAllText(Path.Combine(root, "Specifications.json"), "{\"Schema\":1,\"Last\":\"x\",\"Company\":[{\"Name\":\"x\",\"Body\":\"\",\"Lines\":[{\"Type\":\"Bolt\",\"Standards\":[\"y\"]}]}]}");
        Same(0, new Specifications(root).Company.Count, "A damaged file is not used");
        File.Delete(Path.Combine(root, "Specifications.json"));
    }

    // Flange, gasket, flange: the faces may have other diameters, and a thinner gasket pulls one flange with its pipe.
    private static void Joints()
    {
        var x = new XYZ(1, 0, 0);
        XYZ At(double v) => x * v;
        FitEnd End(double at, int way, double od, bool free, bool face) => new(At(at), x * way, od, free, face);
        CatalogPort Have(double at, int way, double od) => new(new XYZ(0, 0, at), new XYZ(0, 0, way), od, 5, 0, 1);
        // Inventor's part has the pipe end at 0, a bolting face at 6 and its raised face at 6.2.
        var part = new[] { Have(0, -1, 6.03), Have(6, 1, 15.2), Have(6.2, 1, 9.2), Have(4, -1, 15.2) };
        var flange = new[] { End(10, -1, 16.5, false, true), End(14.5, 1, 6.03, true, false) };
        var swap = Swap.Find(flange, part, out bool shape);
        Check(shape && swap != null && Math.Abs(swap.Shift[1] - 1.7) < 1e-9 && swap.Ports[0].OD == 9.2, "The raised face stays at the joint and the pipe gets shorter");
        Check(Swap.Find(new[] { flange[0], flange[1] with { Free = false } }, part, out _) == null, "Without a pipe the flange cannot change its length");
        var gasket = new[] { End(9.8, -1, 10.7, false, true), End(10, 1, 10.7, false, true) };
        var thin = new[] { Have(0, -1, 10.5), Have(.15, 1, 10.5) };
        Check(Swap.Find(gasket, thin, out shape) == null && shape, "A thinner gasket leaves a gap");
        var (ends, placed, pushed, moved) = Swap.Push(gasket, 1, thin, flange, 0, part) ?? throw new Exception("The flange does not follow the gasket");
        Check(placed.Shift.All(s => Math.Abs(s) < 1e-9) && Math.Abs(moved.Shift[0]) < 1e-9 && Math.Abs(moved.Shift[1] - 1.65) < 1e-9, "Only the pipe changes: " + string.Join(" ", moved.Shift));
        Check((placed.At(placed.Ports[1].Center) - moved.At(moved.Ports[0].Center)).Length < 1e-9 && (ends[1].Center - pushed[0].Center).Length < 1e-9, "The faces touch");
    }

    private static void Windows(Library library, Specifications specs, string folder)
    {
        using (var window = new SpecificationWindow(library, specs))
        {
            window.Show();
            Application.DoEvents();
            T Get<T>(string name) where T : Control => Every(window).OfType<T>().Single(c => c.AccessibleName == name || c is Button && c.Text == name);
            var from = Get<ComboBox>("Start from");
            from.SelectedItem = from.Items.OfType<PipeSpec>().Single(s => s.Body == "ASME");
            Get<Button>("New").PerformClick();
            Get<TextBox>("Name").Text = "Plant 7 carbon steel";
            var standards = Get<CheckedListBox>("Standards");
            Same(4, standards.Items.Count, "Elbow standards");
            Same(2, standards.CheckedItems.Count, "ASME elbows are checked");
            standards.SetItemChecked(0, false);
            Get<ComboBox>("Part").SelectedItem = "Flange";
            Get<TextBox>("Family name contains").Text = "Class 150";
            Shot(window, folder, "specification");
            Get<Button>("Save").PerformClick();
            var saved = specs.Find("Plant 7 carbon steel")!;
            Same("ASME B16.9|ASME B16.5", string.Join("|", new[] { saved.Lines[0], saved.Lines[3] }.SelectMany(l => l.Standards)), "Saved standards");
            Same(2, library.Families.Count(f => f.Type == "Flange" && saved.Allows(f)), "Class 150 only");
            Check(Get<TextBox>("Name").ReadOnly && !Get<Button>("Save").Enabled, "Saved");
        }
        using var panel = new RoutePanel(new Expressions(null!)) { Location = default };
        panel.Show();
        panel.Offer(specs.All(library), specs.Find("Plant 7 carbon steel")!, false, library);
        panel.Display(Port(60.3, 52.5, null, default, new XYZ(1, 0, 0)), false);
        Same("Plant 7 carbon steel", panel.Specification.Name, "Chosen");
        Shot(panel, folder, "start");
        panel.LockSpecification(true);
        panel.Display(Port(60.3, 52.5, null, default, new XYZ(1, 0, 0)), true);
        Check(!Find<ComboBox>(panel, "Pipe specification").Enabled, "Fixed after the first part");
        Shot(panel, folder, "next");
        Click(panel, "Elbow");
        Same("", panel.Preview!.Standard, "A fabricated elbow does not claim a standard outside the specification");
        Click(panel, "Back");
        Click(panel, "Straight");
        Check(Find<ComboBox>(panel, "Size").Items[1]!.ToString()!.Contains("ASME B16.9"), "Pipe sizes of the specification come first");
    }

    private static System.Collections.Generic.IEnumerable<Control> Every(Control c) => c.Controls.Cast<Control>().SelectMany(x => Every(x).Prepend(x));

    internal static void Run(string root, string folder)
    {
        try
        {
            Inches();
            Names();
            Headings(root + " h");
            var library = Make(root);
            var specs = new Specifications(root);
            Replace(library, specs);
            Storage(root, specs);
            Joints();
            Windows(library, new Specifications(root), folder);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine("PASS a route takes parts of its own specification only, in inch and metric tables, including flanges and gaskets.");
    }
}
