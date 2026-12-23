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

namespace OpenPort
{
    /// <summary>
    /// One OpenPort 2.0 cable node: COM, CDC path, Windows device path, or storage.
    /// </summary>
    public sealed class OpenPortNode
    {
        public OpenPortNode(string path, string description, string serialNumber, bool storage)
        {
            Path = path ?? string.Empty;
            Description = description ?? string.Empty;
            SerialNumber = serialNumber ?? string.Empty;
            IsStorage = storage;
        }

        public string Path { get; }

        public string Description { get; }

        public string SerialNumber { get; }

        public bool IsStorage { get; }
    }
}

// vi: set sw=4 ts=8 expandtab:
