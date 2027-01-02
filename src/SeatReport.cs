using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Everything we ask for in an issue, in one file that the person reads before giving it away.
static class SeatReport
{
    const string Issues = "https://github.com/cziberpv/second-seat/issues", RdpEngine = "{5828227c-20cf-4408-b73f-73ab70b8849f}";

    public static void Show()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "second-seat-report.txt");
        File.WriteAllText(file, Lang.Of("Names and passwords are taken out. Attach this file to your issue: " + Issues) + "\r\n" + Nameless(Collect()), new UTF8Encoding(true)); Process.Start("notepad.exe", "\"" + file + "\"");
    }

    static string Collect()
    {
        var all = new StringBuilder();
        Action<string, Func<IEnumerable<string>>> part = (title, lines) =>
        {
            all.Append("\r\n## " + title + "\r\n"); try { foreach (var l in lines()) all.Append(l.TrimEnd() + "\r\n"); } catch (Exception e) { all.Append("could not read: " + e.Message + "\r\n"); }
        };
        part("versions", Versions); part("seat.json", () => File.ReadAllLines(Path.Combine(Files.Data, "seat.json"))); part("Remote Desktop", RemoteDesktop); part("monitors", () => System.Windows.Forms.Screen.AllScreens.Select(s => s.DeviceName + " " + s.Bounds + (s.Primary ? " main" : "")));
        part("graphics cards", () => Ask("SELECT Name, DriverVersion, CurrentRefreshRate FROM Win32_VideoController")); part("mice, keyboards, pens", () => Ask("SELECT Name, DeviceID, Status FROM Win32_PnPEntity WHERE PNPClass = 'Mouse' OR PNPClass = 'Keyboard' OR PNPClass = 'HIDClass'").OrderBy(l => l));
        part("Windows about our programs", () => Events("Application", "*[System[Level <= 3]]", 2000, @"\b(Seat|seatview|SecondSeatSetup)\.exe", 6)); part("Windows about Remote Desktop services", () => Events("System", "*[System[Provider[@Name='Service Control Manager'] and Level <= 3]]", 500, "TermService|UmRdp|Remote Desktop", 6));
        part("refused sign-ins", () => Events("Microsoft-Windows-RemoteDesktopServices-RdpCoreTS/Operational", "*[System[EventID=226]]", 3, "", 3)); part("service.log", () => Tail(Path.Combine(Files.Data, "service.log"), 150));
        foreach (var log in Directory.Exists(Files.Log) ? Directory.GetFiles(Files.Log, "*.log").OrderBy(f => f) : Enumerable.Empty<string>()) part(Path.GetFileName(log), () => Tail(log, Regex.IsMatch(log, @"\\(link|freerdp)\.") ? 60 : 15));
        return all.ToString();
    }

    static IEnumerable<string> Versions()
    {
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            return new[] { "Second seat " + Assembly.GetExecutingAssembly().GetName().Version, "Windows " + k.GetValue("EditionID") + " " + k.GetValue("DisplayVersion") + " " + k.GetValue("CurrentBuild") + "." + k.GetValue("UBR"), "started " + DateTime.Now.AddMilliseconds(-(Environment.TickCount & int.MaxValue)).ToString("dd.MM HH:mm") + ", now " + DateTime.Now.ToString("dd.MM HH:mm") };
    }

    static IEnumerable<string> RemoteDesktop()
    {
        Func<string, string, object> value = (path, name) => { using (var k = Registry.LocalMachine.OpenSubKey(path)) return k == null ? "no key" : k.GetValue(name, "no value", RegistryValueOptions.DoNotExpandEnvironmentNames); };
        yield return "engine: " + value(@"SOFTWARE\Classes\CLSID\" + RdpEngine + @"\InprocServer32", "") + ", " + Load();
        yield return "RDP-Tcp: " + value(@"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp", "LoadableProtocol_Object");
        foreach (var s in Ask("SELECT Name, State, StartMode, ExitCode FROM Win32_Service WHERE Name = 'TermService' OR Name = 'UmRdpService' OR Name = 'SessionEnv'")) yield return s;
        foreach (var s in new[] { "TermService", "UmRdpService", "SessionEnv" }) yield return s + ": " + value(@"SYSTEM\CurrentControlSet\Services\" + s + @"\Parameters", "ServiceDll");
        foreach (var f in new[] { "termsrv.dll", "rdpcorets.dll", "umrdp.dll" }) { var v = FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory, f)); yield return f + " " + v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart; }
    }

    // Without administrator rights a healthy engine answers "access denied": it is there and refuses us.
    static string Load()
    {
        const int Denied = unchecked((int)0x80070005);
        try { Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(RdpEngine))); return "loads"; }
        catch (Exception e) { return Marshal.GetHRForException(e) == Denied ? "loads" : e.Message; }
    }

    static IEnumerable<string> Ask(string query) { using (var found = new ManagementObjectSearcher(query)) foreach (ManagementObject o in found.Get()) yield return string.Join(" | ", o.Properties.Cast<PropertyData>().Select(p => p.Name + " " + p.Value)); }

    static IEnumerable<string> Events(string log, string query, int look, string about, int take)
    {
        using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = true }))
            for (EventRecord e; look-- > 0 && take > 0 && (e = reader.ReadEvent()) != null;) using (e) { var text = Told(e); if (!Regex.IsMatch(text, about, RegexOptions.IgnoreCase)) continue; take--; yield return e.TimeCreated + " " + e.Id + " " + Regex.Replace(text, @"\s+", " "); }
    }

    static string Told(EventRecord e)
    {
        string text; try { text = e.FormatDescription(); } catch (EventLogException) { text = null; }
        return text ?? e.ProviderName + " " + string.Join(" ", e.Properties.Select(p => p.Value));
    }

    static IEnumerable<string> Tail(string file, int lines)
    {
        using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) { var all = r.ReadToEnd().TrimEnd().Split('\n'); return all.Skip(Math.Max(0, all.Length - lines)).ToArray(); }
    }

    internal static string Nameless(string text)
    {
        string other; try { other = Files.Config().user; } catch (Exception) { other = null; }
        foreach (var name in new[] { new[] { other, "<second person>" }, new[] { Environment.UserName, "<owner>" }, new[] { Environment.MachineName, "<PC>" } }) if (!string.IsNullOrEmpty(name[0])) text = Regex.Replace(text, @"(?<!\w)" + Regex.Escape(name[0]) + @"(?!\w)", name[1], RegexOptions.IgnoreCase);
        // Twelve digits are a Bluetooth address, unless a dash stands before them: that is the end of a GUID.
        text = Regex.Replace(text, @"(?<![0-9a-f-])[0-9a-f]{12}(?![0-9a-f])", "<address>", RegexOptions.IgnoreCase);

        return Regex.Replace(text, @"(?<=\b[0-9a-f]{4}:[0-9a-f]{4}@|\bUSB\\VID_[0-9a-f]{4}&PID_[0-9a-f]{4}\\)[^&\\\s"",]+(?![^\s"",])", "<serial>", RegexOptions.IgnoreCase);
    }
}
