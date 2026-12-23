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
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OpenPort
{
    internal interface IOpenPortStream : IDisposable
    {
        bool IsOpen { get; }
        int Read(byte[] buffer, int offset, int count, int timeoutMs);
        void Write(byte[] buffer, int offset, int count, int timeoutMs);
        void Purge();
    }

    public static class OpenPortStream
    {
        internal static IOpenPortStream Open(string path, bool storage, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                error = "No OpenPort device.";
                return null;
            }

            if (storage)
            {
                error = "OpenPort enumerated as storage. Remove the microSD card.";
                return null;
            }

            try
            {
                if (IsSerialPath(path))
                {
                    return OpenPortSerialStream.Open(path);
                }

                if (OperatingSystem.IsWindows())
                {
                    return OpenPortWindowsStream.Open(path);
                }

                error = "OpenPort path is not a serial node: " + path;
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                error = PermissionMessage(path);
                return null;
            }
            catch (Exception ex)
            {
                error = "Could not open " + path + ": " + ex.Message;
                if (IsPermission(ex))
                {
                    error = PermissionMessage(path);
                }

                return null;
            }
        }

        public static bool IsSerialPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            if (path.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return path.StartsWith("/dev/", StringComparison.Ordinal);
        }

        public static string PermissionMessage(string path)
        {
            if (OperatingSystem.IsLinux())
            {
                return "Cannot open " + path + ". Add this user to the dialout group, or install a udev rule for 0403:cc4d.";
            }

            if (OperatingSystem.IsMacOS())
            {
                return "Cannot open " + path + ".";
            }

            return "Cannot open " + path + ".";
        }

        private static bool IsPermission(Exception ex)
        {
            if (ex is IOException io)
            {
                string text = io.Message ?? string.Empty;
                return (text.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0)
                    || (text.IndexOf("permission", StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return false;
        }
    }

    internal sealed class OpenPortSerialStream : IOpenPortStream
    {
        private readonly SerialPort _port;

        private OpenPortSerialStream(SerialPort port)
        {
            _port = port;
        }

        public bool IsOpen
        {
            get { return (_port != null) && _port.IsOpen; }
        }

        public static OpenPortSerialStream Open(string path)
        {
            var port = new SerialPort(path);
            port.BaudRate = 115200;
            port.ReadTimeout = 50;
            port.WriteTimeout = 1000;
            port.DtrEnable = true;
            port.RtsEnable = true;
            port.Open();
            return new OpenPortSerialStream(port);
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            int orig = _port.ReadTimeout;
            _port.ReadTimeout = Math.Max(1, timeoutMs);
            try
            {
                return _port.Read(buffer, offset, count);
            }
            catch (TimeoutException)
            {
                return 0;
            }
            finally
            {
                _port.ReadTimeout = orig;
            }
        }

        public void Write(byte[] buffer, int offset, int count, int timeoutMs)
        {
            int orig = _port.WriteTimeout;
            _port.WriteTimeout = Math.Max(1, timeoutMs);
            try
            {
                _port.Write(buffer, offset, count);
            }
            finally
            {
                _port.WriteTimeout = orig;
            }
        }

        public void Purge()
        {
            _port.DiscardInBuffer();
            _port.DiscardOutBuffer();
        }

        public void Dispose()
        {
            try
            {
                if (_port.IsOpen)
                {
                    _port.Close();
                }
            }
            catch
            {
            }

            _port.Dispose();
        }
    }

    internal sealed class OpenPortWindowsStream : IOpenPortStream
    {
        private readonly SafeFileHandle _file;
        private readonly IntPtr _winUsb;
        private readonly IntPtr _dataUsb;
        private readonly byte _inPipe;
        private readonly byte _outPipe;
        private readonly bool _winUsbMode;

        private OpenPortWindowsStream(SafeFileHandle file, IntPtr winUsb, IntPtr dataUsb, byte inPipe, byte outPipe)
        {
            _file = file;
            _winUsb = winUsb;
            _dataUsb = dataUsb;
            _inPipe = inPipe;
            _outPipe = outPipe;
            _winUsbMode = winUsb != IntPtr.Zero;
        }

        public bool IsOpen
        {
            get { return (_file != null) && !_file.IsInvalid && !_file.IsClosed; }
        }

        public static OpenPortWindowsStream Open(string path)
        {
            SafeFileHandle file = CreateFile(
                path,
                0xC0000000,
                0,
                IntPtr.Zero,
                3,
                0x40000000,
                IntPtr.Zero);
            if (file.IsInvalid)
            {
                throw new IOException("CreateFile failed for " + path + " (" + Marshal.GetLastWin32Error() + ").");
            }

            if (WinUsb_Initialize(file, out IntPtr winUsb))
            {
                IntPtr data = winUsb;
                if (!FindBulkPipes(data, out byte inPipe, out byte outPipe))
                {
                    for (byte i = 0; i < 4; i++)
                    {
                        if (!WinUsb_GetAssociatedInterface(winUsb, i, out IntPtr assoc))
                        {
                            break;
                        }

                        if (FindBulkPipes(assoc, out inPipe, out outPipe))
                        {
                            data = assoc;
                            break;
                        }

                        WinUsb_Free(assoc);
                    }
                }

                if ((inPipe == 0) || (outPipe == 0))
                {
                    WinUsb_Free(winUsb);
                    file.Dispose();
                    throw new IOException("WinUSB bulk pipes were not found.");
                }

                SetControlLineState(winUsb);
                uint timeout = 50;
                WinUsb_SetPipePolicy(data, inPipe, 3, 4, ref timeout);
                timeout = 1000;
                WinUsb_SetPipePolicy(data, outPipe, 3, 4, ref timeout);
                return new OpenPortWindowsStream(file, winUsb, data, inPipe, outPipe);
            }

            return new OpenPortWindowsStream(file, IntPtr.Zero, IntPtr.Zero, 0, 0);
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (_winUsbMode)
            {
                uint timeout = (uint)Math.Max(1, timeoutMs);
                WinUsb_SetPipePolicy(_dataUsb, _inPipe, 3, 4, ref timeout);
                var slice = buffer;
                if (offset != 0)
                {
                    slice = new byte[count];
                }

                if (!WinUsb_ReadPipe(_dataUsb, _inPipe, slice, (uint)count, out uint read, IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    if ((err == 121) || (err == 997))
                    {
                        return 0;
                    }

                    throw new IOException("WinUSB read failed (" + err + ").");
                }

                if ((offset != 0) && (read > 0))
                {
                    Buffer.BlockCopy(slice, 0, buffer, offset, (int)read);
                }

                return (int)read;
            }

            return ReadFileOverlapped(buffer, offset, count, timeoutMs);
        }

        public void Write(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (_winUsbMode)
            {
                uint timeout = (uint)Math.Max(1, timeoutMs);
                WinUsb_SetPipePolicy(_dataUsb, _outPipe, 3, 4, ref timeout);
                byte[] slice = buffer;
                if (offset != 0)
                {
                    slice = new byte[count];
                    Buffer.BlockCopy(buffer, offset, slice, 0, count);
                }

                if (!WinUsb_WritePipe(_dataUsb, _outPipe, slice, (uint)count, out uint written, IntPtr.Zero) || (written != (uint)count))
                {
                    throw new IOException("WinUSB write failed (" + Marshal.GetLastWin32Error() + ").");
                }

                return;
            }

            WriteFileOverlapped(buffer, offset, count, timeoutMs);
        }

        public void Purge()
        {
            if (_winUsbMode)
            {
                WinUsb_AbortPipe(_dataUsb, _inPipe);
                WinUsb_FlushPipe(_dataUsb, _inPipe);
                WinUsb_AbortPipe(_dataUsb, _outPipe);
            }
        }

        public void Dispose()
        {
            if (_winUsbMode)
            {
                if ((_dataUsb != IntPtr.Zero) && (_dataUsb != _winUsb))
                {
                    WinUsb_Free(_dataUsb);
                }

                if (_winUsb != IntPtr.Zero)
                {
                    WinUsb_Free(_winUsb);
                }
            }

            _file?.Dispose();
        }

        private int ReadFileOverlapped(byte[] buffer, int offset, int count, int timeoutMs)
        {
            IntPtr ev = CreateEvent(IntPtr.Zero, true, false, null);
            try
            {
                var ov = new NativeOverlapped { EventHandle = ev };
                IntPtr ovPtr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
                try
                {
                    Marshal.StructureToPtr(ov, ovPtr, false);
                    byte[] slice = offset == 0 ? buffer : new byte[count];
                    GCHandle pin = GCHandle.Alloc(slice, GCHandleType.Pinned);
                    try
                    {
                        bool ok = ReadFile(_file, slice, (uint)count, out uint read, ovPtr);
                        if (!ok)
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err != 997)
                            {
                                return 0;
                            }

                            uint wait = WaitForSingleObject(ev, (uint)Math.Max(1, timeoutMs));
                            if (wait != 0)
                            {
                                CancelIo(_file);
                                GetOverlappedResult(_file, ovPtr, out read, true);
                                return 0;
                            }

                            if (!GetOverlappedResult(_file, ovPtr, out read, false))
                            {
                                return 0;
                            }
                        }

                        if ((offset != 0) && (read > 0))
                        {
                            Buffer.BlockCopy(slice, 0, buffer, offset, (int)read);
                        }

                        return (int)read;
                    }
                    finally
                    {
                        pin.Free();
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ovPtr);
                }
            }
            finally
            {
                CloseHandle(ev);
            }
        }

        private void WriteFileOverlapped(byte[] buffer, int offset, int count, int timeoutMs)
        {
            IntPtr ev = CreateEvent(IntPtr.Zero, true, false, null);
            try
            {
                var ov = new NativeOverlapped { EventHandle = ev };
                IntPtr ovPtr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
                try
                {
                    Marshal.StructureToPtr(ov, ovPtr, false);
                    byte[] slice = buffer;
                    if (offset != 0)
                    {
                        slice = new byte[count];
                        Buffer.BlockCopy(buffer, offset, slice, 0, count);
                    }

                    GCHandle pin = GCHandle.Alloc(slice, GCHandleType.Pinned);
                    try
                    {
                        bool ok = WriteFile(_file, slice, (uint)count, out uint written, ovPtr);
                        if (!ok)
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err != 997)
                            {
                                throw new IOException("WriteFile failed (" + err + ").");
                            }

                            uint wait = WaitForSingleObject(ev, (uint)Math.Max(1, timeoutMs));
                            if (wait != 0)
                            {
                                CancelIo(_file);
                                GetOverlappedResult(_file, ovPtr, out written, true);
                                throw new IOException("WriteFile timed out.");
                            }

                            if (!GetOverlappedResult(_file, ovPtr, out written, false) || (written != (uint)count))
                            {
                                throw new IOException("WriteFile did not finish.");
                            }
                        }
                    }
                    finally
                    {
                        pin.Free();
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ovPtr);
                }
            }
            finally
            {
                CloseHandle(ev);
            }
        }

        private static bool FindBulkPipes(IntPtr usb, out byte inPipe, out byte outPipe)
        {
            inPipe = 0;
            outPipe = 0;
            if (!WinUsb_QueryInterfaceSettings(usb, 0, out UsbInterfaceDescriptor desc))
            {
                return false;
            }

            for (byte i = 0; i < desc.bNumEndpoints; i++)
            {
                if (!WinUsb_QueryPipe(usb, 0, i, out WinUsbPipeInformation pipe) || (pipe.PipeType != 2))
                {
                    continue;
                }

                if ((pipe.PipeId & 0x80) != 0)
                {
                    if (inPipe == 0)
                    {
                        inPipe = pipe.PipeId;
                    }
                }
                else if (outPipe == 0)
                {
                    outPipe = pipe.PipeId;
                }
            }

            return (inPipe != 0) && (outPipe != 0);
        }

        private static void SetControlLineState(IntPtr winUsb)
        {
            var setup = new WinUsbSetupPacket
            {
                RequestType = 0x21,
                Request = 0x22,
                Value = 0x0003,
                Index = 0,
                Length = 0
            };
            WinUsb_ControlTransfer(winUsb, setup, null, 0, out _, IntPtr.Zero);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeOverlapped
        {
            public IntPtr InternalLow;
            public IntPtr InternalHigh;
            public int OffsetLow;
            public int OffsetHigh;
            public IntPtr EventHandle;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct UsbInterfaceDescriptor
        {
            public byte bLength;
            public byte bDescriptorType;
            public byte bInterfaceNumber;
            public byte bAlternateSetting;
            public byte bNumEndpoints;
            public byte bInterfaceClass;
            public byte bInterfaceSubClass;
            public byte bInterfaceProtocol;
            public byte iInterface;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinUsbPipeInformation
        {
            public int PipeType;
            public byte PipeId;
            public ushort MaximumPacketSize;
            public byte Interval;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinUsbSetupPacket
        {
            public byte RequestType;
            public byte Request;
            public ushort Value;
            public ushort Index;
            public ushort Length;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string name,
            uint access,
            uint share,
            IntPtr security,
            uint disposition,
            uint flags,
            IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle handle, byte[] buffer, uint count, out uint read, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle handle, byte[] buffer, uint count, out uint written, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetOverlappedResult(SafeFileHandle handle, IntPtr overlapped, out uint transferred, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIo(SafeFileHandle handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateEvent(IntPtr security, bool manual, bool initial, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_Initialize(SafeFileHandle device, out IntPtr handle);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_Free(IntPtr handle);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_GetAssociatedInterface(IntPtr handle, byte index, out IntPtr associated);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_QueryInterfaceSettings(IntPtr handle, byte alt, out UsbInterfaceDescriptor desc);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_QueryPipe(IntPtr handle, byte alt, byte index, out WinUsbPipeInformation pipe);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_ReadPipe(IntPtr handle, byte pipe, byte[] buffer, uint count, out uint read, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_WritePipe(IntPtr handle, byte pipe, byte[] buffer, uint count, out uint written, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_SetPipePolicy(IntPtr handle, byte pipe, uint policy, uint length, ref uint value);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_AbortPipe(IntPtr handle, byte pipe);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_FlushPipe(IntPtr handle, byte pipe);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_ControlTransfer(IntPtr handle, WinUsbSetupPacket setup, byte[] buffer, uint length, out uint transferred, IntPtr overlapped);
    }
}

// vi: set sw=4 ts=8 expandtab:
