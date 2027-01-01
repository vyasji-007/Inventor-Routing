using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Routing;

// Ports and roll of an existing tee or elbow, and the keyboard in a window without the Windows Forms message loop.
internal static class EditTest
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    private static bool Same(XYZ a, XYZ b) => (a - b).Length < 1e-6;

    internal static void Ports()
    {
        int count = 0;
        var directions = new[] { new XYZ(0, 0, 1), new XYZ(0, 0, -1), new XYZ(1, 0, 0), new XYZ(.3, -.5, .7).Unit() };
        Turnable Read(Segment s, int saved)
        {
            var ends = s.Ends.Select(e => (s.World(e.Center), s.Turn(e.Normal), e.OD)).ToArray();
            XYZ? first = saved == 0 ? null : s.Turn(s.Ends.Single(e => e.Number == 1).Normal);
            return Turnable.Read(ends, first, s.LocalX)!;
        }
        foreach (var d in directions)
        {
            var port = RouteTest.Port(50, 46, null, new XYZ(3, -2, 8), d);
            Segment Tee(int from, int to, double roll) => Segment.Tee(port, 120, 70, 50, null, null, from, to, roll);
            foreach (int from in new[] { 1, 2, 3 })
                foreach (double roll in new[] { 0d, 35, 90, 180, -120 })
                {
                    var old = Tee(from, from == 1 ? 2 : 1, roll);
                    var now = Read(old, 1);
                    Check(now.Ends[0].Number == from && now.Ends.Zip(old.Ends).All(p => p.First.Number == p.Second.Number), $"Port numbers from {from}");
                    Check(Math.Abs(Math.IEEERemainder(now.Roll - roll, 360)) < 1e-4, $"Roll {roll} from {from}: {now.Roll}");
                    Check(Read(old, 0).Ends[0].Number == (from == 3 ? 3 : 1), "Numbers without a saved port");
                    if (from == 3) Check(Read(old, 0).Ends.Zip(old.Ends).All(p => p.First.Number == p.Second.Number), "Branch numbers without a saved port");
                    foreach (int to in new[] { 1, 2, 3 })
                        foreach (double turn in new[] { 0d, 20, 200 })
                        {
                            // An edited tee stands exactly where a new tee with these ports would stand.
                            var want = Tee(to, to == 1 ? 2 : 1, turn);
                            var move = now.Turn(to, turn);
                            foreach (var end in want.Ends)
                            {
                                var mine = now.Ends.Single(e => e.Number == end.Number);
                                Check(Same(move.At(mine.Center), want.World(end.Center)) && Same(move.Rotate(mine.Normal), want.Turn(end.Normal)), $"Tee {from} to {to} at {turn}, port {end.Number}");
                                foreach (var was in now.Ends.Skip(1).Where(_ => end.Number != to))
                                {
                                    var follow = now.Follow(move, was.Number, end.Number);
                                    Check(Same(follow.At(was.Center), want.World(end.Center)) && Same(follow.Rotate(was.Normal), want.Turn(end.Normal)), "Following part");
                                    XYZ a = new(1, 2, 3), b = new(-4, 0, 1);
                                    Check(Math.Abs((follow.At(a) - follow.At(b)).Length - (a - b).Length) < 1e-9 && Same(follow.Rotate(a.Cross(b)), follow.Rotate(a).Cross(follow.Rotate(b))), "Mirrored or stretched");
                                }
                                count++;
                            }
                        }
                    // No change at all leaves everything in place.
                    var still = now.Turn(from, now.Roll);
                    Check(now.Ends.All(e => Same(still.At(e.Center), e.Center)) && (still.At(new XYZ(9, 9, 9)) - new XYZ(9, 9, 9)).Length < 1e-5, "Unchanged tee moved");
                }
            foreach (double angle in new[] { 45d, 90, 180 })
            {
                Segment Elbow(double roll) => Segment.Elbow(port, 75, angle, 5, null, roll);
                var bend = Read(Elbow(30), 0);
                var want = Elbow(110);
                Check(Math.Abs(bend.Roll - 30) < 1e-4, "Elbow roll " + bend.Roll);
                Check(Same(bend.Turn(1, 110).At(bend.Ends[1].Center), want.World(want.Ends[1].Center)), "Elbow turned");
            }
        }
        var pipe = new[] { (new XYZ(0, 0, 0), new XYZ(0, 0, -1), 5d), (new XYZ(0, 0, 9), new XYZ(0, 0, 1), 5d) };
        Check(Turnable.Read(pipe, null, new XYZ(1, 0, 0)) == null, "A straight part has no roll");
        Console.WriteLine($"Ports and roll: {count} tee ends stand where a new tee would.");
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr key, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

    // Like Inventor: the key goes straight to the window procedure of the focused control.
    private static void Press(Keys key, char character)
    {
        var target = GetFocus();
        SendMessage(target, 0x100, (IntPtr)(int)key, (IntPtr)1);
        SendMessage(target, 0x102, (IntPtr)character, (IntPtr)1);
        SendMessage(target, 0x101, (IntPtr)(int)key, (IntPtr)1);
    }

    internal static void Keyboard()
    {
        using var panel = new RoutePanel(new Expressions(null!)) { Location = default };
        panel.Show();
        panel.Activate();
        Segment? made = null;
        int created = 0;
        panel.CreateRequested += s => { made = s; created++; };
        string Focused() => Control.FromHandle(GetFocus()) is Control c ? c.AccessibleName ?? c.Text : "nothing";
        string[] Walk(int steps) => Enumerable.Range(0, steps).Select(_ => { Press(Keys.Tab, '\t'); return Focused(); }).ToArray();
        void Expect(string want, string when) => Check(Focused() == want, $"{when}: {Focused()} instead of {want}");

        var port = RouteTest.Port(50, 46);
        panel.Display(port, false);
        Expect("Confirm direction", "Start page");
        Press(Keys.Enter, '\r');
        Expect("Straight", "Enter on Confirm direction");
        Press(Keys.Enter, '\r');
        Expect("Length (mm)", "Enter on Straight");
        ((TextBox)Control.FromHandle(GetFocus())!).Text = "250";
        Press(Keys.Enter, '\r');
        Check(made is { Kind: Kind.Straight } && Math.Abs(made.Size - 25) < 1e-9 && created == 1, "Enter creates the Straight");
        Check(string.Join("|", Walk(3)) == "Pipe OD (mm)|Pipe ID (mm)|Create Straight", "Tab on Straight");
        Press(Keys.Enter, '\r');
        Check(created == 2, "Enter on Create");
        keybd_event(0x10, 0, 0, IntPtr.Zero);
        Application.DoEvents();
        bool shift = Control.ModifierKeys == Keys.Shift;
        if (shift) { Press(Keys.Tab, '\t'); Expect("Pipe ID (mm)", "Shift+Tab"); }
        keybd_event(0x10, 0, 2, IntPtr.Zero);
        Application.DoEvents();
        Check(shift, "Shift was not pressed");

        foreach (string kind in new[] { "Straight", "Elbow", "Reducer", "Tee", "Flange", "Gasket" })
        {
            panel.Display(port, true);
            RouteTest.Click(panel, kind);
            var shown = panel.Controls.Cast<Control>().Where(c => c.Visible && c.Enabled && c is not Label).ToArray();
            string start = Focused();
            var seen = Walk(shown.Length);
            Check(seen.Distinct().Count() == shown.Length && seen[^1] == start, $"{kind}: Tab reaches {seen.Distinct().Count()} of {shown.Length}");
            // Downward over the page, with the create button straight after the fields.
            var order = shown.OrderBy(c => c.TabIndex).ToArray();
            int create = Array.FindIndex(order, c => c.Text.StartsWith("Create"));
            // Create stays disabled while a page still needs a value.
            Check(create < 0 ? kind is "Reducer" or "Flange" or "Gasket" : Enumerable.Range(1, create).All(i => order[i].Bottom > order[i - 1].Top) && order.Skip(create + 1).All(c => c is Button), kind + " tab order");
        }
        panel.Display(port, true);
        RouteTest.Click(panel, "Elbow");
        created = 0;
        RouteTest.Find<Button>(panel, "45°").Focus();
        Press(Keys.Enter, '\r');
        Check(created == 0 && RouteTest.Find<TextBox>(panel, "Bend angle (°)").Text == "45", "Enter on 45° chooses it");
        Press(Keys.Enter, '\r');
        Check(created == 1 && made!.Kind == Kind.Elbow && Math.Abs(made.AngleRadians - Math.PI / 4) < 1e-9, "A second Enter creates the elbow");
        bool closed = false;
        panel.FormClosed += (_, _) => closed = true;
        Press(Keys.Escape, '\x1b');
        Check(closed, "Esc closes the window");
        Console.WriteLine("Keyboard: Enter, Tab, Shift+Tab and Esc work without the Windows Forms message loop.");
    }

    internal static void Dialog(string folder)
    {
        using var dialog = new RouteDialog(null!, "Edit Tee-004", 170 + 52 * 2 + 200);
        dialog.Measure("Run length (mm)", 120);
        dialog.Measure("Branch height (mm)", 70);
        var port = RouteTest.Port(50, 46);
        var tee = Segment.Tee(port, 120, 70, 50, null, null, 1, 2, 0);
        var ends = Turnable.Read(tee.Ends.Select(e => (tee.World(e.Center), tee.Turn(e.Normal), e.OD)).ToArray(), null, tee.LocalX)!;
        var (from, to) = dialog.Ports(ends, "Straight-005", 1, 2);
        var roll = dialog.Roll("Roll (°)", ends.Roll);
        dialog.StartPosition = FormStartPosition.Manual;
        dialog.Location = default;
        dialog.Show();
        from.SelectedIndex = 1;
        Check(to.SelectedIndex == 0, "The other port gives way");
        to.SelectedIndex = 2;
        Check(from.SelectedIndex == 1, "A free port changes nothing else");
        to.SelectedIndex = 1;
        Check(from.SelectedIndex == 2, "The connected port gives way");
        var layout = dialog.Controls.OfType<TableLayoutPanel>().Single();
        Check(!layout.VerticalScroll.Visible, "The Edit window scrolls");
        layout.Controls.OfType<Button>().Single().PerformClick();
        Check(roll.Text == "90", "Turn by 90°: " + roll.Text);
        if (folder.Length == 0) return;
        for (int i = 0; i < 12; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
        using var image = new System.Drawing.Bitmap(dialog.Width, dialog.Height);
        using (var g = System.Drawing.Graphics.FromImage(image)) g.CopyFromScreen(0, 0, 0, 0, image.Size);
        image.Save(System.IO.Path.Combine(folder, "edit-tee.png"));
    }
}
