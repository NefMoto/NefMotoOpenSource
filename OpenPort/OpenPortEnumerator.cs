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
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Shared;

#pragma warning disable CA1416

namespace OpenPort
{
    /// <summary>
    /// Windows OpenPort 2.0 nodes: COM from usbser, Tactrix GUID, WinUSB, and storage CC4C.
    /// macOS and Linux come from the USB serial walk.
    /// </summary>
    public static class OpenPortEnumerator
    {
        public static readonly Guid TactrixInterface = new Guid("6d1781b7-c987-4f6c-8d4f-1efc098bea67");
        public static readonly Guid WinUsbInterface = new Guid("dee824ef-729b-4a0e-9c14-b7117d33a817");
        public static readonly Guid UsbDeviceInterface = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");

        public static IEnumerable<OpenPortNode> Enumerate(DisplayStatusMessageDelegate logMessage = null)
        {
            var devices = new List<OpenPortNode>();
            if (!OperatingSystem.IsWindows())
            {
                return devices;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                AddComPorts(devices, seen);
                AddInterface(devices, seen, TactrixInterface, false);
                AddInterface(devices, seen, WinUsbInterface, false);
                AddInterface(devices, seen, UsbDeviceInterface, false);
                AddStorage(devices, seen);
                CollapseBySerial(devices);
            }
            catch (Exception ex)
            {
                logMessage?.Invoke(
                    "EnumerateOpenPort: Exception: " + ex.GetType().Name + ": " + ex.Message,
                    StatusMessageType.LOG);
            }

            return devices;
        }

        private static void AddComPorts(List<OpenPortNode> devices, HashSet<string> seen)
        {
            using (var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Name FROM Win32_PnPEntity WHERE DeviceID LIKE '%VID[_]0403%'"))
            {
                foreach (ManagementObject device in searcher.Get())
                {
                    string deviceId = device["DeviceID"]?.ToString() ?? string.Empty;
                    if (!HasProduct(deviceId, "CC4D"))
                    {
                        continue;
                    }

                    string name = device["Name"]?.ToString() ?? string.Empty;
                    if (!TryComPort(name, out string portName) || !seen.Add(portName))
                    {
                        continue;
                    }

                    string serial = SerialFromPnp(deviceId);
                    devices.Add(new OpenPortNode(portName, name, serial, false));
                }
            }
        }

        private static void AddStorage(List<OpenPortNode> devices, HashSet<string> seen)
        {
            using (var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Name FROM Win32_PnPEntity WHERE DeviceID LIKE '%VID[_]0403%'"))
            {
                foreach (ManagementObject device in searcher.Get())
                {
                    string deviceId = device["DeviceID"]?.ToString() ?? string.Empty;
                    if (!HasProduct(deviceId, "CC4C"))
                    {
                        continue;
                    }

                    string key = "storage:" + deviceId;
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    string name = device["Name"]?.ToString() ?? "OpenPort 2.0";
                    devices.Add(new OpenPortNode(key, name + " (remove the microSD card)", SerialFromPnp(deviceId), true));
                }
            }
        }

        private static void AddInterface(List<OpenPortNode> devices, HashSet<string> seen, Guid guid, bool storage)
        {
            foreach (string path in InterfacePaths(guid))
            {
                if (!HasVendorProduct(path, "0403", "CC4D") && !HasVendorProduct(path, "0403", "CC4C"))
                {
                    continue;
                }

                bool card = HasVendorProduct(path, "0403", "CC4C") || storage;
                if (!seen.Add(path))
                {
                    continue;
                }

                if (HasComForSameCable(devices, path))
                {
                    continue;
                }

                string serial = SerialFromPath(path);
                devices.Add(new OpenPortNode(
                    path,
                    card ? "OpenPort 2.0 (remove the microSD card)" : "OpenPort 2.0",
                    serial,
                    card));
            }
        }

        private static void CollapseBySerial(List<OpenPortNode> devices)
        {
            var keep = new List<OpenPortNode>();
            var seenSerial = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (OpenPortNode open in devices)
            {
                if (string.IsNullOrEmpty(open.SerialNumber))
                {
                    keep.Add(open);
                    continue;
                }

                if (!seenSerial.Add(open.SerialNumber))
                {
                    continue;
                }

                OpenPortNode chosen = open;
                foreach (OpenPortNode other in devices)
                {
                    if (string.Equals(other.SerialNumber, open.SerialNumber, StringComparison.OrdinalIgnoreCase)
                        && Prefer(other, chosen))
                    {
                        chosen = other;
                    }
                }

                keep.Add(chosen);
            }

            devices.Clear();
            devices.AddRange(keep);
        }

        private static bool Prefer(OpenPortNode candidate, OpenPortNode current)
        {
            return Rank(candidate) < Rank(current);
        }

        private static int Rank(OpenPortNode info)
        {
            if (info.IsStorage)
            {
                return 3;
            }

            if (OpenPortStream.IsSerialPath(info.Path))
            {
                return 0;
            }

            if (info.Path.IndexOf("6d1781b7", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 1;
            }

            return 2;
        }

        private static bool HasComForSameCable(List<OpenPortNode> devices, string path)
        {
            string serial = SerialFromPath(path);
            if (string.IsNullOrEmpty(serial))
            {
                return false;
            }

            foreach (OpenPortNode open in devices)
            {
                if (OpenPortStream.IsSerialPath(open.Path)
                    && string.Equals(open.SerialNumber, serial, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool HasProduct(string deviceId, string pid)
        {
            return !string.IsNullOrEmpty(deviceId)
                && (deviceId.IndexOf("PID_" + pid, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static bool HasVendorProduct(string path, string vid, string pid)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            return (path.IndexOf("VID_" + vid, StringComparison.OrdinalIgnoreCase) >= 0)
                && (path.IndexOf("PID_" + pid, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool TryComPort(string deviceName, out string portName)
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
            return true;
        }

        private static string SerialFromPnp(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId))
            {
                return string.Empty;
            }

            string[] parts = deviceId.Split('\\');
            if (parts.Length < 3)
            {
                return string.Empty;
            }

            string serial = parts[2];
            int amp = serial.IndexOf('&');
            if (amp > 0)
            {
                serial = serial.Substring(0, amp);
            }

            return serial;
        }

        private static string SerialFromPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            int hash = path.LastIndexOf('#');
            if (hash < 0)
            {
                return SerialFromPnp(path.Replace('#', '\\'));
            }

            string[] parts = path.Split('#');
            if (parts.Length >= 3)
            {
                return parts[2];
            }

            return string.Empty;
        }

        private static List<string> InterfacePaths(Guid guid)
        {
            var paths = new List<string>();
            IntPtr set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1))
            {
                return paths;
            }

            try
            {
                var data = new SpDeviceInterfaceData();
                data.cbSize = Marshal.SizeOf<SpDeviceInterfaceData>();
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
                {
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out uint needed, IntPtr.Zero);
                    if (needed == 0)
                    {
                        continue;
                    }

                    IntPtr detail = Marshal.AllocHGlobal((int)needed);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, detail, needed, out _, IntPtr.Zero))
                        {
                            string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                            if (!string.IsNullOrEmpty(path))
                            {
                                paths.Add(path);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }

            return paths;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpDeviceInterfaceData
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwnd, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr deviceInfoSet,
            IntPtr deviceInfoData,
            ref Guid interfaceClassGuid,
            uint memberIndex,
            ref SpDeviceInterfaceData deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(
            IntPtr deviceInfoSet,
            ref SpDeviceInterfaceData deviceInterfaceData,
            IntPtr detail,
            uint detailSize,
            out uint required,
            IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
    }
}

#pragma warning restore CA1416

// vi: set sw=4 ts=8 expandtab:
