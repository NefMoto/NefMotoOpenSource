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
using Communication;
using Xunit;

namespace NefMotoOpenSource.Tests
{
    public class ReadConnectIdentTests
    {
        [Fact]
        public void Flash_status_prints_bytes_and_known_bits()
        {
            var info = new KWP2000IdentificationInfo();
            info.IdentOptionData[0x9C] = new byte[] { 0x00, 0x01, 0x02, 0x0F };

            List<string> lines = info.OptionLines(out bool ramProgram);

            Assert.False(ramProgram);
            Assert.Equal(
                "0x9C, Flash Status: 00 01 02 0F (attempts 1, successful 2, Engine is running, Immobilizer not authenticated, Security lockout countdown is running)",
                lines[0]);
            Assert.DoesNotContain(lines, line => line.Contains("Unknown"));
        }

        [Fact]
        public void Flash_status_prints_consistency_and_attempt_counts()
        {
            Assert.Equal(
                "80 38 33 00 (FlashInconsistent, attempts 56, successful 51)",
                KWP2000FlashStatus.Format(new byte[] { 0x80, 0x38, 0x33, 0x00 }));
            Assert.Equal(
                "10 00 00 00 (attempts 0, successful 0)",
                KWP2000FlashStatus.Format(new byte[] { 0x10, 0x00, 0x00, 0x00 }));
            Assert.Equal(
                "40 0F 96 00 (attempts 15, successful 150)",
                KWP2000FlashStatus.Format(new byte[] { 0x40, 0x0F, 0x96, 0x00 }));
            Assert.Equal(
                "00 0F 96 04 (attempts 15, successful 150, Security lockout countdown is running)",
                KWP2000FlashStatus.Format(new byte[] { 0x00, 0x0F, 0x96, 0x04 }));
        }

        [Fact]
        public void Otp_info_reads_the_idents_this_session_answers()
        {
            Assert.Equal(new byte[] { 0x94, 0x95, 0x9B, 0x9C }, FlashStatusReadOperation.Options);
        }

        [Fact]
        public void Option_lines_print_a_raw_ident_without_a_scaling_table()
        {
            var info = new KWP2000IdentificationInfo();
            info.IdentOptionData[0x9B] = new byte[] { 0x38, 0x44, 0x30, 0x39, 0x30, 0x37, 0x35, 0x35, 0x37, 0x50, 0x20, 0x20, 0x20, 0x44, 0x30, 0x32, 0x00 };
            info.IdentOptionData[0x9C] = new byte[] { 0x00, 0x10, 0x97, 0x00 };

            List<string> lines = info.OptionLines(out bool ramProgram);

            Assert.False(ramProgram);
            Assert.Equal("0x9B, Calibration Identifier: 8D0907557P   D02", lines[0]);
            Assert.Equal("0x9C, Flash Status: 00 10 97 00 (attempts 16, successful 151)", lines[1]);
        }

        [Fact]
        public void IdentText_drops_padding_and_unprintables()
        {
            Assert.Equal("06A906032NL", ReadConnectIdentOperation.IdentText(new byte[] { 0x30, 0x36, 0x41, 0x39, 0x30, 0x36, 0x30, 0x33, 0x32, 0x4E, 0x4C, 0x20, 0x00, 0xFF }));
            Assert.Equal("", ReadConnectIdentOperation.IdentText(null));
        }

        [Theory]
        [InlineData("THIS-IS-THE-RAM-PROGRAM", true)]
        [InlineData("06A906032NL", false)]
        public void RamProgramIdent_detected_in_ident_text(string text, bool expected)
        {
            Assert.Equal(expected, KWP2000RamProgramIdent.ContainsRamProgramIdent(text));
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
