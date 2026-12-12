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
    /// Immobilizer status patch for a 95P08 (1024 bytes) or a 95160 (2048 bytes).
    /// A 95P08 uses one address byte with A8 and A9 in the opcode. A 95160 uses
    /// a 16-bit address. The usual status edit is the 95040 pair at 0x012 and 0x022.
    /// Chip 0x002 stays. An image whose part string is at 0x142, and whose pair
    /// is not that set, uses 0x00C and 0x01C. Bytes outside the map window stay.
    /// </summary>
    public static class Me7Eeprom95P08Immo
    {
        public const int EepromSize = 1024;
        public const int LargeEepromSize = 2048;
        public const byte ImmoOn = 0x01;
        public const byte ImmoOff = 0x02;
        public const int CmStatus0 = 0x00C;
        public const int CmStatus1 = 0x01C;
        public const byte CmOff = 0x33;

        private const int PartOffset = 0x142;

        private static readonly byte[] PartMark =
        {
            0x30, 0x37, 0x4B, 0x39, 0x30, 0x36, 0x30, 0x33, 0x32
        };

        public static bool IsOff(byte[] image)
        {
            return Fits(image) && Me7Eeprom95040Immo.PairIsOff(image);
        }

        public static Me7Eeprom95040Immo.Result TryDisable(byte[] image)
        {
            if (!Fits(image))
            {
                return Me7Eeprom95040Immo.Result.Refused;
            }

            if (ClassicPair(image) || !CmImage(image))
            {
                return Me7Eeprom95040Immo.Apply(image, false);
            }

            if (image[CmStatus0] == CmOff && image[CmStatus1] == CmOff)
            {
                return Me7Eeprom95040Immo.Result.AlreadyOff;
            }

            bool checksum = image[CmStatus1] != CmOff;
            image[CmStatus0] = CmOff;
            image[CmStatus1] = CmOff;
            if (checksum)
            {
                Me7Eeprom95040Checksum.WritePageChecksum(image, 1);
            }

            return Me7Eeprom95040Immo.Result.Applied;
        }

        public static Me7Eeprom95040Immo.Result TryEnable(byte[] image)
        {
            if (!Fits(image))
            {
                return Me7Eeprom95040Immo.Result.Refused;
            }

            return Me7Eeprom95040Immo.Apply(image, true);
        }

        private static bool Fits(byte[] image)
        {
            return image != null
                && (image.Length == EepromSize || image.Length == LargeEepromSize);
        }

        private static bool ClassicPair(byte[] image)
        {
            return Status(image[Me7Eeprom95040Immo.Status0])
                && Status(image[Me7Eeprom95040Immo.Status1]);
        }

        private static bool Status(byte value)
        {
            return value == ImmoOn || value == ImmoOff || value == 0x04;
        }

        private static bool CmImage(byte[] image)
        {
            return HasPart(image, PartOffset);
        }

        private static bool HasPart(byte[] image, int offset)
        {
            if (image.Length < offset + PartMark.Length)
            {
                return false;
            }

            for (int i = 0; i < PartMark.Length; i++)
            {
                if (image[offset + i] != PartMark[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
