# NefMoto ME7 ECU Flasher

Open-source tool for reading, writing, and tuning VW/Audi ME7 ECUs via KWP2000

## Documentation

- [Docs index](docs/index.md)
- [Getting started](docs/user-guide/getting-started.md) — install, cable, first connect
- [Flashing](docs/user-guide/flashing.md) — KWP read/write, layouts, command line
- [EEPROM](docs/user-guide/eeprom.md) — EEPROM tab, immo off, lockout, `P0602`
- [Bootmode](docs/user-guide/bootmode.md) — bootstrap connect and flash
- [Troubleshooting](docs/user-guide/troubleshooting.md)

## Features

### Communication Protocols

- **KWP2000** (ISO 14230) - Full support for diagnostic and programming operations
- **KWP1281** - Legacy protocol support for older ECUs
- **Boot Mode** - Connection, ECU information reading, register access, flash read/write (ME7/Simos3/EDC15; C167 loader), and SPI EEPROM read/write (95040 on ME7.1/ME7.5, 95P08 and 95160 on ME7.1.1). Layout auto-detect from device ID. Bootmode implementation is derived from [C167BootTool](https://github.com/EcuProg7/C167BootTool) (ME7BootTool.py). M5.9.2 is an 80C196 ECU and does not answer this loader.

### Connection Methods

- **Slow Init** - The default. More reliable across multiple environments. Connect address `0x01` (default, works everywhere) or `0x11` (direct KWP2000, about twice as fast on ECUs that support it). [Which connect address](docs/user-guide/getting-started.md#which-connect-address)
- **Fast Init** - Connects much faster. Use this when you know it works reliably.

### ECU Operations

- Read and write flash memory with verification
- Read and write physical SPI EEPROM in bootmode (95040 on ME7.1 / ME7.5, 95P08 and 95160 on ME7.1.1), including immo off. Lockout reset and clearing the `P0602` flag use the 512-byte map on a 95040, a 95P08, or a 95160
- Erase flash sectors
- Read ECU identification information (KWP2000 and Bootmode)
- Bootmode ECU information: Device ID, CPU family, system registers (SYSCON, BUSCON, ADDRSEL), memory status
- Read and clear diagnostic trouble codes (DTCs)
- `ecuflash` reads and writes flash, reads KWP and boot-mode identification, reads and clears DTCs, turns immo off or clears lockout in boot mode, and can software-reset a boot-mode ECU. [Command line](docs/user-guide/flashing.md#command-line)
- Extended data logging
- Memory layout validation
- Checksum calculation and verification

### Supported Hardware

- **Dumb-mode K+DCAN or KKL cable** — one unit with USB-to-serial (FTDI or CH340 chipset) and K-line pass-through to the ECU (no protocol translation)
  - KWP2000 slow init and fast init (same per-bit break timing for slow init on both chipsets)
  - Bootmode
- **Tactrix OpenPort 2.0** — KWP2000 and bootmode on Windows, macOS, and Linux. Ground the boot pin by hand. [Getting started — Cable](docs/user-guide/getting-started.md#cable)
- **Legacy Ross-Tech** — discontinued HEX-USB or HEX-USB+CAN only; see [Requirements](#requirements)
- Some clone adapters or drivers may fail slow init — enable **Slow init timing log** in KWP2000 settings. Fake FTDI **KWP2000**-labeled cables are blacklisted by stock Windows FTDI drivers. [Getting started — Cable](docs/user-guide/getting-started.md#cable)

## Limitations

### USB Adapters (KWP2000)

- Slow init uses per-bit break timing (not a single low-baud UART frame). Validated on ME7.1 and ME7.5 bench with FTDI and CH340. [Getting started](docs/user-guide/getting-started.md#connect-with-slow-init)
- Clone or poor-quality adapters may fail slow init on either chip type; **Slow init timing log** helps compare timing. Fake FTDI chips in cables labeled **KWP2000** are blacklisted by stock Windows FTDI drivers. [Troubleshooting](docs/user-guide/troubleshooting.md#slow-init-fails)
- In-car K-line (cluster) is not the same as bench. [Getting started](docs/user-guide/getting-started.md#bench-vs-in-the-car)

### Bootmode

- Prefer **57600** or **38400**. 9600/19200 may fail non-deterministically on CH340. **124800** after you have verified it. [Bootmode](docs/user-guide/bootmode.md#baud), [issue #44](https://github.com/NefMoto/NefMotoOpenSource/issues/44)

### Platform

- The ECUFlasher window and the MSI are Windows only. [Getting started](docs/user-guide/getting-started.md#install)
- `ecuflash` opens FTDI, CH340, and OpenPort 2.0 cables on macOS and Linux. `ecuflash usb` lists them and does not open the node. macOS FTDI uses the built-in driver (`/dev/cu.usbserial-*`); macOS CH340 needs WCH's DriverKit extension (`/dev/cu.wchusbserial*`); OpenPort uses `/dev/cu.usbmodem*`. Linux uses the kernel `ftdi_sio` and `ch341` drivers (`/dev/ttyUSB*` or `/dev/ttyACM*`) and `cdc_acm` for OpenPort (`/dev/ttyACM*`). Opening the node usually requires the `dialout` group. On Linux, set the FTDI latency timer to 2 ms. The kernel default is 16. [Getting started — Cable](docs/user-guide/getting-started.md#cable)

### ECU Support

- **ME7.x** — primary target; full KWP2000 and bootmode. Most flash chips are 29F800BB (1MB) or 29F400BB (512KB). [Flashing](docs/user-guide/flashing.md#layout)
- **Fast init** — tries several ECU addresses, one per connection attempt ([issue #123](https://github.com/NefMoto/NefMotoOpenSource/issues/123)). Works on the ME7.1 and ME7.5 bench units. An ECU that ignores the first address connects a few seconds later. [Getting started](docs/user-guide/getting-started.md#fast-init), [KWP2000.md](docs/KWP2000.md)
- **M5.9.2** — 80C196. Boot Mode does not connect. Use KWP2000. Write needs pin 43 at +12 V. Read needs pin 43 off +12 V. [Bootmode](docs/user-guide/bootmode.md#m592)
- **Simos 3.x / EDC15** — bootmode flash (layout auto-detect). [Bootmode](docs/user-guide/bootmode.md)
- Some ECUs need different connect timing. [Getting started](docs/user-guide/getting-started.md#connect-with-slow-init)

### Known Issues

- [Issue #103](https://github.com/NefMoto/NefMotoOpenSource/issues/103) — wrong BT/BB layout aborts with **Wrong Flash Layout**. Pick the opposite layout and **Diff Write Flash**. [Troubleshooting](docs/user-guide/troubleshooting.md#wrong-flash-layout), [Flashing](docs/user-guide/flashing.md#after-an-abort)
- Other issues: [GitHub Issues](https://github.com/NefMoto/NefMotoOpenSource/issues)

## Log file

Session log: `%AppData%\Nefarious Motorsports\NefMoto VW Audi ME7 Flasher Logger\NefMoto.log`

`%AppData%` is the **roaming** profile folder (`C:\Users\<you>\AppData\Roaming` on current Windows, not `AppData\Local`).

Preferences (`preferences.json`) live in the same folder. Use **Help → App Log → Open App Log** (or **Open App Log Location**) when reporting connect or flash problems. This is not a data log.

## Building

See [BUILDING.md](docs/BUILDING.md) for build instructions.

## Cutting a Release

See [RELEASE.md](docs/RELEASE.md) for release instructions.

## Installation

Pre-built releases are available at: <https://github.com/NefMoto/NefMotoOpenSource/releases/latest>

Install steps: [Getting started](docs/user-guide/getting-started.md#install).

The MSI is 64-bit and installs to `C:\Program Files\NefMotoECUFlasher`, adding `bin` to the machine PATH. Upgrading from an older x86 install should replace the copy under Program Files (x86). The MSI is Windows only. On macOS and Linux, download the matching self-contained `ecuflash-*-osx-*.tar.gz` or `ecuflash-*-linux-*.tar.gz` from the release page, or build from source. [Getting started](docs/user-guide/getting-started.md#install), [BUILDING.md](docs/BUILDING.md)

## Requirements

- Windows for the ECUFlasher window and the MSI. `ecuflash` also runs on macOS and Linux via the release tar.gz archives or a source build. [Getting started](docs/user-guide/getting-started.md#install)
- [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) — the MSI checks for this. The SDK, console runtime, ASP.NET runtime, and .NET 8 Desktop runtime are not sufficient. The Unix `ecuflash` tar.gz archives are self-contained and do not need a separate .NET install.
- OBD-II/USB cable — **either**:
  - A dumb-mode K+DCAN or KKL cable: USB-to-serial with an FTDI or CH340 chipset, K-line pass-through to the ECU (no protocol translation), **or**
  - A Tactrix OpenPort 2.0 for KWP2000 and bootmode, **or**
  - A legacy Ross-Tech HEX-USB or HEX-USB+CAN with Ross-Tech VCP drivers, dumb K-line pass-through, and smart mode disabled — the interface must show up in NefMoto's device list (install VCP per [Ross-Tech](http://www.ross-tech.com/vag-com/usb/virtual-com-port.php) if it does not)

*Ross-Tech HEX-V2 and HEX-NET are not supported; they lack dumb K-line pass-through. Do not use KII-USB (poor pass-through).*

Cheap cables labeled **KWP2000** often use counterfeit FTDI chips that stock Windows FTDI drivers blacklist; they will not enumerate. Use genuine FTDI or CH340. [Getting started — Cable](docs/user-guide/getting-started.md#cable)

## License

This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version.

See [LICENSE.txt](LICENSE.txt) for details.

## Links

- **Latest Release**: <https://github.com/NefMoto/NefMotoOpenSource/releases/latest>
- **Issues**: <https://github.com/NefMoto/NefMotoOpenSource/issues>
- **Discussion Thread**: <https://nefariousmotorsports.com/forum/index.php?topic=12861.0>

## Development

Developed using C# (.NET 10.0) and C166 assembly (Keil uVision) for bootstrap loaders.
