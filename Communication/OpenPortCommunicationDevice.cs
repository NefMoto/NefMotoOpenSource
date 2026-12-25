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
using System.Collections.Generic;
using System.Threading;
using OpenPort;
using Shared;

namespace Communication
{
    /// <summary>
    /// OpenPort 2.0 K-line byte pipe. Firmware owns five-baud and the fast-init pulse.
    /// </summary>
    public class OpenPortCommunicationDevice : ICommunicationDevice
    {
        private readonly object _gate = new object();
        private readonly Queue<byte> _kline = new Queue<byte>();
        private readonly List<OpenPort2Event> _replies = new List<OpenPort2Event>();
        private readonly OpenPort2Protocol _proto = new OpenPort2Protocol();
        private IOpenPortStream _stream;
        private OpenPortDeviceInfo _info;
        private Thread _reader;
        private volatile bool _run;
        private int _channel = OpenPort2Protocol.Iso9141Channel;
        private uint _readTimeoutMs = 1000;
        private uint _writeTimeoutMs = 1000;
        private string _firmware;

        public static DisplayStatusMessageDelegate LogMessage { get; set; }

        public static IEnumerable<DeviceInfo> Enumerate(DisplayStatusMessageDelegate logMessage = null)
        {
            var devices = new List<DeviceInfo>();
            foreach (OpenPortNode node in OpenPortEnumerator.Enumerate(logMessage))
            {
                devices.Add(new OpenPortDeviceInfo(node.Path, node.Description, node.SerialNumber, node.IsStorage));
            }

            return devices;
        }

        public bool IsOpen
        {
            get { return (_stream != null) && _stream.IsOpen; }
        }

        public DeviceType Type
        {
            get { return DeviceType.OpenPort; }
        }

        public string DeviceName
        {
            get { return _info?.Description ?? "OpenPort 2.0"; }
        }

        public string SerialNumber
        {
            get { return _info?.SerialNumber ?? string.Empty; }
        }

        public string Firmware
        {
            get { return _firmware; }
        }

        public bool Open(DeviceInfo deviceInfo)
        {
            if (!(deviceInfo is OpenPortDeviceInfo info))
            {
                return false;
            }

            Close();
            _info = info;
            _stream = OpenPortStream.Open(info.Path, info.IsStorage, out string error);
            if (_stream == null)
            {
                Log(error ?? ("Could not open " + info.Path));
                _info = null;
                return false;
            }

            try
            {
                _run = true;
                _reader = new Thread(ReadLoop) { IsBackground = true, Name = "OpenPort" };
                _reader.Start();
                WriteRaw(OpenPort2Protocol.SyncPrefix(), 1000);
                DrainReplies(200);
                if (!SendWait(OpenPort2Protocol.Identify(), 1000, out OpenPort2Event ident) || (ident.Kind != OpenPort2EventKind.Identify))
                {
                    DrainReplies(200);
                    if (!SendWait(OpenPort2Protocol.Identify(), 1000, out ident) || (ident.Kind != OpenPort2EventKind.Identify))
                    {
                        Log("OpenPort did not answer ati.");
                        Close();
                        return false;
                    }
                }

                _firmware = ident.Line;
                Log("OpenPort firmware: " + _firmware);
                if (!SendOk(_proto.Attach(), 1000))
                {
                    Log("OpenPort ata failed.");
                    Close();
                    return false;
                }

                if (!OpenChannel(OpenPort2Protocol.Iso9141Channel))
                {
                    Close();
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Log("OpenPort open failed: " + ex.Message);
                Close();
                return false;
            }
        }

        public void Close()
        {
            try
            {
                if ((_stream != null) && _stream.IsOpen)
                {
                    try
                    {
                        if (_proto.KeepLoopback)
                        {
                            SendOk(_proto.SetConfig(_channel, OpenPort2Protocol.Loopback, 0), 500);
                        }

                        SendOk(_proto.CloseChannel(_channel), 500);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            _run = false;

            IOpenPortStream stream = _stream;
            _stream = null;
            stream?.Dispose();
            PulseGate();
            Thread reader = _reader;
            _reader = null;
            if ((reader != null) && reader.IsAlive)
            {
                reader.Join(500);
            }

            lock (_gate)
            {
                _kline.Clear();
                _replies.Clear();
            }

            _proto.ResetParser();
            _info = null;
            _firmware = null;
        }

        public bool Reset()
        {
            return Purge(PurgeType.RX | PurgeType.TX);
        }

        public bool Purge(PurgeType purgeType)
        {
            if (!IsOpen)
            {
                return false;
            }

            if ((purgeType & PurgeType.RX) != 0)
            {
                lock (_gate)
                {
                    _kline.Clear();
                }

                try
                {
                    _stream.Purge();
                }
                catch
                {
                    return false;
                }
            }

            return true;
        }

        public bool SetBaudRate(uint baudRate)
        {
            if (!IsOpen || (baudRate == 0) || (baudRate > int.MaxValue))
            {
                return false;
            }

            if (!SendOk(_proto.SetConfig(_channel, OpenPort2Protocol.DataRate, (int)baudRate), 500))
            {
                Log("OpenPort DATA_RATE write failed.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Bootmode needs the cable echo. KWP leaves LOOPBACK off and skips echo.
        /// </summary>
        public bool EnableTransmitEcho()
        {
            if (!IsOpen)
            {
                return false;
            }

            if (!SendOk(_proto.SetConfig(_channel, OpenPort2Protocol.Loopback, 1), 500))
            {
                Log("OpenPort LOOPBACK write failed.");
                return false;
            }

            _proto.KeepLoopback = true;
            return true;
        }

        public bool SetDataCharacteristics(DataBits dataBits, StopBits stopBits, Parity parity)
        {
            return IsOpen;
        }

        public bool SetFlowControl(FlowControl flowControl)
        {
            return IsOpen;
        }

        public bool SetTimeouts(uint readTimeoutMs, uint writeTimeoutMs)
        {
            _readTimeoutMs = readTimeoutMs == 0 ? 1 : readTimeoutMs;
            _writeTimeoutMs = writeTimeoutMs == 0 ? 1 : writeTimeoutMs;
            return IsOpen;
        }

        public bool SetLatency(byte latencyMs)
        {
            return true;
        }

        public bool SetDTR(bool state)
        {
            return IsOpen;
        }

        public bool SetRTS(bool state)
        {
            return IsOpen;
        }

        public bool SetBreak(bool state)
        {
            return IsOpen;
        }

        public bool SetBitMode(byte pinMask, BitMode mode)
        {
            return false;
        }

        public bool GetBitMode(out byte pinState)
        {
            pinState = 0;
            return false;
        }

        public bool Read(byte[] buffer, uint bytesToRead, ref uint bytesRead, uint timeoutMs)
        {
            bytesRead = 0;
            if (!IsOpen || (buffer == null) || (buffer.Length < bytesToRead))
            {
                return false;
            }

            int timeout = (int)(timeoutMs == 0 ? _readTimeoutMs : timeoutMs);
            int start = Environment.TickCount;
            lock (_gate)
            {
                while (true)
                {
                    while ((_kline.Count > 0) && (bytesRead < bytesToRead))
                    {
                        buffer[bytesRead++] = _kline.Dequeue();
                    }

                    if ((bytesRead > 0) || !WaitGate(start, timeout))
                    {
                        return true;
                    }
                }
            }
        }

        public bool Write(byte[] buffer, int bufferLength, ref uint bytesWritten, uint timeoutMs)
        {
            bytesWritten = 0;
            if (!IsOpen || (buffer == null) || (bufferLength <= 0))
            {
                return false;
            }

            var payload = new byte[bufferLength];
            Buffer.BlockCopy(buffer, 0, payload, 0, bufferLength);
            uint wait = timeoutMs == 0 ? _writeTimeoutMs : timeoutMs;
            if (wait < 1000)
            {
                wait = 1000;
            }

            byte[] packet = _proto.Transmit(_channel, payload);
            if (!SendOk(packet, (int)wait + 200))
            {
                return false;
            }

            bytesWritten = (uint)bufferLength;
            return true;
        }

        public bool GetRxBytesAvailable(ref uint bytesAvailable, uint maxAttempts)
        {
            bytesAvailable = 0;
            if (!IsOpen)
            {
                return false;
            }

            lock (_gate)
            {
                bytesAvailable = (uint)_kline.Count;
            }

            return true;
        }

        public bool GetTxBytesWaiting(ref uint bytesWaiting)
        {
            bytesWaiting = 0;
            return IsOpen;
        }

        public bool WaitForTransmitDrain(uint timeoutMs)
        {
            return IsOpen;
        }

        public bool ConsumesTransmitEcho { get { return false; } }
        public bool NeedsDumbModeEcho { get { return false; } }
        public bool RxQueueNeedsPendingRead { get { return false; } }
        public int MaxTxBytesBeforeEchoDrain { get { return 0; } }
        public bool HostAppliesP4InterByteDelay { get { return false; } }
        public bool FirmwareOwnsSlowInitHandshake { get { return true; } }
        public bool FirmwareOwnsFastInit { get { return true; } }

        public bool PrepareKlineWake() { return true; }

        public bool PrepareBootmodeLines()
        {
            return SetDTR(true) && SetRTS(false);
        }

        public bool FirmwareSlowInit(byte address, out byte keyByte1, out byte keyByte2)
        {
            return FiveBaudInit(address, out keyByte1, out keyByte2);
        }

        public bool TrySlowInitAddressFallback(byte connectAddress, DataBits dataBits, Parity parity, uint restoreBaud, bool consumeEcho, out uint precedingBytesToIgnore)
        {
            precedingBytesToIgnore = 0;
            return false;
        }

        /// <summary>
        /// Firmware five-baud. Mode 0 sends ~KB2 and reads ~address. Key bytes come from arw.
        /// </summary>
        public bool FiveBaudInit(byte address, out byte keyByte1, out byte keyByte2)
        {
            keyByte1 = 0;
            keyByte2 = 0;
            if (!IsOpen)
            {
                return false;
            }

            if (!SendOk(_proto.SetConfig(_channel, OpenPort2Protocol.FiveBaudMod, OpenPort2Protocol.FiveBaudModIso14230), 500))
            {
                Log("OpenPort FIVE_BAUD_MOD write failed.");
            }

            Purge(PurgeType.RX);
            if (!SendWait(_proto.FiveBaud(_channel, address), 5000, out OpenPort2Event reply))
            {
                return false;
            }

            if (reply.Kind == OpenPort2EventKind.Error)
            {
                Log("OpenPort atw failed: " + reply.Line);
                return false;
            }

            if ((reply.Kind != OpenPort2EventKind.FiveBaud) || (reply.Bytes == null) || (reply.Bytes.Length < 2))
            {
                Log("OpenPort atw reply was not key bytes: " + (reply.Line ?? ""));
                return false;
            }

            keyByte1 = reply.Bytes[0];
            keyByte2 = reply.Bytes[1];
            return true;
        }

        public bool SelectIso14230()
        {
            if (!IsOpen)
            {
                return false;
            }

            if (_channel == OpenPort2Protocol.Iso14230Channel)
            {
                return true;
            }

            SendOk(_proto.CloseChannel(_channel), 500);
            return OpenChannel(OpenPort2Protocol.Iso14230Channel);
        }

        public bool FastInitPulse()
        {
            if (!IsOpen || !SelectIso14230())
            {
                return false;
            }

            if (!SendWait(_proto.FastInit(_channel, null), 1000, out OpenPort2Event reply))
            {
                return false;
            }

            // Pulse-only aty answers are 7 after the 25/25 ms wake.
            return (reply.Kind == OpenPort2EventKind.Error && reply.ErrorCode == 7)
                || (reply.Kind == OpenPort2EventKind.FastInit)
                || (reply.Kind == OpenPort2EventKind.Ascii);
        }

        public bool FastInitRequest(byte[] request, out byte[] response)
        {
            response = Array.Empty<byte>();
            if (!IsOpen || (request == null) || (request.Length == 0) || !SelectIso14230())
            {
                return false;
            }

            if (!SendWait(_proto.FastInit(_channel, request), 2000, out OpenPort2Event reply))
            {
                return false;
            }

            if (reply.Kind != OpenPort2EventKind.FastInit)
            {
                return false;
            }

            var collected = new List<byte>();
            int start = Environment.TickCount;
            lock (_gate)
            {
                while (collected.Count < reply.FastInitLength)
                {
                    for (int i = _replies.Count - 1; i >= 0; i--)
                    {
                        if (_replies[i].Kind == OpenPort2EventKind.FastInitData)
                        {
                            collected.AddRange(_replies[i].Bytes);
                            _replies.RemoveAt(i);
                        }
                    }

                    if (!WaitGate(start, 500))
                    {
                        break;
                    }
                }
            }

            if (collected.Count == 0)
            {
                lock (_gate)
                {
                    while (_kline.Count > 0)
                    {
                        collected.Add(_kline.Dequeue());
                    }
                }
            }

            response = collected.ToArray();
            return response.Length > 0;
        }

        public void InjectRx(byte[] data)
        {
            if ((data == null) || (data.Length == 0))
            {
                return;
            }

            lock (_gate)
            {
                foreach (byte value in data)
                {
                    _kline.Enqueue(value);
                }

                Monitor.PulseAll(_gate);
            }
        }

        private bool OpenChannel(int channel)
        {
            if (!SendOk(_proto.OpenKLine(channel), 1000))
            {
                Log("OpenPort ato" + channel + " failed.");
                return false;
            }

            _channel = channel;
            SetEightBitKLine(channel);
            if (!SendOk(_proto.PassAllFilter(channel), 1000))
            {
                Log("OpenPort pass filter failed.");
                return false;
            }

            return true;
        }

        private void SetEightBitKLine(int channel)
        {
            // J2534 DATA_BITS: 0 is 8 data bits, 1 is 7 data bits.
            if (!SendOk(_proto.SetConfig(channel, OpenPort2Protocol.DataBitsParam, OpenPort2Protocol.DataBits8), 500))
            {
                Log("OpenPort DATA_BITS write failed.");
            }

            if (!SendOk(_proto.SetConfig(channel, OpenPort2Protocol.ParityParam, OpenPort2Protocol.ParityNone), 500))
            {
                Log("OpenPort PARITY write failed.");
            }

            // Raw K-line bytes. Default P1_MAX holds each RX byte until 20 ms idle.
            SendOk(_proto.SetConfig(channel, OpenPort2Protocol.P1Max, 1), 500);
            SendOk(_proto.SetConfig(channel, OpenPort2Protocol.P3Min, 0), 500);
            SendOk(_proto.SetConfig(channel, OpenPort2Protocol.P4Min, 0), 500);
        }

        private bool SendOk(byte[] command, int timeoutMs)
        {
            return SendWait(command, timeoutMs, out OpenPort2Event reply)
                && (reply.Kind != OpenPort2EventKind.Error);
        }

        private bool SendWait(byte[] command, int timeoutMs, out OpenPort2Event reply)
        {
            reply = null;
            if (!IsOpen)
            {
                return false;
            }

            lock (_gate)
            {
                _replies.Clear();
            }

            try
            {
                WriteRaw(command, timeoutMs);
            }
            catch (Exception ex)
            {
                Log("OpenPort write failed: " + ex.Message);
                return false;
            }

            int start = Environment.TickCount;
            lock (_gate)
            {
                while (true)
                {
                    for (int i = 0; i < _replies.Count; i++)
                    {
                        OpenPort2Event ev = _replies[i];
                        if ((ev.Kind == OpenPort2EventKind.KLine) || (ev.Kind == OpenPort2EventKind.FastInitData))
                        {
                            continue;
                        }

                        _replies.RemoveAt(i);
                        reply = ev;
                        return true;
                    }

                    if (!WaitGate(start, timeoutMs))
                    {
                        return false;
                    }
                }
            }
        }

        private void DrainReplies(int timeoutMs)
        {
            int start = Environment.TickCount;
            lock (_gate)
            {
                while (true)
                {
                    _replies.Clear();
                    _kline.Clear();
                    if (!WaitGate(start, timeoutMs))
                    {
                        return;
                    }
                }
            }
        }

        private void WriteRaw(byte[] data, int timeoutMs)
        {
            _stream.Write(data, 0, data.Length, timeoutMs);
        }

        private void ReadLoop()
        {
            var buf = new byte[256];
            var events = new List<OpenPort2Event>();
            while (_run && (_stream != null))
            {
                int n;
                try
                {
                    n = _stream.Read(buf, 0, buf.Length, 50);
                }
                catch
                {
                    break;
                }

                if (n <= 0)
                {
                    continue;
                }

                events.Clear();
                _proto.Feed(buf, 0, n, events);
                lock (_gate)
                {
                    foreach (OpenPort2Event ev in events)
                    {
                        if (ev.Kind == OpenPort2EventKind.KLine)
                        {
                            foreach (byte value in ev.Bytes)
                            {
                                _kline.Enqueue(value);
                            }
                        }
                        else
                        {
                            _replies.Add(ev);
                        }
                    }

                    Monitor.PulseAll(_gate);
                }
            }

            PulseGate();
        }

        private void PulseGate()
        {
            lock (_gate)
            {
                Monitor.PulseAll(_gate);
            }
        }

        private bool WaitGate(int start, int timeoutMs)
        {
            int remain = timeoutMs - (Environment.TickCount - start);
            if ((remain <= 0) || !_run)
            {
                return false;
            }

            Monitor.Wait(_gate, remain);
            return true;
        }

        private static void Log(string message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                LogMessage?.Invoke(message, StatusMessageType.LOG);
            }
        }

    }
}

// vi: set sw=4 ts=8 expandtab:
