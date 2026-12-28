//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Runs the real program of Apple's 342S0440-B and checks that it does its job: it takes a command
    /// from the host bit by bit and sends the same command out on the keyboard line.
    /// </summary>
    /// <remarks>
    /// The pins are those of the Macintosh (see AppleADBModemPic): RA0-RA1 the host's state, RA2 the line
    /// out (1 pulls it low; the program writes RA3 the other way round), RA3 the line in, RB2 the shift
    /// clock, RB3 the shift data. When the program sends was measured with this program, all 256 commands.
    /// </remarks>
    [TestFixture]
    public class Pic16C5xFirmwareSmokeTests
    {
        private const int StepsToStart = 3000;
        private const int StepsToTakeACommand = 2000;
        private const int StepsToSend = 3000;

        // Between the program's two pulse lengths: it holds the line low for 11 steps for a 1 and for 20
        // for a 0.
        private const int ShortPulse = 15;

        // Between the attention pulse before a command (247 steps) and the pulse of a reset (1221).
        private const int ResetPulse = 1000;

        /// <summary>
        /// A command goes out once, whole: the long attention pulse and its eight bits. Talk waits for the
        /// host's state 1 and listen for state 3; the others go at once. A reset (low four bits 0) only
        /// holds the line low.
        /// </summary>
        [Test]
        public void EveryCommandOfTheHost_GoesOutOnTheKeyboardLine()
        {
            byte[] program = AdbFirmware.Bytes();
            for (int command = 0; command < 256; command++)
            {
                string name = "command " + command.ToString("X2");
                HostAndLine pins = new HostAndLine(program);
                pins.Run(StepsToStart);
                Assert.That(pins.BitsTaken, Is.Zero, name + ": no clock before the host asks");
                Assert.That(pins.LowPulses, Is.Empty, name + ": the line is quiet before the host asks");

                pins.Command = (byte)command;
                pins.State = 0;
                pins.Run(StepsToTakeACommand);
                bool reset = (command & 0x0F) == 0;
                if (reset)
                {
                    // The host still asks after the reset, so the program has taken the next command too.
                    Assert.That(pins.BitsTaken, Is.EqualTo(16), name + ": eight bits, and eight of the next");
                    Assert.That(pins.LowPulses, Has.Count.EqualTo(1), name + ": one pulse and no bits");
                    Assert.That(pins.LowPulses[0], Is.GreaterThan(ResetPulse), name + ": the reset pulse is the longest");
                    continue;
                }
                Assert.That(pins.BitsTaken, Is.EqualTo(8), name + ": the program takes eight bits");

                int kind = (command >> 2) & 3;
                bool waits = kind >= 2;
                if (waits) Assert.That(pins.LowPulses, Is.Empty, name + ": waits for the host's next state");
                if (waits)
                {
                    pins.State = kind == 3 ? 1 : 3;
                    pins.Run(StepsToSend);
                }

                Assert.That(pins.LowPulses, Has.Count.AtLeast(9), name + ": attention and eight bits");
                Assert.That(pins.LowPulses[0], Is.InRange(200, ResetPulse), name + ": the attention pulse is long");
                int sent = 0;
                for (int i = 1; i <= 8; i++) sent = (sent << 1) | (pins.LowPulses[i] < ShortPulse ? 1 : 0);
                Assert.That(sent, Is.EqualTo(command), name + ": the bits on the line");
            }
        }

        // The Macintosh on one side of the chip and the keyboard line, with nothing on it, on the other.
        private sealed class HostAndLine
        {
            private readonly Pic16C5xCpu _cpu;
            private byte _portB = 0xFF;
            private bool _data = true;
            private bool _low;
            private int _step;
            private int _wentLow;

            public HostAndLine(byte[] program)
            {
                _cpu = new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), Pic16C5xVariant.Pic1654S);
                _cpu.LoadProgram(program);
                _cpu.OnPortRead = ReadPort;
                _cpu.OnPortWrite += WritePort;
                _cpu.Reset();
            }

            /// <summary>The host's state lines; 3 is idle.</summary>
            public int State { get; set; } = 3;

            public byte Command { get; set; }

            public int BitsTaken { get; private set; }

            /// <summary>How many steps each low pulse on the line lasted.</summary>
            public List<int> LowPulses { get; } = new List<int>();

            public void Run(int steps)
            {
                for (int i = 0; i < steps; i++, _step++) _cpu.ExecuteOne();
            }

            private byte ReadPort(Pic16C5xPort port)
            {
                if (port == Pic16C5xPort.PortA) return (byte)(State | (_low ? 0 : 0x08));
                return (byte)(port == Pic16C5xPort.PortB && _data ? 0x08 : 0);
            }

            private void WritePort(Pic16C5xPort port, byte value, byte trisMask)
            {
                if (port == Pic16C5xPort.PortA)
                {
                    bool low = (value & 0x04) != 0;
                    if (low && !_low) _wentLow = _step;
                    if (!low && _low) LowPulses.Add(_step - _wentLow);
                    _low = low;
                }
                else if (port == Pic16C5xPort.PortB)
                {
                    // The host puts the next bit out when the clock falls, highest bit first.
                    if ((_portB & 0x04) != 0 && (value & 0x04) == 0)
                    {
                        if (BitsTaken < 8) _data = (Command & (0x80 >> BitsTaken)) != 0;
                        BitsTaken++;
                    }
                    _portB = value;
                }
            }
        }
    }
}
