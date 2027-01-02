using System;
using System.Collections.Generic;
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

    static void Controllers()
    {
        const string Xbox = "bluetooth:F0F1F2F3F4FB", DualSense = "bluetooth:34885D0A1B2D", Cable = "054C:0CE6@5&1&0&3", Twin = "054C:0CE6@5&1&0&4";
        Same(Xbox, HidDevice.Name(new[] { @"BTHLEDevice\{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02045e_PID&0b13_REV&0509_f0f1f2f3f4fb\c&1c680cd&0&0016", @"BTHLE\Dev_f0f1f2f3f4fb\b&2b36e2f&0&f0f1f2f3f4fb" }));
        Same(DualSense, HidDevice.Name(new[] { @"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6\b&8b3d9ee&0&34885D0A1B2D_C00000000" }));
        Same("054C:0CE6", HidDevice.Shortest(Cable, new[] { Xbox, Cable, Cable })); Same(Cable, HidDevice.Shortest(Cable, new[] { Twin, Cable }));
        Same(true, SeatPads.ForSeat(new[] { Xbox }, Xbox)); Same(false, SeatPads.ForSeat(new[] { Xbox }, DualSense)); Same(false, SeatPads.ForSeat(new string[0], Xbox)); Same(true, SeatPads.ForSeat(new[] { "054C:0CE6" }, Cable));
        Same(true, HidDevice.Virtual(new[] { @"USB\VID_045E&PID_028E\1&79F5D87&0&01", @"ROOT\SYSTEM\0001", @"HTREE\ROOT\0" }));
        Same(false, HidDevice.Virtual(new[] { @"BTHLE\DEV_F0F1F2F3F4FB\4&1&0&F0F1F2F3F4FB", @"BTH\MS_BTHLE\6&1&0&3", @"USB\VID_0A12&PID_0001\5&2&0&7", @"USB\ROOT_HUB30\4&1&0&0", @"PCI\VEN_1022&DEV_15B6\4&1&0&0341", @"ACPI\PNP0A08\0", @"ACPI_HAL\PNP0C08\0", @"ROOT\ACPI_HAL\0000", @"HTREE\ROOT\0" }));
        const string Old = "D:P(A;;FA;;;SY)(A;;FA;;;S-1-5-21-1-2-3-1004)", Own = "D:P(A;;FA;;;SY)(A;;FR;;;WD)";
        Same(null, SeatPads.Before("x", Old, Old).rule); Same(true, SeatPads.Before("x", Old, Old).live.Contains(";;;WD)")); Same(Own, SeatPads.Before("x", Own, Own).rule); Same(Own, SeatPads.Before("x", null, Own).live); Same(null, SeatPads.Before("x", null, null).live);
        Same(null, SeatPads.Before("x", Old.Replace("D:P", "D:"), null).rule); Same(null, SeatPads.Before("x", Old.Replace("S-1-5-21-", "S-1-12-1-"), null).rule);
        var two = new Dictionary<string, string> { { "a", Xbox }, { "b", DualSense } }; var looked = 0; foreach (var none in new[] { null, new string[0] }) new SeatPads(none, 0, 0).Share(() => ++looked > 0 ? two : null, (part, name) => looked++); Same(0, looked);
        var kept = ""; new SeatPads(new[] { Xbox }, 0, 0).Share(() => two, (part, name) => kept += part); Same("ab", kept); Same("since", SeatPads.Advice("since"));
        foreach (var other in new[] { null, "", "\0", "\0STORAGE\\Volume\\1", @"STORAGE\Volume\1", @"SCSI\Disk&Ven_A&Prod_B\1", @"HID\VID_0000&PID_0000\0&0&0&0000" }) Same(false, HidDevice.IsPad(other));
        Same(@"cannot restart USB\VID_045E&PID_0B12\<serial>, codes 23 0", SeatReport.Nameless(@"cannot restart USB\VID_045E&PID_0B12\3039363031, codes 23 0")); Same(@"USB\VID_045E&PID_0B12\5&1&0&3 | OK", SeatReport.Nameless(@"USB\VID_045E&PID_0B12\5&1&0&3 | OK"));
        Same("controller 054C:0CE6@<serial> for", SeatReport.Nameless("controller 054C:0CE6@0123456789ABCDEF0123456789AB for")); Same("[\"054C:0CE6@<serial>\",\"" + Cable + "\"]", SeatReport.Nameless("[\"054C:0CE6@SER-1.2\",\"" + Cable + "\"]")); Same(@"054C:0CE6@5\u00261\u00260\u00263", SeatReport.Nameless(@"054C:0CE6@5\u00261\u00260\u00263"));
        Same("D:P(A;;FA;;;SY)(A;;0x1201bf;;;S-1-5-21-1-2-3-1004)", SeatPads.Only(new SecurityIdentifier("S-1-5-21-1-2-3-1004")));
    }

    static int Main()
    {
        try {
            Names(); Controllers();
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
            Console.WriteLine("Device names, access, controllers and mouse mode passed."); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
