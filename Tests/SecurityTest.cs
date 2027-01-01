using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using Routing;
using File = System.IO.File;
using Path = System.IO.Path;

// Damaged or hostile input must end in a message or an empty list, never in a crash or in a file outside its folder.
internal static class SecurityTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static void Refused(Action work, string text)
    {
        try { work(); }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return; }
        throw new Exception("Accepted: " + text);
    }

    internal static void Run()
    {
        foreach (string name in new[] { "", " ", "..", "a/b", @"a\b", "a:b", "a\"b", "a|b", "a*", "a?", "CON", "nul.txt", "COM1", "x.", "x ", "a\0b", "a\nb", "a\u202Egpj", new string('x', 256) })
            Refused(() => CadPath.CheckName(name), "name " + name);
        foreach (string name in new[] { "Route-001", "Pipe & fittings; $(x) 100%", "Rohr Ø50" }) CadPath.CheckName(name);
        foreach (string file in new[] { "x.ipt", @"C:x.ipt", @"C:\a\..\x.ipt", @"C:\a\x.exe", @"C:\a\x.ipt:stream", @"\\?\C:\a\x.ipt", @"\\.\pipe\x.ipt", "http://host/x.ipt", "C:/a/x.ipt", @"C:\a\CON\x.ipt" })
            Refused(() => CadPath.Check(file, ".ipt"), "path " + file);
        CadPath.Check(@"C:\Work\Pump 1\x.ipt", ".ipt");
        CadPath.Check(@"\\server\share\x.ipt", ".ipt");

        string root = Path.Combine(Path.GetTempPath(), "RoutingSecurity-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Tables"));
            string list = Path.Combine(root, "Families.json"), name = Guid.NewGuid().ToString("N"), table = Path.Combine(root, "Tables", name + ".json");
            string Data(string file, string extra = "") => "{\"Schema\":1,\"Updated\":\"2027-01-01T00:00:00Z\"" + extra + ",\"Families\":[{\"Id\":\"a\",\"Library\":\"l\",\"Folder\":\"f\",\"Type\":\"Elbow\",\"Standard\":\"EN 10253\",\"Name\":\"n\",\"Revision\":\"1\",\"Map\":{},\"Sizes\":1,\"Table\":" + JsonSerializer.Serialize(file) + "}]}";
            int Count(string text) { File.WriteAllText(list, text); return new Library(root).Families.Count; }
            const string Good = "{\"Columns\":[{\"Key\":\"k\",\"Heading\":\"h\",\"Units\":\"mm\"}],\"Rows\":[{\"Id\":\"r\",\"Values\":[\"1\"]}]}";
            File.WriteAllText(table, Good);
            File.WriteAllText(Path.Combine(root, "outside.json"), Good);

            Check(Count(Data(name)) == 1, "A normal library is not read");
            var library = new Library(root);
            Check(library.Table(library.Families[0]).Rows.Length == 1, "A normal table is not read");
            foreach (string file in new[] { @"..\outside", "../outside", @"C:\x", @"\\server\share\x", "CON", name + "x", name + ":s" }) Check(Count(Data(file)) == 0, "Table name accepted: " + file);
            Check(Count(Data(name, ",\"$type\":\"System.Diagnostics.Process, System\"")) == 1, "A type name in the file must be ignored");
            foreach (string text in new[] { "", "null", "[]", "{", "\0\0", "{\"Schema\":1}", "{\"Schema\":1,\"Families\":[null]}", "<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY b SYSTEM \"file:///c:/x\">]><a>&b;</a>", new string('[', 200000), Data(name).Replace("\"Map\":{}", "\"Map\":{\"OD\":null}"), Data(name).Replace("\"Name\":\"n\"", "\"Name\":null") })
                Check(Count(text) == 0, "Damaged library accepted: " + text.Substring(0, Math.Min(40, text.Length)));
            Count(Data(name));
            foreach (string text in new[] { "", "null", "{}", new string('[', 200000), Good.Replace("[\"1\"]", "[]"), Good.Replace("[\"1\"]", "[null]"), Good.Replace("\"h\"", "null"), "{\"Columns\":[null],\"Rows\":[]}" })
            {
                File.WriteAllText(table, text);
                var damaged = new Library(root);
                Refused(() => damaged.Table(damaged.Families[0]), "damaged table");
            }
            using (var large = File.Create(list)) large.SetLength(Library.Largest + 1);
            Check(new Library(root).Families.Count == 0, "A file that is too large was read");
        }
        finally { Directory.Delete(root, true); }

        // An error in any window handler becomes a message.
        var before = Safe.Report;
        string shown = "", thrown = "";
        void Escaped(object? sender, System.Threading.ThreadExceptionEventArgs e) => thrown = e.Exception.Message;
        Application.ThreadException += Escaped;
        Safe.Report = (_, text) => shown = text;
        try
        {
            using var panel = new RoutePanel(new Expressions(null!));
            panel.Show();
            panel.Display(RouteTest.Port(50, 46), true);
            panel.UndoRequested += () => throw new System.Runtime.InteropServices.COMException("A damaged model");
            panel.PreviewChanged += () => throw new InvalidCastException("A strange face");
            panel.CanUndo = true;
            RouteTest.Click(panel, "Undo");
            Check(shown == "A damaged model", "The error was not shown: " + shown);
            shown = "";
            RouteTest.Click(panel, "Straight");
            Check(shown == "A strange face", "The preview error was not shown: " + shown);
            shown = "";
            RouteTest.Find<TextBox>(panel, "Length (mm)").Text = "7";
            Check(shown == "A strange face", "The typing error was not shown: " + shown);
            shown = "";
            Safe.Later(panel, () => throw new InvalidOperationException("Later"));
            Application.DoEvents();
            Check(shown == "Later" && thrown == "", "An error escaped: " + thrown);
        }
        finally { Safe.Report = before; Application.ThreadException -= Escaped; }
        Console.WriteLine("PASS hostile names, paths and saved files are refused, and errors in the windows become messages.");
    }
}
