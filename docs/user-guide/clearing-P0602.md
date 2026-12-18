# P0602

Also sometimes reported as `P1681`, which is the same fault. This tool reports it as `P0602`. The flag and what clears it are in [P1681 and P0602](../P1681-P0602.md).

## The flag that raises P0602

`P0602` is the code on the DTC list. The flag is a separate byte in the ECU's EEPROM. **Read EEPROM Mirror** shows that byte in brackets. `0x80` means the flag is set. `0x00` means it is clear.

On some ECU software, a key cycle with the flag set stores `P0602`, and a key cycle with the flag clear leaves `P0602` off the list. On other software, `P0602` stays off the list even while the flag is set.

## What sets and clears the flag

Logging in to a programming session sets the flag. A KWP flash read or write in this tool that finishes ends with the flag clear. A second **Cancel** stops at once and leaves the flag set. A write that stops partway ends with the flag set. [P1681 and P0602](../P1681-P0602.md).

**Clear DTCs** checksums three sectors from the loaded file when the last DTC read contained `P0602` or `P1681` and either the flag is set or the mirror page cannot be read. If those checksums do not match, the file box and the status line name that file, and the tool reads those sectors from the ECU and checksums the bytes it read. The ECU stays in programming mode after the checksums, so turn the ignition off before clearing the DTC list. If the ECU stops answering before a checksum is returned, the file is not named and those sectors are not read. **Read DTCs** only warns.

1. The last DTC read has `P0602` or `P1681`, and the flag is set or the mirror page cannot be read.
2. **Clear DTCs** checksums three sectors from the loaded file.
3. On a mismatch, the tool names that file, reads those sectors from the ECU, and checksums the bytes it read.
4. Turn the ignition off. The ECU is still in programming mode.
5. **Clear DTCs** again to clear the DTC list. `P0602` stays off the list.

A tester clear by itself leaves the flag set, and `P0602` returns on the next key cycle. `ecuflash kwp dtc clear` sends only that tester clear. It does not run the checksums above. [Flashing — Command line](flashing.md#command-line).

**EEPROM** → **Clear P0602** clears the flag on the loaded image. When that flag is already clear, the button reads **Set P0602** and sets it. **Write EEPROM** programs that image. That edits the chip directly. It is separate from the KWP checksum clear above. [Bootmode](bootmode.md#bootmode-eeprom).

## Skipping the store in the flash file

Some flash files contain one instruction that decides whether to store `P0602` from this flag. Changing that instruction keeps `P0602` off the list while the flag stays set. This tool does not apply that change. [P1681 and P0602](../P1681-P0602.md).
