using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Routing;

// Recognises Tube & Pipe elbows, tees, reducers, flanges and gaskets of any standard. Other parts are only kept in a list of their own.
// The standards below belong to the dimension table of Routing. They are the built-in specification "Routing table".
internal static class Rules
{
    internal static readonly string[] Types = { "Elbow", "Tee", "Reducer", "Flange", "Gasket" };
    // Parts that are no fitting. The user adds them one by one and they never replace a fitting.
    internal const string OtherType = "Other part";
    private static readonly string[] Fittings = { "DIN 11865", "EN 10253", "EN 10374" };
    private static readonly string[] Connections = { "DIN 11864", "EN 1092", "DIN 32676", "EN 1514", "DIN 11851", "DIN 11853", "ISO 2852" };
    private static readonly string[] GasketsOnly = { "EN 1514", "ISO 2852" };
    // These are screw or clamp connection systems, so the word "thread" does not rule them out.
    private static readonly string[] Screwed = { "DIN 11851", "DIN 11853", "DIN 11864" };
    internal static IEnumerable<string> Standards => Fittings.Concat(Connections);

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex Designation = Rule(@"(?<![A-Za-z])((?:DIN|EN|ISO|BS)(?:[\s_\-./]*(?:DIN|EN|ISO|BS))*)[\s_\-./]*(\d{4,5})(?!\d)");
    private static readonly Regex Bare = Rule(@"^\s*(\d{4,5})(?!\d)");
    private static readonly Regex Euro = Rule(@"(?<![A-Za-z])(?:DIN|EN|ISO)(?![A-Za-z])");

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
        if (bare.Success && Euro.IsMatch(organization)) return Listed(organization, bare.Groups[1].Value);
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
    private static readonly Regex Shape = Rule(@"(?<![A-Za-z])(?:y[\s\-]?bends?|street|twin|double|side outlet|cross(?:es)?)(?![A-Za-z])"), Reduced = Rule(@"reduc|reduzier");
    // Parts that share a word with a fitting but have another shape. They can be placed by hand and never replace a fitting.
    internal static bool Unusual(string type, string name) => type is "Elbow" or "Tee" && Shape.IsMatch(name) || type == "Elbow" && Reduced.IsMatch(name) || type == "Flange" && Blind.IsMatch(name);
    // The name says that it is a pipe, cap, nut or another part.
    internal static bool OtherPart(string name) => Kind(name, Types) == null && Other.IsMatch(name);
    internal static bool Listed(string standard) => Standards.Contains(standard);
    internal static string[] Allowed(string standard) => GasketsOnly.Contains(standard) ? new[] { "Gasket" } :
        Fittings.Contains(standard) ? new[] { "Elbow", "Tee", "Reducer" } : new[] { "Flange", "Gasket" };

    // The body behind a standard. A European standard stays EN when a national body publishes it.
    internal static readonly string[] Bodies = { "ASME", "EN", "DIN", "ISO", "GOST", "JIS", "GB", "BS", "AS", "KS" };
    private static readonly (string Body, Regex Words)[] BodyWords =
    {
        ("ASME", Rule(@"(?<![A-Za-z])(?:ASME|ANSI|ASTM|MSS|API|AWWA)(?![A-Za-z])")), ("GOST", Rule(@"(?<![A-Za-z])GOST(?![A-Za-z])|ГОСТ")), ("JIS", Rule(@"(?<![A-Za-z])JIS(?![A-Za-z])")),
        ("EN", Rule(@"(?<![A-Za-z])EN(?![A-Za-z])")), ("ISO", Rule(@"(?<![A-Za-z])ISO(?![A-Za-z])")), ("DIN", Rule(@"(?<![A-Za-z])DIN(?![A-Za-z])")),
        ("GB", Rule(@"(?<![A-Za-z])(?:GB|JB|HG|SH)(?![A-Za-z])")), ("BS", Rule(@"(?<![A-Za-z])BS(?![A-Za-z])")), ("KS", Rule(@"(?<![A-Za-z])KS(?![A-Za-z])")), ("AS", Rule(@"(?<![A-Za-z])AS(?![A-Za-z])"))
    };
    internal static string Body(string standard, string library = "")
    {
        string found = BodyWords.FirstOrDefault(b => b.Words.IsMatch(standard)).Body ?? "";
        if (found.Length > 0) return found;
        // One library can hold several bodies, such as JIS and GB. Then its name does not tell.
        var named = BodyWords.Where(b => b.Words.IsMatch(library)).Select(b => b.Body).ToArray();
        return named.Length == 1 ? named[0] : "";
    }
    private static readonly Regex Ansi = Rule(@"^\s*(?:ANSI\s*/\s*ASME|ASME\s*/\s*ANSI|ANSI)(?![A-Za-z])\s*");
    private static readonly Regex Spaces = Rule(@"\s+");
    // The same standard is written in several ways. One that gives only a number takes the name of its organization.
    internal static string Tidy(string organization, string standard)
    {
        string text = Spaces.Replace(standard.Trim(), " ");
        if (text.Length == 0) return "Not given";
        if (Body(text).Length == 0 && Body(organization).Length > 0) text = organization.Trim() + " " + text;
        return Ansi.Replace(text, "ASME ");
    }

    // DIN EN 10253-2 and EN 10253 are the same standard, with and without its part.
    internal static bool Same(string exact, string listed) => Find(exact) is string found && (listed == found || listed.StartsWith(found + "-", StringComparison.Ordinal));

    // Butt-welding fittings fit a route of plain pipe. Threaded and socket fittings of other standards have other ends.
    private static readonly Regex ButtWelded = Rule(@"B\s?16\.(?:9|28)(?!\d)|BPE|SP-43|(?<!\d)(?:10253|11865|10374|11852|2605|2615|2616|2617|5251|3419|12459|13401|17374|17375|17376|17378|17380|30753|2311|2312|2313)(?!\d)");
    internal static bool Welded(string standard) => ButtWelded.IsMatch(standard);
    private static readonly Regex Blind = Rule(@"(?<![A-Za-z])(?:blind|blank|spectacle|reducing|orifice)(?![A-Za-z])|blindflansch"), Neck = Rule(@"weld(?:ing|ed)?[\s\-]*neck|butt[\s\-]*weld|vorschwei|(?<![A-Za-z])WN(?![A-Za-z])");
    internal static bool NeckFlange(string name) => Neck.IsMatch(name);

    private static readonly Regex Class = Rule(@"(?<![A-Za-z])(?:class|cl\.?|PN)\s*(\d+)(?!\d)|(?<![A-Za-z\d])(\d+)\s*(?:LB|K)(?![A-Za-z])");
    // The pressure class in a name, such as 150 or 16. A gasket takes the class of its flange.
    internal static string Rating(string name) => Class.Match(name) is { Success: true } m ? m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value : "";

    private static readonly Regex Supplier = Rule(@"(?<![A-Za-z])PARKER(?![A-Za-z])");
    private static readonly Regex Material = Rule(@"brass|copper|bronze|messing|kupfer|rotguss|(?<![A-Za-z])Cu(?:Zn|Sn|Al|Ni|[\s\-]?DHP)|(?<!\d)1092-3(?!\d)");
    private static readonly Regex Ends = Rule(@"(?<!un)thread|(?<![A-Za-z])screwed|(?<![A-Za-z])NPT(?![A-Za-z])|socket|gewinde|(?<![A-Za-z])muffe|(?<![A-Za-z])flared|solder");
    private static readonly Regex Forged = Rule(@"(?<![A-Za-z])forged|geschmiedet");
    private static readonly Regex Flanged = Rule(@"(?<![A-Za-z])flanged|flansch");

    internal const string Heavier = "schedule above STD";
    // What is unusual about one size, or null.
    internal static string? SizeWarning(SizeTable table, SizeRow row)
    {
        for (int i = 0; i < row.Values.Length; i++)
        {
            string text = row.Values[i];
            if ((IsSchedule(table.Columns[i].Heading) || IsSchedule(table.Columns[i].Key)) && HeavySchedule(text)) return Heavier;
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
        if (type is "Elbow" or "Tee" or "Reducer") { rules.Add(Forged); rules.Add(Flanged); }
        return rules.Select(r => r.Match(text)).FirstOrDefault(m => m.Success)?.Value;
    }

    // Schedules run from 5 up to STD. Heavier ones get a warning.
    private static readonly Regex Heavy = Rule(@"^\s*(?:SCH(?:EDULE)?\.?\s*)?(?:60|80S?|100|120|140|160|XS|XXS|XH|XXH)\s*$");
    private static readonly Regex ScheduleName = Rule(@"^\W*sch(?:ed(?:ule)?)?(?![A-Za-z])|^\s*SN\s*$");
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
