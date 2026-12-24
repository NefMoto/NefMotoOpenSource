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
using System.Diagnostics;
using System.IO;
using Communication;
using Xunit;

namespace NefMotoOpenSource.Tests;

public sealed class LinuxUsbSerialEnumeratorTests
{
    [Fact]
    public void SysfsTree_MapsFtdiAndCh340AndSkipsTtyS()
    {
        string root = Path.Combine(Path.GetTempPath(), "nm-sysfs-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteUsb(root, "1-1", "ttyUSB0", "0403", "FT232R USB UART\n", "A1\n", "6001");
            WriteUsb(root, "1-2", "ttyUSB1", "1a86", "USB Serial\n", "SER\n", "7523");
            WriteUsb(root, "1-3", "ttyACM0", "0403", "OpenPort 2.0\n", "OP1\n", "cc4d");
            WritePlain(root, "ttyS0");

            var byPath = new Dictionary<string, DeviceInfo>();
            foreach (UsbSerialPort port in LinuxUsbSerialEnumerator.Query(root))
            {
                DeviceInfo info = UsbSerialDeviceMapping.TryCreate(
                    port.VendorId, port.PortPath, port.ProductName, port.SerialNumber, port.ProductId);
                Assert.NotNull(info);
                byPath.Add(port.PortPath, info);
            }

            Assert.Equal(3, byPath.Count);

            SerialPortDeviceInfo ftdi = Assert.IsType<SerialPortDeviceInfo>(byPath["/dev/ttyUSB0"]);
            Assert.Equal(DeviceType.FTDI, ftdi.Type);
            Assert.Equal("FT232R USB UART", ftdi.Description);
            Assert.Equal("A1", ftdi.SerialNumber);

            SerialPortDeviceInfo ch340 = Assert.IsType<SerialPortDeviceInfo>(byPath["/dev/ttyUSB1"]);
            Assert.Equal(DeviceType.CH340, ch340.Type);
            Assert.Equal("USB Serial", ch340.Description);
            Assert.Equal("SER", ch340.SerialNumber);
            Assert.Equal("/dev/ttyUSB1_USB Serial", ch340.DeviceID);

            OpenPortDeviceInfo open = Assert.IsType<OpenPortDeviceInfo>(byPath["/dev/ttyACM0"]);
            Assert.Equal(DeviceType.OpenPort, open.Type);
            Assert.Equal("OpenPort 2.0", open.Description);
            Assert.Equal("OP1", open.SerialNumber);
        }
        finally
        {
            RemoveLink(Path.Combine(root, "class", "tty", "ttyUSB0", "device"));
            RemoveLink(Path.Combine(root, "class", "tty", "ttyUSB1", "device"));
            RemoveLink(Path.Combine(root, "class", "tty", "ttyACM0", "device"));
            RemoveLink(Path.Combine(root, "class", "tty", "ttyS0", "device"));
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void ClassSymlink_ResolvesRelativeDeviceLink()
    {
        string root = Path.Combine(Path.GetTempPath(), "nm-sysfs-" + Guid.NewGuid().ToString("N"));
        var links = new List<string>();
        try
        {
            if (!TryWriteClassSymlink(root, links))
            {
                return;
            }

            UsbSerialPort port = Assert.Single(LinuxUsbSerialEnumerator.Query(root));
            Assert.Equal("/dev/ttyUSB0", port.PortPath);
            Assert.Equal(0x0403, port.VendorId);
            Assert.Equal("K+DCAN", port.ProductName);
            Assert.Equal("A6000001", port.SerialNumber);
        }
        finally
        {
            foreach (string link in links)
            {
                RemoveLink(link);
            }

            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static bool TryWriteClassSymlink(string root, List<string> links)
    {
        try
        {
            WriteClassNode(root, links, "1-4", "ttyUSB0", "0403\n", "K+DCAN\n", "A6000001\n", Path.Combine("..", "..", "..", "ttyUSB0"), "6001\n");
            // A device link that points at itself must not drop the node above.
            WriteClassNode(root, links, "1-5", "ttyUSB1", "0403\n", "loop\n", "L\n", "device", "6001\n");
            return true;
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void WriteClassNode(string root, List<string> links, string usbName, string ttyName, string vendor, string product, string serial, string deviceTarget, string? productId = null)
    {
        string usb = Path.Combine(root, "devices", "usb", usbName);
        string ttyReal = Path.Combine(usb, usbName + ".1.0", ttyName, "tty", ttyName);
        Directory.CreateDirectory(ttyReal);
        WriteIds(usb, vendor, product, serial, productId);

        string classDir = Path.Combine(root, "class", "tty");
        Directory.CreateDirectory(classDir);
        string classLink = Path.Combine(classDir, ttyName);
        string deviceLink = Path.Combine(ttyReal, "device");
        links.Add(classLink);
        links.Add(deviceLink);
        Directory.CreateSymbolicLink(classLink, Path.GetRelativePath(classDir, ttyReal));
        Directory.CreateSymbolicLink(deviceLink, deviceTarget);
    }

    private static void WriteIds(string dir, string vendor, string product, string serial, string? productId = null)
    {
        File.WriteAllText(Path.Combine(dir, "idVendor"), vendor);
        File.WriteAllText(Path.Combine(dir, "product"), product);
        File.WriteAllText(Path.Combine(dir, "serial"), serial);
        if (!string.IsNullOrEmpty(productId))
        {
            File.WriteAllText(Path.Combine(dir, "idProduct"), productId);
        }
    }

    private static void WriteUsb(string root, string usbName, string ttyName, string vendor, string product, string serial, string? productId = null)
    {
        // Real sysfs uses "1-1:1.0". ':' is illegal in a Windows path, and the walk only needs a child of the USB device.
        string usb = Path.Combine(root, "devices", "usb", usbName);
        string iface = Path.Combine(usb, usbName + ".1.0");
        Directory.CreateDirectory(iface);
        WriteIds(usb, vendor, product, serial, productId);

        string tty = Path.Combine(root, "class", "tty", ttyName);
        Directory.CreateDirectory(tty);
        LinkDevice(Path.Combine(tty, "device"), Path.Combine("..", "..", "..", "devices", "usb", usbName, usbName + ".1.0"));
    }

    private static void LinkDevice(string linkPath, string relativeTarget)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, relativeTarget);
            return;
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
        }

        string directory = Path.GetDirectoryName(linkPath) ?? throw new IOException("No directory for " + linkPath);
        string absolute = Path.GetFullPath(Path.Combine(directory, relativeTarget));
        using Process process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c mklink /J \"" + linkPath + "\" \"" + absolute + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new IOException("Could not start cmd");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new IOException("Could not link " + linkPath);
        }
    }

    private static void RemoveLink(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path);
        }
    }

    private static void WritePlain(string root, string ttyName)
    {
        string plain = Path.Combine(root, "devices", "platform", "serial");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "idVendor"), "0403\n");
        string tty = Path.Combine(root, "class", "tty", ttyName);
        Directory.CreateDirectory(tty);
        LinkDevice(Path.Combine(tty, "device"), Path.Combine("..", "..", "..", "devices", "platform", "serial"));
    }
}

// vi: set sw=4 ts=8 expandtab:
