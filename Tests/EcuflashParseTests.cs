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

using Ecuflash;
using Xunit;

namespace NefMotoOpenSource.Tests
{
    public class EcuflashParseTests
    {
        static Program.Request Parse(params string[] args)
        {
            Assert.True(Program.TryParse(args, out Program.Request? request, out string? error), error);
            Assert.NotNull(request);
            return request!;
        }

        [Theory]
        [InlineData("1m", "29F800BB")]
        [InlineData("1MB", "29F800BB")]
        [InlineData("512k", "29F400BB")]
        [InlineData("512KB", "29F400BB")]
        [InlineData("256K", "29F200")]
        [InlineData("256kb", "29F200")]
        [InlineData("29F800BT", "29F800BT")]
        [InlineData("29F800BB.MemoryLayout.xml", "29F800BB")]
        public void Size_words_select_the_bottom_boot_layouts(string name, string expected)
        {
            Assert.Equal(expected, Program.ResolveLayoutName(name));
        }

        [Fact]
        public void Layout_with_no_name_lists_layouts()
        {
            Program.Request request = Parse("--layout");
            Assert.True(request.LayoutList);
            Assert.Null(request.LayoutName);
        }

        [Theory]
        [InlineData("-f")]
        [InlineData("--force")]
        public void Force_skips_prompts(string flag)
        {
            Program.Request request = Parse("kwp", "read", "full", "out.bin", flag);
            Assert.True(request.Force);
            Assert.Null(request.LayoutName);
            Assert.Equal("out.bin", request.OutputPath);
        }

        [Fact]
        public void Force_given_twice_fails()
        {
            Assert.False(Program.TryParse(new[] { "kwp", "read", "full", "out.bin", "-f", "--force" }, out _, out string? error));
            Assert.Equal("--force was given twice.", error);
        }

        [Fact]
        public void Bootmode_reset_closes_without_an_image()
        {
            Program.Request request = Parse("bootmode", "reset", "--baud", "57600", "--usb", "0", "-f");
            Assert.True(request.Reset);
            Assert.False(request.Kwp);
            Assert.False(request.Read);
            Assert.False(request.Verify);
            Assert.Equal(57600u, request.Baud);
            Assert.Equal(0, request.UsbIndex);
            Assert.True(request.Force);
        }

        [Theory]
        [InlineData("bootmode reset image.bin", "reset does not take a file, --no-verify, or an EEPROM part.")]
        [InlineData("bootmode reset -i image.bin", "Unknown option -i.")]
        [InlineData("bootmode reset -o out.bin", "Unknown option -o.")]
        [InlineData("bootmode reset --layout 29F800BB", "Boot mode reads the chip id. Do not pass --layout.")]
        [InlineData("bootmode reset --slow", "--slow applies to KWP.")]
        [InlineData("kwp reset", "Reset is a bootmode command.")]
        public void Bootmode_reset_rejects_a_bad_command(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Fact]
        public void Bootmode_verify_takes_an_image()
        {
            Program.Request request = Parse("bootmode", "verify", "image.bin", "-f");
            Assert.True(request.Verify);
            Assert.False(request.Read);
            Assert.False(request.Kwp);
            Assert.Equal("image.bin", request.InputPath);
            Assert.True(request.Force);
        }

        [Theory]
        [InlineData("bootmode verify", "verify needs FILE.")]
        [InlineData("bootmode verify image.bin out.bin", "verify takes one FILE.")]
        [InlineData("bootmode verify -i image.bin", "Unknown option -i.")]
        [InlineData("bootmode verify image.bin --layout 29F800BB", "Boot mode reads the chip id. Do not pass --layout.")]
        [InlineData("bootmode verify image.bin --no-verify", "verify does not take --no-verify.")]
        [InlineData("kwp verify image.bin", "Full-chip verify is a bootmode command.")]
        public void Bootmode_verify_rejects_a_bad_command(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Fact]
        public void Kwp_dtc_read_is_a_standard_session_command()
        {
            Program.Request request = Parse("kwp", "dtc", "read", "--slow", "--baud", "10400", "--usb", "0");
            Assert.True(request.Kwp);
            Assert.True(request.DtcRead);
            Assert.False(request.DtcClear);
            Assert.True(request.Slow);
            Assert.Equal(10400u, request.Baud);
            Assert.Equal(0, request.UsbIndex);
            Assert.Null(request.OutputPath);
        }

        [Theory]
        [InlineData("kwp", true)]
        [InlineData("bootmode", false)]
        public void Info_keeps_the_output_file(string protocol, bool kwp)
        {
            Program.Request request = Parse(protocol, "info", "info.txt");
            Assert.True(request.Info);
            Assert.Equal(kwp, request.Kwp);
            Assert.Equal("info.txt", request.OutputPath);
        }

        [Fact]
        public void Kwp_dtc_read_keeps_the_output_file()
        {
            Program.Request request = Parse("kwp", "dtc", "read", "dtcs.txt");
            Assert.True(request.DtcRead);
            Assert.Equal("dtcs.txt", request.OutputPath);
        }

        [Fact]
        public void Kwp_dtc_obd_is_its_own_session()
        {
            Program.Request request = Parse("kwp", "dtc", "obd", "--usb", "0", "dtcs.txt");
            Assert.True(request.DtcObd);
            Assert.False(request.DtcRead);
            Assert.False(request.DtcClear);
            Assert.Equal(0, request.UsbIndex);
            Assert.Equal("dtcs.txt", request.OutputPath);
        }

        [Fact]
        public void Kwp_dtc_clear_is_a_kwp_command()
        {
            Program.Request request = Parse("KWP", "DTC", "CLEAR");
            Assert.True(request.DtcClear);
            Assert.False(request.DtcRead);
            Assert.True(request.Kwp);
        }

        [Theory]
        [InlineData("immo", "off", "--95p08", "95P08", true)]
        [InlineData("lockout", "clear", "--95160", "95160", false)]
        public void Bootmode_eeprom_edit_keeps_the_backup_and_the_part(
            string verb, string mode, string partFlag, string part, bool immo)
        {
            Program.Request request = Parse("bootmode", verb, mode, partFlag, "backup.bin", "--no-verify");
            Assert.Equal(immo, request.ImmoOff);
            Assert.Equal(!immo, request.LockoutClear);
            Assert.False(request.Kwp);
            Assert.Equal(part, request.EepromPart);
            Assert.Equal("95P08", Parse("bootmode", verb, mode, "--95P08").EepromPart);
            Assert.Equal("95160", Parse("bootmode", verb, mode, "--95160").EepromPart);
            Assert.Equal("95080", Parse("bootmode", verb.ToUpperInvariant(), mode.ToUpperInvariant(), "--95080").EepromPart);
            Assert.Null(Parse("bootmode", verb, mode).EepromPart);
            Assert.Equal("backup.bin", request.OutputPath);
            Assert.True(request.NoVerify);
            Assert.False(request.Force);
        }

        [Theory]
        [InlineData("bootmode dtc read", "DTC read and clear are KWP commands.")]
        [InlineData("kwp dtc write", "DTC command must be read, obd, or clear.")]
        [InlineData("kwp dtc obd --fast", "Unknown option --fast.")]
        [InlineData("kwp dtc read -i image.bin", "Unknown option -i.")]
        [InlineData("kwp dtc read --layout 29F800BB", "dtc does not take --layout, --no-verify, or an EEPROM part.")]
        [InlineData("kwp dtc clear dtcs.txt", "dtc clear does not take a file.")]
        [InlineData("kwp dtc clear -o dtcs.txt", "Unknown option -o.")]
        [InlineData("kwp immo off", "Immo off is a bootmode command.")]
        [InlineData("bootmode immo on", "Immo command must be off.")]
        [InlineData("bootmode immo off a.bin b.bin", "immo off takes at most one FILE.")]
        [InlineData("bootmode immo off --layout 29F800BB", "immo off does not take --layout.")]
        [InlineData("bootmode immo off --slow", "--slow applies to KWP.")]
        [InlineData("kwp lockout clear", "Lockout clear is a bootmode command.")]
        [InlineData("bootmode lockout", "Pass bootmode lockout clear.")]
        [InlineData("bootmode lockout reset", "Lockout command must be clear.")]
        [InlineData("bootmode lockout clear a.bin b.bin", "lockout clear takes at most one FILE.")]
        [InlineData("bootmode lockout clear --layout 29F800BB", "lockout clear does not take --layout.")]
        [InlineData("bootmode lockout clear --slow", "--slow applies to KWP.")]
        [InlineData("kwp info --95p08", "An EEPROM part applies to bootmode immo off, lockout clear, eeprom read, or eeprom write.")]
        [InlineData("kwp read dtc", "Pass kwp dtc read, kwp dtc obd, kwp dtc clear, bootmode immo off, or bootmode lockout clear.")]
        [InlineData("bootmode immo off --95p08 --95p08", "EEPROM part was given twice.")]
        [InlineData("bootmode immo off --95p08 --95160", "EEPROM part was given twice.")]
        [InlineData("bootmode lockout clear --95p08 --95160", "EEPROM part was given twice.")]
        public void Dtc_and_immo_reject_a_bad_command(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Fact]
        public void Bootmode_eeprom_read_and_write_keep_the_part()
        {
            Program.Request read = Parse("bootmode", "eeprom", "read", "--95160", "eeprom.bin");
            Assert.True(read.EepromRead);
            Assert.False(read.EepromWrite);
            Assert.False(read.Kwp);
            Assert.Equal("95160", read.EepromPart);
            Assert.Equal("eeprom.bin", read.OutputPath);

            Program.Request write = Parse("bootmode", "EEPROM", "WRITE", "--95p08", "eeprom.bin", "--no-verify", "-f");
            Assert.True(write.EepromWrite);
            Assert.False(write.EepromRead);
            Assert.Equal("95P08", write.EepromPart);
            Assert.Equal("eeprom.bin", write.InputPath);
            Assert.True(write.NoVerify);
            Assert.True(write.Force);
            Assert.Null(Parse("bootmode", "eeprom", "read", "eeprom.bin").EepromPart);
        }

        [Theory]
        [InlineData("bootmode eeprom", "Pass bootmode eeprom read FILE or bootmode eeprom write FILE.")]
        [InlineData("kwp eeprom read eeprom.bin", "EEPROM read and write are bootmode commands.")]
        [InlineData("bootmode eeprom dump eeprom.bin", "EEPROM command must be read or write.")]
        [InlineData("bootmode eeprom read", "An EEPROM read needs FILE.")]
        [InlineData("bootmode eeprom read a.bin b.bin", "An EEPROM read takes one FILE.")]
        [InlineData("bootmode eeprom read eeprom.bin --no-verify", "An EEPROM read does not take --no-verify.")]
        [InlineData("bootmode eeprom write", "An EEPROM write needs FILE.")]
        [InlineData("bootmode eeprom write a.bin b.bin", "An EEPROM write takes one FILE.")]
        [InlineData("bootmode eeprom read eeprom.bin --layout 29F800BB", "Boot mode reads the chip id. Do not pass --layout.")]
        [InlineData("bootmode eeprom write eeprom.bin --slow", "--slow applies to KWP.")]
        [InlineData("bootmode eeprom read -o eeprom.bin", "Unknown option -o.")]
        [InlineData("bootmode eeprom write -i eeprom.bin", "Unknown option -i.")]
        public void Bootmode_eeprom_rejects_a_bad_command(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Fact]
        public void Full_kwp_read_keeps_the_layout_word()
        {
            Program.Request request = Parse("kwp", "write", "full", "image.bin", "--layout", "512k");
            Assert.Equal("512k", request.LayoutName);
            Assert.Equal("29F400BB", Program.ResolveLayoutName(request.LayoutName!));
            Assert.Equal("image.bin", request.InputPath);
        }

        [Fact]
        public void Cal_read_and_write_parse()
        {
            Program.Request read = Parse("kwp", "read", "cal", "out.bin");
            Assert.True(read.Kwp);
            Assert.True(read.Read);
            Assert.True(read.Cal);
            Assert.False(read.Diff);
            Assert.Equal("out.bin", read.OutputPath);

            Program.Request write = Parse("kwp", "write", "cal", "image.bin");
            Assert.True(write.Cal);
            Assert.False(write.Read);
            Assert.Equal("image.bin", write.InputPath);
        }

        [Fact]
        public void Eeprom_read_parses_on_kwp()
        {
            Program.Request request = Parse("kwp", "read", "eeprom", "out.bin", "--slow");
            Assert.True(request.Kwp);
            Assert.True(request.Read);
            Assert.True(request.HeldEeprom);
            Assert.True(request.Slow);
            Assert.False(request.Cal);
            Assert.False(request.EepromRead);
            Assert.Equal("out.bin", request.OutputPath);
            Assert.Null(request.EepromPart);
        }

        [Fact]
        public void Bootmode_read_onchip_takes_low_and_high()
        {
            Program.Request request = Parse("bootmode", "read", "onchip", "low.bin", "high.bin");
            Assert.True(request.OnChip);
            Assert.True(request.Read);
            Assert.False(request.Kwp);
            Assert.Equal("low.bin", request.OutputPath);
            Assert.Equal("high.bin", request.InputPath);
        }

        [Theory]
        [InlineData("kwp read eeprom", "kwp read eeprom needs FILE.")]
        [InlineData("kwp read eeprom a.bin b.bin", "kwp read eeprom takes one FILE.")]
        [InlineData("kwp write eeprom a.bin", "Pass kwp read eeprom FILE.")]
        [InlineData("bootmode read eeprom a.bin", "Pass bootmode eeprom read FILE.")]
        [InlineData("kwp read onchip a.bin b.bin", "Pass bootmode read onchip LOW HIGH.")]
        [InlineData("bootmode read onchip low.bin", "An on-chip read needs LOW and HIGH.")]
        [InlineData("bootmode read onchip a.bin b.bin c.bin", "An on-chip read takes LOW and HIGH.")]
        [InlineData("bootmode write onchip a.bin b.bin", "Pass bootmode read onchip LOW HIGH.")]
        [InlineData("bootmode read onchip a.bin b.bin --layout 29F800BB", "Boot mode reads the chip id. Do not pass --layout.")]
        [InlineData("kwp read eeprom out.bin --95040", "An EEPROM part applies to bootmode immo off, lockout clear, eeprom read, or eeprom write.")]
        [InlineData("kwp read eeprom out.bin --24C04", "Unknown option --24C04.")]
        [InlineData("bootmode eeprom read a.bin --24C04", "Unknown option --24C04.")]
        public void Kwp_eeprom_read_rejects_a_bad_command(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Theory]
        [InlineData("kwp read cal", "A cal read needs FILE.")]
        [InlineData("kwp read cal a.bin b.bin", "A cal read takes one FILE.")]
        [InlineData("kwp write cal", "A cal write needs FILE.")]
        [InlineData("kwp write cal a.bin b.bin", "A cal write takes one FILE.")]
        public void Cal_rejects_a_bad_file_list(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Fact]
        public void Diff_read_takes_base_and_out()
        {
            Program.Request request = Parse("kwp", "read", "diff", "base.bin", "out.bin");
            Assert.True(request.Read);
            Assert.True(request.Diff);
            Assert.Equal("base.bin", request.InputPath);
            Assert.Equal("out.bin", request.OutputPath);
        }

        [Theory]
        [InlineData("kwp read full", "A read needs FILE.")]
        [InlineData("kwp read full a.bin b.bin", "A full read takes one FILE.")]
        [InlineData("kwp read diff base.bin", "A diff read needs BASE and OUT.")]
        [InlineData("kwp read diff a.bin b.bin c.bin", "A diff read takes BASE and OUT.")]
        [InlineData("kwp write full", "A write needs FILE.")]
        [InlineData("kwp write full a.bin b.bin", "A write takes one FILE.")]
        [InlineData("kwp read full -o out.bin", "Unknown option -o.")]
        [InlineData("kwp write full -i image.bin", "Unknown option -i.")]
        public void Flash_read_write_reject_a_bad_command(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }

        [Fact]
        public void M3_write_keeps_slow_and_dry_run()
        {
            Program.Request slow = Parse("kwp", "write", "full", "--slow", "image.bin");
            Assert.True(slow.Slow);
            Assert.False(slow.DryRun);

            Program.Request dry = Parse("kwp", "write", "full", "--dry-run", "image.bin");
            Assert.True(dry.DryRun);
            Assert.False(dry.Slow);
        }

        [Theory]
        [InlineData("kwp write full --fast image.bin", "Unknown option --fast.")]
        [InlineData("kwp write full --dry-run --dry-run image.bin", "--dry-run was given twice.")]
        [InlineData("kwp read full --dry-run out.bin", "--dry-run applies to an M3.8.x/M5.9.2 kwp write full. Nothing was sent.")]
        [InlineData("kwp timing --fast", "Unknown option --fast.")]
        [InlineData("kwp timing --dry-run", "kwp timing does not take a file, --slow, --dry-run, --layout, --no-verify, or an EEPROM part.")]
        public void M3_flags_reject_a_bad_pair(string command, string expected)
        {
            Assert.False(Program.TryParse(command.Split(' '), out _, out string? error));
            Assert.Equal(expected, error);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
