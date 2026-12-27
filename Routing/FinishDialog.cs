using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Button = System.Windows.Forms.Button;
using Label = System.Windows.Forms.Label;

namespace Routing;

// A modal timer keeps COM on Inventor's STA. Never yield while changing constraints.
internal sealed class FinishDialog : Form
{
    private readonly Label detail = new() { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, Padding = new Padding(12) };
    private readonly Timer timer = new() { Interval = 15 };
    private readonly IEnumerator<string> work;
    private readonly List<string> warnings = new();
    internal readonly List<(string Name, string Reason)> Failures = new();
    private void Report(string name, string reason)
    {
        Failures.Add((name, reason));
        warnings.Add(name + " — " + reason);
    }
    private bool busy, cancelled, done;
    internal int Changed { get; private set; }
    internal string Notice => cancelled ? "Cancelled. Completed placements and replacements are kept." :
        warnings.Count == 0 ? "" : $"Kept {warnings.Count} fabricated fitting(s). " + warnings[0];

    internal FinishDialog(RouteRun run, ContentCatalog catalog, FinishSources sources)
    {
        Text = "Routing — Finish"; Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(486, 143); MinimumSize = new Size(400, 180);
        var cancel = new Button { Text = "Cancel", Dock = DockStyle.Bottom, Height = 38 };
        Controls.Add(detail); Controls.Add(cancel); CancelButton = cancel;
        cancel.Click += (_, _) => { cancelled = true; Close(); };
        FormClosing += (_, e) => { if (!done) cancelled = true; if (busy) e.Cancel = true; };
        work = Process(run, catalog, sources).GetEnumerator();
        timer.Tick += (_, _) => Step();
        Shown += (_, _) => timer.Start();
    }
    internal static void Warn(IWin32Window owner, string notice)
    {
        var area = Screen.FromHandle(owner.Handle).WorkingArea;
        var form = new Form
        {
            Text = "Routing",
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedToolWindow,
            ClientSize = new Size(445, 105),
            BackColor = Color.FromArgb(255, 237, 190),
            StartPosition = FormStartPosition.Manual
        };
        form.Location = new Point(area.Right - form.Width - 18, area.Bottom - form.Height - 18);
        form.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            AutoEllipsis = true,
            UseMnemonic = false,
            Text = notice,
            Font = new Font("Segoe UI", 10),
            ForeColor = Color.FromArgb(97, 55, 0)
        });
        var expiry = new Timer { Interval = 8000 };
        expiry.Tick += (_, _) => form.Close();
        form.Disposed += (_, _) => expiry.Dispose();
        try { form.Show(owner); expiry.Start(); }
        catch { form.Dispose(); throw; }
    }

    private void Step()
    {
        if (busy) return;
        busy = true;
        try
        {
            var clock = Stopwatch.StartNew();
            while (!cancelled && clock.ElapsedMilliseconds < 30)
            {
                if (!work.MoveNext()) { done = true; break; }
                detail.Text = work.Current;
            }
        }
        catch (Exception ex) { warnings.Add(ex.Message); done = true; }
        finally { busy = false; }
        if (cancelled || done) { timer.Stop(); Close(); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); work.Dispose(); }
        base.Dispose(disposing);
    }

    private IEnumerable<string> Process(RouteRun run, ContentCatalog catalog, FinishSources sources)
    {
        var cache = new Dictionary<((string, string, string), string), List<CatalogMember>>();
        foreach (var request in run.Pending)
        {
            if (cancelled) yield break;
            yield return "Checking " + request.Name;
            Replacement target;
            try { target = run.Resolve(request); }
            catch (Exception ex) { Report(request.Name, ex.Message); continue; }
            var key = (target.Standard, target.Kind + "/" + string.Join("/", target.Ports.Select(p => Math.Round(p.OD, 6)).OrderBy(d => d)));
            if (!cache.TryGetValue(key, out var list) ||
                (target.Standard.Family.Length > 0 && list.Count == 1 && Fit.Find(list[0].Ports, target.Ports, true) == null))
            {
                list = new List<CatalogMember>();
                using var search = sources.Search(catalog, target, list.Add).GetEnumerator();
                bool failed = false;
                while (!cancelled)
                {
                    try { if (!search.MoveNext()) break; }
                    catch (Exception ex)
                    {
                        string ends = string.Join(" / ", target.Ports.Select(p => $"OD {p.OD * 10:0.###}, ID {p.ID * 10:0.###} mm"));
                        Report(target.Name, $"Search incomplete for {ends}. {ex.Message}");
                        failed = true;
                        break;
                    }
                    yield return search.Current;
                }
                if (failed) continue;
                if (target.Standard.Family.Length == 0 || list.Count == 1) cache[key] = list;
            }
            if (cancelled) yield break;
            try
            {
                var matches = list.Select(m => (Part: m, Map: Fit.Find(m.Ports, target.Ports, true))).Where(p => p.Map != null).ToArray();
                if (!FinishPolicy.Allow(true, cancelled, matches.Length, true))
                {
                    Report(target.Name, matches.Length == 0
                        ? DescribeMismatch(target, list)
                        : "Multiple compatible members. Choose a member in Finish parts.");
                    continue;
                }
                run.Substitute(target, matches[0].Part, matches[0].Map!);
                Changed++;
            }
            catch (Exception ex) { Report(target.Name, ex.Message); }
        }
    }

    private static string DescribeMismatch(Replacement target, List<CatalogMember> members)
    {
        string ends = string.Join(" / ", target.Ports.Select(p => $"OD {p.OD * 10:0.###}, ID {p.ID * 10:0.###} mm"));
        if (members.Count == 0) return $"No library member found for {ends}. Check the active standard and family.";
        bool od = members.Any(m => target.Ports.All(p => m.Ports.Any(q => q.FitsOD(p.OD))));
        bool bore = members.Any(m => target.Ports.All(p => m.Ports.Any(q =>
            q.FitsOD(p.OD) && Math.Abs(q.ID - p.ID) <= 1e-5)));
        return !od ? $"Outside diameter mismatch. Required {ends}."
            : !bore ? $"Bore differs. Required {ends}. Port positions or directions may also differ."
            : $"Diameters match, but port positions, directions or fitting geometry differ. Required {ends}.";
    }
}
