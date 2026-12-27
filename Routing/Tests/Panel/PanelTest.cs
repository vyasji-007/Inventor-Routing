using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Linq;

// Exercise the actual release form without launching Inventor or touching a CAD document.
internal static class PanelTest
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void TestStore(Assembly assembly)
    {
        const BindingFlags methods=BindingFlags.NonPublic|BindingFlags.Static;
        var store=assembly.GetType("Routing.Store",true)!;
        var read=store.GetMethod("Read",methods)!.MakeGenericMethod(typeof(string[]));
        var write=store.GetMethod("Write",methods)!.MakeGenericMethod(typeof(string[]));
        string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            string[]? Load()=>(string[]?)read.Invoke(null,new object[]{path});
            if(Load()!=null)throw new Exception("Unexpected index");
            foreach(string name in new[]{"DIN 11852","Company Ü"})
            {
                write.Invoke(null,new object[]{path,new[]{name}});
                System.IO.File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-30));
                if(Load()?.Single()!=name)throw new Exception("Persistent index lost or expired");
            }
            System.IO.File.WriteAllText(path,"{broken");
            if(Load()!=null)throw new Exception("Corrupt index accepted");
        }
        finally{System.IO.File.Delete(path);}
        var family=assembly.GetType("Routing.FamilyEntry",true)!;
        bool Hygiene(string text)
        {
            var entry=Activator.CreateInstance(family,"Elbows","Company","",text,"Elbow","id");
            return (bool)family.GetProperty("Hygienic",Private)!.GetValue(entry)!;
        }
        if(!Hygiene("DIN EN 10357-A") || !Hygiene("DIN 11852") || !Hygiene("ASME BPE") ||
            Hygiene("DIN 2605") || Hygiene("Model 10357"))throw new Exception("Hygienic filter");
        Console.WriteLine("PASS persistent index, refresh, corruption recovery and hygienic filters.");
    }

    [STAThread]
    static void Main()
    {
        var assembly = Assembly.Load("InventorRouting");
        TestStore(assembly);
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
                if (state=="Next" || state=="Finish")
                {
                    foreach(var option in new[]{"Straight","Reducer","Elbow","Tee","Flange","Undo"}) Find(option);
                    if(controls.Any(c=>c.Text=="Content Center" || c.Text=="Custom component…") ||
                       controls.OfType<Button>().Any(b=>controls.OfType<Button>().Any(a=>a!=b && a.Bounds.IntersectsWith(b.Bounds))))
                        throw new Exception("Overlapping or outdated choices");
                }
                if (state == "Finish" && !Find("Finish parts…").Enabled) throw new Exception("Sources disabled");
            }
            if (state == "Finish") { Find("Finish").PerformClick(); if (!finished) throw new Exception("Finish not raised"); }
            else { Find("Cancel").PerformClick(); if (!window.IsDisposed || finished) throw new Exception("Cancel invoked Finish"); }
        }
        Console.WriteLine("PASS seven panel states, two widths, Cancel, Finish, fx and source controls.");
    }
}
