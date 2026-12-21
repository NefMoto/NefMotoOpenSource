# ME7 EEPROM immobilizer

These notes cover the immobilizer status pair on ME7.1 and ME7.5. The button that edits it is in [EEPROM](user-guide/eeprom.md). Page sums are in [ME7 EEPROM page checksum](ME7-eeprom-checksum.md).

ME7.1 and ME7.5 keep one immobilizer status word. The firmware loads chip byte `0x012` when flag bits `0x98` are clear on that page. If those bits are also clear on the next page, it replaces the word with chip byte `0x022`. With both flags clear, the word in use is `0x022`. The checksum for page 1 covers `0x012`, and the checksum for page 2 covers `0x022`. Page 0, at `0x002`, stays out of that load.

The loaded word is compared with `0x02` and with `0x04`.

- `0x01` turns the immobilizer on.
- `0x02` and `0x04` leave it off.

## What Immo Off writes

Immo Off writes `0x02` at `0x012` and `0x022` when the byte there is `0x01`. A byte that is already `0x02` or `0x04` is left alone. Any other value refuses the edit. Immo On writes `0x01` back only when both bytes are `0x02`. Page 0 stays as it is. Page 1 and page 2 checksums are corrected when a status byte changes.

The legend reads the same pair. `01/01` shows `on`. `02/02` shows `off`.

## Alternate status bytes

On a `95P08` or a `95160` whose bytes at `0x142` read `07K906032`, the firmware compares chip `0x0C` and `0x1C` with `0x33`. Both equal means the immobilizer is off. When the `0x012` / `0x022` pair is not `0x01`, `0x02`, or `0x04`, Immo Off writes `0x33` at `0x00C` and `0x01C`. The page 1 checksum is corrected when `0x01C` changes. Page 0 stays as it is. Immo On leaves those two bytes alone. A classic pair on that image still uses `0x012` and `0x022`.
