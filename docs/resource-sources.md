# Communication/Resources sources

The host uploads the checked-in `.bin` files. The app `make` does not
assemble them. [`Communication/Resources/Makefile`](../Communication/Resources/Makefile)
builds each image from source. `make test` compares each source with its
`.bin`.

```bash
make -C Communication/Resources
make test
```

`Checksum/Resources` holds flash search patterns and masks. Those are not
C166 drivers and have no assembly source here.

## Images

| Image | Source | Load | Role |
| --- | --- | --- | --- |
| `LOADK.bin` | `LOADK.asm` | `0xFA40` | Bootstrap second stage. Receives MiniMon, then jumps to `0xFA60`. |
| `MINIMONK.bin` | `MINIMONK.asm` | `0xFA60` | Bootmode monitor. Command bytes are in `BootstrapInterface`. |
| `FX00Bx_Driver.bin` | `FX00Bx_Driver.a66`, `A29fx00Bx.equ` | `0xF600` | ME7 / EDC15 AMD flash driver. |
| `FX00B_Simos3Driver.bin` | `FX00B_Simos3Driver.a66`, `A29fx00Bx.equ` | `0xF600` | Simos3 AMD flash driver. |
| `SscEepromDriver.bin` | `SscEepromDriver.a66` | `0xF600` | SSC EEPROM driver. |
| `XsscEepromDriver.bin` | `XsscEepromDriver.a66` | `0xF600` | XSSC EEPROM driver. |
| `SSC_93_Driver.bin` | `SSC_93_Driver.a66` | `0xF600` | Microwire `93Sxx` EEPROM driver. |
| `24C0xDriver.bin` | `24C0xDriver.a66` | `0xF600` | I2C `24C02` / `24C04` EEPROM driver. |
| `BootmodeRangeChecksum.bin` | `BootmodeRangeChecksum.asm` | `0xF840` | Range CRC-32. |
| `KWP2000RedirectionFunction.bin` | `KWP2000RedirectionFunction.asm` | relocated | Service-table redirect. Host patches `0xDEAD` and `0x03EF`. |
| `KWP2000DataLoggingFunctions.bin` | `KWP2000DataLoggingFunctions.asm` | relocated | Define-variables handler in the first `0x7C` bytes, then the read handler. Host patches `0x1112`, `0x3334`, `0x5556`, `0x6666`, `0x7778`, and `0x8888`. |

Driver images pad with `0xFF` from the chip-select stubs at `0xF600` to the
driver entry at `0xF640`.

`FX00B_Simos3Driver.bin` compares the erase timeout high word with `0x20`.
The shared `.equ` still says `0x040`, which is the value in
`FX00Bx_Driver.bin`. The Simos3 source overrides the symbol after the
include so the assembled bytes match the checked-in image.

## Assembler

Round-trip uses [`c167asm.py`](../Communication/Resources/c167asm.py).
Load addresses live in the sources: `ORG` in the `.asm` files that have a
fixed RAM address, and `section code at` in the `.a66` drivers. The KWP
stubs assemble at `0` because the host relocates them.
Keil `.a66` files keep `section code at`, `proc` / `endp`, `$include`, and
`CALL` to a near or far label. Short ALU immediates are the assembler
default.
