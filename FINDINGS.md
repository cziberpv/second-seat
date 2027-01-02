# What we found

Notes from December 2026, Windows 11 Pro 26300, one home PC and a Hyper-V VM. Most of it is one or two runs, so treat it
as leads, not as laws. Where something is a guess, it says so.

## Child sessions

- `WTSEnableChildSessions(TRUE)` plus a Remote Desktop client in "connect to child session" mode gives a second *active*
  session on a desktop Windows. Remote Desktop does not have to be enabled, `termsrv.dll` stays as shipped.
  [Microsoft's page](https://learn.microsoft.com/en-us/windows/win32/termserv/child-sessions) describes it; the feature is there since Windows 8.
- Only one active child session per PC. It ends when the parent session signs out.
- **It can belong to another user.** The documentation is silent about that. On 26300.9457 it was refused: the logon is
  audited as successful, then the connection drops with `0x80070005` in the RdpCoreTS log (event 226). After KB5132061
  (26300.9974) the same program with the same accounts got in. We do not know which component changed.
- An empty password counts as no password: the `mstscax` control silently signs in the *current* user instead.
- The parent has to make the call itself. SYSTEM in session 0 gets `0x800703F0`, SYSTEM inside the user's session gets
  `0x80070005`. Our service therefore starts a small process in the user's session.
- `WTSGetChildSessionId` also answers only inside the parent session, and `qwinsta` without administrator rights does not list the child.
- A second sign-in of the *same* user runs that user's whole autostart again. Use a separate account.
- After a dropped connection the session comes back locked. Entering a child session needs no special right, **unlocking** it does: without it the lock screen
  says "the user has not been granted the requested logon type". The group *Remote Desktop Users* carries that right, but Windows Home has no such group. Give the
  account `SeRemoteInteractiveLogonRight` itself (`LsaAddAccountRights`), that is enough.
- Desktop scale can be set only by the client, before connecting.

## FreeRDP as the client

The `mstscax` control needs a window on your desktop, and minimizing it stops the picture. FreeRDP 3.35 can connect to a child session without any window:

- `ConnectChildSession` on, `VmConnectMode` on, NLA on, `NegotiateSecurityLayer` off.
- `ExtSecurity` must be **off**. Otherwise HYBRID_EX is negotiated and FreeRDP waits for an Early User Authorization result that a child session never sends.
- After a reboot TermService is "running" a few seconds before it listens. Retry on `0x0002000c`.
- `childsession.c` writes to an overlapped pipe without `OVERLAPPED` while a read is always pending on the same handle, so a
  write can take the completion of that read for its own. Fixed in [`freerdp.patch`](freerdp.patch).
- The link kept growing while a game ran, to 1.1 GB in half an hour and 3 GB in two, and gave nothing back afterwards. `drdynvc` takes
  small packets and the buffers it puts whole frames together in from one pool, first fit, so in time every packet buffer
  becomes as big as a frame. A pool of their own for the frames stops it. Found and fixed by
  [minamidotoplayer](https://github.com/cziberpv/second-seat/pull/9).
- **The client is worth protecting from the owner's own programs.** It knows the second person's password and every key they press, and Windows lets
  programs of one user read each other's memory: an ordinary program found the password in ours four times. The service now starts the client with the
  same user's token raised to high integrity, and reading, writing, threads, handles and changing the permissions are all refused (error 5).
  Give such a process the system's variables and not the user's, or `COR_PROFILER` brings a stranger's code right in.

## Input

| Way in | "Injected" flag in a low-level hook | Median / 99% delay |
|---|---|---|
| `SendInput` inside the session | yes | 0.22 / 0.79 ms |
| RDP input | **no** | 0.51 / 1.00 ms |

- Relative mouse over RDP (`HasRelativeMouseEvent`) works in a child session. With ordinary RDP mouse events, which are
  absolute, the camera in games spins.
- To take a mouse or keyboard away from the first session without a driver of your own, install the inbox `umpass.inf` on its `HID\...` node. That driver does nothing:
  the first session loses the device, the HID interface stays, and `ReadFile` returns the reports. To give it back, remove the node and rescan. `HidP_*` tells what a
  report means, so you need no parser, and USB and Bluetooth look the same. Until 0.1.2 we used `winusb.inf` one floor lower: that is USB only, and you parse everything.
- `HID_Raw_Inst` in `input.inf` looks like the right driver for this, but with it the HID interface of a mouse is gone.
- Open the taken device without sharing, or any program can read the keys.
- The volume keys and the sleep key of a keyboard are separate HID nodes without a driver, and Windows itself keeps them open. Restart the node and try to open it
  first. We win about every second time, and then Windows does not get in.
- Windows switches a wheel that can do it to fine steps and leaves it so. Read the `Resolution Multiplier` feature, or one notch scrolls eight.
- A Bluetooth mouse that falls asleep disappears from Windows and comes back with the same driver, but the old handle is dead: open it again.
- You can test Bluetooth without any Bluetooth hardware: [Bumble](https://github.com/google/bumble) plays the radio, the mouse and the keyboard, usbip plugs it into a VM as
  a USB adapter. Windows wants every LE state supported, and pairs a keyboard only if it can type a code.
- Then key repeat is your job as well: the keyboard does not do it, the Windows driver you have just bypassed did.
- The same goes for the Num Lock and Caps Lock lights. Windows never tells the client what the client's own key press has switched, so set the state once with a
  synchronize event, count the presses and write the lights to the keyboard yourself.
- We tried `usbipd-win` first. After about an hour the PC stopped with `0xD1` in `NETIO.SYS`, inside the filtering of its
  loopback TCP stream. One crash, cause not established. The way above has no network in the path.
- `DEVPKEY_Device_SessionId` assigns an input device to a session without any driver, which is lovely for ordinary sessions.
  With a child session it works halfway: the first session lets go of the device, the child does not pick it up.

## Picture

- RDP itself: 14 fps at 2560×1440. The 30 fps cap is lifted by `DWMFRAMEINTERVAL=15` under
  `HKLM\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations`, for new sessions, without a reboot. That is still not enough for a game.
  The value caps what the seat draws: with 15 a 240 Hz monitor got 65 frames a second, with 4 about 200 (in a VM, drawn by the processor).
- So: Desktop Duplication inside the child session, copy into a `SHARED_NTHANDLE | SHARED_KEYEDMUTEX` texture named in `Global\`,
  open it by name in the first session on the same adapter, present it in a borderless window. In a VM this added 2–3 ms to a 47 ms reference.
  `Windows.Graphics.Capture` refused to capture the monitor there while Explorer was not running.
- Desktop Duplication hands over the mouse pointer separately. You have to draw it.
- The RDP picture still flows and has to be received, even if nobody looks at it:
  - `SuppressOutput` freezes the entire desktop, input included. Its rectangle does not help: `ShareClass::UP_ReceivedPacket` in `rdpserverbase.dll` checks
    the length of the message and uses only the yes or no.
  - Not acknowledging frames is nearly free (0.17 MB/s), but after 80 seconds WoW started to report `GPU Hung`, seven times in a row.
  - Acknowledging at once keeps the encoder busy all the time: 8.4% of a Ryzen 7 3700X for RDP and the link together, at 2560×1440.
  - Acknowledging one frame a second is what works. To Windows it is a slow client, so it encodes one frame a second, and the desktop and Desktop Duplication
    keep their full rate: 0.8%, ten minutes of WoW, no hangs.
  - `DisplayRefreshRate` next to `DWMFRAMEINTERVAL` slows the whole desktop, not just the encoder.
  - The old bitmap path (no graphics pipeline) pushes 40 MB/s and starves the sound.
- After 36 minutes of play TermService crashed in `RDPSERVERBASE.dll`, `CacNx::ProgressiveEntropyEncodeTile+0x13b`. Offering only
  RDPGFX versions 8/8.1 with the THINCLIENT flag makes the server use a different encoder. No crash since.
- A session survives a TermService crash. Start the service, connect again, and the game is still running.
- **A child session starts with one screen, and can get more.** `CConnectionEx::Accept` in `termsrv.dll` (26300) sets the monitor limit to 1 for a child
  session and never asks the `MaxMonitors` policy. But that number only reaches `rdpclip.exe`, the program in the session that answers the client's
  Display Control channel. The display driver does not check it. `rdpclip` opens the interface `{1ca05181-a699-450a-9a0c-de4fbe3ddd89}` of
  `RdpIdd_IndirectDisplay&SessionId_N` and sends the layout with `DeviceIoControl` (`0x80000044`, opcode 10). A program of ours did the same as the seat's
  ordinary user and got three real displays of different sizes in a running session: the mouse crosses them, Desktop Duplication captures each. After a
  reconnect there is one again, so ask again. Undocumented, seen in a VM and with two monitors on an RTX 3080 Ti.
  Since 0.1.4 the program does this. Two things cost us a black monitor: Windows closes a gap between monitors by moving one of them, so the layout
  you asked for is not the one you get, and each Desktop Duplication has to look for its monitor again after every change.

## Sound

- RDP sound comes in 186 ms chunks. With enough buffer not to stutter, that is about 300 ms.
- WASAPI loopback of the "Remote Audio" device *inside* the child session gives clean 10 ms chunks. The RDP sound channel must
  stay open, with a client that throws the data away, or the device does not exist.
- A microphone needs no driver. With the RDP audio input channel (`AUDIO_INPUT`) Windows makes a "Remote Audio" recording device in the child
  session and opens the channel only while a program records. Our speech came out identical on both sides, 18 ms later in the seat, without a gap in 15 s.
- FreeRDP's Windows source for that channel always records the *default* microphone, whatever device name it is given. A source of your own needs no patch:
  `freerdp_register_addin_provider`.
- **The seat can see the real sound devices, and we do not use it.** Connect with `RemoteConsoleAudio` ("play on the remote computer") and the child session
  lists every speaker and microphone of the PC and plays into any of them, with no relay at all. But the first person goes silent, recordings included, and
  stays silent after the seat closes, until the Windows Audio service restarts. `AudioSrvPolicyManager.dll` (26300) keeps one "primary console audio session":
  a new one mutes the old one when the licence allows a single session (`WinStationQueryEnforcementCore`), as every desktop Windows does.

## Two people, one desktop layout

- The second person's monitor still belongs to the first session, so the first person's mouse can wander onto it. Placing that
  monitor so that it touches the others only at a corner stops this: 0 crossings of 63, even with "Ease cursor movement between displays" on.
  Apply the layout without saving it, and Windows itself remembers the old one. Several such monitors go down like stairs, corner to corner.
  Taking one from between the owner's monitors makes Windows close the gap, so read the layout back and repeat until it is what you asked for.
- Programs can still throw the cursor there. Watch for it and put it back.
- The full-screen window of the second seat must be excluded from Aero Peek (`DWMWA_EXCLUDED_FROM_PEEK`), or hovering over a
  taskbar thumbnail blanks the neighbour's game.
- The Snipping Tool dims *all* monitors with a topmost window. Listen for `EVENT_OBJECT_SHOW`, `EVENT_SYSTEM_FOREGROUND` and
  `EVENT_OBJECT_REORDER`, and raise your window again. The neighbour does not notice.
- If nobody touches the first seat's keyboard, Windows turns off all the monitors, including the one with the game. Keep the display awake while the second seat is in use.

## Two Steams

Steam says "I am running" in two places, both one for the whole PC:

- the event `Global\Valve_SteamIPC_Class`, open to everybody. It also means "there is a command for you";
- `HKLM\SOFTWARE\Valve\Steam` and its `WOW6432Node` twin: `SteamPID`, whose client it is, and `TempAppCmdLine`, the command itself.

A `steam.exe` that starts, even from a `steam://` shortcut, looks for the event. If the client in `SteamPID` belongs to another session, it is told to shut down, with its game.
Otherwise the command goes to whoever wakes up first: with two clients up, the second seat's took 3 clicks of the first seat's 8.

What did not work:

- `-master_ipc_name_override=<name>` skips that check, but the client still creates and listens to the same event.
- Refusing the second person the registry key: the Steam service puts the rights back when it starts, and the first Steam does not start at all while the second one is up.
- Windows can give a process object names of its own (`PROC_THREAD_ATTRIBUTE` 19, BNO isolation). It separates `Local\`, but `Global\` still leads outside.

What works: the event's name becomes a symbolic link to `\??\SeatNames\Valve_SteamIPC_Class`. `\??` is the folder of drive letters, and every sign-in has its own.
There `SeatNames` leads to the object names of that person's session, so two ordinary clients ask for the same name and get two events. `SteamPID` is wiped while two people are signed in: without it nobody is told to leave.

- Creating a name does not look into the common `\GLOBAL??`, only opening does. So the link has to be there for every sign-in, and for an administrator twice, before and after the UAC prompt.
  Without it the client gets no event and does not hear `steam://` shortcuts. Somebody who starts Steam through "run as another user" is in that position.
- A name that a running Steam holds cannot be replaced. The service makes the link when the PC starts, before anybody signs in, or waits until Steam is closed.
- The links live as long as the service does. If it restarts, a running Steam does not notice.
- The Steam service (`SteamService.exe`) reads `SteamPID` once, when it starts. No number, and it quits at once: the client says "The Steam Service on your machine requires some maintenance".
  After that it only watches that the process with that number is alive. A client that closes stops it for both.
  So while two people are signed in we start it ourselves, with our own number in `SteamPID` for about two seconds. During those two seconds a click on a Steam shortcut can still close the client it was meant for.

Tried in test machines on Windows 11 Home and Pro with two clients at the sign-in window, and on our PC with two accounts and Factorio in both seats, both from the one ordinary Steam folder.

## One focus for the whole PC

- Windows announces "the focus has moved" (WNF state `0x0d83063ea3bc7875`) with system scope: one process id for all sessions, without saying whose desktop it is.
  Normally only one desktop is live, so nobody notices. With a second seat the two desktops overwrite each other's answer.
- Microsoft's GameInput, which games built with the Xbox tools can use, believes it. Its library reads the mouse inside the game, in the game's own session, and hears it all the time.
  But its service compares the game's process id with that one focus, and mutes every other game. So a click in one seat silences the GameInput mouse in the other until the focus changes there.
  Raw input, DirectInput and the cursor are not affected. Seen with the GameInput 4.1.327 runtime on Windows 11 Home and Pro 26300.10251, with programs built for it and for the older 0.2309.
- GameInput has its own switch for this, input in the background: `BackgroundInput` = 1 (DWORD) in `HKLM\SOFTWARE\Microsoft\GameInputRedist` for every program, or in `...\GameInputRedist\Exe\<name.exe>` for one.
  With it the mouse works in both seats, whoever has the focus. The list with `steam.exe` in `HKLM\SOFTWARE\Microsoft\GameInput` is another thing and did not help.
- The price: a game hears the mouse while another window of the same seat is in front.
- We set it while the seat is open, if GameInput is installed, and put it back after.
- All of the above needs Microsoft's newer runtime (`winget install Microsoft.GameInput`). The GameInput 0.2309 that comes with Windows sees only mice plugged into the PC, so in the second seat it has no mouse at all.
  It can also fail to start there: its service makes one helper per session, and only for sessions that begin while it is running. Normally the first game starts it, which is too late for an open seat: `GameInputCreate` waits 5 s and returns `d0000034`.
- Roblox from roblox.com asks GameInput for gamepads only. It reads the mouse through raw input and window messages. It closes itself in a virtual machine, so it can only be tried on a real PC.
- A click in the second seat reaches a window with the same events as in the first. Two things differ in raw input: `usFlags` is 2 (`MOUSE_VIRTUAL_DESKTOP`) with relative movement, where an ordinary mouse gives 0, and the device has an empty name.
- A game reads the switch once, when it starts. One that was running before the seat was opened stays mute after a click in the other seat, and restarting the GameInput service does not help. It has to be started again.
- A gamepad belongs to nobody. With an Xbox One pad, XInput hears it in both seats, whatever is in front. GameInput and Windows.Gaming.Input hear it only in the window that got the focus last on the whole PC;
  what the switch does to them is not tested.

## The second seat on a phone

- [Sunshine](https://github.com/LizardByte/Sunshine), the portable build, started inside the seat streams that seat. Its mouse and keyboard arrive there and do not touch yours.
  Seen with Sunshine 2026.914 and Moonlight 6.2 in a test machine on Windows 11 Home, with the seat on a virtual monitor and software encoding. The encoder of a graphics card, sound and gamepads are not tried.
- Give it a port of its own if Sunshine also runs in your session.

## Roads we left

- **Two real console sessions.** With a kernel debugger attached to a VM we got two live desktops by intervening in three places in
  `win32k`. Great fun, one run, and nothing you would want to ship.
- **A second session through fast user switching.** The GPU keeps rendering at 60 fps in a disconnected session and a texture even
  reaches the other session, but the game's window is occluded, capture gives nothing and `SendInput` is refused.
- **Our own protocol module.** The child session listener loads its protocol DLL through a COM registration and does not check a
  signature; our logging shim ran inside TermService. It could replace RDP altogether, but we have not learned to talk to `RdpIdd` without `rdpcorets.dll`.
