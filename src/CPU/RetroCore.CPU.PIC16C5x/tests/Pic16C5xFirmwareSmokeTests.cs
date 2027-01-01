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
    ///
    /// The lengths on the line are checked in instruction cycles, exactly. What they are in time, with the
    /// 3.672 MHz that Apple gives the chip (eight clocks for a cycle, DS33013A page 4-47: 459 000 cycles a
    /// second), beside Apple's Table 8-14, "ADB timing specifications" ("Guide to the Macintosh Family
    /// Hardware", second edition, 1990, page 319):
    ///
    /// - a 1: low for 16 cycles, 34.9 microseconds; the table: 35.
    /// - a 0: low for 30 cycles, 65.4 microseconds; the table: 65.
    /// - a bit, from fall to fall: 46 cycles after a 0 and 47 after a 1, 100.2 and 102.4 microseconds; the
    ///   table: 100, within 3 percent.
    /// - attention: 365 cycles, or 366 before a listen command, 795.2 and 797.4 microseconds; the table: 800,
    ///   within 3 percent.
    /// - sync, the high time after attention: 30 cycles, 65.4 microseconds; the table: 65.
    /// - the stop bit: low for 31 cycles, 67.5 microseconds; the table: 70, within 3 percent (67.9 at least),
    ///   so the program is 0.4 microseconds short of the table here.
    /// - reset: 1826 cycles, 3.98 milliseconds; the table: 3 at least.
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

        // The pulse of a reset: 1221 instructions, 1826 cycles.
        private const int ResetSteps = 1221;
        private const long ResetCycles = 1826;

        // The attention pulse before a command: 247 instructions and 365 cycles. A listen command goes out
        // from another place in the program (165h and not 1A1h): 246 instructions and 366 cycles.
        private const int AttentionSteps = 247;
        private const long AttentionCycles = 365;
        private const int AttentionStepsOfListen = 246;
        private const long AttentionCyclesOfListen = 366;

        private const long SyncCycles = 30;
        private const long LowCyclesOfOne = 16;
        private const long LowCyclesOfZero = 30;
        private const long BitCyclesOfOne = 47;
        private const long BitCyclesOfZero = 46;
        private const long LowCyclesOfStopBit = 31;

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
                    Assert.That(pins.LowPulses[0], Is.EqualTo(ResetSteps), name + ": the reset pulse is the longest");
                    Assert.That(pins.LowCycles[0], Is.EqualTo(ResetCycles), name + ": the reset pulse in cycles");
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
                bool listen = kind == 2;
                Assert.That(pins.LowPulses[0], Is.EqualTo(listen ? AttentionStepsOfListen : AttentionSteps), name + ": the attention pulse is long");
                Assert.That(pins.LowCycles[0], Is.EqualTo(listen ? AttentionCyclesOfListen : AttentionCycles), name + ": the attention pulse in cycles");
                Assert.That(pins.FallCycles[1] - pins.FallCycles[0] - pins.LowCycles[0], Is.EqualTo(SyncCycles), name + ": the sync time in cycles");
                int sent = 0;
                for (int i = 1; i <= 8; i++) sent = (sent << 1) | (pins.LowPulses[i] < ShortPulse ? 1 : 0);
                Assert.That(sent, Is.EqualTo(command), name + ": the bits on the line");

                Assert.That(pins.LowCycles, Has.Count.AtLeast(10), name + ": the stop bit after the eight bits");
                for (int i = 1; i <= 8; i++)
                {
                    bool one = (command & (0x100 >> i)) != 0;
                    string bit = name + ", bit " + i;
                    Assert.That(pins.LowCycles[i], Is.EqualTo(one ? LowCyclesOfOne : LowCyclesOfZero), bit + ": the low time in cycles");
                    Assert.That(pins.FallCycles[i + 1] - pins.FallCycles[i], Is.EqualTo(one ? BitCyclesOfOne : BitCyclesOfZero), bit + ": from fall to fall in cycles");
                }
                Assert.That(pins.LowCycles[9], Is.EqualTo(LowCyclesOfStopBit), name + ": the low time of the stop bit in cycles");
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
            private long _cycle;
            private long _wentLowCycle;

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

            /// <summary>
            /// How many instruction cycles each low pulse on the line lasted.
            /// </summary>
            public List<long> LowCycles { get; } = new List<long>();

            /// <summary>
            /// The instruction cycle at which each low pulse began.
            /// </summary>
            public List<long> FallCycles { get; } = new List<long>();

            public void Run(int steps)
            {
                for (int i = 0; i < steps; i++, _step++) _cycle += _cpu.ExecuteOne();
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
                    if (low && !_low)
                    {
                        _wentLow = _step;
                        _wentLowCycle = _cycle;
                        FallCycles.Add(_cycle);
                    }
                    if (!low && _low)
                    {
                        LowPulses.Add(_step - _wentLow);
                        LowCycles.Add(_cycle - _wentLowCycle);
                    }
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
