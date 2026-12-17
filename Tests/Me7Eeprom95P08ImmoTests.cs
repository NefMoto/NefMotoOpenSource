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
    public class Me7Eeprom95P08ImmoTests
    {
        private static byte[] Image(byte early, byte later)
        {
            byte[] image = new byte[Me7Eeprom95P08Immo.EepromSize];
            image[0x002] = 0x31;
            image[Me7Eeprom95040Immo.Status0] = early;
            image[Me7Eeprom95040Immo.Status1] = later;
            image[0x032] = 0x11;
            image[0x042] = 0x11;
            return image;
        }

        [Fact]
        public void TryDisable_sets_both_status_bytes_and_both_page_checksums()
        {
            byte[] image = Image(0x01, 0x01);
            image[600] = 0x5A;
            byte[] before = (byte[])image.Clone();

            Me7Eeprom95040Immo.Result result = Me7Eeprom95P08Immo.TryDisable(image);

            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, result);
            Assert.Equal(0x31, image[0x002]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, image[Me7Eeprom95040Immo.Status0]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, image[Me7Eeprom95040Immo.Status1]);
            Assert.Equal(0x11, image[0x032]);
            var validation = Me7Eeprom95040Checksum.Validate(image);
            Assert.Equal(Me7Eeprom95040Checksum.PageChecksumKind.Ok, validation.PageChecksumKinds[1]);
            Assert.Equal(Me7Eeprom95040Checksum.PageChecksumKind.Ok, validation.PageChecksumKinds[2]);
            Assert.Equal(0x5A, image[600]);
            Assert.NotEqual(before[0x1E], image[0x1E]);
            Assert.NotEqual(before[0x2E], image[0x2E]);
            for (int i = 0; i < image.Length; i++)
            {
                if (i == Me7Eeprom95040Immo.Status0 || i == Me7Eeprom95040Immo.Status1
                    || i == 0x1E || i == 0x1F || i == 0x2E || i == 0x2F)
                {
                    continue;
                }

                Assert.Equal(before[i], image[i]);
            }
        }

        [Fact]
        public void TryEnable_restores_a_matching_off_pair()
        {
            byte[] image = Image(0x02, 0x02);

            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, Me7Eeprom95P08Immo.TryEnable(image));
            Assert.Equal(0x31, image[0x002]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOn, image[Me7Eeprom95040Immo.Status0]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOn, image[Me7Eeprom95040Immo.Status1]);
            Assert.Equal(0x11, image[0x032]);
            Assert.False(Me7Eeprom95P08Immo.IsOff(image));
        }

        [Fact]
        public void TryDisable_refuses_an_unknown_status_byte_and_the_wrong_length()
        {
            byte[] image = Image(0x01, 0x00);
            Assert.Equal(Me7Eeprom95040Immo.Result.Refused, Me7Eeprom95P08Immo.TryDisable(image));
            Assert.Equal(0x31, image[0x002]);
            Assert.Equal(0x01, image[Me7Eeprom95040Immo.Status0]);
            Assert.Equal(0x00, image[Me7Eeprom95040Immo.Status1]);
            Assert.Equal(0x11, image[0x032]);

            byte[] skc = Image(0x01, 0x01);
            skc[0x032] = 0x02;
            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, Me7Eeprom95P08Immo.TryDisable(skc));
            Assert.Equal(0x31, skc[0x002]);
            Assert.Equal(0x02, skc[0x032]);

            Assert.Equal(Me7Eeprom95040Immo.Result.Refused, Me7Eeprom95P08Immo.TryDisable(new byte[512]));
            Assert.Equal(Me7Eeprom95040Immo.Result.AlreadyOff, Me7Eeprom95P08Immo.TryDisable(Image(0x02, 0x02)));
            Assert.Equal(Me7Eeprom95040Immo.Result.AlreadyOff, Me7Eeprom95P08Immo.TryDisable(Image(0x04, 0x02)));
            Assert.Equal(Me7Eeprom95040Immo.Result.AlreadyOn, Me7Eeprom95P08Immo.TryEnable(Image(0x01, 0x01)));
            Assert.Equal(Me7Eeprom95040Immo.Result.Refused, Me7Eeprom95P08Immo.TryEnable(Image(0x04, 0x04)));
        }

        [Fact]
        public void TryDisable_on_a_95160_leaves_the_second_half_and_the_login()
        {
            byte[] image = new byte[Me7Eeprom95P08Immo.LargeEepromSize];
            image[0x002] = 0x31;
            image[Me7Eeprom95040Immo.Status0] = 0x01;
            image[Me7Eeprom95040Immo.Status1] = 0x01;
            image[0x032] = 0x11;
            image[512] = 0x5A;
            image[0x410] = 0x3C;
            image[image.Length - 1] = 0x77;
            byte[] before = (byte[])image.Clone();

            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, Me7Eeprom95P08Immo.TryDisable(image));
            Assert.Equal(0x31, image[0x002]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, image[Me7Eeprom95040Immo.Status0]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, image[Me7Eeprom95040Immo.Status1]);
            Assert.Equal(0x11, image[0x032]);
            Assert.NotEqual(before[0x1E], image[0x1E]);
            Assert.NotEqual(before[0x2E], image[0x2E]);
            Assert.Equal(0x5A, image[512]);
            Assert.Equal(0x3C, image[0x410]);
            Assert.Equal(0x77, image[image.Length - 1]);
            for (int i = 512; i < image.Length; i++)
            {
                Assert.Equal(before[i], image[i]);
            }
        }

        [Fact]
        public void TryDisable_on_07K906032_sets_0x0C_and_0x1C_to_0x33()
        {
            byte[] image = new byte[Me7Eeprom95P08Immo.LargeEepromSize];
            image[0x002] = 0x30;
            image[0x012] = 0x00;
            image[Me7Eeprom95P08Immo.CmStatus0] = 0x30;
            image[Me7Eeprom95P08Immo.CmStatus1] = 0x00;
            image[0x022] = 0x00;
            Stamp(image, 0x142);

            Me7Eeprom95040Checksum.WritePageChecksum(image, 1);
            byte[] before = (byte[])image.Clone();

            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, Me7Eeprom95P08Immo.TryDisable(image));
            Assert.Equal(Me7Eeprom95P08Immo.CmOff, image[Me7Eeprom95P08Immo.CmStatus0]);
            Assert.Equal(Me7Eeprom95P08Immo.CmOff, image[Me7Eeprom95P08Immo.CmStatus1]);
            Assert.Equal(0x30, image[0x002]);
            Assert.Equal(0x00, image[0x012]);
            Assert.Equal(0x00, image[0x022]);
            Assert.Equal(
                Me7Eeprom95040Checksum.PageChecksumKind.Ok,
                Me7Eeprom95040Checksum.Validate(image).PageChecksumKinds[1]);
            Assert.Equal(Me7Eeprom95040Immo.Result.AlreadyOff, Me7Eeprom95P08Immo.TryDisable(image));
            for (int i = 0; i < before.Length; i++)
            {
                if (i == Me7Eeprom95P08Immo.CmStatus0 || i == Me7Eeprom95P08Immo.CmStatus1
                    || i == 0x1E || i == 0x1F)
                {
                    continue;
                }

                Assert.Equal(before[i], image[i]);
            }

            byte[] plain = (byte[])before.Clone();
            for (int i = 0; i < Part.Length; i++)
            {
                plain[0x142 + i] = 0;
            }

            Assert.Equal(Me7Eeprom95040Immo.Result.Refused, Me7Eeprom95P08Immo.TryDisable(plain));
            Assert.Equal(0x30, plain[Me7Eeprom95P08Immo.CmStatus0]);

            byte[] classic = (byte[])before.Clone();
            classic[0x012] = 0x01;
            classic[0x022] = 0x01;
            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, Me7Eeprom95P08Immo.TryDisable(classic));
            Assert.Equal(0x30, classic[0x002]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, classic[0x012]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, classic[0x022]);
            Assert.Equal(0x30, classic[Me7Eeprom95P08Immo.CmStatus0]);
        }

        [Fact]
        public void TryDisable_on_07K906032B_sets_the_status_pair()
        {
            byte[] image = BImage(0x30, 0x01, 0x01);
            Me7Eeprom95040Checksum.WritePageChecksum(image, 1);
            Me7Eeprom95040Checksum.WritePageChecksum(image, 2);
            byte[] before = (byte[])image.Clone();

            Assert.Equal(Me7Eeprom95040Immo.Result.Applied, Me7Eeprom95P08Immo.TryDisable(image));
            Assert.Equal(0x30, image[0x002]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, image[0x012]);
            Assert.Equal(Me7Eeprom95P08Immo.ImmoOff, image[0x022]);
            var validation = Me7Eeprom95040Checksum.Validate(image);
            Assert.Equal(Me7Eeprom95040Checksum.PageChecksumKind.Ok, validation.PageChecksumKinds[1]);
            Assert.Equal(Me7Eeprom95040Checksum.PageChecksumKind.Ok, validation.PageChecksumKinds[2]);
            Assert.True(Me7Eeprom95P08Immo.IsOff(image));
            Assert.Equal(Me7Eeprom95040Immo.Result.AlreadyOff, Me7Eeprom95P08Immo.TryDisable(image));
            for (int i = 0; i < before.Length; i++)
            {
                if (i == 0x012 || i == 0x022 || i == 0x1E || i == 0x1F || i == 0x2E || i == 0x2F)
                {
                    continue;
                }

                Assert.Equal(before[i], image[i]);
            }

            byte[] mirrored = BImage(0x30, 0x02, 0x02);
            byte[] mirroredBefore = (byte[])mirrored.Clone();
            Assert.Equal(Me7Eeprom95040Immo.Result.AlreadyOff, Me7Eeprom95P08Immo.TryDisable(mirrored));
            Assert.Equal(mirroredBefore, mirrored);

            byte[] unknown = BImage(0x30, 0x00, 0x01);
            Assert.Equal(Me7Eeprom95040Immo.Result.Refused, Me7Eeprom95P08Immo.TryDisable(unknown));
            Assert.Equal(0x30, unknown[0x002]);
            Assert.Equal(0x00, unknown[0x012]);
            Assert.Equal(0x01, unknown[0x022]);
        }

        private static byte[] BImage(byte early, byte later, byte login)
        {
            byte[] image = new byte[Me7Eeprom95P08Immo.LargeEepromSize];
            image[0x002] = early;
            image[0x012] = later;
            image[0x022] = login;
            Stamp(image, 0x1C2);
            return image;
        }

        private static readonly byte[] Part =
        {
            0x30, 0x37, 0x4B, 0x39, 0x30, 0x36, 0x30, 0x33, 0x32
        };

        private static void Stamp(byte[] image, int offset)
        {
            for (int i = 0; i < Part.Length; i++)
            {
                image[offset + i] = Part[i];
            }
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
