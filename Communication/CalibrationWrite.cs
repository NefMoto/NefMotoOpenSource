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

using Shared;

namespace Communication
{
    // Programs 0x0000-0xBFFF on a KWP2000 programming session. The KWP1281 read stays at 9600.
    public class CalibrationWriteAction : KWP2000Action
    {
        public CalibrationWriteAction(KWP2000Interface commInterface, byte[] image, string liveIdent, uint selectedBaud)
            : base(commInterface)
        {
            mImage = image;
            mLiveIdent = liveIdent;
            mSelectedBaud = selectedBaud;
        }

        public string ResultText { get; private set; }
        public Action<float> Progress { get; set; }

        public override bool Start()
        {
            if (!base.Start())
            {
                return false;
            }

            string prepared = FirstWakeFlashCodec.PrepareCalibration(mImage, out mBlock);
            if (mBlock == null)
            {
                return Refuse(prepared);
            }

            if (!FirstWakeFlashCodec.IdentMatches(mBlock, mLiveIdent))
            {
                return Refuse("Calibration ident does not match the ECU. Nothing was erased.");
            }

            mSessionBaud = FirstWakeFlashCodec.ProgrammingBaud(mSelectedBaud);
            DisplayStatusMessage("Calibration write uses the programming session at " + mSessionBaud + ". It does not write at 9600.", StatusMessageType.USER);
            DisplayStatusMessage(prepared, StatusMessageType.USER);

            if (KWP2000CommInterface.IsHeldKWP1281Session)
            {
                byte key1;
                byte key2;
                bool woke = KWP2000CommInterface.SendSlowInit(
                    KWP2000Interface.DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS,
                    KWP2000Interface.SlowInitDataBits.Eight,
                    KWP2000Interface.SlowInitParity.None,
                    out key1,
                    out key2,
                    (uint)KWP2000BaudRates.BAUD_10400,
                    false);
                if (!woke || (key1 != 0x6F) || (key2 != KWP2000Interface.KWP_2000_PROTOCOL_KEY_BYTE_2))
                {
                    return Refuse("Programming wake at 0x11 did not answer KWP2000. Nothing was erased.");
                }

                KWP2000CommInterface.LeaveHeldKWP1281();
            }

            SendSession();
            return true;
        }

        protected override bool MessageHandler(KWP2000Interface commInterface, KWP2000Message message)
        {
            if (base.MessageHandler(commInterface, message))
            {
                return true;
            }

            byte responseCode;
            bool negative = KWP2000Interface.IsNegativeResponseToRequest(mService, message, out responseCode);
            bool positive = KWP2000Interface.IsPositiveResponseToRequest(mService, message);
            if (!negative && !positive)
            {
                return false;
            }

            if (negative && IsBusy(responseCode))
            {
                return true;
            }

            switch (mStep)
            {
                case Step.Session:
                    return OnSession(message, negative, responseCode);
                case Step.Seed:
                    if (negative || !positive)
                    {
                        return Fail("Security seed was refused. Nothing was erased.");
                    }

                    return SendKey(message);
                case Step.Key:
                    if (!positive)
                    {
                        return Fail("Security key was refused. Nothing was erased.");
                    }

                    SendSession();
                    return true;
                case Step.Erase:
                    if (negative)
                    {
                        return Fail("Erase was refused (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    mStep = Step.EraseWait;
                    mService = (byte)KWP2000ServiceID.RequestRoutineResultsByLocalIdentifier;
                    Track(KWP2000MessageHelpers.SendRequestEraseFlashResultMessage(KWP2000CommInterface));
                    return true;
                case Step.EraseWait:
                    if (negative)
                    {
                        return Fail("Erase did not finish (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    DisplayStatusMessage("Erase of 0x0000-0xBFFF complete.", StatusMessageType.USER);
                    mPayload = FirstWakeFlashCodec.Compress(mBlock);
                    FirstWakeFlashCodec.ApplyTransferCipher(mPayload);
                    mChecksum = (ushort)(FirstWakeFlashCodec.Checksum32(mBlock) & 0xFFFF);
                    mOffset = 0;
                    mStep = Step.Download;
                    mService = (byte)KWP2000ServiceID.RequestDownload;
                    Track(KWP2000MessageHelpers.SendRequestDownloadMessage(KWP2000CommInterface, 0x600000, (uint)mBlock.Length, FirstWakeFlashCodec.TransferFormat));
                    return true;
                case Step.Download:
                    if (negative || (message.mData == null) || (message.mData.Length < 1) || (message.mData[0] <= 1))
                    {
                        return Fail("Download was refused (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    mChunk = (byte)(message.mData[0] - 1);
                    mStep = Step.Transfer;
                    SendChunk();
                    return true;
                case Step.Transfer:
                    if (negative)
                    {
                        return Fail("Transfer was refused (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    mOffset += mSent;
                    if (mOffset >= mPayload.Length)
                    {
                        mStep = Step.Exit;
                        mService = (byte)KWP2000ServiceID.RequestTransferExit;
                        SendMessage(mService);
                        return true;
                    }

                    SendChunk();
                    return true;
                case Step.Exit:
                    if (negative)
                    {
                        return Fail("Transfer exit was refused (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    mStep = Step.Checksum;
                    mService = (byte)KWP2000ServiceID.StartRoutineByLocalIdentifier;
                    Track(KWP2000MessageHelpers.SendValidateFlashChecksumMessage(KWP2000CommInterface, 0, (uint)mBlock.Length - 1, mChecksum));
                    return true;
                case Step.Checksum:
                    if (negative)
                    {
                        return Fail("Checksum request was refused (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    mStep = Step.ChecksumWait;
                    mService = (byte)KWP2000ServiceID.RequestRoutineResultsByLocalIdentifier;
                    Track(KWP2000MessageHelpers.SendRequestValidateFlashChecksumResultMessage(KWP2000CommInterface));
                    return true;
                case Step.ChecksumWait:
                    if (negative)
                    {
                        return Fail("Checksum did not match (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + ").");
                    }

                    ResultText = "Calibration write succeeded. 49152 bytes, 0x0000-0xBFFF.";
                    DisplayStatusMessage(ResultText, StatusMessageType.USER);
                    ActionCompleted(true);
                    return true;
                default:
                    return false;
            }
        }

        private void SendSession()
        {
            byte speed = FirstWakeFlashCodec.SessionSpeeds(mSessionBaud)[0];
            mStep = Step.Session;
            mService = (byte)KWP2000ServiceID.StartDiagnosticSession;
            SendMessage(mService, 0, new byte[] { FirstWakeFlashCodec.SessionType, speed });
            DisplayStatusMessage("Programming session 0x85 at " + mSessionBaud + ".", StatusMessageType.USER);
        }

        private bool OnSession(KWP2000Message message, bool negative, byte responseCode)
        {
            if (negative && (responseCode == (byte)KWP2000ResponseCode.RequiredTimeDelayNotExpired))
            {
                return Fail("Security access is locked. Leave ignition on and try again. Nothing was erased.");
            }

            if (negative && (responseCode == (byte)KWP2000ResponseCode.SecurityAccessDenied_SecurityAccessRequested))
            {
                mStep = Step.Seed;
                mService = (byte)KWP2000ServiceID.SecurityAccess;
                SendMessage(mService, new byte[] { 0x01 });
                return true;
            }

            if (negative)
            {
                return Fail("Programming session was refused (" + KWP2000CommInterface.GetResponseCodeString(responseCode) + "). Nothing was erased.");
            }

            uint baud = mSessionBaud;
            if ((message.mData != null) && (message.mData.Length >= 2))
            {
                baud = StartDiagnosticSessionAction.CalculateBaudRateFromByte(message.mData[1]);
            }

            if (baud == (uint)KWP2000BaudRates.BAUD_9600)
            {
                return Fail("Programming session answered 9600. The write stops before erase.");
            }

            KWP2000CommInterface.DiagnosticSessionBaudRate = baud;
            mSessionBaud = baud;
            mStep = Step.Erase;
            mService = (byte)KWP2000ServiceID.StartRoutineByLocalIdentifier;
            DisplayStatusMessage("Erasing 0x0000-0xBFFF.", StatusMessageType.USER);
            SendMessage(mService, FirstWakeFlashCodec.EraseRequest(0, (uint)mBlock.Length - 1));
            return true;
        }

        private bool SendKey(KWP2000Message message)
        {
            if ((message.mData == null) || (message.mData.Length < 5))
            {
                return Fail("Security seed was too short. Nothing was erased.");
            }

            uint seed = ((uint)message.mData[1] << 24) | ((uint)message.mData[2] << 16) | ((uint)message.mData[3] << 8) | message.mData[4];
            uint key = FirstWakeFlashCodec.Key(seed, FirstWakeFlashCodec.FirstWakeFlashPolynomial);
            mStep = Step.Key;
            mService = (byte)KWP2000ServiceID.SecurityAccess;
            SendMessage(mService, new byte[] { (byte)(message.mData[0] + 1), (byte)(key >> 24), (byte)(key >> 16), (byte)(key >> 8), (byte)key });
            return true;
        }

        private void Track(KWP2000Message message)
        {
            AttachResponsesFinishedHandler(message);
        }

        private void SendChunk()
        {
            int remain = mPayload.Length - mOffset;
            mSent = (remain > mChunk) ? mChunk : remain;
            var chunk = new byte[mSent];
            Buffer.BlockCopy(mPayload, mOffset, chunk, 0, mSent);
            if (Progress != null)
            {
                Progress((mPayload.Length == 0) ? 100f : (mOffset * 100f) / mPayload.Length);
            }

            mService = (byte)KWP2000ServiceID.TransferData;
            SendMessage(mService, chunk);
        }

        private static bool IsBusy(byte responseCode)
        {
            return (responseCode == (byte)KWP2000ResponseCode.RequestCorrectlyReceived_ResponsePending)
                || (responseCode == (byte)KWP2000ResponseCode.RoutineNotCompleteOrServiceInProgress);
        }

        private bool Refuse(string text)
        {
            ResultText = text;
            DisplayStatusMessage(text, StatusMessageType.USER);
            return false;
        }

        private bool Fail(string text)
        {
            ResultText = text;
            DisplayStatusMessage(text, StatusMessageType.USER);
            ActionCompleted(false);
            return true;
        }

        private enum Step
        {
            Session,
            Seed,
            Key,
            Erase,
            EraseWait,
            Download,
            Transfer,
            Exit,
            Checksum,
            ChecksumWait
        }

        private readonly byte[] mImage;
        private readonly string mLiveIdent;
        private readonly uint mSelectedBaud;
        private byte[] mBlock;
        private byte[] mPayload;
        private uint mSessionBaud;
        private ushort mChecksum;
        private int mOffset;
        private int mSent;
        private byte mChunk;
        private byte mService;
        private Step mStep;
    }

    public class CalibrationWriteOperation : KWP2000SequencialOperation
    {
        public CalibrationWriteOperation(KWP2000Interface commInterface, byte[] image, string liveIdent, uint selectedBaud)
            : base(commInterface)
        {
            mWrite = new CalibrationWriteAction(commInterface, image, liveIdent, selectedBaud);
            mWrite.Progress = OnUpdatePercentComplete;
            mActionArray = new KWP2000Action[] { mWrite };
        }

        public string ResultText
        {
            get { return mWrite.ResultText; }
        }

        private readonly CalibrationWriteAction mWrite;
    }
}

// vi: set sw=4 ts=8 expandtab:
