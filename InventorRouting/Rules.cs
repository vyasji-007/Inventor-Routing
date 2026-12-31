using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Routing;

// The only parts that Routing ever saves: Tube & Pipe elbows, tees, reducers, flanges and gaskets. No option changes this.
// Also the standards it prefers. Any other standard gets a warning.
// To change them, edit these lists and rebuild.
internal static class Rules
{
    internal static readonly string[] Types = { "Elbow", "Tee", "Reducer", "Flange", "Gasket" };
    private static readonly string[] Fittings = { "DIN 11865", "EN 10253", "EN 10374" };
    private static readonly string[] Connections = { "DIN 11864", "EN 1092", "DIN 32676", "EN 1514", "DIN 11851", "DIN 11853", "ISO 2852" };
    private static readonly string[] GasketsOnly = { "EN 1514", "ISO 2852" };
    // These are screw or clamp connection systems, so the word "thread" does not rule them out.
    private static readonly string[] Screwed = { "DIN 11851", "DIN 11853", "DIN 11864" };
    internal static IEnumerable<string> Standards => Fittings.Concat(Connections);

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex Designation = Rule(@"(?<![A-Za-z])((?:DIN|EN|ISO|BS)(?:[\s_\-./]*(?:DIN|EN|ISO|BS))*)[\s_\-./]*(\d{4,5})(?!\d)");
    private static readonly Regex Bare = Rule(@"^\s*(\d{4,5})(?!\d)");
    private static readonly Regex Body = Rule(@"(?<![A-Za-z])(?:DIN|EN|ISO)(?![A-Za-z])");

    private static string? Listed(string bodies, string number)
    {
        string? found = Standards.FirstOrDefault(s => s.EndsWith(" " + number, StringComparison.Ordinal));
        return found == "ISO 2852" && bodies.IndexOf("ISO", StringComparison.OrdinalIgnoreCase) < 0 ? null : found;
    }
    private static string? Find(string text) => Designation.Matches(text).Select(m => Listed(m.Groups[1].Value, m.Groups[2].Value)).FirstOrDefault(s => s != null);

    // These numbers belong to one standard only, so they count even without DIN or EN in front.
    private static readonly Regex Alone = Rule(@"(?<![\d.,])(?:11865|10253|10374|11864|32676|11851|11853)(?!\d|[.,]\d)");
    private static string? Number(string text) => Alone.Match(text) is { Success: true } m ? Listed("", m.Value) : null;

    // The listed standard that a family follows, or null.
    internal static string? Standard(string organization, string standard, string name, string folder, string description = "")
    {
        if ((Find(standard) ?? Find(name) ?? Number(standard) ?? Number(name)) is string direct) return direct;
        var bare = Bare.Match(standard);
        if (bare.Success && Body.IsMatch(organization)) return Listed(organization, bare.Groups[1].Value);
        // The folder decides only when the family itself names no other standard.
        return Regex.IsMatch(standard, @"\d{3}") || Designation.IsMatch(name) ? null : Find(folder) ?? Find(description);
    }

    private static readonly (string Type, Regex Words)[] Words =
    {
        ("Gasket", Rule(@"(?<![A-Za-z])(?:gaskets?|seals?|sealing rings?|o[\s\-]?rings?)(?![A-Za-z])|dichtung|dichtring")),
        ("Elbow", Rule(@"(?<![A-Za-z])(?:elbows?|bends?)(?![A-Za-z])|b(?:o|ö|oe)gen(?![a-z])|kr(?:ü|ue)mmer")),
        ("Tee", Rule(@"(?<![A-Za-z])(?:tees?|t[\s\-]?pieces?)(?![A-Za-z])|(?<![A-Za-z])t[\s\-]*st(?:ü|ue)ck")),
        ("Reducer", Rule(@"(?<![A-Za-z])reducers?(?![A-Za-z])|reduzier|reduktion")),
        ("Flange", Rule(@"(?<![A-Za-z])(?:flanges?|ferrules?|liners?)(?![A-Za-z])|flansch|stutzen"))
    };
    private static readonly Regex Other = Rule(@"(?<![A-Za-z])(?:caps?|kappen?|couplings?|nipples?|nuts?|unions?|cross(?:es)?|valves?|pipes?|tubes?|clamps?|bolts?|screws?|rohre?|klammern?)(?![A-Za-z])|mutter|ventil|klöpperboden");
    private static readonly Regex Joining = Rule(@"\s(?:for|with|to|für|fuer|mit|zu|zum|zur)\s");
    private static string? Kind(string text, string[] allowed)
    {
        string head = Joining.Split(" " + text)[0];
        string? In(string part) => (Words.Where(w => allowed.Contains(w.Type)).FirstOrDefault(w => w.Words.IsMatch(part)).Type) ?? Words.FirstOrDefault(w => w.Words.IsMatch(part)).Type;
        return In(head) ?? In(text);
    }

    internal const string Unclear = "";
    // The fitting type, Unclear when the names do not say, or null when it is some other part.
    internal static string? Type(string standard, string name, string folder)
    {
        string[] allowed = Allowed(standard);
        string? type = Kind(name, allowed);
        if (type == null && Other.IsMatch(name)) return null;
        // A folder can hold several kinds of parts, so it only helps when it names a type that the standard has.
        type ??= folder.Split(':', '/', '\\').Reverse().Select(f => Kind(f, allowed)).FirstOrDefault(t => t != null && allowed.Contains(t));
        if (GasketsOnly.Contains(standard)) return type is null or "Gasket" or "Flange" ? "Gasket" : null;
        if (type == null) return standard == "EN 1092" ? "Flange" : Unclear;
        return allowed.Contains(type) ? type : null;
    }
    // For families that follow another standard, and for listed ones whose name says something unexpected.
    internal static string? AnyType(string name, string folder, string description) => Kind(name, Types) ??
        (Other.IsMatch(name) ? null : folder.Split(':', '/', '\\').Reverse().Select(f => Kind(f, Types)).FirstOrDefault(t => t != null) ?? Kind(description, Types));
    // The name says that it is a pipe, cap, nut or another part.
    internal static bool OtherPart(string name) => Kind(name, Types) == null && Other.IsMatch(name);
    internal static bool Listed(string standard) => Standards.Contains(standard);
    internal static string[] Allowed(string standard) => GasketsOnly.Contains(standard) ? new[] { "Gasket" } :
        Fittings.Contains(standard) ? new[] { "Elbow", "Tee", "Reducer" } : new[] { "Flange", "Gasket" };

    private static readonly Regex Supplier = Rule(@"(?<![A-Za-z])(?:JIS|GOST|PARKER)(?![A-Za-z])");
    private static readonly Regex Material = Rule(@"brass|copper|bronze|messing|kupfer|rotguss|(?<![A-Za-z])Cu(?:Zn|Sn|Al|Ni|[\s\-]?DHP)|(?<!\d)1092-3(?!\d)");
    private static readonly Regex Ends = Rule(@"(?<!un)thread|(?<![A-Za-z])screwed|(?<![A-Za-z])NPT(?![A-Za-z])|socket|gewinde|(?<![A-Za-z])muffe");
    private static readonly Regex Forged = Rule(@"(?<![A-Za-z])forged|geschmiedet");
    private static readonly Regex Flanged = Rule(@"(?<![A-Za-z])flanged|flansch");

    internal static bool SkipLibrary(string library) => Supplier.IsMatch(library);
    // What is unusual about one size, or null.
    internal static string? SizeWarning(SizeTable table, SizeRow row)
    {
        for (int i = 0; i < row.Values.Length; i++)
        {
            string text = row.Values[i];
            if ((IsSchedule(table.Columns[i].Heading) || IsSchedule(table.Columns[i].Key)) && HeavySchedule(text)) return "schedule above STD";
            var word = Supplier.Match(text);
            if (!word.Success) word = Material.Match(text);
            if (word.Success) return $"contains \u201c{word.Value}\u201d";
        }
        return null;
    }

    // The word that needs a warning, or null. Text is the family's own name and standard.
    // Folders and descriptions often mention other parts, so they do not count.
    internal static string? Unwanted(string standard, string type, string text)
    {
        var rules = new List<Regex> { Supplier, Material };
        if (!Screwed.Contains(standard)) rules.Add(Ends);
        if (type is "Elbow" or "Tee" or "Reducer") rules.Add(Forged);
        if (type == "Elbow") rules.Add(Flanged);
        return rules.Select(r => r.Match(text)).FirstOrDefault(m => m.Success)?.Value;
    }

    // Schedules run from 5 up to STD. Heavier ones get a warning.
    private static readonly Regex Heavy = Rule(@"^\s*(?:SCH(?:EDULE)?\.?\s*)?(?:60|80S?|100|120|140|160|XS|XXS|XH|XXH)\s*$");
    private static readonly Regex ScheduleName = Rule(@"^\W*sch(?:ed(?:ule)?)?(?![A-Za-z])");
    // Not Schenkel, Schweissnaht and other words that start the same way.
    internal static bool IsSchedule(string heading) => ScheduleName.IsMatch(heading);
    internal static bool HeavySchedule(string text) => Heavy.IsMatch(text);

    // Stock Inventor folder ids also cover translated installations.
    private static readonly Dictionary<string, string> Folders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sheet Metal"] = "21944ee9-ad4d-44c9-9b1e-873eb7935d2a", ["Fasteners"] = "e4da775c-781d-43d5-af7c-5136215cf5a6",
        ["Structural Shapes"] = "089c4875-fa83-4c05-b084-43b9cc11f5ed", ["Features"] = "6c18f29a-e484-4d57-9b39-718b4a0816c0",
        ["IDF"] = "690189fb-5335-48bc-ba8f-fa4ddabb13bb", ["Other Parts"] = "5aa15e00-363f-49f2-933f-16f664388e3f",
        ["Shaft Parts"] = "7f7aeb1f-a693-4053-b835-cee3144e0d98"
    };
    internal static bool SkipFolder(string name, string? id) => Folders.ContainsKey(name.Trim()) || name.Trim().Equals("Cable & Harness", StringComparison.OrdinalIgnoreCase) ||
        (id != null && Folders.Values.Contains(id.Trim('{', '}'), StringComparer.OrdinalIgnoreCase));
}
