# ME7 EEPROM page checksum

Developer notes for the 512-byte map on ME7.1, ME7.5, and ME7.1.1. The user-facing screens are in [Bootmode](user-guide/bootmode.md).

`95040` in this tree means that map, including when the bytes are the first half of a `95P08` or a `95160`. The class names (`Me7Eeprom95040Checksum`, `Me7Eeprom95040Fields`, `Me7Eeprom95040Immo`) follow the map, not the chip.

## The sum

Thirty-two pages, 16 bytes each. The stored word is bytes 14-15, little-endian.

- Add bytes 0-13 and the page index.
- Subtract 1 when descriptor bit 6 is set. That is the only descriptor bit that changes the sum.
- Negate the sum as a 16-bit word.

The tool treats bit 0 as "this page stores a checksum." The firmware checker requires bits 0 and 1. Pages 28 and 29 are scored. `CorrectChecksums` does not rewrite them.

The shipped descriptor list is the ME7.1 and ME7.5 map. `TryCopyImageTable` replaces it only when a flash file is already open and the first 20 words match that list. A bootmode EEPROM read does not load the flash. Do not scan the image for the checksum function's table pointer during a read. An ME7.1.1 map that differs before word 20 is invisible to that search, and detection still has to work with no table.

## Families

- **ME7.1 and ME7.5.** Chip select P4.7. The map starts at byte 0 and matches the shipped list.
- **ME7.1.1, 95040.** Chip select P6.3. A real 512-byte chip on this pin also starts at byte 0. Do not reject every 512-byte read on P6.3. `P63SizeAdvice` says `Try 95P08, 1024 bytes.` only when every shipped page fails.
- **ME7.1.1, 95P08.** SPI type `Type95040` (type 1), one address byte with A8 and A9 in the opcode, 1024 bytes, P6.3 select. The map occupies the first 512 bytes. Bytes past 512 are not checksummed and are not rewritten. On the images that match the shipped list, the read reports ok or how many shipped pages failed.
- **95080 and larger.** SPI type `Type95080To95320`, a 16-bit address. A `95160` is 2048 bytes and is scored on the first 512 bytes. A `95080` read of a 95040-sized map is a different part. Do not score it as a `95P08` or a `95160`. When the first 512 pass the shipped list, the status says the chip looks like a 95040. When they do not, and page 0 byte 15 is not `0x5A`, the size is unverified.

## ME7.1.1 95160

The chip is 2048 bytes, a 16-bit address, chip select P6.3. A type 0 read lines up at byte 0. Immo Off uses the same map window as a `95P08` and changes `0x012` and `0x022`. Page 1 and page 2 checksums change when those bytes change. `0x002` stays. Bytes outside that window stay. A `07K906032` image with that part number at `0x142`, whose pair is not `0x01` / `0x02` / `0x04`, writes `0x33` at `0x00C` and `0x01C` instead, and corrects page 1 when `0x01C` changes. See [ME7 EEPROM immobilizer](ME7-eeprom-immo.md).

On a `95160`, a blank page is not a failure, and page 31 uses bit 6 clear.

One image's descriptor table has 128 slots. The highest page is 54, which ends at byte 879.

A type 1 read of a 16-bit chip is not a chip image.

## Edits

Immo off and on set `0x012` and `0x022`, then `WriteImmoPageChecksums` rewrites page 1 and page 2. Immo Off refuses before any write when every checksummed page fails, or when the only miss is page 31 and that page matches with bit 6 clear, and names the part to try. Page 0 has no checksum bit. Lockout and `P0602` write pages 30 and 31. Yes on an invalid image calls `CorrectChecksums`. `P63SizeAdvice` still uses the shipped result. A 512-byte P6.3 read that fails every shipped page still suggests a 95P08.
