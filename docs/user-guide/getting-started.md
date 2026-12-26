# Getting started

Install, connect a cable, and connect using KWP2000 and slow init. Do not write flash until you have a backup of the ECU. [Flashing](flashing.md), [README Limitations](../../README.md#limitations).

If connect fails, see [Troubleshooting](troubleshooting.md).

If slow init succeeds, consider trying fast init instead next time. See [Fast init](#fast-init).

If slow init fails, fast init will likely fail too and is not worth trying. Something else went wrong.

## Install

### Windows

- Download the MSI from the [latest GitHub release](https://github.com/NefMoto/NefMotoOpenSource/releases/latest). The installer is 64-bit and will install to `C:\Program Files\NefMotoECUFlasher\`.
- `ecuflash.exe` and `bin\ecuflash.cmd` are installed in that same folder, and setup adds `NefMotoECUFlasher\bin\` to the machine PATH, so the `ecuflash` command works from any directory.
- The MSI checks for the [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe). The SDK, console runtime, ASP.NET runtime, and .NET 8 Desktop runtime are not enough. The runtime is not bundled in the MSI.
  - An older 32-bit install under Program Files (x86) may be automatically removed on upgrade.

### MacOS and Linux

- Download the matching `ecuflash-*-osx-*.tar.gz` or `ecuflash-*-linux-*.tar.gz` from the same release page (`osx-arm64` / `osx-x64` / `linux-arm64` / `linux-x64`).
- Unpack and run `./ecuflash` from that folder. The archive is self-contained (no separate .NET install).
- See [Cable](#cable) for serial nodes, the `dialout` group, and the Linux FTDI latency timer.
- The MSI and ECUFlasher window are Windows only. `ecuflash` lists FTDI, CH340, and OpenPort cables on MacOS and Linux; see [Cable](#cable).

To build from source instead, see [BUILDING.md](../BUILDING.md).

## Update check

At startup the app checks for a newer release. If one exists, a window shows the release notes.

- **Download MSI** opens the installer in your browser. You install it yourself.
- **View Latest Release** opens the release page.
- **Help -> Check for Updates...** checks now.
- **Help -> Check for Updates at Startup** turns the startup check on or off.

## Cable

You need **either**:

- A dumb-mode K+DCAN or KKL cable: USB-to-serial with an FTDI or CH340 chipset, K-line pass-through to the ECU (no protocol translation), **or**
- A Tactrix OpenPort 2.0 for KWP2000 and bootmode, **or**
- A legacy Ross-Tech HEX-USB or HEX-USB+CAN with Ross-Tech VCP drivers, dumb K-line pass-through, and smart mode disabled - the interface must show up in NefMoto's device list (install VCP per [Ross-Tech](http://www.ross-tech.com/vag-com/usb/virtual-com-port.php) if it does not)

> [!WARNING]
> Ross-Tech HEX-V2 and HEX-NET are not supported. They lack dumb K-line pass-through. Do not use KII-USB. Its pass-through is poor.

FTDI and CH340 both do KWP2000. See [CH340 OK?](troubleshooting.md#faq). Some clone cables fail slow init on either chipset; that is a cable/driver problem, not "CH340 cannot do 5-baud." Enable **Slow init timing log** on the **KWP2000 Settings** tab when diagnosing connect issues. Bootmode baud caveats for CH340: [Bootmode](bootmode.md#baud).

Shopping: any cable that is a USB serial adapter plus a dumb K-line transceiver. No vendor endorsement here.

Many cheap cables labeled **KWP2000** (in particular, black housings with plain black on white text sticker) are FTDI clones. The FTDI drivers that ship with Windows blacklist those chips, so they never show up as a working COM port and will not work with NefMoto. Use a genuine FTDI adapter or a CH340 cable instead.

On MacOS, `ecuflash` opens these cables as serial ports. A genuine FTDI adapter uses the driver built into MacOS and shows up as `/dev/cu.usbserial-*`. A CH340 adapter needs WCH's CH340 DriverKit extension, approved once in System Settings, and shows up as `/dev/cu.wchusbserial*`.

On Linux, the kernel drivers `ftdi_sio` (FTDI) and `ch341` (CH340) create `/dev/ttyUSB*` or `/dev/ttyACM*`. `ecuflash usb` lists those nodes and does not open them. A connect opens the node, which usually requires the `dialout` group.

### OpenPort 2.0

KWP2000 and bootmode. Ground the boot pin by hand. Protocol detail: [OpenPort 2.0](../OpenPort.md).

- Windows: pick the cable in the device list. It may show as a COM port, or as OpenPort 2.0 when Tactrix's driver or WinUSB is bound. If Device Manager shows Code 39, leave `usbser.sys` in place or use the openport-winusb driver. This app does not install Tactrix's 32-bit DLL.
- MacOS: `/dev/cu.usbmodem*`. No driver install and no sudo.
- Linux: `/dev/ttyACM*`. Opening the node usually needs the `dialout` group, or a udev rule for `0403:cc4d`.
- Remove the microSD card if the cable shows up as storage.
- Slow init is the default. If fast init fails, pass `--slow`.

### Linux FTDI

An FTDI adapter on Linux keeps the kernel latency timer at 16 ms. That is how long the adapter may hold a short reply before sending it to the PC. The Windows build sets the same timer to 2 ms when it opens the cable. `ecuflash` on Linux cannot.

Set it to 2 before connecting. Use the tty name from `ecuflash usb`:

```bash
echo 2 | sudo tee /sys/bus/usb-serial/devices/ttyUSB0/latency_timer
```

Unplugging the cable restores 16. To keep 2, write `/etc/udev/rules.d/99-ftdi-latency.rules`:

```text
ACTION=="add", SUBSYSTEM=="usb-serial", DRIVER=="ftdi_sio", ATTR{latency_timer}="2"
```

Reload the rules and replug the cable:

```bash
sudo udevadm control --reload
```

The CH340 driver has no latency timer.

## First launch

The connection controls are at the **top of the window**, not on a tab.

- Protocol combo: **KWP2000** or **Boot Mode** (brick recovery - [Bootmode](bootmode.md); EEPROM write needs Boot Mode - [EEPROM](eeprom.md)).
- Device list: pick the USB serial adapter. **Refresh Devices** if it is missing.
- Connection method: **Slow Init** (default) or **Fast Init**.
- **Connect Slow Init** / **Connect Fast Init** (the button label follows the method).

Tabs after you are connected:

- **KWP2000 Info** - ident and DTCs (**Read ECU Info**, **Read DTCs**, **Read EEPROM Mirror**, **Clear DTCs**)
- **Flashing** - KWP2000 and bootmode read/write ([Flashing](flashing.md))
- **EEPROM** - physical EEPROM read/write. Immo off, lockout reset, and clear `P0602` on a 95040, 95P08, or 95160 image ([EEPROM](eeprom.md)). On KWP2000, **Read EEPROM Mirror** reads the ECU copy ([Read EEPROM Mirror](eeprom.md#read-eeprom-mirror)).
- **KWP2000 Logging** - live variables. It is not [ME7Logger](https://nefariousmotorsports.com/forum/). Hidden when the protocol combo is **Boot Mode**.

### Options if you have issues or are a developer

- **KWP2000 Settings** - address, timings, **Verify cable in dumb mode**, **Slow init timing log**

## Logging and DTCs

**KWP2000 Info:** **Read DTCs**, **Read EEPROM Mirror**, **Clear DTCs**, save/load a DTCs file. Those three buttons stay disabled in a programming session. **Read EEPROM Mirror** does not clear anything. For `P0602` or `P1681`, see [P0602](clearing-P0602.md). `ecuflash kwp info` reads ECU identification. OTP boot reads are in [M5.9.2](../M5.9.2.md). `ecuflash kwp dtc read` and `ecuflash kwp dtc clear` do that read and clear without the window. A trailing FILE writes the info or DTC lines to a file. See [Flashing - Command line](flashing.md#command-line).

**KWP2000 Logging:** live variables while KWP2000 is connected. This is not [ME7Logger](https://nefariousmotorsports.com/forum/). After a flash write, logging stays broken until a complete power cycle ([Ident says RAM program after a write](troubleshooting.md#ident-says-ram-program-after-a-write)).

## Connect with slow init

Slow init is the default. Use it on the bench and in the car unless you already know fast init works on that ECU.

- Wait **at least 2.6 seconds** after a failed attempt before clicking Connect again. The ECU needs that idle time between slow inits.
- In the car, K-line often goes through the cluster. That is slower and less predictable than a direct bench wire. A failed connect there is the handshake, not a bad CH340 chip.
- **Verify cable in dumb mode** is on by default. A failure there usually means the adapter is not in dumb pass-through, TX/RX echo is wrong, or you are using Ross-Tech cable that is not supported or is set to "Boot in intelligent mode".

Slow init and fast init are both supported with FTDI, CH340, and OpenPort 2.0. Automatic fallback from fast to slow is not in every connect path.

## Fast init

Use **Fast Init** when you already know it is reliable on that ECU and cable. It is much quicker. If it fails, switch to **Slow Init** and wait 2.6 seconds. It is more likely to work in a bench environment than in car.

ECUs differ in which address they answer during fast init. Fast init tries one address per connection attempt, and the status log shows each one (`Connecting to address 0x..`). An ECU that ignores the first address connects on a later attempt, a few seconds later. Leave **Connect address** at the default and **Attempts** (Settings tab) at 3 or more. See [KWP2000.md](../KWP2000.md).

## Settings that persist

Saved in `preferences.json` next to the log file:

- Protocol, KWP baud, **Slow Init** / **Fast Init**, **Slow init timing log**
- EEPROM **Backup before write**
- EEPROM chip select, peripheral, and part. The size comes from the part
- **Check for Updates at Startup** and the time of the last startup check

Not saved (reset when you restart the app):

- Connect address, timings, security options, number of connection attempts

**Restore To Defaults** on the Settings tab resets that tab only. It does not change the connect-bar init method or baud. You must be disconnected to use it.

## Bench vs in the car

**In the car:** ignition on as required by the car; engine usually off for programming. Expect cluster traffic on K-line. Prefer slow init. Patience on retries.

With the engine running, slow init stays on the calibration session. To reach the normal session, use fast init or set the slow address to `0x11`. Some ECUs have no `0x01` address, so set slow to `0x11`. [KWP2000](../KWP2000.md).

**On the bench:** direct K-line to the ECU, stable ground and +12 V, adapter in dumb mode.

Typical ME7 K-line is ECU pin 43, which is OBD pin 7. That is not the M5.9.2 OTP-boot pin. Confirm against a pinout for your connector.

**ME7.5 on the bench:** for KWP read/write, pin 121 must be at +12 V. Facing the ECU connector, it is the top right large tab on the small connector, on the same switched +12 V as pins 3, 21, and 62. The app prints this hint when it matters. A connect that works for ident can still fail a programming session if that pin is floating.

![ME7.5 pin 121 on the small connector](../images/me7.5-pin-121.svg)

Bootmode uses the same power rails but sometimes a different latch sample signal pin. See [Bootmode](bootmode.md).

The latch sample signal pin is never accessible from outside the ECU (i.e. the connector).

M3.8.x/M5.9.2 does not have a separate boot mode, instead, it uses KWP for both programming and normal operation. It is selected by the OTP boot pin 43 on the connector, which, while sampled by the CPU, can be steady state. Facing the ECU connector, pin 43 is on the top row of the large block, third from the left of that row.

![M3.8.x/M5.9.2 pin 43 on the large connector](../images/m3-m5-pin-43.svg)

## After you connect

Recommended first action: **KWP2000 Info** -> **Read ECU Info**, or `ecuflash kwp info`. Optionally **Read DTCs**, or `ecuflash kwp dtc read`. That confirms the session without touching flash. A trailing `FILENAME` argument writes those lines to a file. [Flashing - Command line](flashing.md#command-line).

On an M3.8.x/M5.9.2 OTP boot, info still reads the identification. DTC read and clear say that this boot does not support DTC. With pin 43 off, pass `--slow`. [M3.8.x/M5.9.2](../M5.9.2.md).

A first flash action should be a **read** (backup), not a write. Layout selection, BT vs BB, and write recovery: [Flashing](flashing.md) and [Wrong Flash Layout](troubleshooting.md#wrong-flash-layout).

After a KWP write, see [Ident says RAM program after a write](troubleshooting.md#ident-says-ram-program-after-a-write).

## Log file

Session log:

`%AppData%\Nefarious Motorsports\NefMoto VW Audi ME7 Flasher Logger\NefMoto.log`

`%AppData%` is the **roaming** profile folder (`C:\Users\<you>\AppData\Roaming` on current Windows, not `AppData\Local`).

`preferences.json` is in the same folder. Use **Help -> App Log -> Open App Log** or **Open App Log Location** when reporting connect or flash problems. That file is not a data log.

## Next

- [Flashing](flashing.md)
- [EEPROM](eeprom.md)
- [Bootmode](bootmode.md)
- [Troubleshooting](troubleshooting.md)
- [README](../../README.md) - features, limitations, requirements
- [KWP2000.md](../KWP2000.md) - developer notes
