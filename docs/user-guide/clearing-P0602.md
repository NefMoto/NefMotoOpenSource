# P0602

Also sometimes reported as `P1681`. See [P1681 and P0602](../P1681-P0602.md) for more technical detail.

## Quick start

- Connect with KWP2000. **Read DTCs**, then **Clear DTCs**.
- If the clear dialog asks **Read checksum data from a flash file?**, **Yes** uses a flash file and opens the file dialog if none is loaded. **No** reads those blocks from the ECU. Disconnect, turn the engine off, reconnect, and **Clear DTCs** again.
- If that dialog does not appear, **Diff Read Flash**. That needs a flash file and layout. [Flashing](flashing.md).
- If Diff Read fails, use bootmode and **Clear P0602**. [EEPROM](eeprom.md#immo-lockout-and-p0602), [Bootmode](bootmode.md).

## Connecting with KWP2000 to clear

- **KWP2000 Info** -> **Read EEPROM Mirror** shows the flag byte in the status line.
- **EEPROM** -> **Read EEPROM Mirror** fills the grid, and the legend shows `P0602` **set** or **clear**.

## Connecting with bootmode to clear

- **EEPROM** -> **Read EEPROM** does the same on the grid. `0x80` means the flag is set. `0x00` means it is clear.

## Clear DTCs

**Read DTCs** will show the DTC. **Clear DTCs** clears the running DTC list. The flag in the EEPROM stays set, so `P0602` returns on the next key cycle unless the EEPROM itself is altered by a properly completed flash read/write sequence or an EEPROM write with the correct data.

If the last **Read DTCs** showed `P0602` or `P1681`, **Clear DTCs** may ask **Read checksum data from a flash file?** **Yes** uses a file and opens the file dialog if none is loaded. **No** reads the ECU. **Cancel** clears the DTC list. After the checksums, disconnect, turn the engine off, reconnect, and **Clear DTCs** again to clear the list. If the ECU refuses the upload, a matching flash file and layout can supply the checksum. If the ECU refuses the checksum, a file cannot clear the flag. [P1681 and P0602](../P1681-P0602.md).

`ecuflash kwp dtc clear` **only** clears the DTC list and does not offer that checksum.

A **Canceled** read or write operation, or a write that stops partway can leave it set. [Flashing](flashing.md).

## Direct EEPROM modification

Bootmode **EEPROM** -> **Clear P0602** clears the flag on the loaded image. When that flag is already clear, the button reads **Set P0602** and sets it.

**Write EEPROM** actually writes the image to the [EEPROM](eeprom.md#immo-lockout-and-p0602).

This tool cannot automatically patch a flash file to prevent [P1681/P0602](../P1681-P0602.md). Although such a patch is possible, it is not the recommended solution, since the root cause is an improper read/write sequence.
