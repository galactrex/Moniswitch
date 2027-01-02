# Moniswitch on Linux

> **Preview.** The app shows your monitors and changes their inputs from Linux.
> It can also send your keyboard and mouse to the other computer. Nobody has
> tested these packages on a desk with real monitors yet.

## Install

Moniswitch talks to monitors through [ddcutil](https://www.ddcutil.com), a
separate free program. You need a 64-bit Intel or AMD computer.

**Debian and Ubuntu.** The package brings ddcutil along:

```sh
sudo apt install ./Moniswitch-*-linux-x64.deb
```

**Everything else.** Install `ddcutil` with your package manager, then unpack
the `.tar.gz` and run this inside it, without `sudo`:

```sh
sh install.sh
```

`sh install.sh --uninstall` removes it again and keeps your settings.

## Set it up

1. Turn on **DDC/CI** in the menu of each monitor.
2. Open Moniswitch. Right-click a cable to say which computer is on it.
3. Click a screen to change its computer.

Closing the window leaves Moniswitch in the tray. GNOME has no tray without an
extension. Open Moniswitch from the app menu again to get the window back.

## Shortcut

The desktop listens for the shortcut, not Moniswitch. **Settings** shows the
command to use. In Hyprland, for example:

```ini
bind = CTRL ALT, M, exec, moniswitch --swap
```

GNOME and KDE have custom shortcuts in their keyboard settings. The command
swaps the picture on the main screen. With keyboard sharing on, your keyboard
and mouse go with it.

## Send your keyboard and mouse

Plug them into this computer. The other one can run Windows, macOS or Linux.
This works on Hyprland, Sway, KDE and every X11 desktop. GNOME on Wayland does
not let an app hold the keyboard, so choose the X11 session there.

1. Open **Settings**, **Keyboard sharing**, say what the other computer runs and
   turn on sharing. If this computer has a firewall, allow TCP port 24800 from
   your own network.
2. Install [Deskflow](https://deskflow.org) on the other computer. Set it to use
   another computer's keyboard and mouse, and enter the address of this one.
   Leave TLS on. On Hyprland and Sway use Waynergy with a certificate in
   `tls/cert` instead.
3. Deskflow shows a fingerprint. Compare it with **Copy pin** in Moniswitch.
4. Moniswitch says which computer is asking. Choose **Allow this computer**.
5. Under **General**, set **Shortcut to come back** to the keys your desktop
   uses for the command above.

The shortcut now moves the picture and your keyboard together. If a monitor does
not answer on the way back, press the shortcut again. Your keyboard then comes
back without the picture. It also comes back when the connection drops.

Your typing is encrypted on the way, and Moniswitch never writes it down. The
clipboard is not shared.

## Receive a keyboard

If the keyboard is plugged into the other computer, leave sharing off here. This
computer only needs the receiver. [Windows and Linux input
sharing](INPUT-SHARING.md) explains it for a Windows PC that sends.

## When no monitor is found

- **Linux has not loaded i2c-dev.** Run `sudo modprobe i2c-dev`. To load it at
  every start, put the word `i2c-dev` in `/etc/modules-load.d/i2c-dev.conf`.
- **Your account has no permission.** Most ddcutil packages give access to the
  person at the screen. Log out and in once after you install it. If that is not
  enough, add yourself to the `i2c` group.
- **Still nothing.** Run `ddcutil detect`. If it does not list the monitor,
  Moniswitch cannot reach it either. Docks and adapters often block DDC/CI.
