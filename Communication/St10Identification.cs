/*
Nefarious Motorsports ME7 ECU Flasher
Copyright (C) 2026  Nefarious Motorsports Inc

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <http://www.gnu.org/licenses/>.

Contact by Email: nyet@nyet.org
*/

namespace Communication
{
    /// <summary>
    /// ST10 identification ESFRs and the on-chip flash window they select.
    /// IDMEM low byte times 4 is the flash size in KB. Bits 15 and 14 stay set until
    /// the flash finishes initializing. The bootstrap byte 0xD5 does not name the part.
    /// </summary>
    public static class St10Identification
    {
        public const ushort ManufSt = 0x0403;

        public const int RomEnMask = 0x0400;

        public const int XpenMask = 0x0004;

        public const int XflashEnMask = 0x0020;

        /// <summary>Internal RAM below MiniMon at 0xFA60. The checksum routine uses 0xF840.</summary>
        public const uint RoutineAddress = 0x00F900;

        /// <summary>Driver copy buffer. Free until a flash or EEPROM driver is loaded.</summary>
        public const uint ResultAddress = 0x00FC00;

        /// <summary>
        /// EXTR #1, then MOV [ResultAddress + n], ESFR, for IDPROG, IDMEM, IDCHIP, IDMANUF, XPERCON.
        /// Short addresses are the datasheet 8-bit ESFR numbers. RETS.
        /// </summary>
        public static readonly byte[] ReadImage =
        {
            0xD1, 0x80, 0xF6, 0x3C, 0x00, 0xFC,
            0xD1, 0x80, 0xF6, 0x3D, 0x02, 0xFC,
            0xD1, 0x80, 0xF6, 0x3E, 0x04, 0xFC,
            0xD1, 0x80, 0xF6, 0x3F, 0x06, 0xFC,
            0xD1, 0x80, 0xF6, 0x12, 0x08, 0xFC,
            0xDB, 0x00,
        };

        /// <summary>EXTR #1, MOV XPERCON, [ResultAddress], RETS. XPEN must be clear.</summary>
        public static readonly byte[] WriteXperconImage =
        {
            0xD1, 0x80, 0xF2, 0x12, 0x00, 0xFC,
            0xDB, 0x00,
        };

        public sealed class Chip
        {
            public ushort Manuf;
            public ushort Mem;
            public ushort ChipId;
            public ushort Prog;
            public ushort Xpercon;
            public bool Known;
            public int FlashKilobytes;
            public uint HighSize;
            public string Reason = "";

            public bool IncludesXflash
            {
                get { return FlashKilobytes > 512; }
            }

            public string ManufText()
            {
                return Hex(Manuf) + ((Manuf == ManufSt) ? " (ST)" : "");
            }

            public string VariantText()
            {
                int id = (ChipId >> 4) & 0x0FFF;
                if (id == 0x114)
                {
                    return "ST10F276E rev " + (ChipId & 0x0F);
                }

                return Hex(ChipId);
            }

            public string ChipText()
            {
                if (((ChipId >> 4) & 0x0FFF) == 0x114)
                {
                    return Hex(ChipId) + " (" + VariantText() + ")";
                }

                return VariantText();
            }

            public string MemText()
            {
                if (!Known)
                {
                    return Hex(Mem) + " (" + Reason + ")";
                }

                string name = (((Mem >> 12) & 0xF) == 3) ? "high-performance flash" : "standard flash";
                return Hex(Mem) + " (" + name + ", " + FlashKilobytes + " KB)";
            }

            public string ProgText()
            {
                return Hex(Prog);
            }

            public string WindowText()
            {
                if (!Known)
                {
                    return "not used";
                }

                return "32768 bytes at 0x000000, " + HighSize + " bytes at 0x018000";
            }

            public string Summary()
            {
                return "IDMANUF " + ManufText() + ", IDCHIP " + ChipText() + ", IDMEM " + MemText() + ", IDPROG " + ProgText() + ". On-chip " + WindowText() + ".";
            }
        }

        public static Chip Decode(byte[] raw)
        {
            return Decode(WordAt(raw, 0), WordAt(raw, 2), WordAt(raw, 4), WordAt(raw, 6), WordAt(raw, 8));
        }

        public static Chip Decode(ushort prog, ushort mem, ushort chip, ushort manuf, ushort xpercon)
        {
            Chip result = new Chip
            {
                Manuf = manuf,
                Mem = mem,
                ChipId = chip,
                Prog = prog,
                Xpercon = xpercon,
            };
            if (manuf != ManufSt)
            {
                result.Reason = "IDMANUF is not ST";
                return result;
            }

            if ((mem & 0xC000) != 0)
            {
                result.Reason = "flash size is not ready";
                return result;
            }

            int type = (mem >> 12) & 0xF;
            if ((type != 2) && (type != 3))
            {
                result.Reason = "IDMEM is not flash";
                return result;
            }

            int kilobytes = (mem & 0xFF) * 4;
            if ((kilobytes != 512) && (kilobytes != 768) && (kilobytes != 832))
            {
                result.Reason = "IDMEM size " + kilobytes + " KB is not a known on-chip map";
                return result;
            }

            result.Known = true;
            result.FlashKilobytes = kilobytes;
            result.HighSize = 0x00078000u + (uint)(kilobytes - 512) * 1024u;
            return result;
        }

        static ushort WordAt(byte[] data, int offset)
        {
            return (ushort)(data[offset] | (data[offset + 1] << 8));
        }

        static string Hex(ushort value)
        {
            return "0x" + value.ToString("X4");
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
