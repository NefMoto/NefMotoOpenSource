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
    /// Two words in the gap after MiniMon. The first is a magic value. The second
    /// is the bootstrap hello in the low byte and its complement in the high byte.
    /// The same address is used on a C167 and an F27x.
    /// </summary>
    public static class BootmodeCpuId
    {
        public const uint MonitorAddress = 0x00FA60;

        public const uint CopyBufferAddress = 0x00FC00;

        public const ushort Magic = 0x4E46;

        public const string RebootMessage = "Reboot the ECU. This monitor was not uploaded by this tool.";

        public static uint SlotAddress(int monitorLength)
        {
            return MonitorAddress + (uint)monitorLength;
        }

        public static bool IsC167Family(byte id)
        {
            return id == (byte)BootstrapInterface.DeviceIDTypes.C166
                || id == (byte)BootstrapInterface.DeviceIDTypes.PreC166
                || id == (byte)BootstrapInterface.DeviceIDTypes.PreC165
                || id == (byte)BootstrapInterface.DeviceIDTypes.C167;
        }

        public static bool IsHello(byte id)
        {
            return IsC167Family(id) || id == (byte)BootstrapInterface.DeviceIDTypes.Other;
        }

        public static ushort Pack(byte id)
        {
            return (ushort)(id | ((byte)~id << 8));
        }

        public static bool TryDecode(ushort magic, ushort packed, out byte id)
        {
            id = (byte)packed;
            return magic == Magic && (byte)(packed >> 8) == (byte)~id && IsHello(id);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
