using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

// Run tests\input.cmd without installing the service or connecting a keyboard.
static class InputTests
{
    static void Same(object expected, object got) { if (!Equals(expected, got)) throw new Exception("Expected " + (expected ?? "null") + ", got " + (got ?? "null")); }

    static void Names()
    {
        // What stands above the HID part of a USB receiver, of a Bluetooth LE mouse and of an older Bluetooth keyboard. The Bluetooth adapter is on USB too
        const string Hub = @"USB\ROOT_HUB30\4&1&0&0", Adapter = @"USB\VID_0A12&PID_0001\5&2&0&7";
        const string Receiver = "046D:C534@5&1&0&3", Mouse = "bluetooth:F0F1F2F3F4FA", Board = "bluetooth:34885D0A1B2C";
        Same(Receiver, HidDevice.Name(new[] { @"USB\VID_046D&PID_C534&MI_01\6&1&0&0001", @"USB\VID_046D&PID_C534\5&1&0&3", Hub }));
        Same(Mouse, HidDevice.Name(new[] { @"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&021209_PID&0B71_REV&0100_F0F1F2F3F4FA\5&303B9096&0&0016", @"BTHLE\DEV_F0F1F2F3F4FA\4&1&0&F0F1F2F3F4FA", Adapter }));
        Same(Board, HidDevice.Name(new[] { @"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002046D_PID&B342\8&2A5D6B6C&0&34885D0A1B2C_C00000000", @"BTH\MS_BTHBRB\6&1&0&1", Adapter }));
        Same(null, HidDevice.Name(new[] { @"ACPI\ELAN1200\4&1&0", @"ACPI\PNP0A08\0" }));
        Same(true, HidDevice.Is("046d:c534", Receiver)); Same(true, HidDevice.Is(Receiver, Receiver)); Same(false, HidDevice.Is("046D:C534@5&1&0&4", Receiver)); Same(false, HidDevice.Is("046D:C52F", Receiver));
        Same(true, HidDevice.Is(Mouse, Mouse)); Same(false, HidDevice.Is(Board, Mouse)); Same(false, HidDevice.Is(Mouse, null));
    }

    static void Access(string expected, int restarts, int failure, params int[] results)
    {
        int i = 0, restarted = 0; string requests = "";
        HidDevice.OpenFile attempt = delegate(uint access, int share, out SafeFileHandle file) {
            requests += access.ToString("X") + "/" + share + " ";
            int error = results[i++]; file = error == 0 ? new SafeFileHandle(new IntPtr(1), false) : null;
            return error;
        };
        try {
            bool writable;
            using (var file = HidDevice.Open(attempt, () => restarted++, s => {}, out writable)) {
                Same(0, failure); Same(false, file.IsInvalid); Same(!expected.EndsWith("80000000/0"), writable);
            }
        } catch (Win32Exception e) { Same(failure, e.NativeErrorCode); Same(true, e.Message.Contains("(" + failure + ")")); }
        Same(expected, requests.Trim()); Same(results.Length, i); Same(restarts, restarted);
    }

    static void MouseKey(bool sameSession, int bytes)
    {
        var name = "seat-test-" + Guid.NewGuid().ToString("N"); int changes = 0;
        using (var user = WindowsIdentity.GetCurrent())
        using (var server = Pipes.Create(name, user.User))
        using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut))
        {
            var waiting = server.BeginWaitForConnection(null, null);
            client.Connect(2000); server.EndWaitForConnection(waiting);
            var point = BitConverter.GetBytes(853).Concat(BitConverter.GetBytes(291)).ToArray();
            client.Write(point, 0, bytes);
            SeatLink.ReplyToMouseKey(server, sameSession ? (uint)Process.GetCurrentProcess().SessionId : uint.MaxValue,
                (x, y) => { Same(853, x); Same(291, y); changes++; return 2; });
            bool accepted = sameSession && bytes == 8;
            Same(accepted ? 1 : 0, changes);
            if (accepted) Same(2, client.ReadByte());
        }
    }

    static int Main()
    {
        try {
            Names();
            var config = new SeatConfig();
            Same(false, config.Absolute); Same(0, config.MouseKey);
            config.mouse = "absolute"; config.mouseSwitch = "Ctrl+Alt+F9";
            Same(true, config.Absolute); Same(0x30078, config.MouseKey);
            config.@switch = "alt+ctrl+f9"; Same(0, config.MouseKey);
            config.@switch = "Ctrl+Alt+F10"; Same(0x30078, config.MouseKey);
            config.more = new[] { new SeatScreen() };
            Same(false, config.Absolute); Same(0, config.MouseKey);
            config.more = new SeatScreen[0]; Same(true, config.Absolute); Same(0x30078, config.MouseKey);
            foreach (var bad in new[] { "", "F9", "Shift+F9", "Ctrl+bad", "Ctrl+A,B", "Alt+F9+F10", "Ctrl+Ctrl+F9" }) {
                config.mouseSwitch = bad; Same(0, config.MouseKey);
            }
            Same(0x60041, SeatSwitch.Chord("Ctrl+Shift+A"));
            MouseKey(true, 8); MouseKey(true, 4); MouseKey(false, 8);
            Access("C0000000/0", 0, 0, 0);
            Access("C0000000/0 80000000/0", 0, 0, 5, 0);
            Access("C0000000/0 80000000/0", 0, 5, 5, 5);
            Access("C0000000/0 80000000/0", 0, 32, 5, 32);
            Access("C0000000/0", 0, 2, 2);
            Access("C0000000/0 C0000000/0", 1, 0, 32, 0);
            Access("C0000000/0 C0000000/0 80000000/0", 1, 0, 32, 5, 0);
            Access("C0000000/0 C0000000/0 C0000000/0 C0000000/0", 2, 0, 32, 2, 32, 0);
            var busy = new[] { 32 }.Concat(Enumerable.Repeat(new[] { 2, 32 }, 12).SelectMany(pair => pair)).ToArray();
            var shared = string.Concat(Enumerable.Repeat("C0000000/0 ", busy.Length)) + "C0000000/3";
            Access(shared, 12, 0, busy.Concat(new[] { 0 }).ToArray());
            Access(shared, 12, 5, busy.Concat(new[] { 5 }).ToArray());
            Console.WriteLine("Device names, access and mouse mode passed."); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
