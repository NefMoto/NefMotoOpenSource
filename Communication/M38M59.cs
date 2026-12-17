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

using System;

namespace Communication
{
    // 128KB or 256KB file whose ident contains /1/M3.8 or /1/M5.9.
    // The part number is not used. Slow or fast is the caller's choice.
    public static class M38M59
    {
        const int IdentStart = 0xBF06;
        const int IdentEnd = 0xBF7A;

        public static bool Matches(byte[] image)
        {
            if ((image == null) || ((image.Length != 0x20000) && (image.Length != 0x40000)) || (image.Length < IdentEnd))
            {
                return false;
            }

            string ident = System.Text.Encoding.ASCII.GetString(image, IdentStart, IdentEnd - IdentStart);
            return (ident.IndexOf("/1/M3.8", StringComparison.Ordinal) >= 0)
                || (ident.IndexOf("/1/M5.9", StringComparison.Ordinal) >= 0);
        }
    }

    // One init method. A silent address tries the next. Key byte 2 0x0A stops.
    public static class M38M59Wake
    {
        public static readonly byte[] Addresses = { 0x11, 0x01 };

        public static string Line(bool slow, uint selectedBaud)
        {
            string method = slow ? "Slow init" : "Fast init";
            return method + " tries 0x" + Addresses[0].ToString("X2") + ", then 0x" + Addresses[1].ToString("X2") + ". " + FirstWakeFlashCodec.SessionText(selectedBaud) + ".";
        }

        public static bool IsKwp1281(KWP2000Interface kwp)
        {
            return kwp.CommunicationKeyByte2 == KWP2000Interface.KWP_1281_PROTOCOL_KEY_BYTE_2;
        }

        public static bool Start(KWP2000Interface kwp, bool slow, byte address)
        {
            kwp.NumConnectionAttempts = slow ? 3u : 1u;
            kwp.FastInitUseConnectAddressOnly = true;
            if (slow)
            {
                return kwp.ConnectToECUSlowInit(address);
            }

            return kwp.ConnectToECUFastInit(KWP2000AddressMode.Physical, address);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
