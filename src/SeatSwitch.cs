using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// The owner's mouse and keyboard act in the second seat while this window, one pixel under their cursor, has the focus.
// Whatever takes the focus away gives them back, so there is nothing to get stuck in.
class SeatSwitch : Form
{
    [StructLayout(LayoutKind.Sequential)] struct Source { public ushort Page, Usage; public int Flags; public IntPtr Window; }
    [DllImport("user32", SetLastError = true)] static extern bool RegisterHotKey(IntPtr w, int id, int modifiers, int key);
    [DllImport("user32", SetLastError = true)] static extern bool RegisterRawInputDevices(Source[] what, int count, int size);
    [DllImport("user32")] static extern int GetRawInputData(IntPtr input, int what, byte[] data, ref int size, int header);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    const int Down = 0x8000, Moved = 0x0800, Vertical = 0x0200, Horizontal = 0x0400, Negative = 0x100, Extended = 0x100;
    static readonly int[] Buttons = { 0x1000, 0x2000, 0x4000, 0x0001, 0x0002 };
    readonly HashSet<int> keys = new HashSet<int>(), buttons = new HashSet<int>(); IntPtr before; bool there;

    public static void Start(string shortcut)
    {
        var work = new Thread(() => { var perMonitor = new IntPtr(-4); SetThreadDpiAwarenessContext(perMonitor); new SeatSwitch(shortcut); Application.Run(); }) { IsBackground = true, Priority = ThreadPriority.Highest };
        work.SetApartmentState(ApartmentState.STA); work.Start();
    }

    SeatSwitch(string shortcut)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; MinimumSize = Size.Empty; Text = "Second seat";
        const int OncePerPress = 0x4000; var parts = shortcut.Split('+'); var key = (Keys)Enum.Parse(typeof(Keys), parts.Last(), true);
        var modifiers = parts.Take(parts.Length - 1).Sum(p => 1 << Array.IndexOf(new[] { "alt", "ctrl", "shift", "win" }, p.ToLowerInvariant()));
        if (!RegisterHotKey(Handle, 1, modifiers | OncePerPress, (int)key)) SeatLink.Ask("note " + shortcut + " is taken by another program, error " + Marshal.GetLastWin32Error());
        RegisterRawInputDevices(new[] { new Source { Page = 1, Usage = 2, Window = Handle } }, 1, Marshal.SizeOf(typeof(Source)));
    }

    protected override CreateParams CreateParams { get { const int ToolWindow = 0x80; var p = base.CreateParams; p.ExStyle |= ToolWindow; return p; } }

    void Go()
    {
        before = GetForegroundWindow(); Bounds = new Rectangle(Cursor.Position, new Size(1, 1)); Show(); Activate();
        if (GetForegroundWindow() != Handle) { Hide(); SeatLink.Ask("note Windows did not give the focus to the switch"); return; }
        there = true; Cursor.Clip = Bounds; Cursor.Hide();
        SeatLink.LinkLocks((IsKeyLocked(Keys.Scroll) ? 1 : 0) | (IsKeyLocked(Keys.NumLock) ? 2 : 0) | (IsKeyLocked(Keys.CapsLock) ? 4 : 0));
        foreach (var r in Flash.Seat()) Flash.At(r, Color.FromArgb(0x15, 0x80, 0x3d)); SeatLink.Ask("note the owner's mouse and keyboard went to the seat");
    }

    void ComeBack(bool asked)
    {
        if (!there) return; there = false; Cursor.Clip = Rectangle.Empty; Cursor.Show();
        const int Alt = 0x38, Control = 0x1d; if (keys.Contains(Alt)) { SeatLink.LinkKey(Control, 1, 0); SeatLink.LinkKey(Control, 0, 0); } // Alt alone would open a menu there
        foreach (var k in keys) SeatLink.LinkKey(k, 0, 0); foreach (var b in buttons) SeatLink.LinkMouse(b, 0, 0); keys.Clear(); buttons.Clear();
        if (asked) SetForegroundWindow(before); Hide();
        Flash.At(Screen.FromPoint(Cursor.Position).Bounds, Color.FromArgb(0x25, 0x63, 0xeb)); SeatLink.Ask("note the owner's mouse and keyboard came back" + (asked ? "" : ", something else took the focus"));
    }

    protected override void OnDeactivate(EventArgs e) { ComeBack(false); base.OnDeactivate(e); }

    protected override void WndProc(ref Message m)
    {
        const int Input = 0xff, KeyDown = 0x100, KeyUp = 0x101, SystemKeyDown = 0x104, SystemKeyUp = 0x105, HotKey = 0x312;
        if (m.Msg == HotKey) { if (there) ComeBack(true); else Go(); return; }
        if (there && m.Msg == Input) Mouse(m.LParam);
        if (there && (m.Msg == KeyDown || m.Msg == SystemKeyDown)) { Key((int)m.WParam, m.LParam.ToInt64(), true); return; }
        if (there && (m.Msg == KeyUp || m.Msg == SystemKeyUp)) { Key((int)m.WParam, m.LParam.ToInt64(), false); return; }
        base.WndProc(ref m);
    }

    void Key(int which, long about, bool down)
    {
        const int NumLock = 0x45; var scan = (int)(about >> 16) & 0xff; if (scan == 0 || which == (int)Keys.Pause || which == (int)Keys.LWin || which == (int)Keys.RWin) return;
        var key = scan | ((about >> 24 & 1) != 0 && scan != NumLock ? Extended : 0); var again = (about >> 30 & 1) != 0;
        // A key held since before the switch belongs to the first seat
        if (down) { if (again && !keys.Contains(key)) return; keys.Add(key); SeatLink.LinkKey(key, 1, again ? 1 : 0); return; }
        if (which == (int)Keys.PrintScreen && !keys.Contains(key)) { SeatLink.LinkKey(key, 1, 0); keys.Add(key); } // Windows never tells that it went down
        if (keys.Remove(key)) SeatLink.LinkKey(key, 0, 0);
    }

    void Mouse(IntPtr input)
    {
        const int Data = 0x10000003, Header = 24, Absolute = 1, Wheel = 0x400, Pan = 0x800; var size = 64; var b = new byte[size]; if (GetRawInputData(input, Data, b, ref size, Header) <= 0) return;
        int does = BitConverter.ToUInt16(b, 28), turned = BitConverter.ToInt16(b, 30), dx = BitConverter.ToInt32(b, 36), dy = BitConverter.ToInt32(b, 40);
        if ((BitConverter.ToUInt16(b, 24) & Absolute) == 0 && (dx != 0 || dy != 0)) SeatLink.LinkMouse(Moved, dx, dy);
        for (int i = 0; i < Buttons.Length; i++)
        {
            if ((does & 1 << 2 * i) != 0) { buttons.Add(Buttons[i]); SeatLink.LinkMouse(Buttons[i] | Down, 0, 0); }
            if ((does & 2 << 2 * i) != 0 && buttons.Remove(Buttons[i])) SeatLink.LinkMouse(Buttons[i], 0, 0);
        }
        if ((does & (Wheel | Pan)) == 0) return;
        var v = Math.Max(-255, Math.Min(255, turned)); SeatLink.LinkWheel(((does & Wheel) != 0 ? Vertical : Horizontal) | (v >= 0 ? v : Negative | v & 0xff));
    }
}

// A frame that tells where the mouse and the keyboard went and fades away
class Flash : Form
{
    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr w, out Edges r);

    public static IEnumerable<Rectangle> Seat()
    {
        var w = IntPtr.Zero; Edges r;
        while ((w = FindWindowEx(IntPtr.Zero, w, "SeatView", null)) != IntPtr.Zero) if (GetWindowRect(w, out r)) yield return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    public static void At(Rectangle where, Color colour)
    {
        const int Lasts = 900, Step = 30; var f = new Flash { Bounds = where, BackColor = colour }; var thick = Math.Max(8, where.Height / 90);
        var frame = new Region(new Rectangle(Point.Empty, where.Size)); frame.Exclude(Rectangle.Inflate(new Rectangle(Point.Empty, where.Size), -thick, -thick)); f.Region = frame; f.Show();
        var since = Environment.TickCount; var t = new System.Windows.Forms.Timer { Interval = Step };
        t.Tick += (s, e) => { var left = 1 - (Environment.TickCount - since) / (double)Lasts; if (left > 0) f.Opacity = Math.Min(1, left * 2); else { t.Dispose(); f.Dispose(); } }; t.Start();
    }

    Flash() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; }
    // TopMost of WinForms takes the focus even so, that is why OnTop is a style here
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { const int OnTop = 8, ClicksPassThrough = 0x20, ToolWindow = 0x80, Layered = 0x80000, NeverActive = 0x8000000; var p = base.CreateParams; p.ExStyle |= OnTop | ClicksPassThrough | ToolWindow | Layered | NeverActive; return p; } }
}
