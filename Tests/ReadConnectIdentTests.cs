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
        public void Mode_03_request_is_one_frame()
        {
            Assert.Equal(new byte[] { 0x68, 0x6A, 0xF1, 0x03, 0xC6 }, ObdStoredDtc.Mode03Request());
        }

        [Fact]
        public void Idle_wait_message_counts_down()
        {
            Assert.Equal("Waiting 4 s of 5.", KWP2000Interface.IdleWaitMessage(4, 5));
            Assert.True(KWP2000Interface.TryParseIdleWait("Waiting 4 s of 5.", out int left, out int total));
            Assert.Equal(4, left);
            Assert.Equal(5, total);
            Assert.True(KWP2000Interface.TryParseIdleWait("Waiting 0 s of 5.", out left, out total));
            Assert.Equal(0, left);
            Assert.False(KWP2000Interface.TryParseIdleWait("Waiting for the previous tester response timeout to expire.", out _, out _));
        }

        [Fact]
        public void Slow_init_percent_tracks_bits()
        {
            Assert.Equal(10, KWP2000Interface.SlowInitBitPercent(1, 10));
            Assert.Equal(100, KWP2000Interface.SlowInitBitPercent(10, 10));
            Assert.Equal("Address byte 10%.", KWP2000Interface.SlowInitPercentMessage(10));
            Assert.True(KWP2000Interface.TryParseSlowInitPercent("Address byte 10%.", out int percent));
            Assert.Equal(10, percent);
            Assert.False(KWP2000Interface.TryParseSlowInitPercent("Address byte sent.", out _));
        }

        [Fact]
        public void Key_byte_parity_corrects_a_10400_frame()
        {
            Assert.False(KWP2000Interface.KeyByteHasOddParity(0x0A));
            Assert.Equal(0x8A, KWP2000Interface.KeyByteWithOddParity(0x0A));
            Assert.Equal(0x75, (byte)~KWP2000Interface.KeyByteWithOddParity(0x0A));
            Assert.True(KWP2000Interface.KeyByteHasOddParity(0x8A));
            Assert.Equal(0x8A, KWP2000Interface.KeyByteWithOddParity(0x8A));
            Assert.True(KWP2000Interface.KeyByteHasOddParity(0x01));
            Assert.Equal(0x01, KWP2000Interface.KeyByteWithOddParity(0x01));
            Assert.True(KWP2000Interface.SlowInitListenBaudIs9600(10400, 0x01, 0x8A));
            Assert.True(KWP2000Interface.SlowInitListenBaudIs9600(10400, 0x01, 0x0A));
            Assert.False(KWP2000Interface.SlowInitListenBaudIs9600(10400, 0xEF, 0x8F));
            Assert.False(KWP2000Interface.SlowInitListenBaudIs9600(9600, 0x01, 0x8A));
        }

        [Fact]
        public void Mode_07_request_is_one_frame()
        {
            Assert.Equal(new byte[] { 0x68, 0x6A, 0xF1, 0x07, 0xCA }, ObdStoredDtc.ModeRequest(0x07));
        }

        [Fact]
        public void Mode_07_reply_is_the_captured_pending_list()
        {
            byte[] reply = { 0x48, 0x6B, 0x10, 0x47, 0x15, 0x44, 0x01, 0x23, 0x00, 0x00, 0x87 };
            Assert.True(ObdStoredDtc.TryParse(reply, out List<ushort> found));
            Assert.Equal(new ushort[] { 0x1544, 0x0123 }, found);
        }

        [Fact]
        public void Scan_tool_keywords_are_08_or_94()
        {
            Assert.True(ObdStoredDtc.Keywords(0x08, 0x08));
            Assert.True(ObdStoredDtc.Keywords(0x94, 0x94));
            Assert.True(ObdStoredDtc.Keywords(0x14, 0x14));
            Assert.False(ObdStoredDtc.Keywords(0x6F, 0x0F));
        }

        [Fact]
        public void Mode_03_empty_list_and_one_fault()
        {
            byte[] empty = { 0x48, 0x6B, 0x10, 0x43, 0x00, 0x00, 0x00 };
            empty[6] = (byte)(empty[0] + empty[1] + empty[2] + empty[3] + empty[4] + empty[5]);
            Assert.True(ObdStoredDtc.TryParse(empty, out List<ushort> none));
            Assert.Empty(none);

            byte[] one = { 0x48, 0x6B, 0x10, 0x43, 0x01, 0x23, 0x00 };
            one[6] = (byte)(one[0] + one[1] + one[2] + one[3] + one[4] + one[5]);
            Assert.True(ObdStoredDtc.TryParse(one, out List<ushort> found));
            Assert.Equal(new ushort[] { 0x0123 }, found);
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
            info.IdentOptionData[0x9B] = new byte[] { 0x38, 0x44, 0x30, 0x39, 0x30, 0x37, 0x35, 0x35, 0x37, 0x50, 0x20, 0x20, 0x20, 0x44, 0x30, 0x32, 0x6B, 0x18, 0x38, 0x44 };
            lines = info.OptionLines(out ramProgram);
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

        [Fact]
        public void Held_ident_lines_keep_each_connect_block()
        {
            List<string> lines = KWP2000Interface.IdentLinesForPrint(
                new[] { "PART      ", "1.8L R4 ENGINE", "MOTR AT D02" },
                "PART      ");

            Assert.Equal(new[]
            {
                "Part Number:      PART",
                "Component String: 1.8L R4 ENGINE",
                "                  MOTR AT D02",
            }, lines);
        }

        [Fact]
        public void Held_ident_lines_fall_back_to_the_greeting()
        {
            List<string> lines = KWP2000Interface.IdentLinesForPrint(null, "PART      ");

            Assert.Equal(new[] { "Part Number:      PART" }, lines);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
