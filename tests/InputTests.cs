using System;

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

    static int Main()
    {
        try { Names(); Console.WriteLine("Device names passed."); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
