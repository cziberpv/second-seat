using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr w, out int process);
    [DllImport("user32")] static extern short GetKeyState(int key);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string title);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool PostMessage(IntPtr w, int what, IntPtr a, IntPtr b);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    const int Down = 0x8000, Moved = 0x0800, Vertical = 0x0200, Horizontal = 0x0400, Negative = 0x100, Extended = 0x100, WinLeft = 0x15b, WinRight = 0x15c;
    static readonly int[] Buttons = { 0x1000, 0x2000, 0x4000, 0x0001, 0x0002 };
    readonly HashSet<int> keys = new HashSet<int>(), buttons = new HashSet<int>(); readonly int key, modifiers; IntPtr before; bool there, leaving;

    public static void Start(string shortcut)
    {
        var work = new Thread(() => { var perMonitor = new IntPtr(-4); SetThreadDpiAwarenessContext(perMonitor); new SeatSwitch(shortcut); Application.Run(); }) { IsBackground = true, Priority = ThreadPriority.Highest };
        work.SetApartmentState(ApartmentState.STA); work.Start();
    }

    internal static int Chord(string shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut) || shortcut.Contains(",")) return 0;
        var parts = shortcut.Split('+'); Keys key;
        if (!Enum.TryParse(parts.Last(), true, out key) || (int)key < 1 || (int)key > 254) return 0;
        int modifiers = 0;
        foreach (var part in parts.Take(parts.Length - 1))
        {
            int i = Array.IndexOf(new[] { "alt", "ctrl", "shift", "win" }, part.ToLowerInvariant());
            if (i < 0 || (modifiers & (1 << i)) != 0) return 0;
            modifiers |= 1 << i;
        }
        return (modifiers << 16) | (int)key;
    }

    SeatSwitch(string shortcut)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; MinimumSize = Size.Empty; Text = "Second seat";
        const int OncePerPress = 0x4000; var chord = Chord(shortcut); key = chord & 0xffff; modifiers = chord >> 16;
        if (chord == 0) { SeatLink.Ask("note invalid shortcut " + shortcut); return; }
        if (!RegisterHotKey(Handle, 1, modifiers | OncePerPress, key)) SeatLink.Ask("note " + shortcut + " is taken by another program, error " + Marshal.GetLastWin32Error());
        Listen(2, 0);
    }

    void Listen(ushort usage, int flags) { RegisterRawInputDevices(new[] { new Source { Page = 1, Usage = usage, Flags = flags, Window = flags == Stop ? IntPtr.Zero : Handle } }, 1, Marshal.SizeOf(typeof(Source))); }

    // Without this the Windows key and its combinations would act in the first seat. Our own shortcut goes silent too, see Key
    const int NoShortcuts = 0x200, Stop = 1;

    protected override CreateParams CreateParams { get { const int ToolWindow = 0x80; var p = base.CreateParams; p.ExStyle |= ToolWindow; return p; } }

    void Go()
    {
        before = GetForegroundWindow(); Bounds = new Rectangle(Cursor.Position, new Size(1, 1)); Show(); Activate();
        if (GetForegroundWindow() != Handle) { Hide(); SeatLink.Ask("note Windows did not give the focus to the switch"); return; }
        there = true; Listen(6, NoShortcuts); Cursor.Clip = Bounds; Cursor.Hide();
        SeatLink.LinkLocks((IsKeyLocked(Keys.Scroll) ? 1 : 0) | (IsKeyLocked(Keys.NumLock) ? 2 : 0) | (IsKeyLocked(Keys.CapsLock) ? 4 : 0));
        Frame(); SeatLink.Ask("note the owner's mouse and keyboard went to the seat");
    }

    void ComeBack(bool asked)
    {
        if (!there) return; there = leaving = false; Listen(6, Stop); Cursor.Clip = Rectangle.Empty; Cursor.Show();
        const int Alt = 0x38, Control = 0x1d; if (keys.Contains(Alt) || keys.Contains(WinLeft) || keys.Contains(WinRight)) { SeatLink.LinkKey(Control, 1, 0); SeatLink.LinkKey(Control, 0, 0); } // Alt or Windows alone would open a menu there
        foreach (var k in keys) SeatLink.LinkKey(k, 0, 0); foreach (var b in buttons) SeatLink.LinkMouse(b, 0, 0); keys.Clear(); buttons.Clear();
        if (asked) SetForegroundWindow(before); Hide();
        Frame(); if (asked) SeatLink.Ask("note the owner's mouse and keyboard came back"); else BeginInvoke(new Action(() => SeatLink.Ask("note the owner's mouse and keyboard came back, the focus went to " + Front())));
    }

    static string Front() { int id; GetWindowThreadProcessId(GetForegroundWindow(), out id); try { using (var p = Process.GetProcessById(id)) return p.ProcessName; } catch (ArgumentException) { return "nobody"; } }

    bool Asked(int which) { return which == key && modifiers == (Is(Keys.Menu) ? 1 : 0) + (Is(Keys.ControlKey) ? 2 : 0) + (Is(Keys.ShiftKey) ? 4 : 0) + (Is(Keys.LWin) || Is(Keys.RWin) ? 8 : 0); }

    static bool Is(Keys down) { return GetKeyState((int)down) < 0; }

    // A frame flashes where they are now. The program that shows the seat draws it, because its picture lies above all other windows there.
    void Frame()
    {
        var went = RegisterWindowMessage("SeatWent"); var w = IntPtr.Zero;
        while ((w = FindWindowEx(IntPtr.Zero, w, "SeatView", null)) != IntPtr.Zero) { PostMessage(w, went, new IntPtr(there ? 1 : 0), IntPtr.Zero); if (!there) return; }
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
        const int NumLock = 0x45; var scan = (int)(about >> 16) & 0xff; if (scan == 0 || which == (int)Keys.Pause) return;
        var place = scan | ((about >> 24 & 1) != 0 && scan != NumLock ? Extended : 0); var again = (about >> 30 & 1) != 0;
        // On release: a key still held would send everything to the seat again
        if (down && !again && Asked(which)) leaving = true; if (leaving && which == key) { if (!down) ComeBack(true); return; }
        // A key held since before the switch belongs to the first seat
        if (down) { if (again && !keys.Contains(place)) return; keys.Add(place); SeatLink.LinkKey(place, 1, again ? 1 : 0); return; }
        if (which == (int)Keys.PrintScreen && !keys.Contains(place)) { SeatLink.LinkKey(place, 1, 0); keys.Add(place); } // Windows never tells that it went down
        if (keys.Remove(place)) SeatLink.LinkKey(place, 0, 0);
    }

    void Mouse(IntPtr input)
    {
        const int Data = 0x10000003, Header = 24, Absolute = 1, Wheel = 0x400, Pan = 0x800; var size = 64; var b = new byte[size]; if (GetRawInputData(input, Data, b, ref size, Header) <= 0 || BitConverter.ToInt32(b, 0) != 0) return;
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
