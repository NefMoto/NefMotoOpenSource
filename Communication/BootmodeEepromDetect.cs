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

#nullable enable

namespace Communication
{
    /// <summary>
    /// CLI EEPROM choice from an identification result and read-only probe buffers.
    /// A known F27x is P6.3. A C167-family hello or a C167CS id is P4.7. Any other id is not a pin.
    /// A pin that returns no answer is tried as the other of those two selects.
    /// The peripheral stays SSC. Size follows which address form checksums and
    /// whether a later window repeats the first 512 bytes.
    /// </summary>
    public static class BootmodeEepromDetect
    {
        public enum Kind
        {
            Unknown,
            Part,
            LargerThan95160
        }

        public static bool TryChipSelect(bool f27xKnown, byte deviceId, bool c167cs, out byte port, out byte pin)
        {
            if (f27xKnown)
            {
                port = 6;
                pin = 3;
                return true;
            }

            if (c167cs || BootmodeCpuId.IsC167Family(deviceId))
            {
                port = 4;
                pin = 7;
                return true;
            }

            port = 0;
            pin = 0;
            return false;
        }

        public static void OtherPin(byte port, byte pin, out byte otherPort, out byte otherPin)
        {
            bool p47 = (port == 4) && (pin == 7);
            otherPort = (byte)(p47 ? 6 : 4);
            otherPin = (byte)(p47 ? 3 : 7);
        }

        public static bool SameWindow(byte[]? left, byte[]? right)
        {
            return Compare(left, right) == Match.Same;
        }

        public static Kind Choose(
            bool type1Valid,
            byte[]? type1Head,
            byte[]? type1At512,
            bool type0Valid,
            byte[]? type0Head,
            byte[]? type0At1024,
            byte[]? type0At2048,
            out string? part)
        {
            part = null;
            if (type1Valid)
            {
                Match at512 = Compare(type1Head, type1At512);
                if (at512 == Match.Missing)
                {
                    return Kind.Unknown;
                }

                part = at512 == Match.Same ? "95040" : "95P08";
                return Kind.Part;
            }

            if (!type0Valid)
            {
                return Kind.Unknown;
            }

            Match at1024 = Compare(type0Head, type0At1024);
            if (at1024 == Match.Missing)
            {
                return Kind.Unknown;
            }

            if (at1024 == Match.Same)
            {
                part = "95080";
                return Kind.Part;
            }

            Match at2048 = Compare(type0Head, type0At2048);
            if (at2048 == Match.Missing)
            {
                return Kind.Unknown;
            }

            if (at2048 == Match.Different)
            {
                return Kind.LargerThan95160;
            }

            part = "95160";
            return Kind.Part;
        }

        public static BootstrapInterface.BootmodeEepromSettings Settings(string part, byte port, byte pin)
        {
            return BootmodeEepromCatalog.ToSettings(
                new BootmodeEepromCatalog.ChipSelect("", false, port, pin),
                BootstrapInterface.BootmodeEepromPeriph.SSC,
                BootmodeEepromCatalog.FindPart(false, part));
        }

        enum Match
        {
            Same,
            Different,
            Missing
        }

        static Match Compare(byte[]? left, byte[]? right)
        {
            if (left == null || right == null || left.Length != Me7Eeprom95040Checksum.EepromSize || right.Length != left.Length)
            {
                return Match.Missing;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return Match.Different;
                }
            }

            return Match.Same;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
