# EEPROM

The **EEPROM** tab reads and writes the chip image. Connect first ([Getting started](getting-started.md)). **Write EEPROM** needs Boot Mode ([Bootmode](bootmode.md)). In boot mode, **Read EEPROM** reads the chip. On KWP2000, **Read EEPROM Mirror** reads the ECU copy, which can be incomplete. **Read EEPROM Mirror** on **KWP2000 Info** reads the flag page.

## Read EEPROM Mirror

On a KWP2000 connection, **Read EEPROM Mirror** on the **EEPROM** tab reads a 95040 through the ECU, one page at a time. Unread bytes stay `FF`. On a held M3.8.x or M5.9.2 session with pin 43 off, the same button reads the 24C02.

ME7.1.1 withholds pages 3 and 4 (SKC and the cluster code). Those pages stay `FF` unless the copy in ECU RAM has a valid checksum. Any page that still cannot be read stays `FF`, and the status log names it.

## Chip and part

The chip select and part are remembered. The size comes from the part.

| Part    | Size | Notes |
| ------- | ---- | ----- |
| `24C02` | 256  | M3.8.x and M5.9.2. `kwp read eeprom --slow`, pin 43 off. Also EDC15 |
| `24C04` | 512  | EDC15 default |
| `95040` | 512  | ME7.1 and ME7.5 on P4.7 |
| `95P08` | 1024 | ME7.1.1 on P6.3. One address byte |
| `95080` | 1024 | 16-bit address. A P6.3 read that wraps at 1024 bytes can suggest `--95080`. No known ECU |
| `95160` | 2048 | ME7.1.1 on P6.3 |
| `95320` | 4096 | Same driver family as `95080`. No `--95320` flag. No known ECU |
| `93S46` to `93S86` | 128 to 2048 | Microwire. No known ECU |

## The grid

The grid is read-only, 16 bytes per row. With nothing loaded it shows grey `00` for the selected part, and the legend stays grey.

On a `95040`, `95P08`, or `95160` the legend shows Immo, SKC, `P0602`, Lockout, and Checksum **ok** or **not ok**. The SKC is five decimal digits, or **unset**. The immobiliser word in the legend is separate from the SKC.

Bytes past the map window, and any other part size, are plain hex.

Highlighted text is the part number, tool ID, VIN, and immobilizer ID. Hover a highlighted character for the field name.

A 24C02 image shows Immo, Software, and Part on the legend. [M5.9.2](../M5.9.2.md).

## Read, save, and write

**Load EEPROM File** loads a file into the grid. **Read EEPROM** in boot mode reads the eeprom contents and displays it in the grid. On KWP2000 **Read EEPROM Mirror** reads the ECU copy (which may be incomplete) and displays it in the grid. **Save EEPROM File** writes the grid contents to the EEPROM.

If every checksummed page fails on a 512-byte read from P6.3, try a `95P08`. A `95160` is the other part on that pin. A larger read also checks the first 512 bytes and says whether they look like a 95040.

**Write EEPROM** programs the image on screen. It stays off until the length matches the selected part. On a `95040`, `95P08`, or `95160` with bad data-page checksums it asks:

- **Yes** corrects those checksums, then writes. Pages 28 and 29 stay as they are
- **No** writes the image as loaded
- **Cancel** stops

If the chip stays write-protected, the write stops and the status line says the EEPROM was not modified. With **Verify Write** on, the write reads the chip back and names every byte that differs.

## Immo, lockout, and P0602

These buttons edit the image on screen. **Write EEPROM** programs the chip. They apply to a `95040`, `95P08`, or `95160`, and they stay off when no image is loaded.

**Backup before write** starts on. A pending edit then asks for a `.bin` of the image from before the edit.

- **Immo Off** turns immo off when the pair is on. **Immo On** sets that pair back. Any other value refuses the edit. An image with the alternate id uses a different pair. Page checksums are corrected. [ME7 EEPROM immobilizer](../ME7-eeprom-immo.md)
- **Reset Lockout** clears the lockout counter words. The button is disabled when the words are already `00 00`
- **Clear P0602** clears the persistent condition flag. When that flag is already clear, the button reads **Set P0602**, which sets the condition flag.

None of these buttons write to the EEPROM, only the image displayed in the grid.

## Command line

`ecuflash bootmode eeprom read FILE` reads the chip and saves the file. It does not write the chip. With no part flag the CLI chooses the part and pin.

`ecuflash kwp read eeprom --slow FILE` copies the 24C02 through the ECU. A missed block is `FF` in the file, and the command warns on stderr.

`ecuflash bootmode eeprom write FILE` writes that file and asks first. The file length has to match the part.

`ecuflash bootmode immo off` and `ecuflash bootmode lockout clear` read the chip, edit it, save a backup, and write it back. A trailing FILE names the backup. An existing file is left in place and the chip is not written.

Part flags and the rest of the output are in [Flashing - Command line](flashing.md#command-line).

## Next

- [Bootmode](bootmode.md)
- [Flashing](flashing.md)
- [P0602](clearing-P0602.md)
- [Getting started](getting-started.md)
