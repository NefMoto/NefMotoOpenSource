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
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

[assembly: InternalsVisibleTo("Communication")]
[assembly: InternalsVisibleTo("NefMotoOpenSource.Tests")]

namespace OpenPort
{
    /// <summary>
    /// ASCII command replies and binary ar&lt;digit&gt; frames from an OpenPort 2.0 CDC stream.
    /// </summary>
    public sealed class OpenPort2Protocol
    {
        public const int Iso9141Channel = 3;
        public const int Iso14230Channel = 4;
        public const int Iso9141NoChecksum = 0x0200;
        public const int Iso9141KLineOnly = 0x1000;
        public const int KLineFlags = Iso9141NoChecksum | Iso9141KLineOnly;
        public const int DefaultBaud = 10400;
        public const int DataRate = 1;
        public const int Loopback = 3;
        public const int FiveBaudMod = 33;
        public const int FiveBaudModIso14230 = 0;
        public const int P1Max = 7;
        public const int P3Min = 10;
        public const int P4Min = 12;
        public const int ParityParam = 22;
        public const int ParityNone = 0;
        public const int DataBitsParam = 32;
        public const int DataBits8 = 0;
        public const uint TransmitBudgetUs = 1000000;

        private readonly List<byte> _rx = new List<byte>();
        private int _seq = 255;
        private int _fastInitRemain;

        public bool KeepLoopback { get; set; }

        public int NextSequence()
        {
            _seq++;
            if (_seq > 0xFFFF)
            {
                _seq = 256;
            }

            return _seq;
        }

        public static byte[] SyncPrefix()
        {
            return Encoding.ASCII.GetBytes("\r\n\r\n");
        }

        public static byte[] Identify()
        {
            return Encoding.ASCII.GetBytes("ati\r\n");
        }

        public byte[] Attach()
        {
            return Ascii("ata " + NextSequence());
        }

        public byte[] Reset()
        {
            return Ascii("atz " + NextSequence());
        }

        public byte[] OpenKLine(int channel)
        {
            return OpenKLine(channel, DefaultBaud);
        }

        public byte[] OpenKLine(int channel, int baud)
        {
            int flags = KLineFlags;
            return Ascii("ato" + channel + " " + flags + " " + baud + " 0 " + NextSequence());
        }

        public byte[] CloseChannel(int channel)
        {
            return Ascii("atc" + channel + " " + NextSequence());
        }

        public byte[] PassAllFilter(int channel)
        {
            int seq = NextSequence();
            byte[] line = Ascii("atf" + channel + " 1 0 1 " + seq);
            var packet = new byte[line.Length + 2];
            Buffer.BlockCopy(line, 0, packet, 0, line.Length);
            return packet;
        }

        public byte[] SetConfig(int channel, int param, int value)
        {
            return Ascii("ats" + channel + " " + param + " " + value + " " + NextSequence());
        }

        public byte[] GetConfig(int channel, int param)
        {
            return Ascii("atg" + channel + " " + param + " " + NextSequence());
        }

        public byte[] FiveBaud(int channel, byte address)
        {
            return Ascii("atw" + channel + " " + address.ToString(CultureInfo.InvariantCulture) + " " + NextSequence());
        }

        public byte[] FastInit(int channel, byte[] request)
        {
            int len = request == null ? 0 : request.Length;
            int seq = NextSequence();
            byte[] line = Ascii("aty" + channel + " " + len + " 0 " + seq);
            if (len == 0)
            {
                return line;
            }

            var packet = new byte[line.Length + len];
            Buffer.BlockCopy(line, 0, packet, 0, line.Length);
            Buffer.BlockCopy(request, 0, packet, line.Length, len);
            return packet;
        }

        public byte[] Transmit(int channel, byte[] payload)
        {
            int len = payload == null ? 0 : payload.Length;
            int seq = NextSequence();
            byte[] line = Ascii("att" + channel + " " + len + " 0 " + TransmitBudgetUs + " " + seq);
            var packet = new byte[line.Length + len];
            Buffer.BlockCopy(line, 0, packet, 0, line.Length);
            if (len > 0)
            {
                Buffer.BlockCopy(payload, 0, packet, line.Length, len);
            }

            return packet;
        }

        public void Feed(byte[] data, int offset, int count, List<OpenPort2Event> events)
        {
            if ((data == null) || (count <= 0) || (events == null))
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                _rx.Add(data[offset + i]);
            }

            Drain(events);
        }

        public void ResetParser()
        {
            _rx.Clear();
            _fastInitRemain = 0;
            KeepLoopback = false;
        }

        private void Drain(List<OpenPort2Event> events)
        {
            while (_rx.Count > 0)
            {
                if (_fastInitRemain > 0)
                {
                    int take = Math.Min(_fastInitRemain, _rx.Count);
                    var payload = new byte[take];
                    for (int i = 0; i < take; i++)
                    {
                        payload[i] = _rx[i];
                    }

                    _rx.RemoveRange(0, take);
                    _fastInitRemain -= take;
                    events.Add(OpenPort2Event.FastInitBytes(payload));
                    continue;
                }

                if ((_rx.Count >= 3) && (_rx[0] == (byte)'a') && (_rx[1] == (byte)'r') && IsDigit(_rx[2]))
                {
                    if (_rx.Count < 4)
                    {
                        return;
                    }

                    int len = _rx[3];
                    int total = 4 + len;
                    if (_rx.Count < total)
                    {
                        return;
                    }

                    byte[] body = Copy(4, len);
                    _rx.RemoveRange(0, total);
                    byte[] kline = KLinePayload(body, KeepLoopback);
                    if ((kline != null) && (kline.Length > 0))
                    {
                        events.Add(OpenPort2Event.KLine(kline));
                    }

                    continue;
                }

                int nl = IndexOfNewline();
                if (nl < 0)
                {
                    if (LooksLikePartialBinary())
                    {
                        return;
                    }

                    if (_rx.Count > 512)
                    {
                        _rx.Clear();
                    }

                    return;
                }

                string line = Encoding.ASCII.GetString(Copy(0, nl)).Trim('\r', '\n', ' ');
                _rx.RemoveRange(0, nl + 1);
                if (line.Length == 0)
                {
                    continue;
                }

                OpenPort2Event reply = ParseAscii(line);
                events.Add(reply);
                if ((reply.Kind == OpenPort2EventKind.FastInit) && (reply.FastInitLength > 0))
                {
                    _fastInitRemain = reply.FastInitLength;
                }
            }
        }

        private bool LooksLikePartialBinary()
        {
            if (_rx.Count == 0)
            {
                return false;
            }

            if (_rx[0] != (byte)'a')
            {
                return false;
            }

            if (_rx.Count == 1)
            {
                return true;
            }

            if (_rx[1] != (byte)'r')
            {
                return false;
            }

            return (_rx.Count == 2) || IsDigit(_rx[2]);
        }

        private int IndexOfNewline()
        {
            for (int i = 0; i < _rx.Count; i++)
            {
                if (_rx[i] == (byte)'\n')
                {
                    return i;
                }
            }

            return -1;
        }

        private byte[] Copy(int offset, int count)
        {
            var data = new byte[count];
            for (int i = 0; i < count; i++)
            {
                data[i] = _rx[offset + i];
            }

            return data;
        }

        internal static OpenPort2Event ParseAscii(string line)
        {
            if (string.IsNullOrEmpty(line) || (line.Length < 3) || (line[0] != 'a') || (line[1] != 'r'))
            {
                return OpenPort2Event.Ascii(line, 0, false);
            }

            string[] tokens = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string verb = tokens[0];
            int seq = 0;
            bool hasSeq = false;
            if (tokens.Length >= 2)
            {
                hasSeq = int.TryParse(tokens[tokens.Length - 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq);
            }

            if (verb.StartsWith("are", StringComparison.Ordinal))
            {
                int err = 0;
                if (tokens.Length >= 2)
                {
                    int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out err);
                }

                return OpenPort2Event.Error(line, err, hasSeq ? seq : 0);
            }

            if (verb.StartsWith("ari", StringComparison.Ordinal))
            {
                return OpenPort2Event.Identify(line);
            }

            if (verb.StartsWith("arw", StringComparison.Ordinal))
            {
                bool numbered = hasSeq && (seq >= 256);
                return OpenPort2Event.FiveBaud(line, ParseKeyBytes(tokens, numbered), numbered ? seq : 0);
            }

            if (verb.StartsWith("ary", StringComparison.Ordinal))
            {
                int n = 0;
                if (tokens.Length >= 2)
                {
                    int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                }

                bool numbered = hasSeq && (tokens.Length >= 3) && (seq >= 256);
                return OpenPort2Event.FastInit(line, n, numbered ? seq : 0);
            }

            return OpenPort2Event.Ascii(line, hasSeq ? seq : 0, hasSeq);
        }

        private static byte[] ParseKeyBytes(string[] tokens, bool hasSeq)
        {
            int last = tokens.Length - 1;
            if (hasSeq && (last >= 1))
            {
                last--;
            }

            var keys = new List<byte>();
            for (int i = 1; i <= last; i++)
            {
                if (TryParseKey(tokens[i], out byte key))
                {
                    keys.Add(key);
                }
            }

            return keys.ToArray();
        }

        private static bool TryParseKey(string token, out byte key)
        {
            key = 0;
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && byte.TryParse(token.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out key))
            {
                return true;
            }

            if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dec) && (dec >= 0) && (dec <= 255))
            {
                key = (byte)dec;
                return true;
            }

            return byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out key);
        }

        internal static byte[] KLinePayload(byte[] body, bool keepLoopback)
        {
            if ((body == null) || (body.Length == 0))
            {
                return null;
            }

            byte status = body[0];
            bool indication = ((status & 0x80) != 0) || ((status & 0x40) != 0) || ((status & 0x10) != 0);
            if (indication && (body.Length == 5))
            {
                return null;
            }

            if (((status & 0x20) != 0) && !keepLoopback)
            {
                return null;
            }

            if (body.Length < 2)
            {
                return null;
            }

            var data = new byte[body.Length - 1];
            Buffer.BlockCopy(body, 1, data, 0, data.Length);
            return data;
        }

        private static bool IsDigit(byte value)
        {
            return (value >= (byte)'0') && (value <= (byte)'9');
        }

        private static byte[] Ascii(string command)
        {
            return Encoding.ASCII.GetBytes(command + "\r\n");
        }
    }

    public enum OpenPort2EventKind
    {
        Ascii,
        Identify,
        Error,
        FiveBaud,
        FastInit,
        FastInitData,
        KLine
    }

    public sealed class OpenPort2Event
    {
        public OpenPort2EventKind Kind { get; private set; }
        public string Line { get; private set; }
        public int Sequence { get; private set; }
        public bool HasSequence { get; private set; }
        public int ErrorCode { get; private set; }
        public byte[] Bytes { get; private set; }
        public int FastInitLength { get; private set; }

        public static OpenPort2Event Ascii(string line, int seq, bool hasSeq)
        {
            return new OpenPort2Event
            {
                Kind = OpenPort2EventKind.Ascii,
                Line = line,
                Sequence = seq,
                HasSequence = hasSeq
            };
        }

        public static OpenPort2Event Identify(string line)
        {
            return new OpenPort2Event { Kind = OpenPort2EventKind.Identify, Line = line };
        }

        public static OpenPort2Event Error(string line, int err, int seq)
        {
            return new OpenPort2Event
            {
                Kind = OpenPort2EventKind.Error,
                Line = line,
                ErrorCode = err,
                Sequence = seq,
                HasSequence = seq != 0
            };
        }

        public static OpenPort2Event FiveBaud(string line, byte[] keys, int seq)
        {
            return new OpenPort2Event
            {
                Kind = OpenPort2EventKind.FiveBaud,
                Line = line,
                Bytes = keys,
                Sequence = seq,
                HasSequence = seq != 0
            };
        }

        public static OpenPort2Event FastInit(string line, int length, int seq)
        {
            return new OpenPort2Event
            {
                Kind = OpenPort2EventKind.FastInit,
                Line = line,
                FastInitLength = length,
                Sequence = seq,
                HasSequence = seq != 0
            };
        }

        public static OpenPort2Event FastInitBytes(byte[] payload)
        {
            return new OpenPort2Event { Kind = OpenPort2EventKind.FastInitData, Bytes = payload };
        }

        public static OpenPort2Event KLine(byte[] payload)
        {
            return new OpenPort2Event { Kind = OpenPort2EventKind.KLine, Bytes = payload };
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
