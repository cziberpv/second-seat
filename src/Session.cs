using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

class Child
{
    [DllImport("kernel32", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr handle, uint wait);
    [DllImport("kernel32", SetLastError = true)] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);

    readonly IntPtr handle; public readonly uint Pid;
    public Child(IntPtr handle, uint pid) { this.handle = handle; Pid = pid; }
    ~Child() { CloseHandle(handle); }

    public int Code { get { int code; GetExitCodeProcess(handle, out code); return code; } }
    public bool Alive { get { return WaitForSingleObject(handle, 0) != 0; } }
    public void Kill() { TerminateProcess(handle, 1); WaitForSingleObject(handle, 3000); }
}

static class Session
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Startup { public int Size; public string Reserved, Desktop, Title; public int X, Y, W, H, CharsX, CharsY, Fill, Flags; public short Show, More; public IntPtr Extra, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] struct Started { public IntPtr Process, Thread; public uint Pid, Tid; }

    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSQueryUserToken(uint session, out IntPtr token);
    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSLogoffSession(IntPtr server, uint session, bool wait);
    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSQuerySessionInformationW(IntPtr server, uint session, int what, out IntPtr answer, out int size);
    [DllImport("wtsapi32")] static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSEnableChildSessions(bool enable);
    [StructLayout(LayoutKind.Sequential)] struct LsaAbout { public int Size; public IntPtr Root, Name; public int Attributes; public IntPtr Security, Quality; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct LsaText { public ushort Length, Room; [MarshalAs(UnmanagedType.LPWStr)] public string Text; }
    [DllImport("advapi32")] static extern uint LsaOpenPolicy(IntPtr system, ref LsaAbout about, int access, out IntPtr policy);
    [DllImport("advapi32")] static extern uint LsaAddAccountRights(IntPtr policy, byte[] who, LsaText[] rights, int count);
    [DllImport("advapi32")] static extern uint LsaClose(IntPtr policy);
    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSIsChildSessionsEnabled(out bool enabled);
    [DllImport("userenv", SetLastError = true)] static extern bool CreateEnvironmentBlock(out IntPtr block, IntPtr token, bool inherit);
    [DllImport("userenv")] static extern bool DestroyEnvironmentBlock(IntPtr block);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessAsUserW(IntPtr token, string exe, StringBuilder line, IntPtr process, IntPtr thread, bool inherit, uint flags, IntPtr environment, string folder, ref Startup how, out Started started);
    [DllImport("advapi32", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int what, out IntPtr answer, int size, out int needed);
    [StructLayout(LayoutKind.Sequential)] struct Level { public IntPtr Sid; public int Attributes; }
    [DllImport("advapi32", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr token, int access, IntPtr attributes, int level, int kind, out IntPtr copy);
    [DllImport("advapi32", SetLastError = true)] static extern bool SetTokenInformation(IntPtr token, int what, ref Level level, int size);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);

    static void Check(bool ok, string what) { if (!ok) { var e = new Win32Exception(); throw new Exception(what + ": " + e.Message); } }

    public static bool ChildrenAllowed
    {
        get { bool on; Check(WTSIsChildSessionsEnabled(out on), "WTSIsChildSessionsEnabled"); return on; }
        set { Check(WTSEnableChildSessions(value), "WTSEnableChildSessions"); }
    }

    public static SecurityIdentifier User(uint session)
    {
        IntPtr token; if (!WTSQueryUserToken(session, out token)) return null;
        try { using (var who = new WindowsIdentity(token)) return who.User; } finally { CloseHandle(token); }
    }

    public static IEnumerable<uint> All() { return Process.GetProcesses().Select(p => (uint)p.SessionId).Distinct().ToList(); }

    // An administrator is signed in twice: once as an ordinary user, once for what was allowed through the UAC prompt
    public static void As(uint session, Action work)
    {
        const int Linked = 19; IntPtr token, other; int size; if (!WTSQueryUserToken(session, out token)) return;
        try
        {
            using (var who = new WindowsIdentity(token)) using (who.Impersonate()) work();
            if (GetTokenInformation(token, Linked, out other, IntPtr.Size, out size)) try { using (var who = new WindowsIdentity(other)) using (who.Impersonate()) work(); } finally { CloseHandle(other); }
        }
        finally { CloseHandle(token); }
    }

    public static bool Disconnected(uint session)
    {
        const int State = 8, Off = 4; IntPtr answer; int size; if (!WTSQuerySessionInformationW(IntPtr.Zero, session, State, out answer, out size)) return false;
        try { return Marshal.ReadInt32(answer) == Off; } finally { WTSFreeMemory(answer); }
    }

    // Signing in works without this right, but unlocking the seat after a dropped connection does not. On Windows Pro the group
    // Remote Desktop Users carries it, Home has no such group.
    public static void AllowUnlock(SecurityIdentifier who)
    {
        const int CreateAccount = 0x10, LookupNames = 0x800; const string Right = "SeRemoteInteractiveLogonRight"; var about = new LsaAbout { Size = Marshal.SizeOf(typeof(LsaAbout)) }; IntPtr policy;
        var raw = new byte[who.BinaryLength]; who.GetBinaryForm(raw, 0); var error = LsaOpenPolicy(IntPtr.Zero, ref about, CreateAccount | LookupNames, out policy);
        if (error == 0) { error = LsaAddAccountRights(policy, raw, new[] { new LsaText { Length = (ushort)(Right.Length * 2), Room = (ushort)(Right.Length * 2 + 2), Text = Right } }, 1); LsaClose(policy); }
        if (error != 0) Files.Note(who + " did not get the right to unlock the seat, code " + error.ToString("x8"));
    }

    public static bool Locked(uint session)
    {
        const int Extended = 25, Flags = 16, Lock = 0; IntPtr answer; int size; if (!WTSQuerySessionInformationW(IntPtr.Zero, session, Extended, out answer, out size)) return false;
        try { return Marshal.ReadInt32(answer, Flags) == Lock; } finally { WTSFreeMemory(answer); }
    }

    public static void LogOff(uint session) { WTSLogoffSession(IntPtr.Zero, session, false); }

    // Programs of one user read each other's memory. One integrity level up, they no longer can. The user's own variables stay below too: COR_PROFILER would bring a stranger's code in.
    static IntPtr Raised(IntPtr token)
    {
        const int Everything = 0x2000000, Primary = 1, Integrity = 25; IntPtr copy; Check(DuplicateTokenEx(token, Everything, IntPtr.Zero, 0, Primary, out copy), "DuplicateTokenEx"); CloseHandle(token);
        var high = new SecurityIdentifier("S-1-16-12288"); var raw = new byte[high.BinaryLength]; high.GetBinaryForm(raw, 0); var held = GCHandle.Alloc(raw, GCHandleType.Pinned);
        try { var level = new Level { Sid = held.AddrOfPinnedObject(), Attributes = 0x20 }; Check(SetTokenInformation(copy, Integrity, ref level, Marshal.SizeOf(typeof(Level)) + raw.Length), "SetTokenInformation"); return copy; }
        catch { CloseHandle(copy); throw; } finally { held.Free(); }
    }

    public static Child Start(uint session, string exe, string arguments, bool closed = false)
    {
        IntPtr token, environment = IntPtr.Zero; Check(WTSQueryUserToken(session, out token), "WTSQueryUserToken " + session); if (closed) token = Raised(token);
        try
        {
            Check(CreateEnvironmentBlock(out environment, closed ? IntPtr.Zero : token, false), "CreateEnvironmentBlock");
            const uint UnicodeEnvironment = 0x400; Started started; var how = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = @"winsta0\default" };
            Check(CreateProcessAsUserW(token, exe, new StringBuilder("\"" + exe + "\" " + arguments), IntPtr.Zero, IntPtr.Zero, false, UnicodeEnvironment, environment, Path.GetDirectoryName(exe), ref how, out started), "CreateProcessAsUser " + exe);
            CloseHandle(started.Thread); return new Child(started.Process, started.Pid);
        }
        finally { if (environment != IntPtr.Zero) DestroyEnvironmentBlock(environment); CloseHandle(token); }
    }
}
