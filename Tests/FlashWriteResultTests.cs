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
    public class FlashWriteResultTests
    {
        [Fact]
        public void Full_write_keeps_the_wrote_line()
        {
            Assert.Equal(
                "Writing ECU flash memory succeeded. Wrote 19 of 19 sectors in flash memory.",
                FlashWriteResult.SuccessMessage(19, 19, 0));
        }

        [Fact]
        public void Diff_write_all_matching_reports_zero_written_and_the_skips()
        {
            Assert.Equal(
                "Writing ECU flash memory succeeded. Wrote 0 of 19 sectors in flash memory. Skipped 19 matching sectors.",
                FlashWriteResult.SuccessMessage(0, 19, 19));
        }

        [Fact]
        public void Diff_write_mixed_reports_written_and_skipped()
        {
            Assert.Equal(
                "Writing ECU flash memory succeeded. Wrote 2 of 19 sectors in flash memory. Skipped 17 matching sectors.",
                FlashWriteResult.SuccessMessage(2, 19, 17));
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
