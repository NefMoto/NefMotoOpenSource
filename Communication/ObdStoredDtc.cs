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

using System.Collections.Generic;

namespace Communication
{
    // ISO 9141 frames at address 0x33. Keywords 08 08 or 94 94.
    public static class ObdStoredDtc
    {
        public const byte Address = 0x33;
        public const int AddressComplementTimeoutMs = 300;

        public static bool Keywords(byte keyByte1, byte keyByte2)
        {
            return ((keyByte1 == 0x08) && (keyByte2 == 0x08))
                || ((keyByte1 == 0x94) && (keyByte2 == 0x94))
                || ((keyByte1 == 0x14) && (keyByte2 == 0x14));
        }

        public static byte[] ModeRequest(byte mode)
        {
            byte[] frame = new byte[] { 0x68, 0x6A, 0xF1, mode, 0x00 };
            frame[4] = (byte)(frame[0] + frame[1] + frame[2] + frame[3]);
            return frame;
        }

        public static byte[] Mode03Request()
        {
            return ModeRequest(0x03);
        }

        public static bool TryParse(byte[] reply, out List<ushort> dtcs)
        {
            dtcs = new List<ushort>();
            if ((reply == null) || (reply.Length < 5) || (((reply.Length - 5) % 2) != 0))
            {
                return false;
            }

            int sum = 0;
            for (int i = 0; i < reply.Length - 1; i++)
            {
                sum += reply[i];
            }

            if (((byte)sum != reply[reply.Length - 1]) || ((reply[3] != 0x43) && (reply[3] != 0x47)))
            {
                return false;
            }

            if ((reply.Length == 7) && (reply[4] == 0x00) && (reply[5] == 0x00))
            {
                return true;
            }

            for (int i = 4; i + 1 < reply.Length - 1; i += 2)
            {
                if ((reply[i] == 0x00) && (reply[i + 1] == 0x00))
                {
                    continue;
                }

                dtcs.Add((ushort)((reply[i] << 8) | reply[i + 1]));
            }

            return true;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
