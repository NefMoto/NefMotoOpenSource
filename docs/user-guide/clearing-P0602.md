# P0602

Also sometimes reported as `P1681`. See [P1681 and P0602](../P1681-P0602.md) for more technical detail.

On KWP2000, **KWP2000 Info** → **Read EEPROM Mirror** shows the flag byte in the status line. **EEPROM** → **Read EEPROM Mirror** fills the grid, and the legend shows `P0602` **set** or **clear**. In boot mode, **EEPROM** → **Read EEPROM** does the same on the grid. `0x80` means the flag is set. `0x00` means it is clear.

**Read DTCs** will show the DTC but **Clear DTCs** will **not** clear it permanently.
Conventional DTC clear only clears the running DTC list. The flag in the EEPROM will stay set. `P0602` can return on the next key cycle unless the EEPROM itself is altered either by a properly completed flash read/write sequence or EEPROM write with the correct data. 

A **Canceled** read or write operation, or a write that stops partway can leave it set. [Flashing](flashing.md).

## Direct EEPROM modification

Bootmode **EEPROM** → **Clear P0602** clears the flag on the loaded image. When that flag is already clear, the button reads **Set P0602** and sets it.

**Write EEPROM** actually writes the image to the EEPROM. [EEPROM](eeprom.md#immo-lockout-and-p0602).

This tool cannot patch the flash file to keep `P0602` off the list. [P1681 and P0602](../P1681-P0602.md). That is not the recommended solution, since the root cause is an improper read/write sequence.
