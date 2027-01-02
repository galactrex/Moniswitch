# Moniswitch

**One shortcut moves the monitor, keyboard, and mouse to the other computer.
Windows, Linux, or Mac.**

[![Latest release](https://img.shields.io/github/v/release/galactrex/Moniswitch?label=release)](https://github.com/galactrex/Moniswitch/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/galactrex/Moniswitch/total)](https://github.com/galactrex/Moniswitch/releases)
[![License: GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6)
![Linux](https://img.shields.io/badge/Linux-X11%20%7C%20Wayland-FCC624)
![macOS](https://img.shields.io/badge/macOS-experimental-lightgrey)

**[Try the switch in your browser](https://galactrex.com/products/moniswitch/)** on the product page, no install needed. Guide: [switch monitor input without the buttons](https://galactrex.com/docs/switch-monitor-input-without-buttons/)

Moniswitch is a free, open-source software KVM and DDC/CI monitor input
switcher. It runs on Windows, moves each monitor between HDMI, DisplayPort,
USB-C, DVI, and other reported inputs, and hands the same keyboard and mouse to
whichever computer is now on screen: a Linux PC or a Mac.

Synergy, Barrier, and Input Leap share a keyboard. Moniswitch also moves the
picture, so video and input switch together.

No hardware KVM. No USB switch. No account.

The useful version of the idea is simple: keep every monitor connected, then
choose which computer gets each screen. The buttons can remain behind the
monitor where the manufacturer apparently intended them to become folklore.

## What Moniswitch does

- Finds connected physical monitors and reads their DDC/CI input capabilities.
- Switches each supported display independently with verified MCCS VCP `0x60`
  commands.
- Saves multi-monitor routes and recalls them from the main window or tray.
- Assigns a changeable keyboard shortcut to a two-input quick route.
- Makes the shortcut target explicit by Windows display number and monitor
  model in both the main window and notification-area menu.
- Shares keyboard and mouse between Windows and Linux through Deskflow and
  Waynergy, or between Windows and macOS through the Deskflow client.
- Maps Windows shortcuts onto a Mac, so Ctrl+C still copies.
- Can start with Windows while the Linux user service retries after restarts,
  keeping Input Link available without reopening both tools by hand.
- Streams one Linux desktop to one selected monitor or across the full Windows
  display layout with LAN Canvas.
- Keeps private connection details hidden in the interface by default.
- Runs without telemetry, analytics, an account, an updater, or a cloud service.

Moniswitch does not emulate a monitor input. The monitor must support DDC/CI,
and the second computer still needs a working video cable and signal. Software
can move the door; it cannot convince an unplugged GPU to walk through it.

## Start here

1. Enable **DDC/CI** in each monitor's on-screen menu.
2. Keep the Windows PC connected to every monitor Moniswitch will control.
3. Connect the other computer to an unused HDMI, DisplayPort, USB-C, or DVI
   input on the same monitor.
4. Install the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
   on Windows.
5. Open `Moniswitch.exe`, press **Scan**, choose an input, then press **Route**.
6. Configure **Quick route** if one shortcut should move a display between two
   inputs.

The complete first-run guide is in
[`docs/GETTING-STARTED.md`](docs/GETTING-STARTED.md). If a monitor reports HDMI
but keeps showing DisplayPort, go directly to
[`docs/TROUBLESHOOTING.md`](docs/TROUBLESHOOTING.md). That problem has paperwork.

## Platform support

| Platform | Role | Keyboard and mouse | Clipboard | Status |
|---|---|---|---|---|
| Windows 10 / 11 | Runs Moniswitch, switches the monitors, owns the keyboard and mouse | Shares out | With a Mac | Tested |
| Linux, Hyprland and other wlroots Wayland | Other computer | Waynergy | Off for safety | Tested |
| Linux, X11 desktops | Other computer | Deskflow client | Off for safety | Supported |
| Linux, login screen, KDE Plasma, GNOME | Other computer | System input receiver | Off | Beta |
| macOS | Other computer | Deskflow client | Yes | Experimental |

Moniswitch runs on Windows because that is where the monitor commands come
from. The other computer needs a cable to the monitor and the receiver for its
platform. Nothing else.

## Choose the setup you need

| Setup | Video | Keyboard and mouse | Extra software |
|---|---|---|---|
| Display routing | Physical monitor cables | Stays on each computer | None |
| Display routing + Input Link | Physical monitor cables | Moves between Windows and Linux | Deskflow + Waynergy |
| Display routing + Input Link for Mac | Physical monitor cables | Moves between Windows and macOS | Deskflow on both |
| LAN Canvas | Linux desktop streamed over LAN | Uses Input Link | Sunshine + Moonlight + SSH |

Display routing is the core. Input Link and LAN Canvas are optional and remain
separate so a broken stream cannot take monitor control down with it.

## How it works

| Layer | Job | Connection |
|---|---|---|
| DDC/CI router | Reads and changes physical monitor inputs | Windows GPU to monitor |
| Input Link | Carries keys and pointer events | Encrypted trusted LAN |
| LAN Canvas | Carries a hardware-encoded Linux desktop | Sunshine to Moonlight over LAN |

Monitor discovery runs at launch and when **Scan** is pressed. DDC writes occur
only when a route changes. LAN Canvas starts Sunshine and Moonlight only while
the canvas is live. The normal tray path is event-driven; it does not sit there
interrogating the network for sport.

## Requirements

### Core display routing

- Windows 10 or Windows 11.
- .NET 8 Desktop Runtime.
- A monitor that exposes DDC/CI and MCCS input selection.
- A direct display connection that carries DDC commands. Some docks, adapters,
  capture devices, and KVMs block them.

### Input Link

- Both computers on the same trusted local network.
- Deskflow on Windows.
- Deskflow on X11 Linux, or Waynergy on supported wlroots Wayland compositors.
- Optional pre-login Linux input requires the supplied administrator-installed,
  dedicated `uinput` receiver. It is intended only for trusted private networks.

See [`docs/INPUT-SHARING.md`](docs/INPUT-SHARING.md).

### Input Link for Mac

- Both computers on the same trusted local network.
- Deskflow 1.26 or newer on Windows and on the Mac.
- Accessibility permission for Deskflow on the Mac.

See [`docs/MACOS.md`](docs/MACOS.md).

### LAN Canvas

- Moonlight and OpenSSH Client on Windows.
- Sunshine, systemd user services, a supported hardware encoder, and the
  supplied integration scripts on Linux.
- The current Linux sender integration targets Hyprland.

See [`docs/LAN-CANVAS.md`](docs/LAN-CANVAS.md).

## Install and build

Download the Windows ZIP from
[GitHub Releases](https://github.com/galactrex/Moniswitch/releases/latest), or
build from source with the .NET 8 SDK:

```powershell
dotnet build .\Moniswitch.csproj -c Release
dotnet run --project .\Moniswitch.csproj
```

Create the clean portable Windows bundle and ZIP with:

```powershell
.\tools\Build-Package.ps1
```

The packaging command runs the release privacy gate before it writes the ZIP.
Build artifacts, local settings, credentials, private network addresses, and
machine-specific identifiers are rejected.

## The next version

`src/` holds the rewrite: a new Windows interface that draws your monitors as
they stand on the desk, with the same monitor switching, Input Link and LAN
Canvas behind it. The plan is one Moniswitch for Windows, Linux, and Mac.

It is not released. Switching to a second computer and back has not been tested
yet, so use the latest release for daily work. To build it anyway, you need the
.NET 10 SDK:

```powershell
dotnet build .\src\Moniswitch.App\Moniswitch.App.csproj
```

It works on a copy of your settings, and only one Moniswitch can run at a time.

On Linux and Mac the new version shows your monitors, changes their inputs and
can send your keyboard and mouse to the other computer. The Linux and Mac
packages are previews: [`docs/LINUX.md`](docs/LINUX.md) and
[`docs/MACOS.md`](docs/MACOS.md#the-mac-app-preview) say what works. Build them
with `packaging/linux/build.sh` and `packaging/macos/build.sh`.

## Documentation

- [Getting started](docs/GETTING-STARTED.md)
- [Troubleshooting](docs/TROUBLESHOOTING.md)
- [Windows-Linux input sharing](docs/INPUT-SHARING.md)
- [Windows-Mac input sharing](docs/MACOS.md)
- [Moniswitch on Linux (preview)](docs/LINUX.md)
- [LAN Canvas](docs/LAN-CANVAS.md)
- [Runtime footprint](docs/PERFORMANCE.md)
- [Privacy boundary](PRIVACY.md)
- [Security reporting](SECURITY.md)
- [Official repository policy](CONTRIBUTING.md)

## Privacy

Settings stay under `%LocalAppData%\Moniswitch` on the Windows PC. They are not
bundled with the source or release archive. Private view masks saved route names,
addresses, usernames, device identifiers, and paths while keeping monitor model
names visible so a person can identify the physical display in front of them.

Do not attach raw settings, logs, screenshots, or network output to an issue.
The issue form explains what to redact. The full boundary is in
[`PRIVACY.md`](PRIVACY.md).

## Official repository

Moniswitch is authored, maintained, and released by Galactrex. Bug reports and
feature requests are welcome. The official repository does not accept external
pull requests or publish third-party builds under the Moniswitch name.

The GNU GPL permits forks and modifications. A distributed fork stays under the
same license, with its source available. A fork is allowed to be a fork. It
simply does not become an official release through confidence alone.

## License

Copyright (c) 2026 Galactrex.

Moniswitch is free software: you can redistribute it and modify it under the
terms of the [GNU General Public License, version 3](LICENSE), as published by
the Free Software Foundation. It comes with no warranty, to the extent the law
permits.

Releases up to and including v0.2.0 were published under the MIT License and
keep it. Deskflow, Waynergy, Sunshine, and Moonlight are separate programs under
their own licenses.
