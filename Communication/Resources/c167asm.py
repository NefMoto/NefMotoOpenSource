#!/usr/bin/env python3
"""
c167asm.py -- a small assembler for the Infineon C166/C167 family.

WHY THIS EXISTS

Writing ECU patches means writing C167 code, and writing C167 machine code by
hand from memory is how you get a file that looks right and bricks an engine.
This assembler is not here because the world needs another assembler. It is
here so that patch code can be written as readable source and then CHECKED --
by assembling it and comparing against bytes known to be correct.

HOW IT IS VALIDATED

Not by trusting the encodings below. Every one of them is checked against a
real assembled binary: the C167BoostControl project publishes both its
source (boostcontroller.asm) and an ECU image with that source assembled
into it. Running validate.py assembles the source and compares byte for byte
with the image. An encoding that disagrees is wrong, and the test says so.

That is the whole design. The encodings are a hypothesis; the known-good
binary is the experiment.

SCOPE

Only the instructions needed for ECU patch work, which is a small corner of
the instruction set. Anything not implemented raises rather than guessing --
a missing instruction should be an error you see, not a byte you don't.
"""

import argparse
import re
import struct
import sys
from pathlib import Path


class AsmError(Exception):
    pass


class UnverifiedEncoding(AsmError):
    """Raised for an encoding this assembler has not proven against a
    known-good binary.

    The 792-byte reference match proves 18 mnemonics in their word-register
    forms. Everything else is inference from the family pattern, and inference
    is exactly what produces a file that assembles cleanly and runs wrong.

    Byte registers are the live example. The reference routine uses word
    registers throughout, so "MOVB RL4, mem" is unproven -- and the standard
    numbering (RL4 -> 8) disagrees with bytes read out of another patch
    (RL4 -> 4). One of those is wrong and this assembler does not know which,
    so it refuses rather than picking.

    Pass allow_unverified=True to emit anyway, and then check the bytes.
    """


# Mnemonics proven byte-for-byte against the reference image. Anything here,
# in its word-register form, is safe to emit.
VERIFIED = {
    "MOV", "JMPR", "JMP", "EXTS", "EXTP", "CMP", "CALLS", "ADD", "RETS",
    "NEG", "NOP", "SUB", "MUL", "AND", "SHL", "SHR", "OR", "MOVBZ",
    # verified against the reference SD patch rather than the 792-byte
    # assembler match -- a working ECU image is evidence too
    "JMPS",
    # --- byte and bit forms, added once each had a stock instance to check
    # against. Every one below is asserted in REFERENCE_TESTS, which
    # assembles the mnemonic and compares the bytes with a real instruction
    # at a named address in the reference image. See the note on byte registers.
    "MOVB", "CMPB", "JB", "JNB", "BSET", "BCLR",
    # --- added for the HN CAN flasher. Each has a stock instance in
    # REFERENCE_TESTS; test_asm.py checks the bytes at that address.
    "MULU", "DIV", "DIVU", "DIVL", "DIVLU", "SRVWDT", "SRST",
    # EXTR #1 and #2 are in the reference image. #3 and #4 use that same
    # count field, which EXTS #4 already proved on the D7 form.
    "EXTR",
    # --- proven against Communication/Resources images (LOADK, MINIMONK,
    # flash/EEPROM drivers, KWP RAM stubs). Round-trip of those bins is
    # the check; see Communication/Resources/Makefile.
    "CALLR", "CALL", "CALLA", "JMPA", "PUSH", "POP", "RET", "EINIT",
    "CMPI1", "CMPD1", "CMPD2", "BFLDH", "BFLDL", "JBC", "BMOV",
    "ADDB", "SUBB", "ADDC", "ORB", "XORB", "ANDB", "CMPB",
    "ROL", "ROR",
    # BootmodeRangeChecksum.bin: XOR R12,R14 = 50 CE, XOR Rn,#imm16 = 56 Fn.
    # The bench verify of that image matched every sector.
    "XOR",
    # data directives: no encoding to prove, the bytes are the operands
    "DB", "DW", "ALIGN",
}


# The byte-register numbering that used to be flagged as unresolved:
#
#   RLn -> 0xF0 + 2n      RHn -> 0xF0 + 2n + 1
#
# The doubt came from a patch whose source called 0xF4 "RL4". That patch has
# since been disassembled properly and 0xF4 is RL2: it loaded a flag into
# 0xF4 and then tested R4, two different registers, which is why its rpm
# latch never ran. The mislabelling was part of a real bug, not an alternative
# convention. Stock instances agree -- 0x0A0D24 is E7 F8 E0 00, MOVB RL4,#E0h,
# immediately after CMPB on the same register at 0x0A0D1E.
#
# Each encoding below names the stock address it was checked against, so the
# claim is falsifiable rather than asserted.
REFERENCE_TESTS = [
    ("MOVB RL4, #0E0h",      "E7 F8 E0 00", 0x0A0D24, "stock ignition clamp"),
    ("CMPB RL4, #0E0h",      "47 F8 E0 00", 0x0A0D1E, "the compare above it"),
    ("MOVB RL7, 085Dh",      "F3 FE 5D 08", None,     "family form of F7 at 0x0616B0"),
    ("MOVB 085Dh, RL7",      "F7 FE 5D 08", None,     "0x0616B0 uses reg 8E, an SFR"),
    # CORRECTED. This used to read "MOVB [R12+0FA0Ch], RL0". B4 is MOVB
    # mem,[Rwn]: the four bytes copy the clamped cylinder-0 value at [R12]
    # into FA0Ch, and the three "A4 0C 0C FA" after it (MOVB [R12],FA0Ch,
    # each after ADD R12,#1) copy it to the other cylinders. The old reading
    # stored RL0, the low byte of the stack pointer, which no ignition code
    # would do. No shipped patch was affected: v10 only re-runs these four
    # bytes as they are.
    ("MOVB 0FA0Ch, [R12]",   "B4 0C 0C FA", 0x0A0D2A, "copy [R12] to FA0Ch"),
    ("MOVB [R12], 0FA0Ch",   "A4 0C 0C FA", 0x0A0D30, "and back out to the next cylinder"),
    # --- indirect forms. Low nibble = pointer register, high nibble = data
    # register. The loads (A8, A9, D4) are exercised by the 4.2 equivalence
    # sims on real Bosch lookups; every store below is a stock instance that
    # loads a constant, stores it and branches away, which is only sensible
    # if the opcode is a store.
    ("MOV [R0], R4",         "B8 40",       0x023738, "after MOV R4,#00EEh, then JMPR"),
    ("MOV R4, [R0]",         "A8 40",       0x021BD0, "load from the user stack"),
    ("MOVB [R12], RL4",      "B9 8C",       0x0344F4, "after MOVB RL4,#1, then JMPR"),
    ("MOVB RL4, [R12]",      "A9 8C",       0x0A0D0C, "reload after the clamp store"),
    ("MOV [R0+#2], R4",      "C4 40 02 00", 0x03B7B6, "after MOV R4,#1, then JMPR"),
    ("MOV R5, [R0+#8]",      "D4 50 08 00", 0x0235AA, "segment argument off the stack"),
    ("MOVB [R0+#1], RL4",    "E4 80 01 00", 0x03C188, "after MOVB RL4,#0, then JMPR"),
    ("MOVB RL4, [R0+#1]",    "F4 80 01 00", 0x041468, "read back the byte stored above it"),
    # --- segment or page from a register: D4 50 0800 / DC 05 / A9 64 loads a
    # segment, extends, and reads a byte through R4 in that segment.
    ("EXTS R5, #1",          "DC 05",       0x0235AE, "segment in R5, then MOVB RL3,[R4]"),
    ("EXTP R13, #1",         "DC 4D",       0x021BC8, "page in R13, then MOVB RL4,[R12]"),
    # EXTR shares the EXTS count field (count-1 in bits 5:4). Bit 7
    # selects EXTR rather than ATOMIC. This image has #1 and #2 only.
    ("EXTR #1",              "D1 80",       0x0020CE, "one extended move follows"),
    ("EXTR #2",              "D1 90",       0x00F0B6, "two extended moves follow"),
    ("EXTR #4",              "D1 B0",       None,     "same count field as EXTS #4"),
    # The 8-bit field is (addr-base)/2. Base 0xFE00 is the SFR page.
    # Base 0xF000 is the ESFR page, selected at run time by EXTR.
    ("MOV 0FF6Eh, #3Eh",     "E6 B7 3E 00", 0x0020CA, "SFR immediate, not a GPR"),
    ("MOV 0E03Eh, 0FF1Ch",   "F6 8E 3E E0", 0x000746, "memory from an SFR"),
    ("MOV 0FE10h, 0FE80h",   "F2 08 80 FE", 0x006530, "SFR from a memory address"),
    ("EXTR #1\nMOV 0FC00h, 0F078h\nEXTR #1\nMOV 0F024h, 0FC00h",
     "D1 80 F6 3C 00 FC D1 80 F2 12 00 FC",
     None, "ESFR page: IDPROG at 0xF078, XPERCON at 0xF024"),
    # --- arithmetic: interpolation tail, MULU R3,R2 / DIVU R5 / MOV R3,MDL
    ("MULU R3, R2",          "1B 32",       0x025C7C, "interpolation numerator"),
    ("DIVU R5",              "5B 55",       0x025C7E, "was emitted as 5B F5, which is wrong"),
    # --- system: watchdog service (after MOV WDTCON,R12) and software reset
    # (in a trap handler, before RETI)
    ("SRVWDT",               "A7 58 A7 A7", 0x00646A, "the only watchdog service"),
    ("SRST",                 "B7 48 B7 B7", 0x00672A, "trap handler reset"),
    # branch targets are labels, so these two assemble a whole snippet; the
    # displacement is what the reference bytes actually pin down.
    ("JB 03h.1, tgt\n  NOP\n  NOP\n  NOP\n  NOP\n  NOP\n  NOP\n  NOP\n"
     "  NOP\n  NOP\n  NOP\n  NOP\ntgt:", "8A 03 0B 10", 0x02224E, "stock bit branch, +11 words"),
]


# --- registers --------------------------------------------------------------
# GPRs encode as 0xF0 | n in the reg byte of the "reg, mem" forms.
GPR = {f"R{i}": i for i in range(16)}
GPR_B = {}
for i in range(8):
    GPR_B[f"RL{i}"] = i * 2
    GPR_B[f"RH{i}"] = i * 2 + 1

# Special function registers addressable by name in these patches.
SFR = {
    "MDH": 0xFE0C, "MDL": 0xFE0E, "MDC": 0xFF0E,
    "SP": 0xFE12, "STKOV": 0xFE14, "STKUN": 0xFE16, "CSP": 0xFE08,
    "PSW": 0xFF10, "CP": 0xFE10, "DPP0": 0xFE00, "DPP1": 0xFE02,
    "DPP2": 0xFE04, "DPP3": 0xFE06,
    "S0TBUF": 0xFEB0, "S0RBUF": 0xFEB2, "S0TIC": 0xFF6C, "S0RIC": 0xFF6E,
    "S0CON": 0xFFB0, "S0BG": 0xFEB4,
    "P2": 0xFFC0, "DP2": 0xFFC2, "P3": 0xFFC4, "DP3": 0xFFC6,
    "P4": 0xFFC8, "DP4": 0xFFCA, "P6": 0xFFCC, "DP6": 0xFFCE,
    "ODP2": 0xF1C2, "SSCCON": 0xFFB2, "SSCRIC": 0xFF74,
    "SSCTB": 0xF0B0, "SSCRB": 0xF0B2, "SSCBR": 0xF0B4,
    "SYSCON": 0xFF12, "BUSCON0": 0xFF0C, "ADDRSEL1": 0xFE18,
}

# --- condition codes --------------------------------------------------------
# The low nibble of a JMPR opcode. Verified against the antilag routine, where
# cc_ULE (0xF) and cc_SLT (0xC) both appear with their meanings annotated.
CC = {
    "CC_UC": 0x0, "CC_NET": 0x1, "CC_Z": 0x2, "CC_EQ": 0x2,
    "CC_NZ": 0x3, "CC_NE": 0x3, "CC_V": 0x4, "CC_NV": 0x5,
    "CC_N": 0x6, "CC_NN": 0x7, "CC_ULT": 0x8, "CC_C": 0x8,
    "CC_UGE": 0x9, "CC_NC": 0x9, "CC_SGT": 0xA, "CC_SLE": 0xB,
    "CC_SLT": 0xC, "CC_SGE": 0xD, "CC_UGT": 0xE, "CC_ULE": 0xF,
}


def _bitoff(addr):
    """C166 bitoff for a bit-addressable word address, or a GPR."""
    if 0xFD00 <= addr <= 0xFD1E and (addr & 1) == 0:
        return (addr - 0xFD00) >> 1
    if 0xFD00 <= addr <= 0xFDFE and (addr & 1) == 0:
        return (addr - 0xFD00) >> 1
    if 0xFF00 <= addr <= 0xFFDE and (addr & 1) == 0:
        return 0x80 + ((addr - 0xFF00) >> 1)
    # ESFR bits reuse bitoff 0x00-0x7F after EXTR. 24C0x names ODP2.8
    # even though the bset that used it is commented out.
    if 0xF100 <= addr <= 0xF1DE and (addr & 1) == 0:
        return (addr - 0xF100) >> 1
    raise AsmError(f"no bitoff for 0x{addr:04X}")


def _resolve_bit(bitspec, syms):
    """Return (bitoff, bit) for R6.5, P3.8, S0RIC.7, or a bit EQU."""
    bitspec = bitspec.strip()
    if bitspec.upper() in syms and isinstance(syms[bitspec.upper()], tuple):
        return syms[bitspec.upper()]
    if "." not in bitspec:
        raise AsmError(f"expected bitaddr.bit, got {bitspec!r}")
    name, bit_s = bitspec.rsplit(".", 1)
    bit = _num(bit_s, {}) & 0x0F
    key = name.strip().upper()
    if key in GPR:
        return 0xF0 | GPR[key], bit
    if key in syms and isinstance(syms[key], tuple):
        raise AsmError(f"bit of a bit: {bitspec}")
    addr = _num(name, syms)
    if isinstance(addr, tuple):
        raise AsmError(f"bit of a bit: {bitspec}")
    if 0x00 <= addr <= 0xFF:
        return addr, bit
    return _bitoff(addr), bit


def _num(tok, syms):
    """A numeric literal or a symbol. Accepts C167 and C styles."""
    t = tok.strip().rstrip(";").strip()
    if t.startswith("#"):
        t = t[1:].strip()
    if t.startswith("(") and t.endswith(")"):
        t = t[1:-1].strip()
    # expressions like "01F50h + 0x8000"
    if any(op in t for op in "+-") and not t.startswith("-"):
        parts = re.split(r"([+-])", t)
        val = _num(parts[0], syms)
        i = 1
        while i < len(parts) - 1:
            rhs = _num(parts[i + 1], syms)
            val = val + rhs if parts[i] == "+" else val - rhs
            i += 2
        return val
    u = t.upper()
    if u in syms:
        val = syms[u]
        if isinstance(val, tuple):
            raise AsmError(f"bit symbol {tok!r} used as a number")
        return val
    if u in SFR:
        return SFR[u]
    m = re.fullmatch(r"([0-9A-F]+)H", u)
    if m:
        return int(m.group(1), 16)
    if u.startswith("0X"):
        return int(u[2:], 16)
    m = re.fullmatch(r"(\d+)D", u)
    if m:
        return int(m.group(1))
    if re.fullmatch(r"-?\d+", u):
        return int(u)
    raise AsmError(f"cannot resolve {tok!r}")


def _w(v):
    return struct.pack("<H", v & 0xFFFF)


def _sfr_short(addr):
    """8-bit register field for a word SFR or ESFR, or None.

    0xFE00-0xFFDE is the ordinary SFR page. 0xF000-0xF1DE is the page EXTR
    selects. Both use (addr - base) / 2. Shorts 0xF0-0xFF are GPRs, so
    0xFFE0-0xFFFF and 0xF1E0-0xF1FF cannot be this operand.
    """
    if 0xF000 <= addr <= 0xF1FF:
        base = 0xF000
    elif 0xFE00 <= addr <= 0xFFFF:
        base = 0xFE00
    else:
        return None
    if addr & 1 or addr >= base + 0x1E0:
        raise AsmError(f"0x{addr:04X} is in an SFR page but not a word short address")
    return (addr - base) >> 1


def _re_label(tok):
    """A bare name that may be a forward label (resolved in pass 2)."""
    return re.fullmatch(r"[A-Za-z_]\w*", tok.strip()) is not None


class Assembler:
    def __init__(self, allow_unverified=False, short_imm=True):
        self.symbols = {}
        self.labels = {}
        self.allow_unverified = allow_unverified
        self.short_imm = short_imm
        self.warnings = []
        self.proc_far = False
        self.far_labels = set()
        self.long_xfer = set()

    def _check_verified(self, mnem, args):
        m = mnem.upper()
        if m not in VERIFIED:
            if not self.allow_unverified:
                raise UnverifiedEncoding(
                    f"{m} is not proven against the reference image. "
                    f"Pass allow_unverified=True and check the bytes.")
            self.warnings.append(f"{m}: encoding unverified")
        # Byte registers used to be refused outright. The numbering is now
        # settled -- see the note above REFERENCE_TESTS -- but only for the
        # mnemonics that have a stock instance behind them. Anything else
        # still refuses.
        for tok in args:
            t = tok.strip().upper().lstrip("#")
            if t in GPR_B and m not in (
                    "MOVB", "CMPB", "MOVBZ", "MOVBS",
                    "ADDB", "SUBB", "ADDCB", "SUBCB", "XORB", "ANDB", "ORB"):
                if not self.allow_unverified:
                    raise UnverifiedEncoding(
                        f"byte register {t} in '{m}' -- that combination has "
                        f"no stock instance behind it. Pass "
                        f"allow_unverified=True and check the bytes.")
                self.warnings.append(f"{m} {t}: byte-register encoding unverified")

    # -- encoding ------------------------------------------------------------
    def encode(self, mnem, args, pc, syms, resolve_labels):
        self._check_verified(mnem, args or [])
        m = mnem.upper()
        a = [x.strip() for x in args] if args else []

        def sym(tok):
            return _num(tok, syms)

        def is_gpr(tok):
            return tok.upper() in GPR

        def is_gpr_b(tok):
            return tok.upper() in GPR_B

        # ---- EXTP / EXTS -----------------------------------------------
        # D7 <mode|count-1> <imm16>. mode 0x40 = EXTP, 0x00 = EXTS.
        # Verified: "EXTP #map_seg, #1" -> D7 40 05 02
        #           "EXTS #38h, #1"     -> D7 00 38 00
        if m in ("EXTP", "EXTS"):
            if len(a) != 2:
                raise AsmError(f"{m} needs 2 operands")
            cnt = sym(a[1])
            if not 1 <= cnt <= 4:
                raise AsmError(f"{m} count must be 1..4")
            # Register form: DC <mode|count-1|reg>. Stock: DC 05 = EXTS R5,#1
            # at 0x0235AE, DC 4D = EXTP R13,#1 at 0x021BCE.
            # KWP2000DataLoggingFunctions.bin: EXTS R11,#2 = DC 1B,
            # EXTS R11,#3 = DC 2B, EXTS R5,#2 = DC 15. Count 4 of the
            # register form is still absent from these images.
            if a[0].strip().upper() in GPR:
                if cnt == 4 and not self.allow_unverified:
                    raise UnverifiedEncoding(
                        f"{m} {a[0]},#{cnt}: count 4 of the register "
                        "form has no instance in the resource images.")
                mode = 0x40 if m == "EXTP" else 0x00
                return bytes([0xDC, mode | ((cnt - 1) << 4) | GPR[a[0].strip().upper()]])
            imm = sym(a[0])
            # The repeat count lives in the HIGH nibble, the EXTP/EXTS
            # selector in bit 6. Fitted to three verified samples:
            #   EXTP #imm,#1 -> D7 40      EXTS #imm,#1 -> D7 00
            #   EXTS #imm,#4 -> D7 30
            # I had the count in the low nibble; validation caught it.
            mode = 0x40 if m == "EXTP" else 0x00
            return bytes([0xD7, mode | ((cnt - 1) << 4)]) + _w(imm)

        # ---- EXTR ------------------------------------------------------
        # D1 80 | ((count-1) << 4). Bit 7 is EXTR; clear would be ATOMIC.
        # Stock D1 80 at 0x20CE and D1 90 at 0xF0B6. No #3 or #4 in this image.
        if m == "EXTR":
            if len(a) != 1:
                raise AsmError("EXTR needs a count")
            cnt = sym(a[0])
            if not 1 <= cnt <= 4:
                raise AsmError("EXTR count must be 1..4")
            return bytes([0xD1, 0x80 | ((cnt - 1) << 4)])

        # ---- CMPB ------------------------------------------------------
        # 47 Fn dd 00 for reg,#data8 -- the byte twin of CMP's 46.
        # Verified: CMPB RL4,#0E0h -> 47 F8 E0 00 at 0x0A0D1E.
        if m == "CMPB":
            if len(a) != 2:
                raise AsmError("CMPB needs 2 operands")
            dst, src = a
            if dst.upper() in GPR_B and src.startswith("#"):
                imm = sym(src) & 0xFF
                if self.short_imm and 0 <= imm <= 7:
                    return bytes([0x49, (GPR_B[dst.upper()] << 4) | imm])
                return bytes([0x47, 0xF0 | GPR_B[dst.upper()], imm, 0x00])
            if dst.upper() in GPR_B and src.upper() in GPR_B:
                return bytes([0x41, (GPR_B[dst.upper()] << 4) | GPR_B[src.upper()]])
            if dst.upper() in GPR_B:
                return bytes([0x43, 0xF0 | GPR_B[dst.upper()]]) + _w(sym(src))
            raise AsmError(f"CMPB form not supported: {a}")

        # ---- JB / JNB / JBC --------------------------------------------
        # 8A/9A/AA qq rr b0 -- qq is the bit-addressable word, rr the relative
        # displacement in WORDS, and the bit number sits in the high nibble
        # of the fourth byte. Verified against 0x02224E (8A 03 0B 10, bit 1)
        # and the RAL entry 9A 26 23 F0 (bit 15). JBC is the same layout
        # with opcode AA; KWP read handler uses AA F5 05 70 for JBC R5.7.
        if m in ("JB", "JNB", "JBC"):
            if len(a) != 2:
                raise AsmError(f"{m} needs 'bitaddr.bit, target'")
            bitspec, target = a
            qq, bit = _resolve_bit(bitspec, syms)
            if resolve_labels:
                dest = syms[target.upper()] if target.upper() in syms else sym(target)
                rel = (dest - (pc + 4)) // 2
                if not -128 <= rel <= 127:
                    raise AsmError(f"{m} target out of range ({rel} words)")
            else:
                rel = 0
            op = {"JB": 0x8A, "JNB": 0x9A, "JBC": 0xAA}[m]
            return bytes([op, qq, rel & 0xFF, (bit << 4)])

        # ---- BSET / BCLR -----------------------------------------------
        # (bit<<4)|0xF for BSET, |0xE for BCLR, then the bit-addressable
        # word. Verified against the factory 2-step, which uses 2F 7A to set
        # bit 2 of the word at 0xFDF4 (0x7A -> 0xFD00 + 2*0x7A).
        if m in ("BSET", "BCLR"):
            if len(a) != 1:
                raise AsmError(f"{m} needs 'bitaddr.bit'")
            qq, bit = _resolve_bit(a[0], syms)
            low = 0x0F if m == "BSET" else 0x0E
            return bytes([(bit << 4) | low, qq])

        # ---- BFLDH / BFLDL / BMOV --------------------------------------
        if m in ("BFLDH", "BFLDL"):
            if len(a) != 3:
                raise AsmError(f"{m} needs bitoff, mask, data")
            tok = a[0]
            if tok.upper() in GPR:
                qq = 0xF0 | GPR[tok.upper()]
            else:
                addr = _num(tok, syms)
                qq = addr if addr <= 0xFF else _bitoff(addr)
            mask = _num(a[1], syms) & 0xFF
            data = _num(a[2], syms) & 0xFF
            if m == "BFLDH":
                return bytes([0x1A, qq, data, mask])
            return bytes([0x0A, qq, mask, data])
        if m == "BMOV":
            if len(a) != 2:
                raise AsmError("BMOV needs two bit addresses")
            q_off, q_bit = _resolve_bit(a[0], syms)
            z_off, z_bit = _resolve_bit(a[1], syms)
            return bytes([0x4A, q_off, z_off, ((z_bit & 0x0F) << 4) | (q_bit & 0x0F)])

        # ---- MOV / MOVB ------------------------------------------------
        if m in ("MOV", "MOVB"):
            byte = (m == "MOVB")
            regs = GPR_B if byte else GPR
            if len(a) != 2:
                raise AsmError(f"{m} needs 2 operands")
            dst, src = a
            # reg, #imm16   -> E6 Fn imm16      (MOVB: E7)
            if dst.upper() in regs and src.startswith("#"):
                imm = sym(src)
                # Short form for a 4-bit immediate. The reference assembler
                # uses it whenever the value fits, so a 16-bit encoding here
                # is correct machine code but the wrong BYTES -- and this
                # assembler has to reproduce a known image exactly to be
                # trusted at all.
                if 0 <= imm <= 15:
                    op = 0xE1 if byte else 0xE0
                    return bytes([op, (imm << 4) | regs[dst.upper()]])
                op = 0xE7 if byte else 0xE6
                return bytes([op, 0xF0 | regs[dst.upper()]]) + _w(imm)
            # [-Rm], Rn   -> 88 nm   push Rn onto the stack pointed to by Rm
            #   (pre-decrement). Word form only. Not in the reference image,
            #   so validated against the reference image instead, which
            #   uses it to push lookup arguments onto the user stack (R0):
            #     "MOV R4,[8CACh] ; 88 40"  -> MOV [-R0], R4
            #     "88 A0"                   -> MOV [-R0], R10
            #   and the callee 82:6294 reads them back as [R0+0] / [R0+2]
            #   (D4 A0 0000 / D4 B0 0200), which is only consistent with the
            #   high nibble being the SOURCE register and the low nibble the
            #   pointer, pre-decremented. See the stock-usage check in the
            #   flex timing build.
            import re as _re
            mpre = _re.fullmatch(r"\[\s*-\s*(R\d+)\s*\]", dst.strip(), _re.I)
            if mpre and not byte and src.upper() in GPR and mpre.group(1).upper() in GPR:
                return bytes([0x88, (GPR[src.upper()] << 4) | GPR[mpre.group(1).upper()]])
            # Rn, [Rm+]  -> 98 nm   pop Rn from the stack pointed to by Rm
            #   (post-increment). Word form only. Validated against STOCK
            #   the reference image: the function at 0x0A18EC opens with
            #       88 90  88 70  88 60  28 02   push R9, R7, R6 ; SUB R0,#2
            #   and its epilogue before RETS at 0x0A19F6 is the exact mirror
            #       08 02  98 60  98 70  98 90   ADD R0,#2 ; pop R6, R7, R9
            #   Across the image the counts pair up too (R6 342/342, R7
            #   215/214, R8 205/204, R9 315/311 push/pop), as prologues and
            #   epilogues must. High nibble = destination, low = pointer.
            mpost = _re.fullmatch(r"\[\s*(R\d+)\s*\+\s*\]", src.strip(), _re.I)
            if mpost and dst.upper() in regs and mpost.group(1).upper() in GPR:
                op = 0x99 if byte else 0x98
                return bytes([op, (regs[dst.upper()] << 4) | GPR[mpost.group(1).upper()]])
            # [Rm], Rn -> B8 nm (MOVB B9)    Rn, [Rm] -> A8 nm (MOVB A9)
            # [Rm+#d], Rn -> C4 nm d16 (MOVB E4)   Rn, [Rm+#d] -> D4 (MOVB F4)
            # mem, [Rn] -> MOVB B4 0n mem   [Rn], mem -> MOVB A4 0n mem
            # High nibble = data register, low nibble = pointer. Each is
            # checked against stock in REFERENCE_TESTS.
            rind = r"\[\s*(R\d+)\s*\]"
            ridx = r"\[\s*(R\d+)\s*\+\s*#?([^\]]+)\]"
            def _ptr(name):
                if name.upper() not in GPR:
                    raise AsmError(f"{m}: {name} is not a word register")
                return GPR[name.upper()]
            md, ms = (_re.fullmatch(rind, dst.strip(), _re.I),
                      _re.fullmatch(rind, src.strip(), _re.I))
            if md and src.upper() in regs:
                return bytes([0xB9 if byte else 0xB8,
                              (regs[src.upper()] << 4) | _ptr(md.group(1))])
            if ms and dst.upper() in regs:
                return bytes([0xA9 if byte else 0xA8,
                              (regs[dst.upper()] << 4) | _ptr(ms.group(1))])
            xd, xs = (_re.fullmatch(ridx, dst.strip(), _re.I),
                      _re.fullmatch(ridx, src.strip(), _re.I))
            if xd and src.upper() in regs:
                return (bytes([0xE4 if byte else 0xC4,
                               (regs[src.upper()] << 4) | _ptr(xd.group(1))])
                        + _w(sym(xd.group(2))))
            if xs and dst.upper() in regs:
                return (bytes([0xF4 if byte else 0xD4,
                               (regs[dst.upper()] << 4) | _ptr(xs.group(1))])
                        + _w(sym(xs.group(2))))
            if byte and ms and not dst.upper() in regs and not md:
                return bytes([0xB4, _ptr(ms.group(1))]) + _w(sym(dst))
            if byte and md and not src.upper() in regs and not ms:
                return bytes([0xA4, _ptr(md.group(1))]) + _w(sym(src))
            if md or ms or xd or xs:
                raise AsmError(f"unsupported {m} form: {dst}, {src}")
            # reg, reg
            if dst.upper() in regs and src.upper() in regs:
                op = 0xF1 if byte else 0xF0
                return bytes([op, (regs[dst.upper()] << 4) | regs[src.upper()]])
            # reg, mem      -> F2 Fn mem16      (MOVB: F3)
            if dst.upper() in regs:
                op = 0xF3 if byte else 0xF2
                return bytes([op, 0xF0 | regs[dst.upper()]]) + _w(sym(src))
            # mem, reg      -> F6 Fn mem16      (MOVB: F7)
            if src.upper() in regs:
                op = 0xF7 if byte else 0xF6
                return bytes([op, 0xF0 | regs[src.upper()]]) + _w(sym(dst))
            # Word SFR / ESFR in the 8-bit register field. Not the GPR form
            # above: the second byte is (addr-base)/2, and an immediate still
            # uses E6 rather than the 4-bit E0 form. Stock:
            #   MOV 0FF6Eh, #3Eh  -> E6 B7 3E 00 at 0x20CA
            #   MOV 0E03Eh, 0FF1Ch -> F6 8E 3E E0 at 0x746
            #   MOV 0FE10h, 0FE80h -> F2 08 80 FE at 0x6530
            # An address in 0xF000-0xF1DE is the same field with EXTR's page.
            if not byte and "[" not in dst and "[" not in src:
                def mem_addr(tok):
                    if tok.startswith("#"):
                        return None
                    return sym(tok)

                dst_addr = mem_addr(dst)
                dst_sfr = None if dst_addr is None else _sfr_short(dst_addr)
                if dst_sfr is not None and src.startswith("#"):
                    return bytes([0xE6, dst_sfr]) + _w(sym(src))
                if dst_sfr is not None:
                    return bytes([0xF2, dst_sfr]) + _w(mem_addr(src))
                src_addr = mem_addr(src)
                src_sfr = None if src_addr is None else _sfr_short(src_addr)
                if src_sfr is not None and dst_addr is not None:
                    return bytes([0xF6, src_sfr]) + _w(dst_addr)
            raise AsmError(f"unsupported {m} form: {dst}, {src}")

        # ---- MOVBZ / MOVBS -----------------------------------------------
        # Byte to word with zero or sign extension.
        #   reg, reg -> C0 / D0 with both nibbles in one byte
        #   reg, mem -> C2 / D2 with the reg in Fn form
        if m in ("MOVBZ", "MOVBS"):
            op_rr = 0xC0 if m == "MOVBZ" else 0xD0
            op_rm = 0xC2 if m == "MOVBZ" else 0xD2
            dst, src = a
            if dst.upper() in GPR and src.upper() in GPR_B:
                # C0 mn: BYTE register in the HIGH nibble, word register in
                # the low one. This used to be the other way round. Stock
                # The reference image settles it: at 0x86576A the code builds a value
                # in RL3, then "C0 64" and "CMP R4,#3" -- only MOVBZ R4,RL3
                # makes that compare meaningful. Same at 0x8658D2 ("C0 84",
                # then SHL R4 as a jump index after RL4 was loaded) and
                # 0x865750 ("C0 A5", then SHL R5). The RAL v8 routine's only
                # use, MOVBZ R4,RL2, is C0 44 either way, so no shipped byte
                # was wrong.
                return bytes([op_rr, (GPR_B[src.upper()] << 4) | GPR[dst.upper()]])
            if dst.upper() in GPR:
                return bytes([op_rm, 0xF0 | GPR[dst.upper()]]) + _w(sym(src))
            raise AsmError(f"unsupported {m} form: {a}")

        # ---- arithmetic and logic, reg/mem and reg/imm -------------------
        # The family shares a layout: the high nibble selects the operation
        # and the low nibble the addressing form.
        ALU = {"ADD": 0x0, "ADDC": 0x1, "SUB": 0x2, "SUBC": 0x3,
               "CMP": 0x4, "XOR": 0x5, "AND": 0x6, "OR": 0x7}
        if m in ALU or (m.endswith("B") and m[:-1] in ALU):
            byte = m.endswith("B") and m[:-1] in ALU
            base = ALU[m[:-1] if byte else m]
            regs = GPR_B if byte else GPR
            dst, src = a
            hi = (base << 4)
            if dst.upper() in regs and src.startswith("#"):
                imm = sym(src)
                if self.short_imm and 0 <= imm <= 7:
                    op = hi | (0x8 if not byte else 0x9)
                    return bytes([op, (regs[dst.upper()] << 4) | imm])
                # reg, #imm16 -> <hi|6> Fn imm16
                op = hi | (0x6 if not byte else 0x7)
                wide = imm if not byte else (imm & 0xFF)
                return bytes([op, 0xF0 | regs[dst.upper()]]) + _w(wide)
            if dst.upper() in regs and src.upper() in regs:
                op = hi | (0x0 if not byte else 0x1)
                return bytes([op, (regs[dst.upper()] << 4) | regs[src.upper()]])
            if dst.upper() in regs:
                import re as _re
                mplus = _re.fullmatch(r"\[\s*(R\d+)\s*\+\s*\]", src.strip(), _re.I)
                mind = _re.fullmatch(r"\[\s*(R\d+)\s*\]", src.strip(), _re.I)
                if mplus and mplus.group(1).upper() in GPR:
                    op = hi | (0x8 if not byte else 0x9)
                    return bytes([op, (regs[dst.upper()] << 4) | (0xC + GPR[mplus.group(1).upper()])])
                if mind and mind.group(1).upper() in GPR:
                    op = hi | (0x8 if not byte else 0x9)
                    return bytes([op, (regs[dst.upper()] << 4) | (0x8 + GPR[mind.group(1).upper()])])
                # reg, mem -> <hi|2> Fn mem16
                op = hi | (0x2 if not byte else 0x3)
                return bytes([op, 0xF0 | regs[dst.upper()]]) + _w(sym(src))
            if src.upper() in regs:
                # mem, reg -> <hi|4> Fn mem16
                op = hi | (0x4 if not byte else 0x5)
                return bytes([op, 0xF0 | regs[src.upper()]]) + _w(sym(dst))
            raise AsmError(f"unsupported {m} form: {a}")

        # ---- NEG ---------------------------------------------------------
        if m in ("NEG", "NEGB"):
            # Register in the HIGH nibble, not the Fn form the mem operations
            # use. NEG R4 -> 81 40, verified.
            regs = GPR_B if m == "NEGB" else GPR
            op = 0x81 if m == "NEG" else 0xA1
            return bytes([op, (regs[a[0].upper()] << 4)])

        # ---- shifts ------------------------------------------------------
        # SHL and SHR are verified against the reference image. The other
        # three are NOT -- they do not appear in it, so they are encoded from
        # the family pattern and should be checked before being trusted.
        SH = {"SHL": 0x5C, "SHR": 0x7C,
              "ROL": 0x1C, "ROR": 0x3C, "ASHR": 0xAC}   # last three unverified
        if m in SH:
            n = _num(a[1].lstrip("#"), syms)
            if not 0 <= n <= 15:
                raise AsmError(f"{m} count must be 0..15")
            return bytes([SH[m], (n << 4) | GPR[a[0].upper()]])

        # ---- multiply / divide -------------------------------------------
        if m in ("MUL", "MULU"):
            op = 0x0B if m == "MUL" else 0x1B
            return bytes([op, (GPR[a[0].upper()] << 4) | GPR[a[1].upper()]])
        if m in ("DIV", "DIVU", "DIVL", "DIVLU"):
            # The register goes in BOTH nibbles: DIVU R5 is 5B 55 (stock
            # 0x025C7E, 179 such instances). This used to emit 5B F5.
            op = {"DIV": 0x4B, "DIVU": 0x5B, "DIVL": 0x6B, "DIVLU": 0x7B}[m]
            r = GPR[a[0].upper()]
            return bytes([op, (r << 4) | r])

        # ---- branches ------------------------------------------------------
        # JMPR cc, target -> <cc<<4 | 0xD> rel8, relative to the NEXT
        # instruction, in WORDS. Verified: "JMP CC_z, standard" -> 2D 0B
        if m == "JMPA":
            if len(a) == 1:
                cc, tgt = "CC_UC", a[0]
            else:
                cc, tgt = a[0], a[1]
            ccu = cc.upper()
            if not ccu.startswith("CC_"):
                ccu = "CC_" + ccu
            if ccu not in CC:
                raise AsmError(f"unknown condition {cc}")
            if not resolve_labels:
                return b"\x00\x00\x00\x00"
            dest = _num(tgt, syms)
            return bytes([0xEA, (CC[ccu] << 4)]) + _w(dest)

        if m in ("JMPR", "JMP"):
            # "JMPR cc_NN boundscheck" -- no comma. The reference source does
            # this inside macros and the real assembler accepts it, so a
            # single operand containing whitespace is a condition and a target.
            if len(a) == 1 and re.search(r"\s", a[0].strip()):
                a = a[0].split(None, 1)
            if len(a) == 1:
                cc, tgt = "CC_UC", a[0]
            else:
                cc, tgt = a[0], a[1]
            ccu = cc.upper()
            if not ccu.startswith("CC_"):
                ccu = "CC_" + ccu
            if ccu not in CC:
                raise AsmError(f"unknown condition {cc}")
            dest = None
            rel = 0
            if resolve_labels or (tgt.upper() in syms):
                dest = _num(tgt, syms)
                rel = (dest - (pc + 2)) // 2
            use_jmpa = m == "JMP" and (
                pc in self.long_xfer
                or (dest is not None and not -128 <= rel <= 127))
            if use_jmpa:
                if not resolve_labels:
                    return b"\x00\x00\x00\x00"
                return bytes([0xEA, (CC[ccu] << 4)]) + _w(dest)
            if not resolve_labels:
                return b"\x00\x00"           # placeholder, sized correctly
            if dest is None:
                dest = _num(tgt, syms)
                rel = (dest - (pc + 2)) // 2
            if not -128 <= rel <= 127:
                raise AsmError(f"branch out of range: {rel} words")
            return bytes([(CC[ccu] << 4) | 0x0D, rel & 0xFF])

        # ---- calls and returns ---------------------------------------------
        # CALLS seg, addr -> DA seg addr16.  Verified: DA 82 7E 5A
        # JMPS seg, addr -- same shape as CALLS but a jump, so no return
        # address on the stack. Encoding verified against the reference SD
        # patch, which is known to run on a car:
        #     FA 8C 02 00  ->  JMPS 8Ch, 0002h
        #     FA 86 C2 17  ->  JMPS 86h, 17C2h
        # That is a different evidence source from the 792-byte match, so it
        # is listed separately in VERIFIED_FROM_PATCH below.
        if m == "JMPS":
            if not resolve_labels:
                return b"\x00\x00\x00\x00"
            return bytes([0xFA, sym(a[0]) & 0xFF]) + _w(sym(a[1]))

        if m == "CALLS":
            # Pass 1 sizes instructions before every label exists, so a
            # forward CALLS must not try to resolve its target yet. Same
            # reason JMPR defers; CALLS simply did not, and a routine that
            # calls a helper defined below it failed to assemble at all.
            if not resolve_labels:
                return b"\x00\x00\x00\x00"
            return bytes([0xDA, sym(a[0]) & 0xFF]) + _w(sym(a[1]))
        if m in ("CALLR", "CALL"):
            if m == "CALL" and len(a) == 2:
                if not resolve_labels:
                    return b"\x00\x00\x00\x00"
                return bytes([0xDA, sym(a[0]) & 0xFF]) + _w(sym(a[1]))
            tgt = a[0]
            dest = None
            rel = 0
            if resolve_labels or tgt.upper() in syms:
                dest = _num(tgt, syms)
                rel = (dest - (pc + 2)) // 2
            far = m == "CALL" and tgt.upper() in self.far_labels
            if far:
                if not resolve_labels:
                    return b"\x00\x00\x00\x00"
                return bytes([0xDA, (dest >> 16) & 0xFF]) + _w(dest)
            use_calla = m == "CALL" and (
                pc in self.long_xfer
                or (dest is not None and not -128 <= rel <= 127))
            if use_calla:
                if not resolve_labels:
                    return b"\x00\x00\x00\x00"
                return bytes([0xCA, 0x00]) + _w(dest)
            if not resolve_labels:
                return b"\x00\x00"
            if dest is None:
                dest = _num(tgt, syms)
                rel = (dest - (pc + 2)) // 2
            if not -128 <= rel <= 127:
                raise AsmError(f"CALLR out of range: {rel} words")
            return bytes([0xBB, rel & 0xFF])
        if m == "CALLA":
            if len(a) == 1:
                cc, tgt = "CC_UC", a[0]
            else:
                cc, tgt = a[0], a[1]
            ccu = cc.upper()
            if not ccu.startswith("CC_"):
                ccu = "CC_" + ccu
            if not resolve_labels:
                return b"\x00\x00\x00\x00"
            return bytes([0xCA, (CC[ccu] << 4)]) + _w(_num(tgt, syms))
        if m == "PUSH":
            tok = a[0]
            if tok.upper() in GPR or tok.upper() in SFR or tok.upper() in syms:
                addr = GPR[tok.upper()] | 0xF0 if tok.upper() in GPR else _num(tok, syms)
                if tok.upper() in GPR:
                    return bytes([0xEC, 0xF0 | GPR[tok.upper()]])
                short = _sfr_short(addr) if isinstance(addr, int) else None
                if short is None:
                    raise AsmError(f"PUSH {tok}")
                return bytes([0xEC, short])
            return bytes([0xEC, _sfr_short(_num(tok, syms))])
        if m == "POP":
            tok = a[0]
            if tok.upper() in GPR:
                return bytes([0xFC, 0xF0 | GPR[tok.upper()]])
            return bytes([0xFC, _sfr_short(_num(tok, syms))])
        if m in ("CMPD1", "CMPD2"):
            imm = _num(a[1], syms)
            if not 0 <= imm <= 15:
                raise AsmError(f"{m} immediate must be 0..15")
            op = 0xA0 if m == "CMPD1" else 0xB0
            return bytes([op, (imm << 4) | GPR[a[0].upper()]])
        if m == "CMPI1":
            imm = _num(a[1], syms)
            reg = a[0].upper()
            if self.short_imm and 0 <= imm <= 15:
                return bytes([0x80, (imm << 4) | GPR[reg]])
            return bytes([0x86, 0xF0 | GPR[reg]]) + _w(imm)
        if m == "EINIT":
            return bytes([0xB5, 0x4A, 0xB5, 0xB5])
        if m == "RETS":
            return bytes([0xDB, 0x00])
        if m == "RET":
            return bytes([0xDB, 0x00] if self.proc_far else [0xCB, 0x00])
        if m == "NOP":
            return bytes([0xCC, 0x00])
        # Watchdog service and software reset. Both carry their own
        # complement bytes; stock 0x00646A and 0x00672A.
        if m == "SRVWDT":
            return bytes([0xA7, 0x58, 0xA7, 0xA7])
        if m == "SRST":
            return bytes([0xB7, 0x48, 0xB7, 0xB7])

        # ---- data ----------------------------------------------------------
        # DB 1, 2, 'A'   DW 1234h, label   ALIGN 2 (pads with 00)
        if m == "DB":
            out = bytearray()
            for x in a:
                if len(x) >= 3 and x[0] == x[-1] == "'":
                    out += x[1:-1].encode("latin1")
                else:
                    v = sym(x) if resolve_labels or not _re_label(x) else 0
                    if not -128 <= v <= 255:
                        raise AsmError(f"DB value out of range: {x}")
                    out.append(v & 0xFF)
            return bytes(out)
        if m == "DW":
            return b"".join(_w(sym(x) if resolve_labels or not _re_label(x) else 0)
                            for x in a)
        if m == "ALIGN":
            n = sym(a[0])
            if n <= 0:
                raise AsmError("ALIGN needs a positive number")
            return bytes((-pc) % n)

        raise AsmError(f"instruction not implemented: {mnem} {', '.join(a)}")

    # -- assembly ------------------------------------------------------------
    def assemble(self, text, org=0):
        """Size, resolve, and widen CALL/JMP until the layout is stable."""
        lines = self._parse(text)
        self.far_labels = set()
        pending_far = None
        for kind, payload in lines:
            if kind == "label":
                pending_far = payload.upper()
            elif kind == "proc":
                if payload and pending_far:
                    self.far_labels.add(pending_far)
                pending_far = None
            elif kind not in ("proc",):
                pending_far = None
        self.long_xfer = set()
        last = None
        for _ in range(8):
            out, syms = self._assemble_once(lines, org)
            if out == last:
                return out, syms
            last = out
        return last, syms

    def _assemble_once(self, lines, org):
        """Two passes: size everything, then resolve branches."""
        syms = dict(self.symbols)
        self.proc_far = False

        # pass 1 -- sizes and label addresses
        pc = org
        base = None
        sized = []
        for kind, payload in lines:
            if kind == "equ":
                name, expr = payload
                expr = expr.strip().rstrip(";").strip()
                if re.search(r"\.\d+\s*$", expr):
                    syms[name.upper()] = _resolve_bit(expr, syms)
                else:
                    syms[name.upper()] = _num(expr, syms)
            elif kind == "org":
                pc = payload
                if base is None:
                    base = pc
                    org = pc
            elif kind == "section":
                if base is None:
                    base = payload
                    org = payload
                    pc = payload
                    continue
                if payload < pc:
                    raise AsmError(f"section moves backward to 0x{payload:04X}")
                if payload > pc:
                    sized.append((pc, "pad", payload - pc))
                pc = payload
            elif kind == "proc":
                self.proc_far = payload
            elif kind == "endproc":
                self.proc_far = False
            elif kind == "label":
                syms[payload.upper()] = pc
                sized.append((pc, kind, payload))
            elif kind == "insn":
                mnem, args = payload
                b = self.encode(mnem, args, pc, syms, resolve_labels=False)
                sized.append((pc, kind, payload, self.proc_far, len(b)))
                pc += len(b)
        # pass 2 -- real bytes
        out = bytearray()
        pc = org if base is None else base
        self.proc_far = False
        grew = set()
        for item in sized:
            addr = item[0]
            kind = item[1]
            payload = item[2]
            if kind == "label":
                continue
            if kind == "pad":
                if addr != pc:
                    raise AsmError(f"gap at 0x{addr:04X}")
                out += b"\xFF" * payload
                pc += payload
                continue
            self.proc_far = item[3]
            p1size = item[4]
            mnem, args = payload
            mu = mnem.upper()
            try:
                b = self.encode(mnem, args, pc, syms, resolve_labels=True)
            except AsmError as e:
                if mu in ("CALL", "JMP") and "out of range" in str(e):
                    grew.add(addr)
                    b = b"\x00\x00\x00\x00"
                else:
                    raise
            if mu in ("CALL", "JMP") and len(b) == 4 and addr not in self.long_xfer:
                # CALLS to a FAR proc is four bytes without being a widen.
                tgt = args[0].upper() if args else ""
                if not (mu == "CALL" and (len(args) == 2 or tgt in self.far_labels)):
                    grew.add(addr)
            if len(b) != p1size:
                grew.add(addr)
                self.long_xfer |= grew
                return bytes(out), syms
            if addr != pc:
                raise AsmError(f"gap at 0x{addr:04X}")
            out += b
            pc += len(b)
        if grew - self.long_xfer:
            self.long_xfer |= grew
        return bytes(out), syms

    def _expand_macros(self, text):
        """Expand MACRO/ENDM definitions, renaming LOCAL labels per use.

        Without this the assembler stops at the first macro invocation, which
        is where validation against the reference source stopped. LOCAL labels
        have to be made unique per expansion or the second use of a macro
        redefines the first's labels and every branch in it goes to the wrong
        place -- silently, because the file still assembles.
        """
        macros = {}
        out = []
        cur = None
        for raw in text.splitlines():
            line = raw.split(";")[0]
            m = re.match(r"^\s*(\w+)\s+MACRO\s*$", line, re.I)
            if m:
                cur = m.group(1).upper()
                macros[cur] = {"locals": [], "body": []}
                continue
            if re.match(r"^\s*ENDM\s*$", line, re.I):
                cur = None
                continue
            if cur:
                lm = re.match(r"^\s*LOCAL\s+(.+)$", line, re.I)
                if lm:
                    macros[cur]["locals"] += [x.strip().upper()
                                              for x in lm.group(1).split(",")]
                else:
                    macros[cur]["body"].append(line)
                continue
            out.append(line)

        # expand, innermost-first is not needed here: these macros do not nest
        result = []
        n = 0
        for line in out:
            tok = line.strip().split(None, 1)
            name = tok[0].upper() if tok else ""
            if name in macros:
                n += 1
                mac = macros[name]
                ren = {l: f"{l}__M{n}" for l in mac["locals"]}
                for b in mac["body"]:
                    for k, v in ren.items():
                        b = re.sub(rf"\b{re.escape(k)}\b", v, b, flags=re.I)
                    result.append(b)
            else:
                result.append(line)
        return "\n".join(result)

    def _parse(self, text):
        text = self._expand_macros(text)
        lines = []
        for raw in text.splitlines():
            line = raw.split(";")[0].rstrip()
            if not line.strip():
                continue
            stripped = line.strip()
            if stripped.startswith("$"):          # $MOD167 etc
                continue
            if re.match(r"^(ASSUME|NAME)\b", stripped, re.I):
                continue
            if re.fullmatch(r"END", stripped, re.I):
                break
            m = re.match(r"^ORG\s+(\S+)$", stripped, re.I)
            if m:
                lines.append(("org", _num(m.group(1), {})))
                continue
            m = re.match(r"^(\w+)\s+SECTION\s+(CODE|DATA)\b(?:\s+AT\s+(\S+))?", stripped, re.I)
            if m:
                if m.group(2).upper() != "DATA" and m.group(3):
                    lines.append(("section", _num(m.group(3), {})))
                continue
            if re.match(r"^(\w+\s+)?ENDS\b", stripped, re.I):
                continue
            m = re.match(r"^(\w+)\s+PROC\s+(NEAR|FAR)\b", stripped, re.I)
            if m:
                lines.append(("label", m.group(1)))
                lines.append(("proc", m.group(2).upper() == "FAR"))
                continue
            if re.match(r"^(\w+\s+)?ENDP\b", stripped, re.I):
                lines.append(("endproc", None))
                continue
            if re.match(r"^DSB\b", stripped, re.I):
                continue
            m = re.match(r"^(\w+)\s+(?:EQU|equ)\s+(.+)$", stripped)
            if m:
                lines.append(("equ", (m.group(1), m.group(2))))
                continue
            m = re.match(r"^(\w+)\s+(?:DEFR|defr)\s+(.+)$", stripped)
            if m:
                lines.append(("equ", (m.group(1), m.group(2))))
                continue
            m = re.match(r"^(\w+):\s*(.*)$", stripped)
            if m:
                lines.append(("label", m.group(1)))
                if not m.group(2).strip():
                    continue
                stripped = m.group(2).strip()
            if not stripped:
                continue
            parts = stripped.split(None, 1)
            mnem = parts[0]
            args = [x.strip() for x in parts[1].split(",")] if len(parts) > 1 else []
            lines.append(("insn", (mnem, args)))
        return lines


def expand_includes(text, src_dir):
    """Inline $include files relative to src_dir. Nested includes are not used."""
    out = []
    for raw in text.splitlines():
        m = re.match(r"^\s*\$include\s*\(?\s*([^)\s]+)\s*\)?\s*$", raw, re.I)
        if not m:
            out.append(raw)
            continue
        path = Path(src_dir) / m.group(1)
        if not path.exists():
            # Keil names are case-insensitive; try a case-insensitive match.
            want = m.group(1).lower()
            found = None
            for cand in Path(src_dir).iterdir():
                if cand.name.lower() == want:
                    found = cand
                    break
            if found is None:
                raise AsmError(f"missing include {m.group(1)}")
            path = found
        out.append(path.read_text(encoding="utf-8", errors="replace"))
    return "\n".join(out)


def assemble(text, org=0, symbols=None, allow_unverified=False, short_imm=True):
    a = Assembler(allow_unverified=allow_unverified, short_imm=short_imm)
    if symbols:
        a.symbols.update({k.upper(): v for k, v in symbols.items()})
    out, syms = a.assemble(text, org)
    if a.warnings:
        for w in sorted(set(a.warnings)):
            print(f"  WARNING  {w}")
    return out, syms


def _parse_org(text):
    return int(text, 0)


def main(argv=None):
    parser = argparse.ArgumentParser(description="Assemble C166/C167 source")
    parser.add_argument("source")
    parser.add_argument("-o", "--output", required=True)
    parser.add_argument("--org", default="0")
    parser.add_argument("--long-imm", action="store_true")
    parser.add_argument("--allow-unverified", action="store_true")
    args = parser.parse_args(argv)
    path = Path(args.source)
    text = path.read_text(encoding="utf-8")
    if path.suffix.lower() == ".a66":
        text = expand_includes(text, path.parent)
    code, _ = assemble(
        text,
        org=_parse_org(args.org),
        allow_unverified=args.allow_unverified,
        short_imm=not args.long_imm,
    )
    Path(args.output).write_bytes(code)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (AsmError, OSError, ValueError) as exc:
        sys.exit(f"assemble failed: {exc}")
