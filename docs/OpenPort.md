# OpenPort 2.0 K-line

This page is the cable protocol for the Tactrix OpenPort 2.0 on KWP2000 and bootmode. End-user steps are in [Getting started - Cable](user-guide/getting-started.md#cable).

The 64-bit app speaks the cable itself. It does not load `op20pt32.dll`. Cable sources are under `OpenPort/`. The NefMoto adapter is `Communication/OpenPortCommunicationDevice.cs`.

## USB identity

| Id | Meaning |
| --- | --- |
| `0403:cc4d` | OpenPort 2.0 CDC. Serial node or Windows COM / Tactrix GUID / WinUSB |
| `0403:cc4c` | Same cable with a microSD card. Storage, no K-line. Remove the card |
| `0403:cc4b` | Bootloader. Not used |

`0x0403` alone is not FTDI. Mapping uses the product id. A real FTDI UART stays FTDI.

Windows opens, in order: a COM port when `usbser.sys` bound the cable, the Tactrix device interface `{6d1781b7-c987-4f6c-8d4f-1efc098bea67}` when `openport.sys` is bound, then WinUSB bulk `0x02` / `0x82` after CDC `SET_CONTROL_LINE_STATE`. macOS uses `/dev/cu.usbmodem*`. Linux uses `/dev/ttyACM*`. The CDC line rate is not the K-line baud.

## Wire protocol

Host commands are ASCII lines ending in `\r\n`, sometimes followed by payload bytes in the same write. The device answers with ASCII `ar...` lines. Received K-line bytes arrive as binary `ar3` / `ar4` frames on the same stream. After `ar`, a digit is a frame and a letter is a reply.

Open with `\r\n\r\n`, then `ati`, then `ata`. Every command except `ati` carries a sequence number from 256. Never send `atx`.

K-line connect:

- `ato3 4608 10400 0 <seq>` - ISO9141, `ISO9141_NO_CHECKSUM` (`0x0200`) and `ISO9141_K_LINE_ONLY` (`0x1000`)
- Pass-all filter immediately: `atf3 1 0 1 <seq>` plus mask `00` and pattern `00`
- `att3 <len> 0 <budget_us> <seq>` plus the raw K-line bytes. The timeout must be non-zero
- Channel 4 is ISO14230 on the same K line: `ato4 4608 10400 0 <seq>`. Channels 3 and 4 cannot both be open. Fast init closes channel 3 and opens channel 4

`DATA_RATE` (`ats3 1 <baud>`) is writable on ISO9141 channel 3. KWP opens at 10400. Bootmode writes the host rate: 9600, 19200, 38400, 57600, or 124800. `atg3 1` reads the rate back.

Bootmode turns `LOOPBACK` on (`ats3 3 1`) and keeps status `0x20` payload bytes so `SendBytes` can match the cable echo. KWP leaves `LOOPBACK` off and drops those frames. Close writes `LOOPBACK` off. DTR, RTS, and break stay unused. The boot pin is grounded by hand.

P timers stay raw for both sessions: `P1_MAX` 1, `P3_MIN` 0, `P4_MIN` 0. Default `P4_MIN` 10 inserts about 5 ms between TX bytes.

## Wakeups

The firmware owns five-baud and the 25/25 ms fast-init pulse. Host `SetBreak` is not used.

- Slow init: `ats3 33 0 <seq>` (`FIVE_BAUD_MOD` 0, ISO9141-2 / ISO14230 inverses), then `atw3 <address decimal> <seq>`. Reply `arw` carries the key bytes. The firmware sends `~KB2` and, on a KWP2000 wake, reads `~address`. `DATA_BITS` is `0` (J2534: 8 data bits) and `PARITY` is none, so a KWP1281 complement such as `0xF0` is a full byte. `P1_MAX` is 1 (0.5 ms), `P3_MIN` is 0, and `P4_MIN` is 0 so each K-line byte is delivered and sent without the ISO9141 message timers
- Fast init: close channel 3, open channel 4, then `aty4` with the `StartCommunication` bytes so the firmware pulses and sends the request. The reply is injected into the receive queue. If that is refused, `aty4 0 0 <seq>` pulses only (`are 7`) and the existing `StartCommunication` send follows as one `att`

KWP skips dumb-mode `0xF0` echo and does not consume transmit echo. Bootmode consumes the `LOOPBACK` echo.

## Out of this slice

CAN, TP2.0, ISO15765, and a 32-bit J2534 helper.
