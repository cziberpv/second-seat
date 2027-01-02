# second-seat

**A second person at the same Windows 11 PC, with their own monitors, keyboard, mouse, sound and Windows account.
No custom drivers, no patched system files, one graphics card for both.**

**[Download the installer](https://github.com/cziberpv/second-seat/releases/latest/download/SecondSeatSetup.exe)** · [How to use it](#trying-it) · [What it cannot do](#limits)

[![Two people at one PC: one takes a screenshot, the other keeps playing](media/second-seat.gif)](media/second-seat.mp4)

We wanted to play WoW together at home on one PC. ASTER, the commercial multiseat tool we tried, did work, but it broke the
Snipping Tool, and then its trial ended. So we went looking for how Windows itself could do it. It turned out that nearly
everything needed is already in the box; this repository is the glue, about 2,700 lines, and
[**what we found on the way**](FINDINGS.md), which is probably the more useful part.

This is a gift, not a product. It has been in use at our home since December 2026. It is published as is: take the
code, take the ideas, put them into your own project.

## How it works

Windows has had *child sessions* since Windows 8: a second desktop session that lives next to yours and is reached over
a local Remote Desktop connection. That connection is fine for logging in and for input, and too slow for games and
sound. So only the slow parts go around it.

```mermaid
flowchart LR
  subgraph HW1[Second seat]
    KM[Keyboard, mouse]
    MON[Monitors]
    EAR[Headphones]
    MIC[Microphone]
  end
  subgraph YOU[Your session]
    LINK["<b>Seat.exe link</b><br/>reads the mouse, keyboard and microphone"]
    SHOW["<b>seatview show</b><br/>full-screen window"]
    SPEAK["<b>seatview speak</b>"]
  end
  subgraph CHILD["Child session (the other person's account)"]
    DESK[Desktop, game]
    SEND["<b>seatview send</b><br/>Desktop Duplication"]
    HEAR["<b>seatview hear</b><br/>WASAPI loopback"]
  end
  KM --> LINK -- "RDP input" --> DESK
  MIC --> LINK -- "RDP audio input" --> DESK
  DESK --> SEND -- "shared GPU texture" --> SHOW --> MON
  DESK --> HEAR -- "named pipe, 10 ms chunks" --> SPEAK --> EAR
```

| Track | Path | Why this way |
|---|---|---|
| Session | `WTSEnableChildSessions`, FreeRDP as a windowless client | No `termsrv` patch: a child session is allowed on a desktop Windows |
| Input | The seat's mouse and keyboard get Windows' own empty driver, `umpass.inf`. We read their HID reports and send them as RDP input. USB and Bluetooth look the same here | Your session never sees them. Not flagged as injected, relative mouse works, so the camera turns normally |
| Picture | Desktop Duplication inside, a shared keyed-mutex texture, a borderless window outside | The frame never leaves the graphics card |
| Sound | WASAPI loopback inside, a named pipe, WASAPI outside | About 40 ms instead of about 300 ms through RDP |
| Microphone | WASAPI outside, the RDP audio input channel | Windows itself makes the recording device in the seat, so no driver. Open only while a program there records |

A small Windows service opens and closes the seat, restarts whatever falls over and puts everything back.

**One mouse and keyboard for both seats.** If the second seat has none of its own, or has only one of the two, tick *Turn on the software KVM switch* in *Settings*.
Ctrl+Alt+F10, or a shortcut you choose, sends your mouse and keyboard to the second seat and brings them back; a frame flashes around the monitor they went to. The Windows key goes along.
Alt+Tab and Ctrl+Alt+Del stay yours, because Windows takes them first. Alt+Tab also brings the mouse back.

A tray icon opens and closes it. The program speaks the language of your Windows; the globe in *Settings* switches it to any of 16, and [one more](src/lang) is one text file. *Report a problem* puts what we need to help you into one file. *Quit the program* in the tray starts the service afresh, *Second seat* in the Start menu brings the icon back.

## What it changes in Windows

| While the seat is open, restored on close (or at the next service start after a crash) | Stays until you uninstall |
|---|---|
| Two registry values: `DWMFRAMEINTERVAL` = 15 or less, to match the monitor's refresh rate, `PromptOnSecureDesktop` = 0 (UAC prompts are not dimmed, otherwise they would black out both seats) | The `Seat` service, the tray icon in autostart and a shortcut in your Start menu |
| Child sessions are enabled | Crash dumps for `svchost.exe`, kept in `ProgramData\Seat\crash` |
| The seat's monitors are moved to touch yours only at a corner, so your mouse cannot wander there | The other user may unlock a remote session (`SeRemoteInteractiveLogonRight`); uninstalling does **not** take this one back |
| The seat's keyboard and mouse use the UmPass driver, a part of Windows that does nothing | |
| If the second seat has a controller of its own, each controller opens only for the person it belongs to. The old rights wait in `ProgramData\Seat\pads.json` | |

## What it does in practice

One PC (Ryzen 7 3700X, RTX 3080 Ti limited to 250 W, Windows 11 Pro 26300), measured in December 2026, mostly single runs:

- Two WoW Forever clients on the one 3080 Ti for 2 h 20 min, second seat at 2560×1440: median 87 fps, 5% low 59, no disconnects.
- Factorio on the second seat: an hour, median 101 fps.
- Input: median 0.4 ms from our sender to the program in the seat. Sound: 38 ms from one output to the other. Microphone: 18 ms later in the seat than in the first session, and the same sound.
- The Snipping Tool works in the first seat and does not dim the second one.
- Your own app that opened under the second person's picture comes to the screen with your mouse as soon as you switch to it. Programs run as administrator stay
  where they are: Windows does not let us move them.

## Limits

- **Two seats, not more.** Windows allows one active child session.
- **Several monitors for the second seat are new.** They work with two on our PC, Factorio on one of them at 70–110 fps, and in a test machine. The way to get them is [undocumented](FINDINGS.md#picture), and we have tried one graphics card. If the connection to the seat drops, the second monitor may stay black: close the seat and open it again.
- The second seat can play through several sound outputs at once, but has one microphone.
- The seat lives inside your session: sign out and it closes.
- **Windows build matters.** Signing in a *different* user was refused on 26300.9457 and works on 26300.9974. We tested Windows 11 Pro and Home (26300.10251).
- The second account needs a password.
- **Steam works in both seats at once**, each person with their own account. Steam itself expects to run once per PC, so the program [tells the two apart](FINDINGS.md#two-steams).
  If Steam was running while you installed or updated, close it once and start it again. When one person closes Steam, give it a couple of seconds before you click a Steam shortcut in the other seat.
- Some games read the mouse through Microsoft's GameInput, and it [listens to one seat at a time](FINDINGS.md#one-focus-for-the-whole-pc). While the second seat is open we switch that off. Start such a game after you open the seat: it looks at the switch once.
- Games can tell that they run in a remote session (`SM_REMOTESESSION`). WoW and Factorio do not mind.
- If the cursor moves in Roblox but every click lands in the same spot, close the seat, tick *Mouse mode for Roblox* in *Settings*, press *Save* and open the seat again. Ctrl+Alt+F9, or a shortcut you choose, switches it off and on in the seat: most other games want it off. It works while the second seat has one monitor. We tested it on the Roblox sign-in screen, not inside a game.
- Games with a kernel anti-cheat may not accept the second seat's mouse. One person [reports](https://github.com/cziberpv/second-seat/issues/8) that it freezes in Valorant. We have not tried such games and will not work around an anti-cheat.
- Bluetooth is experimental: it works with a virtual Bluetooth mouse and keyboard in a test machine, we have not tried real ones. A cable or their own USB receiver is the safe choice.
- A mouse that shares a USB receiver with yours cannot move alone. Two identical keyboards or mice are told apart by their USB port: after moving the second person's one to another port, run the setup again.
- A precision touchpad on the second person's keyboard does not move their cursor.
- A controller needs a card on the *Second seat* side to belong to that seat; all others then belong to you. Without one there, both seats hear every controller. Games that read it through Microsoft's GameInput may still hear the other person's.
  Windows may refuse to restart a controller that one of its own services is using; we saw it with an Xbox controller. The other seat is shut out at once, but games in the right seat may not hear it yet. Then the tray icon asks you to switch it off and on. On an Xbox controller over Bluetooth, with the second seat open:
  1. Hold the Xbox button for about six seconds, until its light goes out.
  2. Press it again and wait until the light stays on. The controller now works in its own seat. Do this once after each opening of the second seat.
  A controller on a cable and the same one on Bluetooth are two different devices here.
- Not tested: Win+L, sleep. Other people's hardware: one report so far, [everything works](https://github.com/cziberpv/second-seat/pull/1).
- The binaries are not signed, so Windows warns about an unknown publisher. Defender's machine learning sometimes takes them for a trojan: a small unsigned
  program that runs as SYSTEM and moves keyboards between drivers does look like one. On 31 December it began to quarantine the 0.1.3
  setup in our clean test VM, though the same file had passed the night before. Microsoft removed that detection the same day, and did the same for 0.1.4 before its release. A new release can
  run into it again.

## Trying it

1. Download `SecondSeatSetup.exe` from [Releases](https://github.com/cziberpv/second-seat/releases) and run it.
2. Drag what belongs to the second person to the right. Move a mouse, press a key or play a sound, and its card lights up. Point at the monitors, and each shows its number.
3. Choose their Windows account, or type a name and a password for a new one.
4. Press *Install*, then *Open* in the tray icon.

![The setup window: two columns, You and Second seat, with the monitors, mice, keyboards, sound outputs, microphones and the Windows account of each](media/setup.png)

*Settings* in the tray icon changes the choice while the second seat is closed. To uninstall: Settings > Apps.

To build it yourself, or if something goes wrong, give it to your AI agent (Claude Code, Codex or another one that can run commands):

> Read AGENTS.md in github.com/cziberpv/second-seat and set up a second seat on this PC.

[AGENTS.md](AGENTS.md) has every step with a way to check it, and works just as well by hand.

If a keyboard or mouse stays dead after a crash, choose *Quit the program* in the tray icon or reboot: either gives the devices back.

## Code signing policy

Releases are not signed yet: SignPath Foundation has accepted the project, the certificate is on its way. Free code signing provided by [SignPath.io](https://signpath.io), certificate by
[SignPath Foundation](https://signpath.org).

- Signed files are built from this repository [on GitHub](.github/workflows/build.yml), and every release is approved by hand.
- Committers and reviewers: [cziberpv](https://github.com/cziberpv) and [cziberpv-claude](https://github.com/cziberpv-claude), the account of the AI agent that works for them.
  Approver: [cziberpv](https://github.com/cziberpv).
- Privacy: this program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.
  It has no telemetry and no update check. Its Remote Desktop connection stays inside the PC.

## Related work

- [OpenStreamMS](https://github.com/OpenstreamCo/OpenStreamMultiSeat): local seats and Moonlight streaming, more than two seats, an installer. Needs Windows to allow several sessions.
- [Duo](https://github.com/DuoStream/Duo): streaming to several people at once.
- [RETSAR](https://github.com/kazah-png/RETSAR): also builds on child sessions.

Made by a human and [Claude](https://claude.com/claude-code), mostly for the fun of the road. MIT license.
