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

using System.Collections.Generic;
using System.Text;
using OpenPort;
using Xunit;

namespace NefMotoOpenSource.Tests;

public sealed class OpenPort2ProtocolTests
{
    [Fact]
    public void IdentifyReply_IsParsed()
    {
        var events = Feed("ari main code version : 1.17.4877\r\n");
        OpenPort2Event ev = Assert.Single(events);
        Assert.Equal(OpenPort2EventKind.Identify, ev.Kind);
        Assert.Contains("1.17.4877", ev.Line);
    }

    [Fact]
    public void NumberedAck_KeepsSequence()
    {
        OpenPort2Event ev = Assert.Single(Feed("aro 256\r\n"));
        Assert.Equal(OpenPort2EventKind.Ascii, ev.Kind);
        Assert.Equal(256, ev.Sequence);
        Assert.True(ev.HasSequence);
    }

    [Fact]
    public void ErrorReply_ReadsJ2534Code()
    {
        OpenPort2Event ev = Assert.Single(Feed("are 7 257\r\n"));
        Assert.Equal(OpenPort2EventKind.Error, ev.Kind);
        Assert.Equal(7, ev.ErrorCode);
        Assert.Equal(257, ev.Sequence);
    }

    [Fact]
    public void FiveBaudReply_ReadsDecimalKeyBytesWithoutTreatingThemAsSequence()
    {
        OpenPort2Event ev = Assert.Single(Feed("arw 8 8\r\n"));
        Assert.Equal(OpenPort2EventKind.FiveBaud, ev.Kind);
        Assert.Equal(new byte[] { 8, 8 }, ev.Bytes);
        Assert.False(ev.HasSequence);
    }

    [Fact]
    public void FiveBaudReply_DropsSequenceAtOrAbove256()
    {
        OpenPort2Event ev = Assert.Single(Feed("arw 1 138 256\r\n"));
        Assert.Equal(new byte[] { 1, 138 }, ev.Bytes);
        Assert.Equal(256, ev.Sequence);
    }

    [Fact]
    public void KLineDataFrame_YieldsPayload()
    {
        byte[] frame = { (byte)'a', (byte)'r', (byte)'3', 6, 0x00, 0x55, 0x08, 0x08, 0xF7, 0xEE };
        var events = new List<OpenPort2Event>();
        new OpenPort2Protocol().Feed(frame, 0, frame.Length, events);
        OpenPort2Event ev = Assert.Single(events);
        Assert.Equal(OpenPort2EventKind.KLine, ev.Kind);
        Assert.Equal(new byte[] { 0x55, 0x08, 0x08, 0xF7, 0xEE }, ev.Bytes);
    }

    [Fact]
    public void KLineLoopbackFrame_IsDroppedUnlessRequested()
    {
        byte[] frame = { (byte)'a', (byte)'r', (byte)'3', 2, 0x20, 0x00 };
        var dropped = new List<OpenPort2Event>();
        new OpenPort2Protocol().Feed(frame, 0, frame.Length, dropped);
        Assert.Empty(dropped);

        var proto = new OpenPort2Protocol { KeepLoopback = true };
        var kept = new List<OpenPort2Event>();
        proto.Feed(frame, 0, frame.Length, kept);
        OpenPort2Event ev = Assert.Single(kept);
        Assert.Equal(OpenPort2EventKind.KLine, ev.Kind);
        Assert.Equal(new byte[] { 0x00 }, ev.Bytes);
    }

    [Fact]
    public void KLineStartIndication_IsNotPayload()
    {
        byte[] frame = { (byte)'a', (byte)'r', (byte)'3', 5, 0x80, 0x22, 0xA6, 0xCB, 0x63 };
        var events = new List<OpenPort2Event>();
        new OpenPort2Protocol().Feed(frame, 0, frame.Length, events);
        Assert.Empty(events);
    }

    [Fact]
    public void BinaryFrame_CanSitBetweenAsciiReplies()
    {
        var proto = new OpenPort2Protocol();
        var events = new List<OpenPort2Event>();
        byte[] first = Encoding.ASCII.GetBytes("aro 256\r\n");
        proto.Feed(first, 0, first.Length, events);
        byte[] frame = { (byte)'a', (byte)'r', (byte)'3', 2, 0x00, 0x55 };
        proto.Feed(frame, 0, frame.Length, events);
        byte[] second = Encoding.ASCII.GetBytes("arf3 0 257\r\n");
        proto.Feed(second, 0, second.Length, events);

        Assert.Equal(3, events.Count);
        Assert.Equal(OpenPort2EventKind.Ascii, events[0].Kind);
        Assert.Equal(OpenPort2EventKind.KLine, events[1].Kind);
        Assert.Equal(new byte[] { 0x55 }, events[1].Bytes);
        Assert.Equal("arf3 0 257", events[2].Line);
    }

    [Fact]
    public void FastInitReply_TakesFollowingRawBytes()
    {
        var proto = new OpenPort2Protocol();
        var events = new List<OpenPort2Event>();
        byte[] head = Encoding.ASCII.GetBytes("ary3 4 258\r\n");
        proto.Feed(head, 0, head.Length, events);
        byte[] body = { 0x83, 0xF1, 0x10, 0xC1 };
        proto.Feed(body, 0, body.Length, events);

        Assert.Equal(2, events.Count);
        Assert.Equal(OpenPort2EventKind.FastInit, events[0].Kind);
        Assert.Equal(4, events[0].FastInitLength);
        Assert.Equal(OpenPort2EventKind.FastInitData, events[1].Kind);
        Assert.Equal(body, events[1].Bytes);
    }

    [Fact]
    public void Commands_NeverIncludeAtx()
    {
        var proto = new OpenPort2Protocol();
        string open = Encoding.ASCII.GetString(proto.OpenKLine(OpenPort2Protocol.Iso9141Channel));
        string boot = Encoding.ASCII.GetString(proto.OpenKLine(OpenPort2Protocol.Iso9141Channel, 57600));
        string five = Encoding.ASCII.GetString(proto.FiveBaud(OpenPort2Protocol.Iso9141Channel, 0x01));
        string fast = Encoding.ASCII.GetString(proto.FastInit(OpenPort2Protocol.Iso9141Channel, null));
        string mod = Encoding.ASCII.GetString(proto.SetConfig(OpenPort2Protocol.Iso9141Channel, OpenPort2Protocol.FiveBaudMod, OpenPort2Protocol.FiveBaudModIso14230));
        string iso14230 = Encoding.ASCII.GetString(proto.OpenKLine(OpenPort2Protocol.Iso14230Channel));
        string bits = Encoding.ASCII.GetString(proto.SetConfig(OpenPort2Protocol.Iso9141Channel, OpenPort2Protocol.DataBitsParam, OpenPort2Protocol.DataBits8));
        string rate = Encoding.ASCII.GetString(proto.SetConfig(OpenPort2Protocol.Iso9141Channel, OpenPort2Protocol.DataRate, 57600));
        string loop = Encoding.ASCII.GetString(proto.SetConfig(OpenPort2Protocol.Iso9141Channel, OpenPort2Protocol.Loopback, 1));
        string getRate = Encoding.ASCII.GetString(proto.GetConfig(OpenPort2Protocol.Iso9141Channel, OpenPort2Protocol.DataRate));
        Assert.StartsWith("ato3 4608 10400 0 ", open);
        Assert.StartsWith("ato3 4608 57600 0 ", boot);
        Assert.StartsWith("ato4 4608 10400 0 ", iso14230);
        Assert.StartsWith("atw3 1 ", five);
        Assert.StartsWith("aty3 0 0 ", fast);
        Assert.StartsWith("ats3 33 0 ", mod);
        Assert.StartsWith("ats3 32 0 ", bits);
        Assert.StartsWith("ats3 1 57600 ", rate);
        Assert.StartsWith("ats3 3 1 ", loop);
        Assert.StartsWith("atg3 1 ", getRate);
        Assert.DoesNotContain("atx", open + boot + five + fast + mod + bits + rate + loop + getRate);
    }

    private static List<OpenPort2Event> Feed(string text)
    {
        byte[] data = Encoding.ASCII.GetBytes(text);
        var events = new List<OpenPort2Event>();
        new OpenPort2Protocol().Feed(data, 0, data.Length, events);
        return events;
    }
}

// vi: set sw=4 ts=8 expandtab:
