# For AI agents: what this is and how to set it up

second-seat lets a second person work or play at the same Windows 11 PC with their own monitor, keyboard, mouse, sound and
Windows account. [README.md](README.md) explains the design and the limits, [FINDINGS.md](FINDINGS.md) explains why it is built this way.
The steps below work by hand too.

**Nobody keeps the versions in this file up to date.** They are what worked in December 2026, not requirements. For every step
you get a goal, a way to check it, and what usually goes wrong. Look at what the PC already has, get what is missing from its
official source, and if something here no longer matches the world (a new FreeRDP, a renamed package, a moved file), adapt it and
go by the check, not by the letter.

Worked together: Windows 11 Pro 26300.9974 to 26300.10248, Visual Studio 2022 Build Tools, FreeRDP 3.35.0, OpenSSL 3.6.5, zlib 1.3.2.
OpenSSL 4.1.1 builds too; we have not run it.

## 0. Talk to the person first

If `Get-Service Seat` finds a service, the program is already installed, and installing with a new `seat.json` replaces its settings. Ask first.

You are about to install a service that runs as SYSTEM, signs in a second account and takes a keyboard and a mouse away from
Windows while the seat is open. Tell them that, and settle these with them, because you cannot know the answers:

- **Which keyboard and mouse belong to the second seat.** Do not guess from the device list: many mice also show up as keyboards.
  List the devices, ask the person to unplug one, list again. Or open the setup window: the card of the device they touch lights up.
- **Which monitors, which sound outputs and, if they want one, which microphone** belong to it. The monitors should be plugged into the graphics card that will run the
  seat's games: Settings > System > Display > Advanced display names the card of each monitor.
- **Which Windows account** the second person uses. It must be a local account, not the current one, with a non-empty password.
- Do they play games with a kernel anti-cheat? Not tested here, the risk is theirs.

If the wrong keyboard is taken: closing the seat, *Quit the program* in the tray icon (it restarts the `Seat` service, no UAC) or rebooting gives every device back.

**The short way.** If the person just wants it to work, they need no build: `SecondSeatSetup.exe` from github.com/cziberpv/second-seat/releases
asks the same questions in a window and finds the mouse and the keyboard by itself. Then go to step 7. Steps 1 to 6 are for building it yourself.

## 1. Tools

Goal: a C++ compiler, CMake, Ninja, git.

Check: `vswhere.exe -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`
(in `%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`) prints a folder.
Missing: install Visual Studio Build Tools with the "Desktop development with C++" workload, for example through winget. It brings CMake
and Ninja. The C# part needs nothing: it uses the compiler inside Windows (`Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

## 2. FreeRDP

Goal: `freerdp\dist` with `include`, `lib` and `bin`, built from source with our patch.

`get-freerdp.ps1` does steps 1 to 3 with the versions named above; it needs git and 7-Zip. GitHub builds the setup this way too, see `.github\workflows\build.yml`.

1. Unpack a FreeRDP 3.x source release (github.com/FreeRDP/FreeRDP/releases) into `freerdp\freerdp-<version>`.
2. Apply `freerdp.patch` inside it (`git apply` or `patch -p1`). If it does not apply to a newer version, first look whether upstream
   already has the change, then redo it by hand:
   - `libfreerdp/core/childsession.c`, **needed**: the pipe is opened overlapped, but the write passes no `OVERLAPPED`, while a read is
     always pending on the same handle. The write gets its own event and waits with `GetOverlappedResult`.
   - `channels/rdpsnd/client/winmm/rdpsnd_winmm.c`, optional: picks the output device by name. Used only with `ear=0`, the old sound path.
3. Put x64 MSVC builds of OpenSSL and zlib into `freerdp\ssl` as `include`, `lib`, `bin`. Any source will do. We took the conda-forge
   packages `openssl`, `zlib` and `libzlib` for win-64 (their `Library` folder has exactly this layout); vcpkg should do too, we have not tried it.
4. Run `.\build-freerdp.cmd`. It ends with `BUILT` after a few minutes. `'vswhere.exe' is not recognized` on the way comes from Visual Studio's
   own script and is harmless.

Goes wrong: CMake cannot find OpenSSL or zlib (look at the layout of `ssl`), or an option was renamed in a newer FreeRDP (the options in
`build-freerdp.cmd` only switch off what we do not need; drop the one it complains about).

## 3. Build

Run `.\build.cmd`. It ends with `BUILT`. Goal: `dist` with `Seat.exe`, `seatview.exe`, `seateye.exe`, `seatlink.dll` and the libraries,
and `SecondSeatSetup.exe`, which carries all of `dist` inside.

Check that `seatlink.dll` finds everything it needs. `0` means a DLL is missing in `dist`, usually zlib or OpenSSL under another name:

```powershell
Add-Type -Name N -Namespace W -MemberDefinition '[DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);'
[W.N]::LoadLibraryEx("$PWD\dist\seatlink.dll", [IntPtr]::Zero, 8)
```

## 4. The second account

The setup creates it if there is no account with this name. In our test VM the seat opened with a brand-new account right away. If Windows
shows its first-run screens instead, the person signs in to it once the normal way and **signs out**, not just switches back.

## 5. seat.json

The person can run `SecondSeatSetup.exe` and choose everything in its window. To do it without the window, copy `seat.example.json` to `seat.json`
and take the names from the setup itself. It writes one line per device: what it is, its name for `seat.json`, its name for people, and for a monitor its size, place and scale.

```powershell
Start-Process "$PWD\SecondSeatSetup.exe" /list -Verb RunAs -Wait; Get-Content "$env:TEMP\second-seat-setup.log"
```

| Key | Meaning |
|---|---|
| `user`, `password` | The second account. The setup encrypts the password (DPAPI, readable by administrators) and deletes this file. Let the person type it in themselves |
| `monitor` | The seat's main monitor: a unique part of its device path, such as `AOC2790` |
| `size`, `scale` | The seat's resolution and desktop scale in percent. The listed ones are what the monitor has now |
| `devices` | `vid:pid` of the seat's keyboard and mouse, each must match exactly one connected device. For one of two identical devices add `@` and the last part of its USB `InstanceId`: `046D:C534@5&1A2B3C&0&3`. On Bluetooth: `bluetooth:` and the 12 digits of the address |
| `more` | Optional: the other monitors of the seat, a list of `{"monitor": "…", "size": "1920x1080", "scale": 100, "at": "2560,0"}`. `at` is the top left corner in pixels, counted from that of the main one. The second person cannot move them in their Settings: what is here comes back on every open |
| `controllers` | Optional: the seat's game controllers, named like `devices`. While the seat is open they open only for the second account, and all others only for the first. Empty or absent: both seats hear all of them |
| `sound` | A unique part of the output's name, or a list of them: `["Headphones", "Speakers"]`. Empty: the default output of the PC. `[]`: no sound. For outputs with the same name the list gives an identifier, it works too |
| `mic` | Optional: a unique part of the microphone's name. Empty or absent: no microphone in the seat |
| `switch` | Optional: a shortcut such as `Ctrl+Alt+F10` that sends the owner's mouse and keyboard to the seat and back. With it `devices` may be empty or hold only one of the two |
| `mouse`, `mouseSwitch` | Optional: `absolute`, for games such as Roblox where the cursor moves but every click lands in the same spot, and a shortcut such as `Ctrl+Alt+F9` that switches it off and on inside the seat. Only with one monitor in the seat |
| `tune` | Leave `gfx=1 ack=1`. Other values crashed things, see FINDINGS |
| `hold`, `games` | Optional: while one of `games` runs in the seat, the file `hold` exists. For pausing background GPU jobs |

## 6. Install

In the first person's own session, one UAC prompt:

```powershell
(Start-Process "$PWD\SecondSeatSetup.exe" "/quiet `"$PWD\seat.json`"" -Wait -PassThru).ExitCode; Get-Content "$env:TEMP\second-seat-setup.log"
```

It ends with `0` and `installed`, and a tray icon appears. `/quiet` without a file updates the program and keeps the settings; close the seat first.

## 7. Open it and check

The tray icon opens and closes the seat. You can do the same, from the first person's session:

```powershell
function Send-Seat([string]$Command) {
    $pipe = New-Object IO.Pipes.NamedPipeClientStream '.', 'seat', 'InOut'; $pipe.Connect(3000)
    $in = New-Object IO.StreamReader $pipe; $out = New-Object IO.StreamWriter $pipe; $out.AutoFlush = $true
    $in.ReadLine()
    if ($Command) { $out.WriteLine($Command); do { $line = $in.ReadLine(); $line } until ($line -match '^(Open|Closed|Failed)\|') }
    $pipe.Dispose()
}
Send-Seat          # current state: Closed|
Send-Seat open     # ends with Open| after about 10 seconds. Only when closed
Send-Seat close    # signs the second person out, warn them
```

It works when `C:\ProgramData\Seat\service.log` says `open in session N on <monitor>`, `log\show.log` keeps counting `shown` while something
moves in the seat, and the person confirms the rest: their mouse and keyboard act only on the second monitor, sound comes out of the
second headphones. Only a human can check that. Ask.

After `Send-Seat close` the log must say `restored` and `closed`, and the keyboard and mouse must work in the first session again.

## 8. When it does not open

Read `service.log` first, then `log\link.log` and `log\freerdp.log`.

| In the log | Meaning | Do |
|---|---|---|
| `Looking for the monitor`, `Signing in as …`, `Waiting for the desktop`, `Taking the mouse and keyboard`, `Starting input and picture` | The steps, in this order | The last one shows where it stopped |
| `Monitor … not found` | | It is off, or its name in `monitor` or `more` is wrong |
| `Windows keeps … monitors` (`log\send.log`) | The display driver of the child session did not take the layout in `more` | Remove `more` and open again. Please tell us the Windows build |
| `Windows did not let … in, code …` | Windows refused the sign-in | Check the password by signing in normally. If it is right, look at event 226 in *Microsoft-Windows-RemoteDesktopServices-RdpCoreTS/Operational*: `0x80070005` means this Windows build does not allow another user in a child session. Update Windows |
| `… code 0002000c` | Remote Desktop Services do not listen yet | Wait a little after a reboot, try again |
| `The desktop did not appear` | | See step 4 |
| `Windows does not see …`, `found N devices, need exactly one` | `devices` matches none or several | Check the cable, fix the `vid:pid`, or use another device |
| `did not return`, `Windows did not take back` | Windows refused to remove the device, so it still has the UmPass driver. Being unplugged is not a reason: closing then makes Windows forget the driver | Choose *Quit the program* in the tray icon and start *Second seat* from the Start menu. By hand: remove the device in Device Manager, scan for hardware changes |
| `The service is not responding` (tray) | It is not running | `Get-Service Seat`, start it. If `Seat.exe` is gone, Defender took it, see README. Whether to allow it is the person's decision |

`C:\ProgramData\Seat\seat.json` holds the settings after the install and can be edited there while the seat is closed.

Uninstall: Settings > Apps, or `SecondSeatSetup.exe /remove /quiet`. It leaves the account itself and its right to unlock a remote session.

Stuck, or fixed something others will hit too? Open an issue or a pull request at github.com/cziberpv/second-seat and say what you changed.
*Report a problem* in the tray icon, or `Seat.exe report`, puts the versions, the settings and the ends of the logs into `second-seat-report.txt` on the desktop,
without the account names and the name of the PC. Read it and ask the person before posting.

## Working on the code

| File | What it does |
|---|---|
| `SeatService.cs` | The service: the whole open and close sequence, restore after a crash, watching the parts |
| `SeatLink.cs`, `seatlink.cpp` | A process in the first session that connects to the child session through FreeRDP |
| `HidDevice.cs` | Finding the HID parts of a mouse or keyboard, taking them away from Windows and giving them back |
| `SeatInput.cs` | HID reports to RDP input |
| `SeatSwitch.cs` | The shortcut that sends the owner's mouse and keyboard to the seat and back |
| `SeatPads.cs` | Which person may open which game controller |
| `seatview.cpp` | `send` and `show`: the picture, one process per monitor |
| `seatscreens.cpp` | `apart` and `back`: the monitor layout of the PC. Inside the seat: asking its display driver for more monitors |
| `seatsound.cpp` | `hear` and `speak`: the sound |
| `seatmic.cpp` | Inside the link process: records the chosen microphone for the RDP audio input channel |
| `Session.cs` | Starting processes in other sessions, child session calls |
| `SeatDoor.cs`, `SeatTray.cs`, `SeatPause.cs` | The pipe between the service and the tray, the tray icon, the `hold` file |
| `SeatReport.cs` | The file for an issue |
| `SeatSetup.cs` | The setup: installing, `/quiet`, `/remove` |
| `SeatWindow.cs`, `Hardware.cs`, `Sound.cs` | Its window; what it shows and how that becomes `seat.json`; sound levels and the test sound |
| `Version.cs`, `version.rc` | The name and version every file carries. `Version.cs` is the only place to change the number |
| `Lang.cs`, `lang\*.txt` | Translations: one file per language, named after its code (`ru`, `pt`, `zh-Hans`), lines `English = translation`. A new file is all a new language needs. The logs stay English |
| `seateye.cpp` | Test helper: records what arrives inside the seat |
| `tests\input.cmd` | Checks the names of USB and Bluetooth devices. Needs neither the service nor a keyboard |
| `tests\lang.cmd` | Checks the translations: every English sentence in them must still exist in the program |

Whatever the program changes in Windows goes into `changed.json`, and the rights of controllers into `pads.json`, **before** it is changed. That is what makes it safe to crash. Keep it that way.
