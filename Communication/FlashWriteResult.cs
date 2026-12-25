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

namespace Communication
{
    public static class FlashWriteResult
    {
        public static string SuccessMessage(int written, int total, int skipped)
        {
            string text = "Writing ECU flash memory succeeded. Wrote " + written + " of " + total + " sectors in flash memory.";
            if (skipped > 0)
            {
                text += " Skipped " + skipped + " matching sectors.";
            }

            return text;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
