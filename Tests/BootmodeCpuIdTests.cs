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

using Communication;
using Xunit;

namespace NefMotoOpenSource.Tests
{
    public class BootmodeCpuIdTests
    {
        [Fact]
        public void Slot_sits_after_minimon_and_before_the_copy_buffer()
        {
            int length = Communication.Properties.Resources.BootmodeMiniMon.Length;
            uint slot = BootmodeCpuId.SlotAddress(length);
            Assert.Equal(394, length);
            Assert.Equal(0x00FBEAu, slot);
            Assert.True(slot + 4 <= BootmodeCpuId.CopyBufferAddress);
        }

        [Theory]
        [InlineData(0xC5)]
        [InlineData(0xD5)]
        public void A_hello_round_trips(byte id)
        {
            Assert.True(BootmodeCpuId.TryDecode(BootmodeCpuId.Magic, BootmodeCpuId.Pack(id), out byte decoded));
            Assert.Equal(id, decoded);
        }

        [Fact]
        public void A_bad_magic_is_rejected()
        {
            Assert.False(BootmodeCpuId.TryDecode(0, BootmodeCpuId.Pack(0xC5), out _));
        }

        [Fact]
        public void A_bad_complement_is_rejected()
        {
            Assert.False(BootmodeCpuId.TryDecode(BootmodeCpuId.Magic, 0x00C5, out _));
        }

        [Fact]
        public void A_complement_that_is_not_a_hello_is_rejected()
        {
            Assert.False(BootmodeCpuId.TryDecode(BootmodeCpuId.Magic, BootmodeCpuId.Pack(0x11), out _));
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
