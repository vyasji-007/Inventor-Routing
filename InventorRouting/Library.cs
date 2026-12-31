using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using App = Inventor.Application;

namespace Routing;

internal sealed record Family(string Id, string Library, string Folder, string Type, string Standard, string Name, string Revision,
    ColumnMap Map, int Sizes, string Table, bool Custom = false, bool ByUser = false)
{
    internal bool Ready => !Custom && Columns.Complete(Map, Type, Name);
    internal string Status => Custom ? "Needs typed values" : Type.Length == 0 ? "Choose type" : Ready ? "Ready" : "Choose columns";
}

// The families of the listed standards, saved once from the Content Center of this computer.
// Everything stays in the user's local profile. Routing has no network code and no export.
internal sealed class Library
{
    private sealed record Data(int Schema, DateTime Updated, Family[] Families);
    private const int Schema = 1;
    private readonly string root;
    private Data? data;
    private string FileName => Path.Combine(root, "Families.json");
    private string TableFile(string table) => Path.Combine(root, "Tables", table + ".json");
    internal static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InventorRouting", "Library-v2");
    internal IReadOnlyList<Family> Families => data?.Families ?? Array.Empty<Family>();
    internal DateTime? Updated => data?.Updated;
    internal ScanReport Report { get; private set; } = new();

    internal Library(string? folder = null)
    {
        root = folder ?? DefaultFolder;
        data = Read<Data>(FileName);
        if (data?.Schema != Schema || data.Families == null || data.Families.Any(f => f?.Id == null || f.Map == null || f.Table == null)) data = null;
    }

    // Tables never change under the same name, so each one is read from disk once.
    private readonly Dictionary<string, SizeTable> tables = new();
    internal SizeTable Table(Family family)
    {
        if (tables.TryGetValue(family.Table, out var known)) return known;
        var table = Read<SizeTable>(TableFile(family.Table)) ?? throw new IOException("The saved sizes of this family are missing. Use Update Content Center.");
        tables[family.Table] = table;
        return table;
    }

    // Corrections made by the user stay in place after later updates.
    internal Family Correct(Family family, string type, ColumnMap map)
    {
        var next = family with { Type = type, Map = map, ByUser = true };
        Save(data! with { Families = data!.Families.Select(f => f.Id == family.Id ? next : f).ToArray() });
        return next;
    }

    private void Save(Data next)
    {
        Write(FileName, next);
        data = next;
    }

    // Reads names first and opens the size table of matching families only.
    // The previous library stays in use until the whole update has finished.
    internal IEnumerable<string> Update(App app)
    {
        var report = new ScanReport();
        var clock = Stopwatch.StartNew();
        var found = new List<(Inventor.ContentFamily Source, Family Entry)>();
        var seen = new HashSet<string>();
        var pending = new Stack<Inventor.ContentTreeViewNode>();
        pending.Push(app.ContentCenter.TreeViewTopNode);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            string folder = node.FullTreeViewPath ?? "";
            yield return $"Step 1 of 2: finding your standards\n\n{found.Count:N0} families found\n{folder}";
            foreach (Inventor.ContentTreeViewNode child in node.ChildNodes)
                if (!Rules.SkipFolder(child.DisplayName ?? "", child.InternalName)) pending.Push(child);
            foreach (Inventor.ContentFamily family in node.Families)
            {
                report.Looked++;
                Family? entry = null;
                try { entry = Match(family, folder, report); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { report.Failed++; Trace.WriteLine(ex.Message); }
                if (entry != null && seen.Add(entry.Id)) found.Add((family, entry));
                if (report.Looked % 20 == 0) yield return $"Step 1 of 2: finding your standards\n\n{found.Count:N0} families found\n{folder}";
            }
        }
        report.FindTime = clock.Elapsed;
        if (found.Count == 0)
        {
            Report = report;
            throw new InvalidOperationException("No family with your listed standards was found, so nothing was saved" +
                (Families.Count > 0 ? " and the previous library was kept" : "") + ".\n\n" + report.Counts +
                "\n\nCheck that the active project uses the right Content Center libraries.");
        }

        var old = Families.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        var done = new List<Family>();
        for (int i = 0; i < found.Count; i++)
        {
            var (source, entry) = found[i];
            yield return $"Step 2 of 2: saving sizes\n\nFamily {i + 1:N0} of {found.Count:N0}\n{entry.Name}";
            old.TryGetValue(entry.Id, out var before);
            string type = before?.ByUser == true && Rules.Allowed(entry.Standard).Contains(before.Type) ? before.Type : entry.Type;
            if (before != null && entry.Revision.Length > 0 && before.Revision == entry.Revision && File.Exists(TableFile(before.Table)))
            {
                var same = entry with { Type = type, Map = before.Map, Sizes = before.Sizes, Table = before.Table, ByUser = before.ByUser };
                // Column detection improves between versions, so repeat it from the saved table unless the user chose the columns.
                done.Add(!before.ByUser ? same with { Map = Columns.Guess(Table(before), type) } : same);
                report.Reused++;
                continue;
            }
            Family? result = null;
            try
            {
                var (table, skipped) = ReadTable(source, entry);
                report.SkippedSizes += skipped;
                if (table.Rows.Length > 0)
                {
                    string name = Guid.NewGuid().ToString("N");
                    Write(TableFile(name), table);
                    var keys = new HashSet<string>(table.Columns.Select(c => c.Key));
                    bool keep = before?.ByUser == true && before.Map.Used.All(keys.Contains);
                    result = entry with { Type = type, Map = keep ? before!.Map : Columns.Guess(table, type), Sizes = table.Rows.Length, Table = name, ByUser = keep };
                }
                else report.Unwanted++;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { report.Failed++; Trace.WriteLine(ex.Message); }
            if (result != null) done.Add(result);
        }
        if (done.Count == 0) throw new InvalidOperationException("The sizes of the matching families could not be read, so nothing was saved.");
        Save(new Data(Schema, DateTime.Now, done.OrderBy(f => Array.IndexOf(Rules.Types, f.Type)).ThenBy(f => f.Standard).ThenBy(f => f.Name).ToArray()));
        Clean();
        report.Time = clock.Elapsed;
        Report = report;
    }

    private static Family? Match(Inventor.ContentFamily family, string folder, ScanReport report)
    {
        string library = family.LibraryName ?? "";
        if (Rules.SkipLibrary(library)) return null;
        string name = family.DisplayName ?? "", standard = family.Standard ?? "", organization = family.StandardOrganization ?? "";
        string? listed = Rules.Standard(organization, standard, name, folder);
        if (listed == null) return null;
        string? type = Rules.Type(listed, name, folder);
        if (type == null || Rules.Unwanted(listed, type, string.Join(" | ", name, standard, folder, family.Description ?? "")))
        {
            report.Unwanted++;
            return null;
        }
        return new Family(family.ContentIdentifier, library, folder, type, listed, name, family.RevisionId ?? "", new ColumnMap(), 0, "", family.IsCustom);
    }

    private static (SizeTable, int) ReadTable(Inventor.ContentFamily family, Family entry)
    {
        var columns = family.TableColumns.Cast<Inventor.ContentTableColumn>()
            .Select(c => new Column(c.InternalName, c.DisplayHeading ?? "", Convert.ToString(c.Units) ?? "")).ToArray();
        var rows = new List<SizeRow>();
        int skipped = 0;
        bool Schedule(int i) => columns[i].Heading.StartsWith("sch", StringComparison.OrdinalIgnoreCase) || columns[i].Key.StartsWith("sch", StringComparison.OrdinalIgnoreCase);
        var schedules = Enumerable.Range(0, columns.Length).Where(Schedule).ToArray();
        foreach (Inventor.ContentTableRow row in family.TableRows)
        {
            if (row.IsSuppressed) continue;
            var values = columns.Select(c => row[c.Key].Value ?? "").ToArray();
            if (values.Any(v => Rules.UnwantedText(entry.Standard, v)) || schedules.Any(i => Rules.HeavySchedule(values[i]))) { skipped++; continue; }
            rows.Add(new SizeRow(row.ContentIdentifier, values));
        }
        return (new SizeTable(columns, rows.ToArray()), skipped);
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

    private static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var input = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(input);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Trace.WriteLine(ex.Message); return null; }
    }

    private static void Write<T>(string path, T value)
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
    internal int Looked, Unwanted, Failed, Reused, SkippedSizes;
    internal TimeSpan FindTime, Time;
    internal string Counts => $"Families looked at: {Looked:N0}. Left out by your rules: {Unwanted:N0}. Could not be read: {Failed:N0}.";
    public override string ToString()
    {
        static string Text(TimeSpan t) => t.TotalSeconds < 2 ? "a second" : t.TotalMinutes < 1 ? $"{t.TotalSeconds:0} seconds" : $"{t.TotalMinutes:0.#} minutes";
        return $"Finished in {Text(Time)}. {Counts} Sizes left out: {SkippedSizes:N0}." + (Reused > 0 ? $" Unchanged since last time: {Reused:N0}." : "");
    }
}
