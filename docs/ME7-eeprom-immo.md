# ME7 EEPROM immobilizer

Developer notes for the status pair on ME7.1 and ME7.5. The button is in [Bootmode](user-guide/bootmode.md). Page sums are in [ME7 EEPROM page checksum](ME7-eeprom-checksum.md).

`4B0906018DQ` and `06A906032NL` load one status word. When flag bits `0x98` are clear, the first status page loads chip `0x012`. When those bits are also clear on the next page, that word is overwritten from chip `0x022`. Both flags clear leaves `0x022`. The checksum calls pass page index 1 with the page that holds `0x012`, and page index 2 with the page that holds `0x022`. Chip `0x002` is page 0 and is not loaded.

The loaded word is compared with `0x02` and with `0x04`.

- `0x01` sets the immobilizer bit.
- `0x02` and `0x04` leave that bit clear.

## What Immo Off writes

Immo Off sets `0x012` and `0x022` to `0x02` when each is `0x01`. `0x02` and `0x04` stay. Any other value at either byte refuses the edit. Immo On sets that pair back to `0x01` only when both are `0x02`. `0x002` stays. Page 1 and page 2 checksums are corrected when a status byte changes. Page 0 is left alone.

The legend reads the same pair. `01/01` shows `on`. `02/02` shows `off`.

## 07K906032CM

Calibration `4585` compares the bytes `0x0C` and `0x1C` past the EEPROM window at `0xAA4C` with `0x33`. Both equal sets bit `0x200` of `0xFD9A`.

On a `95P08` or a `95160` whose bytes at `0x142` are `07K906032`, and whose `0x012` / `0x022` pair is not `0x01` / `0x02` / `0x04`, Immo Off writes `0x33` at `0x00C` and `0x01C`. The page 1 checksum is corrected when `0x01C` changes. `0x002` stays. Immo On does not restore those two bytes. A classic pair on the same part number still uses `0x012` and `0x022`.
