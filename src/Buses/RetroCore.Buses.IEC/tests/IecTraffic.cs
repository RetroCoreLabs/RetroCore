//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Buses.IEC.Tests;

/// <summary>
/// A computer and one device on a bus that talk to each other with the standard byte protocol, line
/// change by line change: the order of Commodore's C64 KERNAL (ROM ED40h to EDB7h sending, EE13h to
/// EE84h receiving). Time does not pass; the order of the changes is all a trace needs.
/// </summary>
internal sealed class IecTraffic
{
    private readonly IecController _computer = new IecController();
    private readonly TestDevice _device;
    private bool _listening;

    /// <summary>Puts both on a bus.</summary>
    /// <param name="bus">The bus.</param>
    /// <param name="number">The device's number.</param>
    public IecTraffic(IECBus bus, int number)
    {
        _device = new TestDevice(number);
        bus.AddDevice(_computer);
        bus.AddDevice(_device);
    }

    /// <summary>Gets the computer's side of the bus.</summary>
    public IecController Computer => _computer;

    /// <summary>Gets the device's side of the bus.</summary>
    public TestDevice Device => _device;

    /// <summary>Gives commands under one ATN.</summary>
    /// <param name="commands">The command bytes.</param>
    public void Command(params byte[] commands)
    {
        _device.Pull(IECLine.Clk, false);
        _device.Pull(IECLine.Data, true);
        _computer.SetAtn(true);
        _computer.SetClockOut(true);
        _computer.SetDataOut(false);            // the KERNAL lets DATA go before it sends (ED40h)
        for (int i = 0; i < commands.Length; i++)
        {
            Send(_computer, _device, commands[i], false);
            if ((commands[i] & 0xE0) == 0x20)
            {
                _listening = (commands[i] & 0x1F) == _device.DeviceNumber;
            }
        }
        _computer.SetAtn(false);
        if (!_listening)
        {
            _device.Pull(IECLine.Data, false);
        }
        if ((commands[0] & 0xE0) == 0x40)
        {
            // The turnaround after TALK: the computer holds DATA, lets CLK go, the drive takes CLK.
            _computer.SetDataOut(true);
            _computer.SetClockOut(false);
            _device.Pull(IECLine.Clk, true);
        }
        else if (!_listening)
        {
            _computer.SetClockOut(false);
        }
    }

    /// <summary>The computer sends data to the device that listens.</summary>
    /// <param name="data">The bytes; the last one goes with EOI.</param>
    public void Send(IReadOnlyList<byte> data)
    {
        for (int i = 0; i < data.Count; i++)
        {
            Send(_computer, _device, data[i], i == data.Count - 1);
        }
    }

    /// <summary>The computer sends a text.</summary>
    /// <param name="text">The text, in the characters PETSCII and ASCII share.</param>
    public void Send(string text) => Send(System.Text.Encoding.ASCII.GetBytes(text));

    /// <summary>The device sends data to the computer.</summary>
    /// <param name="data">The bytes; the last one goes with EOI.</param>
    public void Receive(IReadOnlyList<byte> data)
    {
        for (int i = 0; i < data.Count; i++)
        {
            Send(_device, _computer, data[i], i == data.Count - 1);
        }
    }

    /// <summary>A whole LOAD, the way the KERNAL does it.</summary>
    /// <param name="name">The file name.</param>
    /// <param name="data">What the drive sends.</param>
    public void Load(string name, IReadOnlyList<byte> data)
    {
        byte device = (byte)_device.DeviceNumber;
        Command((byte)(0x20 | device), 0xF0);
        Send(name);
        Command(0x3F);
        Command((byte)(0x40 | device), 0x60);
        Receive(data);
        Command(0x5F);
        Command((byte)(0x20 | device), 0xE0);
        Command(0x3F);
    }

    private static void Send(IECDevice talker, IECDevice listener, byte value, bool last)
    {
        Pull(talker, IECLine.Clk, false);       // ready to send
        Pull(listener, IECLine.Data, false);    // ready for data
        if (last)
        {
            Pull(listener, IECLine.Data, true); // the listener has seen that the talker waits: EOI
            Pull(listener, IECLine.Data, false);
        }
        for (int bit = 0; bit < 8; bit++)
        {
            Pull(talker, IECLine.Clk, true);
            Pull(talker, IECLine.Data, ((value >> bit) & 1) == 0);
            Pull(talker, IECLine.Clk, false);
        }
        Pull(talker, IECLine.Clk, true);
        Pull(talker, IECLine.Data, false);
        Pull(listener, IECLine.Data, true);     // the answer
    }

    private static void Pull(IECDevice who, IECLine line, bool low)
    {
        if (who is TestDevice device)
        {
            device.Pull(line, low);
        }
        else if (line == IECLine.Clk)
        {
            ((IecController)who).SetClockOut(low);
        }
        else
        {
            ((IecController)who).SetDataOut(low);
        }
    }

    /// <summary>A device whose lines the test pulls.</summary>
    internal sealed class TestDevice : IECDevice
    {
        /// <summary>Makes it.</summary>
        /// <param name="number">Its number.</param>
        public TestDevice(int number)
            : base(number)
        {
        }

        /// <summary>Pulls a line low or lets it go.</summary>
        /// <param name="line">The line.</param>
        /// <param name="low">True to pull.</param>
        public void Pull(IECLine line, bool low)
        {
            if (low)
            {
                Assert(line);
            }
            else
            {
                Release(line);
            }
        }

        /// <inheritdoc/>
        protected override void OnBusChanged(IECLine busState)
        {
        }
    }
}
