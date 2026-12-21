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
    public class FirstWakeFlashTests
    {
        [Theory]
        [InlineData(0x00000000u, 0x00000000u)]
        [InlineData(0x00000001u, 0x00000020u)]
        [InlineData(0x80000000u, 0x91A10741u)]
        [InlineData(0x12345678u, 0x77AC8BA2u)]
        public void Key_matches_known_seeds(uint seed, uint key)
        {
            Assert.Equal(key, FirstWakeFlashCodec.Key(seed, FirstWakeFlashCodec.FirstWakeFlashPolynomial));
        }

        [Fact]
        public void Timing_limits_need_six_bytes()
        {
            Assert.False(FirstWakeFlashCodec.TimingSet(new byte[] { 0x00, 0x78, 0x8B }, out _));

            byte[] openP2 = { 0x00, 0x00, 0xFF, 0x01, 0x28, 0x00 };
            Assert.False(AccessTimingParameters.EchoLimits(openP2, out _));
            Assert.True(FirstWakeFlashCodec.TimingSet(openP2, out TimingParameters set));
            Assert.Equal(0, set.P4TesterInterByteTimeMinMs);
            Assert.Equal(KWP2000SettingsDefaults.P2DefaultECUResponseMaxTimeMs, set.P2ECUResponseTimeMaxMs);
            Assert.True(set.P3TesterResponseTimeMinMs > set.P4TesterInterByteTimeMinMs);

            byte[] settable = { 0x00, 0x00, 0x28, 0x00, 0x14, 0x00 };
            Assert.True(AccessTimingParameters.EchoLimits(settable, out TimingParameters echoed));
            Assert.Equal(1000, echoed.P2ECUResponseTimeMaxMs);
        }

        [Theory]
        [InlineData(0x00000000u, 0x00000000u)]
        [InlineData(0x00000001u, 0x00000020u)]
        [InlineData(0x80000000u, 0x8520AD30u)]
        [InlineData(0x12345678u, 0xF9F07478u)]
        public void Level1Key_matches_seedkey_level1(uint seed, uint key)
        {
            Assert.Equal(key, FirstWakeFlashCodec.Key(seed, FirstWakeFlashCodec.Level1Polynomial));
        }

        [Fact]
        public void Compress_encodes_a_run_and_literals()
        {
            byte[] compressed = FirstWakeFlashCodec.Compress(new byte[] { (byte)'A', (byte)'A', (byte)'A', (byte)'A', (byte)'A', (byte)'X', (byte)'X', (byte)'X', (byte)'X' });
            Assert.Equal("1A01400541000458585858C0000002A5", Bytes(compressed));
        }

        [Fact]
        public void Compress_encodes_a_short_literal()
        {
            byte[] compressed = FirstWakeFlashCodec.Compress(new byte[] { 1, 2, 3, 4, 5 });
            Assert.Equal("1A0100050102030405C00000000F", Bytes(compressed));
        }

        [Fact]
        public void Transfer_cipher_keeps_the_header_and_xors_with_disposition()
        {
            byte[] data = FirstWakeFlashCodec.Compress(new byte[] { (byte)'A', (byte)'A', (byte)'A', (byte)'A', (byte)'A', (byte)'X', (byte)'X', (byte)'X', (byte)'X' });
            FirstWakeFlashCodec.ApplyTransferCipher(data);
            Assert.Equal(0x1A, data[0]);
            Assert.Equal(0x01, data[1]);
            Assert.Equal(0x40 ^ (byte)'D', data[2]);
        }

        [Fact]
        public void PrepareImage_fixes_the_calibration_and_summary_words()
        {
            byte[] image = new byte[0xBF06];
            image[0x6900] = 0x00;
            image[0x6901] = (byte)'i';
            image[0x6902] = 0x01;
            image[0xBF02] = 0x12;
            image[0xBF03] = 0x34;

            string status = FirstWakeFlashCodec.PrepareImage(image);

            Assert.Equal(0xFF, image[0]);
            Assert.Equal(0xFF, image[0x400]);
            Assert.Equal(0x00, image[0xBF04]);
            Assert.Equal(0x6A, image[0xBF05]);
            Assert.Equal(0x12, image[0xBF00]);
            Assert.Equal(0x9E, image[0xBF01]);
            Assert.Contains("6A", status);
            Assert.Contains("129E", status);
        }

        [Fact]
        public void PrepareImage_corrects_an_unmarked_m59_byte_sum()
        {
            byte[] image = M59Image();
            image[0xBF00] = 0xFF;
            image[0xBF01] = 0xFF;

            string status = FirstWakeFlashCodec.PrepareImage(image);

            Assert.Equal(0x00, image[0xBF00]);
            Assert.Equal(0x01, image[0xBF01]);
            Assert.Equal(0xFF, image[0]);
            Assert.Equal(0xFF, image[0x400]);
            Assert.Contains("0001", status);
        }

        [Fact]
        public void PrepareImage_leaves_a_matching_m59_byte_sum()
        {
            byte[] image = M59Image();
            image[0xBF00] = 0x00;
            image[0xBF01] = 0x01;
            Array.Fill(image, (byte)0xFF, 0, 0x200);
            Array.Fill(image, (byte)0xFF, 0x400, 0x100);
            byte[] before = (byte[])image.Clone();

            string status = FirstWakeFlashCodec.PrepareImage(image);

            Assert.Equal(before, image);
            Assert.Contains("already matched", status);
        }

        [Fact]
        public void PrepareImage_marker_still_owns_the_summary_word()
        {
            byte[] image = M59Image();
            image[0x6900] = 0x00;
            image[0x6901] = (byte)'i';
            image[0x6902] = 0x01;
            image[0xBF02] = 0x12;
            image[0xBF03] = 0x34;

            FirstWakeFlashCodec.PrepareImage(image);

            Assert.Equal(0x12, image[0xBF00]);
            Assert.Equal(0x9E, image[0xBF01]);
            Assert.Equal(0x00, image[0xBF04]);
            Assert.Equal(0x6A, image[0xBF05]);
        }

        [Theory]
        [InlineData(0u, 38400u)]
        [InlineData(9600u, 10400u)]
        [InlineData(10400u, 10400u)]
        [InlineData(38400u, 38400u)]
        [InlineData(52800u, 38400u)]
        public void ProgrammingBaud_is_10400_or_38400(uint selected, uint expected)
        {
            Assert.Equal(expected, FirstWakeFlashCodec.ProgrammingBaud(selected));
            string text = FirstWakeFlashCodec.SessionText(selected);
            Assert.Contains(expected + " baud (0x", text);
        }

        [Fact]
        public void PrepareCalibration_patches_a_marked_file_without_filling()
        {
            byte[] image = new byte[0xC000];
            image[0] = 0x11;
            image[0x400] = 0x22;
            image[0x6900] = 0x00;
            image[0x6901] = (byte)'i';
            image[0x6902] = 0x01;
            image[0xBF02] = 0x12;
            image[0xBF03] = 0x34;
            image[0xBF0A] = (byte)'A';
            image[0xBF0B] = (byte)'B';
            image[0xBF0C] = (byte)'C';

            string status = FirstWakeFlashCodec.PrepareCalibration(image, out byte[] block);

            Assert.Equal(0x11, image[0]);
            Assert.Equal(0x22, image[0x400]);
            Assert.Equal(0xC000, block.Length);
            Assert.Equal(0x11, block[0]);
            Assert.Equal(0x00, block[0xBF04]);
            Assert.Contains("summary", status);
            Assert.True(FirstWakeFlashCodec.IdentMatches(block, "ABC"));
            Assert.False(FirstWakeFlashCodec.IdentMatches(block, "ZZZ"));
        }

        [Fact]
        public void PrepareCalibration_refuses_an_unmarked_calibration_file()
        {
            byte[] image = new byte[0xC000];

            string status = FirstWakeFlashCodec.PrepareCalibration(image, out byte[] block);

            Assert.Null(block);
            Assert.Contains("Unmarked", status);
        }

        [Theory]
        [InlineData(0u, "50")]
        [InlineData(9600u, "14")]
        [InlineData(10400u, "14")]
        [InlineData(38400u, "50")]
        [InlineData(52800u, "50")]
        [InlineData(56000u, "50")]
        [InlineData(124800u, "50")]
        public void SessionSpeeds_follow_the_dropdown(uint ceiling, string expected)
        {
            string actual = "";
            foreach (byte speed in FirstWakeFlashCodec.SessionSpeeds(ceiling))
            {
                actual += speed.ToString("X2");
            }

            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(FirstWakeProbeResult.Accepted, "result accepted", "next power-off-seconds 5")]
        [InlineData(FirstWakeProbeResult.Refused, "result refused", "next power-off-minutes 15")]
        [InlineData(FirstWakeProbeResult.Silent, "result silent", "next power-off-minutes 15")]
        [InlineData(FirstWakeProbeResult.Locked, "result locked", "next leave-on-minutes 15")]
        [InlineData(FirstWakeProbeResult.WakeFail, "result wake-fail", "next power-off-minutes 15")]
        [InlineData(FirstWakeProbeResult.None, "result wake-fail", "next power-off-minutes 15")]
        public void Probe_report_lines(FirstWakeProbeResult result, string resultLine, string nextLine)
        {
            Assert.Equal(resultLine, FirstWakeProbeReport.ResultLine(result));
            Assert.Equal(nextLine, FirstWakeProbeReport.NextLine(result));
        }

        [Fact]
        public void Erase_request_uses_the_known_trailer()
        {
            Assert.Equal("C400000003FFFF0001010A81FE", Bytes(FirstWakeFlashCodec.EraseRequest(0, 0x3FFFF)));
        }

        private static byte[] M59Image()
        {
            byte[] image = new byte[0x40000];
            image[0x200] = 0x01;
            byte[] family = System.Text.Encoding.ASCII.GetBytes("M5.92");
            Buffer.BlockCopy(family, 0, image, 0xBF40, family.Length);
            return image;
        }

        private static string Bytes(byte[] data)
        {
            return BitConverter.ToString(data).Replace("-", "");
        }
    }

    public class KWP1281CalibrationReadTests
    {
        [Fact]
        public void Eeprom_marker_copies_immo_byte()
        {
            var window = new byte[0x100];
            for (int i = 0; i < window.Length; i++)
            {
                window[i] = 0x11;
            }

            window[0x20] = 0x12;
            window[0x21] = 0x68;
            window[0x22] = 0x30;
            window[0x23] = 0x12;
            window[0x20 + KWP1281CalibrationRead.ImmoOffset] = KWP1281CalibrationRead.ImmoEnabled;

            byte[] eeprom = KWP1281CalibrationRead.CopyEeprom(window);
            Assert.Equal(KWP1281CalibrationRead.EepromSize, eeprom.Length);
            Assert.Equal(KWP1281CalibrationRead.ImmoEnabled, eeprom[KWP1281CalibrationRead.ImmoOffset]);
            Assert.Contains("enabled", KWP1281CalibrationRead.Describe(eeprom));
        }

        [Fact]
        public void Eeprom_marker_at_the_end_is_padded()
        {
            var window = new byte[0x20];
            window[0x1C] = 0x12;
            window[0x1D] = 0x68;
            window[0x1E] = 0x30;
            window[0x1F] = 0x12;

            byte[] eeprom = KWP1281CalibrationRead.CopyEeprom(window);
            Assert.Equal(0x12, eeprom[0]);
            Assert.Equal(0xFF, eeprom[KWP1281CalibrationRead.ImmoOffset]);
            Assert.Contains("unk", KWP1281CalibrationRead.Describe(eeprom));
        }

        [Fact]
        public void Missing_eeprom_marker_is_reported()
        {
            Assert.Null(KWP1281CalibrationRead.CopyEeprom(new byte[] { 0x12, 0x68, 0x30 }));
            Assert.Contains("not found", KWP1281CalibrationRead.Describe(null));
        }

        [Fact]
        public void Eeprom_gaps_are_file_offsets_of_missed_blocks()
        {
            var window = new byte[0x100];
            window[0x20] = 0x12;
            window[0x21] = 0x68;
            window[0x22] = 0x30;
            window[0x23] = 0x12;

            int[] gaps = KWP1281CalibrationRead.EepromGapOffsets(window, new[] { 0x00, 0x20, 0x40, 0xF0 });
            Assert.Equal(new[] { 0x00, 0x20, 0xD0 }, gaps);
        }

        [Fact]
        public void Eeprom_summary_names_immo_software_and_part()
        {
            byte[] image = Sample24C02(KWP1281CalibrationRead.ImmoEnabled, KWP1281CalibrationRead.ImmoEnabled);
            string[] lines = KWP1281CalibrationRead.SummaryLines(image);
            Assert.Equal("Immo enabled.", lines[0]);
            Assert.Equal("Software D01.", lines[1]);
            Assert.Equal("Part 8D0907558M.", lines[2]);
            Assert.Equal("24C02 record checksums OK.", lines[3]);
            Assert.Equal(KWP1281CalibrationRead.Role.Immo, KWP1281CalibrationRead.RoleAt(0x0C));
            Assert.Equal(KWP1281CalibrationRead.Role.Immo, KWP1281CalibrationRead.RoleAt(0x6C));
            Assert.Equal(KWP1281CalibrationRead.Role.Software, KWP1281CalibrationRead.RoleAt(0x18));
            Assert.Equal(KWP1281CalibrationRead.Role.Part, KWP1281CalibrationRead.RoleAt(0xB0));
            Assert.Equal(KWP1281CalibrationRead.Role.Checksum, KWP1281CalibrationRead.RoleAt(0x0E));
            Assert.Equal(KWP1281CalibrationRead.Role.None, KWP1281CalibrationRead.RoleAt(0xC0));
        }

        [Fact]
        public void Eeprom_summary_names_disabled_and_unpaired_immo()
        {
            byte[] disabled = Sample24C02(KWP1281CalibrationRead.ImmoDisabled, KWP1281CalibrationRead.ImmoDisabled);
            Assert.Equal("Immo disabled.", KWP1281CalibrationRead.SummaryLines(disabled)[0]);

            byte[] other = Sample24C02(KWP1281CalibrationRead.ImmoNone, KWP1281CalibrationRead.ImmoNone);
            Assert.Equal("Immo none.", KWP1281CalibrationRead.SummaryLines(other)[0]);

            byte[] mixed = Sample24C02(KWP1281CalibrationRead.ImmoEnabled, KWP1281CalibrationRead.ImmoNone);
            Assert.Equal("Immo enabled / none.", KWP1281CalibrationRead.SummaryLines(mixed)[0]);
        }

        [Fact]
        public void Eeprom_summary_reports_a_bad_record_checksum()
        {
            byte[] image = Sample24C02(KWP1281CalibrationRead.ImmoEnabled, KWP1281CalibrationRead.ImmoEnabled);
            image[0x04] ^= 0x01;
            Assert.Equal("24C02 record checksums not OK.", KWP1281CalibrationRead.SummaryLines(image)[3]);
            Assert.Contains("not found", KWP1281CalibrationRead.SummaryLines(null)[0]);
        }

        private static byte[] Sample24C02(byte immo, byte immoCopy)
        {
            var image = new byte[KWP1281CalibrationRead.EepromSize];
            for (int copy = 0; copy < 2; copy++)
            {
                int at = copy * KWP1281CalibrationRead.CopyStride;
                image[at] = 0x12;
                image[at + 1] = 0x68;
                image[at + 2] = 0x30;
                image[at + 3] = 0x12;
                image[at + KWP1281CalibrationRead.ImmoOffset] = (copy == 0) ? immo : immoCopy;
                byte[] software = System.Text.Encoding.ASCII.GetBytes(" D01");
                Buffer.BlockCopy(software, 0, image, at + KWP1281CalibrationRead.SoftwareOffset, software.Length);
                byte[] part = System.Text.Encoding.ASCII.GetBytes("8D0907558M  ");
                Buffer.BlockCopy(part, 0, image, at + KWP1281CalibrationRead.PartOffset, part.Length);
                for (int record = 0; record < KWP1281CalibrationRead.RecordsPerCopy; record++)
                {
                    SealRecord(image, at + (record * KWP1281CalibrationRead.RecordSize));
                }
            }

            return image;
        }

        private static void SealRecord(byte[] image, int offset)
        {
            int sum = 0;
            for (int i = 0; i < 14; i++)
            {
                sum += image[offset + i];
            }

            image[offset + 14] = (byte)((0xFF - (sum & 0xFF)) & 0xFF);
            sum += image[offset + 14];
            image[offset + 15] = (byte)((0xFF - ((sum >> 8) & 0xFF)) & 0xFF);
        }

        [Fact]
        public void Connect_greeting_stays_open_inside_the_slow_init_gap()
        {
            const long frequency = 1000;
            const long limit = 1500;
            Assert.False(KWP1281CalibrationRead.GreetingStillOpen(0, 1000, frequency, limit));
            Assert.False(KWP1281CalibrationRead.GreetingStillOpen(1000, 500, frequency, limit));
            Assert.True(KWP1281CalibrationRead.GreetingStillOpen(1000, 1000, frequency, limit));
            Assert.True(KWP1281CalibrationRead.GreetingStillOpen(1000, 2499, frequency, limit));
            Assert.False(KWP1281CalibrationRead.GreetingStillOpen(1000, 2500, frequency, limit));
        }

        [Fact]
        public void Fault_block_formats_empty_and_one_code()
        {
            Assert.Equal("none", KWP1281CalibrationRead.FormatFaultBlock(new byte[] { 0xFF, 0xFF, 0x88 }));
            Assert.Equal("4492/17554 status 20", KWP1281CalibrationRead.FormatFaultBlock(new byte[] { 0x44, 0x92, 0x20 }));
        }

        [Fact]
        public void Vag_fault_word_is_the_p_code()
        {
            Assert.Equal((ushort)0x1626, PCode(0x465A));
            Assert.Equal((ushort)0x1569, PCode(0x4621));
            Assert.Equal((ushort)0x1568, PCode(0x4620));
            Assert.Equal((ushort)0x0123, PCode(0x407B));
        }

        private static ushort PCode(ushort vag)
        {
            ushort pcode;
            Assert.True(KWP1281CalibrationRead.TryPCode(vag, out pcode));
            return pcode;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
