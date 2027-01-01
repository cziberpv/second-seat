using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.DirectoryServices.AccountManagement;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Second seat setup")]

class Choice
{
    public string Name, Value, Path; public Size Size; public int Scale = 100;
    public override string ToString() { return Name; }
}

static class Hardware
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Display { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string screen, int index, ref Display display, int flags);
    [DllImport("user32")] static extern IntPtr MonitorFromPoint(Point at, int otherwise);
    [DllImport("shcore")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out int x, out int y);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetRawInputDeviceInfoW(IntPtr device, uint what, StringBuilder text, ref int size);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr security, int how, uint flags, IntPtr template);
    [DllImport("hid", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_GetProductString(Microsoft.Win32.SafeHandles.SafeFileHandle device, StringBuilder text, int bytes);

    static IEnumerable<KeyValuePair<string, string>> Present(string kind)
    {
        using (var found = new ManagementObjectSearcher("SELECT Name, DeviceID FROM Win32_PnPEntity WHERE Status='OK' AND PNPClass='" + kind + "'").Get())
            return found.Cast<ManagementObject>().Select(d => new KeyValuePair<string, string>((string)d["DeviceID"], (string)d["Name"])).ToList();
    }

    public static List<Choice> Sounds() { return Endpoints("{0.0.0.", "The default output of this PC"); }
    public static List<Choice> Microphones() { return Endpoints("{0.0.1.", "No microphone"); }
    static List<Choice> Endpoints(string way, string otherwise) { return Present("AudioEndpoint").Where(d => d.Key.Contains(way)).Select(d => new Choice { Name = d.Value, Value = d.Value }).OrderBy(c => c.Name).Concat(new[] { new Choice { Name = Lang.Of(otherwise), Value = "" } }).ToList(); }

    static string PathOf(Screen screen) { var d = new Display { Size = Marshal.SizeOf(typeof(Display)) }; return EnumDisplayDevicesW(screen.DeviceName, 0, ref d, 1) ? d.Id : ""; }

    public static Screen ScreenOf(Choice monitor) { return Screen.AllScreens.FirstOrDefault(s => PathOf(s).IndexOf(monitor.Path, StringComparison.OrdinalIgnoreCase) >= 0); }

    public static List<Choice> SpareMonitors()
    {
        var all = Present("Monitor").Select(d => d.Key.Split('\\')).Where(id => id.Length == 3).ToList(); var main = PathOf(Screen.PrimaryScreen);
        return all.Select(id =>
        {
            var c = new Choice { Name = id[1], Path = id[1] + "#" + id[2] + "#", Size = new Size(1920, 1080) };
            c.Value = all.Count(other => other[1] == id[1]) > 1 ? c.Path : id[1]; ReadEdid(string.Join("\\", id), c); if (c.Size.Height >= 2160) c.Scale = 150;
            var screen = ScreenOf(c); if (screen == null) return c;
            int x, y; c.Size = screen.Bounds.Size; if (GetDpiForMonitor(MonitorFromPoint(screen.Bounds.Location, 2), 0, out x, out y) == 0) c.Scale = x * 100 / 96;
            return c;
        }).Where(c => main.IndexOf(c.Path, StringComparison.OrdinalIgnoreCase) < 0).OrderBy(c => c.Name).ToList();
    }

    static void ReadEdid(string id, Choice monitor)
    {
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + id + @"\Device Parameters"))
        {
            var e = k == null ? null : k.GetValue("EDID") as byte[]; if (e == null || e.Length < 128) return;
            for (int at = 54; at < 126; at += 18)
                if (e[at] != 0 || e[at + 1] != 0) { if (at == 54) monitor.Size = new Size(e[at + 2] | e[at + 4] >> 4 << 8, e[at + 5] | e[at + 7] >> 4 << 8); }
                else if (e[at + 3] == 0xfc) monitor.Name = Encoding.ASCII.GetString(e, at + 5, 13).Split('\n')[0].Trim() + " (" + monitor.Name + ")";
        }
    }

    public static string InputPath(IntPtr device) { var size = 512; var name = new StringBuilder(size); GetRawInputDeviceInfoW(device, 0x20000007, name, ref size); return name.ToString(); }

    public static string ProductName(string path)
    {
        using (var device = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { var name = new StringBuilder(128); return !device.IsInvalid && HidD_GetProductString(device, name, 254) ? name.ToString().Trim() : ""; }
    }
}

static class Account
{
    [DllImport("wtsapi32")] static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int what, out IntPtr answer, out int size);
    [DllImport("wtsapi32")] static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LogonUserW(string user, string domain, string password, int kind, int provider, out IntPtr token);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);

    static string Ask(int what) { IntPtr answer; int size; if (!WTSQuerySessionInformationW(IntPtr.Zero, Process.GetCurrentProcess().SessionId, what, out answer, out size)) return ""; try { return Marshal.PtrToStringUni(answer); } finally { WTSFreeMemory(answer); } }

    // The administrator who answered the UAC prompt can be someone else.
    public static SecurityIdentifier AtTheScreen()
    {
        const int UserName = 5, Domain = 7; var name = Ask(UserName); if (name == "") throw new Exception("Run the setup from the desktop of the person who owns the first seat.");
        return (SecurityIdentifier)new NTAccount(Ask(Domain), name).Translate(typeof(SecurityIdentifier));
    }

    static List<KeyValuePair<string, string>> Local()
    {
        using (var found = new ManagementObjectSearcher("SELECT Name, SID FROM Win32_UserAccount WHERE LocalAccount=True AND Disabled=False").Get()) return found.Cast<ManagementObject>().Select(u => new KeyValuePair<string, string>((string)u["Name"], (string)u["SID"])).ToList();
    }

    public static string[] Others(SecurityIdentifier owner) { return Local().Where(u => u.Value != owner.Value).Select(u => u.Key).ToArray(); }

    public static void Ready(string name, string password, SecurityIdentifier owner)
    {
        var known = Local().FirstOrDefault(u => u.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (known.Value == owner.Value) throw new Exception("The second seat needs an account of its own, not the one you are using now.");
        if (known.Key == null) Create(name, password);
        IntPtr token; if (!LogonUserW(name, ".", password, 2, 0, out token)) throw new Exception("Windows did not accept this account: " + new Win32Exception().Message + "."); CloseHandle(token);
    }

    static void Create(string name, string password)
    {
        using (var here = new PrincipalContext(ContextType.Machine)) using (var who = new UserPrincipal(here) { SamAccountName = name, PasswordNeverExpires = true })
        {
            who.SetPassword(password); who.Save();
            using (var users = GroupPrincipal.FindByIdentity(here, IdentityType.Sid, "S-1-5-32-545")) { users.Members.Add(who); users.Save(); }
        }
    }
}

// Lies in the owner's Start menu only: the service does not listen to the second person.
static class Shortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory(); void SetWorkingDirectory(); void GetArguments();
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd(); void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    static string Place(SecurityIdentifier owner)
    {
        using (var k = Registry.Users.OpenSubKey(owner.Value + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders")) { var menu = k == null ? null : k.GetValue("Programs") as string; return menu == null ? null : Path.Combine(menu, "Second seat.lnk"); }
    }

    public static void Put(SecurityIdentifier owner, string exe, string arguments)
    {
        var place = Place(owner); if (place == null) return;
        var link = (IShellLinkW)new ShellLink(); link.SetPath(exe); link.SetArguments(arguments); ((IPersistFile)link).Save(place, true);
    }

    public static void Remove(SecurityIdentifier owner) { var place = Place(owner); if (place != null) File.Delete(place); }
}

static class Setup
{
    const string Dumps = @"SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\svchost.exe", Programs = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SecondSeat", Autostart = @"\Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Seat"), Me = Assembly.GetExecutingAssembly().Location, Kept = Path.Combine(Bin, "Setup.exe");
    static readonly string Crash = Path.Combine(Files.Data, "crash"), Settings = Path.Combine(Files.Data, "seat.json");
    static readonly SecurityIdentifier LocalSystem = Sid("S-1-5-18"), Admins = Sid("S-1-5-32-544"), Users = Sid("S-1-5-32-545"), Network = Sid("S-1-5-20");
    static readonly JavaScriptSerializer json = new JavaScriptSerializer();
    public static readonly string Log = Path.Combine(Path.GetTempPath(), "second-seat-setup.log");

    static SecurityIdentifier Sid(string s) { return new SecurityIdentifier(s); }
    static ServiceController Service() { return ServiceController.GetServices().FirstOrDefault(s => s.ServiceName == "Seat"); }
    public static bool Installed { get { return Service() != null; } }
    public static Dictionary<string, object> Read(string path) { return json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path)); }
    public static Dictionary<string, object> Current { get { return File.Exists(Settings) ? Read(Settings) : new Dictionary<string, object> { { "tune", "gfx=1 ack=1" } }; } }
    public static bool KnowsPassword { get { return File.Exists(Path.Combine(Files.Data, "secret")); } }

    static void Run(string exe, string arguments)
    {
        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
        { var said = p.StandardOutput.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception(exe + " " + arguments.Split(' ')[0] + ": " + said.Trim()); }
    }

    static void Allow(string folder, bool alone, params object[] who)
    {
        var rights = alone ? new DirectorySecurity() : Directory.GetAccessControl(folder); if (alone) rights.SetAccessRuleProtection(true, false);
        for (int i = 0; i < who.Length; i += 2) rights.AddAccessRule(new FileSystemAccessRule((SecurityIdentifier)who[i], (FileSystemRights)who[i + 1], InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Directory.SetAccessControl(folder, rights);
    }

    static void Patiently(Action work) { for (int i = 0; ; i++) try { work(); return; } catch (Exception e) { if (i == 20 || !(e is IOException || e is UnauthorizedAccessException)) throw; Thread.Sleep(250); } }

    // The service has just stopped and its process may be exiting right now. Unpack waits until its files are free.
    static void End(Process p)
    {
        try { if (p.MainModule.FileName.StartsWith(Bin, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(10000); } }
        catch (Exception e) { if (!(e is InvalidOperationException || e is Win32Exception)) throw; }
    }

    static void Quiet()
    {
        if (Files.Changed() != null) throw new Exception("The second seat is open. Close it from the tray icon and try again.");
        var service = Service(); if (service != null && service.Status != ServiceControllerStatus.Stopped) { service.Stop(); service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); }
        foreach (var p in Process.GetProcessesByName("Seat").Concat(Process.GetProcessesByName("seatview"))) End(p);
    }

    // The installed Setup.exe carries nothing inside and only changes the settings or removes the program.
    static void Unpack()
    {
        var inside = Assembly.GetExecutingAssembly().GetManifestResourceStream("dist"); if (inside == null) return;
        Directory.CreateDirectory(Bin); foreach (var old in Directory.GetFiles(Bin)) Patiently(() => File.Delete(old));
        using (var zip = new ZipArchive(inside)) foreach (var f in zip.Entries.Where(f => f.Name != "")) using (var from = f.Open()) using (var to = File.Create(Path.Combine(Bin, f.Name))) from.CopyTo(to);
    }

    static void Save(Dictionary<string, object> settings, string password, SecurityIdentifier owner)
    {
        if (password != "")
        {
            var secret = Path.Combine(Files.Data, "secret"); var only = new FileSecurity(); only.SetAccessRuleProtection(true, false);
            foreach (var who in new[] { LocalSystem, Admins }) only.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, AccessControlType.Allow));
            File.Delete(secret); var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.LocalMachine);
            using (var f = new FileStream(secret, FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, only)) f.Write(bytes, 0, bytes.Length);
        }
        File.WriteAllText(Settings, "{\r\n" + string.Join(",\r\n", settings.Where(s => s.Key != "password").Select(s => "  " + json.Serialize(s.Key) + ": " + json.Serialize(s.Value))) + "\r\n}\r\n");
        var rights = File.GetAccessControl(Settings); rights.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.Modify, AccessControlType.Allow)); File.SetAccessControl(Settings, rights);
    }

    // settings == null: only the program is replaced
    public static void Install(Dictionary<string, object> settings, string password)
    {
        var owner = Account.AtTheScreen(); if (settings == null && !File.Exists(Settings)) throw new Exception("Nothing is installed yet, settings are needed.");
        if (settings != null && password != "") Account.Ready((string)settings["user"], password, owner);
        Quiet(); Unpack();
        Directory.CreateDirectory(Files.Log); Allow(Files.Data, true, LocalSystem, FileSystemRights.FullControl, Admins, FileSystemRights.FullControl, Users, FileSystemRights.ReadAndExecute); Allow(Files.Log, false, Users, FileSystemRights.Modify);
        Directory.CreateDirectory(Crash); Allow(Crash, false, Network, FileSystemRights.Modify); if (settings != null) Save(settings, password, owner);
        using (var k = Registry.LocalMachine.OpenSubKey(Dumps)) if (k == null) using (var fresh = Registry.LocalMachine.CreateSubKey(Dumps)) { fresh.SetValue("DumpFolder", Crash); fresh.SetValue("DumpType", 2); fresh.SetValue("DumpCount", 2); }

        var exe = Path.Combine(Bin, "Seat.exe");
        Run("sc.exe", (Installed ? "config" : "create") + " Seat binPath= \"\\\"" + exe + "\\\" service " + owner.Value + "\" start= auto DisplayName= \"Second seat\"");
        Run("sc.exe", "failure Seat reset= 86400 actions= restart/2000/restart/5000/restart/30000");
        using (var k = Registry.Users.CreateSubKey(owner.Value + Autostart)) k.SetValue("Seat", "\"" + exe + "\""); Shortcut.Put(owner, exe, "greet");
        using (var k = Registry.LocalMachine.CreateSubKey(Programs))
        {
            foreach (var v in new Dictionary<string, string> { { "DisplayName", "Second seat" }, { "DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3) }, { "DisplayIcon", exe }, { "Publisher", "second-seat contributors" },
                { "URLInfoAbout", "https://github.com/cziberpv/second-seat" }, { "ModifyPath", "\"" + Kept + "\"" }, { "UninstallString", "\"" + Kept + "\" /remove" }, { "QuietUninstallString", "\"" + Kept + "\" /remove /quiet" } }) k.SetValue(v.Key, v.Value);
            k.SetValue("NoRepair", 1); k.SetValue("EstimatedSize", (int)(Directory.GetFiles(Bin).Sum(f => new FileInfo(f).Length) / 1024));
        }
        Service().Start(); Process.Start("explorer.exe", "\"" + exe + "\"");
    }

    public static void Remove()
    {
        var owner = Account.AtTheScreen(); Quiet(); if (Installed) Run("sc.exe", "delete Seat");
        bool ours; using (var k = Registry.LocalMachine.OpenSubKey(Dumps)) ours = k != null && (string)k.GetValue("DumpFolder") == Crash; if (ours) Registry.LocalMachine.DeleteSubKey(Dumps);
        using (var k = Registry.Users.OpenSubKey(owner.Value + Autostart, true)) if (k != null) k.DeleteValue("Seat", false); Shortcut.Remove(owner); Registry.LocalMachine.DeleteSubKey(Programs, false); StepOut();
        foreach (var folder in new[] { Bin, Files.Data }) if (Directory.Exists(folder)) Patiently(() => Directory.Delete(folder, true));
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool MoveFileExW(string from, string to, int how);

    // A running exe cannot be deleted, but it can be moved out of the folder being deleted.
    static void StepOut()
    {
        if (!Me.Equals(Kept, StringComparison.OrdinalIgnoreCase)) return; const int AfterReboot = 4;
        var aside = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", Path.GetRandomFileName()); File.Move(Me, aside); MoveFileExW(aside, null, AfterReboot);
    }

    [STAThread] static int Main(string[] args)
    {
        var quiet = args.Contains("/quiet"); var remove = args.Contains("/remove"); File.WriteAllText(Log, "");
        try
        {
            Application.EnableVisualStyles();
            if (!quiet && !remove) { Application.Run(new SetupForm()); return 0; }
            if (remove)
            {
                if (!quiet && MessageBox.Show(Lang.Of("Remove Second seat? The Windows account of the second person and their files stay."), "Second seat", MessageBoxButtons.OKCancel) != DialogResult.OK) return 0;
                Remove(); if (!quiet) MessageBox.Show(Lang.Of("Second seat is removed."), "Second seat");
            }
            else
            {
                var file = args.FirstOrDefault(a => !a.StartsWith("/")); var settings = file == null ? null : Read(file);
                Install(settings, settings == null ? "" : (string)settings["password"]); if (file != null) File.Delete(file);
            }
            File.AppendAllText(Log, remove ? "removed" : "installed"); return 0;
        }
        catch (Exception e) { File.AppendAllText(Log, "FAILED " + e); if (!quiet) MessageBox.Show(Lang.Of(e.Message), "Second seat", MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
    }
}

class SetupForm : Form
{
    [StructLayout(LayoutKind.Sequential)] struct Watch { public ushort Page, Usage; public int Flags; public IntPtr Window; }
    [DllImport("user32", SetLastError = true)] static extern bool RegisterRawInputDevices(Watch[] what, int count, int size);
    [DllImport("user32")] static extern int GetRawInputData(IntPtr input, uint what, byte[] data, ref int size, int header);

    readonly TableLayoutPanel table = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Padding = new Padding(18, 14, 18, 14) };
    readonly ComboBox monitor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, sound = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, mic = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, user = new ComboBox();
    readonly TextBox password = new TextBox { UseSystemPasswordChar = true }; readonly Label mouse = new Label(), keyboard = new Label(), said = new Label { AutoSize = true }, about = new Label { ForeColor = SystemColors.GrayText, AutoSize = true, Margin = new Padding(3, 0, 3, 8) };
    readonly Button findMouse = new Button { Text = Lang.Of("Find") }, findKeyboard = new Button { Text = Lang.Of("Find") }, go = new Button { Text = Lang.Of(Setup.Installed ? "Update" : "Install") };
    readonly Dictionary<string, object> settings = Setup.Current; readonly SecurityIdentifier owner = Account.AtTheScreen();
    string mouseId, keyboardId; IntPtr clicked; Label wanted; int moved, movedOwn; bool done;

    static readonly Font Big = new Font(SystemFonts.MessageBoxFont.FontFamily, 15), Usual = new Font(SystemFonts.MessageBoxFont.FontFamily, 10);

    public SetupForm()
    {
        Text = "Second seat"; Font = Usual; AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);

        Wide(new Label { Text = Lang.Of("What belongs to the second person?"), Font = Big, AutoSize = true, Margin = new Padding(3, 0, 3, 10) });
        Row("Monitor", monitor, null); Row("Sound", sound, null); Row("Microphone", mic, null); Row("Mouse", mouse, findMouse); Row("Keyboard", keyboard, findKeyboard); Row("Windows account", user, null); Row("Password", password, null);
        Wide(about); user.TextChanged += (s, e) => Explain();
        var changes = new LinkLabel { Text = Lang.Of("What exactly changes"), AutoSize = true, Margin = new Padding(3, 0, 3, 10) }; changes.LinkClicked += (s, e) => Process.Start("explorer.exe", "https://github.com/cziberpv/second-seat#what-it-changes-in-windows");
        Wide(new Label { Text = Lang.Of("This adds a Windows service that runs as SYSTEM. While the seat is open, it also changes a few Windows settings and puts them back on closing."), AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 10, 3, 0) }); Wide(changes);
        Wide(said); go.AutoSize = true; go.Padding = new Padding(14, 3, 14, 3); go.Anchor = AnchorStyles.Right; table.Controls.Add(go); table.SetColumnSpan(go, 3); Controls.Add(table);

        monitor.DropDown += (s, e) => Fill(monitor, Hardware.SpareMonitors(), null); sound.DropDown += (s, e) => Fill(sound, Hardware.Sounds(), null); mic.DropDown += (s, e) => Fill(mic, Hardware.Microphones(), null); monitor.SelectionChangeCommitted += (s, e) => Flash((Choice)monitor.SelectedItem);
        findMouse.Click += (s, e) => { if (!(e is MouseEventArgs)) clicked = IntPtr.Zero; Find(mouse, "Now move the mouse of the second person, not the one you are holding."); }; findKeyboard.Click += (s, e) => Find(keyboard, "Now press any key on the keyboard of the second person.");
        go.Click += async (s, e) => { if (done) Close(); else await Install(); };

        Fill(monitor, Hardware.SpareMonitors(), Was("monitor")); Fill(sound, Hardware.Sounds(), Was("sound")); Fill(mic, Hardware.Microphones(), Was("mic") ?? ""); user.Items.AddRange(Account.Others(owner)); user.Text = Was("user") ?? ""; if (user.Text == "" && user.Items.Count == 1) user.SelectedIndex = 0; Explain();
        var devices = settings.ContainsKey("devices") ? ((System.Collections.IEnumerable)settings["devices"]).Cast<string>().ToList() : new List<string>();
        mouse.Text = keyboard.Text = Lang.Of("press Find"); if (devices.Count > 0) { mouseId = devices[0]; keyboardId = devices[devices.Count - 1]; mouse.Text = mouseId; keyboard.Text = keyboardId; }
        if (monitor.Items.Count == 0) Say("No second monitor found. Plug it in and switch it on.", true);
    }

    string Was(string key) { return settings.ContainsKey(key) ? settings[key] as string : null; }

    bool Remembered { get { return Setup.KnowsPassword && user.Text.Trim() == Was("user"); } }

    void Explain()
    {
        var name = user.Text.Trim(); var exists = user.Items.Cast<string>().Any(u => u.Equals(name, StringComparison.OrdinalIgnoreCase));
        about.Text = Lang.Of(name == "" ? "Pick a local account, or type a new name and password to create one." : !exists ? "There is no account called " + name + " yet. It will be created with the password you type." : Remembered ? "Leave the password empty to keep the saved one." : "Type the password " + name + " signs in with.");
    }

    void Row(string name, Control what, Button button)
    {
        table.Controls.Add(new Label { Text = Lang.Of(name), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 16, 6) }); what.Width = 400; what.Anchor = AnchorStyles.Left; what.Margin = new Padding(3, 5, 3, 5); table.Controls.Add(what);
        if (button == null) table.SetColumnSpan(what, 2); else { button.AutoSize = true; table.Controls.Add(button); var label = (Label)what; label.AutoEllipsis = true; label.TextAlign = ContentAlignment.MiddleLeft; }
    }

    void Wide(Label label) { label.MaximumSize = new Size(620, 0); table.Controls.Add(label); table.SetColumnSpan(label, 3); }

    void Fill(ComboBox box, List<Choice> choices, string chosen)
    {
        if (box.SelectedItem != null) chosen = ((Choice)box.SelectedItem).Value;
        var same = chosen == null ? null : choices.FirstOrDefault(c => chosen == "" ? c.Value == "" : ((c.Path ?? "") + c.Value).IndexOf(chosen, StringComparison.OrdinalIgnoreCase) >= 0);
        if (same == null && chosen != null) choices.Insert(0, same = new Choice { Name = Lang.Of(chosen + " (off)"), Value = chosen, Path = chosen });
        box.Items.Clear(); box.Items.AddRange(choices.ToArray()); box.SelectedItem = same ?? (choices.Count == 1 ? choices[0] : null);
    }

    void Say(string text, bool bad) { said.Text = Lang.Of(text); said.ForeColor = bad ? Color.Firebrick : SystemColors.ControlText; }

    void Flash(Choice choice)
    {
        var screen = choice == null ? null : Hardware.ScreenOf(choice); if (screen == null) return;
        var sign = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = screen.Bounds, BackColor = Color.FromArgb(24, 60, 40), TopMost = true, ShowInTaskbar = false };
        sign.Controls.Add(new Label { Text = "Second seat", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White, Font = new Font("Segoe UI", 60) });
        var end = new System.Windows.Forms.Timer { Interval = 1500, Enabled = true }; end.Tick += (s, e) => { end.Dispose(); sign.Dispose(); }; sign.Show(this); Activate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e); const int EvenInBackground = 0x100; const ushort Mouse = 2, Keyboard = 6;
        RegisterRawInputDevices(new[] { Mouse, Keyboard }.Select(u => new Watch { Page = 1, Usage = u, Flags = EvenInBackground, Window = Handle }).ToArray(), 2, Marshal.SizeOf(typeof(Watch)));
    }

    void Find(Label what, string how) { wanted = what; moved = movedOwn = 0; if (what == mouse) mouseId = null; else keyboardId = null; what.Text = Lang.Of("waiting…"); Say(how, false); ActiveControl = null; }

    protected override void WndProc(ref Message m) { if (m.Msg == 0xff) Heard(m.LParam); base.WndProc(ref m); }

    // In the find mode the second keyboard must not press the buttons of this window.
    protected override bool ProcessCmdKey(ref Message m, Keys key) { return wanted == keyboard || base.ProcessCmdKey(ref m, key); }

    void Heard(IntPtr input)
    {
        const int Header = 24; var size = 256; var data = new byte[size]; if (GetRawInputData(input, 0x10000003, data, ref size, Header) <= Header) return;
        var isMouse = BitConverter.ToInt32(data, 0) == 0; var device = (IntPtr)BitConverter.ToInt64(data, 8); if (device == IntPtr.Zero) return;
        if (isMouse)
        {
            if ((BitConverter.ToUInt16(data, Header + 4) & 1) != 0 && wanted != mouse) clicked = device;
            if (wanted != mouse) return; const int Enough = 40, HandAway = 4000;
            var way = Math.Abs(BitConverter.ToInt32(data, Header + 12)) + Math.Abs(BitConverter.ToInt32(data, Header + 16));
            if (device == clicked) { if (movedOwn < HandAway && (movedOwn += way) >= HandAway) Say("This is the mouse you pressed Find with. Press Find with another mouse or from the keyboard, then move this one.", true); return; }
            moved += way; if (moved < Enough) return;
        }
        else if (wanted != keyboard) return;
        Found(device);
    }

    void Found(IntPtr device)
    {
        var what = wanted; wanted = null; var path = Hardware.InputPath(device); var id = HidDevice.NameOf(path); var name = Hardware.ProductName(path); what.Text = Lang.Of("press Find");
        if (id == null) Say((name == "" ? "This device" : name) + " is not connected through USB or Bluetooth.", true);
        else if (id == HidDevice.NameOf(Hardware.InputPath(clicked))) Say("This device shares a USB receiver with your own mouse, and the second seat takes the whole receiver.", true);
        else { var air = id.StartsWith("bluetooth:"); if (air && name == "") name = HidDevice.Title(id); what.Text = (name + " (" + (air ? "Bluetooth" : id) + ")").Trim(); Say("", false); if (what == mouse) mouseId = id; else keyboardId = id; }
    }

    static bool Twins(List<Choice> all, Choice one) { return one.Value != "" && all.Count(s => s.Name.Contains(one.Name)) > 1; }

    string Missing(Choice screen, Choice ear)
    {
        if (screen == null) return "Choose the monitor."; if (ear == null) return "Choose the sound output."; if (mouseId == null) return "Find the mouse."; if (keyboardId == null) return "Find the keyboard.";
        if (user.Text.Trim() == "") return "Choose the Windows account."; if (password.Text == "" && !Remembered) return "Type the password. Windows does not let an account without a password in.";
        if (Twins(Hardware.Sounds(), ear)) return "Two sound outputs are called " + ear.Name + ". Rename one in Settings > System > Sound.";
        return Twins(Hardware.Microphones(), (Choice)mic.SelectedItem) ? "Two microphones are called " + mic.Text + ". Rename one in Settings > System > Sound." : null;
    }

    async Task Install()
    {
        var screen = monitor.SelectedItem as Choice; var ear = sound.SelectedItem as Choice; var missing = Missing(screen, ear); if (missing != null) { Say(missing, true); return; }
        if (Was("monitor") != screen.Value) { settings["size"] = screen.Size.Width + "x" + screen.Size.Height; settings["scale"] = screen.Scale; }
        settings["monitor"] = screen.Value; settings["sound"] = ear.Value; settings["mic"] = ((Choice)mic.SelectedItem).Value; settings["user"] = user.Text.Trim(); settings["devices"] = new[] { mouseId, keyboardId }.Distinct().ToArray();
        var secret = password.Text; table.Enabled = false; Say("Installing…", false);
        try { await Task.Run(() => Setup.Install(settings, secret)); done = true; go.Text = Lang.Of("Close"); Say("Done. The icon with two monitors next to the clock (look under ^ too) opens and closes the second seat.", false); }
        catch (Exception e) { File.AppendAllText(Setup.Log, "FAILED " + e); Say(e.Message, true); }
        table.Enabled = true;
    }
}
