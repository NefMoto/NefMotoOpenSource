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
    public class BootmodeEepromDetectTests
    {
        [Fact]
        public void A_known_f27x_selects_p6_3()
        {
            Assert.True(BootmodeEepromDetect.TryChipSelect(true, 0xD5, false, out byte port, out byte pin));
            Assert.Equal(6, port);
            Assert.Equal(3, pin);
        }

        [Theory]
        [InlineData(0x55)]
        [InlineData(0xA5)]
        [InlineData(0xB5)]
        [InlineData(0xC5)]
        public void A_c167_family_id_selects_p4_7(byte id)
        {
            Assert.True(BootmodeEepromDetect.TryChipSelect(false, id, false, out byte port, out byte pin));
            Assert.Equal(4, port);
            Assert.Equal(7, pin);
        }

        [Fact]
        public void The_other_me7_pin_is_the_remaining_select()
        {
            BootmodeEepromDetect.OtherPin(4, 7, out byte port, out byte pin);
            Assert.Equal(6, port);
            Assert.Equal(3, pin);
            BootmodeEepromDetect.OtherPin(6, 3, out port, out pin);
            Assert.Equal(4, port);
            Assert.Equal(7, pin);
        }

        [Fact]
        public void A_c167cs_id_selects_p4_7()
        {
            Assert.True(BootmodeEepromDetect.TryChipSelect(false, 0xD5, true, out byte port, out byte pin));
            Assert.Equal(4, port);
            Assert.Equal(7, pin);
        }

        [Theory]
        [InlineData(0xD5)]
        [InlineData(0xAA)]
        [InlineData(0x00)]
        public void Another_device_id_is_not_a_pin(byte deviceId)
        {
            Assert.False(BootmodeEepromDetect.TryChipSelect(false, deviceId, false, out _, out _));
        }

        [Fact]
        public void A_repeated_type1_window_is_a_95040()
        {
            byte[] head = Block(0x11);
            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                true, head, Block(0x11), false, null, null, null, out string? part);
            Assert.Equal(BootmodeEepromDetect.Kind.Part, kind);
            Assert.Equal("95040", part);
        }

        [Fact]
        public void A_different_type1_window_is_a_95p08()
        {
            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                true, Block(0x11), Block(0x22), false, null, null, null, out string? part);
            Assert.Equal(BootmodeEepromDetect.Kind.Part, kind);
            Assert.Equal("95P08", part);
        }

        [Fact]
        public void A_type0_wrap_at_1024_is_a_95080()
        {
            byte[] head = Block(0x11);
            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                false, Block(0xFF), null, true, head, Block(0x11), null, out string? part);
            Assert.Equal(BootmodeEepromDetect.Kind.Part, kind);
            Assert.Equal("95080", part);
        }

        [Fact]
        public void A_type0_wrap_at_2048_is_a_95160()
        {
            byte[] head = Block(0x11);
            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                false, null, null, true, head, Block(0x22), Block(0x11), out string? part);
            Assert.Equal(BootmodeEepromDetect.Kind.Part, kind);
            Assert.Equal("95160", part);
        }

        [Fact]
        public void A_type0_image_past_2048_is_larger_than_a_95160()
        {
            byte[] head = Block(0x11);
            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                false, null, null, true, head, Block(0x22), Block(0x33), out string? part);
            Assert.Equal(BootmodeEepromDetect.Kind.LargerThan95160, kind);
            Assert.Null(part);
        }

        [Fact]
        public void Neither_address_form_is_unknown()
        {
            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                false, Block(0x11), Block(0x22), false, Block(0x11), Block(0x22), Block(0x33), out string? part);
            Assert.Equal(BootmodeEepromDetect.Kind.Unknown, kind);
            Assert.Null(part);
        }

        [Fact]
        public void Settings_keep_the_detected_pin()
        {
            BootstrapInterface.BootmodeEepromSettings settings = BootmodeEepromDetect.Settings("95040", 6, 3);
            Assert.Equal(BootstrapInterface.BootmodeEepromPeriph.SSC, settings.Periph);
            Assert.Equal(BootstrapInterface.BootmodeEepromType.Type95040, settings.EepromType);
            Assert.Equal(6, settings.PortNumber);
            Assert.Equal(3, settings.PinNumber);
            Assert.Equal(512u, settings.Size);
        }

        static byte[] Block(byte value)
        {
            byte[] data = new byte[Me7Eeprom95040Checksum.EepromSize];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = value;
            }

            return data;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
