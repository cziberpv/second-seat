using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Steam says "I am running" with one object name and one number for the whole PC, so the second Steam closes the first or takes its commands.
// The name becomes a link through \??, the only folder of names that depends on who asks. The number is wiped while two people are signed in: without it Steam asks nobody to leave.
// The Steam service refuses to start without the number and leaves with the process it names, so we start that service ourselves and give it our own number for a moment.
class SeatNames
{
    [StructLayout(LayoutKind.Sequential)] struct Text { public ushort Length, Room; public IntPtr Chars; }
    [StructLayout(LayoutKind.Sequential)] struct About { public int Size; public IntPtr Root, Name; public int Attributes; public IntPtr Security, Quality; }
    [DllImport("ntdll")] static extern int NtCreateSymbolicLinkObject(out SafeFileHandle link, uint access, ref About about, ref Text target);
    [DllImport("advapi32")] static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool below, int what, SafeWaitHandle changed, bool later);

    class Watched { public RegistryView view; public RegistryKey key; public readonly ManualResetEvent changed = new ManualResetEvent(false); }

    const string Name = "Valve_SteamIPC_Class", Pid = "SteamPID", OwnFolder = @"\??\SeatNames";
    readonly Dictionary<uint, List<SafeFileHandle>> people = new Dictionary<uint, List<SafeFileHandle>>(); SafeFileHandle shared; bool waiting, over, left; DateTime? running; DateTime retry; readonly int own = Process.GetCurrentProcess().Id;
    readonly Watched[] steam = new[] { RegistryView.Registry64, RegistryView.Registry32 }.Select(v => new Watched { view = v }).ToArray();

    public SeatNames() { foreach (var session in Session.All()) SignedIn(session); new Thread(Watch) { IsBackground = true }.Start(); }

    public void SignedIn(uint session)
    {
        lock (people)
        {
            SignedOut(session); var links = new List<SafeFileHandle>(); var answers = new List<int>();
            try { Session.As(session, () => { SafeFileHandle link; answers.Add(Link(OwnFolder, @"\Sessions\" + session + @"\BaseNamedObjects", null, out link)); if (!link.IsInvalid) links.Add(link); }); } catch (Exception e) { Files.Note("names: " + e.Message); }
            if (answers.Any(s => s != 0)) Files.Note("no names of its own for session " + session + ": " + string.Join(", ", answers.Select(s => s.ToString("x8"))));
            if (links.Count > 0) people[session] = links;
        }
    }

    public void SignedOut(uint session) { lock (people) { List<SafeFileHandle> links; if (people.TryGetValue(session, out links)) foreach (var l in links) l.Dispose(); people.Remove(session); } }

    void Watch()
    {
        while (!over)
        {
            try { if (shared == null) Share(); lock (steam) if (!over) Settle(); } catch (Exception e) { Files.Note("names: " + e.Message); Thread.Sleep(10000); }
            WaitHandle.WaitAny(steam.Select(w => w.changed).ToArray(), 1000);
        }
    }

    // A running Steam holds the name, so the link waits until it is closed
    void Share()
    {
        var status = Link(@"\BaseNamedObjects\" + Name, OwnFolder + @"\" + Name, "D:(A;;GA;;;SY)(A;;GR;;;WD)(A;;GR;;;AC)", out shared);
        if (status == 0) Files.Note("each desktop has its own " + Name); else { shared = null; if (!waiting) Files.Note(Name + " is taken: " + status.ToString("x8")); waiting = true; }
    }

    public void Stop() { lock (steam) { over = true; left = false; try { foreach (var w in steam) Number(w, null); } catch (Exception e) { Files.Note("names: " + e.Message); } } }

    void Settle()
    {
        bool two; lock (people) two = people.Count > 1; if (!two) { foreach (var w in steam) Number(w, null); left = true; return; } left = false;
        var service = ServiceController.GetServices().FirstOrDefault(s => s.ServiceName == "Steam Client Service"); var now = DateTime.UtcNow;
        var stopped = service != null && service.Status == ServiceControllerStatus.Stopped; running = service == null || stopped ? (DateTime?)null : running ?? now;
        var reading = now - running < TimeSpan.FromSeconds(2); if (running != null && !reading) retry = now; var start = stopped && now >= retry; foreach (var w in steam) Number(w, start || reading ? own : 0);
        if (start) { retry = now.AddSeconds(20); service.Start(); }
    }

    // null: one person, the number is Steam's own business again once it names the Steam that is still here
    void Number(Watched w, int? common)
    {
        const int LastSet = 4; var fresh = w.key == null;
        if (fresh) using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, w.view)) w.key = root.OpenSubKey(@"SOFTWARE\Valve\Steam", RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ReadKey | RegistryRights.SetValue);
        if (w.key == null) return;
        if (fresh || w.changed.WaitOne(0)) { w.changed.Reset(); if (RegNotifyChangeKeyValue(w.key.Handle, false, LastSet, w.changed.SafeWaitHandle, true) != 0) { w.key.Dispose(); w.key = null; return; } }
        var was = (int)w.key.GetValue(Pid, 0); var right = common ?? (left ? was : Alive(was)); if (right != was) w.key.SetValue(Pid, right, RegistryValueKind.DWord);
    }

    int Alive(int was) { lock (people) { var here = Process.GetProcessesByName("steam").Where(p => people.ContainsKey((uint)p.SessionId)).Select(p => p.Id).ToList(); return here.Contains(was) ? was : here.FirstOrDefault(); } }

    static int Link(string name, string target, string rights, out SafeFileHandle link)
    {
        const uint All = 0xF0001; const int CaseInsensitive = 0x40; var pins = new List<GCHandle>();
        Func<object, IntPtr> pin = o => { var h = GCHandle.Alloc(o, GCHandleType.Pinned); pins.Add(h); return h.AddrOfPinnedObject(); };
        Func<string, Text> text = s => new Text { Length = (ushort)(s.Length * 2), Room = (ushort)(s.Length * 2), Chars = pin(s.ToCharArray()) };
        try
        {
            var about = new About { Size = Marshal.SizeOf(typeof(About)), Name = pin(text(name)), Attributes = CaseInsensitive }; var to = text(target);
            if (rights != null) { var d = new RawSecurityDescriptor(rights); var bytes = new byte[d.BinaryLength]; d.GetBinaryForm(bytes, 0); about.Security = pin(bytes); }
            return NtCreateSymbolicLinkObject(out link, All, ref about, ref to);
        }
        finally { foreach (var p in pins) p.Free(); }
    }
}
