# Flashing

Flash read and write on the **Flashing** tab, for KWP2000 and bootmode. Connect first ([Getting started](getting-started.md)). Back up with a **read** before any write.

Physical EEPROM read/write is the **EEPROM** tab. See [Bootmode](bootmode.md).

If a write fails, see [Troubleshooting](troubleshooting.md).

## Layout

KWP has no flash chip ID. You pick the XML in the layout combo:

- `29F800BT` — 1MB, **top-boot** small-sector cluster
- `29F800BB` — 1MB, **bottom-boot**
- `29F800` — 1MB, sixteen 64KB sectors (no boot cluster)
- `29F400` / `29F400BB` / `29F400BT` — 512KB
- `29F200` / `29F200BB` — 256KB

BT vs BB is the same density with the small sectors at opposite ends. A write with the wrong orientation can program most of the chip, then fail on the boot cluster. That is **Wrong Flash Layout**, not “persistent data.” Recovery: [Wrong Flash Layout](troubleshooting.md#wrong-flash-layout).

Most ME7.x ECUs are **29F800BB** (1MB) or **29F400BB** (512KB).

M5.9.2 is typically **29F200** (256KB).

BT is rarely seen on Bosch ECUs.

## File

**File > Choose Flash File** loads a `.bin` (or any file). Size must match the selected layout. The path stays in the box on the Flashing tab.

**Verify Checksums** checks ME7 checksums in the loaded file. Connected in boot mode, it checksums each sector on the ECU. See [Bootmode](bootmode.md#flash). There is no separate Checksum tab. **Correct Checksums** is not on the tab.

## Read

- **Full Read Flash** — whole layout, checksummed as **Verify Read** sets (below), then saved. A boot-mode read sends no `0xC5`. A KWP read whose sector 0 is not 16 KB at `0x800000` also sends no checksum.
- **Diff Read Flash** — sectors that differ from the loaded file. On KWP the first sector is always uploaded. Later sectors are checksum skips when that checksum is served. A development checksum `0x22` uploads the remaining sectors in that session. Boot mode skips every matching sector, including the first.

A KWP read opens a development session from the default session, then logs in again. A refused login stays in that session and the upload probe is still sent. Programming opens once if the development session does not start, or if the probe returns `0x11`, `0x90`, or `0x33`. A general reject stays out of the programming kernel.

If the development checksum is not served, the read stays in that session and uploads every sector. It does not open programming, so it does not set the programming flag. A programming-session checksum that is not served, or a subfunction-not-supported reply, asks before the transfer changes. **OK** reads every sector. **Cancel** stops the read.

**Cancel Current Operation** during a KWP read waits for the current request, then clears the EEPROM bit behind `P0602` before it stops, and reports "Reading ECU flash memory cancelled." Cancel again to stop at once; that leaves the bit set, as does a cancel before the first sector finishes.

Engine off. Confirmation dialogs include the ME7.5 pin 121 hint when connected over KWP.

If addressable flash extends past the selected layout (512KB chip mirrored into 1MB, or a 1MB chip with a 512KB layout), NefMoto asks whether to check for a mirror:

- **Yes** — compare a sample at the start of the layout with the same offset above it
- **No** — continue with this layout
- **Cancel** — abort

A matching sample is strong evidence of mirroring, not proof of chip size. A mismatch usually means the layout is too small (try `29F800`). Example: [issue #80](https://github.com/NefMoto/NefMotoOpenSource/issues/80).

## Write

- **Full Write Flash** — every sector in the layout
- **Diff Write Flash** — sectors whose ECU checksum does not match the file. Disabled when the loaded file is M3/M5. A full match skips every sector, does not erase, and leaves the connection open. A write that erases a sector still disconnects at the end.
- **Verify Write** — checked by default. On KWP, the written sector is read back. On boot mode, each programmed sector is checksummed on the ECU. A matching boot-mode sector is still skipped before erase
- **Verify Read** — checked by default. Checked, a bottom-boot KWP full read checksums every sector, and a bootmode read checksums each transferred sector. Unchecked, that KWP read checksums only sectors 0–3 and a bootmode read does not checksum. Disabled on KWP when sector 0 is not 16 KB at `0x800000`.

A KWP write opens a programming session from the default session. If that fails, nothing is erased. No upload in that session: layout probe skipped, Diff Write still tries sector checksums; unavailable/no-reply asks before erase (**Cancel** stops, **OK** writes every loaded sector). Failed erase-mode checks stay on sector erase.

A finished KWP write clears the programming flag (`P0602`): 2-byte upload+exit if the layout probe opened upload, else three matching checksums (ME7.1.1). Details: [P0602](clearing-P0602.md).

Confirmation requires: valid file and layout (BT vs BB must match the chip), engine not running, battery at least 12 V, adaptations will reset, the process can run uninterrupted.

**ME7.5 on the bench:** pin 121 must be at +12 V for KWP read/write. Facing the ECU connector, it is the top right pin on the small connector, on the same switched +12 V as pins 3, 21, and 62. Ident can succeed while a programming session fails if that pin is floating.

![ME7.5 pin 121 on the small connector](../images/me7.5-pin-121.svg)

**M5.9.2:** pin 43 at +12 V before power is the OTP boot. Hold it at +12 V for a write, and off +12 V for a read. Set it before applying power. In the car the usual OBD pin is 13, bridged to pin 16. Steps: [M5.9.2](bootmode.md#m592).

### After a successful write

[Ident says RAM program after a write](troubleshooting.md#ident-says-ram-program-after-a-write).

### After an abort

Stay powered and retry. M5.9.2 power-cycles instead. [Ident says RAM program after a write](troubleshooting.md#ident-says-ram-program-after-a-write). [M5.9.2 write fails](troubleshooting.md#m592-write-fails). [Wrong Flash Layout](troubleshooting.md#wrong-flash-layout).

## Erase

There is no standalone erase button. Sectors are erased as part of a write.

**Sector Erase Failed** (Yes/No/Cancel) is persistent data on a sector that is **not** a BT/BB boot cluster:

- **Yes** — erase the entire flash and restart the write. If that write then fails, the ECU may not boot; recover with [Bootmode](bootmode.md).
- **No** — skip that sector and continue
- **Cancel** — abort

Do not use entire-flash erase to “fix” a BT/BB mismatch.

## Command line

Flash read and write use the same operations as this tab and print the same confirmation before connecting. `kwp info`, `kwp dtc read`, `kwp dtc clear`, `bootmode info`, `bootmode verify`, `bootmode reset`, `bootmode immo off`, and `bootmode lockout clear` connect without that prompt. The installer places `ecuflash.exe` in `C:\Program Files\NefMotoECUFlasher`, next to the memory layouts.

```text
ecuflash --version
ecuflash <layouts|usb>
ecuflash <kwp|bootmode> info [boot.txt]
ecuflash kwp dtc read [dtcs.txt]
ecuflash kwp dtc clear
ecuflash bootmode immo off [--95040|--95P08|--95080|--95160] [backup.bin]
ecuflash bootmode lockout clear [--95040|--95P08|--95080|--95160] [backup.bin]
ecuflash bootmode eeprom read [--95040|--95P08|--95080|--95160] eeprom.bin
ecuflash bootmode eeprom write [--95040|--95P08|--95080|--95160] eeprom.bin
ecuflash bootmode verify image.bin
ecuflash bootmode reset
ecuflash kwp read full --layout <29F800BB|29F400BB|29F200|...> out.bin
ecuflash kwp read full --layout <1M|512k|256k|...> out.bin
ecuflash kwp read cal out.bin
ecuflash kwp read eeprom --slow eeprom.bin
ecuflash kwp write cal image.bin
ecuflash <kwp|bootmode> read full out.bin
ecuflash bootmode read onchip low.bin high.bin
ecuflash <kwp|bootmode> read diff base.bin out.bin
ecuflash <kwp|bootmode> write <full|diff> image.bin
```

- No arguments, `-h`, and `-?` print the usage and exit. `--help` prints the command descriptions and options. `--version` prints the build version and exits. None of them connect.
- Product lines (`usb`, `layouts`, `info`, `dtc read`) go to **stdout**, or only to a trailing FILE when that file is set. Errors, long-op progress (`%`), prompts, and verbose detail go to **stderr**. Default stderr is quiet except errors and progress.
- `-v` / `--verbose` (repeat as `-vv` / `-vvv`) adds stderr detail: USER, then LOG, then DEV. `-d` / `--debug` prints TRACE protocol traffic on stderr (independent of `-v`).
- `usb` prints each FTDI or CH340 device as index, type, free or in use, description, and serial. It does not connect and does not open the serial node. `--usb N` selects that index. The first free device is used when `--usb` is omitted. On macOS, genuine FTDI uses the built-in driver (`/dev/cu.usbserial-*`) and CH340 needs WCH's DriverKit extension (`/dev/cu.wchusbserial*`). On Linux, the kernel drivers create `/dev/ttyUSB*` or `/dev/ttyACM*`. A later command opens the node, which usually requires the `dialout` group. Set an FTDI latency timer to 2 ms. [Getting started — Cable](getting-started.md#cable).
- `layouts`, and `--layout` with no name, print each layout basename. They do not connect. Pass one of those names to `--layout`.
- `kwp info` reads ECU identification. The first line is `KWP1281 Identification` or `KWP2000 Identification`. A held session then prints `Part Number` and `Component String`. Later component blocks are further lines under that value. It does not send `10 81`. After `7F 10 12`, one `1A 87` follows. A spare-part string, or `7F 1A 12`, reads the scaling table and each option in it, then `1A 9C` when the table omits flash status. That read sets communication timing from the limits when the record can be set. A negative reply on one option is skipped. No reply stops the read. A silent `1A 87` does not open the session again. A reply that is not ASCII prints its bytes in hex. When every nibble is a decimal digit, the line is the digits and `(BCD)`. Lines go to stdout; a trailing FILE writes them to a file instead of stdout.
- `kwp read eeprom` copies the 24C02, 256 bytes, on the held KWP1281 session. Pass `--slow`. Pin 43 stays off +12 V. It does not write the chip. This is not `bootmode eeprom read`. When the marker `12 68 30 12` is at `0x00` and `0x60`, it prints Immo, Software, Part, and the record checksum. Immo `0xA0` is enabled, `0x50` is disabled, and `0xF0` is none. Any other immo byte is unk. A missing marker prints that the marker was not found. The file is still saved.
- `kwp write diff` writes sectors that differ from FILE. An M3/M5 file is refused and nothing is sent. `kwp write full` writes FILE. A 128 KB or 256 KB file with `/1/M3.8` or `/1/M5.9` in the ident fast-inits `0x11` only, sends `10 85 50` before the key, erases, and does not need a layout. The one attempt is not spent on `0x10`. `--baud` 10400 or 9600 selects `10 85 14` at 10400. `--slow` does not apply. Any other file stays the ME7 writer. A refused `10 81` does not choose the writer. Sending the key and then `10 85` does not write. See [M5.9.2](../M5.9.2.md).
- `bootmode info` reads the boot-mode ECU information. The ECU must already be in boot mode. Lines go to stdout; a trailing FILE writes them to a file instead of stdout. See [Bootmode](bootmode.md).
- `kwp dtc read` prints each diagnostic trouble code on stdout, the same list as **Read DTCs**, from the `0x01` session. A trailing FILE writes those lines to a file instead of stdout. `kwp dtc clear` clears that list in the same session, the same tester clear as **Clear DTCs**. It does not checksum the programming flag. A programming session must be left with an ignition cycle first. A held M5.9.2 session uses the KWP1281 fault list. A refused `10 81` stays the ME7 session. A `7F 18 11` reply fails the read. A fast init that is not answered is still the `0x01` read. Pass `--slow`. `kwp dtc obd` is a separate session at address `0x33`: mode `03`, then mode `07`, then stop. It does not open `0x01`, and `kwp dtc read` does not open `0x33`. See [Getting started](getting-started.md#logging-and-dtcs).
- `bootmode eeprom read` reads the physical EEPROM and saves it. It does not write the chip. A trailing FILE is required. An existing file is left in place. `bootmode eeprom write` writes that FILE to the chip and asks before writing. `-f` answers that prompt. The file length must match the part. Checksums are not changed. The write is verified unless `--no-verify` is set. With no part flag the CLI reads the chip and chooses the part and pin. A pin that does not answer is tried as the other ME7 select, P4.7 or P6.3. `--95040` forces 512 bytes on P4.7. `--95P08`, `--95080`, and `--95160` force those parts on P6.3. The part letters are not case sensitive. A match prints the page checksum OK line. A `95040`, `95P08`, `95080`, or `95160` also prints Immo, SKC, `P0602`, and Lockout from the first 512 bytes. A 256-byte read with the marker `12 68 30 12` at `0x00` and `0x60` prints Immo, Software, Part, and the record checksum. A mismatch is reported and the file is still saved. Page 31 names `--95160 (2kB)`. A few bad pages mean the image is damaged. Every page failing can be the wrong part or an image with no checksums. The ECU must already be in boot mode.
- `bootmode immo off` reads the physical EEPROM, sets the immo bytes, saves the image from before that edit, and writes the chip. A `95160` is 2048 bytes on P6.3, and Immo Off uses the same map window. See [Bootmode](bootmode.md). The ECU must already be in boot mode. With no part flag the CLI reads the chip and chooses the part and pin. `--95040` forces SSC, 512 bytes, chip select P4.7 (ME7.1 and ME7.5). `--95P08` selects the 1024-byte part with A8 and A9 in the opcode. `--95080` selects the 1024-byte 16-bit part. Both use P6.3. The part letters are not case sensitive. `--95160` selects a `95160`, 2048 bytes, on P6.3. The bytes at `0x012` and `0x022` are set to `0x02` when each is `0x01`. `0x02` and `0x04` stay. Any other value refuses the edit and the chip is not written. A `07K906032` image with that part number at `0x142`, whose pair is not `0x01`, `0x02`, or `0x04`, writes `0x33` at `0x00C` and `0x01C` instead. `0x002` stays. Page 1 and page 2 checksums are corrected when those status bytes change. The default backup name is `eeprom-` plus the part, then `-before-immo.bin`. A trailing FILE chooses that backup. An existing file is left in place and the chip is not written. The write is verified unless `--no-verify` is set. If immo is already off, the chip is not written. Immo Off refuses before any write when every checksummed page fails, or when the only miss is page 31 and that page matches with bit 6 clear, and names the part to try. See [Bootmode](bootmode.md).
- `bootmode lockout clear` reads the physical EEPROM, clears the lockout words at `0x1EC`/`0x1ED` and `0x1FC`/`0x1FD`, saves the image from before that edit, and writes the chip. The same edit as **Reset Lockout**. The `P0602` flag and counters stay. Page 30 and page 31 checksums are corrected. The same part flags as `immo off` apply. The default backup name is `eeprom-` plus the part, then `-before-lockout.bin`. A trailing FILE chooses that backup. An existing file is left in place and the chip is not written. The write is verified unless `--no-verify` is set. If the lockout bytes are already `00 00`, the chip is not written. See [Bootmode](bootmode.md).
- File arguments come after the command words. A write, verify, or EEPROM write takes one input FILE. A full read or EEPROM read takes one output FILE. A diff read takes BASE then OUT. An on-chip read takes LOW then HIGH. Info, DTC read, immo off, and lockout clear take an optional trailing output FILE.
- `--layout` is a basename from [Layout](#layout), or `1m`/`1mb` (`29F800BB`), `512k`/`512kb` (`29F400BB`), or `256k`/`256kb` (`29F200`). Case does not matter. When an input FILE is present and `--layout` is omitted, those same three sizes are selected from the file length. Any other length asks for `--layout`. `kwp read cal` copies `0x0000`-`0xBFFF` (49152 bytes) on the held session. That is not a full flash. `kwp read full` does not do that read. `kwp write cal` erases and writes that range with the wake at 10400. With no `--baud` the session is 38400. `--baud` 10400 or 9600 stays at 10400. 38400 and above use 38400. Other KWP commands default to 124800. The ident in the file must match the ECU. A longer file uses the first 49152 bytes. `29F800BB` is not assumed. The image length must match the layout before a full write starts.
- KWP uses fast init. `--slow` uses slow init. `kwp read cal`, `kwp write cal`, and `kwp read eeprom` need `--slow`. An M3/M5 `kwp write full` fast-inits `0x11`. No `--baud` sends `10 85 50` at 38400. `--baud` 10400 or 9600 sends `10 85 14` at 10400. 38400 and above stay at 38400. `--slow` does not apply. The quiet log prints the baud and the byte, for example `10400 baud (0x14).` `-v` says the speed byte goes out before the key. After an accepted speed byte the writer reads the timing limits and sets the inter-byte gap from the P4 byte. The other timing values stay at the tester defaults. A reply that is not 6 bytes, or a refused set, keeps the 5 ms gap, and erase still starts. `--baud` sets the session baud for other KWP commands. The default list is 124800, 52800, 38400, 10400, 9600.
- Boot mode defaults to 57600. The ECU must already be in boot mode. A monitor this tool uploaded keeps the hello byte, and a later connect uses it. An unrecognized monitor prints `Reboot the ECU. This monitor was not uploaded by this tool.` See [Bootmode](bootmode.md). Diff read and diff write checksum each sector on the ECU. Boot mode reads the chip id and builds the layout. A boot-mode write checksums each programmed sector unless `--no-verify` is set. `bootmode verify FILE` checksums each sector against that file. `bootmode read onchip LOW HIGH` reads 32768 bytes at `0x000000` and the on-chip flash from `0x018000` through the end `IDMEM` names. A 512 KB part stops at `0x08FFFF`. A 768 KB part reads through `0x0CFFFF`, and an 832 KB part through `0x0DFFFF`. `bootmode info` prints the identification registers and that window. `0x0403` is ST. `0x1820` is Infineon. A C167CS id selects P4.7. A read of zeros prints `not present`. It does not read the external chip. `bootmode reset` sends command `0x32` and closes the port. See [Bootmode](bootmode.md#flash).
- `--no-verify` matches clearing **Verify Read** or **Verify Write**. On a full KWP read of a bottom-boot layout whose first sector is 16 KB at `0x800000`, that checksums the first four sectors instead of every sector.
- Press Enter to continue. Ctrl-C aborts. `-f` and `--force` answer the confirmation prompts and do not wait. On **Sector Erase Failed** they stop the write. They do not erase the entire flash. A mirror question runs the sample check. A cancelled write does not connect.
- There is no erase command. A write erases sectors as part of the write.

## Next

- [Bootmode](bootmode.md)
- [P0602](clearing-P0602.md)
- [Troubleshooting](troubleshooting.md)
- [Getting started](getting-started.md)
