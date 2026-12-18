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
    public class KWP2000DTCStatusTextTests
    {
        [Fact]
        public void FormatSetStatusBits_0x68_NamesStoredAndCurrentlyValidated()
        {
            Assert.Equal("inhibited, stored, validated now", KWP2000DTCInfo.FormatSetStatusBits(0x68));
        }

        [Fact]
        public void FormatSetStatusBits_0x40_DoesNotSayStored()
        {
            string text = KWP2000DTCInfo.FormatSetStatusBits(0x40);

            Assert.Equal("validated now", text);
            Assert.DoesNotContain("stored", text);
        }

        [Fact]
        public void FormatSetStatusBits_0x00_IsEmpty()
        {
            Assert.Equal(string.Empty, KWP2000DTCInfo.FormatSetStatusBits(0x00));
        }

        [Theory]
        [InlineData(0xC415, "U0415")]
        [InlineData(0xC151, "U0151")]
        [InlineData(0x0532, "P0532")]
        [InlineData(0x0538, "P0538")]
        [InlineData(0x2612, "P2612")]
        [InlineData(0x0151, "P0151")]
        [InlineData(0x3FFF, "P3FFF")]
        [InlineData(0x4000, "C0000")]
        [InlineData(0x7FFF, "C3FFF")]
        [InlineData(0x8000, "B0000")]
        [InlineData(0xBFFF, "B3FFF")]
        [InlineData(0xC000, "U0000")]
        [InlineData(0xFFFF, "U3FFF")]
        public void FormatCode_UsesSaeLetter(int code, string text)
        {
            Assert.Equal(text, KWP2000DTCInfo.FormatCode((ushort)code));
        }

        [Theory]
        [InlineData(0x0538, true)]
        [InlineData(0x2612, true)]
        [InlineData(0xC415, true)]
        [InlineData(0x0151, true)]
        [InlineData(0x1649, false)]
        [InlineData(0x1813, false)]
        public void IsSaeDefined_FollowsEvenSecondDigit(int code, bool sae)
        {
            Assert.Equal(sae, KWP2000DTCInfo.IsSaeDefined((ushort)code));
        }

        [Fact]
        public void NameOf_KnownCodes_UseTheStoredTitle()
        {
            Assert.Equal(
                "Invalid Data Received from Anti-Lock Brake System (ABS) Control Module",
                KWP2000DTCInfo.NameOf(0xC415));
            Assert.Equal(
                "Lost Communication with Restraints Control Module (Airbag / SRS)",
                KWP2000DTCInfo.NameOf(0xC151));
            Assert.Equal(
                "O2 Sensor Circuit Bank 2 Sensor 1 Low Voltage",
                KWP2000DTCInfo.NameOf(0x0151));
            Assert.Equal(
                "A/C Evaporator Temperature Sensor Circuit High",
                KWP2000DTCInfo.NameOf(0x0538));
            Assert.Equal(
                "A/C Refrigerant Distribution Valve Control Circuit Low",
                KWP2000DTCInfo.NameOf(0x2612));
        }

        [Fact]
        public void DisplayLine_PrintsU0415For50197()
        {
            var info = new KWP2000DTCInfo { DTC = 50197, Status = 104 };

            Assert.Equal(
                "DTC: U0415 Invalid Data Received from Anti-Lock Brake System (ABS) Control Module\n     Status: 0x68 inhibited, stored, validated now",
                info.DisplayLine());
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
