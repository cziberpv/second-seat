using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Windows shows a device as several HID parts: a keyboard, its volume keys, its sleep key, a mouse. They look the same on USB and on Bluetooth.
// The name of a device in the settings: "vid:pid", "vid:pid@instance" when several of that model are plugged in, or "bluetooth:address".
static class HidDevice
{
    [StructLayout(LayoutKind.Sequential)] struct Node { public int Size; public Guid Class; public uint Inst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Install { public int Size, Flags, FlagsEx; public IntPtr Parent, Handler, Context, Queue, ClassReserved; public int Reserved; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DriverPath; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Driver { public int Size, Type; public IntPtr Reserved; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Text; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Maker; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Provider; public long Date, Version; }

    [DllImport("setupapi", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr cls, IntPtr parent);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string id, IntPtr parent, int flags, ref Node node);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref Node node, ref Install p);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceInstallParamsW(IntPtr set, ref Node node, ref Install p);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref Node node, int property, string value, int size);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref Node node, int type);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref Node node, int type, int index, ref Driver driver);
    [DllImport("setupapi")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev", SetLastError = true)] static extern bool DiInstallDevice(IntPtr parent, IntPtr set, ref Node node, ref Driver driver, int flags, out bool reboot);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int size, string filter, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, char[] ids, int size, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, int flags);
    [DllImport("cfgmgr32")] static extern int CM_Get_Parent(out uint parent, uint node, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int size, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int size, ref Guid kind, string id, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_Registry_PropertyW(uint node, int property, out int type, StringBuilder value, ref int size, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Set_DevNode_Registry_PropertyW(uint node, int property, string value, int size, int flags);
    [DllImport("advapi32", SetLastError = true)] static extern bool GetKernelObjectSecurity(SafeFileHandle what, int part, byte[] rule, int size, out int need);
    [DllImport("advapi32", SetLastError = true)] static extern bool SetKernelObjectSecurity(SafeFileHandle what, int part, byte[] rule);
    [DllImport("cfgmgr32")] static extern int CM_Disable_DevNode(uint node, int flags);
    [DllImport("cfgmgr32")] static extern int CM_Enable_DevNode(uint node, int flags);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr security, int how, uint flags, IntPtr template);

    public static void Check(bool ok, string what) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), what + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message); }

    static string[] Present(string bus)
    {
        const int OfBus = 1, Plugged = 0x100; int size; if (CM_Get_Device_ID_List_SizeW(out size, bus, OfBus | Plugged) != 0) return new string[0];
        var ids = new char[size + 1024]; return CM_Get_Device_ID_ListW(bus, ids, ids.Length, OfBus | Plugged) != 0 ? new string[0] : new string(ids).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
    }

    static object Known(string instance, string value) { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance)) return k == null ? null : k.GetValue(value); }
    static string Service(string part) { return (string)Known(part, "Service") ?? ""; }
    static bool Any(string part, params string[] kinds) { return ((string[])Known(part, "HardwareID") ?? new string[0]).Any(h => kinds.Any(k => h.Equals("HID_DEVICE_" + k, StringComparison.OrdinalIgnoreCase))); }
    static bool Driven(string part) { return Any(part, "SYSTEM_MOUSE", "SYSTEM_KEYBOARD"); }

    // The full name of what is on the other end of the cable or of the radio. null: neither USB nor Bluetooth
    public static string Name(IEnumerable<string> above)
    {
        foreach (var node in above)
        {
            var air = Regex.Match(node, @"^BTH\w*\\.*[&_]([0-9A-F]{12})(_|\\|$)", RegexOptions.IgnoreCase); if (air.Success) return "bluetooth:" + air.Groups[1].Value.ToUpperInvariant();
            var usb = Regex.Match(node, @"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\(.+)", RegexOptions.IgnoreCase); if (usb.Success) return (usb.Groups[1].Value + ":" + usb.Groups[2].Value).ToUpperInvariant() + "@" + usb.Groups[3].Value;
        }
        return null;
    }

    static IEnumerable<string> Above(string part)
    {
        uint node; var name = new StringBuilder(400); if (CM_Locate_DevNodeW(out node, part, 0) != 0) yield break;
        while (CM_Get_Parent(out node, node, 0) == 0 && CM_Get_Device_IDW(node, name, name.Capacity, 0) == 0) yield return name.ToString();
    }

    public static bool Is(string id, string full) { return full != null && (full.Equals(id, StringComparison.OrdinalIgnoreCase) || full.StartsWith(id + "@", StringComparison.OrdinalIgnoreCase)); }

    // Touchpad: a keyboard with a precision touchpad does not work as a mouse here, but it must not move the cursor of the first person
    static List<string> Everything() { const string Touchpad = "UP:000D_U:0005"; return Present("HID").Where(p => Driven(p) || Any(p, "SYSTEM_CONSUMER", "SYSTEM_CONTROL", Touchpad)).ToList(); }

    public static string PartOf(string door) { var p = door.Split('#'); return p.Length < 4 ? null : p[0].Substring(p[0].LastIndexOf('\\') + 1) + "\\" + p[1] + "\\" + p[2]; }
    public static string Described(string part) { return ((string)Known(part, "DeviceDesc") ?? "").Split(';').Last(); }

    // The shortest name that still means this device only
    public static string NameOf(string door)
    {
        var part = PartOf(door); var full = part == null ? null : Name(Above(part)); if (full == null) return null;

        return Shortest(full, Everything().Select(e => Name(Above(e))));
    }

    public static string Shortest(string full, IEnumerable<string> all) { var model = full.Split('@')[0]; return all.Distinct().Count(n => Is(model, n)) > 1 ? full : model; }

    public static Dictionary<string, string> Pads() { return Present("HID").Where(p => Any(p, "SYSTEM_GAME") && !Virtual(Above(p))).Select(p => new { part = p, name = Name(Above(p)) }).Where(p => p.name != null).ToDictionary(p => p.part, p => p.name, StringComparer.OrdinalIgnoreCase); }

    public static bool Virtual(IEnumerable<string> above) { var bus = above.FirstOrDefault(a => !Regex.IsMatch(a, @"^(HID|USB|BTH\w*)\\", RegexOptions.IgnoreCase)); return bus != null && bus.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase); }

    public static string PadTitle(string part) { var name = Name(Above(part)) ?? part; var title = name.StartsWith("bluetooth:") ? Title(name) : Described(part); return title == "" ? name : title; }

    static int XInputs(string part, int which, out int size) { var kind = new Guid("EC87F1E3-C13B-4100-B5F7-8B84D54260CB"); return CM_Get_Device_Interface_List_SizeW(out size, ref kind, part, which); }
    static bool HasXInput(string part) { int size; return XInputs(part, 0, out size) == 0 && size > 1; }

    public static List<string> PadDoors(string part) { return new[] { part }.Concat(Above(part).Where(HasXInput)).ToList(); }

    public static bool IsPad(string part)
    {
        const int AlsoUnplugged = 1; int size; if (string.IsNullOrEmpty(part) || part.Contains("\0")) return false;
        if (part.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase) && Any(part, "SYSTEM_GAME")) return true;
        var code = XInputs(part, AlsoUnplugged, out size); if (code != 0) throw new Exception("cannot tell whether this is a controller: " + part + ", code " + code);

        return size > 1;
    }

    const int SecurityRule = 0x19, EvenUnplugged = 1, NoSuchDevice = 13, NoSuchValue = 37;

    public static string Rule(string part)
    {
        uint node; int type, size = 4096; var rule = new StringBuilder(size / 2); var found = CM_Locate_DevNodeW(out node, part, EvenUnplugged); if (found != 0) throw new Exception("cannot find " + part + ", code " + found);
        var got = CM_Get_DevNode_Registry_PropertyW(node, SecurityRule, out type, rule, ref size, 0); if (got == NoSuchValue) return null;
        if (got != 0) throw new Exception("cannot read the rights of " + part + ", code " + got);

        return rule.ToString();
    }

    public static void Allow(string part, string rule)
    {
        uint node; var found = CM_Locate_DevNodeW(out node, part, EvenUnplugged); if (found == NoSuchDevice) return;
        var set = found != 0 ? found : CM_Set_DevNode_Registry_PropertyW(node, SecurityRule, rule, rule == null ? 0 : (rule.Length + 1) * 2, 0);
        if (set != 0 && !(rule == null && set == NoSuchValue)) throw new Exception("cannot change the rights of " + part + ", code " + set);
        if (rule == null && Rule(part) != null) throw new Exception("Windows kept the rights of " + part);
    }

    const int AccessRule = 4;

    public static string Live(string part)
    {
        const uint ReadRights = 0x20000; using (var door = CreateFileW(Door(part), ReadRights, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            int size; if (door.IsInvalid) return null;
            GetKernelObjectSecurity(door, AccessRule, null, 0, out size); var rule = new byte[size]; Check(size > 0 && GetKernelObjectSecurity(door, AccessRule, rule, size, out size), "rights of " + part);

            return new RawSecurityDescriptor(rule, 0).GetSddlForm(AccessControlSections.Access);
        }
    }

    public static void AllowNow(string part, string rule)
    {
        const uint WriteRights = 0x40000; const int NoFile = 2, NoPath = 3; using (var door = CreateFileW(Door(part), WriteRights, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            var why = Marshal.GetLastWin32Error(); if (door.IsInvalid && (why == NoFile || why == NoPath)) return;
            Check(!door.IsInvalid, "door of " + part); var d = new RawSecurityDescriptor(rule); var bytes = new byte[d.BinaryLength]; d.GetBinaryForm(bytes, 0); Check(SetKernelObjectSecurity(door, AccessRule, bytes), "rights of " + part);
        }
    }

    public static string Door(string part) { return @"\\?\" + part.Replace('\\', '#') + "#{4d1e55b2-f16f-11cf-88cb-001111000030}"; }

    // Gaming mice carry a keyboard for their macros, and gaming keyboards carry a mouse. The USB boot protocol tells which one it was sold as. null: it does not say
    public static bool? IsMouse(string door)
    {
        var part = PartOf(door); var usb = part == null ? null : Above(part).FirstOrDefault(); var kinds = usb == null ? null : Known(usb, "CompatibleIDs") as string[];
        return kinds == null ? (bool?)null : kinds.Any(k => k.EndsWith("Prot_02")) ? true : kinds.Any(k => k.EndsWith("Prot_01")) ? false : (bool?)null;
    }

    public static string Title(string bluetooth) { var end = "DEV_" + bluetooth.Split(':')[1]; return Present("BTHLE").Concat(Present("BTHENUM")).Where(d => d.IndexOf(end, StringComparison.OrdinalIgnoreCase) >= 0).Select(d => (string)Known(d, "FriendlyName")).FirstOrDefault(n => n != null) ?? ""; }

    public static bool Asleep(string id) { return id.StartsWith("bluetooth:", StringComparison.OrdinalIgnoreCase) && !Everything().Any(p => Is(id, Name(Above(p)))); }

    public static List<string> Parts(string id)
    {
        var parts = Everything().Select(p => new { p, name = Name(Above(p)) }).Where(p => Is(id, p.name)).ToList(); if (parts.Count == 0) throw new Exception("Windows does not see " + id + ". Check the cable");
        var devices = parts.Select(p => p.name).Distinct().Count(); if (devices != 1) throw new Exception("found " + devices + " devices, need exactly one"); return parts.Select(p => p.p).ToList();
    }

    // umpass.inf is part of Windows. Its driver does nothing, so the cursor stops, but the HID door stays open for us.
    // Volume and sleep keys have no driver to replace, for them see Open.
    public static void Take(string part)
    {
        if (!Driven(part)) return; const int ClassGuid = 8, AnyDriver = 1; var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero); var node = new Node { Size = Marshal.SizeOf(typeof(Node)) };
        try
        {
            Check(SetupDiOpenDeviceInfoW(set, part, IntPtr.Zero, 0, ref node), "device"); var was = node.Class;
            Action<Guid> turn = cls => { var g = cls.ToString("B"); Check(SetupDiSetDeviceRegistryPropertyW(set, ref node, ClassGuid, g, (g.Length + 1) * 2), "device class"); }; turn(new Guid("4D36E97D-E325-11CE-BFC1-08002BE10318"));
            try
            {
                var p = new Install { Size = Marshal.SizeOf(typeof(Install)) }; Check(SetupDiGetDeviceInstallParamsW(set, ref node, ref p), "install params");
                p.Flags |= 0x10000; p.FlagsEx |= 0x800; p.DriverPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\INF\umpass.inf"; var d = new Driver { Size = Marshal.SizeOf(typeof(Driver)) }; bool reboot;
                Check(SetupDiSetDeviceInstallParamsW(set, ref node, ref p), "single inf"); Check(SetupDiBuildDriverInfoList(set, ref node, AnyDriver), "driver list"); Check(SetupDiEnumDriverInfoW(set, ref node, AnyDriver, 0, ref d), "driver in umpass.inf");
                Check(DiInstallDevice(IntPtr.Zero, set, ref node, ref d, 0, out reboot), "DiInstallDevice"); if (reboot) throw new Exception("Windows wants a reboot");
            }
            catch { turn(was); throw; }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    static void Pnp(string arguments)
    {
        using (var p = Process.Start(new ProcessStartInfo(Environment.SystemDirectory + @"\pnputil.exe", arguments) { UseShellExecute = false, CreateNoWindow = true })) if (!p.WaitForExit(20000)) throw new TimeoutException("pnputil " + arguments);
    }

    // Windows remembers the driver of an unplugged device, so a keyboard pulled out of an open seat would come back dead. Returns what is not here now.
    public static List<string> Give(List<string> parts)
    {
        if (parts.Count == 0) return parts; var here = Present("HID").Intersect(parts, StringComparer.OrdinalIgnoreCase).ToList(); foreach (var part in parts) Pnp("/remove-device \"" + part + "\""); Pnp("/scan-devices");
        for (int i = 0; ; i++, Thread.Sleep(100))
        {
            var now = Present("HID"); var stuck = parts.Where(p => Service(p).Equals("UmPass", StringComparison.OrdinalIgnoreCase) || here.Contains(p) && (!now.Contains(p, StringComparer.OrdinalIgnoreCase) || Driven(p) && Service(p) == "")).ToList();
            if (stuck.Count == 0) return parts.Except(here).ToList(); if (i == 100) throw new Exception(string.Join(", ", stuck));
        }
    }

    public static void Restart(string part)
    {
        uint node; if (CM_Locate_DevNodeW(out node, part, 0) != 0) return; var off = CM_Disable_DevNode(node, 0); var on = CM_Enable_DevNode(node, 0); if (off != 0 || on != 0) throw new Exception("cannot restart " + part + ", codes " + off + " " + on);
    }

    const uint Read = 0x80000000, Write = 0x40000000;
    internal delegate int OpenFile(uint access, int share, out SafeFileHandle file);

    public static SafeFileHandle Open(string part, Action<string> restart, Action<string> note, out bool writable)
    {
        const int Overlapped = 0x40000000;
        var door = Door(part);
        return Open(delegate(uint access, int share, out SafeFileHandle file) {
            file = CreateFileW(door, access, share, IntPtr.Zero, 3, Overlapped, IntPtr.Zero);
            if (!file.IsInvalid) return 0;
            int error = Marshal.GetLastWin32Error(); file.Dispose(); return error;
        }, () => restart(part), note, out writable);
    }

    // Alone, or any program could read what the second person types. Windows itself listens to volume and sleep keys, and it is about
    // as quick as we are to open the door after a restart of the part, so a few restarts settle it.
    internal static SafeFileHandle Open(OpenFile request, Action restart, Action<string> note, out bool writable)
    {
        const int Denied = 5, Busy = 32, Tries = 12;
        SafeFileHandle mine;
        int why = request(Read | Write, 0, out mine);
        for (int i = 1; why == Busy && i <= Tries; i++)
        {
            restart(); bool gone = false;
            for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 2000 && !(gone && why == Busy); gone |= why != Busy) {
                why = request(Read | Write, 0, out mine);
                if (why == 0) { note("opened alone, try " + i); break; }
                if (why == Denied) break;
            }
            if (!gone && why == Busy) break;
        }
        writable = why != Denied;
        if (!writable)
        {
            why = request(Read, 0, out mine);
            if (why == 0) note("opened alone, read only (write denied)");
        }
        else if (why == Busy)
        {
            why = request(Read | Write, 3, out mine);
            if (why == 0) note("another program listens too");
        }
        if (why != 0)
        {
            var mode = writable ? "read/write" : "read only after error 5";
            throw new Win32Exception(why, "open HID " + mode + " (" + why + "): " + new Win32Exception(why).Message);
        }
        return mine;
    }
}
