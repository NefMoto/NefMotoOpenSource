# Bootmode

Boot mode is the C167 bootstrap loader on the K-line. Use it when KWP2000 will not connect, after a failed full-flash erase, or to read and write the physical EEPROM.

Connect setup: [Getting started](getting-started.md). NAK or a wrong ACK: [Troubleshooting](troubleshooting.md#bootmode-nak-or-wrong-ack).

Flash read and write are on the **Flashing** tab. Set the protocol to **Boot Mode**. **KWP2000 Logging** is hidden in Boot Mode.

## When to use it

- KWP connect or the programming session is dead
- A full-flash erase left the ECU unable to boot
- You need the physical EEPROM, not the KWP mirror

Simos 3.x and EDC15 layouts are detected from the chip. The EEPROM chip-select list covers ME7.1 and ME7.5 on P4.7, plus ME7.1.1, Simos 3.2, and EDC15.

## M5.9.2

M5.9.2 does not answer this loader. The hello you see is a cable echo. Use **KWP2000**.

Set pin 43 to +12 V before you apply power, and leave it there for a write. Turn it off for Read Calibration, Read EEPROM, and DTCs. In the car that pin is usually OBD pin 13, bridged to pin 16.

**Full Write** follows the Connect setting and tries `0x11`, then `0x01`. A file whose ident contains `/1/M3.8` or `/1/M5.9` is this ECU. Any other file is an ME7 write.

With no baud change the speed is 38400. Set the baud to 10400 or 9600 to stay at 10400. The speed byte goes out before the key.

**Read Calibration** copies `0x0000`-`0xBFFF`. **Read EEPROM** copies the 24C02: `ecuflash kwp read eeprom --slow FILE`.

If the write fails, power-cycle with pin 43 at +12 V and try again. [M5.9.2 write fails](troubleshooting.md#m592-write-fails). The byte order is in [M5.9.2](../M5.9.2.md).

## Entry and power

Use the same power and ground as a KWP bench. The ECU has to be in bootstrap when you connect.

Ground flash pin 24, or short the boot pads, as you apply power. Release the ground after 2-3 seconds. Leaving it grounded makes the write fail. The CPU samples that pin at power-up.

ME7.1 and ME7.5 have a pad pair. Short the pads, or fit a switch.

![ME7.1 boot pads](../images/me7.1-bootmode.png)

ME7.1.1 boards vary. This one has pads. On a board without them, ground flash pin 24 as power comes up. With the plugs to the right and the pin-1 mark at the top right of the flash, pin 24 is the second pin in from the left on the bottom edge.

![ME7.1.1 boot pads](../images/me7.1.1-bootmode.png)

An F27x with a 29F800BB needs one more pull. A 6.7k from P0L.5 to the reset controller holds that pin low while the boot pin is grounded, and the loader stays silent. Run a 4.7k from flash pin 23 (+5 V) to P0.5. Boot mode then reads the flash as `0x2258` and uses the `29F800BB` layout.

![F27x boot pull on an ME7.1.1](../images/me7.1.1-bootmode-F27x.png)

Simos 3 and EDC15 use a different entry. Follow a pinout for that ECU.

**Put ECU in boot mode** means the handshake never started.

If the loader is already running, connect uploads the flash driver and reads the chip id. A failed read shows **Flash Type Not Detected**, and flash read and write stay off. Disconnect, power-cycle into a full boot entry, and connect again.

A monitor uploaded by this tool can be reused. Any other monitor prints `Reboot the ECU. This monitor was not uploaded by this tool.`

## Baud

The default is **57600**. If that fails, try **38400**, especially on a CH340 cable. Use **124800** after you have seen it work on that ECU and cable.

9600 and 19200 often fail on a CH340, with a wrong ACK, a NAK, or a bad readback. Prefer an FTDI cable at those rates. On Linux, set the FTDI latency timer to 2 ms. [Getting started — Cable](getting-started.md#cable). [Issue #44](https://github.com/NefMoto/NefMotoOpenSource/issues/44)

FTDI and CH340 behave the same for KWP. The limits above are for boot mode. M5.9.2 does not use this baud. [M5.9.2](#m592)

## Connect

- Protocol **Boot Mode**
- Pick the cable, or **Refresh Devices**
- Set the baud
- **Connect Boot Mode**

**Read ECU Info** shows the device, CPU, bus registers, and memory. `ecuflash bootmode info` prints the same lines. A trailing FILE saves them. [Flashing — Command line](flashing.md#command-line)

## Flash

The layout comes from the chip id. Hover the layout combo for the base address, size, and sector count. If detection fails, it says **Flash type not detected**.

- **Full Read Flash** and **Full Write Flash** transfer the whole chip
- **Diff Read Flash** and **Diff Write Flash** skip a sector whose checksum already matches the loaded file
- **Verify Checksums** compares each sector with the loaded file and does not save a file. `ecuflash bootmode verify FILE` is the same check
- **Verify Write**, when checked, checksums each sector after it is programmed. A matching sector is still skipped before erase
- **Verify Read**, when checked, checksums each sector after it is read
- `ecuflash bootmode reset` resets the ECU and closes the port. The boot pin is sampled on that reset
- `ecuflash bootmode read onchip LOW HIGH` saves the on-chip flash as two files. The length follows the chip id. It does not read the external flash. Zeros print as `not present`

ME7 flash starts at `0x800000`. Simos 3 and EDC15 start at `0x400000`. There is no separate variant menu.

**File > Choose Flash File** loads a `.bin` for a write.

After an EEPROM read or write, disconnect and connect again, or run **Read ECU Info**, before another flash transfer.

## Bootmode EEPROM

**Read EEPROM** reads the chip in boot mode, or through the ECU on a KWP2000 connection. **Write EEPROM** needs boot mode. **Read EEPROM Mirror** on **KWP2000 Info** is the KWP page at `0x6001E0`, not this chip.

### Read EEPROM over KWP2000

On a KWP2000 connection, **Read EEPROM** reads a 95040 through the ECU, one page at a time. Nothing is written.

ME7.1.1 withholds pages 3 and 4 (SKC and the cluster code). Those pages stay `FF` unless the copy in ECU RAM has a valid checksum. Any page that still cannot be read stays `FF`, and the status log names it. **Write EEPROM** stays off for an image with missing pages.

### Chip and part

The chip select and part are remembered. The size comes from the part.

| Part | Size | Notes |
| --- | --- | --- |
| `24C02` | 256 | M3.8.x and M5.9.2. `kwp read eeprom --slow`, pin 43 off. Also EDC15 |
| `24C04` | 512 | EDC15 default |
| `95040` | 512 | ME7.1 and ME7.5 on P4.7 |
| `95P08` | 1024 | ME7.1.1 on P6.3. One address byte |
| `95080` | 1024 | 16-bit address. A P6.3 read that wraps at 1024 bytes can suggest `--95080`. No known ECU |
| `95160` | 2048 | ME7.1.1 on P6.3 |
| `95320` | 4096 | Same driver family as `95080`. No `--95320` flag. No known ECU |
| `93S46` to `93S86` | 128 to 2048 | Microwire. No known ECU |

A Debug build can switch the SPI parts between SSC and XSSC. A Release build uses SSC.

### The grid

The grid is read-only, 16 bytes per row. With nothing loaded it shows grey `00` for the selected part, and the legend stays grey.

On a `95040`, `95P08`, or `95160` the legend shows Immo, SKC, `P0602`, Lockout, and Checksum **ok** or **not ok**. The SKC is five decimal digits, or **unset**. The immobiliser word in the legend is separate from the SKC.

Bytes past the map window, and any other part size, are plain hex.

Highlighted text is the part number, tool ID, VIN, and immobilizer ID. Hover a highlighted character for the field name.

A 256-byte image with the marker `12 68 30 12` at `0x00` and `0x60` is a 24C02. The legend then shows Immo, Software, and Part. Immo `0xA0` is enabled, `0x50` is disabled, and `0xF0` is none.

The part dropdown stays on the boot-mode preset. Write, Immo, Lockout, and `P0602` stay off for that image.

### Read, save, and write

**Load EEPROM File** shows a file of the selected size. **Read EEPROM** dumps the chip and does not ask first. **Save EEPROM File** writes the image on screen. None of these program the chip.

If every checksummed page fails on a 512-byte read from P6.3, try a `95P08`. A `95160` is the other part on that pin. A larger read also checks the first 512 bytes and says whether they look like a 95040.

**Write EEPROM** programs the image on screen. It stays off until the length matches the selected part. On a `95040`, `95P08`, or `95160` with bad data-page checksums it asks:

- **Yes** corrects those checksums, then writes. Pages 28 and 29 stay as they are
- **No** writes the image as loaded
- **Cancel** stops

If the chip stays write-protected, the write stops and the status line says the EEPROM was not modified. With **Verify Write** on, the write reads the chip back and names every byte that differs.

### Immo, lockout, and P0602

These buttons edit the image on screen. **Write EEPROM** programs the chip. They apply to a `95040`, `95P08`, or `95160`, and they stay off when no image is loaded.

**Backup before write** starts on. A pending edit then asks for a `.bin` of the image from before the edit.

- **Immo Off** turns immo off when the pair is on. **Immo On** sets that pair back. Any other value refuses the edit. An image with the alternate id at `0x142` uses a different pair. Page checksums are corrected. [ME7 EEPROM immobilizer](../ME7-eeprom-immo.md)
- **Reset Lockout** clears the lockout words. The `P0602` flag and counters stay. The button stays off when the words are already `00 00`
- **Clear P0602** clears the flag at `0x1E8` and `0x1F8`. When that flag is already clear, the button reads **Set P0602**

### Command line

`ecuflash bootmode eeprom read FILE` reads the chip and saves the file. It does not write the chip. With no part flag the CLI chooses the part and pin.

`ecuflash bootmode eeprom write FILE` writes that file and asks first. The file length has to match the part.

`ecuflash bootmode immo off` and `ecuflash bootmode lockout clear` read the chip, edit it, save a backup, and write it back. A trailing FILE names the backup. An existing file is left in place and the chip is not written.

Part flags and the rest of the output are in [Flashing — Command line](flashing.md#command-line).

## Next

- [Flashing](flashing.md)
- [Troubleshooting](troubleshooting.md)
- [Getting started](getting-started.md)
