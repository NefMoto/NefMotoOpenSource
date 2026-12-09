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

using System;
using Ecuflash;
using Xunit;

namespace NefMotoOpenSource.Tests
{
    public class EcuflashUsbTests
    {
        [Fact]
        public void FirstFreeSkipsHeldPorts()
        {
            string[] one = { "a" };
            string[] two = { "a", "b" };
            Assert.Equal(0, Program.FirstFreeIndex(one, (_, _) => false));
            Assert.Equal(1, Program.FirstFreeIndex(two, (i, _) => i == 0));
            Assert.Null(Program.FirstFreeIndex(two, (_, _) => true));
            Assert.Null(Program.FirstFreeIndex(Array.Empty<string>(), (_, _) => false));
        }

        [Fact]
        public void DeviceRowsAlignUseBeforeName()
        {
            string[] lines = Program.FormatDeviceRows(new[]
            {
                Program.DeviceColumns(0, "FTDI", "K+DCAN", "A6000001", false),
                Program.DeviceColumns(1, "CH340", "USB-SERIAL CH340 (COM3)", "A", true),
            });
            Assert.Equal(
                new[]
                {
                    "0  FTDI   free    K+DCAN                   A6000001",
                    "1  CH340  in use  USB-SERIAL CH340 (COM3)  A",
                },
                lines);
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
