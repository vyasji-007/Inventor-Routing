using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using App = Inventor.Application;

namespace Routing;

internal sealed record Family(string Id, string Library, string Folder, string Type, string Standard, string Name, string Revision,
    ColumnMap Map, int Sizes, string Table, bool Custom = false, bool ByUser = false,
    string Reason = "", string Choice = "", int Filter = 0, string Full = "")
{
    // Choice is "in" or "out" when the user decided, and empty when the rules did. Filter is the rule version that read the sizes.
    internal const int Current = 5;
    // The standard as Content Center gives it, such as DIN EN 1092-1. Standard groups the parts of a listed one.
    internal string Exact => string.IsNullOrEmpty(Full) ? Standard : Full;
    internal bool Other => Type == Rules.OtherType;
    // Every saved family can be used. Custom ones, such as an elbow with any angle, are made with the default values of Content Center.
    internal bool Ready => Table.Length > 0 && Type.Length > 0;
    // Its table gives a pipe size, so Finish can choose it. The others can be placed from the list.
    internal bool Matched => Ready && !Other && Columns.Complete(Map, Type);
    internal string Status => Other ? Table.Length > 0 ? "Added" : "Not added" : Type.Length == 0 ? "Choose type" : Matched ? "Ready" : "By hand";
}

// Every elbow, tee, reducer, flange and gasket of any standard, saved once from the Content Center of this computer.
// Other parts are listed by name when the user asks for it, and their sizes are saved only for the families that the user adds.
// Everything stays in the user's local profile. Routing has no network code and no export.
internal sealed class Library
{
    private sealed record Data(int Schema, DateTime Updated, Family[] Families, Family[]? Left = null, bool Others = false, int Guess = 0);
    private const int Schema = 1;
    private readonly string root;
    private Data? data;
    private string FileName => Path.Combine(root, "Families.json");
    private string TableFile(string table) => Path.Combine(root, "Tables", table + ".json");
    internal static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InventorRouting", "Library-v2");
    internal IReadOnlyList<Family> Families => data?.Families ?? Array.Empty<Family>();
    private Family[] Left => data?.Left ?? Array.Empty<Family>();
    // Fittings that the user left out, and parts whose name does not say what they are. Their sizes are not saved.
    internal IReadOnlyList<Family> LeftOut => Left.Where(f => !f.Other).ToArray();
    // Parts that are no fitting: those that the user added and those that are only listed by name.
    internal IReadOnlyList<Family> OtherParts => Families.Concat(Left).Where(f => f.Other).ToArray();
    internal bool Others => data?.Others ?? false;
    internal DateTime? Updated => data?.Updated;
    internal ScanReport Report { get; private set; } = new();

    internal Library(string? folder = null)
    {
        root = folder ?? DefaultFolder;
        data = Read<Data>(FileName);
        // The file could have been changed by something else. An entry that Routing did not write this way is not used.
        if (data?.Schema != Schema || data.Families == null || !data.Families.Concat(data.Left ?? Array.Empty<Family>()).All(Sound)) data = null;
        // An earlier build could save other parts. They do not belong here.
        else data = data with { Families = data.Families.Where(f => Rules.Types.Contains(f.Type) || f.Other).ToArray() };
        if (data != null && data.Guess != Guesses) Recognise();
    }

    // Raise this when columns are recognised better. Saved sizes are then read again from the saved tables, without Content Center.
    private const int Guesses = 1;
    private void Recognise()
    {
        try
        {
            Family Again(Family f)
            {
                if (f.ByUser || f.Other || f.Table.Length == 0) return f;
                // An earlier version took branches with sealing rings for gaskets.
                string type = f.Type == "Gasket" && !Rules.Listed(f.Standard) && Rules.AnyType(f.Name, f.Folder, "") is string now ? now : f.Type;
                try { return f with { Type = type, Map = Guess(Load(f), type) }; }
                catch (IOException ex) { Trace.WriteLine(ex.Message); return f; }
            }
            data = data! with { Families = data!.Families.AsParallel().AsOrdered().Select(Again).ToArray(), Guess = Guesses };
            Save(data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.WriteLine(ex.Message); }
    }

    // Tables never change under the same name, so each one is read from disk once.
    private readonly Dictionary<string, SizeTable> tables = new();
    internal SizeTable Table(Family family)
    {
        if (tables.TryGetValue(family.Table, out var known)) return known;
        return tables[family.Table] = Load(family);
    }
    // A table name becomes a file name, so only the 32 hex digits that Routing writes itself are accepted.
    private static bool IsName(string table) => table.Length == 32 && table.All(char.IsAsciiHexDigit);
    private static bool Sound(Family? f) => f is { Id: not null, Library: not null, Folder: not null, Type: not null, Standard: not null, Name: not null, Revision: not null,
        Map: { DN: not null, DN2: not null, OD: not null, OD2: not null, Wall: not null, Schedule: not null }, Table: not null, Reason: not null, Choice: not null, Full: not null } &&
        (f.Table.Length == 0 || IsName(f.Table));
    private static bool Sound(SizeTable t) => t.Columns != null && t.Rows != null && t.Columns.All(c => c is { Key: not null, Heading: not null, Units: not null }) &&
        t.Rows.All(r => r?.Id != null && r.Values?.Length == t.Columns.Length && r.Values.All(v => v != null));
    private SizeTable Load(Family family) => IsName(family.Table) && Read<SizeTable>(TableFile(family.Table)) is SizeTable table && Sound(table) ? table : throw new IOException("The saved sizes of this family are missing. Use Update Content Center.");

    // Corrections made by the user stay in place after later updates.
    internal Family Correct(Family family, string type, ColumnMap map)
    {
        var next = Describe(family with { Type = type, Map = map, ByUser = true }, Table(family));
        Save(data! with { Families = data!.Families.Select(f => f.Id == family.Id ? next : f).ToArray() });
        return next;
    }

    private void Save(Data next)
    {
        Write(FileName, next);
        data = next;
    }

    private static Family[] Sort(IEnumerable<Family> families) =>
        families.OrderBy(f => f.Type.Length == 0).ThenBy(f => f.Other).ThenBy(f => Array.IndexOf(Rules.Types, f.Type)).ThenBy(f => f.Standard).ThenBy(f => f.Name).ToArray();

    // Reads the sizes of families that were left out, without another scan. The choice survives later updates.
    internal IEnumerable<string> Include(App app, IReadOnlyList<Family> chosen)
    {
        var added = new List<Family>();
        Failures = 0;
        foreach (var family in chosen)
        {
            yield return $"Reading sizes\n\nFamily {added.Count + Failures + 1:N0} of {chosen.Count:N0}\n{family.Name}";
            try
            {
                if (!Rules.Types.Contains(family.Type) && !family.Other) throw new InvalidOperationException("Choose a type first.");
                if (app.ContentCenter.GetContentObject(family.Id) is not Inventor.ContentFamily source) throw new IOException("The family is not in this Content Center.");
                var entry = family with { Reason = "", Choice = "in", Filter = Family.Current };
                var table = ReadTable(source);
                if (table.Rows.Length == 0) throw new IOException("The family has no sizes.");
                string name = Guid.NewGuid().ToString("N");
                Write(TableFile(name), table);
                added.Add(Describe(entry with { Map = Guess(table, entry.Type), Table = name }, table));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Failures++; Trace.WriteLine(ex.Message); }
        }
        if (added.Count == 0) yield break;
        var ids = added.Select(f => f.Id).ToHashSet();
        Save(data! with { Families = Sort(Families.Where(f => !ids.Contains(f.Id)).Concat(added)), Left = Left.Where(f => !ids.Contains(f.Id)).ToArray() });
    }
    internal int Failures { get; private set; }

    private const string NotAdded = "not added";
    internal void Exclude(Family family) => Save(data! with
    {
        Families = Families.Where(f => f.Id != family.Id).ToArray(),
        Left = Sort(Left.Append(family with { Reason = family.Other ? NotAdded : "left out by you", Choice = family.Other ? "" : "out", Map = new ColumnMap(), Sizes = 0, Table = "" }))
    });

    // Reads names first and opens the size tables of elbows, tees, reducers, flanges and gaskets only.
    // The previous library stays in use until the whole update has finished.
    // Each elbow, tee, reducer, flange and gasket is saved with all of its sizes, whatever its standard. With others, the remaining parts are listed by name.
    internal IEnumerable<string> Update(App app, bool others = false)
    {
        var report = new ScanReport();
        var clock = Stopwatch.StartNew();
        var found = new List<(Inventor.ContentFamily Source, Family Entry)>();
        var seen = new HashSet<string>();
        var left = new List<Family>();
        var old = Families.Concat(Left).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        var pending = new Stack<Inventor.ContentTreeViewNode>();
        pending.Push(app.ContentCenter.TreeViewTopNode);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            string folder = node.FullTreeViewPath ?? "";
            yield return $"Step 1 of 2: finding fittings\n\n{found.Count:N0} families found\n{folder}";
            foreach (Inventor.ContentTreeViewNode child in node.ChildNodes)
                if (!Rules.SkipFolder(child.DisplayName ?? "", child.InternalName)) pending.Push(child);
            foreach (Inventor.ContentFamily family in node.Families)
            {
                report.Looked++;
                Family? entry = null;
                try { entry = Match(family, folder); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { report.Failed++; Trace.WriteLine(ex.Message); }
                if (entry != null && seen.Add(entry.Id))
                {
                    // The user already said what this part is.
                    if ((entry.Type.Length == 0 || entry.Other) && old.TryGetValue(entry.Id, out var told) && (told.ByUser || told.Choice == "in") && told.Type.Length > 0) entry = entry with { Type = told.Type, Reason = "" };
                    if (old.TryGetValue(entry.Id, out var chosen) && chosen.Choice.Length > 0) entry = entry with { Choice = chosen.Choice, Reason = chosen.Choice == "in" ? "" : chosen.Reason };
                    if (entry.Other && entry.Choice != "in") { if (others) left.Add(entry with { Reason = NotAdded }); }
                    else if (entry.Reason.Length > 0) left.Add(entry); else found.Add((family, entry));
                }
                if (report.Looked % 20 == 0) yield return $"Step 1 of 2: finding fittings\n\n{found.Count:N0} families found\n{folder}";
            }
        }
        report.FindTime = clock.Elapsed;
        if (!found.Any(f => !f.Entry.Other) && !left.Any(f => !f.Other))
        {
            Report = report;
            throw new InvalidOperationException("No elbow, tee, reducer, flange or gasket was found, so nothing was saved" +
                (Families.Count > 0 ? " and the previous library was kept" : "") + ".\n\n" + report.Counts +
                "\n\nCheck that the active project uses the right Content Center libraries.");
        }

        var done = new List<Family>();
        for (int i = 0; i < found.Count; i++)
        {
            var (source, entry) = found[i];
            yield return $"Step 2 of 2: saving sizes\n\nFamily {i + 1:N0} of {found.Count:N0}\n{entry.Name}";
            old.TryGetValue(entry.Id, out var before);
            string type = before?.ByUser == true ? before.Type : entry.Type;
            bool unchanged = before != null && entry.Revision.Length > 0 && before.Revision == entry.Revision && before.Filter == Family.Current;
            bool saved = unchanged && before!.Table.Length > 0 && File.Exists(TableFile(before.Table));
            if (saved)
            {
                var stored = Load(before!);
                var same = entry with { Type = type, Map = before!.Map, Sizes = before.Sizes, Table = before.Table, ByUser = before.ByUser, Filter = Family.Current };
                // Column detection improves between versions, so repeat it from the saved table unless the user chose the columns.
                done.Add(Describe(!before.ByUser ? same with { Map = Guess(stored, type) } : same, stored));
                report.Reused++;
                continue;
            }
            Family? result = null;
            try
            {
                var table = ReadTable(source);
                if (table.Rows.Length > 0)
                {
                    string name = Guid.NewGuid().ToString("N");
                    Write(TableFile(name), table);
                    var keys = new HashSet<string>(table.Columns.Select(c => c.Key));
                    bool keep = before?.ByUser == true && before.Map.Used.All(keys.Contains);
                    result = Describe(entry with { Type = type, Map = keep ? before!.Map : Guess(table, type), Table = name, ByUser = keep, Filter = Family.Current }, table);
                }
                else left.Add(entry with { Reason = "it has no sizes", Filter = Family.Current });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { report.Failed++; left.Add(entry with { Reason = "it could not be read: " + ex.Message }); Trace.WriteLine(ex.Message); }
            if (result != null) done.Add(result);
        }
        if (done.Count == 0 && report.Failed > 0) throw new InvalidOperationException("The sizes of the matching families could not be read, so nothing was saved.");
        Save(new Data(Schema, DateTime.Now, Sort(done), Sort(left), others, Guesses));
        Clean();
        report.Unwanted = left.Count(f => !f.Other);
        report.Listed = left.Count(f => f.Other);
        report.Saved = done.Count(f => !f.Other);
        report.Time = clock.Elapsed;
        Report = report;
    }

    private static Family Match(Inventor.ContentFamily family, string folder)
    {
        string library = family.LibraryName ?? "";
        string name = family.DisplayName ?? "", standard = family.Standard ?? "", organization = family.StandardOrganization ?? "";
        string? listed = Rules.Standard(organization, standard, name, folder, family.Description ?? "");
        string? type = listed != null ? Rules.Type(listed, name, folder) : null;
        if (string.IsNullOrEmpty(type)) type = Rules.AnyType(name, folder, family.Description ?? "");
        string reason = "";
        if (type == null)
        {
            // A pipe, cap or valve is another part. So is anything outside Tube & Pipe whose name does not help.
            if (Rules.OtherPart(name) || listed == null) type = Rules.OtherType;
            else reason = "its name does not say that it is an elbow, tee, reducer, flange or gasket";
        }
        return new Family(family.ContentIdentifier, library, folder, type ?? Rules.Unclear, listed ?? Rules.Tidy(organization, standard), name, family.RevisionId ?? "", new ColumnMap(), 0, "", family.IsCustom, Reason: reason, Full: Rules.Tidy(organization, standard));
    }

    private static ColumnMap Guess(SizeTable table, string type) => type == Rules.OtherType ? new ColumnMap() : Columns.Guess(table, type);

    private static Family Describe(Family family, SizeTable table) => family with { Sizes = table.Rows.Length };

    private static SizeTable ReadTable(Inventor.ContentFamily family)
    {
        var columns = family.TableColumns.Cast<Inventor.ContentTableColumn>()
            .Select(c => new Column(c.InternalName, c.DisplayHeading ?? "", Convert.ToString(c.Units) ?? "")).ToArray();
        var rows = new List<SizeRow>();
        foreach (Inventor.ContentTableRow row in family.TableRows)
        {
            if (row.IsSuppressed) continue;
            var values = columns.Select(c => row[c.Key].Value ?? "").ToArray();
            rows.Add(new SizeRow(row.ContentIdentifier, values));
        }
        return new SizeTable(columns, rows.ToArray());
    }

    private void Clean()
    {
        try
        {
            var used = new HashSet<string>(Families.Select(f => f.Table), StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(Path.Combine(root, "Tables"), "*.json"))
                if (!used.Contains(Path.GetFileNameWithoutExtension(file))) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.WriteLine(ex.Message); }
    }

    // Plain data only: fixed types, no type names from the file, no comments and a small depth.
    internal const long Largest = 256L << 20;
    private static readonly JsonSerializerOptions Strict = new() { MaxDepth = 8 };
    internal static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var input = File.OpenRead(path);
            if (input.Length > Largest) throw new IOException("The saved file is too large.");
            return JsonSerializer.Deserialize<T>(input, Strict);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { Trace.WriteLine(ex.Message); return null; }
    }

    internal static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) JsonSerializer.Serialize(output, value);
        File.Move(temp, path, true);
    }
}

// Counts only, with no family names or sizes.
internal sealed class ScanReport
{
    internal int Looked, Saved, Unwanted, Failed, Reused, Listed;
    internal TimeSpan FindTime, Time;
    internal string Counts => $"Families looked at: {Looked:N0}. Saved: {Saved:N0}. Left out: {Unwanted:N0}. Could not be read: {Failed:N0}.";
    public override string ToString()
    {
        static string Text(TimeSpan t) => t.TotalSeconds < 2 ? "a second" : t.TotalMinutes < 1 ? $"{t.TotalSeconds:0} seconds" : $"{t.TotalMinutes:0.#} minutes";
        return $"Finished in {Text(Time)}. {Counts}" + (Listed > 0 ? $" Other parts listed: {Listed:N0}." : "") + (Reused > 0 ? $" Unchanged since last time: {Reused:N0}." : "");
    }
}
