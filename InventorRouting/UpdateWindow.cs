using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Routing;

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
