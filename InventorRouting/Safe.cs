using System;
using System.Windows.Forms;

namespace Routing;

// Every window handler runs through here. An error that reaches Windows Forms inside Inventor would offer
// a Quit button that ends Inventor. Here it becomes a message, and the user can go on.
internal static class Safe
{
    internal static Action<IWin32Window?, string> Report = (owner, text) => MessageBox.Show(owner, text, "Routing", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    internal static void Run(IWin32Window? owner, Action work)
    {
        try { work(); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
            Report(owner is Control { IsDisposed: true } ? null : owner, ex.Message);
        }
    }

    // For work that waits until the current message is done.
    internal static void Later(Control window, Action work)
    {
        if (window.IsHandleCreated && !window.IsDisposed) window.BeginInvoke(new Action(() => Run(window, work)));
    }
}
