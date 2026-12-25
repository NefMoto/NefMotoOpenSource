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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using Shared;
#pragma warning disable CA1416 // Validate platform compatibility - This is Windows-only code

namespace Communication
{
    /// <summary>
    /// Base class for SerialPort-based communication devices (CH340, macOS FTDI VCP).
    /// Shares common logic for COM port I/O, DTR/RTS, and USB serial enumeration.
    /// </summary>
    public class SerialPortCommunicationDeviceBase : ICommunicationDevice
    {
        protected SerialPort _serialPort;
        protected DeviceInfo _deviceInfo;

        public SerialPortCommunicationDeviceBase()
        {
            _serialPort = null;
            _deviceInfo = null;
        }

        /// <summary>
        /// Cable type from the opened <see cref="SerialPortDeviceInfo"/>. FTDI until a device is open.
        /// </summary>
        public DeviceType Type
        {
            get { return _deviceInfo != null ? _deviceInfo.Type : DeviceType.FTDI; }
        }

        private const string DefaultDeviceName = "Unknown serial device";

        /// <summary>
        /// Opens <see cref="SerialPortDeviceInfo"/> ports. Returns false for D2XX device info.
        /// </summary>
        protected bool TryGetPortName(DeviceInfo deviceInfo, out string portName)
        {
            portName = null;
            if (deviceInfo is SerialPortDeviceInfo serial)
            {
                portName = serial.PortName;
                return true;
            }

            return false;
        }

        private bool CheckIsOpen()
        {
            return _serialPort != null && _serialPort.IsOpen;
        }

        public bool IsOpen => CheckIsOpen();

        public string DeviceName => _deviceInfo?.Description ?? DefaultDeviceName;

        public string SerialNumber => _deviceInfo?.SerialNumber ?? string.Empty;

        public bool Open(DeviceInfo deviceInfo)
        {
            if (deviceInfo == null || !TryGetPortName(deviceInfo, out string portName))
            {
                return false;
            }

            _deviceInfo = deviceInfo;

            try
            {
                if (_serialPort != null && _serialPort.IsOpen)
                {
                    _serialPort.Close();
                }

                _serialPort = new SerialPort(portName);
                _serialPort.Open();

                if (Reset() && Purge(PurgeType.RX | PurgeType.TX))
                {
                    return true;
                }

                _serialPort.Close();
                _serialPort = null;
                return false;
            }
            catch
            {
                if (_serialPort != null)
                {
                    try { _serialPort.Close(); }
                    catch { }
                    _serialPort = null;
                }
                return false;
            }
        }

        public void Close()
        {
            if (_serialPort != null && _serialPort.IsOpen)
            {
                try { _serialPort.Close(); }
                catch { }
            }
            _serialPort = null;
            _deviceInfo = null;
        }

        public bool Reset()
        {
            if (!CheckIsOpen()) return false;
            try
            {
                _serialPort.DiscardInBuffer();
                _serialPort.DiscardOutBuffer();
                return true;
            }
            catch { return false; }
        }

        public bool Purge(PurgeType purgeType)
        {
            if (!CheckIsOpen()) return false;
            try
            {
                if ((purgeType & PurgeType.RX) != 0) _serialPort.DiscardInBuffer();
                if ((purgeType & PurgeType.TX) != 0) _serialPort.DiscardOutBuffer();
                return true;
            }
            catch { return false; }
        }

        public bool SetBaudRate(uint baudRate)
        {
            if (!CheckIsOpen()) return false;
            try { _serialPort.BaudRate = (int)baudRate; return true; }
            catch { return false; }
        }

        public bool SetDataCharacteristics(DataBits dataBits, StopBits stopBits, Parity parity)
        {
            if (!CheckIsOpen()) return false;
            try
            {
                _serialPort.DataBits = (int)dataBits;
                _serialPort.StopBits = stopBits == StopBits.Bits1 ? System.IO.Ports.StopBits.One : System.IO.Ports.StopBits.Two;
                _serialPort.Parity = parity switch
                {
                    Parity.None => System.IO.Ports.Parity.None,
                    Parity.Odd => System.IO.Ports.Parity.Odd,
                    Parity.Even => System.IO.Ports.Parity.Even,
                    Parity.Mark => System.IO.Ports.Parity.Mark,
                    Parity.Space => System.IO.Ports.Parity.Space,
                    _ => System.IO.Ports.Parity.None
                };
                return true;
            }
            catch { return false; }
        }

        public bool SetFlowControl(FlowControl flowControl)
        {
            if (!CheckIsOpen()) return false;
            try
            {
                _serialPort.Handshake = flowControl switch
                {
                    FlowControl.None => System.IO.Ports.Handshake.None,
                    FlowControl.RtsCts => System.IO.Ports.Handshake.RequestToSend,
                    FlowControl.DtrDsr => System.IO.Ports.Handshake.RequestToSendXOnXOff,
                    FlowControl.XonXoff => System.IO.Ports.Handshake.XOnXOff,
                    _ => System.IO.Ports.Handshake.None
                };
                return true;
            }
            catch { return false; }
        }

        public bool SetTimeouts(uint readTimeoutMs, uint writeTimeoutMs)
        {
            if (!CheckIsOpen()) return false;
            try
            {
                _serialPort.ReadTimeout = (int)readTimeoutMs;
                _serialPort.WriteTimeout = (int)writeTimeoutMs;
                return true;
            }
            catch { return false; }
        }

        public bool SetLatency(byte latencyMs) => true;

        public bool SetDTR(bool state)
        {
            if (!CheckIsOpen()) return false;
            try { _serialPort.DtrEnable = state; return true; }
            catch { return false; }
        }

        public bool SetRTS(bool state)
        {
            if (!CheckIsOpen()) return false;
            try { _serialPort.RtsEnable = state; return true; }
            catch { return false; }
        }

        public bool SetBreak(bool state)
        {
            if (!CheckIsOpen()) return false;
            // System.IO.Ports on Unix pulses tcsendbreak. Hold the line with TIOCSBRK instead.
            if (UsePosixSerial())
            {
                return PosixSerialPort.TrySetBreak(_serialPort, state);
            }

            try { _serialPort.BreakState = state; return true; }
            catch { return false; }
        }

        public bool SetBitMode(byte pinMask, BitMode mode) => false;

        public bool GetBitMode(out byte pinState)
        {
            pinState = 0;
            return false;
        }

        public bool Read(byte[] buffer, uint bytesToRead, ref uint bytesRead, uint timeoutMs)
        {
            bytesRead = 0;
            if (!CheckIsOpen() || buffer == null || buffer.Length < bytesToRead) return false;
            try
            {
                int orig = _serialPort.ReadTimeout;
                _serialPort.ReadTimeout = (int)timeoutMs;
                try
                {
                    int n = _serialPort.Read(buffer, 0, (int)bytesToRead);
                    bytesRead = (uint)n;
                    return true;
                }
                catch (TimeoutException)
                {
                    bytesRead = 0;
                    return true;
                }
                finally { _serialPort.ReadTimeout = orig; }
            }
            catch { return false; }
        }

        public bool Write(byte[] buffer, int bufferLength, ref uint bytesWritten, uint timeoutMs)
        {
            bytesWritten = 0;
            if (!CheckIsOpen() || buffer == null || bufferLength <= 0) return false;
            try
            {
                int orig = _serialPort.WriteTimeout;
                _serialPort.WriteTimeout = (int)timeoutMs;
                try
                {
                    _serialPort.Write(buffer, 0, bufferLength);
                    bytesWritten = (uint)bufferLength;
                    return true;
                }
                finally { _serialPort.WriteTimeout = orig; }
            }
            catch { return false; }
        }

        public bool GetRxBytesAvailable(ref uint bytesAvailable, uint maxAttempts)
        {
            bytesAvailable = 0;
            if (!CheckIsOpen()) return false;
            try { bytesAvailable = (uint)_serialPort.BytesToRead; return true; }
            catch { return false; }
        }

        public bool GetTxBytesWaiting(ref uint bytesWaiting)
        {
            bytesWaiting = 0;
            if (!CheckIsOpen()) return false;
            try { bytesWaiting = (uint)_serialPort.BytesToWrite; return true; }
            catch { return false; }
        }

        public bool WaitForTransmitDrain(uint timeoutMs)
        {
            if (!CheckIsOpen()) return false;
            if (UsePosixSerial())
            {
                return PosixSerialPort.TryDrain(_serialPort, timeoutMs);
            }

            return Win32SerialTransmitDrain.TryWaitForTxEmpty(_serialPort, timeoutMs);
        }

        bool IsCh340 { get { return Type == DeviceType.CH340; } }

        public bool ConsumesTransmitEcho { get { return true; } }
        public bool NeedsDumbModeEcho { get { return true; } }
        public bool RxQueueNeedsPendingRead { get { return IsCh340; } }
        public int MaxTxBytesBeforeEchoDrain { get { return IsCh340 ? 16 : 0; } }
        public bool HostAppliesP4InterByteDelay { get { return true; } }
        public bool FirmwareOwnsSlowInitHandshake { get { return false; } }
        public bool FirmwareOwnsFastInit { get { return false; } }

        public bool PrepareKlineWake()
        {
            if (!IsCh340)
            {
                return true;
            }

            return Ch340CommunicationDevice.ApplyKklDtrPulse(this)
                && Ch340CommunicationDevice.RestoreKwp2000ControlLines(this);
        }

        public bool PrepareBootmodeLines()
        {
            if (IsCh340)
            {
                return Ch340CommunicationDevice.ApplyKklDtrPulse(this);
            }

            return SetDTR(true) && SetRTS(false);
        }

        public bool EnableTransmitEcho() { return true; }

        public bool FirmwareSlowInit(byte address, out byte keyByte1, out byte keyByte2)
        {
            keyByte1 = 0;
            keyByte2 = 0;
            return false;
        }

        public bool TrySlowInitAddressFallback(byte connectAddress, DataBits dataBits, Parity parity, uint restoreBaud, bool consumeEcho, out uint precedingBytesToIgnore)
        {
            precedingBytesToIgnore = 0;
            if (!IsCh340 || !CheckIsOpen())
            {
                return false;
            }

            uint[] baudCandidates = { 5, 50, 46, 75, 110 };
            Log("Sending slow init address byte (CH340 low-baud UART)");

            foreach (uint baud in baudCandidates)
            {
                bool success = SetDataCharacteristics(dataBits, StopBits.Bits1, parity) && SetBaudRate(baud);
                if (!success)
                {
                    continue;
                }

                uint numFrameBits = (dataBits == DataBits.Bits7) ? 9u : 10u;
                if (parity != Parity.None)
                {
                    numFrameBits++;
                }

                uint frameTimeMs = (uint)((numFrameBits * 1000UL) / baud) + 50;
                uint writeTimeoutMs = frameTimeMs * 2;
                success = SetTimeouts(1, writeTimeoutMs) && Purge(PurgeType.RX | PurgeType.TX);
                if (!success)
                {
                    continue;
                }

                byte[] address = { connectAddress };
                uint numBytesWritten = 0;
                success = Write(address, address.Length, ref numBytesWritten, writeTimeoutMs) && (numBytesWritten == address.Length);
                if (!success)
                {
                    continue;
                }

                Stopwatch watch = Stopwatch.StartNew();
                if (!WaitForTransmitDrain(writeTimeoutMs))
                {
                    continue;
                }

                long remainingMs = frameTimeMs - watch.ElapsedMilliseconds;
                if (remainingMs > 16)
                {
                    Thread.Sleep((int)(remainingMs - 16));
                }

                while (watch.ElapsedMilliseconds < frameTimeMs)
                {
                }

                success = WaitForTransmitDrain(500) && SetBaudRate(restoreBaud)
                    && SetDataCharacteristics(DataBits.Bits8, StopBits.Bits1, Parity.None);
                if (success)
                {
                    if (consumeEcho)
                    {
                        precedingBytesToIgnore = 1;
                    }

                    Log("CH340 slow init address sent at " + baud + " baud.");
                    return true;
                }
            }

            Log("Failed to send CH340 slow init address (no acceptable baud rate).");
            return false;
        }

        public bool FastInitRequest(byte[] request, out byte[] response)
        {
            response = Array.Empty<byte>();
            return false;
        }

        public bool FastInitPulse() { return false; }

        public void InjectRx(byte[] data) { }

        static void Log(string message)
        {
            DeviceManager.LogMessage?.Invoke(message, StatusMessageType.LOG);
        }

        private static bool UsePosixSerial()
        {
            return OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();
        }

        /// <summary>
        /// macOS and Linux: one USB serial walk, then <see cref="UsbSerialDeviceMapping.TryCreate"/> per node.
        /// Does not open the serial node.
        /// </summary>
        internal static IEnumerable<DeviceInfo> EnumerateUsbSerial(DisplayStatusMessageDelegate logMessage = null)
        {
            var devices = new List<DeviceInfo>();
            try
            {
                foreach (UsbSerialPort port in QueryUsbSerialPorts())
                {
                    DeviceInfo info = UsbSerialDeviceMapping.TryCreate(
                        port.VendorId, port.PortPath, port.ProductName, port.SerialNumber, port.ProductId);
                    if (info == null)
                    {
                        continue;
                    }

                    devices.Add(info);
                }
            }
            catch (Exception ex)
            {
                logMessage?.Invoke(
                    "EnumerateUsbSerial: Exception: " + ex.GetType().Name + ": " + ex.Message,
                    StatusMessageType.LOG);
            }

            return devices;
        }

        private static IEnumerable<UsbSerialPort> QueryUsbSerialPorts()
        {
            if (OperatingSystem.IsLinux())
            {
                return LinuxUsbSerialEnumerator.Query();
            }

            return MacUsbSerialEnumerator.Query();
        }

        /// <summary>
        /// Windows: one WMI query for the VID so phantom/BT COM ports are not scanned per-port.
        /// </summary>
        internal static IEnumerable<DeviceInfo> EnumerateByVid(
            string vid,
            string logPrefix,
            Func<string, string, string, DeviceInfo> createDeviceInfo,
            DisplayStatusMessageDelegate logMessage = null)
        {
            var devices = new List<DeviceInfo>();

            try
            {
                foreach (ComPortVidMatch candidate in QueryPnPEntitiesByVid(vid))
                {
                    DeviceInfo info = createDeviceInfo(candidate.PortName, candidate.Description, candidate.SerialNumber);
                    if (info == null)
                    {
                        continue;
                    }

                    devices.Add(info);
                }
            }
            catch (Exception ex)
            {
                logMessage?.Invoke(
                    $"{logPrefix}: Exception: {ex.GetType().Name}: {ex.Message}",
                    StatusMessageType.LOG);
            }

            return devices;
        }

        private readonly struct ComPortVidMatch
        {
            public ComPortVidMatch(string portName, string description, string serialNumber)
            {
                PortName = portName;
                Description = description;
                SerialNumber = serialNumber;
            }

            public string PortName { get; }
            public string Description { get; }
            public string SerialNumber { get; }
        }

        private static IEnumerable<ComPortVidMatch> QueryPnPEntitiesByVid(string vid)
        {
            var matches = new List<ComPortVidMatch>();
            // WQL LIKE treats '_' as single-char wildcard; escape so VID_1A86 matches literally.
            string vidLikePattern = $"%VID[_]{vid}%";

            using (var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Name FROM Win32_PnPEntity WHERE DeviceID LIKE '" + vidLikePattern + "'"))
            {
                foreach (ManagementObject device in searcher.Get())
                {
                    string deviceId = device["DeviceID"]?.ToString() ?? string.Empty;
                    string name = device["Name"]?.ToString() ?? string.Empty;

                    if (!TryExtractComPortName(name, out string portName))
                    {
                        continue;
                    }

                    string serialNumber = null;
                    try
                    {
                        serialNumber = device["SerialNumber"]?.ToString();
                    }
                    catch (ManagementException)
                    {
                        serialNumber = null;
                    }

                    if (string.IsNullOrEmpty(serialNumber))
                    {
                        serialNumber = ExtractSerialNumberFromPnpId(deviceId);
                    }

                    matches.Add(new ComPortVidMatch(portName, name, serialNumber ?? string.Empty));
                }
            }

            return matches;
        }

        private static bool TryExtractComPortName(string deviceName, out string portName)
        {
            portName = null;
            if (string.IsNullOrEmpty(deviceName))
            {
                return false;
            }

            Match match = Regex.Match(deviceName, @"\((COM\d+)\)\s*$", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return false;
            }

            portName = match.Groups[1].Value;
            return !string.IsNullOrEmpty(portName);
        }

        protected static string ExtractSerialNumberFromPnpId(string pnpDeviceID)
        {
            if (string.IsNullOrEmpty(pnpDeviceID)) return string.Empty;
            try
            {
                string[] parts = pnpDeviceID.Split('\\');
                if (parts.Length >= 3)
                {
                    string serialPart = parts[2];
                    int i = serialPart.IndexOf('&');
                    if (i > 0) serialPart = serialPart.Substring(0, i);
                    return serialPart;
                }
            }
            catch { }
            return string.Empty;
        }
    }
}
#pragma warning restore CA1416 // Validate platform compatibility

// vi: set sw=4 ts=8 expandtab:
