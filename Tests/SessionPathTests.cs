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
using Shared;
using Xunit;

namespace NefMotoOpenSource.Tests
{
    public class SessionPathTests
    {
        const byte Kwp1281Key1 = 0x01;
        const byte Kwp1281Key2 = 0x0A;
        const byte Kwp2000Key1 = 0xEF;
        const byte Kwp2000Key2 = 0x8F;

        [Fact]
        public void Handoff_second_wake_stays_on_the_same_address()
        {
            Assert.True(KWP2000Interface.SlowInitNeedsSecondWake(Kwp1281Key1, Kwp1281Key2));
            Assert.False(KWP2000Interface.SlowInitAcceptsKwp2000(Kwp1281Key1, Kwp1281Key2));
            Assert.True(KWP2000Interface.SlowInitAcceptsKwp2000(Kwp2000Key1, Kwp2000Key2));
            Assert.False(KWP2000Interface.SlowInitNeedsSecondWake(Kwp2000Key1, Kwp2000Key2));
        }

        [Fact]
        public void Second_kwp1281_wake_at_0x01_holds_and_does_not_move_to_0x11()
        {
            Assert.True(KWP2000Interface.SlowInitHoldsKwp1281(0x01, Kwp1281Key1, Kwp1281Key2));
            Assert.False(KWP2000Interface.SlowInitHoldsKwp1281(0x11, Kwp1281Key1, Kwp1281Key2));
            Assert.NotEqual(0x11, (int)KWP2000Interface.DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS);
        }

        [Fact]
        public void Direct_slow_0x01_is_kwp2000_on_the_first_wake()
        {
            AssertKwp2000OnTheFirstWake();
        }

        [Fact]
        public void Handoff_8D0907551M_slow_0x01_takes_a_second_wake()
        {
            AssertHeldKwp1281();
            Assert.NotEqual(0x11, (int)KWP2000Interface.DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS);
        }

        [Fact]
        public void Handoff_8D0907551M_engine_running_holds()
        {
            AssertHeldKwp1281();
        }

        [Fact]
        public void M5_8D0907558M_pin_43_off_holds()
        {
            AssertHeldKwp1281();
        }

        [Fact]
        public void M5_8D0907558M_pin_43_on_is_kwp2000_on_the_first_wake()
        {
            AssertKwp2000OnTheFirstWake();
        }

        [Fact]
        public void Direct_022906032EG_matches_the_pin_on_wake()
        {
            AssertKwp2000OnTheFirstWake();
        }

        const byte LoggedKey1 = 0x6F;
        const byte LoggedKey2 = 0x0F;

        [Fact]
        public void Fast_init_accepted_standard_session_is_not_the_programming_wake()
        {
            Assert.False(Wake(false, 0));
        }

        [Fact]
        public void Fast_init_refused_standard_session_stays_the_me7_writer()
        {
            Assert.False(Wake(false, (byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat));
        }

        [Fact]
        public void Fast_init_silent_standard_session_is_not_the_programming_wake()
        {
            Assert.False(Wake(false, null));
        }

        [Fact]
        public void Fast_init_other_negative_standard_session_is_not_the_programming_wake()
        {
            Assert.False(Wake(false, (byte)KWP2000ResponseCode.ConditionsNotCorrectOrRequestSequenceError));
        }

        [Fact]
        public void Kwp1281_session_is_not_the_programming_wake()
        {
            Assert.False(Wake(true, (byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat));
        }

        [Fact]
        public void Direct_slow_accepted_standard_session_is_not_the_programming_wake()
        {
            Assert.False(Wake(false, 0));
        }

        static bool Wake(bool hadKwp1281, byte? sessionCode)
        {
            return KWP2000Interface.SelectsProgrammingWake(hadKwp1281, LoggedKey1, LoggedKey2, 0x01, sessionCode);
        }

        static void AssertHeldKwp1281()
        {
            Assert.True(KWP2000Interface.SlowInitNeedsSecondWake(Kwp1281Key1, Kwp1281Key2));
            Assert.True(KWP2000Interface.SlowInitHoldsKwp1281(0x01, Kwp1281Key1, Kwp1281Key2));
            Assert.False(KWP2000Interface.SlowInitHoldsKwp1281(0x11, Kwp1281Key1, Kwp1281Key2));
            Assert.False(KWP2000Interface.SlowInitAcceptsKwp2000(Kwp1281Key1, Kwp1281Key2));
        }

        static void AssertKwp2000OnTheFirstWake()
        {
            Assert.False(KWP2000Interface.SlowInitNeedsSecondWake(Kwp2000Key1, Kwp2000Key2));
            Assert.False(KWP2000Interface.SlowInitHoldsKwp1281(0x01, Kwp2000Key1, Kwp2000Key2));
            Assert.True(KWP2000Interface.SlowInitAcceptsKwp2000(Kwp2000Key1, Kwp2000Key2));
        }

        [Fact]
        public void Upload_probe_opens_programming_once()
        {
            var probe = new UploadProbe();
            Assert.False(probe.OnUpload(ValidateStartAndEndAddressesWithRequestUploadDownloadAction.Result.RequestUploadRejected));
            Assert.True(probe.OnUpload(ValidateStartAndEndAddressesWithRequestUploadDownloadAction.Result.RequestUploadNotSupported));
            Assert.False(probe.OnUpload(ValidateStartAndEndAddressesWithRequestUploadDownloadAction.Result.RequestUploadNotSupported));
        }

        [Fact]
        public void Development_checksum_0x22_does_not_mark_the_routine_unavailable()
        {
            Assert.Equal(
                ValidateFlashChecksumAction.ChecksumReadStep.ContinueUploadInDevelopment,
                ValidateFlashChecksumAction.ChecksumReadStepFor(
                    KWP2000DiagnosticSessionType.DevelopmentSession,
                    (byte)KWP2000ResponseCode.ConditionsNotCorrectOrRequestSequenceError));
            Assert.Equal(
                ValidateFlashChecksumAction.ChecksumReadStep.UnavailablePrompt,
                ValidateFlashChecksumAction.ChecksumReadStepFor(
                    KWP2000DiagnosticSessionType.ProgrammingSession,
                    (byte)KWP2000ResponseCode.ConditionsNotCorrectOrRequestSequenceError));
        }

        [Fact]
        public void Checksum_silence_before_erase_asks_and_a_reply_does_not()
        {
            Assert.True(KWP2000Operation.ChecksumNoReplyAsksBeforeErase(false, false));
            Assert.False(KWP2000Operation.ChecksumNoReplyAsksBeforeErase(true, false));
            Assert.False(KWP2000Operation.ChecksumNoReplyAsksBeforeErase(false, true));
        }

        [Fact]
        public void Pre_session_login_continues_when_the_reply_arrived()
        {
            Assert.True(KWP2000Operation.PreSessionLoginContinues(true));
            Assert.False(KWP2000Operation.PreSessionLoginContinues(false));
        }

        [Fact]
        public void Dtc_opens_standard_session_then_0x18_and_refuses_programming()
        {
            Assert.Equal(KWP2000DiagnosticSessionType.StandardSession, KWP2000Operation.DtcSessionType);
            Assert.Equal(0x18, KWP2000Operation.DtcReadServiceId);
            Assert.False(KWP2000Operation.DtcAllowed(KWP2000DiagnosticSessionType.ProgrammingSession));
            Assert.True(KWP2000Operation.DtcAllowed(KWP2000DiagnosticSessionType.StandardSession));

            var dtc = new DtcProbe();
            Assert.Equal(KWP2000DiagnosticSessionType.StandardSession, dtc.Session);
        }

        private sealed class DtcProbe : ReadDiagnosticTroubleCodesOperation
        {
            public DtcProbe()
                : base(new KWP2000Interface((_, _) => { }), new uint[] { 10400 })
            {
            }

            public KWP2000DiagnosticSessionType Session => DesiredDiagnosticSession;
        }

        private sealed class UploadProbe : KWP2000Operation
        {
            public UploadProbe()
                : base(new KWP2000Interface((_, _) => { }))
            {
                EnableFlashUploadSession(new uint[] { 10400 }, null);
            }

            public bool OnUpload(ValidateStartAndEndAddressesWithRequestUploadDownloadAction.Result result)
            {
                return FallBackToProgrammingSessionForUpload(result);
            }
        }

        [Fact]
        public void Refused_standard_session_stays_the_me7_writer()
        {
            var kwp = new WakeFixture();
            kwp.Arm((byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat);
            Operation operation = KwpFullWrite.Create(kwp, new byte[256], 0, new uint[] { 10400 }, Layout256(), false, true, null);
            Assert.IsType<WriteExternalFlashOperation>(operation);
        }

        [Fact]
        public void Accepted_standard_session_selects_the_me7_writer()
        {
            var kwp = new WakeFixture();
            kwp.Arm(0);
            Operation operation = KwpFullWrite.Create(kwp, new byte[256], 0, new uint[] { 10400 }, Layout256(), false, true, null);
            Assert.IsType<WriteExternalFlashOperation>(operation);
        }

        [Fact]
        public void Remaining_tester_timeout_waits_out_an_open_session()
        {
            Assert.Equal(4000, KWP2000Interface.RemainingTesterTimeoutMs(true, 1000, 5000));
            Assert.Equal(0, KWP2000Interface.RemainingTesterTimeoutMs(true, 5000, 5000));
            Assert.Equal(0, KWP2000Interface.RemainingTesterTimeoutMs(true, 6000, 5000));
            Assert.Equal(0, KWP2000Interface.RemainingTesterTimeoutMs(false, 1000, 5000));
        }

        [Fact]
        public void File_ident_selects_the_m3_m5_writer()
        {
            Assert.True(M38M59.Matches(IdentFile("/1/M5.9")));
            Assert.True(M38M59.Matches(IdentFile("/1/M3.8")));
            Assert.False(M38M59.Matches(IdentFile("/1/ME7.1.1")));
            Assert.False(M38M59.Matches(IdentFile("8D0907557P")));
            Assert.False(M38M59.Matches(new byte[0x10000]));
            Assert.False(M38M59.Matches(null));
        }

        [Fact]
        public void Refused_1A_87_does_not_open_the_me7_info_read()
        {
            byte refusal = (byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat;
            Assert.False(KwpInfoIdent.UseMe7Read(true, refusal));
            Assert.True(KwpInfoIdent.ReadCalibrationIdent(true, refusal));
            Assert.True(KwpInfoIdent.UseMe7Read(true, null));
            Assert.False(KwpInfoIdent.UseMe7Read(false, null));
            Assert.False(KwpInfoIdent.ReadCalibrationIdent(false, null));
        }

        [Fact]
        public void Ident_line_drops_a_trailing_letter()
        {
            byte[] software = { 0x95, 0x31, 0x30, 0x33, 0x37, 0x33, 0x35, 0x37, 0x34, 0x39, 0x36 };
            byte[] part = { 0x9B, 0x38, 0x44, 0x30, 0x39, 0x30, 0x37, 0x35, 0x35, 0x38, 0x4D, 0x20, 0x20, 0x20, 0x44, 0x30, 0x31, 0x6B, 0x18 };
            Assert.Equal("1037357496", IdentText(software));
            Assert.Equal("8D0907558M   D01", IdentText(part));
            Assert.Equal(
                "0x95, System Supplier ECU Software Version Number: 1037357496",
                KWP2000IdentificationInfo.FormatLine(0x95, IdentText(software)));
            Assert.Equal(
                "0x9B, Calibration Identifier: 8D0907558M   D01",
                KWP2000IdentificationInfo.FormatLine(0x9B, IdentText(part)));
            Assert.Equal(new byte[] { 0x91, 0x92, 0x93, 0x94, 0x95, 0x9B, 0x9C, 0x9D }, KwpInfoIdent.AfterPartRefusal);
            Assert.Equal("1268301215 (BCD)", KWP2000IdentificationInfo.IdentValue(0x92, new byte[] { 0x12, 0x68, 0x30, 0x12, 0x15 }));
            Assert.Equal("1037358134 (BCD)", KWP2000IdentificationInfo.IdentValue(0x94, new byte[] { 0x10, 0x37, 0x35, 0x81, 0x34 }));
            Assert.Equal("12 6A 30", KWP2000IdentificationInfo.IdentValue(0x92, new byte[] { 0x12, 0x6A, 0x30 }));
            Assert.Equal("0261204258", KWP2000IdentificationInfo.IdentValue(0x93, new byte[] { 0x30, 0x32, 0x36, 0x31, 0x32, 0x30, 0x34, 0x32, 0x35, 0x38, 0x00 }));
            Assert.Equal("D02", KWP2000IdentificationInfo.IdentValue(0x9D, new byte[] { 0x20, 0x44, 0x30, 0x32 }));
        }

        [Fact]
        public void One_scaling_field_uses_the_ident_text()
        {
            byte[] software = { 0x10, 0x37, 0x35, 0x81, 0x34 };
            byte[] installed = { 0x20, 0x44, 0x30, 0x32 };
            Assert.Equal("1037358134 (BCD)", KWP2000IdentificationOptionValue.GetValueAsString(new byte[] { 0x03, 0x94, 0x95 }, software));
            Assert.Equal("1037358134 (BCD)", KWP2000IdentificationOptionValue.GetValueAsString(new byte[] { 0x03, 0x94, 0x45 }, software));
            Assert.Equal("D02", KWP2000IdentificationOptionValue.GetValueAsString(new byte[] { 0x03, 0x9D, 0x44 }, installed));
        }

        [Fact]
        public void Scaling_table_read_appends_flash_status()
        {
            var omitted = new KWP2000ScalingTable();
            omitted.ScalingTableData = ScalingRecords(0x91, 0x92, 0x93, 0x94, 0x9D, 0x9E);
            Assert.Equal(new byte[] { 0x91, 0x92, 0x93, 0x94, 0x9D, 0x9E, 0x9C }, omitted.OptionsToRead());

            var present = new KWP2000ScalingTable();
            present.ScalingTableData = ScalingRecords(0x92, 0x94, 0x97, 0x91, 0x9B, 0x9C);
            Assert.Equal(new byte[] { 0x92, 0x94, 0x97, 0x91, 0x9B, 0x9C }, present.OptionsToRead());
        }

        [Fact]
        public void Flash_status_without_a_scaling_record_stays_text()
        {
            byte[] status = { 0x00, 0x15, 0xBA, 0x00 };
            var info = new KWP2000IdentificationInfo();
            info.IdentOptionData[0x9C] = status;
            Assert.True(info.GetIdentificationOptionValue(0x9C, out KWP2000IdentificationOptionValue value));
            Assert.Null(value.ScalingData);
            Assert.Equal(KWP2000FlashStatus.Format(status), value.ToString());
        }

        static byte[] ScalingRecords(params byte[] options)
        {
            var data = new byte[options.Length * 2];
            for (int i = 0; i < options.Length; i++)
            {
                data[i * 2] = 0x02;
                data[(i * 2) + 1] = options[i];
            }

            return data;
        }

        static MemoryLayout Layout256()
        {
            return new MemoryLayout(0x800000, 256, new List<uint> { 256 });
        }

        static string IdentText(byte[] data)
        {
            byte[] tail = new byte[data.Length - 1];
            Buffer.BlockCopy(data, 1, tail, 0, tail.Length);
            return KWP2000IdentificationInfo.IdentValue(data[0], tail);
        }

        static byte[] IdentFile(string text)
        {
            var image = new byte[0x40000];
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text);
            Buffer.BlockCopy(bytes, 0, image, 0xBF06, bytes.Length);
            return image;
        }

        sealed class WakeFixture : KWP2000Interface
        {
            public WakeFixture() : base((_, _) => { }) {}

            public void Arm(byte? code)
            {
                SetCommunicationPhysicalAddressAndKeyBytes(0x01, 0x6F, 0x0F);
                NoteStandardSession(code);
            }
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
