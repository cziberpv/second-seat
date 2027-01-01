# Build the optional desktop edition on Windows x64

The desktop edition builds independently of the default application. Use a short checkout path without spaces and a writable temporary directory without spaces. The commands below start at the repository root.

## Tools

Install the Visual Studio C++ desktop workload with MSVC, the Windows SDK, CMake and Ninja. The C# build uses the .NET Framework 4.8 compiler included with Windows. Install the stable x64 MSVC Rust toolchain and put Cargo on PATH. The Rust library has no third-party crates.

## Prepare FreeRDP

The desktop edition has its own FreeRDP patch and dependency layout. The repository's top-level dependency script prepares a different version for the default build.

1. Unpack [FreeRDP 3.35.1](https://github.com/FreeRDP/FreeRDP/releases/tag/3.35.1) to `desktop\freerdp\freerdp-3.35.1`. The top-level CMakeLists.txt should be directly inside this folder.
2. Apply the patch from the repository root. It changes child-session writes, audio device selection and dynamic channel fragment buffers.

```powershell
git apply --check --directory=desktop/freerdp/freerdp-3.35.1 desktop/freerdp.patch
if ($LASTEXITCODE) { throw 'Check the FreeRDP version and source path' }
git apply --directory=desktop/freerdp/freerdp-3.35.1 desktop/freerdp.patch
if ($LASTEXITCODE) { throw 'Patch failed' }
```

3. Place the x64 MSVC OpenSSL and zlib headers, import libraries and runtime DLLs in `desktop\freerdp\ssl\include`, `lib` and `bin`. Our build used OpenSSL 3.5.10 and zlib 1.4 with `libcrypto-3-x64.dll`, `libssl-3-x64.dll`, `legacy.dll` and `libz.dll`. Match the names used at link time.
4. Run the dependency build. It installs the patched libraries in `desktop\freerdp\dist`. Our package includes the x64 Microsoft C++ runtimes alongside the three FreeRDP libraries in `dist\bin`. The packaging test checks this exact 24-file layout. Keep unrelated DLLs out of both bin directories.

```powershell
Set-Location desktop
.\build-freerdp.cmd
if ($LASTEXITCODE) { throw 'FreeRDP build failed' }
.\build.cmd
if ($LASTEXITCODE) { throw 'Desktop build failed' }
```

## Verify the build

Start with a clean `desktop\dist` directory. The outputs in `desktop` are `SecondSeatSetup.exe`, `SecondSeatPreview.exe` and `dist`. The preview uses sample data. See the [offline checks](README.md#build-and-verification) and [measurement notes](RESULTS.md). Only use a local account you control for a live test. Keep credentials and machine-specific profiles out of the source tree.

## Working on the code

| File | What it does |
|---|---|
| `SeatLab.cs`, `rust/src` | Isolation checks, explicit per-user service controls and logon verification |
| `SeatService.cs` | The service: the whole open and close sequence, restore after a crash, watching the parts |
| `SeatLink.cs`, `seatlink.cpp` | A process in the first session that connects to the child session through FreeRDP |
| `SeatInput.cs`, `UsbDevice.cs` | Mouse and keyboard: switching to WinUSB and back, HID reports to RDP input |
| `seatview.cpp`, `SeatWindows.h` | `send` and `show`: the picture. `apart` and `back`: the monitor layout |
| `seatsound.cpp` | Audio capture and playback threads in the two media workers |
| `Session.cs` | Starting processes in other sessions, child session calls |
| `ControlCenter.cs`, `ControlClient.cs`, `PanelHost.cs` | Home, inline navigation and service status. Use `tests/control.cmd` for offline routing and save tests. |
| `PanelSave.cs` | One-use edit channel to the matching installed Setup helper. Keep passwords out of logs, command lines and settings JSON. |
| `SeatDoor.cs`, `SeatTray.cs`, `SeatPause.cs` | The pipe between the service and the tray, the tray icon, the `hold` file |
| `SeatSetup.cs`, `SeatDesign.cs` | The setup: the window, `/quiet`, `/remove` |
| `seateye.cpp` | Test helper: records what arrives inside the seat |
| `tests\input.cmd` | Checks how HID reports become keys and buttons. Needs neither the service nor a keyboard |
| `tests\pools.cmd` | Compares stream capacity and payload integrity with the built WinPR library |
