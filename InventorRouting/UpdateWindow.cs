using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Routing;

// Asks what to save before Content Center is read.
internal sealed class UpdateOptions : Form
{
    private readonly CheckBox other = new() { Text = "Also list other parts, such as valves, caps, couplings and nipples", AutoSize = true, Margin = new Padding(3, 12, 3, 3), UseMnemonic = false };
    internal bool Others => other.Checked;

    internal UpdateOptions(bool others)
    {
        Text = "Update Content Center";
        Font = new Font("Segoe UI", 10);
        ClientSize = new System.Drawing.Size(560, 270);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Label Note(string text) => new() { Text = text, AutoSize = true, MaximumSize = new System.Drawing.Size(525, 0), UseMnemonic = false };
        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14, 12, 14, 4) };
        body.Controls.AddRange(new Control[]
        {
            Note("Saves every elbow, tee, reducer, flange and gasket of all standards in your Content Center, with all sizes. The first time can take long. Later updates read only what changed."),
            other,
            Note("Other parts are kept in a separate list in Routing Library. Add the ones you need there. They never replace a fitting.")
        });
        var update = new Button { Text = "Update", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        actions.Controls.AddRange(new Control[] { cancel, update });
        Controls.Add(body);
        Controls.Add(actions);
        AcceptButton = update;
        CancelButton = cancel;
        other.Checked = others;
    }
}

// Inventor objects stay on the main thread. Short work slices keep the window and Cancel responsive.
internal sealed class UpdateWindow : Form
{
    private readonly Timer timer = new() { Interval = 15 };
    private readonly IEnumerator<string> work;
    private readonly Label status = new() { Dock = DockStyle.Fill, Padding = new Padding(16), UseMnemonic = false, AutoEllipsis = true };
    private bool busy, cancel, done;
    internal Exception? Error { get; private set; }

    internal UpdateWindow(IEnumerable<string> steps, string title = "Update Content Center")
    {
        Text = title;
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new System.Drawing.Size(560, 190);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        var stop = new Button { Text = "Cancel", Dock = DockStyle.Bottom, Height = 36 };
        Controls.Add(status);
        Controls.Add(stop);
        CancelButton = stop;
        work = steps.GetEnumerator();
        stop.Click += (_, _) => Close();
        FormClosing += (_, e) => { if (done) return; cancel = true; if (busy) e.Cancel = true; };
        Shown += (_, _) => timer.Start();
        timer.Tick += (_, _) => Work();
    }

    private void Work()
    {
        if (busy) return;
        busy = true;
        try
        {
            var time = Stopwatch.StartNew();
            while (!cancel && !done && time.ElapsedMilliseconds < 70)
                if (work.MoveNext()) status.Text = work.Current; else done = true;
        }
        catch (Exception ex) { Error = ex; cancel = true; }
        finally { busy = false; }
        if (!done && !cancel) return;
        timer.Stop();
        DialogResult = done ? DialogResult.OK : DialogResult.Cancel;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); work.Dispose(); }
        base.Dispose(disposing);
    }
}
