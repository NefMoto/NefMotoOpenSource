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

namespace Communication
{
    /// <summary>
    /// ME7 95040 EEPROM page checksum validation (512 B, 32 × 16 B pages).
    /// Algorithm from Bosch ME7 immo EEPROM layout; reference implementations:
    /// 360trev/ME7_95040sum (EEPROMsum.c), NefMoto forum ME7 EEPROM checksum guide.
    /// </summary>
    public static class Me7Eeprom95040Checksum
    {
        public const int EepromSize = 512;
        public const int PageSize = 16;
        public const int PageCount = 32;

        public enum PageChecksumKind
        {
            None,
            Ok,
            Bad,
            Exempt
        }

        private const ushort ChecksumPresentMask = 0x0001;
        private const ushort ChecksumBitMask = 0x0040;
        private const int ImageTablePrefixPages = 20;
        private const int Page20 = 20;
        private const int Page31 = 31;
        private const string Try95P08 = "Try --95P08 (1kB).";
        private const string Try95160 = "Try --95160 (2kB).";
        private const string Try16Bit = "Try --95080 (1kB) or --95160 (2kB).";

        /// <summary>
        /// Flags for a page-20 check when no flash table was found. Bit 6 is clear, so the
        /// formula does not subtract one. A stored word that matches counts as ok.
        /// </summary>
        private const ushort Page20MatchFlags = 0x0037;

        /// <summary>Page 0 byte 15 on the 95040 images in issue #138.</summary>
        public const byte Page0Signature = 0x5A;

        /// <summary>
        /// Pages 28 and 29 are scored by <see cref="Validate"/> when their descriptor has the
        /// checksum bit. <see cref="CorrectChecksums"/> never rewrites them, and the KWP shadow
        /// fill never copies them.
        /// </summary>
        public static readonly int[] ChecksumExemptPages = { 28, 29 };

        /// <summary>Per-page descriptor words from ME7 firmware EEPROM page table.</summary>
        private static readonly ushort[] PageDescriptors =
        {
            0xFF18, 0x0017, 0x0117, 0x0207, 0x0307, 0x0437, 0x0533, 0x06B7,
            0x06F7, 0x07B3, 0x07F3, 0x08B7, 0x08F7, 0x09B3, 0x09F3, 0x0AB3,
            0x0AF3, 0x0B32, 0x0B10, 0x0B10, 0x0B10, 0x0C37, 0x0D33, 0x0E33,
            0x0F33, 0x1033, 0x1133, 0x1233, 0x1235, 0x1235, 0x13B7, 0x13F7,
        };

        public sealed class ValidationResult
        {
            /// <summary>Pages whose descriptor has the checksum bit.</summary>
            public int PagesChecked { get; set; }

            /// <summary>Checked pages whose stored checksum does not match the formula.</summary>
            public int PagesInvalid { get; set; }

            /// <summary>True when every checked page is valid (and at least one was checked).</summary>
            public bool AllChecksumPagesValid
            {
                get { return PagesInvalid == 0 && PagesChecked > 0; }
            }

            /// <summary>One entry per page. Unchecked pages stay <see cref="PageChecksumKind.None"/>.</summary>
            public PageChecksumKind[] PageChecksumKinds { get; set; }

            /// <summary>User-facing summary for status log / prompts.</summary>
            public string FormatStatusMessage(bool warnOnly = false, string chip = "95040")
            {
                if (AllChecksumPagesValid)
                {
                    return "ME7 " + chip + " page checksums OK (" + PagesChecked + " data pages).";
                }

                string suffix = warnOnly ? "; writing anyway." : ".";
                return "Warning: ME7 " + chip + " page checksums failed (" + PagesInvalid + " bad / " + PagesChecked + " data pages checked)" + suffix;
            }
        }

        public static bool IsChecksumExemptPage(int pageNumber)
        {
            for (int i = 0; i < ChecksumExemptPages.Length; i++)
            {
                if (ChecksumExemptPages[i] == pageNumber)
                {
                    return true;
                }
            }

            return false;
        }

        public static ushort GetPageDescriptor(int pageNumber)
        {
            return PageDescriptors[pageNumber];
        }

        /// <summary>
        /// Descriptor used to score <paramref name="page"/>. An image table replaces the shipped
        /// list. With no table, page 20 uses <see cref="Page20MatchFlags"/> only when the stored
        /// word already matches that formula; a mismatch stays unchecked. On a 95160, page 31 is
        /// scored with bit 6 clear.
        /// </summary>
        public static ushort ActiveDescriptor(int page, byte[] data, int pageOffset, ushort[] imageTable)
        {
            if (HasImageTable(imageTable))
            {
                return imageTable[page];
            }

            if (page == Page20
                && data != null
                && pageOffset >= 0
                && data.Length >= pageOffset + PageSize)
            {
                ushort expected = CalculatePageChecksum(data, pageOffset, (ushort)page, Page20MatchFlags);
                ushort stored = StoredChecksum(data, pageOffset);
                if (stored == expected)
                {
                    return Page20MatchFlags;
                }

                return 0;
            }

            return ShippedDescriptor(page, data);
        }

        /// <summary>
        /// First 20 shipped descriptors, as little-endian words, locate the table. The 32 words
        /// at the first even hit are this image's table. Returns null when the prefix is absent
        /// or the 32 words do not fit.
        /// </summary>
        public static ushort[] TryCopyImageTable(byte[] flash)
        {
            int tableBytes = PageCount * 2;
            if (flash == null || flash.Length < tableBytes)
            {
                return null;
            }

            for (int at = 0; at + tableBytes <= flash.Length; at += 2)
            {
                if (!PrefixMatches(flash, at))
                {
                    continue;
                }

                var table = new ushort[PageCount];
                for (int page = 0; page < PageCount; page++)
                {
                    int offset = at + (page * 2);
                    table[page] = (ushort)(flash[offset] | (flash[offset + 1] << 8));
                }

                return table;
            }

            return null;
        }

        /// <summary>
        /// Status for a bootmode read longer than 512 bytes. A 95P08 or a 95160
        /// uses the 32-page sum. Null means the plain OK line still applies.
        /// </summary>
        public static string OversizedReadStatus(byte[] data, string deviceName, ushort[] imageTable = null)
        {
            if (data == null || deviceName == null)
            {
                return null;
            }

            string chip = MapChip(deviceName);
            if (chip != null)
            {
                return Validate(data, imageTable).FormatStatusMessage(chip: chip);
            }

            if (Validate(data).AllChecksumPagesValid)
            {
                return "EEPROM looks like a 95040; selected device is " + deviceName + ".";
            }

            if (data.Length > 15 && data[15] != Page0Signature)
            {
                return "EEPROM size is unverified; selected device is " + deviceName + ".";
            }

            return null;
        }

        /// <summary>
        /// Set when a 512-byte type-1 read on P6.3 fails every checksummed page.
        /// Null for any other pin, size, or a partial mismatch.
        /// </summary>
        public static string P63SizeAdvice(BootstrapInterface.BootmodeEepromSettings settings, ValidationResult result)
        {
            if (settings == null
                || result == null
                || settings.PortNumber != 6
                || settings.PinNumber != 3
                || settings.EepromType != BootstrapInterface.BootmodeEepromType.Type95040
                || settings.Size != EepromSize
                || result.PagesChecked == 0
                || result.PagesInvalid != result.PagesChecked)
            {
                return null;
            }

            return Try95P08;
        }

        /// <summary>
        /// Set when an Immo Off read does not match the named part. Every checked
        /// page failed means the address form is wrong. The only failure being page
        /// 31, and that page matching with bit 6 clear, means the part is a 95160.
        /// Null when the scored pages match the named part.
        /// </summary>
        public static string ImmoPartAdvice(string part, byte[] data)
        {
            if (part == null || data == null || data.Length < EepromSize)
            {
                return null;
            }

            ValidationResult result = Validate(data);
            if (result.PagesChecked == 0)
            {
                return null;
            }

            if (result.PagesInvalid == result.PagesChecked)
            {
                if (part == "95040" || part == "95P08")
                {
                    return Try16Bit;
                }

                if (part == "95080" || part == "95160")
                {
                    return Try95P08;
                }

                return null;
            }

            if (result.PagesInvalid != 1
                || result.PageChecksumKinds[Page31] != PageChecksumKind.Bad
                || !Page31MatchesCleared(data))
            {
                return null;
            }

            if (part == "95040" || part == "95P08" || part == "95080")
            {
                return Try95160;
            }

            return null;
        }

        /// <summary>
        /// Warning for a saved EEPROM read, or null when the named part's page
        /// checksums match. A single page-31 miss names a 95160. Some bad pages
        /// mean the image is damaged. Every page failing can be the wrong part
        /// or an image with no checksums.
        /// </summary>
        public static string ReadSuspectWarning(string part, byte[] data)
        {
            if (part == null || data == null || data.Length < EepromSize)
            {
                return null;
            }

            ValidationResult result = Validate(data);
            if (result.AllChecksumPagesValid || result.PagesChecked == 0)
            {
                return null;
            }

            string advice = ImmoPartAdvice(part, data);
            if (advice != null && result.PagesInvalid != result.PagesChecked)
            {
                return "EEPROM does not match " + part + ". " + advice;
            }

            if (ProbeWindowMatches(data))
            {
                if (Page31MatchesCleared(data))
                {
                    return "EEPROM does not match " + part + ". " + Try95160;
                }

                return "EEPROM does not match " + part + ". Blank pages in the first 512 bytes usually mean a longer part.";
            }

            string counts = result.PagesInvalid + " bad / " + result.PagesChecked + " checked";
            if (result.PagesInvalid < result.PagesChecked)
            {
                return "EEPROM page checksums failed (" + counts + "). The image is bad.";
            }

            string hint = advice == null ? "" : " " + advice;
            return "EEPROM page checksums failed (" + counts + "). The part may be wrong, or the image is bad." + hint;
        }

        private static string MapChip(string deviceName)
        {
            if (deviceName.StartsWith("95160"))
            {
                return "95160";
            }

            if (deviceName.StartsWith("95P08"))
            {
                return "95P08";
            }

            return null;
        }

        /// <summary>
        /// True when a 512-byte probe uses this address form. A full image skips
        /// blank pages and scores a 95160 page 31 with bit 6 clear. The probe is
        /// only 512 bytes, so those same pages are accepted here. An all-blank
        /// window does not match.
        /// </summary>
        public static bool ProbeWindowMatches(byte[] data)
        {
            ValidationResult result = Validate(data);
            if (result.AllChecksumPagesValid)
            {
                return true;
            }

            if (data == null || data.Length < EepromSize || result.PagesChecked == 0)
            {
                return false;
            }

            bool matched = false;
            for (int page = 0; page < PageCount; page++)
            {
                PageChecksumKind kind = result.PageChecksumKinds[page];
                if (kind == PageChecksumKind.Ok)
                {
                    matched = true;
                    continue;
                }

                if (kind != PageChecksumKind.Bad)
                {
                    continue;
                }

                int pageOffset = page * PageSize;
                if (IsBlankPage(data, pageOffset))
                {
                    continue;
                }

                if (page == Page31 && Page31MatchesCleared(data))
                {
                    matched = true;
                    continue;
                }

                return false;
            }

            return matched;
        }

        public static ValidationResult Validate(byte[] data, ushort[] imageTable = null)
        {
            var result = new ValidationResult();
            result.PageChecksumKinds = new PageChecksumKind[PageCount];

            if (data == null || data.Length < EepromSize)
            {
                return result;
            }

            for (int page = 0; page < PageCount; page++)
            {
                int pageOffset = page * PageSize;
                if (SkipBlankPage(data, pageOffset, imageTable))
                {
                    continue;
                }

                ushort descriptor = ActiveDescriptor(page, data, pageOffset, imageTable);
                if ((descriptor & ChecksumPresentMask) == 0)
                {
                    continue;
                }

                ushort expected = CalculatePageChecksum(data, pageOffset, (ushort)page, descriptor);
                ushort stored = StoredChecksum(data, pageOffset);
                result.PagesChecked++;
                if (stored != expected)
                {
                    result.PagesInvalid++;
                    result.PageChecksumKinds[page] = PageChecksumKind.Bad;
                }
                else
                {
                    result.PageChecksumKinds[page] = PageChecksumKind.Ok;
                }
            }

            return result;
        }

        public static ushort CalculatePageChecksum(byte[] data, int pageOffset, ushort pageNumber, ushort descriptor)
        {
            ushort sum = 0;
            for (int i = 0; i <= 13; i++)
            {
                sum += (ushort)data[pageOffset + i];
            }

            sum += pageNumber;

            if ((descriptor & ChecksumBitMask) != 0)
            {
                sum -= 1;
            }

            return unchecked((ushort)(-sum));
        }

        /// <summary>
        /// Writes the Bosch checksum for one page. Pages 28-29 and pages with no checksum bit are left unchanged.
        /// On an image longer than 512 bytes, a blank page is left unchanged. On a 95160, page 31 is written with bit 6 clear.
        /// </summary>
        public static void WritePageChecksum(byte[] data, int page)
        {
            if (data == null || page < 0 || page >= PageCount || IsChecksumExemptPage(page))
            {
                return;
            }

            if (data.Length < EepromSize)
            {
                return;
            }

            int pageOffset = page * PageSize;
            if (SkipBlankPage(data, pageOffset, null))
            {
                return;
            }

            ushort descriptor = ShippedDescriptor(page, data);

            if ((descriptor & ChecksumPresentMask) == 0)
            {
                return;
            }

            ushort expected = CalculatePageChecksum(data, pageOffset, (ushort)page, descriptor);
            data[pageOffset + 14] = (byte)(expected & 0xFF);
            data[pageOffset + 15] = (byte)(expected >> 8);
        }

        public static void WriteImmoPageChecksums(byte[] image)
        {
            WritePageChecksum(image, Me7Eeprom95040Fields.PageOf(nameof(Me7Eeprom95040Fields.Image.Immo0)));
            WritePageChecksum(image, Me7Eeprom95040Fields.PageOf(nameof(Me7Eeprom95040Fields.Image.Immo1)));
        }

        /// <summary>
        /// Writes Bosch page checksums for checksummed pages in place.
        /// Pages 28-29 are never modified. With no image table, page 20 is not written.
        /// On an image longer than 512 bytes and no table, a blank page is left unchanged.
        /// On a 95160, page 31 is written with bit 6 clear. Returns how many pages were updated.
        /// </summary>
        public static int CorrectChecksums(byte[] data, ushort[] imageTable = null)
        {
            int pagesUpdated = 0;

            if (data == null || data.Length < EepromSize)
            {
                return 0;
            }

            for (int page = 0; page < PageCount; page++)
            {
                if (IsChecksumExemptPage(page))
                {
                    continue;
                }

                int pageOffset = page * PageSize;
                if (SkipBlankPage(data, pageOffset, imageTable))
                {
                    continue;
                }

                ushort descriptor = ActiveDescriptor(page, data, pageOffset, imageTable);
                if ((descriptor & ChecksumPresentMask) == 0)
                {
                    continue;
                }

                ushort expected = CalculatePageChecksum(data, pageOffset, (ushort)page, descriptor);
                ushort stored = StoredChecksum(data, pageOffset);
                if (stored == expected)
                {
                    continue;
                }

                data[pageOffset + 14] = (byte)(expected & 0xFF);
                data[pageOffset + 15] = (byte)(expected >> 8);
                pagesUpdated++;
            }

            return pagesUpdated;
        }

        private static ushort ShippedDescriptor(int page, byte[] data)
        {
            ushort descriptor = PageDescriptors[page];
            if (page == Page31 && Is95160(data))
            {
                descriptor = (ushort)(descriptor & ~ChecksumBitMask);
            }

            return descriptor;
        }

        private static bool SkipBlankPage(byte[] data, int pageOffset, ushort[] imageTable)
        {
            return !HasImageTable(imageTable) && IsLongImage(data) && IsBlankPage(data, pageOffset);
        }

        private static bool HasImageTable(ushort[] imageTable)
        {
            return imageTable != null && imageTable.Length == PageCount;
        }

        private static bool IsLongImage(byte[] data)
        {
            return data != null && data.Length > EepromSize;
        }

        private static bool Is95160(byte[] data)
        {
            return data != null && data.Length >= 2048;
        }

        private static bool Page31MatchesCleared(byte[] data)
        {
            int pageOffset = Page31 * PageSize;
            if (data == null || data.Length < pageOffset + PageSize)
            {
                return false;
            }

            ushort cleared = (ushort)(PageDescriptors[Page31] & ~ChecksumBitMask);
            return StoredChecksum(data, pageOffset) == CalculatePageChecksum(data, pageOffset, (ushort)Page31, cleared);
        }

        private static ushort StoredChecksum(byte[] data, int pageOffset)
        {
            return (ushort)(data[pageOffset + 14] | (data[pageOffset + 15] << 8));
        }

        private static bool IsBlankPage(byte[] data, int pageOffset)
        {
            if (data == null || pageOffset < 0 || data.Length < pageOffset + PageSize)
            {
                return false;
            }

            for (int i = 0; i < PageSize; i++)
            {
                if (data[pageOffset + i] != 0xFF)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool PrefixMatches(byte[] flash, int at)
        {
            for (int page = 0; page < ImageTablePrefixPages; page++)
            {
                int offset = at + (page * 2);
                ushort word = (ushort)(flash[offset] | (flash[offset + 1] << 8));
                if (word != PageDescriptors[page])
                {
                    return false;
                }
            }

            return true;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
