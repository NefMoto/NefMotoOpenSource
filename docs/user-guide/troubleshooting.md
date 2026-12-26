# Troubleshooting

Connect setup is in [Getting started](getting-started.md). Attach the session log when you open a GitHub issue, or when you report a problem to the author or the NefMoto community.

Log file: `%AppData%\Nefarious Motorsports\NefMoto VW Audi ME7 Flasher Logger\NefMoto.log`

`%AppData%` is the **roaming** profile folder (`C:\Users\<you>\AppData\Roaming` on current Windows, not `AppData\Local`).

**Help -> App Log -> Open App Log** or **Open App Log Location**. This is not a data log.

## Device not in the list

- Click **Refresh Devices**. The list fills after the window loads, and that can take a few seconds. The ECUFlasher window is Windows only. On MacOS and Linux, run `ecuflash usb`.
- Windows: FTDI needs the official driver and a COM port visible in Device Manager. Clone cables labeled **KWP2000** often use counterfeit FTDI chips. Stock Windows FTDI drivers blacklist those chips, so they will not work. See [Getting started - Cable](getting-started.md#cable).
- MacOS: a genuine FTDI adapter uses the built-in driver and shows up as `/dev/cu.usbserial-*`. A CH340 adapter needs WCH's DriverKit extension, approved once in System Settings, and shows up as `/dev/cu.wchusbserial*`. See [Getting started - Cable](getting-started.md#cable).
- Linux: `ecuflash usb` lists `/dev/ttyUSB*` and `/dev/ttyACM*` without opening them. Connecting still needs permission to open the node, typically the `dialout` group. An FTDI adapter also needs its latency timer set to 2 ms. The kernel default is 16. See [Getting started - Cable](getting-started.md#cable).
- OpenPort 2.0: remove the microSD card if the cable is listed as storage. On Windows 11 Code 39, see [Getting started - OpenPort 2.0](getting-started.md#openport-20).
- Ross-Tech HEX-USB / HEX-USB+CAN: install [VCP](http://www.ross-tech.com/vag-com/usb/virtual-com-port.php), dumb pass-through, smart mode off. HEX-V2 and HEX-NET never appear as a usable dumb K-line device. See [Getting started - Cable](getting-started.md#cable).
- Try another USB port. Unplug other serial adapters so the list is obvious.

## Slow init fails

- Wait **at least 2.6 seconds** between attempts. The ECU needs that idle time between slow inits.
- Confirm **Slow Init**, baud **10400**, connect address `0x01`. If `0x11` fails and `0x01` works, the ECU has no `0x11`. See [Which to use](../KWP2000.md#which-to-use).
- The adapter has to be in **dumb** mode, with no protocol translation. **Verify cable in dumb mode** is on **KWP2000 Settings**.
- Enable **Slow init timing log** and retry. Compare the handshake against a known-good cable if you have one. Clone cables fail on FTDI and CH340. That is a cable or driver problem, not a CH340-only 5-baud bug.
- If you just tried **Fast Init**, wait 2.6 seconds, then slow init.
- Bench: stable +12 V and ground, and K-line actually on the ECU. ME7.5: pin 121 at +12 V for programming. [Getting started - Bench](getting-started.md#bench-vs-in-the-car).
- In the car, K-line often goes through the cluster. A failed connect there is the handshake, not a bad CH340 chip.

## Fast init fails

- Switch to **Slow Init**. Automatic fallback from fast to slow is not in every connect path.
- Check the log for one `Connecting to address 0x..` line per attempt. If you see only one, set **Attempts** on the Settings tab back to 3. Fast init needs several attempts to try each address. [Getting started](getting-started.md#fast-init), [KWP2000.md](../KWP2000.md)
- After a flash write or abort, the ECU may still be on the RAM programming kernel. Prefer slow init. Leave the fast-init address mode alone. [issue #106](https://github.com/NefMoto/NefMotoOpenSource/issues/106)

## M5.9.2 write fails

Switch the ECU supply off, then back on. Set pin 43 to +12 V before the supply comes back, and run **Full Write** again. [M3.8.x and M5.9.2](bootmode.md#m38x-and-m592)

Leaving the ECU powered does not clear a failed write. Pass `--slow` for slow init. With no `--baud` the speed is 38400. `--baud` 10400 or 9600 stays at 10400. [M5.9.2](../M5.9.2.md).

## Connect works, programming or flash fails

- ME7.5 bench: pin 121 at +12 V, on the same switched rail as pins 3, 21, and 62. Ident can succeed while a programming session fails if 121 is floating.
- Leave security settings at defaults unless you know you need otherwise.
- Stay on slow init for the programming session, especially after a previous write.
- A wrong memory layout fails the **write**. Connect can still succeed. [Wrong Flash Layout](#wrong-flash-layout).

## Ident says RAM program after a write

`THIS-IS-THE-RAM-PROGRAM` (hyphens vary) means the ECU is still running the programming kernel in RAM. Logging, DTCs, and engine start stay broken until it leaves that kernel. The string by itself is not a brick.

- After a **successful** write: complete power cycle (ME7.5: all +12 off, including pin 121), then reconnect with **Slow Init**.
- After an **abort** (Wrong Flash Layout, sector fail, comm drop you can resume): stay on the same power-on and retry KWP.

Developer detail: [KWP2000.md](../KWP2000.md#ram-kernel-after-write-this_is_the_ram_program).

## P0602 or P1681 after a flash

`P1681` is the same fault as `P0602`. After **Clear DTCs** or `ecuflash kwp dtc clear`, `P0602` can return on the next key cycle while a flag in the ECU's EEPROM stays set. A read or write that finishes clears that flag. [P0602](clearing-P0602.md).

## Bootmode NAK or wrong ACK

- Try **57600** or **38400**. Prefer those for first contact. 9600 and 19200 can fail on a CH340 with a wrong ACK, a NAK, or a bad readback. Prefer an FTDI cable at those rates. On Linux, set the FTDI latency timer to 2 ms. The kernel default is 16. [Bootmode](bootmode.md#baud), [Getting started - Cable](getting-started.md#cable), [issue #44](https://github.com/NefMoto/NefMotoOpenSource/issues/44)
- **124800** is for speed after you have seen it work on that ECU and cable.
- Confirm the latch sample signal pin, the ECU variant (ME7 / Simos 3 / EDC15), and power. See [Bootmode](bootmode.md).

## Wrong Flash Layout

KWP has no flash chip ID. You pick the XML layout. Top-boot (BT) and bottom-boot (BB) chips of the same density are different (`29F800BT` vs `29F800BB`).

On a KWP write, a boot-cluster erase failure shows **Wrong Flash Layout** (OK only) and aborts. The status line names the selected orientation and what the chip looks like.

Recovery:

- Pick the **opposite** layout named in the dialog (for example `29F800BB` instead of `29F800BT`).
- **Diff Write Flash** skips matching sectors by ECU checksum. The boot cluster still needs programming.
- An entire-flash erase still uses the current sector list, so it does not fix BT vs BB.
- Switching layout in the same programming session is not implemented.

This is a different prompt from **Sector Erase Failed**, which is persistent data on a middle 64 KB sector. [Issue #103](https://github.com/NefMoto/NefMotoOpenSource/issues/103).

Uniform `29F800` (sixteen 64 KB sectors, no boot cluster) is a different mismatch.

## Sector Erase Failed

Yes/No/Cancel prompt about persistent data on a sector that is not the boot cluster of a BT/BB layout. That is the older path. Pick the other BT/BB file only when the dialog is **Wrong Flash Layout**. [Flashing](flashing.md#erase)

## Flash verify or checksum fail

- Confirm the file matches the layout you selected.
- **Verify Checksums** is on the **Flashing** tab. There is no separate Checksum tab. In boot mode it compares the loaded file to the ECU. See [Bootmode](bootmode.md#flash).
- A write opens the programming session from the default session. If that session does not start, nothing is erased. If that session does not serve upload, the write asks before erasing every sector in the file. A read that does not get a checksum asks before transferring every sector. See [Flashing](flashing.md).
- After a write, verify can fail if the session drops or the layout is wrong. See [Wrong Flash Layout](#wrong-flash-layout) and [Flashing](flashing.md).

## Reporting a problem

- Use **Help -> App Log -> Open App Log** and attach a slice around the failure (connect attempt, handshake, first error).
- Say the protocol (KWP vs Boot Mode), Slow vs Fast init, baud, FTDI vs CH340 vs Ross-Tech, in-car vs bench, ECU (ME7.1 / ME7.5 / other), and the layout XML if flashing.
- Redact VIN or other personal data if it appears. Binary dumps are not required for a connect bug.
- Open an issue: <https://github.com/NefMoto/NefMotoOpenSource/issues>

## FAQ

**Slow or fast init?** Slow init is the default. Use fast only when you know it works. Fast init takes significantly less time to connect, and it is not always supported. [Getting started](getting-started.md#connect-with-slow-init)

**Slow init address `0x01` or `0x11`?** See [Connect with slow init](getting-started.md#connect-with-slow-init). `0x11` is faster where the image has that entry, and it fails where the image has none.

**Will my HEX-V2 / HEX-NET work?** No.

**In-car OK?** Often yes on ME7.1 with slow init. Cluster K-line varies.

**CH340 OK?** Yes for KWP. A CH340 can miss the greeting length byte, and the connect sends the address once more. [CH340 slow init](../KWP2000.md#ch340-slow-init). Bootmode: prefer 57600/38400. See [Bootmode](bootmode.md#baud).

**Wrong BT/BB layout on a KWP write?** **Wrong Flash Layout**, abort, opposite XML, **Diff Write Flash**. Entire erase does not fix it. [Wrong Flash Layout](#wrong-flash-layout)
