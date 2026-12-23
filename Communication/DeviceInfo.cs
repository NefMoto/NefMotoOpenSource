/*
Nefarious Motorsports ME7 ECU Flasher
Copyright (C) 2017  Nefarious Motorsports Inc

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

namespace Communication
{
    /// <summary>
    /// Base class for device information used to identify and open communication devices
    /// </summary>
    public abstract class DeviceInfo
    {
        /// <summary>
        /// Gets the device description/name
        /// </summary>
        public abstract string Description { get; }

        /// <summary>
        /// Gets the device serial number
        /// </summary>
        public abstract string SerialNumber { get; }

        /// <summary>
        /// Gets a unique device identifier
        /// </summary>
        public abstract string DeviceID { get; }

        /// <summary>
        /// Gets the device type
        /// </summary>
        public abstract DeviceType Type { get; }

        /// <summary>
        /// Gets a user-friendly display name for the device
        /// </summary>
        public virtual string DisplayName
        {
            get
            {
                return $"{Type}: {Description}";
            }
        }

        /// <summary>
        /// Gets the device description (for UI binding compatibility)
        /// </summary>
        public virtual string DescriptionProp
        {
            get { return Description; }
        }

        /// <summary>
        /// Gets the device ID (for UI binding compatibility)
        /// Base implementation returns DeviceID as string, but derived classes may override to return numeric ID
        /// </summary>
        public virtual object IDProp
        {
            get { return DeviceID; }
        }
    }

    /// <summary>
    /// Device information for FTDI devices
    /// </summary>
    public class FtdiDeviceInfo : DeviceInfo
    {
        private readonly FTD2XX_NET.FTDI.FT_DEVICE_INFO_NODE _ftdiNode;
        private readonly uint _chipID;

        public FtdiDeviceInfo(FTD2XX_NET.FTDI.FT_DEVICE_INFO_NODE ftdiNode, uint chipID = 0)
        {
            _ftdiNode = ftdiNode ?? throw new ArgumentNullException(nameof(ftdiNode));
            _chipID = chipID;
        }

        public override string Description
        {
            get { return _ftdiNode.Description ?? "Unknown FTDI Device"; }
        }

        public override string SerialNumber
        {
            get { return _ftdiNode.SerialNumber ?? string.Empty; }
        }

        public override string DeviceID
        {
            get { return _ftdiNode.ID.ToString("X8"); }
        }

        public override DeviceType Type
        {
            get { return DeviceType.FTDI; }
        }

        /// <summary>
        /// Gets the FTDI location ID (used for opening the device)
        /// </summary>
        public uint LocId
        {
            get { return _ftdiNode.LocId; }
        }

        /// <summary>
        /// Gets the FTDI chip ID (if available)
        /// </summary>
        public uint ChipID
        {
            get { return _chipID; }
        }

        /// <summary>
        /// Gets the underlying FTDI device info node
        /// </summary>
        public FTD2XX_NET.FTDI.FT_DEVICE_INFO_NODE FtdiNode
        {
            get { return _ftdiNode; }
        }

        /// <summary>
        /// Gets the device ID as uint (for UI binding compatibility)
        /// </summary>
        public override object IDProp
        {
            get { return _ftdiNode.ID; }
        }

        public override bool Equals(object obj)
        {
            if (obj is FtdiDeviceInfo other)
            {
                return _ftdiNode.LocId == other._ftdiNode.LocId;
            }
            return false;
        }

        public override int GetHashCode()
        {
            return _ftdiNode.LocId.GetHashCode();
        }
    }

    /// <summary>
    /// USB serial cable opened by port name (Windows COM port or macOS /dev/cu.*).
    /// FTDI keeps DeviceType.FTDI so KWP uses the break path rather than the CH340 workarounds.
    /// CH340 device id stays port plus description, which is what Windows enumeration used.
    /// </summary>
    public class SerialPortDeviceInfo : DeviceInfo
    {
        private readonly DeviceType _type;
        private readonly string _portName;
        private readonly string _description;
        private readonly string _serialNumber;
        private readonly string _deviceID;

        public SerialPortDeviceInfo(DeviceType type, string portName, string description = null, string serialNumber = null)
        {
            _type = type;
            _portName = portName ?? throw new ArgumentNullException(nameof(portName));
            _description = description ?? (type + " Device (" + portName + ")");
            _serialNumber = serialNumber ?? string.Empty;
            _deviceID = type == DeviceType.CH340 ? _portName + "_" + _description : _portName;
        }

        public override string Description
        {
            get { return _description; }
        }

        public override string SerialNumber
        {
            get { return _serialNumber; }
        }

        public override string DeviceID
        {
            get { return _deviceID; }
        }

        public override DeviceType Type
        {
            get { return _type; }
        }

        /// <summary>
        /// COM port name or callout path used to open the cable.
        /// </summary>
        public string PortName
        {
            get { return _portName; }
        }

        public override bool Equals(object obj)
        {
            if (obj is SerialPortDeviceInfo other)
            {
                return _type == other._type && _portName == other._portName;
            }
            return false;
        }

        public override int GetHashCode()
        {
            return _type.GetHashCode() ^ _portName.GetHashCode();
        }
    }

    /// <summary>
    /// Tactrix OpenPort 2.0. Path is a COM name, a CDC node, or a Windows device interface path.
    /// </summary>
    public class OpenPortDeviceInfo : DeviceInfo
    {
        private readonly string _path;
        private readonly string _description;
        private readonly string _serialNumber;
        private readonly bool _storage;

        public OpenPortDeviceInfo(string path, string description = null, string serialNumber = null, bool storage = false)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _storage = storage;
            _description = description ?? (_storage
                ? "OpenPort 2.0 (remove the microSD card)"
                : "OpenPort 2.0 (" + path + ")");
            _serialNumber = serialNumber ?? string.Empty;
        }

        public override string Description
        {
            get { return _description; }
        }

        public override string SerialNumber
        {
            get { return _serialNumber; }
        }

        public override string DeviceID
        {
            get { return _path; }
        }

        public override DeviceType Type
        {
            get { return DeviceType.OpenPort; }
        }

        /// <summary>
        /// COM port, CDC node, or Windows device path used to open the cable.
        /// </summary>
        public string Path
        {
            get { return _path; }
        }

        /// <summary>
        /// True when a microSD card made the cable enumerate as storage.
        /// </summary>
        public bool IsStorage
        {
            get { return _storage; }
        }

        public override bool Equals(object obj)
        {
            if (obj is OpenPortDeviceInfo other)
            {
                return _path == other._path;
            }

            return false;
        }

        public override int GetHashCode()
        {
            return _path.GetHashCode();
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
