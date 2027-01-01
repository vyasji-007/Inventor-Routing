using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Routing;

// The standards that one type of part may have. Words narrow them to one class or series, such as PN 16.
// A type without a line is not replaced.
internal sealed record SpecLine(string Type, string[] Standards, string Words = "")
{
    // PN 16 must not find PN 160, and Class 150 must not find Class 1500.
    internal bool Allows(Family f) => f.Type == Type && Standards.Contains(f.Exact) && (Words.Trim().Length == 0 ||
        Regex.IsMatch(f.Name, @"(?<![A-Za-z\d])" + string.Join(@"\s*", Regex.Matches(Words, @"\d+|[^\d\s]+").Select(m => Regex.Escape(m.Value))) + @"(?![A-Za-z\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
}

// Which Content Center standards a route may use. Built-in specifications follow one body, such as ASME.
// A company specification names its own standards for each type.
internal sealed record PipeSpec(string Name, string Body, SpecLine[] Lines)
{
    internal const string Table = "table";
    internal bool Company => Body.Length == 0;
    internal bool Allows(Family f) => Body == Table ? Rules.Listed(f.Standard) : Company ? Lines.Any(l => l.Allows(f)) : Rules.Body(f.Exact, f.Library) == Body;
    // A fabricated size from the dimension table names its standard only when this specification has it.
    internal bool Names(string standard) => Body == Table || (Company ? Lines.Any(l => l.Standards.Any(s => Rules.Same(s, standard))) : Rules.Body(standard) == Body);
    public override string ToString() => Name;
}

// Company specifications are saved beside the library, in the user's local profile.
internal sealed class Specifications
{
    private sealed record Data(int Schema, string Last, PipeSpec[] Company);
    private const int Schema = 1, Most = 500;
    private readonly string file;
    private Data data;
    internal static readonly PipeSpec Standard = new("Routing table (EN, DIN)", PipeSpec.Table, Array.Empty<SpecLine>());

    internal Specifications(string? folder = null)
    {
        file = Path.Combine(folder ?? Library.DefaultFolder, "Specifications.json");
        data = Library.Read<Data>(file) is Data d && d.Schema == Schema && d.Last != null && d.Company is { Length: <= Most } && d.Company.All(Sound) ? d : new Data(Schema, "", Array.Empty<PipeSpec>());
    }

    private static bool Sound(PipeSpec? s) => s is { Name.Length: > 0 and <= 80, Body: "", Lines: not null } && s.Lines.All(l => l is { Type: not null, Standards: not null, Words: { Length: <= 80 } } && Rules.Types.Contains(l.Type) && l.Standards.All(x => x != null));

    internal IReadOnlyList<PipeSpec> Company => data.Company;
    // The bodies come from what was really found on this computer.
    internal PipeSpec[] All(Library library) => data.Company.Append(Standard)
        .Concat(library.Families.Where(f => !f.Other).Select(f => Rules.Body(f.Exact, f.Library)).Where(b => b.Length > 0).Distinct()
            .OrderBy(b => Array.IndexOf(Rules.Bodies, b) is int i && i < 0 ? 99 : i).ThenBy(b => b, StringComparer.Ordinal).Select(Of)).ToArray();
    private static PipeSpec Of(string body) => new(body + " (all standards)", body, Array.Empty<SpecLine>());

    // A route keeps the name. A company specification that is gone must not silently become another one.
    internal PipeSpec? Find(string name) => data.Company.Concat(Rules.Bodies.Select(Of)).Append(Standard).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    // For a route whose specification is not on this computer. It allows nothing, so nothing wrong is placed.
    internal PipeSpec Named(string name) => Find(name) ?? new PipeSpec(name, "", Array.Empty<SpecLine>());
    internal PipeSpec Last => Find(data.Last) ?? Standard;
    internal void Use(PipeSpec spec) { if (spec.Name != data.Last) Save(data with { Last = spec.Name }); }

    internal void Save(PipeSpec spec, string? old = null)
    {
        string name = spec.Name.Trim();
        if (name.Length is 0 or > 80 || name.Any(char.IsControl)) throw new ArgumentException("Enter a name of up to 80 characters.");
        if (spec.Lines.All(l => l.Standards.Length == 0)) throw new ArgumentException("Check at least one standard.");
        if (Find(name) is PipeSpec same && !(old != null && string.Equals(same.Name, old, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("This name is already used.");
        var rest = data.Company.Where(s => old == null || s.Name != old).ToArray();
        if (rest.Length >= Most) throw new ArgumentException($"No more than {Most} specifications can be saved.");
        Save(data with { Company = rest.Append(spec with { Name = name, Body = "" }).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(), Last = data.Last == old && old != null ? name : data.Last });
    }
    internal void Delete(PipeSpec spec) => Save(data with { Company = data.Company.Where(s => s.Name != spec.Name).ToArray() });
    private void Save(Data next) { Library.Write(file, next); data = next; }

    // The types for which nothing usable is saved, so that the user hears it before routing.
    internal static string[] Missing(Library library, PipeSpec spec) => Rules.Types.Where(t => !library.Families.Any(f => f.Type == t && f.Ready && spec.Allows(f))).ToArray();

    // The pipe sizes behind the elbows and reducers of a specification, smallest first.
    internal static Option[] Pipes(Library library, PipeSpec spec)
    {
        var found = new Dictionary<(double, double), Option>();
        foreach (var f in library.Families.Where(f => f.Ready && f.Type is "Elbow" && f.Warning.Length == 0 && spec.Allows(f)))
        {
            SizeTable table;
            try { table = library.Table(f); }
            catch (IOException ex) { Trace.WriteLine(ex.Message); continue; }
            foreach (var s in Columns.Read(table, f.Map, f.Type))
                if (s.OD is double od && od > 0 && s.Wall is double wall && wall > 0 && wall < od / 2)
                    found.TryAdd((Math.Round(od, 2), Math.Round(wall, 2)), new Option(new Fitting("Pipe", f.Standard + (s.Schedule.Length > 0 ? " · Sch " + s.Schedule : ""), "", s.DN, null, od, null, null, null, wall, null, null, null, 0, null, null, false, null, null, null, 0), od, od));
        }
        return found.OrderBy(p => p.Key).Select(p => p.Value).Take(2000).ToArray();
    }
}
