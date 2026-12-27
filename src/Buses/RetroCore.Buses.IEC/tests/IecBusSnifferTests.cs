//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Buses.IEC.Tests;

/// <summary>
/// The passive sniffer reads a command byte the way Commodore's C64 KERNAL sends it (serial4.0,
/// ISOURA and ISOUR): the talker holds CLK low, sees the listener hold DATA low, releases CLK
/// (ready to send), waits for the listener to release DATA (ready for data), pulls CLK low and
/// clocks eight bits, least significant first, each valid when CLK is released.
/// </summary>
[TestFixture]
public class IecBusSnifferTests
{
    private readonly List<byte> _commands = new List<byte>();
    private IECLine _state;

    /// <summary>
    /// The edges of a TALK 8 that follows an UNLISTEN, in the order a real C64 KERNAL and drive
    /// made them (recorded from the C64 bit-level LOAD): ATN is pulled while CLK and DATA are both
    /// released, so "both released" at that moment is not yet the listener's ready-for-data.
    /// </summary>
    [Test]
    public void ACommandStartedWithBothLinesReleased_IsReadFromTheRealReadyForData()
    {
        IecBusSniffer sniffer = new IecBusSniffer();
        sniffer.OnCommand += OnCommand;
        _commands.Clear();
        _state = IECLine.None;

        Set(sniffer, IECLine.Atn, true);     // ATN pulled, CLK and DATA released
        Set(sniffer, IECLine.Data, true);    // the drive answers ATN
        Set(sniffer, IECLine.Clk, true);     // the controller holds CLK as talker
        Set(sniffer, IECLine.Clk, false);    // ready to send
        Set(sniffer, IECLine.Data, false);   // ready for data
        SendBits(sniffer, 0x48);
        Set(sniffer, IECLine.Data, true);    // the listener has taken the byte

        Assert.That(_commands, Is.EqualTo(new byte[] { 0x48 }));
    }

    /// <summary>Two command bytes in one ATN sequence, the second after the listener's frame acknowledge.</summary>
    [Test]
    public void TwoBytesUnderOneAtn_AreBothRead()
    {
        IecBusSniffer sniffer = new IecBusSniffer();
        sniffer.OnCommand += OnCommand;
        _commands.Clear();
        _state = IECLine.None;

        Set(sniffer, IECLine.Clk, true);
        Set(sniffer, IECLine.Atn, true);
        Set(sniffer, IECLine.Data, true);
        Set(sniffer, IECLine.Clk, false);
        Set(sniffer, IECLine.Data, false);
        SendBits(sniffer, 0x28);
        Set(sniffer, IECLine.Data, true);    // frame acknowledge
        Set(sniffer, IECLine.Clk, false);    // ready to send
        Set(sniffer, IECLine.Data, false);   // ready for data
        SendBits(sniffer, 0xF0);
        Set(sniffer, IECLine.Data, true);    // frame acknowledge

        Assert.That(_commands, Is.EqualTo(new byte[] { 0x28, 0xF0 }));
    }

    /// <summary>
    /// Eight bits that no listener answers are not a byte: Commodore's C64 KERNAL waits for DATA low
    /// after the eighth bit and gives an error when it does not come (ROM ED92h to EDB0h).
    /// </summary>
    [Test]
    public void EightBitsWithoutTheListenersAnswer_AreNotAByte()
    {
        IecBusSniffer sniffer = new IecBusSniffer();
        sniffer.OnCommand += OnCommand;
        _commands.Clear();
        _state = IECLine.None;

        Set(sniffer, IECLine.Clk, true);
        Set(sniffer, IECLine.Atn, true);
        Set(sniffer, IECLine.Data, true);
        Set(sniffer, IECLine.Clk, false);
        Set(sniffer, IECLine.Data, false);
        SendBits(sniffer, 0x28);
        Assert.That(_commands, Is.Empty, "not answered yet");
        Set(sniffer, IECLine.Clk, false);
        Set(sniffer, IECLine.Atn, false);

        Assert.That(_commands, Is.Empty);
    }

    // Eight bits, least significant first: CLK low, DATA set (released = 1), CLK released;
    // the talker ends holding CLK low.
    private void SendBits(IecBusSniffer sniffer, byte value)
    {
        for (int bit = 0; bit < 8; bit++)
        {
            Set(sniffer, IECLine.Clk, true);
            Set(sniffer, IECLine.Data, ((value >> bit) & 1) == 0);
            Set(sniffer, IECLine.Clk, false);
        }
        Set(sniffer, IECLine.Clk, true);
        Set(sniffer, IECLine.Data, false);
    }

    private void Set(IecBusSniffer sniffer, IECLine line, bool low)
    {
        IECLine next = low ? _state | line : _state & ~line;
        if (next == _state)
        {
            return;
        }
        IECLine previous = _state;
        _state = next;
        sniffer.OnBusEdge(previous, next);
    }

    private void OnCommand(IECCommandInfo command, byte rawByte)
    {
        _commands.Add(rawByte);
    }
}
