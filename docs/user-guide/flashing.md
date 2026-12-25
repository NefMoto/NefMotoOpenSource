# Flashing

Flash read and write are on the **Flashing** tab, for KWP2000 and boot mode. Connect first ([Getting started](getting-started.md)).

Physical EEPROM is the **EEPROM** tab. [EEPROM](eeprom.md). If a write fails, see [Troubleshooting](troubleshooting.md).

## Layout

Unlike boot mode, KWP has no way to see the flash chip ID. Pick the layout
manually in the combo:

- `29F800BB` — 1 MB, bottom-boot (most ME7.x ECUs)
- `29F400BB` — 512 KB, bottom-boot (older ME7.x ECUs)
- `29F200`, `29F200BB` — 256 KB (M3.8.x/M5.9.2)

Generally not used for ME7.x ECUs:

- `29F800`, `29F800BT` — 1 MB
- `29F400`, `29F400BT` — 512 KB

BB and BT are the same size with the small sectors at opposite ends. The wrong one can program most of the chip and then fail on the boot cluster. That message is **Wrong Flash Layout**. [Wrong Flash Layout](troubleshooting.md#wrong-flash-layout).

Most ME7 ECUs are `29F800BB` or `29F400BB`. An M3.8.x/M5.9.2 file is chosen by the ident in the file, not by this list. [M5.9.2](bootmode.md#m38x-and-m592).

## File

**File > Choose Flash File** loads a `.bin`. The size has to match the layout.

**Verify Checksums** checks the ME7 checksums in the loaded file. In boot mode it checksums each sector on the ECU. [Bootmode](bootmode.md#flash). There is no Checksum tab, and **Correct Checksums** is not on this one.

## Read

- **Full Read Flash** reads the whole flash.
- **Diff Read Flash** reads sectors that differ from the selected file. On KWP the first sector is always read to prevent P0602. Later sectors are skipped when the checksum matches. Boot mode skips every matching sector

If the ECU does not serve checksums, diff read is not possible. Every sector must be read. **OK** response to the warning dialog reads them all. **Cancel** stops.

**Cancel Current Operation** during a KWP read waits for the current request, then attempts to finish the sequence needed to prevent triggering `P0602`. Cancel again to stop at once. That second cancel leaves the bit that causes `P0602` to be set, as does a cancel before the first sector finishes. [P0602](clearing-P0602.md).

If the chip looks larger than the layout (a 512 KB chip mirrored into 1 MB, or a 1 MB chip with a 512 KB layout), the read asks:

- **Yes** compares a sample at the start of the layout with the same offset above it
- **No** continues with this layout
- **Cancel** stops

A match is strong evidence of a mirror, not proof of the chip size. A mismatch usually means the layout is too small. Try `29F800`. [Issue #80](https://github.com/NefMoto/NefMotoOpenSource/issues/80).

## Write

- **Full Write Flash** writes every sector in the layout
- **Diff Write Flash** writes sectors whose checksum does not match the file. It is greyed out for an M3.8.x/M5.9.2 file. A full match skips every sector and leaves the connection open. A write that erases a sector disconnects at the end. A successful Diff Write reports how many sectors were written and how many matching sectors were skipped
- **Verify Write** is on by default. KWP reads the sector back. Boot mode checksums it on the ECU. A matching boot-mode sector is still skipped before erase
- **Verify Read** is on by default. On a bottom-boot KWP read it checksums every sector. Unchecked, that read checksums only sectors 0-3, and a boot-mode read does not checksum. The box is off when sector 0 is not 16 KB

A KWP write opens a programming session first. If that session does not start, nothing is erased. If the ECU will not serve a checksum, the write asks before erasing every sector in the file. **Cancel** stops. **OK** writes every loaded sector.

A properly finished KWP write clears the programming flag that would otherwise cause `P0602` to be set. [P0602](clearing-P0602.md).

The write asks you to confirm:

- The file matches the layout, including BT or BB
- The engine is off and the battery is at least 12 V
- Adaptations will reset
- The write can run without interruption

**ME7.5 on the bench:** pin 121 has to be at +12 V. Facing the ECU connector, it is the top right large tab on the small connector, on the same switched +12 V as pins 3, 21, and 62. Ident can succeed while programming fails if that pin is floating.

![ME7.5 pin 121 on the small connector](../images/me7.5-pin-121.svg)

**M5.9.2:** set pin 43 to +12 V before power, and hold it for a write. Turn it off for a read. Facing the ECU connector, pin 43 is on the top row of the large block, third from the left of that row. [M5.9.2](bootmode.md#m38x-and-m592).

![M3.8.x/M5.9.2 pin 43 on the large connector](../images/m3-m5-pin-43.svg)

### After a successful write

[Ident says RAM program after a write](troubleshooting.md#ident-says-ram-program-after-a-write).

### After an abort

Stay powered and retry. M5.9.2 power-cycles instead. [Ident says RAM program after a write](troubleshooting.md#ident-says-ram-program-after-a-write). [M5.9.2 write fails](troubleshooting.md#m592-write-fails). [Wrong Flash Layout](troubleshooting.md#wrong-flash-layout).

## Erase

There is no erase button. A write erases sectors as it goes.

**Sector Erase Failed** is persistent data on a sector that is not a BT/BB boot cluster:

- **Yes** erases the entire flash and starts the write again. If that write fails, the ECU may not boot. Recover with [Bootmode](bootmode.md)
- **No** skips that sector
- **Cancel** stops

Do not use a full erase to fix a BT/BB mismatch.

## Command line

`ecuflash.exe` stays in `C:\Program Files\NefMotoECUFlasher`, next to the memory layouts, and setup adds `bin` to the machine PATH, so open a new command window before `ecuflash` works from another directory. Flash read and write match this tab and ask before connecting. Info, DTC, verify, reset, immo off, and lockout clear connect without that prompt.

```text
ecuflash --version
ecuflash <layouts|usb>
ecuflash <kwp|bootmode> info [boot.txt]
ecuflash kwp dtc read [dtcs.txt]
ecuflash kwp dtc clear
ecuflash bootmode immo off [--95040|--95P08|--95080|--95160] [backup.bin]
ecuflash bootmode lockout clear [--95040|--95P08|--95080|--95160] [backup.bin]
ecuflash bootmode eeprom <read|write> [--95040|--95P08|--95080|--95160] eeprom.bin
ecuflash bootmode verify image.bin
ecuflash bootmode reset
ecuflash kwp read full --layout <29F800BB|29F400BB|29F200|...> out.bin
ecuflash kwp read full --layout <1M|512k|256k|...> out.bin
ecuflash kwp <read|write> cal out.bin
ecuflash kwp read eeprom --slow eeprom.bin
ecuflash <kwp|bootmode> read full out.bin
ecuflash bootmode read onchip low.bin high.bin
ecuflash <kwp|bootmode> read diff base.bin out.bin
ecuflash <kwp|bootmode> write <full|diff> image.bin
```

- Results go to stdout, or to a trailing FILE. Errors, progress, prompts, and `Elapsed` go to stderr.
- `-h` and `-?` print the usage. `--help` prints the command list. `--version` prints the version. None of them connect.
- `-v`, `-vv`, and `-vvv` add USER, LOG, and DEV detail. `-d` prints the protocol trace. With `-vv` or higher, those detail lines start with elapsed time from command start. `-d` TRACE lines use the same prefix.
- `usb` lists each FTDI, CH340, or OpenPort cable. `--usb N` picks that index. The first free cable is used when it is omitted. OpenPort does KWP2000 and bootmode. [Getting started — Cable](getting-started.md#cable)
- `layouts` prints the layout names. `--layout` with no name does the same.

### KWP2000 commands

- `kwp info` reads the ECU identification. A trailing FILE saves the lines. The default is fast init, which may not work. No reply on fast init recommends passing `--slow`.
- `kwp dtc read [FILENAME]` reads the DTC list and displays it or writes it to a file if a filename is provided.
- `kwp dtc clear` clears the DTC list
  - It cannot clear the [P0602](clearing-P0602.md) programming flag.
  - Default is fast init, which may not work. Try `--slow`.
  - On an M3/M5 OTP boot the command says OTP does not support DTC. `kwp dtc obd` reads stored and pending codes at address `0x33`. [Getting started](getting-started.md#logging-and-dtcs)
- `kwp read eeprom --slow FILE` (M3.8.x/M5.9.2 only) copies the 24C02, 256 bytes, with pin 43 off. It does not write the chip, and it is separate from `bootmode eeprom read`. A missed block is `FF` in the file, and the command warns on stderr. A 24C02 file prints Immo, Software, and Part. [M5.9.2](../M5.9.2.md). It is unlikely to work without `--slow`.
- `kwp write full FILE` writes the file.
  - An M3.8.x/M5.9.2 file is 128 KB or 256 KB with `/1/M3.8` or `/1/M5.9` in the ident, and it needs no layout.
    - With no `--baud` the speed is 38400. On that M3.8.x/M5.9.2 write, `--baud` 10400 or 9600 stays at 10400.
    - `--dry-run` reads the identification and stops before the write. [M5.9.2](../M5.9.2.md)
  - Any other file is an ME7 write and needs a matching layout. `kwp write diff` skips matching sectors. An M3.8.x/M5.9.2 file is refused
- `--layout` is a name from [Layout](#layout), or `1m`, `512k`, or `256k`. Case does not matter. A 1 MB, 512 KB, or 256 KB file selects `29F800BB`, `29F400BB`, or `29F200` when `--layout` is omitted. Any other length asks for `--layout`.
- `kwp read cal` and `kwp write cal` need `--slow`. That transfer is not a full flash. The wake stays at 10400. With no `--baud` the session is 38400. `--baud` 10400 or 9600 stays at 10400. [M5.9.2](../M5.9.2.md)
- All KWP commands use fast init unless you pass `--slow` or you are using `write` with a M3.8.x/M5.9.2 file.
- The allowed baud rates are 124800, 52800, 38400, 10400, and 9600. The default is 124800.

### Bootmode commands

- `bootmode info`, `bootmode verify`, and `bootmode reset` need the ECU already in boot mode. [Bootmode](bootmode.md#flash)
- `bootmode eeprom read FILE` saves the chip. `bootmode eeprom write FILE` writes that file and asks first. The length has to match the part. With no part flag the CLI chooses the part and pin. `--95040` forces P4.7. `--95P08`, `--95080`, and `--95160` force P6.3. [EEPROM](eeprom.md#command-line)
- `bootmode immo off` and `bootmode lockout clear` read the chip, edit it, save a backup, and write it back. The same part flags apply. A trailing FILE names the backup. An existing backup is left in place and the chip is not written. [EEPROM](eeprom.md#immo-lockout-and-p0602)
- A write, verify, or EEPROM write takes one input FILE. A full read or EEPROM read takes one output FILE. A diff read takes BASE then OUT. An on-chip read takes LOW then HIGH. Info, DTC read, immo off, and lockout clear take an optional FILE.
- Boot mode defaults to 57600 baud.
- `--no-verify` matches clearing **Verify Read** or **Verify Write**.
- `-f` answers/skips `Press Enter to continue. Ctrl-C aborts.` prompts.

## Next

- [EEPROM](eeprom.md)
- [Bootmode](bootmode.md)
- [P0602](clearing-P0602.md)
- [Troubleshooting](troubleshooting.md)
- [Getting started](getting-started.md)
