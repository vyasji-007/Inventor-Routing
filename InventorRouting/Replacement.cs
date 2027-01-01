using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Inventor;
using Forms = System.Windows.Forms;

namespace Routing;

// Replaces the fabricated fittings of a route with Content Center parts when the user clicks Finish.
// Only the standards of the route's pipe specification are used.
public sealed partial class Server
{
    private static readonly string[] Replaceable = { "Elbow", "Tee", "Reducer", "Flange", "Gasket" };

    private sealed class Report
    {
        internal int Total, Replaced, Created;
        internal readonly List<string> Kept = new(), Notes = new();
        internal TimeSpan Match, Create, Exchange;
        // Saving the route does not save the pipes that were adjusted.
        internal readonly List<PartDocument> Adjusted = new();
        private static string S(TimeSpan t) => t.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " s";
        public override string ToString()
        {
            string List(string title, List<string> lines) => lines.Count == 0 ? "" : "\n\n" + title + "\n" + string.Join("\n", lines.Take(15).Select(l => "•  " + l)) + (lines.Count > 15 ? $"\n…and {lines.Count - 15} more" : "");
            return $"{Replaced} of {Total} fittings were replaced with Content Center parts." + List("Still fabricated:", Kept) + List("Please check:", Notes) +
                $"\n\nTime: {S(Match + Create + Exchange)}   (matching {S(Match)}, preparing {Created} sizes {S(Create)}, replacing {S(Exchange)})";
        }
    }

    // A joint that is made again after the parts on either side have changed.
    private sealed record Side(string Part, object Edge, Connection End);
    private sealed record Link(InsertConstraint Joint, string Name, Side Up, Side Down, bool Locked);
    private sealed class Target
    {
        internal ComponentOccurrence Item = null!;
        internal string Name = "";
        internal Want Want = null!;
        internal Ring[] Rings = Array.Empty<Ring>();
        internal FitEnd[] Ends = Array.Empty<FitEnd>();
        internal Link?[] Links = Array.Empty<Link?>();
        internal AngleConstraint[] Turns = Array.Empty<AngleConstraint>();
        internal Anchor? Anchor;
        internal CatalogMember? Member;
        internal Swap? Swap;
        // The flange that moved along with this gasket, because the Content Center gasket has another thickness.
        internal Target? Partner;
        internal string Rating = "";
    }
    private sealed class PipeChange
    {
        internal Pipe Pipe = null!;
        internal double Start, End;
        internal double Length => Pipe.Length - Start - End;
        internal readonly List<Target> Users = new();
    }

    // Runs after the fabricated route has been saved. Any problem leaves the fitting as it is.
    private bool ReplaceOnFinish(AssemblyDocument top, AssemblyDocument route, PipeSpec spec, out List<PartDocument> adjusted)
    {
        var report = new Report();
        adjusted = report.Adjusted;
        var library = Saved();
        if (!library.Families.Any(f => f.Matched && spec.Allows(f)))
        {
            if (route.ComponentDefinition.Occurrences.Cast<ComponentOccurrence>().Any(o => Replaceable.Contains(Kind(o))))
                app.StatusBarText = library.Families.Count == 0 ? "Fittings stay fabricated. Click Update Content Center to save your fittings on this computer." :
                    $"Fittings stay fabricated. No saved Content Center fitting belongs to the specification {spec.Name}.";
            return false;
        }
        using (var window = new UpdateWindow(ReplaceSteps(top, route, library, spec, report), "Replace fittings"))
        {
            var result = window.ShowDialog(this);
            if (window.Error != null) throw new InvalidOperationException("The fittings that were not replaced yet stay fabricated. " + window.Error.Message, window.Error);
            if (report.Total == 0) return false;
            if (result != Forms.DialogResult.OK && report.Replaced == 0) { app.StatusBarText = "Replacement cancelled. The fittings stay fabricated."; return false; }
        }
        app.ActiveView.Update();
        if (report.Kept.Count + report.Notes.Count == 0) app.StatusBarText = report.ToString().Replace("\n\n", "  ");
        else Forms.MessageBox.Show(this, report.ToString(), "Routing — Replace fittings", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Information);
        return report.Replaced > 0;
    }

    private IEnumerable<string> ReplaceSteps(AssemblyDocument top, AssemblyDocument route, Library library, PipeSpec spec, Report report)
    {
        yield return "Matching the fittings with your saved list";
        var clock = Stopwatch.StartNew();
        var owner = OwnerOf(top, route);
        if (!route.IsModifiable || !top.IsModifiable) throw new InvalidOperationException("The route cannot be edited.");
        var items = route.ComponentDefinition.Occurrences.Cast<ComponentOccurrence>().Where(o => Replaceable.Contains(Kind(o))).ToArray();
        report.Total = items.Length;
        var targets = new List<Target>();
        foreach (var item in items)
        {
            try { targets.Add(Describe(top, route, owner, item)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { report.Kept.Add($"{item.Name}: {ex.Message}"); }
        }
        report.Match = clock.Elapsed;

        // Each different size is created once and shared by every fitting that needs it.
        clock.Restart();
        var families = new Dictionary<string, ContentFamily>();
        // Gaskets come last, because they take the pressure class of their flange.
        foreach (string kind in Replaceable)
        foreach (var group in targets.Where(t => t.Want.Type == kind).GroupBy(t => (t.Want with { Rating = RatingOf(t, targets) }).Key).Select(g => g.ToArray()).ToArray())
        {
            var want = group[0].Want with { Rating = RatingOf(group[0], targets) };
            var choices = Matcher.Rank(library, want, spec);
            var waiting = group.ToList();
            string? problem = choices.Length == 0 ? $"{spec.Name} has no saved size for " + want : null;
            foreach (var choice in Choices(choices, kind))
            {
                if (waiting.Count == 0) break;
                yield return $"Preparing Content Center parts\n\n{want}";
                CatalogMember member;
                try { member = CenterPicker.Retrieve(app, choice.Family.Id, choice.Row, families); report.Created++; }
                catch (Exception ex) when (ex is not OutOfMemoryException) { problem ??= ex.Message; continue; }
                bool used = false, shape = false;
                foreach (var target in waiting.ToArray())
                {
                    var swap = kind == "Gasket" ? FitGasket(target, member, targets, out shape) : Swap.Find(target.Ends, member.Ports, out shape);
                    if (swap == null) { if (shape) problem = kind == "Gasket" ? "the Content Center gasket has another thickness, and neither flange can move" : "the Content Center part has another length, and there is no pipe next to it that can be adjusted"; continue; }
                    (target.Member, target.Swap, target.Rating) = (member, swap, Rules.Rating(choice.Family.Name));
                    waiting.Remove(target);
                    used = true;
                }
                if (!shape && !used) problem ??= kind is "Flange" or "Gasket" ? "no saved part has ends that fit here" : "the Content Center parts with this OD have another shape";
                if (used && kind is "Flange" or "Gasket") report.Notes.Add($"{want}: used {choice.Family.Name}. Check the pressure class.");
                if (used && kind != "Flange" && choice.Wall is double wall && Math.Abs(wall - want.Wall) > .15)
                    report.Notes.Add($"{want}: wall {wall:0.##} mm instead of {want.Wall:0.##} mm");
            }
            foreach (var target in waiting) report.Kept.Add($"{target.Name}: {problem}");
        }
        report.Create = clock.Elapsed;

        var ready = targets.Where(t => t.Swap != null).ToList();
        if (ready.Count == 0) yield break;
        yield return $"Replacing {ready.Count} fittings together";
        clock.Restart();
        string? failed = null;
        // A pipe between two longer fittings can become too short for both.
        for (string? tight; (tight = Tight(route, ready, out var last)) != null;)
        {
            ready.Remove(last!);
            report.Kept.Add($"{last!.Name}: {tight}");
            // Its gasket was placed for the moved flange.
            foreach (var gasket in ready.Where(t => t.Partner == last).ToArray())
            {
                ready.Remove(gasket);
                report.Kept.Add($"{gasket.Name}: its flange stays fabricated");
            }
        }
        if (ready.Count > 0)
        {
            try { Exchange(top, route, owner, ready, report); report.Replaced = ready.Count; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { failed = ex.Message; Trace.WriteLine(ex); }
        }
        // One awkward fitting must not keep the others from being replaced.
        if (failed != null && ready.Count == 1) report.Kept.Add($"{ready[0].Name}: {failed}");
        else if (failed != null)
            foreach (var old in ready)
            {
                if (clock.Elapsed.TotalSeconds > 60) { report.Kept.Add($"{old.Name}: not tried, because replacing took more than a minute"); continue; }
                yield return $"Replacing fittings one at a time\n\n{old.Name}";
                try
                {
                    var now = Describe(top, route, owner, old.Item);
                    now.Member = old.Member;
                    now.Swap = Swap.Find(now.Ends, old.Member!.Ports, out _) ?? throw new InvalidOperationException("no pipe next to it can be adjusted");
                    var one = new List<Target> { now };
                    if (Tight(route, one, out _) is string tight) throw new InvalidOperationException(tight);
                    Exchange(top, route, owner, one, report);
                    report.Replaced++;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { report.Kept.Add($"{old.Name}: {ex.Message}"); Trace.WriteLine(ex); }
            }
        report.Exchange = clock.Elapsed;
    }

    private Target Describe(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence? owner, ComponentOccurrence item)
    {
        string kind = Kind(item);
        if (OpenEnds.Outer(OpenEnds.Measure(item)).Length != (kind == "Tee" ? 3 : 2)) throw new InvalidOperationException("its ends could not be read");
        var target = Inspect(top, route, owner, item);
        target.Want = WantOf(kind, target.Rings, (PartComponentDefinition)item.Definition, RouteInfo.Read(item, "Standard"));
        // A gasket has the size of the pipe behind its flange.
        if (kind == "Gasket") target.Want = target.Want with { OD = PipeBehind(route, target), OD2 = 0 };
        return target;
    }

    private static IEnumerable<Candidate> Choices(Candidate[] ranked, string kind)
    {
        if (kind is not ("Flange" or "Gasket")) return ranked.Take(4).Concat(ranked.Skip(4).GroupBy(c => c.Family.Id).Select(g => g.First()).Take(3));
        // Many flanges share a pipe size. Trying several sizes of one family would only repeat the same answer.
        return ranked.GroupBy(c => c.Family.Id).SelectMany(g => g.Take(2)).Take(8);
    }

    private static string Beside(Link link, Target t) => (link.Up.Part == t.Name ? link.Down : link.Up).Part;

    private static string RatingOf(Target gasket, List<Target> targets) => gasket.Want.Type != "Gasket" ? "" : gasket.Links.OfType<Link>()
        .Select(l => targets.FirstOrDefault(t => t.Name == Beside(l, gasket))?.Rating ?? "").FirstOrDefault(r => r.Length > 0) ?? "";

    private double PipeBehind(AssemblyDocument route, Target gasket)
    {
        foreach (var link in gasket.Links.OfType<Link>())
        {
            var part = route.ComponentDefinition.Occurrences.ItemByName[Beside(link, gasket)];
            if (Kind(part) == "Flange" && part.Definition is PartComponentDefinition flange) return (double)flange.Parameters["PipeOD"].Value * 10;
            if (Kind(part) != "Content") continue;
            var face = (link.Up.Part == gasket.Name ? link.Down : link.Up).End;
            // The pipe end of a Content Center flange points the other way and is the smallest of its ends.
            var pipe = OpenEnds.Outer(OpenEnds.Measure(part)).Where(r => !r.Bolted && !Same(r.Center, face.Center)).OrderBy(r => r.OD).FirstOrDefault();
            if (pipe != null) return pipe.OD * 10;
        }
        throw new InvalidOperationException("no flange of this route is next to it");
    }

    // A gasket of another thickness moves the flange on one side. The pipe behind that flange takes up the difference.
    private static Swap? FitGasket(Target gasket, CatalogMember member, List<Target> targets, out bool shape)
    {
        if (Swap.Find(gasket.Ends, member.Ports, out shape) is Swap same) return same;
        if (!shape) return null;
        for (int side = 1; side >= 0; side--)
        {
            if (gasket.Links[side] is not Link link || targets.FirstOrDefault(t => t.Name == Beside(link, gasket)) is not { Want.Type: "Flange", Swap: not null, Anchor: null } flange) continue;
            int face = Array.FindIndex(flange.Links, l => l?.Name == link.Name);
            if (face < 0 || !flange.Ends[1 - face].Free || targets.Any(t => t.Partner == flange)) continue;
            if (Swap.Push(gasket.Ends, side, member.Ports, flange.Ends, face, flange.Member!.Ports) is not var (ends, closed, pushed, moved)) continue;
            (flange.Ends, flange.Swap, gasket.Ends, gasket.Partner) = (pushed, moved, ends, flange);
            return closed;
        }
        return null;
    }

    // The ends of a fitting with everything that is connected to them. The inlet comes first.
    private Target Inspect(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence? owner, ComponentOccurrence item)
    {
        var rings = OpenEnds.Outer(OpenEnds.Measure(item));
        var all = item.Constraints.Cast<AssemblyConstraint>().ToArray();
        if (all.Any(c => c.Suppressed || Unsolved(c) || c is not (InsertConstraint or AngleConstraint))) throw new InvalidOperationException("it has other or broken constraints");
        var target = new Target { Item = item, Name = item.Name, Turns = all.OfType<AngleConstraint>().ToArray() };

        // The inlet comes first, so that the measuring order does not depend on the part.
        var links = new List<(Link Link, XYZ Center, bool Incoming)>();
        foreach (var joint in all.OfType<InsertConstraint>())
        {
            Side Read(object edge, ComponentOccurrence part) => new(part.Name, edge, Connection.Read(edge, true));
            var link = new Link(joint, joint.Name, Read(joint.EntityOne, joint.AffectedOccurrenceOne), Read(joint.EntityTwo, joint.AffectedOccurrenceTwo), joint.LockRotation);
            if (!joint.AxesOpposed || Math.Abs((double)joint.Distance.Value) > 1e-5 || !link.Up.End.CanCreate || !link.Down.End.CanCreate) throw new InvalidOperationException("one of its joints is not face to face");
            bool incoming = link.Down.Part == item.Name;
            links.Add((link, (incoming ? link.Down : link.Up).End.Center, incoming));
        }
        if (target.Turns.Length != links.Count(l => !l.Link.Locked)) throw new InvalidOperationException("it has other constraints");

        if (owner != null)
        {
            int outside = owner.Constraints.Cast<AssemblyConstraint>().Count(c => On(c.EntityOne, item) || On(c.EntityTwo, item) ||
                (c is AngleConstraint { SolutionType: AngleConstraintSolutionTypeEnum.kReferenceVectorSolution } a && On(a.ReferenceVectorEntity, item)));
            if (outside > 0)
            {
                target.Anchor = FindAnchor(owner, item);
                if (target.Anchor == null || outside != 2) throw new InvalidOperationException("something in the main assembly is attached to it");
            }
        }
        XYZ? anchored = null;
        if (target.Anchor != null)
        {
            var inverse = owner!.Transformation.Copy();
            inverse.Invert();
            anchored = Move(Connection.Read(target.Anchor.Insert.EntityTwo, true).Center, inverse);
        }
        (Link Link, XYZ Center, bool Incoming)? At(Ring r) => links.Where(l => Same(l.Center, r.Center)).Select(l => ((Link, XYZ, bool)?)l).FirstOrDefault();
        rings = rings.OrderBy(r => anchored is XYZ p && Same(p, r.Center) || At(r)?.Incoming == true ? 0 : 1).ToArray();
        if (links.Any(l => !rings.Any(r => Same(r.Center, l.Center)))) throw new InvalidOperationException("one of its joints is not at an end");
        target.Links = rings.Select(r => At(r)?.Link).ToArray();
        // A first part without an anchor may still touch something, so its unused ends stay where they are.
        bool known = links.Any(l => l.Incoming) || target.Anchor != null;
        target.Ends = rings.Select((r, i) =>
        {
            var link = target.Links[i];
            bool free = link == null ? known && !(anchored is XYZ p && Same(p, r.Center)) && !Touches(top, owner, item, r) : PipeBeside(route, link, item) != null;
            // The face of a flange is its larger end. Both ends of a gasket are faces.
            string kind = Kind(item);
            return new FitEnd(r.Center, r.Normal, r.OD, free, kind == "Gasket" || kind == "Flange" && r.OD >= rings.Max(x => x.OD) - 1e-6);
        }).ToArray();
        target.Rings = rings;
        return target;
    }

    // A route can end at another component without a joint. That end must stay there, so the pipe before the fitting takes up another length.
    private bool Touches(AssemblyDocument top, ComponentOccurrence? owner, ComponentOccurrence item, Ring end)
    {
        XYZ center = end.Center, ahead = end.Center + end.Normal;
        if (owner != null) (center, ahead) = (Move(center, owner.Transformation), Move(ahead, owner.Transformation));
        foreach (ComponentOccurrence part in top.ComponentDefinition.Occurrences.AllLeafOccurrences)
            try
            {
                if (part.Name == item.Name && part.ParentOccurrence?.Name == owner?.Name) continue;
                if (OpenEnds.Meets(part, center, ahead - center)) return true;
            }
            catch (System.Runtime.InteropServices.COMException ex) { Trace.WriteLine(ex.Message); }
        return false;
    }

    // The pipe at the other side of a joint, when its length can be changed.
    private Pipe? PipeBeside(AssemblyDocument route, Link link, ComponentOccurrence item)
    {
        var part = route.ComponentDefinition.Occurrences.ItemByName[(link.Up.Part == item.Name ? link.Down : link.Up).Part];
        if (Kind(part) != "Straight") return null;
        try { CheckPipe(route, part); }
        catch (InvalidOperationException) { return null; }
        return PipeOf(part, OpenEnds.Measure(part), new List<XYZ>());
    }

    private static Want WantOf(string kind, Ring[] rings, PartComponentDefinition def, string standard)
    {
        double Mm(string name) => (double)def.Parameters[name].Value * 10;
        double wall = (rings[0].OD - rings[0].ID) * 5;
        var byOD = rings.OrderByDescending(r => r.OD).ToArray();
        double od = byOD[0].OD * 10, od2 = byOD[^1].OD * 10, angle = 0;
        bool eccentric = false;
        double[][] sizes;
        if (kind == "Elbow")
        {
            double radians = Math.Acos(Math.Clamp(-rings[0].Normal.Dot(rings[1].Normal), -1, 1)), radius = Mm("BendRadius");
            double straight = def.Parameters.Cast<Parameter>().Any(p => p.Name == "ElbowStraight") ? Mm("ElbowStraight") : 0;
            angle = radians * 180 / Math.PI;
            sizes = new[] { angle < 179 ? new[] { radius, radius * Math.Tan(radians / 2) + straight } : new[] { radius, 2 * radius } };
        }
        else if (kind == "Flange")
        {
            od = od2 = Mm("PipeOD");
            sizes = new[] { new[] { Mm("FlangeOD") }, new[] { Math.Abs((rings[1].Center - rings[0].Center).Dot(rings[0].Normal)) * 10 } };
        }
        else if (kind == "Gasket")
        {
            sizes = new[] { new[] { rings[0].OD * 10 }, new[] { rings[0].ID * 10 }, new[] { Math.Abs((rings[1].Center - rings[0].Center).Dot(rings[0].Normal)) * 10 } };
        }
        else if (kind == "Reducer")
        {
            var delta = rings[1].Center - rings[0].Center;
            double length = Math.Abs(delta.Dot(rings[0].Normal));
            eccentric = (delta + rings[0].Normal * length).Length > 1e-3;
            sizes = new[] { new[] { length * 10 } };
        }
        else
        {
            double run = Mm("TeeLength"), height = Mm("BranchHeight");
            // The branch is the end that points across the other two.
            var branch = rings.Single(r => rings.All(s => s == r || Math.Abs(s.Normal.Dot(r.Normal)) < 1e-3));
            od = rings.First(r => r != branch).OD * 10;
            od2 = branch.OD * 10;
            sizes = new[] { new[] { run, run / 2 }, new[] { height } };
        }
        // Parts from before version 2.2 do not name their standard. Their dimensions in the table do.
        var standards = standard.Length > 0 ? new[] { standard } : kind is "Flange" or "Gasket" ? Array.Empty<string>() : Table.StandardsOf(kind, od, od2, angle, sizes[0][0]);
        return new Want(kind, od, od2, wall, angle, eccentric, standards, sizes);
    }

    private Dictionary<string, PipeChange> Pipes(AssemblyDocument route, IEnumerable<Target> targets)
    {
        var pipes = new Dictionary<string, PipeChange>();
        foreach (var t in targets)
            for (int i = 0; i < t.Links.Length; i++)
            {
                if (t.Links[i] is not Link link || Math.Abs(t.Swap!.Shift[i]) < 1e-6) continue;
                bool incoming = link.Down.Part == t.Name;
                var part = (incoming ? link.Up : link.Down).Part;
                if (!pipes.TryGetValue(part, out var change))
                    pipes.Add(part, change = new PipeChange { Pipe = PipeBeside(route, link, t.Item) ?? throw new InvalidOperationException("The pipe next to " + t.Name + " cannot be adjusted.") });
                // The pipe gives way to a longer fitting and grows towards a shorter one.
                if (Same((incoming ? link.Up : link.Down).End.Center, change.Pipe.Start)) change.Start = t.Swap.Shift[i];
                else change.End = t.Swap.Shift[i];
                change.Users.Add(t);
            }
        return pipes;
    }

    private string? Tight(AssemblyDocument route, List<Target> targets, out Target? last)
    {
        last = null;
        var pipe = Pipes(route, targets).Values.FirstOrDefault(p => p.Length < .1);
        if (pipe == null) return null;
        last = pipe.Users.OrderByDescending(t => t.Swap!.Shift.Max()).First();
        return "the pipe next to it is too short for the longer Content Center part";
    }

    // Exchanges all parts in one transaction and updates the assemblies at the end.
    private void Exchange(AssemblyDocument top, AssemblyDocument route, ComponentOccurrence? owner, List<Target> targets, Report report)
    {
        var changed = new List<PartDocument>();
        var def = route.ComponentDefinition;
        var main = top.ComponentDefinition;
        var anchored = targets.SingleOrDefault(t => t.Anchor != null);
        var pipes = Pipes(route, targets);
        var links = targets.SelectMany(t => t.Links).OfType<Link>().GroupBy(l => l.Name).Select(g => g.First()).ToArray();
        var turns = targets.SelectMany(t => t.Turns).GroupBy(t => t.Name).Select(g => g.First()).ToArray();
        var parts = def.Occurrences.Cast<ComponentOccurrence>().ToArray();
        // Expected origin of every part. Only the replaced fittings and the start of a changed pipe move.
        var origins = parts.Select(p => Move(default, p.Transformation)).ToArray();
        var names = parts.Select(p => p.Name).ToArray();
        int constraints = def.Constraints.Count, attachments = owner?.Constraints.Count ?? 0;
        var pierced = new List<ComponentOccurrence>();
        bool drawing = app.ScreenUpdating, opposed = anchored?.Anchor!.Insert.AxesOpposed ?? true;
        app.ScreenUpdating = false;
        var tx = app.TransactionManager.StartTransaction(anchored != null ? (_Document)top : (_Document)route, "Replace fittings");
        try
        {
            if (anchored != null) { anchored.Anchor!.Turn.Delete(); anchored.Anchor.Insert.Delete(); }
            foreach (var turn in turns) turn.Delete();
            foreach (var link in links) link.Joint.Delete();

            foreach (var (name, change) in pipes)
            {
                int i = Array.IndexOf(names, name);
                var part = CheckPipe(route, parts[i]);
                if (SeatsOn(route, parts[i]).Length > 0) { Holes.Close(app, parts[i]); pierced.Add(parts[i]); }
                ((PartComponentDefinition)parts[i].Definition).Parameters["StraightLength"].Value = change.Length;
                if (!part.Update2(false)) throw new InvalidOperationException("A pipe could not be adjusted.");
                changed.Add(part);
                // The ends of the pipe move, but the olets on it stay where they are.
                foreach (var seat in SeatsOn(route, parts[i]))
                {
                    double at = seat.Distance - change.Start;
                    if (at < seat.Radius - 1e-6 || at + seat.Radius > change.Length + 1e-6) throw new InvalidOperationException($"{seat.Item.Name} is too close to the end of its pipe.");
                    if (Math.Abs(change.Start) >= 1e-6) seat.Move(at);
                }
                if (Math.Abs(change.Start) < 1e-6) continue;
                origins[i] += change.Pipe.Direction * change.Start;
                var pose = parts[i].Transformation;
                pose.SetTranslation(app.TransientGeometry.CreateVector(origins[i].X, origins[i].Y, origins[i].Z), false);
                bool fixedPart = parts[i].Grounded;
                parts[i].Grounded = false;
                parts[i].Transformation = pose;
                parts[i].Grounded = fixedPart;
            }
            foreach (var t in targets)
            {
                t.Member!.VerifyFile();
                bool fixedPart = t.Item.Grounded;
                t.Item.Replace2(t.Member.FileName, false, false, false);
                if (!string.Equals(((Document)t.Item.Definition.Document).FullFileName, t.Member.FileName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Inventor loaded another file.");
                t.Item.Grounded = false;
                t.Item.Transformation = Pose(t.Swap!);
                t.Item.Grounded = fixedPart;
                RouteInfo.Mark(t.Item, "Content", t.Member);
                origins[Array.IndexOf(names, t.Name)] = t.Swap!.At(default);
            }
            if (!route.Update2(false)) throw new InvalidOperationException("The route did not update.");
            foreach (var pipe in pierced) Holes.Sync(app, route, pipe);

            // New edges on replaced fittings and adjusted pipes. Everything else keeps its edge.
            object Edge(Link link, Side side)
            {
                var t = targets.FirstOrDefault(t => t.Name == side.Part);
                if (t != null)
                {
                    int i = Array.FindIndex(t.Links, l => l?.Name == link.Name);
                    return RouteBuilder.RimAt(t.Item, t.Swap!.At(t.Swap.Ports[i].Center), t.Swap.Ports[i].OD, t.Ends[i].Normal);
                }
                if (!pipes.TryGetValue(side.Part, out var change)) return side.Edge;
                bool start = Same(side.End.Center, change.Pipe.Start);
                return RouteBuilder.RimAt(parts[Array.IndexOf(names, side.Part)], side.End.Center + change.Pipe.Direction * (start ? change.Start : -change.End), side.End.OD!.Value, side.End.Direction);
            }
            foreach (var link in links)
            {
                object up = Edge(link, link.Up), down = Edge(link, link.Down);
                def.Constraints.AddInsertConstraint2(up, down, true, 0d, link.Locked);
                if (!link.Locked) RouteBuilder.OrientFitting(def, ((EdgeProxy)up).ContainingOccurrence, parts[Array.IndexOf(names, link.Down.Part)], 0, (Edge)down);
            }
            if (anchored != null)
            {
                var anchor = anchored.Anchor!;
                var rim = RouteBuilder.RimAt(anchored.Item, anchored.Ends[0].Center, anchored.Swap!.Ports[0].OD, anchored.Ends[0].Normal);
                anchor.Owner.CreateGeometryProxy(rim, out object proxy);
                main.Constraints.AddInsertConstraint(anchor.Source, proxy, opposed, 0);
                RouteBuilder.OrientFitting(main, anchor.Source.ContainingOccurrence, anchor.Owner, 0, (Edge)proxy);
            }
            if (!route.Update2(false) || (top != route && !top.Update2(false))) throw new InvalidOperationException("The route did not update.");
            if (def.Constraints.Count != constraints || (owner?.Constraints.Count ?? 0) != attachments || def.Constraints.Cast<AssemblyConstraint>().Any(Unsolved) ||
                (owner != null && owner.Constraints.Cast<AssemblyConstraint>().Any(Unsolved)))
                throw new InvalidOperationException("The joints could not be restored.");
            for (int i = 0; i < parts.Length; i++)
                if ((Move(default, parts[i].Transformation) - origins[i]).Length > 1e-4) throw new InvalidOperationException("Another part of the route moved.");
            tx.End();
            report.Adjusted.AddRange(changed);
        }
        catch { tx.Abort(); throw; }
        finally { app.ScreenUpdating = drawing; }
    }

    private Matrix Pose(Swap swap)
    {
        var tg = app.TransientGeometry;
        Vector Axis(double x, double y, double z) { var v = swap.Rotate(new XYZ(x, y, z)); return tg.CreateVector(v.X, v.Y, v.Z); }
        var origin = swap.At(default);
        var pose = tg.CreateMatrix();
        pose.SetCoordinateSystem(tg.CreatePoint(origin.X, origin.Y, origin.Z), Axis(1, 0, 0), Axis(0, 1, 0), Axis(0, 0, 1));
        return pose;
    }
}
