using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Linq;

// Exercise the actual release form without launching Inventor or touching a CAD document.
internal static class PanelTest
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [STAThread]
    static void Main()
    {
        var assembly = Assembly.Load("InventorRouting");
        var panel = assembly.GetType("Routing.PreviewPanel", true)!;
        var step = panel.GetNestedType("Step", BindingFlags.NonPublic)!;
        var fxType = assembly.GetType("Routing.Expressions", true)!;
        var fx = Activator.CreateInstance(fxType, Private, null, new object?[] { null }, null)!;
        var eval = fxType.GetMethod("Try", Private)!;
        bool Parses(string text) => (bool)eval.Invoke(fx, new object[] { text, "mm", 0d })!;
        if (!Parses("= 12.5") || !Parses("2,5") || Parses("NaN") || Parses("Infinity") || Parses("1\n2") || Parses(""))
            throw new Exception("Unexpected numeric input handling");
        Console.WriteLine("PASS direct numeric input and invalid fx values.");
        foreach (string state in new[] { "Start", "Next", "Straight", "Bend", "Reducer", "Member", "Finish" })
        {
            using var window = (Form)Activator.CreateInstance(panel, Private, null, new[] { fx }, null)!;
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(10, 10);
            window.Show();
            bool finished = false;
            panel.GetEvent("FinishRequested", Private)!.GetAddMethod(true)!.Invoke(window, new object[] { (Action)(() => finished = true) });
            panel.GetProperty("Continuing", Private)!.SetValue(window, state == "Finish");
            if (state == "Member")
            {
                var type = assembly.GetType("Routing.CatalogMember", true)!;
                var member = Activator.CreateInstance(type, Private, null, new object[] { assembly.Location }, null)!;
                panel.GetMethod("DisplayMember", Private)!.Invoke(window, new[] { member });
                var classification = window.Controls.OfType<ComboBox>().Single(c => c.AccessibleName == "Replacement type");
                if (!classification.Visible || classification.SelectedIndex != 0) throw new Exception("Custom parts not protected by default");
                classification.SelectedItem = "Tee";
                if ((string?)panel.GetProperty("FittingType", Private)!.GetValue(window) != "Tee") throw new Exception("Tee selection failed");
            }
            else panel.GetMethod("ShowStep", Private)!.Invoke(window, new[] { Enum.Parse(step, state == "Finish" ? "Next" : state) });
            Button Find(string caption) => window.Controls.OfType<Button>().Single(b => b.Text == caption && b.Visible);
            foreach (int width in new[] { window.MinimumSize.Width, window.MinimumSize.Width + 130 })
            {
                window.Width = width;
                var cancel = Find("Cancel");
                var controls = window.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
                if (!window.ClientRectangle.Contains(cancel.Bounds) || !Find("fx").Enabled ||
                    controls.Any(c => c != cancel && c.Bounds.IntersectsWith(cancel.Bounds))) throw new Exception("Cancel clipped on " + state);
                if (state == "Finish" && !Find("Finish parts…").Enabled) throw new Exception("Sources disabled");
            }
            if (state == "Finish") { Find("Finish").PerformClick(); if (!finished) throw new Exception("Finish not raised"); }
            else { Find("Cancel").PerformClick(); if (!window.IsDisposed || finished) throw new Exception("Cancel invoked Finish"); }
        }
        Console.WriteLine("PASS seven panel states, two widths, Cancel, Finish, fx and source controls.");
    }
}
