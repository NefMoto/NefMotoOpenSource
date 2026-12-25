# Bootmode

Connect setup: [Getting started](getting-started.md). NAK or a wrong ACK: [Troubleshooting](troubleshooting.md#bootmode-nak-or-wrong-ack).

Flash read and write are on the **Flashing** tab. Set the protocol to **Boot Mode** before connecting. OpenPort 2.0 does bootmode; ground the boot pin by hand. [Getting started — OpenPort 2.0](getting-started.md#openport-20).

## When to use it

- KWP connect or the programming session is dead
- A full-flash erase left the ECU unable to boot
- You need to read/write the physical EEPROM, not the KWP mirror

## Latch sample signal pin and power

Use the same power and ground as a KWP bench. The ECU has to be in bootstrap when you connect.

Ground flash pin 24, or short the boot pads, as you apply power. Release the ground after 2-3 seconds. Leaving it grounded makes the write fail. The CPU samples that pin at power-up.

ME7.1 and ME7.5 always have a pad pair near the CPU. Short the pads, or fit a switch.

![ME7.1 boot pads](../images/me7.1-bootmode.png)

ME7.1.1 boards vary. This one has pads. On a board without them, ground flash pin 24 as power comes up. With the plugs to the right and the pin-1 mark at the top right of the flash, pin 24 is the second pin in from the left on the bottom edge.

Some ME7.1.1 ECUs require 10-12 seconds intead of 2-3 seconds.

![ME7.1.1 boot pads](../images/me7.1.1-bootmode.png)

An F27x with a 29F800BB needs one more pull. A 6.7k from P0L.5 to the reset controller holds that pin low while the boot pin is grounded, and the loader stays silent. Run a 4.7k from flash pin 23 (+5 V) to P0.5. Boot mode then reads the flash as `0x2258` and uses the `29F800BB` layout.

![F27x boot pull on an ME7.1.1](../images/me7.1.1-bootmode-F27x.png)

Simos 3 and EDC15 use a different bootmode latch sample signal pin. Follow a pinout for that ECU.

**Put ECU in boot mode** means the handshake never started.

If the loader is already running, connect uploads the flash driver and reads the chip id. A failed read shows **Flash Type Not Detected**, and flash read and write stay off. Disconnect, power-cycle into a bootmode with the correct latch signal pin state, and connect again.

A monitor uploaded by this tool can be reused accross sessions without rebooting the ECU. Any other monitor prints `Reboot the ECU. This monitor was not uploaded by this tool.`

## Baud

The default is **57600**. If that fails, try **38400**, especially on a CH340 cable. Use **124800** after you have seen it work on that ECU and cable.

9600 and 19200 often fail on a CH340, with a wrong ACK, a NAK, or a bad readback. Prefer an FTDI cable at those rates. On Linux, set the FTDI latency timer to 2 ms. [Getting started — Cable](getting-started.md#cable). [Issue #44](https://github.com/NefMoto/NefMotoOpenSource/issues/44)

For KWP on a CH340, see [CH340 OK?](troubleshooting.md#faq). The limits above are for boot mode. "Connect Bootmode" and baudrates below 10400 and above 38400 **do not apply to M3.8.x/M5.9.2.** See [M3.8.x and M5.9.2](#m38x-and-<b>m592)

## Connect

- Protocol **Boot Mode**
- Pick the cable, or **Refresh Devices**
- Set the baud
- **Connect Boot Mode**

**Read ECU Info** shows the device, CPU, bus registers, and memory. `ecuflash bootmode info` prints the same lines. A trailing FILE saves them. [Flashing — Command line](flashing.md#command-line)

## Flash

Unlike KWP, flash type and layout comes directly from the flash chip ID. Hover the layout combo for the base address, size, and sector count. If detection fails, it says **Flash type not detected**.

- **Full Read Flash** and **Full Write Flash** transfer the whole chip
- **Diff Read Flash** and **Diff Write Flash** skip a sector whose checksum already matches the loaded file. A successful Diff Write reports how many sectors were written and how many matching sectors were skipped
- **Verify Checksums** compares each sector with the loaded file and does not save a file. The command line equivalent is `ecuflash bootmode verify <FILENAME>`.
- **Verify Write**, when checked, checksums each sector after it is programmed. A matching sector is still skipped before erase
- **Verify Read**, when checked, checksums each sector after it is read
- `ecuflash bootmode reset` resets the ECU and closes the port. The boot pin is sampled on that reset
- `ecuflash bootmode read onchip <LOW> <HIGH>` saves the on-chip flash as two files. The length follows the chip id. It does not read the external flash. Zeros print as `not present`. There is no GUI equivalent for this command.

**File > Choose Flash File** or double clicking on the file path field loads a `.bin` image for a write.

After an EEPROM read or write, disconnect and connect again, or run **Read ECU Info**, before another flash transfer.

## EEPROM

**Write EEPROM** needs Boot Mode. The **EEPROM** tab, chip parts, and the KWP **Read EEPROM Mirror** read are in [EEPROM](eeprom.md).

## M3.8.x and M5.9.2

M3.8.x/M5.9.2 does not implement "bootmode" which is C166/167 specific. Connect using **KWP2000** instead.

Pin 43 selects which boot mode the ECU starts up in. Both use the KWP protocol. Facing the ECU connector, pin 43 is on the top row of the large block, third from the left of that row.

![M3.8.x/M5.9.2 pin 43 on the large connector](../images/m3-m5-pin-43.svg)

### OTP boot (for flash write)

To write, set pin 43 to +12 V before you apply power, and leave it there during connect and write. Turn it off for **Read Calibration**, **Read EEPROM Mirror**, and **Read/Clear DTCs**. Pin 43 is commonly wired to the in car OBD connector pin 13, which can bridged to pin 16 (+12V) via a switch.

Write operations detect M3.8.x/M5.9.2 mode by an ident that contains `/1/M3.8` or `/1/M5.9` Any other file is assumed to be for a ME7 write or ME7 diff read.

With pin 43 at +12V there are only two supported baud rates: 10400 and 38400. Selecting
any other will pick the closest supported baud rate.

If the write fails, power-cycle with pin 43 at +12 V and try again. See [M5.9.2 write fails](troubleshooting.md#m592-write-fails) and [M5.9.2](../M5.9.2.md) for more details.

### Standard boot

With pin 43 not at +12V, the ECU boots normally. KWP2000 is not supported, only KWP1281.

**Read Calibration** is not a read of the full flash, only the calibration region(s). **Read EEPROM Mirror** reads the 24C02 through the ECU. [EEPROM](eeprom.md).

## Next

- [EEPROM](eeprom.md)
- [Flashing](flashing.md)
- [Troubleshooting](troubleshooting.md)
- [Getting started](getting-started.md)
