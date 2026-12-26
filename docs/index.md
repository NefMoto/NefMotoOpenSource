# Docs index

Start with [Getting started](user-guide/getting-started.md). If something fails, use [Troubleshooting](user-guide/troubleshooting.md).

Project overview, features, and requirements: [README.md](../README.md).

## User guides

- [Getting started](user-guide/getting-started.md) - install, cable, first connect, bench vs in-car, DTCs, logs
- [Flashing](user-guide/flashing.md) - KWP read/write, layouts, checksums, and the `ecuflash` command line
- [P0602](user-guide/clearing-P0602.md) - same fault as `P1681`: what to click, and what the result means
- [EEPROM](user-guide/eeprom.md) - EEPROM tab, chip parts, KWP EEPROM mirror read, immo off, lockout, `P0602` flag, `ecuflash bootmode eeprom`, `ecuflash bootmode immo off`, and `ecuflash bootmode lockout clear`
- [Bootmode](user-guide/bootmode.md) - bootstrap connect, flash auto-detect, `ecuflash bootmode info`, and `ecuflash bootmode reset`. M5.9.2 write: pin 43 at +12 V; power-cycle the ECU if a write fails
- [Troubleshooting](user-guide/troubleshooting.md) - symptom index, FAQ, what to attach on a bug report

## Developer / maintainer

- [status-message-sinks.md](status-message-sinks.md) - where each `StatusMessageType` goes: GUI pane, log file, and `ecuflash` stderr/stdout
- [KWP2000.md](KWP2000.md) - connect, RAM kernel after write, settings persistence, ECU family exceptions
- [OpenPort.md](OpenPort.md) - Tactrix OpenPort 2.0 K-line: USB ids, cable commands, five-baud `atw`, fast init `aty`, bootmode `DATA_RATE` and `LOOPBACK`
- [M5.9.2.md](M5.9.2.md) - M5.9.2 first-wake KWP: pin 43, speed byte, security, erase, and download
- [ME7-K-line-addresses.md](ME7-K-line-addresses.md) - slow-init and fast-init addresses in the application firmware
- [ME7-eeprom-checksum.md](ME7-eeprom-checksum.md) - 95040, 95P08, and 95160 page sum for ME7.1, ME7.5, and ME7.1.1
- [ME7-eeprom-immo.md](ME7-eeprom-immo.md) - ME7.1, ME7.5, and ME7.1.1 immobilizer bytes. The flag picks `0x012` or `0x022`, and the firmware compares that byte with `0x02`.
- [P1681-P0602.md](P1681-P0602.md) - `P0602` / `P1681`: the EEPROM flag, what clears it, and the one-byte edit
- [BUILDING.md](BUILDING.md) - build from source
- [resource-sources.md](resource-sources.md) - `Communication/Resources` assembly sources and the resource Makefile
- [RELEASE.md](RELEASE.md) - how releases are tagged and published

## Links

- [GitHub issues](https://github.com/NefMoto/NefMotoOpenSource/issues)
- [Discussion thread](https://nefariousmotorsports.com/forum/index.php?topic=12861.0)
- [Latest release](https://github.com/NefMoto/NefMotoOpenSource/releases/latest)
