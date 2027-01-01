using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

internal abstract class RoutingWindow : Form
{
    // Always lay out from the original 96 DPI coordinates, including after a monitor change.
    private readonly Dictionary<Control,Rectangle> design = new();
    private int designWidth, minimumWidth, pageHeight;
    private int preferredHeight;
    private bool fitting;
    private double ScaleFactor => Math.Max(DeviceDpi / 96d, Font.Height / 19d);

    protected RoutingWindow()
    {
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI",10);
        ShowInTaskbar = MinimizeBox = false;
    }

    protected void CaptureLayout(int width, int minWidth, int initialWidth)
    {
        designWidth = width;
        minimumWidth = minWidth;
        foreach (Control control in Controls)
            design.Add(control,control.Bounds);
        ClientSize = new Size((int)Math.Round(initialWidth * ScaleFactor),ClientSize.Height);
    }

    // Inventor runs the message loop, so Windows Forms does not see Tab, Enter and the arrow keys by itself.
    private const int KeyDownMessage = 0x100, CharacterMessage = 0x102;
    protected override bool ProcessKeyPreview(ref Message m)
    {
        if (m.Msg == KeyDownMessage && FromChildHandle(m.HWnd) is Control focused && focused != this &&
            PreProcessControlMessage(focused, ref m)) return true;
        // The character that belongs to Tab or Enter would only make a text box beep.
        if (m.Msg == CharacterMessage && (char)m.WParam is '\r' or '\n' or '\t') return true;
        return base.ProcessKeyPreview(ref m);
    }
    private static bool PreProcessControlMessage(Control control, ref Message m) => control.PreProcessControlMessage(ref m) == PreProcessControlState.MessageProcessed;

    // Tab goes from top to bottom and from left to right over the current page.
    protected void OrderTabs(IEnumerable<Control> shown, params Control[] last)
    {
        int index = 0;
        foreach (var control in shown.OrderBy(c => Array.IndexOf(last, c)).ThenBy(c => design[c].Top / 8).ThenBy(c => design[c].Left)) control.TabIndex = index++;
    }

    protected void Position(Control control,int x,int y,int width,int height) =>
        design[control] = new Rectangle(x,y,width,height);

    protected void FitPage(int height)
    {
        pageHeight = height;
        fitting = true;
        SuspendLayout();
        try
        {
            var area = Screen.FromControl(this).WorkingArea;
            var scale = ScaleFactor;
            var content = new Size((int)Math.Ceiling(minimumWidth*scale),(int)Math.Ceiling(height*scale));
            var minimum = SizeFromClientSize(content);
            MinimumSize = new Size(Math.Min(area.Width,minimum.Width),Math.Min(area.Height,minimum.Height));
            AutoScroll = minimum.Width > area.Width || minimum.Height > area.Height;
            AutoScrollMinSize = AutoScroll ? content : Size.Empty;
            if (WindowState == FormWindowState.Normal)
            {
                var wanted = SizeFromClientSize(new Size(ClientSize.Width,Math.Max(content.Height,preferredHeight)));
                Width = Math.Min(area.Width,wanted.Width);
                Height = Math.Min(area.Height,wanted.Height);
                if (Visible)
                    Location = new Point(Math.Clamp(Left,area.Left,area.Right-Width),
                                         Math.Clamp(Top,area.Top,area.Bottom-Height));
            }
            Arrange();
        }
        finally
        {
            ResumeLayout();
            fitting = false;
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (pageHeight > 0) FitPage(pageHeight);
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (fitting || pageHeight == 0 || WindowState == FormWindowState.Minimized) return;
        if (WindowState == FormWindowState.Normal) preferredHeight = ClientSize.Height;
        Arrange();
    }

    private void Arrange()
    {
        var scale = ScaleFactor;
        double horizontal = Math.Max(ClientSize.Width,minimumWidth*scale) / designWidth;
        int extra = Math.Max(0,ClientSize.Height-(int)Math.Ceiling(pageHeight*scale));
        var origin = AutoScrollPosition;
        SuspendLayout();
        try
        {
            foreach (var (control,rect) in design)
            {
                int left = (int)Math.Round(rect.Left*horizontal);
                int right = (int)Math.Round(rect.Right*horizontal);
                int top = (int)Math.Round(rect.Top*scale);
                int height = (int)Math.Round(rect.Height*scale);
                Expand(control,rect,extra,ref top,ref height);
                control.SetBounds(origin.X+left,origin.Y+top,right-left,height);
            }
        }
        finally { ResumeLayout(); }
    }

    protected abstract void Expand(Control control,Rectangle rect,int extra,ref int top,ref int height);
}
