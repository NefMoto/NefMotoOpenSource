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

Contact by Email: tony@nefariousmotorsports.com
*/

//#define LOG_RECEIVED_DATA
//#define LOG_RECEIVED_MESSAGE_DATA
//#define LOG_SENT_MESSAGE_DATA
//#define LOG_KWP2000_PERFORMANCE
//#define DEBUG_ECHO
#define CHECK_CABLE_IN_DUMB_MODE
//#define SEND_START_COMM_AFTER_SLOW_INIT //EDC15 gets angry when you send a start communication message after doing a double slow init to start a KWP2000 session

using Shared;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Xml.Serialization;

[assembly: InternalsVisibleTo("NefMotoOpenSource.Tests")]

namespace Communication
{
    public class TimingParameters : ICloneable
    {
        public long P1ECUInterByteTimeMaxMs;
        public long P2ECUResponseTimeMinMs;
        public long P2ECUResponseTimeMaxMs;
        public long P3TesterResponseTimeMinMs;
        public long P3TesterResponseTimeMaxMs;
        public long P4TesterInterByteTimeMinMs;

        public TimingParameters()
        {
            P1ECUInterByteTimeMaxMs = KWP2000Interface.P1_DEFAULT_ECU_INTERBYTE_MAX_TIME;
            P2ECUResponseTimeMinMs = KWP2000Interface.P2_DEFAULT_ECU_RESPONSE_MIN_TIME;
            //changed this to 1000 because if we negotiate fast timings, then don't cleanly disconnect, we would time out on reconnecting
            P2ECUResponseTimeMaxMs = KWP2000SettingsDefaults.P2DefaultECUResponseMaxTimeMs;//max time from timings, or longer if response pending
            P3TesterResponseTimeMinMs = KWP2000Interface.P3_DEFAULT_TESTER_RESPONSE_MIN_TIME;
            P3TesterResponseTimeMaxMs = KWP2000Interface.P3_DEFAULT_TESTER_RESPONSE_MAX_TIME;
            P4TesterInterByteTimeMinMs = KWP2000Interface.P4_DEFAULT_TESTER_INTERBYTE_MIN_TIME;
        }

        public void EnforceTimingIntervalRequirements()
        {
            /*
            Requirements checked by the ecu when setting timing values:
            P2 min >= P2 min limit
            *P2 max >= P2 min
            P2 max <= P2 max limit
            *P2 max - 12 > P2 min
            P3 min >= P3 min limit
            *P3 max >= P3 min
            P3 max <= P3 max limit
            *P3 max - 12 > P3 min
            P4 min >= P4 min limit
            P4 min <= P4 max limit
            */

            //requirements of the KWP2000 protocol
            // ASSERT Pi_MIN < Pi_MAX
            // ASSERT P3_MIN > P4_MIN
            // ASSERT P2_MIN > P1_MAX if end of message is detected by timed out according to ISO14230-2
            // ASSERT P2_MIN > P4_MAX if end of message is detected by timed out according to ISO14230-2
            // ASSERT P3_MIN > P2_MAX if functional addressing or data segmentation is used according to ISO14239-2
            // ASSERT P2_BUSY_MIN = P2_MIN
            // ASSERT P3_BUSY_MAX = P3_MAX

            P2ECUResponseTimeMaxMs = Math.Max(P2ECUResponseTimeMaxMs, P2ECUResponseTimeMinMs + 13);//I think the + 13 is how the ME7 ECU does it
            P3TesterResponseTimeMinMs = Math.Max(P3TesterResponseTimeMinMs, P4TesterInterByteTimeMinMs);
            //P3TesterResponseTimeMinMs = Math.Max(P3TesterResponseTimeMinMs, P2ECUResponseTimeMaxMs);//This should be enabled according spec (if functional addressing or data segmentation is used)
            P3TesterResponseTimeMaxMs = Math.Max(P3TesterResponseTimeMaxMs, P3TesterResponseTimeMinMs + 13);//I think the + 13 is how the ME7 ECU does it
        }

        public override string ToString()
        {
            return "P1Max: " + P1ECUInterByteTimeMaxMs + "ms P2Min: " + P2ECUResponseTimeMinMs + "ms P2Max: " + P2ECUResponseTimeMaxMs + "ms P3Min: " + P3TesterResponseTimeMinMs + "ms P3Max: " + P3TesterResponseTimeMaxMs + "ms P4Min: " + P4TesterInterByteTimeMinMs + "ms";
        }

        public override bool Equals(object obj)
        {
            if (obj is TimingParameters)
            {
                TimingParameters otherParams = (TimingParameters)obj;

                return (P1ECUInterByteTimeMaxMs == otherParams.P1ECUInterByteTimeMaxMs)
                        && (P2ECUResponseTimeMinMs == otherParams.P2ECUResponseTimeMinMs)
                        && (P2ECUResponseTimeMaxMs == otherParams.P2ECUResponseTimeMaxMs)
                        && (P3TesterResponseTimeMinMs == otherParams.P3TesterResponseTimeMinMs)
                        && (P3TesterResponseTimeMaxMs == otherParams.P3TesterResponseTimeMaxMs)
                        && (P4TesterInterByteTimeMinMs == otherParams.P4TesterInterByteTimeMinMs);
            }

            return base.Equals(obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + P1ECUInterByteTimeMaxMs.GetHashCode();
                hash = hash * 31 + P2ECUResponseTimeMinMs.GetHashCode();
                hash = hash * 31 + P2ECUResponseTimeMaxMs.GetHashCode();
                hash = hash * 31 + P3TesterResponseTimeMinMs.GetHashCode();
                hash = hash * 31 + P3TesterResponseTimeMaxMs.GetHashCode();
                hash = hash * 31 + P4TesterInterByteTimeMinMs.GetHashCode();
                return hash;
            }
        }

        public object Clone()
        {
            TimingParameters clonedParams = new TimingParameters();
            clonedParams.P1ECUInterByteTimeMaxMs = P1ECUInterByteTimeMaxMs;
            clonedParams.P2ECUResponseTimeMinMs = P2ECUResponseTimeMinMs;
            clonedParams.P2ECUResponseTimeMaxMs = P2ECUResponseTimeMaxMs;
            clonedParams.P3TesterResponseTimeMinMs = P3TesterResponseTimeMinMs;
            clonedParams.P3TesterResponseTimeMaxMs = P3TesterResponseTimeMaxMs;
            clonedParams.P4TesterInterByteTimeMinMs = P4TesterInterByteTimeMinMs;
            return clonedParams;
        }
    };

    public class KWP2000Interface : CommunicationInterface
    {
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////
        //PUBLIC TYPES
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////

        public enum TimingParameterMode
        {
            Default,//timing params are defaults read from ECU
            Current,//timing params are current read from ECU
            Limits,//timing params are limits read from ECU
            Unknown//timing params are not connected to the ECU
        }

        public const byte TESTER_ADDRESS = 0xF1;

        public const byte DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS = 0x01;//typical user connect address for slow init (KWP1281-first path)
        public const byte DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS = 0x11;//user-typed slow address. Connect_SlowInit does not switch to it
        //The ECU compares all 8 bits of the 5-baud address and ignores parity, so bit 7 must be 0: send 8N1, not 7O1 (0x11 would go out as 0x91)

        public const byte DEFAULT_ECU_FASTINIT_KWP2000_PHYSICAL_ADDRESS = 0x01;//KWP2000 physical address when using fast init
        //physical targets tried in order, one per connection attempt. The image filter compares a RAM byte, not an immediate address
        private static readonly byte[] FASTINIT_KWP2000_PHYSICAL_TARGETS = { 0x10, 0x01, 0x11 };
        public const byte DEFUALT_ECU_FASTINIT_KWP2000_FUNCTIONAL_ADDRESS_EXTERNAL_FLASH = 0xFE;
        public const byte DEFUALT_ECU_FASTINIT_KWP2000_FUNCTIONAL_ADDRESS_EXTERNAL_RAM = 0x02;
        public const byte DEFUALT_ECU_FASTINIT_KWP2000_FUNCTIONAL_ADDRESS_INTERNAL_ROM = 0x10;

        //KWP_1281_KB2_0x0A * 128 + KWP_1281_KB1_0x01 = 1281
        protected internal const byte KWP_1281_PROTOCOL_KEY_BYTE_1 = 0x01;//seven data bits, odd parity
        protected internal const byte KWP_1281_PROTOCOL_KEY_BYTE_2 = 0x0A;//seven data bits, odd parity

        public const byte KWP_2000_PROTOCOL_KEY_BYTE_2 = 0x0F;//seven data bits, odd parity

        public const byte DEFAULT_KEY_BYTE_1 = 0x6B;
        public const byte DEFAULT_KEY_BYTE_2 = KWP_2000_PROTOCOL_KEY_BYTE_2;

        public const uint MAX_MESSAGE_DATA_SIZE_WITHOUT_LENGTH_BYTE = 0x3F;//including service id
        public const uint MAX_MESSAGE_DATA_SIZE_WITH_LENGTH_BYTE = 0xFF;//including service id

        // ASSERT Pi_MIN < Pi_MAX
        // ASSERT P3_MIN > P2_MAX
        // ASSERT P3_MIN > P4_MIN
        // ASSERT P2_MIN > P4_MAX
        // ASSERT P2_MIN > P1_MAX
        // ASSERT P2_BUSY_MIN = P2_MIN
        // ASSERT P3_BUSY_MAX = P3_MAX

        //these defaults are set based on defaults in ECU, may be the same as the spec though
        public const long P1_DEFAULT_ECU_INTERBYTE_MIN_TIME = 0;
        public const long P1_DEFAULT_ECU_INTERBYTE_MAX_TIME = 20;
        public const long P2_DEFAULT_ECU_RESPONSE_MIN_TIME = 25;
        public const long P2_DEFAULT_ECU_RESPONSE_MAX_TIME = 50;
        public const long P3_DEFAULT_TESTER_RESPONSE_MIN_TIME = 55;
        public const long P3_DEFAULT_TESTER_RESPONSE_MAX_TIME = 5000;
        public const long P4_DEFAULT_TESTER_INTERBYTE_MIN_TIME = 5;
        public const long P4_DEFAULT_TESTER_INTERBYTE_MAX_TIME = 20;

        public enum MessageErrorCode
        {
            MessageOK = 0,
            InvalidChecksum,
            NotEnoughData,
            RequestedTooMuchData,
            MessageContainsNoData,
            UnknownError
        };

        public event MessageChangedDelegate ReceivedMessageEvent;

        ///////////////////////////////////////////////////////////////////////////////////////////////////////////
        //PUBLIC METHODS
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////

        internal readonly KWP1281Read HeldKWP1281Read;

        public KWP2000Interface(DisplayStatusMessageDelegate displayStatusMessage)
            : base(displayStatusMessage)
        {
            HeldKWP1281Read = new KWP1281Read(this);
            mReceiveBuffer = new byte[RECEIVE_BUFFER_SIZE];
            mMessagesPendingSend = new Queue<KWP2000Message>();

            mP1ECUResponseInterByteTimeOut = new Stopwatch();
            mP2ECUResponseTimeOut = new Stopwatch();
            mP3TesterRequestTimeOut = new Stopwatch();
            mDisconnectTimeOut = new Stopwatch();
        }

        public override Protocol CurrentProtocol
        {
            get
            {
                return CommunicationInterface.Protocol.KWP2000;
            }
        }

        public TimingParameterMode CurrentTimingParameterMode
        {
            get { return _CurrentTimingParameterMode; }
            set { _CurrentTimingParameterMode = value; }
        }
        private TimingParameterMode _CurrentTimingParameterMode = TimingParameterMode.Unknown;

        public TimingParameters CurrentTimingParameters
        {
            get
            {
                if (mCurrentTimingParameters == null)
                {
                    CurrentTimingParameterMode = TimingParameterMode.Unknown;
                    mCurrentTimingParameters = new TimingParameters();
                }

                return (TimingParameters)mCurrentTimingParameters.Clone();
            }
            set
            {
                if ((mCurrentTimingParameters == null) || !mCurrentTimingParameters.Equals(value))
                {
                    long oldP2 = mP2ECUResponseMaxTimeCurrent;

                    if (mCurrentTimingParameters != null)
                    {
                        oldP2 = mCurrentTimingParameters.P2ECUResponseTimeMaxMs;
                    }

                    mCurrentTimingParameters = value;

                    if (((mP2ECUResponseMaxTimeCurrent == P2_DEFAULT_ECU_RESPONSE_MAX_TIME) || (oldP2 == mP2ECUResponseMaxTimeCurrent))
                        && (oldP2 != mCurrentTimingParameters.P2ECUResponseTimeMaxMs))
                    {
                        mP2ECUResponseMaxTimeCurrent = mCurrentTimingParameters.P2ECUResponseTimeMaxMs;
                    }

                    OnPropertyChanged(new PropertyChangedEventArgs("CurrentTimingParameters"));

                    if (mCurrentTimingParameters.Equals(mDefaultTimingParameters))
                    {
                        DisplayStatusMessage("Set timing parameters to defaults.", StatusMessageType.LOG);
                    }
                    else
                    {
                        DisplayStatusMessage("Set timing parameters to new values.", StatusMessageType.LOG);
                    }
                }
            }
        }
        private TimingParameters mCurrentTimingParameters;
        private long mP2ECUResponseMaxTimeCurrent = P2_DEFAULT_ECU_RESPONSE_MAX_TIME;//max time from timings, or longer if response pending

        [DefaultValue(KWP2000SettingsDefaults.P4TesterInterByteTimeMinMsWhenConnecting)]
        public long P4TesterInterByteTimeMinMsWhenConnecting
        {
            get
            {
                return mP4TesterInterByteTimeMinMsWhenConnecting;
            }
            set
            {
                if (mP4TesterInterByteTimeMinMsWhenConnecting != value)
                {
                    mP4TesterInterByteTimeMinMsWhenConnecting = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("P4TesterInterByteTimeMinMsWhenConnecting"));
                }
            }
        }
        private long mP4TesterInterByteTimeMinMsWhenConnecting = KWP2000SettingsDefaults.P4TesterInterByteTimeMinMsWhenConnecting;

        public TimingParameters DefaultTimingParameters
        {
            get
            {
                if (mDefaultTimingParameters == null)
                {
                    mDefaultTimingParameters = new TimingParameters();
                }

                return (TimingParameters)mDefaultTimingParameters.Clone();
            }
            set
            {
                if ((mDefaultTimingParameters == null) || !mDefaultTimingParameters.Equals(value))
                {
                    mDefaultTimingParameters = value;

                    OnPropertyChanged(new PropertyChangedEventArgs(nameof(DefaultTimingParameters)));
                }
            }
        }
        private TimingParameters mDefaultTimingParameters;

        public void SetTimingParametersToDefaults()
        {
            DisplayStatusMessage("Setting communication timings to defaults.", StatusMessageType.LOG);

            CurrentTimingParameters = DefaultTimingParameters;

            CurrentTimingParameterMode = TimingParameterMode.Unknown;
        }

        //Tested connection addresses with fast init
        //functional 0x33 NO
        //functional 0x10 NO (configured by internal rom handler)
        //functional 0xFE YES (configured by external flash handler)
        //functional 0x02 UNTESTED (configured by external RAM handler)
        //physical 0x11 is in FASTINIT_KWP2000_PHYSICAL_TARGETS. Some images set the physical RAM byte to 0x11 when the low word of RAM 0xE048 matches an image constant
        //The filter compares that RAM byte. No scanned image compares an immediate address. Some images want physical 0x10 (issue #123)

        // Fast init uses this address only. The physical scan that starts at 0x10 is skipped.
        public bool FastInitUseConnectAddressOnly { get; set; }

        public bool ConnectToECUSlowInit(byte connectAddress)
        {
            return ConnectToECU(KWP2000AddressMode.None, connectAddress, KWP2000ConnectionMethod.SlowInit);
        }

        public bool ConnectToECUFastInit(KWP2000AddressMode addressMode, byte connectAddress)
        {
            return ConnectToECU(addressMode, connectAddress, KWP2000ConnectionMethod.FastInit);
        }

        protected bool ConnectToECU(KWP2000AddressMode addressMode, byte connectAddress, KWP2000ConnectionMethod connectionType)
        {
            bool success = false;

            if (ConnectionStatus == ConnectionStatusType.CommunicationTerminated)
            {
                mConnectAddressMode = addressMode;
                mConnectAddress = connectAddress;
                mConnectionType = connectionType;
                mNumConnectionAttemptsRemaining = NumConnectionAttempts;

                //the address we use shouldn't matter
                SetCommunicationPhysicalAddressAndKeyBytes(mConnectAddress, DEFAULT_KEY_BYTE_1, DEFAULT_KEY_BYTE_2);

                ClearMessageBuffers();
                KillSendReceiveThread();

                if (OpenCommunicationDevice(SelectedDeviceInfo))
                {
                    bool setupSuccess = true;
                    setupSuccess &= mCommunicationDevice.SetDataCharacteristics(DataBits.Bits8, StopBits.Bits1, Parity.None);
                    setupSuccess &= mCommunicationDevice.SetFlowControl(FlowControl.None);
                    // SetLatency is USB-specific (FTDI feature), optional for other devices like CH340
                    mCommunicationDevice.SetLatency(2);//2 ms is min, this is the max time before data must be sent from the device to the PC even if not a full block
                    // mCommunicationDevice.SetInTransferSize(64 * ((MAX_MESSAGE_SIZE / 64) + 1) * 10); // USB device-specific: 64 bytes min, multiple of 64, incl. header overhead
                    setupSuccess &= mCommunicationDevice.SetTimeouts(FTDIDeviceReadTimeOutMs, FTDIDeviceWriteTimeOutMs);
                    setupSuccess &= mCommunicationDevice.SetDTR(true);//enable receive for self powered devices
                    setupSuccess &= mCommunicationDevice.SetRTS(false);//set low to tell device we are ready to send
                    setupSuccess &= mCommunicationDevice.SetBreak(false);//set to high idle state
                    // SetBitMode is FTDI-specific (bit-bang mode), optional for other devices like CH340
                    mCommunicationDevice.SetBitMode(0xFF, BitMode.Reset); // Don't fail if not supported
                    setupSuccess &= mCommunicationDevice.SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);
                    setupSuccess &= mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);

                    if (setupSuccess)
                    {
                        if (!ShouldVerifyDumbMode)
                        {
                            success = true;
                        }
                        else
                        {
                            byte[] dumbTestMessage = { 0xF0 };//don't use something that could be confused for 0x55 sync byte, incase that will confuse ECUs
                            uint numBytesWritten = 0;
                            success = mCommunicationDevice.Write(dumbTestMessage, dumbTestMessage.Length, ref numBytesWritten, 1) && (numBytesWritten == dumbTestMessage.Length);

                            if (success)
                            {
                                byte[] dumbTestMessageEcho = new byte[dumbTestMessage.Length];
                                uint numEchoBytesRead = 0;
                                success = mCommunicationDevice.Read(dumbTestMessageEcho, (uint)dumbTestMessageEcho.Length, ref numEchoBytesRead, 2) && (numEchoBytesRead == dumbTestMessageEcho.Length);

                                //get rid of all data just in case
                                mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);

                                if (success && (numEchoBytesRead == dumbTestMessageEcho.Length))
                                {
                                    success = true;

                                    for (int x = 0; (x < dumbTestMessage.Length) && (x < dumbTestMessageEcho.Length); x++)
                                    {
                                        if (dumbTestMessage[x] != dumbTestMessageEcho[x])
                                        {
                                            DisplayStatusMessage("Failed to read test echo from " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device. Make sure the cable is in dumb mode and connected to the OBD port.", StatusMessageType.USER);
                                            success = false;
                                            break;
                                        }
                                    }
                                }
                                else
                                {
                                    DisplayStatusMessage("Failed to read test echo from " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device.", StatusMessageType.USER);
                                }
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to write test echo to " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device.", StatusMessageType.USER);
                            }

                            if (success)
                            {
                                DisplayStatusMessage("Validated " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device is in dumb mode.", StatusMessageType.USER);
                            }
                        }
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to setup " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device.", StatusMessageType.USER);
                    }
                }
                else
                {
                    DisplayStatusMessage("Could not open " + (SelectedDeviceInfo?.Type.ToString() ?? "communication") + " device.", StatusMessageType.USER);
                }
            }

            if (success)
            {
                StartSendReceiveThread(SendReceiveThread);
            }

            return success;
        }

        public void DisconnectFromECU()
        {
            if (ConnectionStatus == ConnectionStatusType.Connected)
            {
                if (IsHeldKWP1281Session)
                {
                    ConnectionStatus = ConnectionStatusType.Disconnected;
                    return;
                }

                ConnectionStatus = ConnectionStatusType.DisconnectionPending;
                SendMessage((byte)KWP2000ServiceID.StopCommunication);

                if (!mDisconnectTimeOut.IsRunning)
                {
                    mDisconnectTimeOut.Reset();
                    mDisconnectTimeOut.Start();
                }
            }
        }

        public uint DiagnosticSessionBaudRate
        {
            get
            {
                return mDiagnosticSessionBaudRate;
            }
            set
            {
                if (value == (uint)KWP2000BaudRates.BAUD_UNSPECIFIED)
                {
                    value = DEFAULT_COMMUNICATION_BAUD_RATE;
                }
                lock (mCommunicationDevice)
                {
                    if (IsCommunicationDeviceOpen())
                    {
                        if (!mCommunicationDevice.SetBaudRate(value))
                        {
                            DisplayStatusMessage("SetBaudRate(" + value + ") was rejected.", StatusMessageType.USER);
                        }
                    }
                }
                mDiagnosticSessionBaudRate = value;
                OnPropertyChanged(new PropertyChangedEventArgs("DiagnosticSessionBaudRate"));
            }
        }
        private uint mDiagnosticSessionBaudRate = (uint)KWP2000BaudRates.BAUD_UNSPECIFIED;

        [DefaultValue(KWP2000SettingsDefaults.ShouldVerifyDumbMode)]
        public bool ShouldVerifyDumbMode
        {
            get
            {
                return mShouldVerifyDumbMode;
            }
            set
            {
                if (mShouldVerifyDumbMode != value)
                {
                    mShouldVerifyDumbMode = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("ShouldVerifyDumbMode"));
                }
            }
        }
        private bool mShouldVerifyDumbMode = KWP2000SettingsDefaults.ShouldVerifyDumbMode;

        [DefaultValue(KWP2000SettingsDefaults.EnableSlowInitTimingLog)]
        public bool EnableSlowInitTimingLog
        {
            get
            {
                return mEnableSlowInitTimingLog;
            }
            set
            {
                if (mEnableSlowInitTimingLog != value)
                {
                    mEnableSlowInitTimingLog = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("EnableSlowInitTimingLog"));
                }
            }
        }
        private bool mEnableSlowInitTimingLog = KWP2000SettingsDefaults.EnableSlowInitTimingLog;

        [DefaultValue(KWP2000SettingsDefaults.NumConnectionAttempts)]
        public uint NumConnectionAttempts
        {
            get
            {
                return _NumConnectionAttempts;
            }
            set
            {
                if (_NumConnectionAttempts != value)
                {
                    _NumConnectionAttempts = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("NumConnectionAttempts"));
                }
            }
        }
        private uint _NumConnectionAttempts = KWP2000SettingsDefaults.NumConnectionAttempts;

        [DefaultValue(KWP2000SettingsDefaults.TimeBetweenSlowInitForKWP2000MS)]
        public long TimeBetweenSlowInitForKWP2000MS
        {
            get
            {
                return _TimeBetweenSlowInitForKWP2000MS;
            }
            set
            {
                if (_TimeBetweenSlowInitForKWP2000MS != value)
                {
                    _TimeBetweenSlowInitForKWP2000MS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("TimeBetweenSlowInitForKWP2000MS"));
                }
            }
        }
        private long _TimeBetweenSlowInitForKWP2000MS = KWP2000SettingsDefaults.TimeBetweenSlowInitForKWP2000MS;

        [DefaultValue(KWP2000SettingsDefaults.TimeAfterSlowInitBeforeStartCommMessageMS)]
        public long TimeAfterSlowInitBeforeStartCommMessageMS
        {
            get
            {
                return _TimeAfterSlowInitBeforeStartCommMessageMS;
            }
            set
            {
                if (_TimeAfterSlowInitBeforeStartCommMessageMS != value)
                {
                    _TimeAfterSlowInitBeforeStartCommMessageMS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("TimeAfterSlowInitBeforeStartCommMessageMS"));
                }
            }
        }
        private long _TimeAfterSlowInitBeforeStartCommMessageMS = KWP2000SettingsDefaults.TimeAfterSlowInitBeforeStartCommMessageMS;

        [DefaultValue(KWP2000SettingsDefaults.SlowInitFiveBaudBitTimeOffsetMS)]
        public double SlowInitFiveBaudBitTimeOffsetMS
        {
            get
            {
                return _SlowInitFiveBaudBitTimeOffsetMS;
            }
            set
            {
                if (_SlowInitFiveBaudBitTimeOffsetMS != value)
                {
                    _SlowInitFiveBaudBitTimeOffsetMS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("SlowInitFiveBaudBitTimeOffsetMS"));
                }
            }
        }
        private double _SlowInitFiveBaudBitTimeOffsetMS = KWP2000SettingsDefaults.SlowInitFiveBaudBitTimeOffsetMS;

        [DefaultValue(KWP2000SettingsDefaults.FastInitLowHighTimeOffsetMS)]
        public double FastInitLowHighTimeOffsetMS
        {
            get
            {
                return _FastInitLowHighTimeOffsetMS;
            }
            set
            {
                if (_FastInitLowHighTimeOffsetMS != value)
                {
                    _FastInitLowHighTimeOffsetMS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("FastInitLowHighTimeOffsetMS"));
                }
            }
        }
        private double _FastInitLowHighTimeOffsetMS = KWP2000SettingsDefaults.FastInitLowHighTimeOffsetMS;

        //TODO: get rid of all these send message variations
        public KWP2000Message SendMessage(byte serviceID)
        {
            return SendMessage(serviceID, null);
        }

        public KWP2000Message SendMessage(byte serviceID, uint maxNumRetries)
        {
            return SendMessage(serviceID, maxNumRetries, null);
        }

        public KWP2000Message SendMessage(byte serviceID, uint maxNumRetries, byte[] data)
        {
            var message = new KWP2000Message(KWP2000AddressMode.Physical, TESTER_ADDRESS, CommunicationAddress, serviceID, maxNumRetries, data);

            SendMessage(message);

            return message;
        }

        public KWP2000Message SendMessage(byte serviceID, byte[] data)
        {
            var message = new KWP2000Message(KWP2000AddressMode.Physical, TESTER_ADDRESS, CommunicationAddress, serviceID, data);

            SendMessage(message);

            return message;
        }

        public KWP2000Message SendMessage(KWP2000Message message)
        {
            if (message != null)
            {
                lock (mMessagesPendingSend)
                {
                    mMessagesPendingSend.Enqueue(message);
                }
            }

            return message;
        }

        public static byte GetPositiveResponseForRequest(byte request)
        {
            Debug.Assert(IsServiceIDRequest(request), "request is not a request service id");

            return (byte)(request | 0x40);
        }

        public static bool IsServiceIDRequest(byte serviceID)
        {
            return (serviceID & 0x40) == 0;
        }

        public static bool IsServiceIDResponse(byte serviceID)
        {
            return (serviceID & 0x40) != 0;
        }

        public static bool IsPositiveResponseToRequest(byte requestServiceID, KWP2000Message response)
        {
            Debug.Assert(IsServiceIDRequest(requestServiceID));
            Debug.Assert(IsServiceIDResponse(response.mServiceID));

            return (requestServiceID | 0x40) == response.mServiceID;
        }

        public static bool IsNegativeResponseToRequest(byte requestServiceID, KWP2000Message response)
        {
            byte responseCode;
            return IsNegativeResponseToRequest(requestServiceID, response, out responseCode);
        }

        public static bool IsNegativeResponseToRequest(byte requestServiceID, KWP2000Message response, out byte responseCode)
        {
            Debug.Assert(IsServiceIDRequest(requestServiceID));
            Debug.Assert(IsServiceIDResponse(response.mServiceID));

            bool result = false;
            responseCode = 0;

            if ((response.mServiceID == (byte)KWP2000ServiceID.NegativeResponse) && (response.mData != null) && (response.DataLength > 0))
            {
                result = (requestServiceID == response.mData[0]);

                if (response.DataLength > 1)
                {
                    responseCode = response.mData[1];
                }
            }

            return result;
        }

        public static bool IsResponseToRequest(byte requestServiceID, KWP2000Message response)
        {
            return IsPositiveResponseToRequest(requestServiceID, response) || IsNegativeResponseToRequest(requestServiceID, response);
        }

        public static bool DoesRequestResponseUseDataSegmentation(byte serviceID)
        {
            //TODO: need to handle all messages that use data segmentation

            if (serviceID == (byte)KWP2000ServiceID.ReadDiagnosticTroubleCodesByStatus)
            {
                return true;
            }

            return false;
        }

        [Flags]
        public enum KeyByte1 : byte
        {
            LengthInFormatByteSupported = 0x01,
            AdditionalLengthByteSupported = 0x02,
            OneByteHeaderSupported = 0x04,
            TargetSourceAddressInHeaderSupported = 0x08,
            ExtendedTimingParameterSet = 0x10,
            NormalTimingParameterSet = 0x20,
            UnusedAlwaysOne = 0x40,
            OddParityBit = 0x80//only used when key byte comes from slow init I believe
        }

        internal static bool KeyByteHasOddParity(byte keyByte)
        {
            int setBits = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                if ((keyByte & (1 << bit)) != 0)
                {
                    setBits++;
                }
            }

            return (setBits % 2) != 0;
        }

        internal static byte KeyByteWithOddParity(byte keyByte)
        {
            if (KeyByteHasOddParity(keyByte))
            {
                return keyByte;
            }

            return (byte)(keyByte ^ (byte)KeyByte2.OddParityBit);
        }

        // A 10400 frame of the KWP1281 pair is still 9600, even when the parity bit landed.
        internal static bool SlowInitListenBaudIs9600(uint baud, byte rawKey1, byte rawKey2)
        {
            if (baud != (uint)KWP2000BaudRates.BAUD_10400)
            {
                return false;
            }

            if (((rawKey1 & 0x7F) == KWP_1281_PROTOCOL_KEY_BYTE_1) && ((rawKey2 & 0x7F) == KWP_1281_PROTOCOL_KEY_BYTE_2))
            {
                return true;
            }

            return !KeyByteHasOddParity(rawKey2);
        }

        protected static bool IsKeyByte1ValidKWP2000(byte keyByte1, bool validateParity)
        {
            if (validateParity && !KeyByteHasOddParity(keyByte1))
            {
                return false;
            }

            //always one bit must be one
            if ((keyByte1 & (byte)KeyByte1.UnusedAlwaysOne) == 0)
            {
                return false;
            }

            //only one of the two timing modes can be used, but we allow no timing mode to be set for EDC15
            if ((keyByte1 & (byte)(KeyByte1.NormalTimingParameterSet & KeyByte1.ExtendedTimingParameterSet)) != 0)
            {
                return false;
            }

            //must support address in header or one byte header
            if (((keyByte1 & (byte)KeyByte1.TargetSourceAddressInHeaderSupported) | (keyByte1 & (byte)KeyByte1.OneByteHeaderSupported)) == 0)
            {
                return false;
            }

            return true;
        }

        [Flags]
        public enum KeyByte2 : byte
        {
            OddParityBit = 0x80
        }

        protected static bool IsKeyByte2ValidKWP2000(byte keyByte2, bool validateParity)
        {
            return !validateParity || KeyByteHasOddParity(keyByte2);
        }

        public bool IsLengthInfoInFormatByteSupported()
        {
            return (CommunicationKeyByte1 & (byte)KeyByte1.LengthInFormatByteSupported) != 0;
        }

        public bool IsAdditionalLengthByteSupported()
        {
            return (CommunicationKeyByte1 & (byte)KeyByte1.AdditionalLengthByteSupported) != 0;
        }

        public bool IsOneByteHeaderSupported()
        {
            return (CommunicationKeyByte1 & (byte)KeyByte1.OneByteHeaderSupported) != 0;
        }

        // First-wake flash frames are physical 3-byte headers even when the key byte allows a 1-byte header.
        internal bool FirstWakeFlashUseThreeByteHeader { get; set; }

        public bool IsTargetSourceAddressInHeaderSupported()
        {
            return (CommunicationKeyByte1 & (byte)KeyByte1.TargetSourceAddressInHeaderSupported) != 0;
        }

        //todo: respect this setting
        public bool IsExtendedTimingParameterSet()
        {
            bool extendedSet = (CommunicationKeyByte1 & (byte)KeyByte1.ExtendedTimingParameterSet) != 0;

            Debug.Assert(extendedSet != IsNormalTimingParameterSet());

            return extendedSet;
        }

        //todo: respect this setting (code currently only supports this setting)
        public bool IsNormalTimingParameterSet()
        {
            bool normalSet = (CommunicationKeyByte1 & (byte)KeyByte1.NormalTimingParameterSet) != 0;

            Debug.Assert(normalSet != IsExtendedTimingParameterSet());

            if (!normalSet)
            {
                //if normal and extended are both false, then we are normal. EDC15 key bytes have no timing set
                normalSet = (CommunicationKeyByte1 & (byte)(KeyByte1.NormalTimingParameterSet | KeyByte1.ExtendedTimingParameterSet)) == 0;
            }

            return normalSet;
        }

        ///////////////////////////////////////////////////////////////////////////////////////////////////////////
        //PROTECTED TYPES
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////

        protected const uint MAX_CONNECTION_TIMING_OFFSET = 4;
        protected const uint DEFAULT_COMMUNICATION_BAUD_RATE = 10400;

        protected const uint MAX_MESSAGE_SIZE = MAX_MESSAGE_DATA_SIZE_WITH_LENGTH_BYTE + 5;
        protected const uint RECEIVE_BUFFER_SIZE = MAX_MESSAGE_SIZE * 20;
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////
        //PROTECTED MEMBERS
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////

        protected KWP2000AddressMode        mConnectAddressMode = KWP2000AddressMode.Physical;
        protected KWP2000ConnectionMethod    mConnectionType = KWP2000ConnectionMethod.SlowInit;

        public bool IsSlowInitConnection
        {
            get { return mConnectionType == KWP2000ConnectionMethod.SlowInit; }
        }

        private bool KeepsTesterPresent()
        {
            return !IsFirstWakeKWP2000() && !IsHeldKWP1281Session;
        }

        // Programming wake only when this connect refused one standard session with 7F 10 12.
        public bool IsFirstWakeKWP2000()
        {
            return SelectsProgrammingWake(Kwp1281ConnectInfo != null, CommunicationKeyByte1, CommunicationKeyByte2, CommunicationAddress, mStandardSessionCode);
        }

        // sessionCode is null when 10 81 got no reply, 0 when it was accepted, otherwise the negative response code.
        public static bool SelectsProgrammingWake(bool hadKwp1281, byte keyByte1, byte keyByte2, byte address, byte? sessionCode)
        {
            return !hadKwp1281
                && (keyByte1 == 0x6F)
                && (keyByte2 == KWP_2000_PROTOCOL_KEY_BYTE_2)
                && ((address == DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS)
                    || (address == DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS))
                && (sessionCode == (byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat);
        }

        // 7F 10 12 to the one 10 81 is the OTP choice.
        bool OtpStandardSessionReply(byte service, byte responseCode)
        {
            if ((service != (byte)KWP2000ServiceID.StartDiagnosticSession)
                || !SelectsProgrammingWake(Kwp1281ConnectInfo != null, CommunicationKeyByte1, CommunicationKeyByte2, CommunicationAddress, responseCode))
            {
                return false;
            }

            lock (mMessagesPendingSend)
            {
                if (mMessagesPendingSend.Count == 0)
                {
                    return false;
                }

                KWP2000Message request = mMessagesPendingSend.Peek();
                return (request.mServiceID == (byte)KWP2000ServiceID.StartDiagnosticSession)
                    && (request.mData != null)
                    && (request.mData.Length >= 1)
                    && (request.mData[0] == (byte)KWP2000DiagnosticSessionType.StandardSession);
            }
        }

        internal void NoteStandardSession(byte? sessionCode)
        {
            mStandardSessionCode = sessionCode;
            mStandardSessionProbed = true;
        }

        internal void NoteStandardSessionProbed()
        {
            mStandardSessionProbed = true;
        }

        public bool StandardSessionNoted
        {
            get { return mStandardSessionCode.HasValue; }
        }

        public byte? StandardSessionCode
        {
            get { return mStandardSessionCode; }
        }

        public bool StandardSessionProbed
        {
            get { return mStandardSessionProbed; }
        }

        private byte? mStandardSessionCode;
        private bool mStandardSessionProbed;


        // The transfer wakes at 0x11, then 0x81, before any transfer request.
        // The wake uses the same init the first-wake KWP2000 connection was opened with.
        internal void RequestFirstWakeFlashWake(Action<bool> finished)
        {
            mFirstWakeFlashWakeFinished = finished;
            mFirstWakeFlashWakeRequested = true;
        }

        // One 0x33 slow init. Mode 03, then mode 07. The device is closed. No second wake.
        // True when this device was opened. codes is null when that wake did not return a list.
        public bool ReadObdStoredDtcs(out IReadOnlyList<ushort> codes)
        {
            codes = null;
            if ((SelectedDeviceInfo == null) || (ConnectionStatus != ConnectionStatusType.CommunicationTerminated))
            {
                return false;
            }

            if (!OpenObdProbeDevice())
            {
                return false;
            }

            var found = new List<ushort>();
            bool any = false;
            try
            {
                if (mCommunicationDevice.Type == DeviceType.CH340)
                {
                    if (!Ch340CommunicationDevice.ApplyKklDtrPulse(mCommunicationDevice)
                        || !Ch340CommunicationDevice.RestoreKwp2000ControlLines(mCommunicationDevice))
                    {
                        DisplayStatusMessage("Address 0x33: CH340 KKL DTR setup failed.", StatusMessageType.LOG);
                        return true;
                    }
                }

                byte keyByte1;
                byte keyByte2;
                bool talked = SendSlowInit(ObdStoredDtc.Address, SlowInitDataBits.Eight, SlowInitParity.None, out keyByte1, out keyByte2, 10400, false, (uint)SlowInitConnectionTiming.W1Max + 400);
                if (!talked)
                {
                    DisplayStatusMessage("Address 0x33 did not answer.", StatusMessageType.USER);
                    return true;
                }

                if (!ObdStoredDtc.Keywords(keyByte1, keyByte2))
                {
                    DisplayStatusMessage("Address 0x33 key bytes are 0x" + keyByte1.ToString("X2") + " 0x" + keyByte2.ToString("X2") + ". The mode frames were not sent.", StatusMessageType.USER);
                    return true;
                }

                if (!ReadObdAddressComplement())
                {
                    return true;
                }

                any = ReadObdMode(0x03, found);
                any = ReadObdMode(0x07, found) || any;
            }
            finally
            {
                if (mCommunicationDevice != null)
                {
                    lock (mCommunicationDevice)
                    {
                        mCommunicationDevice.SetBreak(false);
                    }
                }

                CloseCommunicationDevice();
            }

            if (any)
            {
                codes = found;
                DisplayStatusMessage("Address 0x33 DTCs: " + found.Count + ".", StatusMessageType.USER);
            }

            return true;
        }

        private bool OpenObdProbeDevice()
        {
            KillSendReceiveThread();
            if (!OpenCommunicationDevice(SelectedDeviceInfo))
            {
                DisplayStatusMessage("Could not open " + (SelectedDeviceInfo?.Type.ToString() ?? "communication") + " device.", StatusMessageType.USER);
                return false;
            }

            bool setup = true;
            setup &= mCommunicationDevice.SetDataCharacteristics(DataBits.Bits8, StopBits.Bits1, Parity.None);
            setup &= mCommunicationDevice.SetFlowControl(FlowControl.None);
            mCommunicationDevice.SetLatency(2);
            setup &= mCommunicationDevice.SetTimeouts(FTDIDeviceReadTimeOutMs, FTDIDeviceWriteTimeOutMs);
            setup &= mCommunicationDevice.SetDTR(true);
            setup &= mCommunicationDevice.SetRTS(false);
            setup &= mCommunicationDevice.SetBreak(false);
            mCommunicationDevice.SetBitMode(0xFF, BitMode.Reset);
            setup &= mCommunicationDevice.SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);
            setup &= mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
            if (!setup)
            {
                DisplayStatusMessage("Failed to setup " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device.", StatusMessageType.USER);
                CloseCommunicationDevice();
                return false;
            }

            return true;
        }

        private bool ReadObdAddressComplement()
        {
            byte[] one = new byte[1];
            uint read = 0;
            mCommunicationDevice.SetTimeouts(ObdStoredDtc.AddressComplementTimeoutMs, FTDIDeviceWriteTimeOutMs);
            bool ok = mCommunicationDevice.Read(one, 1, ref read, (uint)ObdStoredDtc.AddressComplementTimeoutMs) && (read == 1);
            byte expected = unchecked((byte)~ObdStoredDtc.Address);
            DisplayStatusMessage("Address 0x33 complement: read=" + read
                + ", value=0x" + ((read > 0) ? one[0].ToString("X2") : "??")
                + ", expected=0x" + expected.ToString("X2") + ".", StatusMessageType.LOG);
            if (!ok || (one[0] != expected))
            {
                DisplayStatusMessage("Address 0x33 did not send the address complement. The mode frames were not sent.", StatusMessageType.USER);
                return false;
            }

            return true;
        }

        internal KWP2000Message TakeFirstWakeFlashFastStartMessage()
        {
            KWP2000Message message = mFirstWakeFlashFastStartMessage;
            mFirstWakeFlashFastStartMessage = null;
            return message;
        }

        private bool mFirstWakeFlashWakeRequested;
        private Action<bool> mFirstWakeFlashWakeFinished;
        private KWP2000Message mFirstWakeFlashFastStartMessage;
        private bool mFirstWakeFlashStartSent;

        // A fast init does not reset an open session. Wait out the tester timeout first.
        public static int RemainingTesterTimeoutMs(bool timerRunning, long elapsedMs, long limitMs)
        {
            if (!timerRunning || (elapsedMs < 0) || (elapsedMs >= limitMs))
            {
                return 0;
            }

            return (int)(limitMs - elapsedMs);
        }

        // "Waiting 4 s of 5." PROGRESS drives the CLI countdown and the GUI bar.
        public static string IdleWaitMessage(int secondsLeft, int secondsTotal)
        {
            return "Waiting " + secondsLeft + " s of " + secondsTotal + ".";
        }

        internal static int SlowInitBitPercent(int bitsDone, int bitsTotal)
        {
            if ((bitsTotal <= 0) || (bitsDone <= 0))
            {
                return 0;
            }

            return Math.Min(100, (bitsDone * 100) / bitsTotal);
        }

        public static string SlowInitPercentMessage(int percent)
        {
            return "Address byte " + percent + "%.";
        }

        public static bool TryParseSlowInitPercent(string message, out int percent)
        {
            percent = 0;
            const string prefix = "Address byte ";
            if (string.IsNullOrEmpty(message) || !message.StartsWith(prefix, StringComparison.Ordinal) || !message.EndsWith("%.", StringComparison.Ordinal))
            {
                return false;
            }

            string body = message.Substring(prefix.Length, message.Length - prefix.Length - 2);
            return int.TryParse(body, out percent) && (percent >= 0) && (percent <= 100);
        }

        public static bool TryParseIdleWait(string message, out int secondsLeft, out int secondsTotal)
        {
            secondsLeft = 0;
            secondsTotal = 0;
            const string prefix = "Waiting ";
            const string middle = " s of ";
            if (string.IsNullOrEmpty(message) || !message.StartsWith(prefix) || !message.EndsWith("."))
            {
                return false;
            }

            string body = message.Substring(prefix.Length, message.Length - prefix.Length - 1);
            int split = body.IndexOf(middle, StringComparison.Ordinal);
            if (split <= 0)
            {
                return false;
            }

            return int.TryParse(body.Substring(0, split), out secondsLeft)
                && int.TryParse(body.Substring(split + middle.Length), out secondsTotal)
                && (secondsTotal > 0)
                && (secondsLeft >= 0)
                && (secondsLeft <= secondsTotal);
        }

        private void WaitOutTesterTimeout(int waitMs)
        {
            if (waitMs <= 0)
            {
                return;
            }

            int totalSeconds = (waitMs + 999) / 1000;
            var watch = Stopwatch.StartNew();
            int shown = -1;
            while (true)
            {
                int leftMs = waitMs - (int)watch.ElapsedMilliseconds;
                if (leftMs < 0)
                {
                    leftMs = 0;
                }

                int leftSeconds = (leftMs + 999) / 1000;
                if (leftSeconds != shown)
                {
                    shown = leftSeconds;
                    DisplayStatusMessage(IdleWaitMessage(leftSeconds, totalSeconds), StatusMessageType.PROGRESS);
                }

                if (leftMs <= 0)
                {
                    break;
                }

                Thread.Sleep(Math.Min(200, leftMs));
            }
        }

        private void WaitForPreviousTesterTimeout()
        {
            int waitMs = RemainingTesterTimeoutMs(
                mP3TesterRequestTimeOut.IsRunning,
                mP3TesterRequestTimeOut.ElapsedMilliseconds,
                P3_DEFAULT_TESTER_RESPONSE_MAX_TIME);
            if (waitMs <= 0)
            {
                return;
            }

            WaitOutTesterTimeout(waitMs);
            mP3TesterRequestTimeOut.Reset();
        }

        private bool WakeForFirstWakeFlash()
        {
            if (mConnectionType == KWP2000ConnectionMethod.FastInit)
            {
                return WakeForFirstWakeFlashFastInit();
            }

            return WakeForFirstWakeFlashSlowInit();
        }

        // 25 ms low, 25 ms high, then Start Communication at 0x11. The 0x81 is the wake.
        private bool WakeForFirstWakeFlashFastInit()
        {
            long lowTimeTicks = (long)(Stopwatch.Frequency * (25.0 + FastInitLowHighTimeOffsetMS) / 1000.0);
            long highTimeTicks = (long)(Stopwatch.Frequency * (25.0 + FastInitLowHighTimeOffsetMS) / 1000.0);
            byte target = DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS;

            DisplayStatusMessage("First wake flash: fast init to 0x11.", StatusMessageType.USER);
            WaitForPreviousTesterTimeout();
            ClearMessageBuffers();
            mP1ECUResponseInterByteTimeOut.Reset();
            mP2ECUResponseTimeOut.Reset();
            mP3TesterRequestTimeOut.Reset();
            mFirstWakeFlashFastStartMessage = null;
            mFirstWakeFlashStartSent = false;
            mNumSendAttemptsForCurrentMessage = 0;
            Thread.Sleep(1000);

            bool sent = false;
            lock (mCommunicationDevice)
            {
                if (mCommunicationDevice.SetBaudRate((uint)KWP2000BaudRates.BAUD_DEFAULT))
                {
                    DiagnosticSessionBaudRate = (uint)KWP2000BaudRates.BAUD_DEFAULT;

                    var start = new KWP2000Message(KWP2000AddressMode.Physical, TESTER_ADDRESS, target, (byte)KWP2000ServiceID.StartCommunication, 0, null);
                    SendMessage(start);
                    byte[] startBytes = start.GetMessageDataBytes(this);
                    Stopwatch watch = new Stopwatch();

                    if (mCommunicationDevice.SetBreak(false))
                    {
                        watch.Start();
                        long lowEndTime = watch.ElapsedTicks + lowTimeTicks;
                        if (mCommunicationDevice.SetBreak(true))
                        {
                            while (watch.ElapsedTicks < lowEndTime) ;

                            long highEndTime = lowEndTime + highTimeTicks;
                            if (mCommunicationDevice.SetBreak(false))
                            {
                                while (watch.ElapsedTicks < highEndTime) ;

                                if (TransmitMessage(startBytes, false, 1))
                                {
                                    mFirstWakeFlashFastStartMessage = start;
                                    mFirstWakeFlashStartSent = true;
                                    mConnectAddress = target;
                                    sent = true;
                                }
                            }
                        }
                    }

                    if (!sent)
                    {
                        ClearMessageBuffers();
                        mFirstWakeFlashFastStartMessage = null;
                    }
                }
            }

            if (sent)
            {
                DisplayStatusMessage("OK. Fast init sent start communication to 0x11. The speed byte has not been sent.", StatusMessageType.USER);
            }
            else
            {
                DisplayStatusMessage("FAILURE: fast init at 0x11 was not sent. The speed byte was not sent.", StatusMessageType.USER);
            }

            return sent;
        }

        private bool WakeForFirstWakeFlashSlowInit()
        {
            DisplayStatusMessage("First wake flash: slow init to 0x11.", StatusMessageType.USER);
            WaitForPreviousTesterTimeout();
            ClearMessageBuffers();
            mP1ECUResponseInterByteTimeOut.Reset();
            mP2ECUResponseTimeOut.Reset();
            mP3TesterRequestTimeOut.Reset();

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                DisplayStatusMessage("First wake flash: slow init to 0x11, try " + attempt + ".", StatusMessageType.USER);
                Thread.Sleep(1000);

                byte keyByte1;
                byte keyByte2;
                bool woke = SendSlowInit(DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS, SlowInitDataBits.Eight, SlowInitParity.None, out keyByte1, out keyByte2);
                if (!woke)
                {
                    continue;
                }

                if (!IsKeyByte1ValidKWP2000(keyByte1, false) || !IsKeyByte2ValidKWP2000(keyByte2, false) || (keyByte2 == KWP_1281_PROTOCOL_KEY_BYTE_2))
                {
                    DisplayStatusMessage("First wake flash wake key bytes were not KWP2000: 0x" + keyByte1.ToString("X2") + " 0x" + keyByte2.ToString("X2") + ".", StatusMessageType.USER);
                    continue;
                }

                mConnectAddress = DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS;
                SetCommunicationPhysicalAddressAndKeyBytes(mConnectAddress, keyByte1, keyByte2);
                DisplayStatusMessage("OK. Slow init at 0x11 succeeded. KB1=0x" + keyByte1.ToString("X2") + " KB2=0x" + keyByte2.ToString("X2") + ". The speed byte has not been sent.", StatusMessageType.USER);
                mP2ECUResponseTimeOut.Start();
                mP3TesterRequestTimeOut.Start();
                return true;
            }

            DisplayStatusMessage("FAILURE: slow init at 0x11 did not return KWP2000 key bytes. The speed byte was not sent.", StatusMessageType.USER);
            return false;
        }

        // A silent mode is not a failure. A parsed list, including an empty one, is.
        private bool ReadObdMode(byte mode, List<ushort> codes)
        {
            if (!SendObdMode(ObdStoredDtc.ModeRequest(mode), out List<ushort> found, 300) || (found == null))
            {
                return false;
            }

            foreach (ushort code in found)
            {
                if (!codes.Contains(code))
                {
                    codes.Add(code);
                }
            }

            return true;
        }

        private bool SendObdMode(byte[] frame, out List<ushort> dtcs, uint firstByteTimeoutMs)
        {
            dtcs = null;
            uint written = 0;
            bool sent = mCommunicationDevice.Write(frame, frame.Length, ref written, 4) && (written == (uint)frame.Length);
            if (!sent)
            {
                return false;
            }

            byte[] reply = ReadObdFrame(mConsumeTransmitEcho ? DUMB_ADAPTER_ECHO_READ_TIMEOUT_MS : firstByteTimeoutMs);
            if (mConsumeTransmitEcho)
            {
                reply = StripLeading(reply, frame);
                byte[] more = ReadObdFrame(firstByteTimeoutMs);
                if (more.Length > 0)
                {
                    var joined = new byte[reply.Length + more.Length];
                    Buffer.BlockCopy(reply, 0, joined, 0, reply.Length);
                    Buffer.BlockCopy(more, 0, joined, reply.Length, more.Length);
                    reply = joined;
                }
            }

            return FinishObdReply(reply, out dtcs);
        }

        private static byte[] StripLeading(byte[] reply, byte[] frame)
        {
            if ((reply == null) || (frame == null) || (reply.Length < frame.Length))
            {
                return reply ?? new byte[0];
            }

            for (int i = 0; i < frame.Length; i++)
            {
                if (reply[i] != frame[i])
                {
                    return reply;
                }
            }

            var rest = new byte[reply.Length - frame.Length];
            Buffer.BlockCopy(reply, frame.Length, rest, 0, rest.Length);
            return rest;
        }

        private bool FinishObdReply(byte[] reply, out List<ushort> dtcs)
        {
            if (!ObdStoredDtc.TryParse(reply, out dtcs))
            {
                if ((reply != null) && (reply.Length > 0))
                {
                    DisplayStatusMessage("Address 0x33 reply: " + FormatSlowInitHexDump(reply, (uint)reply.Length) + ".", StatusMessageType.USER);
                }

                dtcs = null;
                return false;
            }

            DisplayStatusMessage("Address 0x33 mode reply: " + dtcs.Count + ".", StatusMessageType.USER);
            return true;
        }

        private byte[] ReadObdFrame(uint firstByteTimeoutMs)
        {
            var bytes = new List<byte>();
            uint timeout = firstByteTimeoutMs;
            while (bytes.Count < 16)
            {
                byte[] one = new byte[1];
                uint read = 0;
                bool ok = mCommunicationDevice.Read(one, 1, ref read, timeout) && (read == 1);
                if (!ok)
                {
                    break;
                }

                bytes.Add(one[0]);
                timeout = 20;
            }

            return bytes.ToArray();
        }


        protected byte                      mConnectAddress;

        protected byte[] mReceiveBuffer = null;
        protected uint mNumBytesInReceiveBuffer = 0;
        protected bool mReceiveBufferIsDirty = false;
        protected uint mNumPreceedingEchoBytesToIgnore = 0;
        protected byte[] mOutstandingEchoBytes = null;
        protected bool mCh340EchoMismatch = false;

        //data for message pending send
        protected Queue<KWP2000Message> mMessagesPendingSend;
        protected int mNumSendAttemptsForCurrentMessage = 0;
        protected bool mCurrentMessageSentProperly = false;//this currently just means that all bytes in the message were sent, it does not check anything else
        protected bool mCurrentMessageReceivedAnyResponses = false;
        protected bool mCurrentMessageWaitedForAllReplies = false;
        protected bool mCurrentMessageSentFinishedEvent = false;
        protected int mNumConsecutiveUnsolicitedResponses = 0;
        protected int mNumConsecutiveSentMessagesWithoutResponses = 0;




        protected internal Stopwatch mP1ECUResponseInterByteTimeOut;
        protected internal Stopwatch mP2ECUResponseTimeOut;
        protected internal Stopwatch mP3TesterRequestTimeOut;
        protected Stopwatch mDisconnectTimeOut;
        protected uint mNumConnectionAttemptsRemaining = 0;
        string mSlowInitFailure;
        private readonly Stopwatch mFastInitRequestSentWatch = new Stopwatch();

        ///////////////////////////////////////////////////////////////////////////////////////////////////////////
        //PROTECTED METHODS
        ///////////////////////////////////////////////////////////////////////////////////////////////////////////

        protected void SetCommunicationPhysicalAddressAndKeyBytes(byte address, byte keyByte1, byte keyByte2)
        {
            //remove the MSB from the key bytes since they are 7 data with parity
            keyByte1 &= 0x7F;
            keyByte2 &= 0x7F;

            if ((CommunicationAddress != address) || (CommunicationKeyByte1 != keyByte1) || (CommunicationKeyByte2 != keyByte2))
            {
                DisplayStatusMessage("Setting Address: 0x" + address.ToString("X2") + " KeyByte1: 0x" + keyByte1.ToString("X2") + " KeyByte2: 0x" + keyByte2.ToString("X2"), StatusMessageType.LOG);

                if ((CommunicationKeyByte1 != keyByte1) || (CommunicationKeyByte2 != keyByte2))
                {
                    if ((keyByte1 == KWP_1281_PROTOCOL_KEY_BYTE_1) && (keyByte2 == KWP_1281_PROTOCOL_KEY_BYTE_2))
                    {
                        DisplayStatusMessage("Switching to KWP1281 session.", StatusMessageType.USER);
                    }
                    else if (keyByte2 == KWP_2000_PROTOCOL_KEY_BYTE_2)
                    {
                        DisplayStatusMessage("Switching to KWP2000 session.", StatusMessageType.USER);
                    }
                    else
                    {
                        keyByte2 = KWP_2000_PROTOCOL_KEY_BYTE_2;
                        DisplayStatusMessage("Unknown protocol, switching to KWP2000 session.", StatusMessageType.USER);
                    }

                    CommunicationKeyByte1 = keyByte1;
                    CommunicationKeyByte2 = keyByte2;
                }

                CommunicationAddress = address;
            }
        }

        [XmlIgnore]
        public byte CommunicationKeyByte1
        {
            get
            {
                return _CommunicationKeyByte1;
            }
            private set
            {
                if (_CommunicationKeyByte1 != value)
                {
                    _CommunicationKeyByte1 = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("CommunicationKeyByte1"));
                }
            }
        }
        private byte _CommunicationKeyByte1 = DEFAULT_KEY_BYTE_1;

        [XmlIgnore]
        public byte CommunicationKeyByte2
        {
            get
            {
                return _CommunicationKeyByte2;
            }
            private set
            {
                if (_CommunicationKeyByte2 != value)
                {
                    _CommunicationKeyByte2 = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("CommunicationKeyByte2"));
                }
            }
        }
        private byte _CommunicationKeyByte2 = DEFAULT_KEY_BYTE_2;

        [XmlIgnore]
        public byte CommunicationAddress
        {
            get
            {
                return _CommunicationAddress;
            }
            private set
            {
                if (_CommunicationAddress != value)
                {
                    _CommunicationAddress = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("CommunicationAddress"));
                }
            }
        }
        private byte _CommunicationAddress = 0;

        public KWP2000DiagnosticSessionType CurrentDiagnosticSessionType
        {
            get
            {
                return _CurrentDiagnosticSessionType;
            }

            set
            {
                if (_CurrentDiagnosticSessionType != value)
                {
                    _CurrentDiagnosticSessionType = value;
                    OnPropertyChanged(new PropertyChangedEventArgs("CurrentDiagnosticSessionType"));

                    SetTimingParametersToDefaults();//we need to reset timing parameters to defaults any time we change the diagnostic session type

                    DisplayStatusMessage("Changed diagnostic session type to: " + _CurrentDiagnosticSessionType, StatusMessageType.LOG);
                }
            }
        }
        private KWP2000DiagnosticSessionType _CurrentDiagnosticSessionType = KWP2000DiagnosticSessionType.InternalUndefined;

        internal bool ProgrammingSessionStartPending { get; private set; }

        // Seed the UI last configured. Programming and development session starts use it
        // unless the operation passes its own SecurityAccessSettings.
        public SecurityAccessAction.SecurityAccessSettings SecuritySettings { get; } = new SecurityAccessAction.SecurityAccessSettings();

        internal void NotifyProgrammingSessionStartAttempt()
        {
            ProgrammingSessionStartPending = true;
        }

        internal void NotifyProgrammingSessionStartFinished()
        {
            ProgrammingSessionStartPending = false;
        }

        private void LogMe75Pin121HintIfProgrammingSessionStartPending()
        {
            if (ProgrammingSessionStartPending)
            {
                KWP2000SettingsDefaults.LogMe75Pin121Hint(this);
            }
        }

        public override ConnectionStatusType ConnectionStatus
        {
            get
            {
                return _ConnectionStatus;
            }

            set
            {
                if (_ConnectionStatus != value)
                {
                    if (value != ConnectionStatusType.Connected)
                    {
                        IsHeldKWP1281Session = false;
                        if (HeldKWP1281Read != null)
                        {
                            HeldKWP1281Read.ClearConnectGreeting();
                        }
                    }

                    bool wasConnected = IsConnectionOpen() && (_ConnectionStatus != ConnectionStatusType.ConnectionPending);
                    bool shouldReset = false;

                    base.ConnectionStatus = value;

                    if (_ConnectionStatus == ConnectionStatusType.ConnectionPending)
                    {
                        //reset all of the communication state when we start trying to connect,
                        //this way we can respect the old settings when we start connecting
                        shouldReset = true;
                        Kwp1281ConnectInfo = null;
                        mKwp1281IdentLines.Clear();
                        mStandardSessionCode = null;
                        mStandardSessionProbed = false;
                    }
                    else if (_ConnectionStatus == ConnectionStatusType.Connected)
                    {
                        //no more connection attempts
                        mNumConnectionAttemptsRemaining = 0;

                        //if no message timers are running, maybe because we didn't start a start communication message, start the message timers
                        if (!mP1ECUResponseInterByteTimeOut.IsRunning && !mP2ECUResponseTimeOut.IsRunning && !mP3TesterRequestTimeOut.IsRunning && IsConnectionOpen())
                        {
                            mP2ECUResponseTimeOut.Start();
                            mP3TesterRequestTimeOut.Start();
                        }

//Test hack for EDC15
//StartDiagnosticSessionAction.SendStartDiagnosticSessionMessageData(this, KWP2000DiagnosticSessionType.StandardSession, (uint)KWP2000BaudRates.BAUD_UNSPECIFIED);
                    }
                    else if (_ConnectionStatus == ConnectionStatusType.Disconnected)
                    {
                        //we can reset the communication now and not wait for the next
                        //connection attempt because we were never connected
                        shouldReset = !wasConnected;
                    }

                    if (shouldReset)
                    {
                        CurrentDiagnosticSessionType = KWP2000DiagnosticSessionType.InternalUndefined;
                        DiagnosticSessionBaudRate = (uint)KWP2000BaudRates.BAUD_UNSPECIFIED;

                        mCommunicationDevice.SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);
                        mCommunicationDevice.SetBitMode(0xFF, BitMode.Reset);
                        mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);

                        SetTimingParametersToDefaults();

                        //reset all timers
                        mP1ECUResponseInterByteTimeOut.Reset();
                        mP2ECUResponseTimeOut.Reset();
                        mP3TesterRequestTimeOut.Reset();
                        mDisconnectTimeOut.Reset();

                        mNumSendAttemptsForCurrentMessage = 0;
                        mNumConsecutiveUnsolicitedResponses = 0;
                        mCurrentMessageSentProperly = false;
                        mCurrentMessageReceivedAnyResponses = false;
                        mCurrentMessageWaitedForAllReplies = false;
                        mCurrentMessageSentFinishedEvent = false;

                        mDisconnectTimeOut.Reset();
                        ClearMessageBuffers();
                    }
                }
            }
        }

        protected override uint GetConnectionAttemptsRemaining()
        {
            return mNumConnectionAttemptsRemaining;
        }

        protected internal void ClearMessageBuffers()
        {
            lock (mMessagesPendingSend)
            {
                mMessagesPendingSend.Clear();
            }

            ClearQueuedEvents();
            RemoveAllBytesFromReceiveBuffer();
            mNumPreceedingEchoBytesToIgnore = 0;
            mOutstandingEchoBytes = null;
        }

        private enum SlowInitConnectionTiming : uint
        {
            W0Min = 2,//min bus high idle time before address is sent
            W1Min = 60,//min time before sync byte is sent after last bit of the address byte
            W1Max = 450,//max time before sync byte is sent after last bit of the address byte (FTDI ME7 bench ~301 ms; EDC15 reports up to ~405 ms)
            W2Min = 5,//min time between sync byte and first key byte
            W2Max = 20,//max time between sync byte and first key byte
            W3Min = 0,//min time between first and second key bytes
            W3Max = 20,//max time between first and second key bytes
            W4Min = 25,//min time between last key byte and tester sending last key byte complement, and time between last key byte completement and ECU sending address complement
            W4Max = 50,//max time between last key byte and tester sending last key byte complement, and time between last key byte completement and ECU sending address complement
            W5Min = 300//min idle time before the tester retransmitting an address byte
        };

        private const uint KWP1281_ECU_BYTE_READ_TIMEOUT_MS = 1200;
        private const uint SLOW_INIT_ADDRESS_COMPLEMENT_READ_TIMEOUT_MS = 100;//W4Max 50 ms + margin for USB serial (CH340)
        private const uint DUMB_ADAPTER_ECHO_READ_TIMEOUT_MS = 100;
        private const uint SLOW_INIT_TX_DRAIN_TIMEOUT_MS = 500;
        private const int SleepOverheadMs = 16;//Windows timer tick ~15.6 ms; Sleep this much short of target, then spin

        protected internal enum SlowInitParity
        {
            None = -1,
            Even= 0,
            Odd = 1
        };

        protected internal enum SlowInitDataBits
        {
            Seven = 7,
            Eight = 8
        };

        private static string FormatSlowInitHexDump(byte[] data, uint length)
        {
            if (data == null || length == 0)
            {
                return "(none)";
            }

            var parts = new List<string>();
            for (uint i = 0; i < length && i < (uint)data.Length; i++)
            {
                parts.Add(data[i].ToString("X2"));
            }

            return string.Join(" ", parts);
        }

        private void LogSlowInitRxQueue(string context)
        {
            if (!EnableSlowInitTimingLog || mCommunicationDevice == null)
            {
                return;
            }

            uint rxAvailable = 0;
            if (mCommunicationDevice.GetRxBytesAvailable(ref rxAvailable, 1))
            {
                DisplayStatusMessage("Slow init RX queue (" + context + "): " + rxAvailable + " byte(s) waiting.", StatusMessageType.LOG);
            }
            else
            {
                DisplayStatusMessage("Slow init RX queue (" + context + "): unable to query.", StatusMessageType.LOG);
            }
        }

        private Stopwatch mSlowInitHandshakePhaseWatch;
        private bool mSlowInitHandshakePhaseWatchActive;
        private bool mSlowInitKWP1281FirstByteLogged;

        private void ClearSlowInitHandshakePhaseWatch()
        {
            mSlowInitHandshakePhaseWatchActive = false;
            mSlowInitHandshakePhaseWatch = null;
            mSlowInitKWP1281FirstByteLogged = false;
        }

        private void StartSlowInitHandshakePhaseWatch()
        {
            mSlowInitHandshakePhaseWatch = Stopwatch.StartNew();
            mSlowInitHandshakePhaseWatchActive = true;
            mSlowInitKWP1281FirstByteLogged = false;
        }

        private void LogSlowInitHandshakePhase(string phase, byte? byteValue = null, bool? success = null)
        {
            if (!EnableSlowInitTimingLog || !mSlowInitHandshakePhaseWatchActive || mSlowInitHandshakePhaseWatch == null)
            {
                return;
            }

            string message = "Slow init handshake: " + phase + " at "
                + mSlowInitHandshakePhaseWatch.ElapsedMilliseconds + " ms since key byte complement"
                + ", device=" + (mCommunicationDevice?.Type.ToString() ?? "?");
            if (byteValue.HasValue)
            {
                message += ", byte=0x" + byteValue.Value.ToString("X2");
            }
            if (success.HasValue)
            {
                message += ", success=" + success.Value;
            }

            DisplayStatusMessage(message + ".", StatusMessageType.LOG);
        }

        private bool WaitForDeviceTransmitDrain(uint timeoutMs)
        {
            if (mCommunicationDevice == null)
            {
                return false;
            }

            return mCommunicationDevice.WaitForTransmitDrain(timeoutMs);
        }

        private static string SlowInitParityLabel(SlowInitParity parity)
        {
            return parity switch
            {
                SlowInitParity.Odd => "Odd",
                SlowInitParity.Even => "Even",
                _ => "None",
            };
        }

        protected bool SendSlowInitAddress_UsingBreak(byte connectAddress, SlowInitDataBits numDataBits, SlowInitParity parity, out uint numPreceedingBytesToIgnore, bool reportPercent)
        {
            bool success = false;
            numPreceedingBytesToIgnore = 0;

            if (mCommunicationDevice == null)
            {
                return false;
            }

            string deviceLabel = mCommunicationDevice.Type.ToString();

            lock (mCommunicationDevice)
            {
                DisplayStatusMessage("Sending slow init address byte (" + deviceLabel + " break-toggle)", StatusMessageType.DEV);
                DisplayStatusMessage("Slow init address send: 0x" + connectAddress.ToString("X2") + " "
                    + (int)numDataBits + (parity == SlowInitParity.Odd ? "O" : parity == SlowInitParity.Even ? "E" : "N") + "1, "
                    + "path=break-toggle, bit offset " + SlowInitFiveBaudBitTimeOffsetMS + " ms.", StatusMessageType.LOG);

                success &= WaitForDeviceTransmitDrain(SLOW_INIT_TX_DRAIN_TIMEOUT_MS);

                double TICKS_PER_MS = Stopwatch.Frequency / 1000.0;
                double TICKS_PER_200_MS = Stopwatch.Frequency / 5.0;
                long FIVE_BAUD_BIT_TIME_TICKS = (long)(TICKS_PER_200_MS + (TICKS_PER_MS * SlowInitFiveBaudBitTimeOffsetMS));
                double targetBitPeriodMs = FIVE_BAUD_BIT_TIME_TICKS / TICKS_PER_MS;
                if (EnableSlowInitTimingLog)
                {
                    DisplayStatusMessage(deviceLabel + " slow init bit timing: target period " + targetBitPeriodMs.ToString("F2") + " ms.", StatusMessageType.DEV);
                }

                Stopwatch watch = new Stopwatch();
                watch.Start();
                long previousBitEndMs = 0;
                long maxOvershootMs = 0;
                int slowInitBitsTotal = 2 + (int)numDataBits + ((parity != SlowInitParity.None) ? 1 : 0);
                int slowInitBitsDone = 0;
                void NoteSlowInitBit()
                {
                    if (!reportPercent)
                    {
                        return;
                    }

                    slowInitBitsDone++;
                    DisplayStatusMessage(SlowInitPercentMessage(SlowInitBitPercent(slowInitBitsDone, slowInitBitsTotal)), StatusMessageType.PROGRESS);
                }
                void LogSlowInitBitPeriod(string bitLabel, bool lineLow, bool setBreakToggled)
                {
                    if (!EnableSlowInitTimingLog)
                    {
                        return;
                    }

                    long elapsedMs = watch.ElapsedMilliseconds;
                    long periodMs = elapsedMs - previousBitEndMs;
                    previousBitEndMs = elapsedMs;
                    DisplayStatusMessage(deviceLabel + " slow init bit " + bitLabel + ": line="
                        + (lineLow ? "L" : "H")
                        + ", SetBreak toggled=" + (setBreakToggled ? "yes" : "no")
                        + ", elapsed=" + elapsedMs + " ms, period=" + periodMs + " ms.", StatusMessageType.DEV);
                }

                void WaitBit(long endTicks)
                {
                    long os = WaitUntilElapsedTicks(watch, endTicks);
                    if (os > maxOvershootMs)
                    {
                        maxOvershootMs = os;
                    }
                }

                //low start bit
                success = mCommunicationDevice.SetBreak(true);//low
                bool isLow = true;

                long currentBitEndTime = FIVE_BAUD_BIT_TIME_TICKS;
                WaitBit(currentBitEndTime);
                NoteSlowInitBit();
                LogSlowInitBitPeriod("start", isLow, true);

                int numHighBits = 0;

                //data bits
                for (int y = 0; y < (int)numDataBits; y++)
                {
                    bool isHighBit = (connectAddress & (0x01 << y)) != 0;
                    bool setBreakToggled = false;

                    if (isHighBit)
                    {
                        if(isLow)
                        {
                            success &= mCommunicationDevice.SetBreak(false);//high
                            numPreceedingBytesToIgnore++;
                            setBreakToggled = true;
                        }

                        numHighBits++;
                        isLow = false;
                    }
                    else
                    {
                        if(!isLow)
                        {
                            success &= mCommunicationDevice.SetBreak(true);//low
                            setBreakToggled = true;
                        }

                        isLow = true;
                    }

                    currentBitEndTime += FIVE_BAUD_BIT_TIME_TICKS;
                    WaitBit(currentBitEndTime);
                    NoteSlowInitBit();
                    LogSlowInitBitPeriod("D" + y + "=" + (isHighBit ? "1" : "0"), isLow, setBreakToggled);
                }

                if (parity != SlowInitParity.None)
                {
                    bool setBreakToggled = false;

                    if((int)parity != numHighBits % 2)
                    {
                        if (isLow)
                        {
                            success &= mCommunicationDevice.SetBreak(false);//high
                            numPreceedingBytesToIgnore++;
                            setBreakToggled = true;
                        }

                        isLow = false;
                    }
                    else
                    {
                        if (!isLow)
                        {
                            success &= mCommunicationDevice.SetBreak(true);//low
                            setBreakToggled = true;
                        }

                        isLow = true;
                    }

                    currentBitEndTime += FIVE_BAUD_BIT_TIME_TICKS;
                    WaitBit(currentBitEndTime);
                    NoteSlowInitBit();
                    LogSlowInitBitPeriod("parity", isLow, setBreakToggled);
                }

                //high stop bit
                bool stopSetBreakToggled = false;
                if (isLow)
                {
                    success &= mCommunicationDevice.SetBreak(false);//high
                    numPreceedingBytesToIgnore++;
                    stopSetBreakToggled = true;
                    isLow = false;
                }

                NoteSlowInitBit();
                LogSlowInitBitPeriod("stop", isLow, stopSetBreakToggled);

                //currentBitEndTime += FIVE_BAUD_BIT_TIME_TICKS;
                //while (watch.ElapsedTicks < currentBitEndTime) ;//busy loop

                //don't purge because that can cause us to miss the sync byte, just use the low to high transitions we counted

                if (success)
                {
                    success &= WaitForDeviceTransmitDrain(SLOW_INIT_TX_DRAIN_TIMEOUT_MS);
                }

                if (success)
                {
                    DisplayStatusMessage(deviceLabel + " break slow init finished in " + watch.ElapsedMilliseconds + " ms, "
                        + "preceding echo bytes to ignore: " + numPreceedingBytesToIgnore + ".", StatusMessageType.LOG);
                }
                else
                {
                    DisplayStatusMessage("Failed to send five baud slow init address.", StatusMessageType.LOG);
                }

                long expectedBitMs = FIVE_BAUD_BIT_TIME_TICKS * 1000 / Stopwatch.Frequency;
                LogWaitUntilOvershoot("five-baud", expectedBitMs, maxOvershootMs);
            }

            return success;
        }

        /// <summary>
        /// CH340 slow init fallback: send the address as a UART frame at low baud (ISO 9141 style).
        /// Used only when <see cref="SendSlowInitAddress_UsingBreak"/> fails; rarely succeeds on ME7 bench.
        /// </summary>
        protected bool SendSlowInitAddress_CH340_UsingLowBaudUart(byte connectAddress, SlowInitDataBits numDataBits, SlowInitParity parity, out uint numPreceedingBytesToIgnore)
        {
            bool success = false;
            numPreceedingBytesToIgnore = 0;

            if (mCommunicationDevice == null)
            {
                return false;
            }

            DataBits dataBits = numDataBits == SlowInitDataBits.Seven ? DataBits.Bits7 : DataBits.Bits8;
            Parity lineParity = Parity.None;
            if (parity == SlowInitParity.Odd)
            {
                lineParity = Parity.Odd;
            }
            else if (parity == SlowInitParity.Even)
            {
                lineParity = Parity.Even;
            }

            // Try true 5 baud first; CH340/WCH drivers often reject it and accept ~46–110 instead.
            uint[] baudCandidates = { 5, 50, 46, 75, 110 };

            lock (mCommunicationDevice)
            {
                DisplayStatusMessage("Sending slow init address byte (CH340 low-baud UART)", StatusMessageType.DEV);
                DisplayStatusMessage("CH340 slow init address send: 0x" + connectAddress.ToString("X2") + " "
                    + (int)numDataBits + SlowInitParityLabel(parity).Substring(0, 1) + "1, "
                    + "baud candidates: " + string.Join(", ", baudCandidates) + ".", StatusMessageType.LOG);

                foreach (uint baud in baudCandidates)
                {
                    success = true;
                    success &= mCommunicationDevice.SetDataCharacteristics(dataBits, StopBits.Bits1, lineParity);
                    if (!success)
                    {
                        DisplayStatusMessage("CH340 slow init: SetDataCharacteristics failed at " + baud + " baud.", StatusMessageType.LOG);
                        continue;
                    }

                    success &= mCommunicationDevice.SetBaudRate(baud);
                    if (!success)
                    {
                        DisplayStatusMessage("CH340 slow init: SetBaudRate(" + baud + ") rejected by driver.", StatusMessageType.LOG);
                        continue;
                    }

                    uint numFrameBits = (uint)numDataBits + 2;//start + stop
                    if (parity != SlowInitParity.None)
                    {
                        numFrameBits++;
                    }

                    uint frameTimeMs = (uint)((numFrameBits * 1000UL) / baud) + 50;
                    uint writeTimeoutMs = frameTimeMs * 2;

                    DisplayStatusMessage("CH340 slow init trying " + baud + " baud: "
                        + numFrameBits + " frame bits, frame ~" + frameTimeMs + " ms.", StatusMessageType.LOG);

                    success &= mCommunicationDevice.SetTimeouts(1, writeTimeoutMs);
                    success &= mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
                    if (!success)
                    {
                        DisplayStatusMessage("CH340 slow init: SetTimeouts/Purge failed at " + baud + " baud.", StatusMessageType.LOG);
                        continue;
                    }

                    byte[] address = { connectAddress };
                    uint numBytesWritten = 0;
                    success &= mCommunicationDevice.Write(address, address.Length, ref numBytesWritten, writeTimeoutMs)
                        && (numBytesWritten == address.Length);
                    if (!success)
                    {
                        DisplayStatusMessage("CH340 slow init: Write(0x" + connectAddress.ToString("X2") + ") failed at "
                            + baud + " baud (wrote " + numBytesWritten + " byte(s)).", StatusMessageType.LOG);
                        continue;
                    }

                    Stopwatch watch = Stopwatch.StartNew();
                    if (!WaitForDeviceTransmitDrain(writeTimeoutMs))
                    {
                        DisplayStatusMessage("CH340 slow init: TX drain timed out after "
                            + watch.ElapsedMilliseconds + " ms at " + baud + " baud.", StatusMessageType.LOG);
                        continue;
                    }

                    long overshootMs = WaitUntilElapsedMs(watch, frameTimeMs);

                    success &= WaitForDeviceTransmitDrain(SLOW_INIT_TX_DRAIN_TIMEOUT_MS);
                    success &= mCommunicationDevice.SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);
                    success &= mCommunicationDevice.SetDataCharacteristics(DataBits.Bits8, StopBits.Bits1, Parity.None);

                    LogWaitUntilOvershoot("ch340-frame", frameTimeMs, overshootMs);

                    if (success)
                    {
                        if (mConsumeTransmitEcho)
                        {
                            numPreceedingBytesToIgnore = 1;
                            DisplayStatusMessage("CH340 slow init: expecting 1 dumb-echo byte (address 0x"
                                + connectAddress.ToString("X2") + ") before ECU sync.", StatusMessageType.LOG);
                        }

                        DisplayStatusMessage("CH340 slow init address sent at " + baud + " baud in "
                            + watch.ElapsedMilliseconds + " ms (frame wait " + frameTimeMs + " ms).", StatusMessageType.LOG);
                        LogSlowInitRxQueue("after address send at " + baud + " baud");
                        return true;
                    }

                    DisplayStatusMessage("CH340 slow init: restore to " + DEFAULT_COMMUNICATION_BAUD_RATE + " baud failed after send at "
                        + baud + " baud.", StatusMessageType.LOG);
                }

                DisplayStatusMessage("Failed to send CH340 slow init address (no acceptable baud rate).", StatusMessageType.LOG);
            }

            return false;
        }

        void NoteSlowInitFailure(string reason)
        {
            if (mSlowInitFailure == null)
            {
                mSlowInitFailure = reason;
            }
        }

        protected internal bool SendSlowInit(byte connectAddress, SlowInitDataBits numDataBits, SlowInitParity parity, out byte keyByte1, out byte keyByte2, uint listenBaud = 10400, bool guessBaud = true, uint syncReadTimeoutMs = 0, bool reportPercent = true)
        {
            uint PRIMARY_SLOW_INIT_BAUD_RATE = listenBaud;
            const uint SECONDARY_SLOW_INIT_BAUD_RATE = 9600;

            bool result = false;
            keyByte1 = 0; keyByte2 = 0;
            mSlowInitFailure = null;

            if (mCommunicationDevice == null)
            {
                NoteSlowInitFailure("The device was not open.");
                return false;
            }

            lock (mCommunicationDevice)
            {
                ClearSlowInitHandshakePhaseWatch();

                uint currentBaudRate = PRIMARY_SLOW_INIT_BAUD_RATE;

                bool success = true;
                success &= mCommunicationDevice.SetBaudRate(currentBaudRate);
                success &= mCommunicationDevice.SetTimeouts(FTDIDeviceReadTimeOutMs, FTDIDeviceWriteTimeOutMs);
                success &= mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);

                if (success)
                {
                    Stopwatch watch = new Stopwatch();
                    uint numPreceedingBytesToIgnore = 0;

                    string addressSendPath = "break-toggle";
                    DisplayStatusMessage("Slow init SendSlowInit: device=" + mCommunicationDevice.Type
                        + ", path=" + addressSendPath
                        + ", address=0x" + connectAddress.ToString("X2")
                        + ", format=" + (int)numDataBits + SlowInitParityLabel(parity).Substring(0, 1) + "1"
                        + ", post-address baud=" + currentBaudRate + ".", StatusMessageType.LOG);

                    bool sentSlowInitAddress = SendSlowInitAddress_UsingBreak(connectAddress, numDataBits, parity, out numPreceedingBytesToIgnore, reportPercent);
                    if (!sentSlowInitAddress && (mCommunicationDevice.Type == DeviceType.CH340))
                    {
                        DisplayStatusMessage("CH340 slow init: break-toggle send failed, trying low-baud UART.", StatusMessageType.LOG);
                        addressSendPath = "CH340 low-baud UART";
                        sentSlowInitAddress = SendSlowInitAddress_CH340_UsingLowBaudUart(connectAddress, numDataBits, parity, out numPreceedingBytesToIgnore);
                    }

                    if (!sentSlowInitAddress)
                    {
                        NoteSlowInitFailure("The address byte was not sent.");
                        DisplayStatusMessage("Slow init: address send failed via " + addressSendPath + ".", StatusMessageType.LOG);
                    }

                    if (sentSlowInitAddress)
                    {
                        Stopwatch postAddressWatch = EnableSlowInitTimingLog ? Stopwatch.StartNew() : null;

                        DisplayStatusMessage("Slow init: ignoring " + numPreceedingBytesToIgnore
                            + " preceding byte(s) before sync.", StatusMessageType.LOG);
                        LogSlowInitRxQueue("before sync read");

                        // Some ECUs (e.g. EDC15) send sync byte later than W1Max (e.g. 405ms vs 300ms).
                        // Address 0x33 is timed from the start of the stop bit, so its caller passes a longer window.
                        if (syncReadTimeoutMs == 0)
                        {
                            syncReadTimeoutMs = (uint)SlowInitConnectionTiming.W1Max;
                        }

                        success &= mCommunicationDevice.SetTimeouts(syncReadTimeoutMs, FTDIDeviceWriteTimeOutMs);

                        // Discard dumb-echo / break-transition bytes before waiting for ECU 0x55
                        if (numPreceedingBytesToIgnore > 0)
                        {
                            byte[] echoDiscard = new byte[numPreceedingBytesToIgnore];
                            uint numEchoBytesRead = 0;
                            bool echoReadSuccess = mCommunicationDevice.Read(echoDiscard, numPreceedingBytesToIgnore, ref numEchoBytesRead, syncReadTimeoutMs);
                            DisplayStatusMessage("Slow init echo discard: success=" + echoReadSuccess
                                + ", requested=" + numPreceedingBytesToIgnore
                                + ", read=" + numEchoBytesRead
                                + ", raw=[" + FormatSlowInitHexDump(echoDiscard, numEchoBytesRead) + "].", StatusMessageType.LOG);
                            LogSlowInitRxQueue("after echo discard");
                        }

                        // FTDI Read returns before the byte arrives. CH340 Read waits out the timeout.
                        // Stay at the listen baud until a byte arrives or the window ends.
                        byte[] syncByte = new byte[1];
                        uint numSyncBytesRead = 0;
                        bool readSuccess = false;
                        Stopwatch syncWait = Stopwatch.StartNew();
                        while (syncWait.ElapsedMilliseconds <= syncReadTimeoutMs)
                        {
                            long elapsed = syncWait.ElapsedMilliseconds;
                            uint remain = (uint)(syncReadTimeoutMs - elapsed);
                            if (remain == 0)
                            {
                                remain = 1;
                            }

                            uint got = 0;
                            readSuccess = mCommunicationDevice.Read(syncByte, 1, ref got, remain);
                            if (!readSuccess || (got > 0))
                            {
                                numSyncBytesRead = got;
                                break;
                            }

                            if (syncWait.ElapsedMilliseconds == elapsed)
                            {
                                Thread.Sleep(1);
                            }
                        }

                        DisplayStatusMessage("Slow init sync read: success=" + readSuccess
                            + ", requested=1, read=" + numSyncBytesRead
                            + ", raw=[" + FormatSlowInitHexDump(syncByte, numSyncBytesRead) + "].", StatusMessageType.LOG);
                        if (EnableSlowInitTimingLog)
                        {
                            DisplayStatusMessage("Slow init: " + postAddressWatch.ElapsedMilliseconds
                                + " ms from address send complete to sync read return.", StatusMessageType.DEV);
                        }

                        watch.Reset(); watch.Start();//start timing for first key byte

                        //TODO: handle multiple sync bytes


                        bool readSyncByte = false;

                        //check if we read the sync byte
                        if (readSuccess && (numSyncBytesRead > 0))
                        {
                            readSyncByte = true;

                            if (syncByte[0] != 0x55)
                            {
                                if (!guessBaud)
                                {
                                    NoteSlowInitFailure("Sync byte was 0x" + syncByte[0].ToString("X2") + ", not 0x55.");
                                    DisplayStatusMessage("Slow init sync byte 0x" + syncByte[0].ToString("X2")
                                        + " was not 0x55 at " + currentBaudRate + " baud.", StatusMessageType.LOG);
                                    readSyncByte = false;
                                }
                                else
                                {
                                    currentBaudRate = SECONDARY_SLOW_INIT_BAUD_RATE;
                                    success &= WaitForDeviceTransmitDrain(SLOW_INIT_TX_DRAIN_TIMEOUT_MS);
                                    success &= mCommunicationDevice.SetBaudRate(currentBaudRate);

                                    DisplayStatusMessage("Read incorrect sync byte 0x"
                                        + syncByte[0].ToString("X2")
                                        + " (expected 0x55), guessing baud rate is actually " + currentBaudRate + ".", StatusMessageType.LOG);

                                    if (!success)
                                    {
                                        NoteSlowInitFailure("The baud was not changed.");
                                        DisplayStatusMessage("Failed to set new baud rate based on sync byte.", StatusMessageType.LOG);
                                        readSyncByte = false;
                                    }
                                }
                            }
                            else
                            {
                                DisplayStatusMessage("Slow init sync byte 0x55 OK at " + currentBaudRate + " baud.", StatusMessageType.LOG);
                            }
                        }
                        else if (!guessBaud)
                        {
                            readSyncByte = false;
                            NoteSlowInitFailure("The sync byte was not read.");
                            DisplayStatusMessage("Failed to read sync byte at " + currentBaudRate + " baud (readSuccess=" + readSuccess
                                + ", read=" + numSyncBytesRead + ").", StatusMessageType.LOG);
                            LogSlowInitRxQueue("after failed sync read");
                        }
                        else
                        {
                            readSyncByte = true;

                            currentBaudRate = SECONDARY_SLOW_INIT_BAUD_RATE;
                            success &= WaitForDeviceTransmitDrain(SLOW_INIT_TX_DRAIN_TIMEOUT_MS);
                            success &= mCommunicationDevice.SetBaudRate(currentBaudRate);

                            DisplayStatusMessage("Failed to read sync byte (readSuccess=" + readSuccess
                                + ", read=" + numSyncBytesRead
                                + "), guessing baud rate is actually " + currentBaudRate + ".", StatusMessageType.LOG);
                            LogSlowInitRxQueue("after failed sync read");

                            if (!success)
                            {
                                NoteSlowInitFailure("The baud was not changed.");
                                DisplayStatusMessage("Failed to set new baud rate based on sync byte.", StatusMessageType.LOG);
                                readSyncByte = false;
                            }
                        }

                        if (readSyncByte)
                        {
                            success &= mCommunicationDevice.SetTimeouts(1, FTDIDeviceWriteTimeOutMs);

                            if (success)
                            {
                                LogSlowInitRxQueue("before key bytes at " + currentBaudRate + " baud");

                                //read the key bytes
                                List<byte> keyBytes = new List<byte>();
                                uint numBytesRead = 0;
                                byte[] keyByteData = new byte[2];
                                uint numKeyBytesToRead = 2;//try to read two key bytes to start

                                long lastReadTime = 0;
                                uint keyByteTimeOut = (uint)SlowInitConnectionTiming.W2Max;
                                uint lastChanceKeyByteTimeOut = keyByteTimeOut * 2;
                                // Stop once two key bytes are in. Waiting W3Max for a third burns most of ISO W4 (issue #95).
                                do
                                {
                                    lastReadTime = watch.ElapsedMilliseconds;
                                    bool keyByteReadSuccess = mCommunicationDevice.Read(keyByteData, numKeyBytesToRead, ref numBytesRead, 1);

                                    if (keyByteReadSuccess && (numBytesRead > 0))
                                    {
                                        //ignore old bit bang data
                                        //if(keyByteData[0] != 0xFF)
                                        {
                                            watch.Reset(); watch.Start();//restart timing after each key byte

                                            //only try to read one byte at a time and change the time outs after the first key byte
                                            if (keyBytes.Count == 0)
                                            {
                                                keyByteTimeOut = (uint)SlowInitConnectionTiming.W3Max;
                                                numKeyBytesToRead = 1;
                                            }

                                            for (int x = 0; x < numBytesRead; ++x)
                                            {
                                                keyBytes.Add(keyByteData[x]);
                                            }
                                        }
                                    }
                                } while ((keyBytes.Count < 2) && ((lastReadTime < keyByteTimeOut) || (lastReadTime < lastChanceKeyByteTimeOut)));

                                //did we read enough key bytes?
                                //todo: according to the spec there could be more than two key bytes
                                if (keyBytes.Count >= 2)
                                {
                                    // Begin critical timing (ISO 14230 W4): from here through Write,
                                    // elapsed since last key byte must stay 25-50 ms. No logging in this block
                                    // (issue #95 / #76 DisplayStatusMessage can exceed W4Max on a loaded host).
                                    success &= mCommunicationDevice.SetTimeouts(FTDIDeviceReadTimeOutMs, FTDIDeviceWriteTimeOutMs);

                                    byte lastKeyByte = keyBytes[keyBytes.Count - 1];
                                    bool framedAt9600 = false;
                                    if (success && SlowInitListenBaudIs9600(currentBaudRate, keyBytes[0], lastKeyByte))
                                    {
                                        if (mCommunicationDevice.SetBaudRate(SECONDARY_SLOW_INIT_BAUD_RATE))
                                        {
                                            currentBaudRate = SECONDARY_SLOW_INIT_BAUD_RATE;
                                            lastKeyByte = KeyByteWithOddParity(lastKeyByte);
                                            keyBytes[keyBytes.Count - 1] = lastKeyByte;
                                            framedAt9600 = true;
                                        }
                                        else
                                        {
                                            success = false;
                                        }
                                    }

                                    byte[] keyByteComp = new byte[1];
                                    keyByteComp[0] = (byte)~lastKeyByte;

                                    while (watch.ElapsedMilliseconds < (uint)SlowInitConnectionTiming.W4Min) ;//busy loop

                                    uint numBytesWritten = 0;
                                    success &= mCommunicationDevice.Write(keyByteComp, keyByteComp.Length, ref numBytesWritten, 2) && (numBytesWritten == keyByteComp.Length);
                                    long msAtKeyByteComplementWrite = watch.ElapsedMilliseconds;
                                    watch.Stop();
                                    // End critical timing (W4 send). Logging below is after Write.

                                    if (success && EnableSlowInitTimingLog)
                                    {
                                        StartSlowInitHandshakePhaseWatch();
                                        LogSlowInitHandshakePhase("key byte complement sent");
                                    }

                                    DisplayStatusMessage("Slow init sent key byte complement 0x"
                                        + keyByteComp[0].ToString("X2") + " at "
                                        + msAtKeyByteComplementWrite + " ms (W4 "
                                        + (uint)SlowInitConnectionTiming.W4Min + "-"
                                        + (uint)SlowInitConnectionTiming.W4Max + " ms).", StatusMessageType.LOG);
                                    if (framedAt9600)
                                    {
                                        DisplayStatusMessage("10400 framed a 9600 key byte. Session baud is 9600.", StatusMessageType.LOG);
                                    }

                                    if (EnableSlowInitTimingLog)
                                    {
                                        DisplayStatusMessage("Slow init key byte read finished: count=" + keyBytes.Count
                                            + ", raw=["
                                            + FormatSlowInitHexDump(keyBytes.ToArray(), (uint)keyBytes.Count) + "].", StatusMessageType.LOG);
                                    }

                                    if (success)
                                    {
                                        if (mConsumeTransmitEcho)
                                        {
                                            //read the echo
                                            byte[] echo = new byte[1];
                                            success &= mCommunicationDevice.Read(echo, (uint)echo.Length, ref numBytesRead, DUMB_ADAPTER_ECHO_READ_TIMEOUT_MS) && (numBytesRead == echo.Length);

                                            if (success)
                                            {
                                                DisplayStatusMessage("Slow init key byte complement echo: 0x"
                                                    + echo[0].ToString("X2")
                                                    + " (expected 0x" + keyByteComp[0].ToString("X2") + ").",
                                                    StatusMessageType.LOG);
                                                if (echo[0] == keyByteComp[0])
                                                {
                                                    result = true;
                                                }
                                                else
                                                {
                                                    NoteSlowInitFailure("The key byte complement echo did not match.");
                                                    DisplayStatusMessage("Key byte complement echo didn't match.", StatusMessageType.LOG);
                                                }
                                            }
                                            else
                                            {
                                                NoteSlowInitFailure("The key byte complement echo was not read.");
                                                DisplayStatusMessage("Failed to read echo of key byte complement.", StatusMessageType.LOG);
                                            }
                                        }
                                        else
                                        {
                                            result = true;
                                        }

                                        if(result)
                                        {
                                            //remove the MSB from the key bytes since they are 7 data with parity
                                            keyByte1 = (byte)(keyBytes[0] & 0x7F);
                                            keyByte2 = (byte)(keyBytes[1] & 0x7F);

                                            DisplayStatusMessage("Slow init key bytes (7-bit): KB1=0x" + keyByte1.ToString("X2")
                                                + " KB2=0x" + keyByte2.ToString("X2")
                                                + ", session baud=" + currentBaudRate + ".", StatusMessageType.LOG);

                                            DiagnosticSessionBaudRate = currentBaudRate;
                                        }
                                    }
                                    else
                                    {
                                        NoteSlowInitFailure("The key byte complement was not sent.");
                                        DisplayStatusMessage("Failed to write key byte complement.", StatusMessageType.LOG);
                                    }
                                }
                                else
                                {
                                    NoteSlowInitFailure("Key bytes were not read.");
                                    DisplayStatusMessage("Not enough key bytes, read: " + keyBytes.Count
                                        + " at " + currentBaudRate + " baud after "
                                        + watch.ElapsedMilliseconds + " ms.", StatusMessageType.LOG);
                                    LogSlowInitRxQueue("after key byte timeout");
                                }
                            }
                            else
                            {
                                NoteSlowInitFailure("The device was not ready.");
                                DisplayStatusMessage("Failed to set time outs to read key bytes.", StatusMessageType.LOG);
                            }
                        }
                        else
                        {
//TODO: need to better handle the ftdi status here, multiple errors can send us here depending of if we detect baud rate or not
                            if ((numSyncBytesRead > 0) && (syncByte[0] != 0x55))
                            {
                                NoteSlowInitFailure("Sync byte was 0x" + syncByte[0].ToString("X2") + ", not 0x55.");
                                DisplayStatusMessage("Read incorrect sync byte: " + syncByte[0].ToString("X2"), StatusMessageType.LOG);
                            }
                            else
                            {
                                NoteSlowInitFailure("The sync byte was not read.");
                                DisplayStatusMessage("Failed to read sync byte. Read " + numSyncBytesRead + " bytes.", StatusMessageType.LOG);
                            }
                        }

                        //need to read the address complement if this slow init started a KWP2000 session
                        // UART is already 8N1 from connect; do not SetDataCharacteristics here (issue #95 / 1.9.4.3)
                        if (result && IsKeyByte1ValidKWP2000(keyByte1, false) && IsKeyByte2ValidKWP2000(keyByte2, false))
                        {
                            // FTDI Read waits SetTimeouts per attempt; apply W4 window so we do not wait DeviceReadTimeOutMs (~1-2 s)
                            success &= mCommunicationDevice.SetTimeouts(SLOW_INIT_ADDRESS_COMPLEMENT_READ_TIMEOUT_MS, FTDIDeviceWriteTimeOutMs);

                            LogSlowInitHandshakePhase("address complement read start");

                            //read the complement of the address
                            byte[] addressComplement = new byte[1];
                            uint numBytesRead = 0;
                            success &= mCommunicationDevice.Read(addressComplement, (uint)addressComplement.Length, ref numBytesRead, SLOW_INIT_ADDRESS_COMPLEMENT_READ_TIMEOUT_MS);

                            LogSlowInitHandshakePhase("address complement read done",
                                numBytesRead > 0 ? addressComplement[0] : null,
                                success && (numBytesRead == addressComplement.Length) && (addressComplement[0] == (byte)~connectAddress));

                            DisplayStatusMessage("Slow init address complement read: success=" + success
                                + ", read=" + numBytesRead
                                + ", value=0x" + (numBytesRead > 0 ? addressComplement[0].ToString("X2") : "??")
                                + ", expected=0x" + ((byte)~connectAddress).ToString("X2") + ".", StatusMessageType.LOG);

                            if (!success || (numBytesRead != addressComplement.Length) || (addressComplement[0] != (byte)~connectAddress))
                            {
                                result = false;
                                NoteSlowInitFailure("The address complement was not read.");
                                DisplayStatusMessage("Failed to read address complement.", StatusMessageType.LOG);
                            }
                        }
                        else if (result)
                        {
                            DisplayStatusMessage("Slow init: skipping address complement (KWP1281 or invalid KWP2000 key bytes KB1=0x"
                                + keyByte1.ToString("X2") + " KB2=0x" + keyByte2.ToString("X2") + ").", StatusMessageType.LOG);
                        }
                    }
                }
                else
                {
                    NoteSlowInitFailure("The device was not ready.");
                    DisplayStatusMessage("Failed to setup " + (mCommunicationDevice?.Type.ToString() ?? "communication") + " device for slow init.", StatusMessageType.LOG);
                }

                if (!result)
                {
                    //failed to connect so purge the buffers
                    ClearMessageBuffers();
                    mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
                }

                success &= mCommunicationDevice.SetTimeouts(FTDIDeviceReadTimeOutMs, FTDIDeviceWriteTimeOutMs);
                success &= mCommunicationDevice.SetDataCharacteristics(DataBits.Bits8, StopBits.Bits1, Parity.None);
            }

            return result;
        }

        internal enum KWP1281BlockTitle : byte
        {
            RequestClearDTCs = 0x05,
            RequestEndCommunication = 0x06,
            RequestReadDTCs = 0x07,
            Acknowledge = 0x09,
            RequestReadMeasuringGroup = 0x29,
            ReponseReadMeasuringGroup = 0xE7,
            ASCIIData = 0xF6,
            ResponseReadDTCs = 0xFC
        };

        [DefaultValue(KWP2000SettingsDefaults.KWP1281_TesterMinTimeToSendByteComplementMS)]
        public uint KWP1281_TesterMinTimeToSendByteComplementMS
        {
            get
            {
                return _KWP1281_TesterMinTimeToSendByteComplementMS;
            }
            set
            {
                if (_KWP1281_TesterMinTimeToSendByteComplementMS != value)
                {
                    _KWP1281_TesterMinTimeToSendByteComplementMS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("KWP1281_TesterMinTimeToSendByteComplementMS"));
                }
            }

        }
        private uint _KWP1281_TesterMinTimeToSendByteComplementMS = KWP2000SettingsDefaults.KWP1281_TesterMinTimeToSendByteComplementMS;

        [DefaultValue(KWP2000SettingsDefaults.KWP1281_TesterMinTimeToSendResponseMessageMS)]
        public uint KWP1281_TesterMinTimeToSendResponseMessageMS
        {
            get
            {
                return _KWP1281_TesterMinTimeToSendResponseMessageMS;
            }
            set
            {
                if (_KWP1281_TesterMinTimeToSendResponseMessageMS != value)
                {
                    _KWP1281_TesterMinTimeToSendResponseMessageMS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("KWP1281_TesterMinTimeToSendResponseMessageMS"));
                }
            }
        }
        private uint _KWP1281_TesterMinTimeToSendResponseMessageMS = KWP2000SettingsDefaults.KWP1281_TesterMinTimeToSendResponseMessageMS;

        [DefaultValue(KWP2000SettingsDefaults.KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS)]
        public uint KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS
        {
            get
            {
                return _KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS;
            }
            set
            {
                if (_KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS != value)
                {
                    _KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS"));
                }
            }
        }
        private uint _KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS = KWP2000SettingsDefaults.KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS;

        private bool KWP1281ReadByte(out byte readByte, bool sendComp)
        {
            bool result = false;
            Stopwatch stopwatch = new Stopwatch();

            //read the byte
            byte[] tempData = new byte[1];
            uint numBytesRead = 0;
            bool success = mCommunicationDevice.Read(tempData, 1, ref numBytesRead, KWP1281_ECU_BYTE_READ_TIMEOUT_MS) && (numBytesRead == 1);

            if (mSlowInitHandshakePhaseWatchActive && !mSlowInitKWP1281FirstByteLogged)
            {
                mSlowInitKWP1281FirstByteLogged = true;
                LogSlowInitHandshakePhase("first KWP1281 byte read",
                    success ? tempData[0] : null,
                    success);
            }

            stopwatch.Start();

            if (success)
            {
                readByte = tempData[0];

                if (sendComp)
                {
                    //send the complement ack
                    byte[] tempDataComplement = new byte[1];
                    tempDataComplement[0] = (byte)~tempData[0];
                    uint numBytesWritten = 0;

                    while (stopwatch.ElapsedMilliseconds < KWP1281_TesterMinTimeToSendByteComplementMS) ;//busy loop

                    success &= mCommunicationDevice.Write(tempDataComplement, 1, ref numBytesWritten, 2) && (numBytesWritten == 1);

                    if (success)
                    {
                        if (mConsumeTransmitEcho)
                        {
                            //read the echo
                            byte[] tempDataEcho = new byte[1];
                            success &= mCommunicationDevice.Read(tempDataEcho, 1, ref numBytesRead, DUMB_ADAPTER_ECHO_READ_TIMEOUT_MS) && (numBytesRead == 1);

                            if (success && (numBytesRead == 1) && (tempDataEcho[0] == tempDataComplement[0]))
                            {
                                result = true;
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to read KWP1281 byte complement echo.", StatusMessageType.DEV);
                            }
                        }
                        else
                        {
                            result = true;
                        }
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to write KWP1281 byte complement.", StatusMessageType.DEV);
                    }
                }
                else
                {
                    result = true;
                }
            }
            else
            {
                readByte = 0;
                DisplayStatusMessage("Failed to read KWP1281 byte.", StatusMessageType.DEV);
            }

            return result;
        }

        private bool KWP1281SendByte(byte sendByte, bool requireComp)
        {
            bool result = false;

            Stopwatch stopwatch = new Stopwatch();
            stopwatch.Start();

            //write the byte
            byte[] tempData = new byte[1];
            tempData[0] = sendByte;
            uint numBytesWritten = 0;

            while (stopwatch.ElapsedMilliseconds < KWP1281_TesterMinTimeToSendNextByteAfterReceivingComplementMS) ;//busy loop

            bool success = mCommunicationDevice.Write(tempData, 1, ref numBytesWritten, 2) && (numBytesWritten == 1);

            if (success)
            {
                if(mConsumeTransmitEcho)
                {
                    //read the echo
                    byte[] tempEchoData = new byte[1];
                    uint numBytesRead = 0;
                    success &= mCommunicationDevice.Read(tempEchoData, 1, ref numBytesRead, DUMB_ADAPTER_ECHO_READ_TIMEOUT_MS) && (numBytesRead == 1);

                    if (success && (numBytesRead == 1) && (tempData[0] == tempEchoData[0]))
                    {
                        result = true;
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to read byte echo", StatusMessageType.DEV);
                    }
                }

                if (requireComp)
                {
                    result = false;

                    //read the complement response
                    byte[] tempDataComplement = new byte[1];
                    uint numBytesRead = 0;
                    success &= mCommunicationDevice.Read(tempDataComplement, 1, ref numBytesRead, KWP1281_ECU_BYTE_READ_TIMEOUT_MS) && (numBytesRead == 1);

                    if (success && (numBytesRead == 1) && (tempData[0] == (byte)~tempDataComplement[0]))
                    {
                        result = true;
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to read byte complement", StatusMessageType.DEV);
                    }
                }
                else
                {
                    result = true;
                }
            }
            else
            {
                DisplayStatusMessage("Failed to write byte", StatusMessageType.DEV);
            }

            return result;
        }

        internal class KWP1281Block
        {
            public byte mBlockCounter;
            public byte mBlockTitle;
            public byte[] mBlockData;
        }

        // First byte of a 0xF6 ident block may have bit 7 set: extra ident is
        // available via block title 0x00. The character is the low 7 bits
        // (0xB0 -> '0', so the displayed ident does not keep the high bit).
        private static byte Kwp1281IdentDisplayByte(byte curByte, int index)
        {
            if (index == 0)
            {
                return (byte)(curByte & 0x7F);
            }

            return curByte;
        }

        private static string Kwp1281IdentBlockToAscii(byte[] blockData)
        {
            if (blockData == null)
            {
                return "";
            }

            string text = "";
            for (int i = 0; i < blockData.Length; i++)
            {
                byte curByte = Kwp1281IdentDisplayByte(blockData[i], i);
                if (curByte == 0)
                {
                    break;
                }

                text += (char)curByte;
            }

            return text;
        }

        internal bool KWP1281ReadBlock(out KWP1281Block messageBlock)
        {
            bool result = false;
            messageBlock = null;

            byte blockLength = 0;
            if (KWP1281ReadByte(out blockLength, true))
            {
                byte blockCounter = 0;
                if (KWP1281ReadByte(out blockCounter, true))
                {
                    byte blockTitle = 0;
                    if (KWP1281ReadByte(out blockTitle, true))
                    {
                        bool readAllData = true;
                        byte[] blockData = null;
                        int dataSize = Math.Max(0, blockLength - 3);

                        if (dataSize > 0)
                        {
                            blockData = new byte[dataSize];
                            for (int currentBlockDataIndex = 0; currentBlockDataIndex < dataSize; currentBlockDataIndex++)
                            {
                                if (!KWP1281ReadByte(out blockData[currentBlockDataIndex], true))
                                {
                                    DisplayStatusMessage("Failed to read KWP1281 block data byte.", StatusMessageType.LOG);
                                    readAllData = false;
                                    break;
                                }
                            }
                        }

                        if (readAllData)
                        {
                            byte blockEnd = 0;
                            if (KWP1281ReadByte(out blockEnd, false))
                            {
                                if (blockEnd == 0x03)
                                {
                                    result = true;

                                    messageBlock = new KWP1281Block();
                                    messageBlock.mBlockCounter = blockCounter;
                                    messageBlock.mBlockTitle = blockTitle;
                                    messageBlock.mBlockData = blockData;
                                }
                                else
                                {
                                    DisplayStatusMessage("Final byte of KWP1281 message was not block end byte.", StatusMessageType.LOG);
                                }
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to read KWP1281 block end byte.", StatusMessageType.LOG);
                            }
                        }
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to read KWP1281 block title byte.", StatusMessageType.LOG);
                    }
                }
                else
                {
                    DisplayStatusMessage("Failed to read KWP1281 block counter byte.", StatusMessageType.LOG);
                }
            }
            else
            {
                DisplayStatusMessage("Failed to read KWP1281 block length byte.", StatusMessageType.LOG);
            }

            if (result && !mKWP1281QuietBlocks)
            {
                DisplayStatusMessage("KWP1281 read block", StatusMessageType.LOG);
#if DEBUG
                string statusMessage = "KWP1281 read block data: 0x" + blockLength.ToString("X2") + ", 0x" + messageBlock.mBlockCounter.ToString("X2") + ", 0x" + messageBlock.mBlockTitle.ToString("X2") + ", 0x";

                if (messageBlock.mBlockData != null)
                {
                    foreach (byte curByte in messageBlock.mBlockData)
                    {
                        statusMessage += curByte.ToString("X2") + ", 0x";
                    }
                }

                statusMessage += "03";
                DisplayStatusMessage(statusMessage, StatusMessageType.DEV);

                //check for ASCII block
                if (messageBlock.mBlockTitle == (byte)KWP1281BlockTitle.ASCIIData)
                {
                    string asciiMessage = "KWP1281 block ASCII: \"";

                    if (messageBlock.mBlockData != null)
                    {
                        for (int i = 0; i < messageBlock.mBlockData.Length; i++)
                        {
                            char curChar = (char)Kwp1281IdentDisplayByte(messageBlock.mBlockData[i], i);
                            // Sanitize null and other unprintable characters
                            if (curChar == '\0')
                            {
                                asciiMessage += "\\x00";
                            }
                            else if (char.IsControl(curChar) && !char.IsWhiteSpace(curChar))
                            {
                                // Replace other control characters with hex representation
                                asciiMessage += "\\x" + ((byte)curChar).ToString("X2");
                            }
                            else
                            {
                                asciiMessage += curChar;
                            }
                        }
                    }

                    asciiMessage += "\"";

                    DisplayStatusMessage(asciiMessage, StatusMessageType.DEV);
                }
#endif
            }
            else if (!result)
            {
                DisplayStatusMessage("KWP1281 read block failed.", StatusMessageType.LOG);
            }

            return result;
        }

        internal bool KWP1281SendBlock(KWP1281Block messageBlock)
        {
            bool result = false;

            byte blockLength = 3;

            if(messageBlock.mBlockData != null)
            {
                blockLength += (byte)messageBlock.mBlockData.Length;
            }

            if (KWP1281SendByte(blockLength, true))
            {
                if (KWP1281SendByte(messageBlock.mBlockCounter, true))
                {
                    if (KWP1281SendByte(messageBlock.mBlockTitle, true))
                    {
                        bool wroteAllData = true;

                        if (messageBlock.mBlockData != null)
                        {
                            for (int currentBlockDataIndex = 0; currentBlockDataIndex < messageBlock.mBlockData.Length; currentBlockDataIndex++)
                            {
                                if (!KWP1281SendByte(messageBlock.mBlockData[currentBlockDataIndex], true))
                                {
                                    DisplayStatusMessage("Failed to write KWP1281 block data byte.", StatusMessageType.LOG);
                                    wroteAllData = false;
                                    break;
                                }
                            }
                        }

                        if (wroteAllData)
                        {
                            if (KWP1281SendByte(0x03, false))
                            {
                                result = true;
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to write KWP1281 block end byte.", StatusMessageType.LOG);
                            }
                        }
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to write KWP1281 block title byte.", StatusMessageType.LOG);
                    }
                }
                else
                {
                    DisplayStatusMessage("Failed to write KWP1281 block counter byte.", StatusMessageType.LOG);
                }
            }
            else
            {
                DisplayStatusMessage("Failed to write KWP1281 block length byte.", StatusMessageType.LOG);
            }

#if DEBUG
            if (!mKWP1281QuietBlocks)
            {
            string statusMessage = "KWP1281 sending block data: 0x" + blockLength.ToString("X2") + ", 0x" + messageBlock.mBlockCounter.ToString("X2") + ", 0x" + messageBlock.mBlockTitle.ToString("X2") + ", 0x";

            if(messageBlock.mBlockData != null)
            {
                foreach(byte curByte in messageBlock.mBlockData)
                {
                    statusMessage += curByte.ToString("X2") + ", 0x";
                }
            }

            statusMessage += "03";
            DisplayStatusMessage(statusMessage, StatusMessageType.DEV);
            }
#endif

            if (result && !mKWP1281QuietBlocks)
            {
                DisplayStatusMessage("KWP1281 sent block", StatusMessageType.LOG);
            }
            else if (!result)
            {
                DisplayStatusMessage("KWP1281 send block FAILED", StatusMessageType.LOG);
            }

            return result;
        }

        private bool KWP1281SendAckBlock(KWP1281Block messageBlock)
        {
            bool result = false;

            KWP1281Block ackBlock = new KWP1281Block();
            ackBlock.mBlockCounter = (byte)(messageBlock.mBlockCounter + 1);
            ackBlock.mBlockTitle = (byte)KWP1281BlockTitle.Acknowledge;
            ackBlock.mBlockData = null;
            result = KWP1281SendBlock(ackBlock);

            return result;
        }

        private bool KWP1281ReadBlockAndAck(out KWP1281Block messageBlock)
        {
            bool result = KWP1281ReadBlock(out messageBlock);

            if (result)
            {
                Stopwatch stopwatch = new Stopwatch();
                stopwatch.Start();
                long overshootMs = WaitUntilElapsedMs(stopwatch, KWP1281_TesterMinTimeToSendResponseMessageMS);

                result = KWP1281SendAckBlock(messageBlock);
                LogWaitUntilOvershoot("kwp1281-ack", KWP1281_TesterMinTimeToSendResponseMessageMS, overshootMs);
            }

            return result;
        }

        private bool KWP1281RunShortSession()
        {
            bool sendOK = true;

            LogSlowInitHandshakePhase("KWP1281 session start");

            mCommunicationDevice.SetTimeouts(KWP1281_ECU_BYTE_READ_TIMEOUT_MS, FTDIDeviceWriteTimeOutMs);
            mCommunicationDevice.SetDataCharacteristics(DataBits.Bits8, StopBits.Bits1, Parity.None);

            while (sendOK)
            {
                KWP1281Block messageBlock = null;
                sendOK = KWP1281ReadBlock(out messageBlock);

                if (sendOK)
                {
                    Stopwatch stopwatch = new Stopwatch();
                    stopwatch.Start();
                    long overshootMs = WaitUntilElapsedMs(stopwatch, KWP1281_TesterMinTimeToSendResponseMessageMS);

                    if (messageBlock.mBlockTitle != (byte)KWP1281BlockTitle.Acknowledge)
                    {
                        sendOK = KWP1281SendAckBlock(messageBlock);
                        if (!sendOK)
                        {
                            DisplayStatusMessage("Failed to send acknowledgement block", StatusMessageType.DEV);
                        }
                    }
                    else
                    {
                        KWP1281Block endBlock = new KWP1281Block();
                        endBlock.mBlockTitle = (byte)KWP1281BlockTitle.RequestEndCommunication;
                        endBlock.mBlockData = null;
                        endBlock.mBlockCounter = (byte)(messageBlock.mBlockCounter + 1);

                        sendOK = KWP1281SendBlock(endBlock);
                        if (!sendOK)
                        {
                            DisplayStatusMessage("Failed to send end block", StatusMessageType.DEV);
                        }
                    }

                    LogWaitUntilOvershoot("kwp1281-ack", KWP1281_TesterMinTimeToSendResponseMessageMS, overshootMs);

                    if ((messageBlock.mBlockTitle == (byte)KWP1281BlockTitle.Acknowledge) && sendOK)
                    {
                        break;
                    }

                    //check for ASCII block
                    if (messageBlock.mBlockTitle == (byte)KWP1281BlockTitle.ASCIIData)
                    {
                        mKwp1281IdentLines.Add(Kwp1281IdentBlockToAscii(messageBlock.mBlockData));
                    }
                }
                else
                {
                    DisplayStatusMessage("Failed to read block", StatusMessageType.DEV);
                }
            }

            string ident = string.Concat(mKwp1281IdentLines);
            if ((ident.Length > 0) && sendOK)
            {
                Kwp1281ConnectInfo = ident;
                DisplayStatusMessage("KWP1281 connect info: " + ident, StatusMessageType.USER);
                if (KWP2000RamProgramIdent.ContainsRamProgramIdent(ident))
                {
                    DisplayStatusMessage(KWP2000RamProgramIdent.UserStatusMessage, StatusMessageType.USER);
                }
            }
            else
            {
                DisplayStatusMessage("Failed to read KWP1281 connect info.", StatusMessageType.USER);
            }

            mCommunicationDevice.SetTimeouts(FTDIDeviceReadTimeOutMs, FTDIDeviceWriteTimeOutMs);

            return sendOK;
        }

        // Sleep (target - SleepOverheadMs) then spin to the tick deadline. Returns overshoot ms. Does not log.
        private static long WaitUntilElapsedMs(Stopwatch watch, long targetMs)
        {
            return WaitUntilElapsedTicks(watch, targetMs * Stopwatch.Frequency / 1000);
        }

        private static long WaitUntilElapsedTicks(Stopwatch watch, long targetTicks)
        {
            long remainingTicks = targetTicks - watch.ElapsedTicks;
            if (remainingTicks > 0)
            {
                long remainingMs = remainingTicks * 1000 / Stopwatch.Frequency;
                if (remainingMs > SleepOverheadMs)
                {
                    Thread.Sleep((int)(remainingMs - SleepOverheadMs));
                }
            }

            while (watch.ElapsedTicks < targetTicks)
            {
                ;
            }

            long overshootTicks = watch.ElapsedTicks - targetTicks;
            if (overshootTicks <= 0)
            {
                return 0;
            }

            return overshootTicks * 1000 / Stopwatch.Frequency;
        }

        void LogWaitUntilOvershoot(string label, long expectedMs, long overshootMs)
        {
            if (overshootMs > 0)
            {
                DisplayStatusMessage("WaitUntil " + label + ": expected=" + expectedMs
                    + " ms overshoot=" + overshootMs + " ms.", StatusMessageType.LOG);
            }
        }

        // Second wake at 0x01 stayed KWP1281. Full Read uses that session.
        public bool IsHeldKWP1281Session { get; private set; }

        internal void LeaveHeldKWP1281()
        {
            IsHeldKWP1281Session = false;
        }

        // Read faults on the held session, then clear them when asked. No programming speed byte.
        public void RequestHeldKWP1281Dtcs(bool clearAfterRead, Action<bool, string> finished)
        {
            HeldKWP1281Read.RequestDtcs(clearAfterRead, finished);
        }

        // Copy the 24C02 from the 0xC000 window. Read only.
        public void RequestHeldKWP1281Eeprom(Action<bool, byte[]> finished)
        {
            HeldKWP1281Read.RequestKWP1281EepromRead((ok, calibration, eeprom) =>
            {
                if (finished != null)
                {
                    finished(ok, eeprom);
                }
            }, null);
        }

        internal bool mKWP1281QuietBlocks;
        internal byte mKWP1281BlockCounter;

        // Greeting block after a held wake. The calibration write matches this string.
        public string Kwp1281ConnectInfo { get; private set; }

        // ASCII blocks from the short connect. The held greeting does not replace these.
        private readonly List<string> mKwp1281IdentLines = new List<string>();

        // First block is the part number. Later blocks are one component string.
        internal static List<string> IdentLinesForPrint(IEnumerable<string> blocks, string greeting)
        {
            var parts = new List<string>();
            if (blocks != null)
            {
                foreach (string block in blocks)
                {
                    AddIdentText(parts, block);
                }
            }

            if (parts.Count == 0)
            {
                AddIdentText(parts, greeting);
            }

            return FormatHeldIdentLines(parts);
        }

        public List<string> HeldConnectLines()
        {
            return IdentLinesForPrint(mKwp1281IdentLines, Kwp1281ConnectInfo);
        }

        const string PartHeader = "Part Number: ";
        const string ComponentHeader = "Component String: ";

        private static List<string> FormatHeldIdentLines(List<string> parts)
        {
            var lines = new List<string>();
            if ((parts == null) || (parts.Count == 0))
            {
                return lines;
            }

            string pad = new string(' ', ComponentHeader.Length - PartHeader.Length);
            lines.Add(PartHeader + pad + parts[0]);
            if (parts.Count < 2)
            {
                return lines;
            }

            lines.Add(ComponentHeader + parts[1]);
            string indent = new string(' ', ComponentHeader.Length);
            for (int i = 2; i < parts.Count; i++)
            {
                lines.Add(indent + parts[i]);
            }

            return lines;
        }

        private static void AddIdentText(List<string> parts, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            parts.Add(text.TrimEnd());
        }


        // Key bytes from one slow-init wake.
        // A second wake uses the same address. Connect does not switch to 0x11.
        public static bool SlowInitNeedsSecondWake(byte keyByte1, byte keyByte2)
        {
            return (keyByte1 == KWP_1281_PROTOCOL_KEY_BYTE_1) && (keyByte2 == KWP_1281_PROTOCOL_KEY_BYTE_2);
        }

        public static bool SlowInitHoldsKwp1281(byte address, byte keyByte1, byte keyByte2)
        {
            return (address == DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS) && SlowInitNeedsSecondWake(keyByte1, keyByte2);
        }

        public static bool SlowInitAcceptsKwp2000(byte keyByte1, byte keyByte2)
        {
            return (keyByte2 != KWP_1281_PROTOCOL_KEY_BYTE_2)
                && IsKeyByte1ValidKWP2000(keyByte1, false)
                && IsKeyByte2ValidKWP2000(keyByte2, false);
        }

        protected bool Connect_SlowInit()
        {
            bool slowInitSuccess = false;
            byte keyByte1; byte keyByte2;
            mSlowInitFailure = null;

            DisplayStatusMessage("Starting slow init connection to 0x" + mConnectAddress.ToString("X2") + ".", StatusMessageType.PROGRESS);
            uint attempt = NumConnectionAttempts - mNumConnectionAttemptsRemaining;
            if (attempt > 1)
            {
                DisplayStatusMessage("Retrying slow init to 0x" + mConnectAddress.ToString("X2") + ". Attempt " + attempt + " of " + NumConnectionAttempts + ".", StatusMessageType.PROGRESS);
            }

            lock(mCommunicationDevice)
            {
                if (mCommunicationDevice?.Type == DeviceType.CH340)
                {
                    DisplayStatusMessage("Slow init: applying CH340 KKL DTR pulse before address send.", StatusMessageType.LOG);
                    if (!Ch340CommunicationDevice.ApplyKklDtrPulse(mCommunicationDevice)
                        || !Ch340CommunicationDevice.RestoreKwp2000ControlLines(mCommunicationDevice))
                    {
                        mSlowInitFailure = "CH340 KKL DTR setup failed.";
                        DisplayStatusMessage(mSlowInitFailure, StatusMessageType.PROGRESS);
                        return false;
                    }
                }

                DisplayStatusMessage("Slow init connect: device=" + (mCommunicationDevice?.Type.ToString() ?? "?")
                    + ", address=0x" + mConnectAddress.ToString("X2")
                    + ", KWP1281 addr=0x" + DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS.ToString("X2")
                    + ", KWP2000 addr=0x" + DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS.ToString("X2") + ".", StatusMessageType.LOG);
                if (mConnectAddress == DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS)
                {
                    DisplayStatusMessage("Slow init: user address 0x01. A KWP1281 wake is followed by the same address again. The address is not changed to 0x11.", StatusMessageType.LOG);
                }
                else if (mConnectAddress == DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS)
                {
                    DisplayStatusMessage("Slow init: user address 0x11 - direct KWP2000 slow init (no KWP1281 first). Images that start KWP2000 at 0x01 have no 0x11 entry.", StatusMessageType.LOG);
                }

                // Cold-connect trial: W0Min + W5Min (302 ms). The 1500 ms gap after a
                // KWP1281 session is unchanged. Restore 2600 if a cold programming-session
                // connect or a cold ME7 connect does not answer.
                Stopwatch watch = new Stopwatch(); watch.Start();
                const uint idleTime = (uint)SlowInitConnectionTiming.W0Min + (uint)SlowInitConnectionTiming.W5Min;
                long overshootMs = WaitUntilElapsedMs(watch, idleTime);

                DisplayStatusMessage("Connecting to address 0x" + mConnectAddress.ToString("X2") + ".", StatusMessageType.USER);
                slowInitSuccess = SendSlowInit(mConnectAddress, SlowInitDataBits.Eight, SlowInitParity.None, out keyByte1, out keyByte2);
                LogWaitUntilOvershoot("slow-init-idle", idleTime, overshootMs);

                if (slowInitSuccess)
                {
                    DisplayStatusMessage("Slow init to 0x" + mConnectAddress.ToString("X2") + " succeeded.", StatusMessageType.USER);

                    SetCommunicationPhysicalAddressAndKeyBytes(mConnectAddress, keyByte1, keyByte2);

                    //did the slow init result in a KWP1281 session?
                    if (SlowInitNeedsSecondWake(keyByte1, keyByte2))
                    {
                        DisplayStatusMessage("Slow init: KWP1281 session detected (KB1=0x01 KB2=0x0A), running short KWP1281 session.", StatusMessageType.LOG);
                        DisplayStatusMessage("Reading the KWP1281 greeting.", StatusMessageType.PROGRESS);
                        KWP1281RunShortSession();

                        //wait additional time to give the ECU time to switch to KWP2000
                        watch.Reset(); watch.Start();
                        overshootMs = WaitUntilElapsedMs(watch, TimeBetweenSlowInitForKWP2000MS);

                        DisplayStatusMessage("Connecting to address 0x" + mConnectAddress.ToString("X2") + ".", StatusMessageType.USER);
                        slowInitSuccess = SendSlowInit(mConnectAddress, SlowInitDataBits.Eight, SlowInitParity.None, out keyByte1, out keyByte2);
                        LogWaitUntilOvershoot("kwp1281-gap", TimeBetweenSlowInitForKWP2000MS, overshootMs);

                        if (slowInitSuccess)
                        {
                            DisplayStatusMessage("Slow init to 0x" + mConnectAddress.ToString("X2") + " succeeded.", StatusMessageType.USER);
                        }
                        else if (mSlowInitFailure == null)
                        {
                            mSlowInitFailure = "The second wake was not answered.";
                        }
                    }
                }

                byte connectAddressOverride = mConnectAddress;

                if (slowInitSuccess)
                {
                    SetCommunicationPhysicalAddressAndKeyBytes(mConnectAddress, keyByte1, keyByte2);

                    //did the second slow init result in another KWP1281 session?
                    if (SlowInitHoldsKwp1281(mConnectAddress, keyByte1, keyByte2))
                    {
                        // The second wake did not become KWP2000. Hold this session for the calibration and 24C02 reads.
                        // Do not end it, and do not try 0x11.
                        DisplayStatusMessage("Slow init to 0x" + mConnectAddress.ToString("X2") + " stayed KWP1281. Holding the session for a calibration read.", StatusMessageType.USER);
                        KWP1281Block greeting;
                        if (!KWP1281ReadBlock(out greeting))
                        {
                            mSlowInitFailure = "KWP1281 greeting block was not received.";
                            slowInitSuccess = false;
                        }
                        else
                        {
                            mKWP1281BlockCounter = greeting.mBlockCounter;
                            string ident = "";
                            if (greeting.mBlockTitle == (byte)KWP1281BlockTitle.ASCIIData)
                            {
                                ident = Kwp1281IdentBlockToAscii(greeting.mBlockData);
                            }

                            if (string.IsNullOrEmpty(ident))
                            {
                                ident = "KWP1281";
                            }

                            Kwp1281ConnectInfo = ident;
                            IsHeldKWP1281Session = true;
                            HeldKWP1281Read.NoteConnectGreeting();
                            DisplayStatusMessage("KWP1281 session held. Read Calibration reads 0x0000-0xBFFF, not the full flash.", StatusMessageType.USER);
                            ConnectionStatus = ConnectionStatusType.Connected;
                            return true;
                        }
                    }
                }

                if (slowInitSuccess)
                {
                    //need to update the mConnectAddress here because we had to override it to get here
                    mConnectAddress = connectAddressOverride;
                    SetCommunicationPhysicalAddressAndKeyBytes(mConnectAddress, keyByte1, keyByte2);

                    slowInitSuccess = false;

                    //did the slow init result in something other than a KWP1281 session?
                    if (SlowInitAcceptsKwp2000(keyByte1, keyByte2))
                        {
#if SEND_START_COMM_AFTER_SLOW_INIT
                            {
                                watch.Reset(); watch.Start();

                                var startCommMessage = new KWP2000Message(mConnectAddressMode, TESTER_ADDRESS, mConnectAddress, KWP2000ServiceID.StartCommunication, 0, null);
                                SendMessage(startCommMessage);//queue the message, so we know to expect a response

                                overshootMs = WaitUntilElapsedMs(watch, TimeAfterSlowInitBeforeStartCommMessageMS);//Galletto waits 280ms

                                slowInitSuccess = TransmitMessage(startCommMessage, false, 0);
                                LogWaitUntilOvershoot("startcomm", TimeAfterSlowInitBeforeStartCommMessageMS, overshootMs);

                                if (slowInitSuccess)
                                {
                                    DisplayStatusMessage("Sending start communication request.", StatusMessageType.USER);
                                }
                                else
                                {
                                    DisplayStatusMessage("Failed to transmit KWP2000 StartCommunication message.", StatusMessageType.LOG);
                                }
                            }
#else
                            {
                                slowInitSuccess = true;
                                ConnectionStatus = ConnectionStatusType.Connected;
                            }
#endif
                        }
                        else if (keyByte2 != KWP_1281_PROTOCOL_KEY_BYTE_2)
                        {
                            mSlowInitFailure = "Invalid KWP2000 key bytes: 0x" + keyByte1.ToString("X2") + " 0x" + keyByte2.ToString("X2") + ".";
                        }
                }

                if(slowInitSuccess && ((keyByte2 != KWP_1281_PROTOCOL_KEY_BYTE_2) && (keyByte2 != KWP_2000_PROTOCOL_KEY_BYTE_2)))
                {
                    DisplayStatusMessage("Unknown protocol type defined by second key byte: 0x" + keyByte2.ToString("X2"), StatusMessageType.LOG);
                }
            }

            if (!slowInitSuccess)
            {
                DisplayStatusMessage(mSlowInitFailure ?? "Slow init was not answered.", StatusMessageType.PROGRESS);
            }

            return slowInitSuccess;
        }

        protected void OLD_ConnectionThread_FastInit_FTDI_UsingBitBang()
        {
            const long idleTime = 325;//300 min
            const float lowTime = 0.025f;
            const float highTime = 0.025f;

            const uint BIT_BANG_BAUD_RATE = DEFAULT_COMMUNICATION_BAUD_RATE;
            const uint BIT_WIDTH = 4;//big bang clock is a multiple, supposed to be 16
            const float BAUD_RATE_BIT_TIME = 1.0f / (float)BIT_BANG_BAUD_RATE;

            const uint numLowBits = (uint)(lowTime / BAUD_RATE_BIT_TIME);
            const uint numHighBits = (uint)(highTime / BAUD_RATE_BIT_TIME);

            var startCommMessage = new KWP2000Message(mConnectAddressMode, TESTER_ADDRESS, mConnectAddress, (byte)KWP2000ServiceID.StartCommunication, 0, null);
            byte[] startCommMessageBytes = startCommMessage.GetMessageDataBytes(this);
            const uint MESSAGE_BIT_WIDTH = (BIT_BANG_BAUD_RATE / DEFAULT_COMMUNICATION_BAUD_RATE);
            uint numMessageBits = (uint)startCommMessageBytes.Length * 10 * MESSAGE_BIT_WIDTH;//1 start, 8 data, 1 stop

            uint numInterMessageByteBits = (uint)(((float)P4TesterInterByteTimeMinMsWhenConnecting + 2) / 1000.0f / BAUD_RATE_BIT_TIME);

            byte[] connectionBitData = new byte[(numLowBits + numHighBits + numMessageBits + (numInterMessageByteBits * (startCommMessageBytes.Length - 1))) * BIT_WIDTH];//will be all zeros

#region CalculateConnectionBitData
            const byte HIGH_DATA = 0x01;
            const byte LOW_DATA = 0x00;
            const byte BIT_MODE_MASK = 0xFF;

            int index = 0;

            //low period
            for (int x = 0; x < (numLowBits * BIT_WIDTH); x++)
            {
                connectionBitData[index] = LOW_DATA;
                index++;
            }

            //high period
            for (int x = 0; x < (numHighBits * BIT_WIDTH); x++)
            {
                connectionBitData[index] = HIGH_DATA;
                index++;
            }

            //message bytes
            for (uint x = 0; x < startCommMessageBytes.Length; x++)
            {
                //start bit
                for (int z = 0; z < BIT_WIDTH * MESSAGE_BIT_WIDTH; z++)
                {
                    connectionBitData[index] = LOW_DATA;
                    index++;
                }

                //data bits
                for (int y = 0; y < 8; y++)
                {
                    byte value = LOW_DATA;

                    if ((startCommMessageBytes[x] & (0x01 << y)) != 0)
                    {
                        value = HIGH_DATA;
                    }

                    for (int z = 0; z < BIT_WIDTH * MESSAGE_BIT_WIDTH; z++)
                    {
                        connectionBitData[index] = value;
                        index++;
                    }
                }

                //stop bit
                for (int z = 0; z < BIT_WIDTH * MESSAGE_BIT_WIDTH; z++)
                {
                    connectionBitData[index] = HIGH_DATA;
                    index++;
                }

                //inter message byte time
                if(x < startCommMessageBytes.Length - 1)
                {
                    for(int z = 0; z < (BIT_WIDTH * numInterMessageByteBits); z++)
                    {
                        connectionBitData[index] = HIGH_DATA;
                        index++;
                    }
                }
            }
#endregion

            Stopwatch watch = new Stopwatch();
            long offset = 0;
            uint connectionAttempt = 0;
            bool success = true;

            while ((Math.Abs(offset) < MAX_CONNECTION_TIMING_OFFSET) && (ConnectionStatus != ConnectionStatusType.Connected) && success)
            {
                bool waitingForConnect = false;

                lock (mCommunicationDevice)
                {
                    connectionAttempt++;
                    DisplayStatusMessage("Connection attempt: " + connectionAttempt, StatusMessageType.USER);
                    DisplayStatusMessage("Connecting using timing offset: " + offset + "ms", StatusMessageType.LOG);

                    success &= mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
                    success &= mCommunicationDevice.SetBitMode(0xFF, BitMode.Reset);
                    success &= mCommunicationDevice.SetBaudRate(BIT_BANG_BAUD_RATE);

                    //wait for the required idle time
                    watch.Reset(); watch.Start();
                    Thread.Sleep((int)idleTime);
                    while (watch.ElapsedMilliseconds < idleTime);//busy wait
                    watch.Stop();

                    success &= mCommunicationDevice.SetBitMode(BIT_MODE_MASK, BitMode.AsyncBitBang);

                    if (success)
                    {
                        uint numBytesWritten = 0;
                        watch.Reset(); watch.Start();
                        success &= mCommunicationDevice.Write(connectionBitData, connectionBitData.Length, ref numBytesWritten, 1) && (numBytesWritten == connectionBitData.Length);

                        if (success)
                        {
                            // Wait for device TX buffer to drain before switching baud/mode (GetTxBytesWaiting until 0)
                            const float messageBitTime = 1000.0f / DEFAULT_COMMUNICATION_BAUD_RATE;
                            float messageTime = startCommMessageBytes.Length * 10 * messageBitTime;
                            long interByteTime = (P4TesterInterByteTimeMinMsWhenConnecting + 2) * (startCommMessageBytes.Length - 1);
                            long totalConTime = 25 + 25 + (long)(messageTime) + interByteTime;
                            while (watch.ElapsedMilliseconds < totalConTime) ;

                            success &= mCommunicationDevice.SetBitMode(0xFF, BitMode.Reset);
                            success &= mCommunicationDevice.Purge(PurgeType.RX);
                            success &= mCommunicationDevice.SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);

                            if (success)
                            {
                                SendMessage(startCommMessage);//queue the message, so we know to expect a response

                                waitingForConnect = true;
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to get bytes waiting, set baud rate, or purge receive buffer on device", StatusMessageType.LOG);
                            }
                        }
                        else
                        {
                            DisplayStatusMessage("Failed to write connection data to device", StatusMessageType.LOG);
                        }

                        watch.Stop();
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to set bit mode or baud rate on device.", StatusMessageType.LOG);
                    }

                    if (!waitingForConnect)
                    {
                        //failed to connect so purge the buffers
                        ClearMessageBuffers();
                        mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
                    }
                }

                if (waitingForConnect)
                {
                    StartSendReceiveThread(SendReceiveThread);

                    while (true)
                    {
                        //wait for response
                        Thread.Sleep((int)mP2ECUResponseMaxTimeCurrent);

                        lock (mCommunicationDevice)
                        {
                            if (!IsCurrentMessagePendingSend((byte)KWP2000ServiceID.StartCommunication) || (ConnectionStatus != ConnectionStatusType.ConnectionPending))
                            {
                                break;
                            }
                        }
                    }
                }

                if (ConnectionStatus != ConnectionStatusType.Connected)
                {
                    KillSendReceiveThread();

                    DisplayStatusMessage(string.Format("Failed to connect with offset: {0}ms", offset), StatusMessageType.LOG);

                    offset *= -1;

                    if (offset >= 0)
                    {
                        offset++;
                    }
                }
            }

            lock (mCommunicationDevice)
            {
                if (ConnectionStatus != ConnectionStatusType.Connected)
                {
                    DisplayStatusMessage("Could not connect.", StatusMessageType.USER);

                    //we need to pretend the status changed so operations can detect the connect failed
                    ConnectionStatus = ConnectionStatusType.Disconnected;
                }
            }
        }

        protected void OLD_ConnectionThread_FastInit_FTDI_Using360Baud()
        {
            long offset = 0;
            const long idleTime = 325;//300 min
            const long connectTime = 50;//25ms low, then 25ms high

            KWP2000Message startCommMessage = new KWP2000Message(mConnectAddressMode, TESTER_ADDRESS, mConnectAddress, (byte)KWP2000ServiceID.StartCommunication, 0, null);

            const UInt32 CONNECTION_BAUD_RATE = 360; //N, 8, 1 (9/360 = 0.025), one low start bit, eight data bits, one high stop bit

            byte[] lowBuffer = { 0x00 };

            uint connectionAttempt = 0;

            //while ((Math.Abs(offset) < MAX_CONNECTION_TIMING_OFFSET) && (ConnectionStatus != ConnectionStatusType.Connected) && success)
            {
                long connectStartTime = 0;
                long connectEndTime = 0;
                long idleEndTime = 0;
                long messageSendTime = 0;
                long messageSendFinishTime = 0;
                DateTime watchStartTime = DateTime.Now;
                bool waitingForConnect = false;

                Stopwatch watch = new Stopwatch();

                lock (mCommunicationDevice)
                {
                    Debug.Assert(!AnyMessagesPendingSend());

                    connectionAttempt++;
                    DisplayStatusMessage("Connection attempt: " + connectionAttempt, StatusMessageType.USER);
                    DisplayStatusMessage("Connecting using timing offset: " + offset + "ms", StatusMessageType.LOG);

                    watch.Reset(); watch.Start();
                    watchStartTime = DateTime.Now;

                    //wait for the required idle time
                    idleEndTime = watch.ElapsedMilliseconds + idleTime;
                    Thread.Sleep((int)idleTime);
                    while (watch.ElapsedMilliseconds < idleEndTime);//busy wait
                    bool success = true;

                    //set the baud rate and purge the device
                    success &= mCommunicationDevice.Purge(PurgeType.RX);
                    success &= mCommunicationDevice.SetBaudRate(CONNECTION_BAUD_RATE);

                    if (success)
                    {
                        //connectStartTime = watch.ElapsedMilliseconds;

                        //one byte of zeros at 360 baud should pull the line low for 25ms, one low start bit, eight low data bits, one high stop bit
                        //bool wroteBytes = TransmitBytesConsumeEcho(lowBuffer);

                        uint numBytesWritten = 0;
                        connectStartTime = watch.ElapsedMilliseconds;
                        bool wroteBytes = mCommunicationDevice.Write(lowBuffer, lowBuffer.Length, ref numBytesWritten, 1) && (numBytesWritten == lowBuffer.Length);
                        success &= wroteBytes;

                        if (wroteBytes)
                        {
                            byte[] tempBuffer = new byte[1];
                            uint numBytesRead = 0;
                            success &= mCommunicationDevice.Read(tempBuffer, 1, ref numBytesRead, 2) && (numBytesRead == 1);

                            SendMessage(startCommMessage);//queue the message so we know we are waiting for a response

                            //wait for the fast init time of 50ms, which results in 25ms of the line being high
//byte[] messageData = startCommMessage.GetMessageDataBytes(this);
connectEndTime = connectStartTime + connectTime + 3;
                            //connectEndTime = connectStartTime + connectTime - 2 + offset;

                            while (watch.ElapsedMilliseconds < connectEndTime) ;//busy wait

                            //change to the communication baud rate and send the connection message
                            success &= mCommunicationDevice.SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);

                            messageSendTime = watch.ElapsedMilliseconds;
                            bool sentMessage = TransmitMessage(startCommMessage, false, (uint)lowBuffer.Length);
                            // P4 min inter-byte time pseudo-code:
                            // Write(messageData); SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);
                            // do { messageSendTime = ElapsedMs; numBytes = GetTxBytesWaiting(); } while (numBytes > 0);
                            // SetBaudRate(DEFAULT_COMMUNICATION_BAUD_RATE);
                            // TODO: enforce P4 spacing between bytes when sending
                            // TODO: consume echo

                            if (success && sentMessage)
                            {
                                waitingForConnect = true;
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to write connection message to device", StatusMessageType.LOG);
                            }

                            messageSendFinishTime = watch.ElapsedMilliseconds;
                        }
                        else
                        {
                            DisplayStatusMessage("Failed to write low byte to device", StatusMessageType.LOG);
                        }
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to set baud rate on device.", StatusMessageType.LOG);
                    }

                    if (!waitingForConnect)
                    {
                        //failed to connect so purge the buffers
                        ClearMessageBuffers();
                        mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
                    }
                }

                DisplayStatusMessage(string.Format("Idle end: {0}ms Connect start: {1}ms Connect end: {2}ms Message Send Time: {3}ms Message Send Finish Time: {4}ms", idleEndTime, connectStartTime, connectEndTime, messageSendTime, messageSendFinishTime), StatusMessageType.LOG);
                DisplayStatusMessage("Time base: " + watchStartTime.ToString("hh:mm:ss.fff"), StatusMessageType.LOG);

                // Alternate flow: StartSendReceiveThread, poll until !IsCurrentMessagePendingSend(StartCommunication) or ConnectionStatus != ConnectionPending; on failure KillSendReceiveThread and retry with offset
                watch.Stop();
            }

            lock (mCommunicationDevice)
            {
                mCommunicationDevice.SetDTR(true); //enable receive on self powered devices

                if (ConnectionStatus != ConnectionStatusType.Connected)
                {
                    DisplayStatusMessage("Could not connect.", StatusMessageType.USER);

                    //we need to pretend the status changed so operations can detect the connect failed
                    ConnectionStatus = ConnectionStatusType.Disconnected;
                }
            }
        }

        protected bool Connect_FastInit_FTDI_UsingBreak()
        {
            const long idleTimeMS = 2600;//VW needs 2.6 seconds between inits//325;//300 min
            long lowTimeTicks = (long)(Stopwatch.Frequency * (25.0 + FastInitLowHighTimeOffsetMS) / 1000.0);//25ms
            long highTimeTicks = (long)(Stopwatch.Frequency * (25.0 + FastInitLowHighTimeOffsetMS) / 1000.0);//25ms

            bool waitingForConnect = false;

            int attempt = (int)(NumConnectionAttempts - mNumConnectionAttemptsRemaining - 1);
            byte target = mConnectAddress;
            if (!FastInitUseConnectAddressOnly && (mConnectAddressMode == KWP2000AddressMode.Physical))
            {
                byte[] targets = new[] { FASTINIT_KWP2000_PHYSICAL_TARGETS[0], mConnectAddress }.Concat(FASTINIT_KWP2000_PHYSICAL_TARGETS).Distinct().ToArray();
                target = targets[attempt % targets.Length];
            }

            DisplayStatusMessage("Starting fast init connection to 0x" + target.ToString("X2") + ".", StatusMessageType.PROGRESS);

            //an unanswered previous attempt left the line idle since its request
            long idleWaitMS = idleTimeMS;
            if ((attempt > 0) && mFastInitRequestSentWatch.IsRunning)
            {
                idleWaitMS = Math.Max(0, idleTimeMS - mFastInitRequestSentWatch.ElapsedMilliseconds);
            }

            lock (mCommunicationDevice)
            {
                DisplayStatusMessage("Connecting to address 0x" + target.ToString("X2") + ".", StatusMessageType.USER);

                if (mCommunicationDevice.SetBaudRate((uint)KWP2000BaudRates.BAUD_DEFAULT))
                {
                    DiagnosticSessionBaudRate = (uint)KWP2000BaudRates.BAUD_DEFAULT;

                    Stopwatch watch = new Stopwatch();
                    //DisplayStatusMessage(string.Format("Timer is high resolution: {0}", Stopwatch.IsHighResolution));
                    //DisplayStatusMessage(string.Format("Timer frequency: {0}", Stopwatch.Frequency));

                    var startCommMessage = new KWP2000Message(mConnectAddressMode, TESTER_ADDRESS, target, (byte)KWP2000ServiceID.StartCommunication, 0, null);
                    SendMessage(startCommMessage);//queue the message

                    byte[] startCommMessageDataBytes = startCommMessage.GetMessageDataBytes(this);

                    if (mCommunicationDevice.SetBreak(false))//let the line return to normal high state
                    {
                        watch.Start();
                        long overshootMs = WaitUntilElapsedMs(watch, idleWaitMS);

                        //timing is more accurate when done before setting break
                        //lowEndTime = watch.ElapsedMilliseconds + lowTime + offset;
                        long lowEndTime = watch.ElapsedTicks + lowTimeTicks;

                        if (mCommunicationDevice.SetBreak(true))//pull the line low
                        {
                            while (watch.ElapsedTicks < lowEndTime) ;

                            //timing is more accurate when done before setting break
                            //highEndTime = lowEndTime + highTime + offset;
                            long highEndTime = lowEndTime + highTimeTicks;

                            if (mCommunicationDevice.SetBreak(false))//restore the line to high
                            {
                                // mCommunicationDevice.Purge(PurgeType.RX); optional: line low→high transition may produce echo byte; we tolerate it
                                while (watch.ElapsedTicks < highEndTime) ;

                                if (TransmitMessage(startCommMessageDataBytes, false, 1))
                                {
                                    mFastInitRequestSentWatch.Restart();
                                    waitingForConnect = true;
                                }
                                else
                                {
                                    DisplayStatusMessage("Failed to write connection message to FTDI device.", StatusMessageType.LOG);
                                }
                            }
                            else
                            {
                                DisplayStatusMessage("Failed to clear break on device.", StatusMessageType.LOG);
                            }
                        }
                        else
                        {
                            DisplayStatusMessage("Failed to set break on device.", StatusMessageType.LOG);
                        }

                        LogWaitUntilOvershoot("fast-init-idle", idleWaitMS, overshootMs);
                    }
                    else
                    {
                        DisplayStatusMessage("Failed to clear break on FTDI device.", StatusMessageType.LOG);
                    }
                }
                else
                {
                    DisplayStatusMessage("Failed to set baud rate for fast init.", StatusMessageType.LOG);
                }

                if (!waitingForConnect)
                {
                    //failed to connect so purge the buffers
                    ClearMessageBuffers();
                    mCommunicationDevice.Purge(PurgeType.RX | PurgeType.TX);
                }

                mCommunicationDevice.SetDTR(true); //enable receive on self powered devices
            }

            if (waitingForConnect)
            {
                DisplayStatusMessage("Fast init to 0x" + target.ToString("X2") + " sent, sending start communication request.", StatusMessageType.USER);
            }
            else
            {
                DisplayStatusMessage("Fast init to 0x" + target.ToString("X2") + " failed.", StatusMessageType.USER);
            }

            return waitingForConnect;
        }

        protected uint GetRemainingSpaceInReceiveBuffer()
        {
            return (uint)(mReceiveBuffer.Length - mNumBytesInReceiveBuffer);
        }

        protected void AppendBytesToReceiveBuffer(byte[] newBytes, uint numBytes)
        {
            uint remainingBufferSpace = GetRemainingSpaceInReceiveBuffer();

            if (remainingBufferSpace < numBytes)
            {
                Debug.Fail("receive buffer is full");
                DisplayStatusMessage("Receive buffer is full, dropping received data", StatusMessageType.LOG);

                numBytes = remainingBufferSpace;
            }

#if LOG_RECEIVED_DATA
            //string fileName = "CommunicationLogReceived.bin";
            string fileName = "CommunicationLog.bin";
            System.IO.FileStream stream = null;

            if (!System.IO.File.Exists(fileName))
            {
                stream = System.IO.File.Create(fileName);
            }
            else
            {
                stream = System.IO.File.OpenWrite(fileName);
            }

            stream.Seek(0, System.IO.SeekOrigin.End);
            stream.Write(bytesReadBuffer, 0, (int)numBytesRead);
            stream.Close();
#endif
            Buffer.BlockCopy(newBytes, 0, mReceiveBuffer, (int)mNumBytesInReceiveBuffer, (int)numBytes);
            mNumBytesInReceiveBuffer += numBytes;
            mReceiveBufferIsDirty = true;
#if DEBUG
            string statusMessage = "Read data: ";
            for (int x = 0; x < numBytes; x++)
            {
                statusMessage += string.Format("{0:X2}", newBytes[x]) + ", ";
            }
            DisplayStatusMessage(statusMessage, StatusMessageType.TRACE);
#endif
        }

        [Conditional("LOG_KWP2000_PERFORMANCE")]
        protected void LogKWP2000Performance(string perfLog)
        {
            DisplayStatusMessage(perfLog, StatusMessageType.LOG);
        }

        protected bool ReadAndAppendToReceiveBuffer(uint numBytesToReceive)
        {
            uint oldNumBytesInreceiveBuffer = mNumBytesInReceiveBuffer;

            numBytesToReceive = Math.Min(GetRemainingSpaceInReceiveBuffer(), numBytesToReceive);

            if (numBytesToReceive > 0)
            {
                LogKWP2000Performance("Read message bytes");

                uint numBytesRead = 0;
                byte[] bytesReadBuffer = new byte[numBytesToReceive];
                bool success = mCommunicationDevice.Read(bytesReadBuffer, numBytesToReceive, ref numBytesRead, 2) && (numBytesRead > 0);

                if (success)
                {
                    AppendBytesToReceiveBuffer(bytesReadBuffer, numBytesRead);
                    ConsumeEchoFromReceiveBuffer();
                }
            }
            else
            {
                Debug.Fail("Receive buffer is full");
                DisplayStatusMessage("Receive buffer is full.", StatusMessageType.LOG);
            }

            bool readMoreData = (mNumBytesInReceiveBuffer > oldNumBytesInreceiveBuffer);

            if (readMoreData)
            {
                //restart the interbyte timer because we read data
                mP1ECUResponseInterByteTimeOut.Reset(); mP1ECUResponseInterByteTimeOut.Start();
            }

            return readMoreData;
        }

        protected void SendReceiveThread()
        {
            DisplayStatusMessage("Send receive thread now started.", StatusMessageType.LOG);
            ConnectionStatus = ConnectionStatusType.Disconnected;

            bool p1TimerExpiredFlushReceiveBuffer = false;

            while ((ConnectionStatus != ConnectionStatusType.Disconnected) || (mNumConnectionAttemptsRemaining > 0))
            {
                lock (mCommunicationDevice)
                {
                    if (mFirstWakeFlashWakeRequested)
                    {
                        mFirstWakeFlashWakeRequested = false;
                        Action<bool> wakeFinished = mFirstWakeFlashWakeFinished;
                        mFirstWakeFlashWakeFinished = null;
                        bool woke = (ConnectionStatus == ConnectionStatusType.Connected) && WakeForFirstWakeFlash();
                        if (wakeFinished != null)
                        {
                            wakeFinished(woke);
                        }

                        if (!woke)
                        {
                            ConnectionStatus = ConnectionStatusType.Disconnected;
                            continue;
                        }
                    }

                    if (HeldKWP1281Read.Execute())
                    {
                        continue;
                    }

                    #region HandleConnecting
                    while ((ConnectionStatus == ConnectionStatusType.Disconnected) && (mNumConnectionAttemptsRemaining > 0))
                    {
                        mNumConnectionAttemptsRemaining--;

                        // A fast init does not reset an open session. Wait out the tester timeout first.
                        WaitForPreviousTesterTimeout();

                        //when we set the connection status to pending it resets all of the connection state and timers
                        ConnectionStatus = ConnectionStatusType.ConnectionPending;
                        bool sentInit = false;

                        if(mConnectionType == KWP2000ConnectionMethod.FastInit)
                        {
                            sentInit = Connect_FastInit_FTDI_UsingBreak();
                        }
                        else
                        {
                            sentInit = Connect_SlowInit();
                        }

                        if (!sentInit)
                        {
                            ConnectionStatus = ConnectionStatusType.Disconnected;
                        }
                    }
                    #endregion

                    if (p1TimerExpiredFlushReceiveBuffer)
                    {
                        //stop the inter byte timer because we are no longer waiting for more bytes
                        //we reset it here, because we use this timer running to prevent p2 and p3 from checking time outs
                        mP1ECUResponseInterByteTimeOut.Reset();
                    }

                    //update timers because we are checking for pending data
                    //updated in reverse order of sensitivity
                    long p3TimeAtLastRead = mP3TesterRequestTimeOut.IsRunning ? mP3TesterRequestTimeOut.ElapsedMilliseconds : 0;
                    long p2TimeAtLastRead = mP2ECUResponseTimeOut.IsRunning ? mP2ECUResponseTimeOut.ElapsedMilliseconds : 0;
                    long p1TimeAtLastRead = mP1ECUResponseInterByteTimeOut.IsRunning ? mP1ECUResponseInterByteTimeOut.ElapsedMilliseconds : 0;

                    uint numBytesToReceive = 0;
                    bool success = mCommunicationDevice.GetRxBytesAvailable(ref numBytesToReceive, 4);

                    LogKWP2000Performance("Checked read queue, " + numBytesToReceive + " bytes in queue");

                    while ((numBytesToReceive > 0) || mReceiveBufferIsDirty || p1TimerExpiredFlushReceiveBuffer)
                    {
                        //update timers because we are reading
                        //updated in reverse order of sensitivity
                        p3TimeAtLastRead = mP3TesterRequestTimeOut.IsRunning ? mP3TesterRequestTimeOut.ElapsedMilliseconds : 0;
                        p2TimeAtLastRead = mP2ECUResponseTimeOut.IsRunning ? mP2ECUResponseTimeOut.ElapsedMilliseconds : 0;
                        p1TimeAtLastRead = mP1ECUResponseInterByteTimeOut.IsRunning ? mP1ECUResponseInterByteTimeOut.ElapsedMilliseconds : 0;

                        if (numBytesToReceive > 0)
                        {
                            if (ReadAndAppendToReceiveBuffer(numBytesToReceive))
                            {
                                //reset the last read time, because we read data, the timer is internally reset in the ReadAndAppendToReceiveBuffer function
                                p1TimeAtLastRead = 0;
                            }
                        }
                        numBytesToReceive = 0;

                        if (mP1ECUResponseInterByteTimeOut.IsRunning)
                        {
                            //if the p1 timer restarted again because we received data, then don't flush the buffer
                            p1TimerExpiredFlushReceiveBuffer = false;
                        }

                        if (mReceiveBufferIsDirty || p1TimerExpiredFlushReceiveBuffer)
                        {
                            if (p1TimerExpiredFlushReceiveBuffer)
                            {
                                DisplayStatusMessage("Double checking receive buffer for embedded messages before flushing receive buffer due to P1 ECU response inter byte time out.", StatusMessageType.LOG);
                            }

//Should we even bother checking the receive buffer for messages until P1 times out?

                            //keep processing the receive buffer until we can't find anymore messages.
                            //if a message is received this will handle setting the max p2 time out.
                            //should return true when a message is received even if the message has invalid address, service ID, etc because we need to restart the timers.
                            uint additionalBytesNeededForMessage = 0;
                            while (ProcessReceiveBuffer(out additionalBytesNeededForMessage, p1TimerExpiredFlushReceiveBuffer))
                            {
                                //are there no bytes left in the receive buffer after generating complete messages?
                                if (mNumBytesInReceiveBuffer == 0)
                                {
                                    //stop the response inter byte timer because we have no partial messages in the receive buffer
                                    mP1ECUResponseInterByteTimeOut.Reset();
                                    p1TimeAtLastRead = 0;

                                    //restart the p3 timer because we just received the last complete message in the buffer,
                                    //unless the timer is already running because the p1 time out restarted it
                                    if (!mP3TesterRequestTimeOut.IsRunning)
                                    {
                                        mP3TesterRequestTimeOut.Reset(); mP3TesterRequestTimeOut.Start();
                                        p3TimeAtLastRead = 0;
                                    }

                                    //restart the p2 timer because we just received the last complete message in the buffer,
                                    //unless the timer is already running because the p1 time out restarted it
                                    if (!mP2ECUResponseTimeOut.IsRunning)
                                    {
                                        mP2ECUResponseTimeOut.Reset(); mP2ECUResponseTimeOut.Start();
                                        p2TimeAtLastRead = 0;
                                    }
                                }

                                Debug.Assert(mP3TesterRequestTimeOut.IsRunning || mP1ECUResponseInterByteTimeOut.IsRunning);
                            }

                            if (p1TimerExpiredFlushReceiveBuffer && (mNumBytesInReceiveBuffer > 0))
                            {
                                DisplayStatusMessage("Flushing " + mNumBytesInReceiveBuffer + " bytes from receive buffer due to P1 ECU response inter byte time out.", StatusMessageType.LOG);
                                RemoveAllBytesFromReceiveBuffer();
                            }

                            //are there still bytes left in the receive buffer after checking for complete messages?
                            if(mNumBytesInReceiveBuffer > 0)
                            {
                                Debug.Assert(mP1ECUResponseInterByteTimeOut.IsRunning);

                                //the spec says we should stop p2 and p3 here, but we don't in case we receive garbage that may screw up our timings

                                //we have a partial message, we should try to receive more
                                numBytesToReceive = additionalBytesNeededForMessage;
                            }

                            p1TimerExpiredFlushReceiveBuffer = false;
                        }
                    }

                    #region HandleP1TimeOut
                    //we check a copy of the time from when we did the read in case we stalled between the read and this time out check
                    if (p1TimeAtLastRead > CurrentTimingParameters.P1ECUInterByteTimeMaxMs)
                    {
                        Debug.Assert(mP1ECUResponseInterByteTimeOut.IsRunning);

                        DisplayStatusMessage("P1 ecu response inter byte time out expired with: " + p1TimeAtLastRead + " ms.", StatusMessageType.DEV);


                        //make sure there isn't any more data coming by trying to read one more byte
                        if (ReadAndAppendToReceiveBuffer(1) == false)
                        {
                            //we don't stop the p1 timer here because we use it to prevent p2 and p3 from checking time outs
                            p1TimerExpiredFlushReceiveBuffer = true;
                        }

                        //we should restart the p2 and p3 timers according to the spec, but we never stopped them when receiving data
                    }
                    #endregion

                    #region HandleP2TimeOut
                    //The p2 time out should be checked after anything could stop the timer, but before anything could start the timer.
                    //This timer starts when we finshed sending or receiving a message and stops when we start sending or receiving a message
                    //We use the time of p2 at the last read because that is the last time we actually read from the ecu, incase there is a still in between the read and this check

//TODO: remove the times 2 once we find the issue with response latency
                    if (!mP1ECUResponseInterByteTimeOut.IsRunning && (p2TimeAtLastRead > mP2ECUResponseMaxTimeCurrent * 2))
                    {
                        Debug.Assert(!mP1ECUResponseInterByteTimeOut.IsRunning);
                        Debug.Assert(mP2ECUResponseTimeOut.IsRunning);
                        Debug.Assert(mP3TesterRequestTimeOut.IsRunning);

                        if (IsExpectingResponses())
                        {
                            mCurrentMessageWaitedForAllReplies = true;

                            //only finish the message if it received responses, otherwise we need to wait for message retry code to determine if it is sent again or finished
                            if (mCurrentMessageReceivedAnyResponses)
                            {
                                //stop waiting because the ECU has already responded and we have now timed out waiting for more responses
                                FinishedSendingCurrentMessage();
                            }
                            else
                            {
                                DisplayStatusMessage("Message received no replies.", StatusMessageType.LOG);
                            }
                        }

                        //stop the timer because the ECU didn't respond within the required time out
                        mP2ECUResponseTimeOut.Reset();
                        p2TimeAtLastRead = 0;
                    }
                    #endregion

                    #region HandleSendingMessages
                    //The p3 timeout should be checked after anything can stop the timer, but before the timer could be started
                    //p3 is stopped when we start receiving a message, and restarted when we finish sending a message or finish receiving a message

                    //don't send messages until we have finished waiting for the ecu to respond, and min time for a response has passed
                    //remember it is possible that the p2 timer is using the extra long busy time which is longer than the p3 min time
                    if (!mP1ECUResponseInterByteTimeOut.IsRunning && (p3TimeAtLastRead >= CurrentTimingParameters.P3TesterResponseTimeMinMs)
                            && (ConnectionStatus != ConnectionStatusType.Disconnected) && !IsExpectingResponses())
                    {
                        LogKWP2000Performance("P3 past min time");

                        if (IsOutstandingEcho())
                        {
                            DisplayStatusMessage("Failed to read echo within time limit. Clearing remaining expected echo bytes.", StatusMessageType.LOG);

                            mOutstandingEchoBytes = null;
                            mNumPreceedingEchoBytesToIgnore = 0;
                        }

                        //if we are approaching the max time between responses, and no messages are pending, insert a tester present, but only if fully connected
                        if ((p3TimeAtLastRead > (CurrentTimingParameters.P3TesterResponseTimeMaxMs * 0.5)) && !AnyMessagesPendingSend() && (ConnectionStatus == ConnectionStatusType.Connected) && KeepsTesterPresent())
                        {
                            //01 response required, 02 response not required
                            byte[] testerPresentData = { 0x01 };
                            SendMessage((byte)KWP2000ServiceID.TesterPresent, testerPresentData);
                        }

                        LogKWP2000Performance("Any messages pending send: " + AnyMessagesPendingSend());
                        LogKWP2000Performance("Is expecting responses: " + IsExpectingResponses());

                        //are any messages pending send?
                        while (AnyMessagesPendingSend() && (ConnectionStatus != ConnectionStatusType.Disconnected) && !IsExpectingResponses())
                        {
                            var nextMessage = mMessagesPendingSend.Peek();

                            //is it OK to try to send the message (again) ?
                            if (mNumSendAttemptsForCurrentMessage <= nextMessage.mMaxNumRetries)
                            {
                                if (mNumSendAttemptsForCurrentMessage > 0)
                                {
                                    DisplayStatusMessage("Resending message. Send attempts: " + (mNumSendAttemptsForCurrentMessage + 1), StatusMessageType.LOG);
                                }

                                if (TransmitMessage(nextMessage, true, 0))//this will internally reset P2 and P3 timers
                                {
                                    p2TimeAtLastRead = 0;
                                    p3TimeAtLastRead = 0;
                                }

                                //break out of the loop because we sent the message, or we were unable to send the message
                                break;
                            }
                            //can't send the message again, already tried enough times
                            else
                            {
                                DisplayStatusMessage("Failed to send message " + mNumSendAttemptsForCurrentMessage + " times, message send failed.", StatusMessageType.LOG);

                                //We have already tried sending this message enough times, so give up.
                                //The message may have failed to send or may have not received any response.
                                FinishedSendingCurrentMessage();
                            }
                        }
                    }
                    #endregion

                    #region HandleP3TimeOut
                    //are we connected and have not successfully sent a message within the max time?
                    // The first-wake KWP2000 connection and the held KWP1281 session do not use tester present.
                    if (!mP1ECUResponseInterByteTimeOut.IsRunning && (p3TimeAtLastRead > CurrentTimingParameters.P3TesterResponseTimeMaxMs) && !IsExpectingResponses()
                        && ((ConnectionStatus != ConnectionStatusType.Disconnected) && (ConnectionStatus != ConnectionStatusType.DisconnectionPending))
                        && KeepsTesterPresent())
                    {
                        Debug.Assert(mP3TesterRequestTimeOut.IsRunning);

                        //try to read one more byte to see if any data is waiting
                        if (ReadAndAppendToReceiveBuffer(1) == false)
                        {
                            DisplayStatusMessage("Disconnecting because there was no successful communication within " + CurrentTimingParameters.P3TesterResponseTimeMaxMs + "ms.", StatusMessageType.USER);
                            LogMe75Pin121HintIfProgrammingSessionStartPending();
                            ConnectionStatus = ConnectionStatusType.Disconnected;
                        }
                    }
                    #endregion
                }

                #region HandleDisconnectionTimeOut
                //handle disconnection time out
                if (ConnectionStatus == ConnectionStatusType.DisconnectionPending)
                {
                    const long DISCONNECT_TIME_OUT = 5000;

                    if (mDisconnectTimeOut.ElapsedMilliseconds > DISCONNECT_TIME_OUT)
                    {
                        DisplayStatusMessage("Disconnecting because disconnect operation took too long.", StatusMessageType.LOG);
                        ConnectionStatus = ConnectionStatusType.Disconnected;
                    }
                }
                #endregion

                if (!mP1ECUResponseInterByteTimeOut.IsRunning && !mP2ECUResponseTimeOut.IsRunning && !mP3TesterRequestTimeOut.IsRunning && IsConnectionOpen())
                {
                    DisplayStatusMessage("BAD! Communication connection is open and no message timers are running. Please report to NefMoto.", StatusMessageType.USER);

                    mP2ECUResponseTimeOut.Start();//restart the timer to cause a time out
                    mP3TesterRequestTimeOut.Start();//restart the timer to cause a time out
                }

                //if we sleep longer, the communication will run slower and could cause timeouts
                //this sleep makes a big difference in system performance
                //sleep zero is dangerous, could cause thread starvation of other lower priority threads
                Thread.Sleep(2);

                //TODO: see if increasing this sleep time reduces the frequenecy of FT_IO_ERROR since FTDI seems to like 5ms sleeps for updating the receive queue status
            }

            ConnectionStatus = ConnectionStatusType.CommunicationTerminated;//we need to do this to ensure any operations or actions fail due to disconnection
            CloseCommunicationDevice();
            mSendReceiveThread = null;

            DisplayStatusMessage("Send receive thread now terminated.", StatusMessageType.LOG);
        }

        protected void FinishedSendingCurrentMessage()
        {
            if (!mCurrentMessageSentFinishedEvent)
            {
                KWP2000Message finishedMessage = null;

                lock (mMessagesPendingSend)
                {
                    if (mMessagesPendingSend.Count > 0)
                    {
                        finishedMessage = mMessagesPendingSend.Dequeue();
                    }
                }

                if(finishedMessage != null)
                {
                    switch (finishedMessage.mServiceID)
                    {
                        case (byte)KWP2000ServiceID.StartCommunication:
                        {
                            if (!mCurrentMessageReceivedAnyResponses)
                            {
                                // A miss while attempts remain is the connect scan moving to the next address.
                                // The first-wake 0x11 wake is the only start-communication miss after connect.
                                string address = finishedMessage.mDestination.ToString("X2");
                                if (mFirstWakeFlashStartSent || (mFirstWakeFlashFastStartMessage != null))
                                {
                                    mFirstWakeFlashStartSent = false;
                                    mFirstWakeFlashFastStartMessage = null;
                                    DisplayStatusMessage("No reply to first-wake start communication at 0x" + address + ". The speed byte was not sent.", StatusMessageType.USER);
                                }
                                else if (mNumConnectionAttemptsRemaining > 0)
                                {
                                    DisplayStatusMessage("No reply from 0x" + address + ". Connect scan continues. Not a failure.", StatusMessageType.USER);
                                }
                                else
                                {
                                    DisplayStatusMessage("FAILURE: no reply from 0x" + address + ". No connect attempts remain.", StatusMessageType.USER);
                                }

                                //we didn't receive a response to the start communication message, after sending with no retries
                                ConnectionStatus = ConnectionStatusType.Disconnected;
                            }
                            else
                            {
                                mFirstWakeFlashStartSent = false;
                            }

                            break;
                        }
                        case (byte)KWP2000ServiceID.StopCommunication:
                        {
                            if (!mCurrentMessageReceivedAnyResponses)
                            {
                                DisplayStatusMessage("Disconnecting because no response was received for the Stop Communication message.", StatusMessageType.USER);

                                //we didn't receive a response to the stop communication message, after sending with the default num retries
                                ConnectionStatus = ConnectionStatusType.Disconnected;
                            }

                            break;
                        }
                        case (byte)KWP2000ServiceID.TesterPresent:
                        {
                            if (!mCurrentMessageReceivedAnyResponses && KeepsTesterPresent())
                            {
                                DisplayStatusMessage("Disconnecting because no response was received for the Tester Present message.", StatusMessageType.USER);
                                LogMe75Pin121HintIfProgrammingSessionStartPending();
                                //we didn't receive a response to the tester present message, after sending with the default num retries
                                ConnectionStatus = ConnectionStatusType.Disconnected;
                            }

                            break;
                        }
                    }

                    var messageResponsesFinishedEvent = finishedMessage.GetResponsesFinishedEvent();

                    if (messageResponsesFinishedEvent != null)
                    {
                        // Same as received messages: do not use the Task.Run queue (#100).
                        DispatchResponsesFinished(
                            messageResponsesFinishedEvent,
                            finishedMessage,
                            mCurrentMessageSentProperly,
                            mCurrentMessageReceivedAnyResponses,
                            mCurrentMessageWaitedForAllReplies,
                            (uint)(mNumSendAttemptsForCurrentMessage - 1));
                    }
                }

                if (mCurrentMessageReceivedAnyResponses)
                {
                    mNumConsecutiveSentMessagesWithoutResponses = 0;
                }
                else
                {
                    //this will also catch messages that weren't sent properly, but I think that is OK

                    mNumConsecutiveSentMessagesWithoutResponses++;

                    if ((mNumConsecutiveSentMessagesWithoutResponses >= 3) && (ConnectionStatus != ConnectionStatusType.Disconnected))
                    {
                        //for detecting baud rates we send lots of start diagnostic session messages and they may not receive responses
                        if (finishedMessage == null || finishedMessage.mServiceID != (byte)KWP2000ServiceID.StartDiagnosticSession)
                        {
                            DisplayStatusMessage("Disconnecting because there were too many consecutive messages with no response.", StatusMessageType.USER);
                            ConnectionStatus = ConnectionStatusType.Disconnected;
                        }
                    }
                }

                mCurrentMessageSentProperly = false;
                mCurrentMessageReceivedAnyResponses = false;
                mCurrentMessageWaitedForAllReplies = false;
                mNumSendAttemptsForCurrentMessage = 0;
                mCurrentMessageSentFinishedEvent = true;
            }
        }

        private void DispatchReceivedMessage(KWP2000Message message)
        {
            var handler = ReceivedMessageEvent;
            if (handler == null)
            {
                return;
            }

            try
            {
                handler(this, message);
            }
            catch (Exception e)
            {
                DisplayStatusMessage("Error dispatching received message: " + e.Message, StatusMessageType.LOG);
            }
        }

        private void DispatchResponsesFinished(
            MulticastDelegate responsesFinishedEvent,
            KWP2000Message finishedMessage,
            bool sentProperly,
            bool receivedAnyReplies,
            bool waitedForAllReplies,
            uint numRetries)
        {
            if (responsesFinishedEvent is MessageSendFinishedDelegate handler)
            {
                try
                {
                    handler(this, finishedMessage, sentProperly, receivedAnyReplies, waitedForAllReplies, numRetries);
                }
                catch (Exception e)
                {
                    DisplayStatusMessage("Error dispatching responses-finished: " + e.Message, StatusMessageType.LOG);
                }
            }
        }

        protected bool TransmitMessage(KWP2000Message currentMessage, bool checkForBytesPendingReceive, uint preceedingBytesToIgnore)
        {
            LogKWP2000Performance("TransmitMessage Start");

            bool sentProperly = false;

            //we can't send more data if we are still waiting for an echo
            if (!IsOutstandingEcho())
            {
                byte[] currentMessageDataBytes = currentMessage.GetMessageDataBytes(this);

                sentProperly = TransmitMessage(currentMessageDataBytes, checkForBytesPendingReceive, preceedingBytesToIgnore);

                if (sentProperly)
                {
                    DisplayStatusMessage("Sent message with service ID " + GetServiceIDString(currentMessage.mServiceID), StatusMessageType.TRACE);
#if DEBUG
                    //wrapped in DEBUG #if so we don't impact performance
                    DisplayStatusMessage("Sent data: " + currentMessage.GetDataString(this), StatusMessageType.TRACE);
#endif
                }
                else
                {
                    DisplayStatusMessage("Failed to send message with service ID: " + GetServiceIDString(currentMessage.mServiceID), StatusMessageType.LOG);
                }
            }
            else
            {
                DisplayStatusMessage("Can't transmit message, waiting to read echo.", StatusMessageType.LOG);
            }

            LogKWP2000Performance("TransmitMessage End");

            return sentProperly;
        }

        protected bool TransmitMessage(byte[] currentMessageDataBytes, bool checkForBytesPendingReceive, uint preceedingBytesToIgnore)
        {
            bool sentMessage = false;

            //we can't send more data if we are still waiting for an echo
            if(!IsOutstandingEcho())
            {
                mCurrentMessageWaitedForAllReplies = false;
                mCurrentMessageReceivedAnyResponses = false;
                mCurrentMessageSentProperly = false;
                mCurrentMessageSentFinishedEvent = false;

                uint bytesInReceiveQueue = 0;
                bool success = true;

                if (checkForBytesPendingReceive)
                {
                    success &= mCommunicationDevice.GetRxBytesAvailable(ref bytesInReceiveQueue, 4);
                }

                if (success)
                {
                    //only send if there is nothing waiting in the receive queue, this is a simplex connection remember!
                    if (bytesInReceiveQueue == 0)
                    {
#if LOG_SENT_MESSAGE_DATA
                        //string fileName = "CommunicationLogSent.bin";
                        string fileName = "CommunicationLog.bin";
                        System.IO.FileStream stream = null;

                        if (!System.IO.File.Exists(fileName))
                        {
                            stream = System.IO.File.Create(fileName);
                        }
                        else
                        {
                            stream = System.IO.File.OpenWrite(fileName);
                        }

                        stream.Seek(0, System.IO.SeekOrigin.End);
                        stream.Write(messageBytes, 0, messageBytes.Length);
                        stream.Close();
#endif
                        long p4MinMs = CurrentTimingParameters.P4TesterInterByteTimeMinMs;
                        if (!IsConnected())
                        {
                            p4MinMs = P4TesterInterByteTimeMinMsWhenConnecting;
                        }

                        // CH340 drops the echo of a single long Write(). Slice that path and
                        // consume the echo here so it is not armed again below.
                        bool echoDrainedDuringSend = false;
                        uint totalBytesWritten;
                        if (ShouldUseCh340EchoSlices(currentMessageDataBytes, p4MinMs))
                        {
                            totalBytesWritten = TransmitBytesCh340Sliced(currentMessageDataBytes, preceedingBytesToIgnore);
                            echoDrainedDuringSend = true;
                        }
                        else
                        {
                            totalBytesWritten = TransmitBytes(currentMessageDataBytes);
                        }

                        mCurrentMessageSentProperly = (totalBytesWritten == currentMessageDataBytes.Length);

                        if (mCurrentMessageSentProperly)
                        {
                            //timers reset in order of reverse sensitivity

                            //restart the timer because we sent a new message
                            mP3TesterRequestTimeOut.Reset(); mP3TesterRequestTimeOut.Start();

                            //restart the timer because we sent a new message
                            mP2ECUResponseMaxTimeCurrent = CurrentTimingParameters.P2ECUResponseTimeMaxMs;
                            mP2ECUResponseTimeOut.Reset(); mP2ECUResponseTimeOut.Start();

                            DisplayStatusMessage("Setting P2 max to " + mP2ECUResponseMaxTimeCurrent + "ms because we sent a message.", StatusMessageType.TRACE);
                        }

                        //we need to consume the echo even if the message is only partially sent
                        if (mConsumeTransmitEcho && (totalBytesWritten > 0) && !echoDrainedDuringSend)
                        {
                            Debug.Assert(mNumPreceedingEchoBytesToIgnore == 0);
                            Debug.Assert(mOutstandingEchoBytes == null);

                            mNumPreceedingEchoBytesToIgnore = preceedingBytesToIgnore;
                            mOutstandingEchoBytes = new byte[totalBytesWritten];
                            currentMessageDataBytes.CopyTo(mOutstandingEchoBytes, 0);
                        }

                        mNumSendAttemptsForCurrentMessage++;
                    }
                    else
                    {
                        DisplayStatusMessage("Not sending message because the receive buffer contains data.", StatusMessageType.DEV);
                    }
                }
                else
                {
                    DisplayStatusMessage("Failed to get number of bytes pending in receive buffer.", StatusMessageType.LOG);
                    mNumSendAttemptsForCurrentMessage++;
                }

                sentMessage = mCurrentMessageSentProperly;
            }
            else
            {
                DisplayStatusMessage("Can't transmit message, waiting to read echo.", StatusMessageType.LOG);
            }

            return sentMessage;
        }

        // CH340 receive FIFO is ~32 bytes and is not drained during one Write().
        // Read the echo of each 16-byte slice before the next write. That stays
        // under the FIFO. The pause is the echo of one slice, about 2 ms at
        // 124800, and under the 20 ms inter-byte cap at slower bauds.
        const int CH340_ECHO_SLICE_BYTES = 16;
        const int CH340_ECHO_SLICE_MARGIN_MS = 10;

        uint Ch340EchoSliceBaud()
        {
            uint baud = DiagnosticSessionBaudRate;
            if (baud == (uint)KWP2000BaudRates.BAUD_UNSPECIFIED)
            {
                baud = DEFAULT_COMMUNICATION_BAUD_RATE;
            }

            return baud;
        }

        bool ShouldUseCh340EchoSlices(byte[] messageBytes, long p4MinMs)
        {
            return mConsumeTransmitEcho
                && (mCommunicationDevice != null)
                && (mCommunicationDevice.Type == DeviceType.CH340)
                && (p4MinMs == 0)
                && (messageBytes != null)
                && (messageBytes.Length > CH340_ECHO_SLICE_BYTES);
        }

        uint TransmitBytesCh340Sliced(byte[] messageBytes, uint precedingEchoBytesToIgnore)
        {
            mCh340EchoMismatch = false;
            mNumPreceedingEchoBytesToIgnore = precedingEchoBytesToIgnore;
            mOutstandingEchoBytes = new byte[messageBytes.Length];
            messageBytes.CopyTo(mOutstandingEchoBytes, 0);

            Stopwatch sendTimer = Stopwatch.StartNew();
            long drainMs = 0;
            int sliceCount = 0;
            uint echoed = 0;
            for (int offset = 0; offset < messageBytes.Length; )
            {
                int sliceLen = Math.Min(CH340_ECHO_SLICE_BYTES, messageBytes.Length - offset);
                byte[] slice = new byte[sliceLen];
                Array.Copy(messageBytes, offset, slice, 0, sliceLen);

                uint numWritten = 0;
                bool writeOk = mCommunicationDevice.Write(slice, slice.Length, ref numWritten, 4) && (numWritten == (uint)sliceLen);
                sliceCount++;
                Stopwatch drainTimer = Stopwatch.StartNew();
                bool drained = writeOk && DrainCh340EchoSlice((uint)sliceLen);
                drainMs += drainTimer.ElapsedMilliseconds;
                if (!drained)
                {
                    mOutstandingEchoBytes = null;
                    mNumPreceedingEchoBytesToIgnore = 0;
                    LogCh340EchoSliceTiming(messageBytes.Length, sliceCount, sendTimer.ElapsedMilliseconds, drainMs);
                    DisplayStatusMessage("Did not transmit bytes properly.", StatusMessageType.LOG);
                    return echoed;
                }

                offset += sliceLen;
                echoed = (uint)offset;
            }

            LogCh340EchoSliceTiming(messageBytes.Length, sliceCount, sendTimer.ElapsedMilliseconds, drainMs);
            return echoed;
        }

        void LogCh340EchoSliceTiming(int byteCount, int sliceCount, long totalMs, long drainMs)
        {
            uint baud = Ch340EchoSliceBaud();

            DisplayStatusMessage("CH340 echo slices: " + byteCount + " bytes, " + sliceCount
                + " slices, " + baud + " baud, " + totalMs + " ms total, " + drainMs + " ms waiting for echo.",
                StatusMessageType.DEV);
        }

        bool DrainCh340EchoSlice(uint sliceLen)
        {
            mCh340EchoMismatch = false;

            uint messageRemaining = (mOutstandingEchoBytes == null) ? 0u : (uint)mOutstandingEchoBytes.Length;
            if (messageRemaining < sliceLen)
            {
                return false;
            }

            uint targetRemaining = messageRemaining - sliceLen;
            uint baud = Ch340EchoSliceBaud();

            long deadlineMs = ((sliceLen * 10L * 1000L) / baud) + CH340_ECHO_SLICE_MARGIN_MS;
            Stopwatch sliceTimer = Stopwatch.StartNew();

            while (true)
            {
                if (mCh340EchoMismatch)
                {
                    return false;
                }

                if (Ch340SliceEchoDrained(targetRemaining))
                {
                    return true;
                }

                uint avail = 0;
                if (!mCommunicationDevice.GetRxBytesAvailable(ref avail, 4))
                {
                    return false;
                }

                // A pending read is what makes the CH340 driver pull the chip FIFO.
                // BytesToRead stays 0 until that happens, so read one byte when the queue looks empty.
                uint toRead = (avail > 0) ? avail : 1;
                ReadAndAppendToReceiveBuffer(toRead);

                if (mCh340EchoMismatch)
                {
                    return false;
                }

                if (Ch340SliceEchoDrained(targetRemaining))
                {
                    return true;
                }

                if (sliceTimer.ElapsedMilliseconds > deadlineMs)
                {
                    DisplayStatusMessage("CH340 echo slice timed out.", StatusMessageType.LOG);
                    return false;
                }
            }
        }

        bool Ch340SliceEchoDrained(uint targetRemaining)
        {
            if (mNumPreceedingEchoBytesToIgnore != 0)
            {
                return false;
            }

            if (targetRemaining == 0)
            {
                return mOutstandingEchoBytes == null;
            }

            return (mOutstandingEchoBytes != null) && ((uint)mOutstandingEchoBytes.Length == targetRemaining);
        }

        protected uint TransmitBytes(byte[] messageBytes)
        {
            LogKWP2000Performance("TransmitBytes Start");

            uint totalNumBytesWritten = 0;
            bool success = true;

            long currentP4TesterInterByteTimeMinMs = CurrentTimingParameters.P4TesterInterByteTimeMinMs;

            if(!IsConnected())
            {
                currentP4TesterInterByteTimeMinMs = P4TesterInterByteTimeMinMsWhenConnecting;
            }

            if (currentP4TesterInterByteTimeMinMs > 0)
            {
                LogKWP2000Performance("TransmitBytes WriteStartWithInterByteTime " + currentP4TesterInterByteTimeMinMs);

                byte[] temp = new byte[1];
                uint numBytesWritten = 0;
                for (int x = 0; x < messageBytes.Length; x++)
                {
                    if (x > 0)
                    {
                        Stopwatch interByteTime = new Stopwatch();
                        interByteTime.Start();
                        while (interByteTime.ElapsedMilliseconds < currentP4TesterInterByteTimeMinMs) ;//busy loop
                    }

                    temp[0] = messageBytes[x];
                    bool writeSuccess = mCommunicationDevice.Write(temp, temp.Length, ref numBytesWritten, 4) && (numBytesWritten == temp.Length);
                    success &= writeSuccess;

                    LogKWP2000Performance("TransmitBytes WriteStartWithInterByteTime WroteByte");

                    if (!writeSuccess)
                    {
                        break;
                    }

                    totalNumBytesWritten += numBytesWritten;
                }

                LogKWP2000Performance("TransmitBytes WriteEndWithInterByteTime");
            }
            else
            {
                LogKWP2000Performance("TransmitBytes WriteStart");

                success = mCommunicationDevice.Write(messageBytes, messageBytes.Length, ref totalNumBytesWritten, 4) && (totalNumBytesWritten == messageBytes.Length);

                LogKWP2000Performance("TransmitBytes WriteEnd");
            }

            LogKWP2000Performance("TransmitBytes End");

            if (!success)
            {
                DisplayStatusMessage("Did not transmit bytes properly.", StatusMessageType.LOG);
            }

            return totalNumBytesWritten;
        }

        protected bool IsOutstandingEcho()
        {
            return (mOutstandingEchoBytes != null) || (mNumPreceedingEchoBytesToIgnore > 0);
        }

        //the most we can do in this function is keep reading until we match the first byte, but is possible the first byte is corrupt, so we can't really do that either
        protected bool ConsumeEchoFromReceiveBuffer()
        {
//DO NOT CHECK IN - USED FOR TESTING COMMUNICATION CORRUPTION
//mNumPreceedingEchoBytesToIgnore = 0;

            bool foundEcho = !mConsumeTransmitEcho;

            if ((mNumBytesInReceiveBuffer > 0) && IsOutstandingEcho() && mConsumeTransmitEcho)
            {
                uint totalEchoBytes = mNumPreceedingEchoBytesToIgnore;

                if (mOutstandingEchoBytes != null)
                {
                    totalEchoBytes += (uint)mOutstandingEchoBytes.Length;
                }

                foundEcho = true;
                uint numReceivedEchoBytes = Math.Min(mNumBytesInReceiveBuffer, totalEchoBytes);
                uint numEchoBytesMatched = numReceivedEchoBytes;

                if (mOutstandingEchoBytes != null)
                {
                    for (uint x = mNumPreceedingEchoBytesToIgnore; x < numReceivedEchoBytes; x++)
                    {
                        if (mOutstandingEchoBytes[x - mNumPreceedingEchoBytesToIgnore] != mReceiveBuffer[x])
                        {
                            numEchoBytesMatched = x;
                            foundEcho = false;
                            break;
                        }
                    }
                }

                if (!foundEcho)
                {
                    mCh340EchoMismatch = true;
                    DisplayStatusMessage("Read incorrect echo from ECU while sending message bytes. Matched first " + numEchoBytesMatched + " of " + numReceivedEchoBytes + " bytes.", StatusMessageType.LOG);

                    if (mOutstandingEchoBytes != null)
                    {
                        string expected = "Expected: ";
                        for (int x = 0; x < mOutstandingEchoBytes.Length; ++x) { expected += mOutstandingEchoBytes[x].ToString("X2") + " "; }
                        DisplayStatusMessage(expected, StatusMessageType.LOG);
                    }

                    string read = "Read:     ";
                    for (int x = 0; x < numReceivedEchoBytes; ++x) { read += mReceiveBuffer[x].ToString("X2") + " "; }
                    DisplayStatusMessage(read, StatusMessageType.LOG);

                    if (mNumPreceedingEchoBytesToIgnore > 0)
                    {
                        DisplayStatusMessage("Was ignoring first " + mNumPreceedingEchoBytesToIgnore + " bytes of the echo.", StatusMessageType.LOG);
                    }

                    DisplayStatusMessage("Clearing remaining expected echo bytes.", StatusMessageType.LOG);

                    //echo didn't match, give up on trying to match any more echo
                    mOutstandingEchoBytes = null;
                    mNumPreceedingEchoBytesToIgnore = 0;
                }

                //remove the part of the echo that matched from the receive buffer
                RemoveBytesFromReceiveBuffer(numEchoBytesMatched, false);

                if(foundEcho)
                {
                    uint numOutstandingEchoBytesToRemove = numEchoBytesMatched;

                    //remove the echo from the outstanding echo bytes buffer
                    if (numOutstandingEchoBytesToRemove > mNumPreceedingEchoBytesToIgnore)
                    {
                        if (mNumPreceedingEchoBytesToIgnore > 0)
                        {
                            numOutstandingEchoBytesToRemove -= mNumPreceedingEchoBytesToIgnore;
                            mNumPreceedingEchoBytesToIgnore = 0;
                        }

                        if ((mOutstandingEchoBytes != null) && (numOutstandingEchoBytesToRemove < mOutstandingEchoBytes.Length))
                        {
                            uint newNumOutstandingEchoBytes = (uint)mOutstandingEchoBytes.Length - numOutstandingEchoBytesToRemove;
                            byte[] newOutstandingEcho = new byte[newNumOutstandingEchoBytes];
                            Array.Copy(mOutstandingEchoBytes, numOutstandingEchoBytesToRemove, newOutstandingEcho, 0, newNumOutstandingEchoBytes);
                            mOutstandingEchoBytes = newOutstandingEcho;
                        }
                        else
                        {
                            mOutstandingEchoBytes = null;
                        }
                    }
                    else
                    {
                        mNumPreceedingEchoBytesToIgnore -= numOutstandingEchoBytesToRemove;
                    }
                }
            }

            return foundEcho;
        }

        protected void RemoveAllBytesFromReceiveBuffer()
        {
            RemoveBytesFromReceiveBuffer(mNumBytesInReceiveBuffer, false);
        }

        protected void RemoveBytesFromReceiveBuffer(uint numBytes, bool shouldMarkBufferDirty)
        {
            if (mNumBytesInReceiveBuffer > numBytes)
            {
                Buffer.BlockCopy(mReceiveBuffer, (int)numBytes, mReceiveBuffer, 0, (int)(mNumBytesInReceiveBuffer - numBytes));
                mNumBytesInReceiveBuffer -= numBytes;
            }
            else
            {
                mNumBytesInReceiveBuffer = 0;
            }

            if (mNumBytesInReceiveBuffer > 0)
            {
                mReceiveBufferIsDirty |= shouldMarkBufferDirty;
            }
        }

        public bool AnyMessagesPendingSend()
        {
            return (mMessagesPendingSend.Count > 0);
        }

        protected bool IsCurrentMessagePendingSend(byte serviceID)
        {
            return AnyMessagesPendingSend() && (mMessagesPendingSend.Peek().mServiceID == serviceID);
        }

        protected bool ShouldWaitForMultipleResponses()
        {
            if(IsExpectingResponses())
            {
                if(mMessagesPendingSend.Peek().mAddressMode == KWP2000AddressMode.Functional)
                {
                    return true;
                }

                if (DoesExpectedResponseUseDataSegmentation())
                {
                    return true;
                }
            }

            return false;
        }

        protected bool IsExpectingResponses()
        {
            bool isExpecting = mCurrentMessageSentProperly && !mCurrentMessageSentFinishedEvent && !mCurrentMessageWaitedForAllReplies && AnyMessagesPendingSend() && (ConnectionStatus != ConnectionStatusType.Disconnected);

            // A stalled P2 used to fail this assert and terminate a Debug build. Restart it so the
            // response timeout can retry or finish the pending message.
            if (isExpecting && !mP2ECUResponseTimeOut.IsRunning && !mP1ECUResponseInterByteTimeOut.IsRunning)
            {
                DisplayStatusMessage("Expecting an ECU response but P1 and P2 are not running. Restarting P2.", StatusMessageType.LOG);
                mP2ECUResponseTimeOut.Start();
            }

            return isExpecting;
        }

        protected bool IsExpectingResponsesFor(byte serviceID)
        {
            return IsExpectingResponses() && IsCurrentMessagePendingSend(serviceID);
        }

        protected bool IsExpectedResponse(KWP2000Message responseMessage)
        {
            return IsExpectingResponses() && IsResponseToRequest(mMessagesPendingSend.Peek().mServiceID, responseMessage);
        }

        protected bool DoesExpectedResponseUseDataSegmentation()
        {
            return IsExpectingResponses() && DoesRequestResponseUseDataSegmentation(mMessagesPendingSend.Peek().mServiceID);
        }

        protected bool ProcessReceiveBuffer(out uint additionalBytesNeededToCompleteMessage, bool searchAllOffsets)
        {
            additionalBytesNeededToCompleteMessage = 0;

            bool foundAnyMessage = false;//should be true even if the message is invalid
            bool keepLookingForMessage = true;
            uint receiveBufferOffset = 0;

            while (keepLookingForMessage)
            {
                KWP2000Message message;
                var messageErrorCode = ReadMessageFromReceiveBuffer(receiveBufferOffset, out message, out additionalBytesNeededToCompleteMessage);

                #region receivedNewMessage
                if ((message != null) && (messageErrorCode == MessageErrorCode.MessageOK))
                {
                    foundAnyMessage = true;//need to indicate we found a message so that the P2 and P3 timers can be restarted

                    bool validAddressMode = (message.mAddressMode == KWP2000AddressMode.Physical) || (message.mAddressMode == KWP2000AddressMode.None);
                    bool addressedToTester = (message.mDestination == TESTER_ADDRESS);
                    bool isResponseMessage = IsServiceIDResponse(message.mServiceID);

                    bool receivedMessageOK = validAddressMode && addressedToTester && isResponseMessage;

                    if (receivedMessageOK)
                    {
                        mP2ECUResponseMaxTimeCurrent = CurrentTimingParameters.P2ECUResponseTimeMaxMs;
                        DisplayStatusMessage("Setting P2 max to " + mP2ECUResponseMaxTimeCurrent + "ms because we received a complete message.", StatusMessageType.TRACE);

                        keepLookingForMessage = false;

                        DisplayStatusMessage("Received message with service ID: " + GetServiceIDString(message.mServiceID), StatusMessageType.TRACE);
#if DEBUG
                        //wrapped in DEBUG #if so we don't impact performance
                        DisplayStatusMessage("Received data: " + message.GetDataString(this), StatusMessageType.TRACE);
#endif

                        //ignore messages unless they are a response
                        if (IsExpectedResponse(message))
                        {
                            mNumConsecutiveUnsolicitedResponses = 0;

                            bool shouldTriggerMessageHandler = true;
                            bool shouldResendMessage = false;
                            bool isOKToFinishWaitingForResponse = true;

                            switch (message.mServiceID)
                            {
                                #region StartCommunication
                                case (byte)KWP2000ServiceID.StartCommunicationPositiveResponse:
                                {
                                    if (ConnectionStatus != ConnectionStatusType.ConnectionPending)
                                    {
                                        DisplayStatusMessage("Connection is not pending, but received a Start Communication Positive Response message.", StatusMessageType.LOG);
                                    }

                                    if (message.DataLength == 2)
                                    {
                                        byte keyByte1 = (byte)(message.mData[0] & 0x7F);//assuming seven data bits and odd parity bit
                                        byte keyByte2 = (byte)(message.mData[1] & 0x7F);//assuming seven data bits and odd parity bit

                                        if (IsKeyByte1ValidKWP2000(keyByte1, false) && IsKeyByte2ValidKWP2000(keyByte2, false))
                                        {
                                            if (keyByte2 != KWP_2000_PROTOCOL_KEY_BYTE_2)
                                            {
                                                DisplayStatusMessage("Unknown protocol type defined by second key byte: 0x" + keyByte2.ToString("X2"), StatusMessageType.LOG);
                                            }

                                            SetCommunicationPhysicalAddressAndKeyBytes(message.mSource, keyByte1, keyByte2);
                                            ConnectionStatus = ConnectionStatusType.Connected;
                                        }
                                        else
                                        {
                                            DisplayStatusMessage("Invalid key bytes: 0x" + keyByte1.ToString("X2") + " 0x" + keyByte2.ToString("X2"), StatusMessageType.LOG);
                                        }
                                    }
                                    else
                                    {
                                        DisplayStatusMessage("Invalid number of data bytes for Start Communication Positive Response message.", StatusMessageType.LOG);
                                    }

                                    break;
                                }
                                #endregion
                                #region StopCommunication
                                case (byte)KWP2000ServiceID.StopCommunicationPositiveResponse:
                                {
                                    ConnectionStatus = ConnectionStatusType.Disconnected;
                                    break;
                                }
                                #endregion
                                #region TesterPresent
                                case (byte)KWP2000ServiceID.TesterPresentPositiveReponse:
                                {
                                    shouldTriggerMessageHandler = false;
                                    break;
                                }
                                #endregion
                                #region NegativeResponse
                                case (byte)KWP2000ServiceID.NegativeResponse:
                                {
                                    if (message.DataLength == 2)
                                    {
                                        byte responseCode = message.mData[1];
                                        // Routine-not-complete, response-pending, and busy-repeat are the
                                        // normal poll replies during erase, checksum, and transfer.
                                        bool inProgress = (responseCode == (byte)KWP2000ResponseCode.RoutineNotCompleteOrServiceInProgress)
                                            || (responseCode == (byte)KWP2000ResponseCode.RequestCorrectlyReceived_ResponsePending)
                                            || (responseCode == (byte)KWP2000ResponseCode.Busy_RepeastRequest);
                                        if (OtpStandardSessionReply(message.mData[0], responseCode))
                                        {
                                            DisplayStatusMessage("10 81 was refused with 7F 10 12. The session stays open.", StatusMessageType.USER);
                                        }
                                        else
                                        {
                                            DisplayStatusMessage("Received negative response for service ID: " + GetServiceIDString(message.mData[0])
                                                + ", with response code: " + GetResponseCodeString(responseCode),
                                                inProgress ? StatusMessageType.TRACE : StatusMessageType.LOG);
                                        }

                                        if (responseCode == (byte)KWP2000ResponseCode.RequestCorrectlyReceived_ResponsePending)
                                        {
                                            //only wait for another message if we are connected
                                            if (ConnectionStatus == ConnectionStatusType.Connected)
                                            {
                                                shouldTriggerMessageHandler = false;//don't remove the message from the queue, we will get another response
                                                isOKToFinishWaitingForResponse = false;//the real response is still coming

                                                mP2ECUResponseMaxTimeCurrent = CurrentTimingParameters.P3TesterResponseTimeMaxMs;//set to busy wait max time
                                                DisplayStatusMessage("Setting P2 max time to " + mP2ECUResponseMaxTimeCurrent + "ms and waiting for another message.", StatusMessageType.TRACE);
                                            }
                                        }
                                        else if (responseCode == (byte)KWP2000ResponseCode.Busy_RepeastRequest)
                                        {
                                            shouldTriggerMessageHandler = false;//we will need to resend the message
                                            shouldResendMessage = true;//we will need to resend the message

                                            DisplayStatusMessage("ECU was too busy to receive message, resending.", StatusMessageType.LOG);
                                        }
                                        else if (message.mData[0] == (byte)KWP2000ServiceID.StartCommunication)
                                        {
                                            shouldTriggerMessageHandler = false;
                                        }
                                        else if (message.mData[0] == (byte)KWP2000ServiceID.TesterPresent)
                                        {
                                            shouldTriggerMessageHandler = false;
                                        }
                                        else if (message.mData[0] == (byte)KWP2000ServiceID.StopCommunication)
                                        {
                                            shouldTriggerMessageHandler = false;

                                            //I don't care, disconnect anyway
                                            DisplayStatusMessage("Received negative response to StopCommunication request, disconnecting anyway.", StatusMessageType.USER);

                                            ConnectionStatus = ConnectionStatusType.Disconnected;
                                        }
                                    }
                                    else
                                    {
                                        DisplayStatusMessage("Received invalid message: " + GetServiceIDString(message.mServiceID), StatusMessageType.LOG);
                                    }

                                    break;
                                }
                                #endregion
                            }

                            Debug.Assert(IsExpectingResponses() || (ConnectionStatus == ConnectionStatusType.Disconnected));

                            if (shouldResendMessage)
                            {
                                //don't count the last send attempt, since we need to resend the request
                                if (mNumSendAttemptsForCurrentMessage > 0)
                                {
                                    mNumSendAttemptsForCurrentMessage--;
                                }
                            }
                            else
                            {
                                //the current message response we are handling is a valid response
                                mCurrentMessageReceivedAnyResponses = true;
                            }

                            if (shouldTriggerMessageHandler && (ReceivedMessageEvent != null))
                            {
                                // Invoke on this thread. QueueAndTriggerEvent uses Task.Run and will
                                // never dispatch if mNumQueuedEventHandlersInProgress is stuck (#100).
                                DispatchReceivedMessage(message);
                            }

                            //don't keep waiting for more messages if we don't have to
                            if (isOKToFinishWaitingForResponse && !ShouldWaitForMultipleResponses())
                            {
                                //we got one response, and we don't have to wait for anymore, so no need to time out
                                FinishedSendingCurrentMessage();
                            }

                            if (ConnectionStatus == ConnectionStatusType.ConnectionPending)
                            {
                                //if we were trying to connect and we got a message, we consider that a successful connection
                                //don't set the key bytes or address, since they must be right if we got a response
                                ConnectionStatus = ConnectionStatusType.Connected;
                            }
                        }
                        else
                        {
                            mNumConsecutiveUnsolicitedResponses++;
                            DisplayStatusMessage("Ignoring message with service ID " + GetServiceIDString(message.mServiceID) + " because it was unsolicited", StatusMessageType.LOG);

                            if (message.mServiceID == (byte)KWP2000ServiceID.NegativeResponse)
                            {
                                if (message.DataLength >= 2)
                                {
                                    DisplayStatusMessage("Unsolicited negative response, request ID: " + (KWP2000ServiceID)message.mData[0] + " response code: " + (KWP2000ResponseCode)message.mData[1], StatusMessageType.LOG);
                                }
                            }

                            if ((mNumConsecutiveUnsolicitedResponses >= 5) && ((ConnectionStatus != ConnectionStatusType.DisconnectionPending) && (ConnectionStatus != ConnectionStatusType.Disconnected)))
                            {
                                DisplayStatusMessage("Too many consecutive unsolicited messages from ECU, disconnecting.", StatusMessageType.USER);
                                DisconnectFromECU();
                            }
                        }
                    }
                    else
                    {
                        if(!validAddressMode)
                        {
                            DisplayStatusMessage("Ignoring received message with invalid address mode " + message.mAddressMode + ". Message service ID was " + GetServiceIDString(message.mServiceID), StatusMessageType.LOG);
                        }
                        else if(!addressedToTester)
                        {
                            DisplayStatusMessage("Ignoring received message not addressed to tester with address " + message.mDestination.ToString("X2") + ". Message service ID was " + GetServiceIDString(message.mServiceID), StatusMessageType.LOG);
                        }
                        else if (!isResponseMessage)
                        {
                            DisplayStatusMessage("Ignoring received message that is not a response. Message service ID was " + GetServiceIDString(message.mServiceID), StatusMessageType.LOG);
                        }
                        else
                        {
                            DisplayStatusMessage("Ignoring received message for unknown reason. Message service ID was " + GetServiceIDString(message.mServiceID), StatusMessageType.LOG);
                            Debug.Fail("Unknown reason for message failure");
                        }
                    }
                }
                #endregion
                #region didntReceiveMessage
                else
                {
                    if(messageErrorCode == MessageErrorCode.NotEnoughData)
                    {
                        if (searchAllOffsets)
                        {
                            receiveBufferOffset++;
                            keepLookingForMessage = (mNumBytesInReceiveBuffer > receiveBufferOffset);
                        }
                        else
                        {
                            keepLookingForMessage = false;
                        }
                    }
                    else if (   (messageErrorCode == MessageErrorCode.InvalidChecksum)
                            || (messageErrorCode == MessageErrorCode.RequestedTooMuchData)
                            || (messageErrorCode == MessageErrorCode.MessageContainsNoData) )
                    {
                        if (receiveBufferOffset == 0)
                        {
                            DisplayStatusMessage("Could not construct valid message from received data: " + GetMessageErrorCodeString(messageErrorCode), StatusMessageType.LOG);

                            if (mNumBytesInReceiveBuffer > 0)
                            {
                                DisplayStatusMessage("Trying to create a valid message by discarding the first byte of the receive buffer. Removed: 0x" + mReceiveBuffer[0].ToString("X2"), StatusMessageType.LOG);
                                RemoveBytesFromReceiveBuffer(1, true);
                            }

                            keepLookingForMessage = (mNumBytesInReceiveBuffer > 0);
                        }
                        else
                        {
                            if (searchAllOffsets)
                            {
                                receiveBufferOffset++;
                                keepLookingForMessage = (mNumBytesInReceiveBuffer > receiveBufferOffset);
                            }
                            else
                            {
                                keepLookingForMessage = false;
                            }
                        }
                    }
                    else
                    {
                        Debug.Fail("Unknown message error code");

                        //removing a byte and continuing seems like all we can do
                        RemoveBytesFromReceiveBuffer(1, true);
                        keepLookingForMessage = (mNumBytesInReceiveBuffer > 0);
                    }
                }
                #endregion
            }

            mReceiveBufferIsDirty = false;

            return foundAnyMessage;
        }

        protected bool DetermineReceiveBufferMessageRequirements(uint bufferOffset, out byte numHeaderBytes, out byte addressMode, out byte numDataBytes, out byte numChecksumBytes)
        {
            bool dataValid = false;

            numHeaderBytes = 0;
            numDataBytes = 0;
            numChecksumBytes = 0;
            addressMode = 0;

            if (mNumBytesInReceiveBuffer > bufferOffset)
            {
                numHeaderBytes = 1;
                addressMode = (byte)(mReceiveBuffer[bufferOffset] & 0xC0);
                numDataBytes = (byte)(mReceiveBuffer[bufferOffset] & 0x3F);
                numChecksumBytes = 1;

                if ((addressMode == (byte)KWP2000AddressMode.Functional)
                    || (addressMode == (byte)KWP2000AddressMode.Physical))
                {
                    numHeaderBytes = 3;
                }
                else
                {
                    numHeaderBytes = 1;
                }

                if (numDataBytes == 0)
                {
                    if (mNumBytesInReceiveBuffer > numHeaderBytes)
                    {
                        numDataBytes = mReceiveBuffer[bufferOffset + numHeaderBytes];
                    }
                    else
                    {
                        //hmm... they didn't tell us how many data bytes they want...
                    }

                    numHeaderBytes++;
                }

                dataValid = true;
            }

            return dataValid;
        }

        protected MessageErrorCode ReadMessageFromReceiveBuffer(uint bufferOffset, out KWP2000Message message, out uint additionalBytesNeeded)
        {
            message = null;
            additionalBytesNeeded = 0;
            MessageErrorCode errorCode = MessageErrorCode.UnknownError;

            byte numHeaderBytes = 0;
            byte numDataBytes = 0;
            byte numChecksumBytes = 0;
            byte addressMode = 0;

            if (DetermineReceiveBufferMessageRequirements(bufferOffset, out numHeaderBytes, out addressMode, out numDataBytes, out numChecksumBytes))
            {
                uint totalDataLength = (uint)(numHeaderBytes + numDataBytes + numChecksumBytes);

                //setup current values in case message doesn't contain address info
                byte destination = TESTER_ADDRESS;
                byte source = CommunicationAddress;

                if (mNumBytesInReceiveBuffer >= bufferOffset + numHeaderBytes)
                {
                    if ((addressMode == (byte)KWP2000AddressMode.Physical) || (addressMode == (byte)KWP2000AddressMode.Functional))
                    {
                        destination = mReceiveBuffer[bufferOffset + 1];
                        source = mReceiveBuffer[bufferOffset + 2];
                    }

                    if (mNumBytesInReceiveBuffer > bufferOffset + numHeaderBytes)
                    {
                        if (numDataBytes > 0)
                        {
                            byte serviceID = mReceiveBuffer[bufferOffset + numHeaderBytes];

                            if (totalDataLength <= MAX_MESSAGE_SIZE)
                            {
                                //data length + header length + checksum length
                                if (mNumBytesInReceiveBuffer >= bufferOffset + totalDataLength)
                                {
                                    byte[] messageData = null;

                                    if (numDataBytes >= 2)//service id is first byte, and then any bytes after that we call data
                                    {
                                        messageData = new byte[numDataBytes - 1];//we don't include the service id
                                        //start reading after the header bytes and service ID
                                        Buffer.BlockCopy(mReceiveBuffer, (int)bufferOffset + numHeaderBytes + 1, messageData, 0, numDataBytes - 1);
                                    }

                                    byte checksum = mReceiveBuffer[bufferOffset + numHeaderBytes + numDataBytes];

                                    byte calcChecksum = 0;
                                    for (int x = 0; x < (numHeaderBytes + numDataBytes); x++)
                                    {
                                        calcChecksum += mReceiveBuffer[bufferOffset + x];
                                    }

                                    if (checksum == calcChecksum)
                                    {
                                        message = new KWP2000Message((KWP2000AddressMode)addressMode, source, destination, serviceID, messageData);

    #if LOG_RECEIVED_MESSAGE_DATA
                                                                                                                                                                                                                            //string fileName = "CommunicationLogReceived.bin";
                                string fileName = "CommunicationLog.bin";
                                System.IO.FileStream stream = null;

                                if (!System.IO.File.Exists(fileName))
                                {
                                    stream = System.IO.File.Create(fileName);
                                }
                                else
                                {
                                    stream = System.IO.File.OpenWrite(fileName);
                                }

                                stream.Seek(0, System.IO.SeekOrigin.End);
                                stream.WriteByte(0x88);
                                stream.WriteByte(0x88);
                                stream.Write(mReceiveBuffer, 0, (int)startOfNextMessage);
                                stream.Close();
    #endif
                                        if (bufferOffset > 0)
                                        {
                                            DisplayStatusMessage("Discarding first " + bufferOffset + " bytes from the receive buffer because a message starts there.", StatusMessageType.LOG);
                                        }

                                        //throw away the ignored bytes
                                        RemoveBytesFromReceiveBuffer(bufferOffset + totalDataLength, false);

                                        errorCode = MessageErrorCode.MessageOK;
                                    }
                                    else
                                    {
                                        errorCode = MessageErrorCode.InvalidChecksum;
                                    }
                                }
                                else
                                {
                                    additionalBytesNeeded = totalDataLength - mNumBytesInReceiveBuffer;
                                    errorCode = MessageErrorCode.NotEnoughData;
                                }
                            }
                            else
                            {
                                errorCode = MessageErrorCode.RequestedTooMuchData;
                            }
                        }
                        else
                        {
                            errorCode = MessageErrorCode.MessageContainsNoData;
                        }
                    }
                    else
                    {
                        additionalBytesNeeded = totalDataLength - mNumBytesInReceiveBuffer;
                        errorCode = MessageErrorCode.NotEnoughData;
                    }
                }
                else
                {
                    additionalBytesNeeded = totalDataLength - mNumBytesInReceiveBuffer;
                    errorCode = MessageErrorCode.NotEnoughData;
                }
            }
            else
            {
                additionalBytesNeeded = 1;//read one more to get a better idea of how much we need
                errorCode = MessageErrorCode.NotEnoughData;
            }

            return errorCode;
        }

        public string GetServiceIDString(byte serviceID)
        {
            if(Enum.IsDefined(typeof(KWP2000ServiceID), serviceID))
            {
                return Enum.GetName(typeof(KWP2000ServiceID), serviceID);
            }
            else
            {
                return "0x" + serviceID.ToString("X2");
            }
        }

        public string GetResponseCodeString(byte responseCode)
        {
            if (Enum.IsDefined(typeof(KWP2000ResponseCode), responseCode))
            {
                return Enum.GetName(typeof(KWP2000ResponseCode), responseCode);
            }
            else
            {
                return "0x" + responseCode.ToString("X2");
            }
        }

        protected string GetMessageErrorCodeString(MessageErrorCode errorCode)
        {
            //todo: get rid of this function and use an extension method that reads description attributes

            if (Enum.IsDefined(errorCode.GetType(), errorCode))
            {
                return Enum.GetName(errorCode.GetType(), errorCode);
            }
            else
            {
                return "Unknown message error code: 0x" + ((byte)errorCode).ToString("X2");
            }
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
