using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Inventor;
using Label = System.Windows.Forms.Label;

namespace Routing;

internal sealed class FinishReview : Form
{
    private readonly HighlightSet highlights;
    private readonly List<(string Name, string Reason, object[] Edges)> entries;
    private readonly ListBox list = new() { Dock = DockStyle.Top, Height = 110 };
    private readonly Label reason = new() { Dock = DockStyle.Fill, Padding = new Padding(10) };

    internal FinishReview(AssemblyDocument document, List<(string Name, string Reason, object[] Edges)> entries)
    {
        this.entries = entries;
        highlights = document.CreateHighlightSet();
        Text = "Routing — Review fittings";
        Size = new Size(520, 290);
        MinimumSize = new Size(400, 240);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        var close = new Button { Text = "Close", Dock = DockStyle.Bottom };
        close.Click += (_, _) => Close();
        Controls.Add(reason);
        Controls.Add(list);
        Controls.Add(close);
        foreach (var entry in entries) list.Items.Add(entry.Name);
        list.SelectedIndexChanged += (_, _) => ShowSelection();
        FormClosed += (_, _) => highlights.Delete();
        if (list.Items.Count > 0) list.SelectedIndex = 0;
    }

    private void ShowSelection()
    {
        highlights.Clear();
        if (list.SelectedIndex < 0) return;
        var entry = entries[list.SelectedIndex];
        reason.Text = entry.Reason;
        foreach (var edge in entry.Edges)
        {
            try { highlights.AddItem(edge); }
            catch (System.Runtime.InteropServices.COMException ex)
            { reason.Text = entry.Reason + "\nEdge highlight unavailable. " + ex.Message; }
        }
    }
}
