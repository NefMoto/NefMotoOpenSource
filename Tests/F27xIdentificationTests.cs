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
    public class F27xIdentificationTests
    {
        [Theory]
        [InlineData(0x30D0, 0x1142, 832, 0x000C8000, true, "0x1142 (ST10F276E rev 2)")]
        [InlineData(0x30C0, 0x0001, 768, 0x000B8000, true, "0x0001")]
        [InlineData(0x3080, 0x0001, 512, 0x00078000, false, "0x0001")]
        public void Idmem_selects_the_on_chip_window(ushort mem, ushort chipId, int kilobytes, int highSize, bool xflash, string chipText)
        {
            F27xIdentification.Chip chip = F27xIdentification.Decode(0x0040, mem, chipId, 0x0403, 0x0005);
            Assert.True(chip.Known);
            Assert.Equal(kilobytes, chip.FlashKilobytes);
            Assert.Equal((uint)highSize, chip.HighSize);
            Assert.Equal(xflash, chip.IncludesXflash);
            Assert.Equal(chipText, chip.ChipText());
        }

        [Fact]
        public void An_infineon_c167cs_is_mask_rom_and_not_an_on_chip_map()
        {
            F27xIdentification.Chip chip = F27xIdentification.Decode(0x0000, 0x1008, 0x0C44, 0x1820, 0);
            Assert.False(chip.Known);
            Assert.True(chip.IsC167Cs);
            Assert.Equal("0x1820 (Infineon)", chip.ManufText());
            Assert.Equal("0x0C44 (C167CS rev 0x44)", chip.ChipText());
            Assert.Equal("0x1008 (mask ROM, 32 KB)", chip.MemText());
            Assert.Equal("0x0000 (no programming voltage)", chip.ProgText());
        }

        [Fact]
        public void A_zero_read_is_not_a_manufacturer()
        {
            F27xIdentification.Chip chip = F27xIdentification.Decode(0, 0, 0, 0, 0);
            Assert.False(chip.RegistersRead);
            Assert.Equal("not present", chip.Reason);
            Assert.Equal("0x0000 (not present)", chip.MemText());
        }

        [Theory]
        [InlineData(0x0040, 0x30D0, 0x0000, "IDMANUF is 0x0000")]
        [InlineData(0x0040, 0xF040, 0x0403, "flash size is not ready")]
        [InlineData(0x0040, 0x10D0, 0x0403, "IDMEM is not flash")]
        [InlineData(0x0040, 0x30E0, 0x0403, "IDMEM size 896 KB is not a known on-chip map")]
        public void A_register_that_is_not_a_known_map_is_refused(ushort prog, ushort mem, ushort manuf, string reason)
        {
            F27xIdentification.Chip chip = F27xIdentification.Decode(prog, mem, 0x1140, manuf, 0x0005);
            Assert.False(chip.Known);
            Assert.Equal(reason, chip.Reason);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
