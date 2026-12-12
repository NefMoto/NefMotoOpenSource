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
    /// Immobilizer status patch for a ME7 95040 image. Off sets 0x012 and 0x022
    /// to 0x02 when each is 0x01. 0x02 and 0x04 already leave the immobilizer bit
    /// clear and stay. On sets that pair back to 0x01 only when both are 0x02.
    /// Chip 0x002 stays. Page 1 and page 2 checksums are rewritten when a
    /// status byte changes. Page 0 is left alone.
    /// </summary>
    public static class Me7Eeprom95040Immo
    {
        public const int Status0 = 0x012;
        public const int Status1 = 0x022;
        private const byte ImmoClear = 0x04;

        public enum Result
        {
            Applied,
            AlreadyOff,
            AlreadyOn,
            Refused
        }

        public static bool IsOff(byte[] image)
        {
            return image != null
                && image.Length == Me7Eeprom95040Checksum.EepromSize
                && PairIsOff(image);
        }

        public static Result TryDisable(byte[] image)
        {
            if (image == null || image.Length != Me7Eeprom95040Checksum.EepromSize)
            {
                return Result.Refused;
            }

            return Apply(image, false);
        }

        public static Result TryEnable(byte[] image)
        {
            if (image == null || image.Length != Me7Eeprom95040Checksum.EepromSize)
            {
                return Result.Refused;
            }

            return Apply(image, true);
        }

        internal static bool PairIsOff(byte[] image)
        {
            return image != null
                && image.Length > Status1
                && Clears(image[Status0])
                && Clears(image[Status1]);
        }

        internal static Result Apply(byte[] image, bool enable)
        {
            if (image == null || image.Length <= Status1)
            {
                return Result.Refused;
            }

            byte early = image[Status0];
            byte later = image[Status1];
            if (!Known(early) || !Known(later))
            {
                return Result.Refused;
            }

            if (enable)
            {
                if (early == Me7Eeprom95040Fields.ImmoOn && later == Me7Eeprom95040Fields.ImmoOn)
                {
                    return Result.AlreadyOn;
                }

                if (early != Me7Eeprom95040Fields.ImmoOff || later != Me7Eeprom95040Fields.ImmoOff)
                {
                    return Result.Refused;
                }

                image[Status0] = Me7Eeprom95040Fields.ImmoOn;
                image[Status1] = Me7Eeprom95040Fields.ImmoOn;
                Me7Eeprom95040Checksum.WriteImmoPageChecksums(image);
                return Result.Applied;
            }

            if (Clears(early) && Clears(later))
            {
                return Result.AlreadyOff;
            }

            bool changed = false;
            if (early == Me7Eeprom95040Fields.ImmoOn)
            {
                image[Status0] = Me7Eeprom95040Fields.ImmoOff;
                changed = true;
            }

            if (later == Me7Eeprom95040Fields.ImmoOn)
            {
                image[Status1] = Me7Eeprom95040Fields.ImmoOff;
                changed = true;
            }

            if (changed)
            {
                Me7Eeprom95040Checksum.WriteImmoPageChecksums(image);
            }

            return Result.Applied;
        }

        private static bool Clears(byte value)
        {
            return value == Me7Eeprom95040Fields.ImmoOff || value == ImmoClear;
        }

        private static bool Known(byte value)
        {
            return value == Me7Eeprom95040Fields.ImmoOn || Clears(value);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
