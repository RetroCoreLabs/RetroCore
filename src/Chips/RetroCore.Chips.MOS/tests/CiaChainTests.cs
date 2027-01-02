//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The clock in which things leave the chains inside the 6526, the 6526A and the 8520: serial port, PC pin, later
    /// interrupt logic, the event counter's carry; and that sleeping changes nothing. Sources: MOS 6526 data sheet, 8520
    /// specification 318029, the transistor-level studies of the 8521R1 and the 8520R4 (6502.org forum), the C64 test
    /// programs.
    /// </summary>
    [TestFixture]
    public class CiaChainTests
    {
        private const uint PortB = 1;
        private const uint TimerA = 4;
        private const uint TimerB = 6;
        private const uint CountLow = 8;
        private const uint CountMiddle = 9;
        private const uint CountHigh = 10;
        private const uint SerialData = 12;
        private const uint Interrupt = 13;
        private const uint ControlA = 14;
        private const uint ControlB = 15;

        private readonly List<string> _log = new List<string>();
        private MOS6526 _cia = null!;
        private int _clock;

        private void NewChip(DeviceType device = DeviceType.CIA6526R1)
        {
            _log.Clear();
            _clock = 0;
            _cia = new MOS6526("test", device);
            _cia.SetAddressRange(0, 15);
            _cia.Reset();
            _cia.OnCntOutput += level => _log.Add($"{_clock} CNT {(level ? 1 : 0)}");
            _cia.OnSpOutput += level => _log.Add($"{_clock} SP {(level ? 1 : 0)}");
            _cia.OnPcOutput += level => _log.Add($"{_clock} PC {(level ? 1 : 0)}");
            _cia.OnInterruptChanged += low => _log.Add($"{_clock} IRQ {(low ? 0 : 1)}");
        }

        private void RunTo(int clock)
        {
            while (_clock < clock)
            {
                _clock++;
                _cia.Tick();
            }
        }

        private void Start(uint timer, int latch, int control)
        {
            _cia.WriteByte(timer, (byte)latch);
            _cia.WriteByte(timer + 1, (byte)(latch >> 8));
            _cia.WriteByte(timer == TimerA ? ControlA : ControlB, (byte)control);
        }

        // ── Serial port, output ─────────────────────────────────────────────

        /// <summary>
        /// Timer A runs out in clocks 14, 26, 38 and so on. CNT and SP follow three clocks later, the flag four clocks
        /// after the 15th underflow.
        /// </summary>
        [Test]
        public void SerialOutput_PinsAndFlagFollowTheUnderflow()
        {
            NewChip();
            Start(TimerA, 11, 0x51);        // written in clock 0: the first underflow is in clock 0 + 3 + 11
            _cia.WriteByte(SerialData, 0x80);
            RunTo(17);
            Assert.That(_log, Is.EqualTo(new[] { "0 SP 0", "17 SP 1", "17 CNT 0" }));
            RunTo(29);
            Assert.That(_log[^1], Is.EqualTo("29 CNT 1"));
            RunTo(41);
            Assert.That(_log[^2], Is.EqualTo("41 SP 0"));

            int fifteenth = 14 + (14 * 12);
            RunTo(fifteenth + 3);
            Assert.That(_cia.PeekByte(Interrupt) & 8, Is.Zero);
            RunTo(fifteenth + 4);
            Assert.That(_cia.PeekByte(Interrupt) & 8, Is.EqualTo(8));
        }

        /// <summary>
        /// A byte written in clock W is sent with an underflow in W + 2, not with one in W + 1.
        /// </summary>
        /// <param name="early">
        /// Clocks from the write to an underflow.
        /// </param>
        /// <param name="counts">
        /// Whether that underflow is the first of the byte.
        /// </param>
        [TestCase(1, false)]
        [TestCase(2, true)]
        public void SerialOutput_FirstUnderflowThatCounts(int early, bool counts)
        {
            NewChip();
            Start(TimerA, 11, 0x51);
            RunTo(26 - early);
            _cia.WriteByte(SerialData, 0xFF);
            RunTo(60);
            Assert.That(_log, Does.Contain(counts ? "29 CNT 0" : "41 CNT 0"));
            Assert.That(_log.Contains("29 CNT 0"), Is.EqualTo(counts));
        }

        /// <summary>
        /// With a zero in the latch the underflows come in every clock. The port sees edges, so it sees one of them:
        /// CNT falls once, when the byte has reached the shift register, and never rises. That the port sees none is
        /// ruled out by cia-sdr-icr-0 and cia-sdr-icr-test2 of the C64 test programs: on a real machine, with 0 in the
        /// timer, the byte never ends and still the change to input gives the flag and the next change to output gives
        /// it again, which takes a counted bit and CNT low. The pin itself has not been measured.
        /// </summary>
        [Test]
        public void SerialOutput_UnderflowInEveryClock_OnlyOneIsSeen()
        {
            NewChip();
            Start(TimerA, 0, 0x51);
            RunTo(10);
            _cia.WriteByte(SerialData, 0x55);
            RunTo(100);
            Assert.That(_log, Is.EqualTo(new[] { "0 SP 0", "15 CNT 0" }));
            Assert.That(_cia.PeekByte(Interrupt) & 8, Is.Zero, "the byte does not end");
        }

        /// <summary>
        /// A byte written in input mode stays in the register and is not sent later either.
        /// </summary>
        [Test]
        public void SerialData_WrittenInInputMode_IsNeverSent()
        {
            NewChip();
            _cia.WriteByte(SerialData, 0x55);
            Start(TimerA, 3, 0x51);
            RunTo(200);
            Assert.That(_log, Is.EqualTo(new[] { "0 SP 0" }));
            Assert.That(_cia.ReadByte(SerialData), Is.EqualTo(0x55));
        }

        /// <summary>
        /// Turning the port round gives the flag when a byte had begun, and only then.
        /// </summary>
        /// <param name="bits">
        /// Bits sent before the change.
        /// </param>
        /// <param name="flag">
        /// Whether the flag comes.
        /// </param>
        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(7, true)]
        public void SerialDirection_Changed_EndsAByteThatHasBegun(int bits, bool flag)
        {
            NewChip();
            Start(TimerA, 11, 0x51);
            if (bits > 0)
            {
                _cia.WriteByte(SerialData, 0xFF);
                RunTo(14 + (24 * (bits - 1)) + 4);
            }
            _cia.WriteByte(ControlA, 0x01);
            RunTo(_clock + 10);
            Assert.That((_cia.PeekByte(Interrupt) & 8) != 0, Is.EqualTo(flag));
        }

        /// <summary>
        /// Output to input while CNT is low: the pin goes high and the port takes that for a bit, so the next change
        /// of direction gives a flag (cia-sdr-icr-test2 of the C64 test programs).
        /// </summary>
        [Test]
        public void SerialDirection_ChangedWhileCntIsLow_CountsOneBit()
        {
            NewChip();
            Start(TimerA, 11, 0x51);
            _cia.WriteByte(SerialData, 0xFF);
            RunTo(20);
            _cia.WriteByte(ControlA, 0x01);
            RunTo(30);
            Assert.That(_cia.ReadByte(Interrupt) & 8, Is.EqualTo(8), "the byte that was cut off");
            RunTo(40);
            Assert.That(_cia.ReadByte(Interrupt) & 8, Is.Zero);
            _cia.WriteByte(ControlA, 0x41);
            RunTo(50);
            Assert.That(_cia.ReadByte(Interrupt) & 8, Is.EqualTo(8), "the bit that came with the change");
        }

        // ── Serial port, input ──────────────────────────────────────────────

        /// <summary>
        /// SP is taken two clocks after the rising edge; the byte and its flag are there four clocks after the last one.
        /// CNT may be low again before SP is taken.
        /// </summary>
        [Test]
        public void SerialInput_TwoClocksForABit()
        {
            NewChip();
            for (int bit = 7; bit >= 0; bit--)
            {
                _cia.SetCntInput(false);
                RunTo(_clock + 1);
                _cia.SetSpInput(((0x96 >> bit) & 1) != 0);
                _cia.SetCntInput(true);
                RunTo(_clock + 1);
            }
            int lastEdge = _clock - 1;
            RunTo(lastEdge + 3);
            Assert.That(_cia.PeekByte(SerialData), Is.Zero);
            RunTo(lastEdge + 4);
            Assert.That(_cia.PeekByte(SerialData), Is.EqualTo(0x96));
            Assert.That(_cia.PeekByte(Interrupt), Is.EqualTo(8));
        }

        /// <summary>
        /// An edge that comes before the bit of the last one is taken is lost.
        /// </summary>
        [Test]
        public void SerialInput_SecondEdgeTooSoon_IsLost()
        {
            NewChip();
            int bits = 0;
            _cia.OnSerialBitInput += _ => bits++;
            for (int i = 0; i < 2; i++)
            {
                _cia.SetCntInput(false);
                _cia.SetCntInput(true);
                RunTo(_clock + 1);
            }
            RunTo(20);
            Assert.That(bits, Is.EqualTo(1));
        }

        // ── CNT and the timers ──────────────────────────────────────────────

        /// <summary>
        /// Sending, the chip sees its own CNT: timer B counts its rising edges, eight for a byte.
        /// </summary>
        [Test]
        public void TimerB_CountsTheChipsOwnCnt()
        {
            NewChip();
            Start(TimerB, 100, 0x21);
            Start(TimerA, 3, 0x51);
            _cia.WriteByte(SerialData, 0x00);
            RunTo(200);
            Assert.That(_cia.ReadByte(TimerB), Is.EqualTo(92));
        }

        // ── PC pin ──────────────────────────────────────────────────────────

        /// <summary>
        /// One pulse of one clock for each access to port B.
        /// </summary>
        /// <param name="device">
        /// The version.
        /// </param>
        /// <param name="late">
        /// Clocks from the access to the pulse.
        /// </param>
        /// <param name="write">
        /// Write and not read.
        /// </param>
        [TestCase(DeviceType.CIA6526R1, 1, false)]
        [TestCase(DeviceType.CIA6526R2, 1, true)]
        [TestCase(DeviceType.CIA8520, 3, false)]
        [TestCase(DeviceType.CIA8520, 3, true)]
        public void Pc_LowForOneClockAfterAnAccess(DeviceType device, int late, bool write)
        {
            NewChip(device);
            RunTo(10);
            AccessPortB(write);
            _cia.PeekByte(PortB);
            _cia.ReadByte(PortB - 1);
            RunTo(30);
            _cia.PeekByte(PortB);
            RunTo(40);
            Assert.That(_log, Is.EqualTo(new[] { $"{10 + late} PC 0", $"{11 + late} PC 1" }));
        }

        /// <summary>
        /// Accesses in two clocks in a row give one long pulse; with a clock between them the second gives none.
        /// </summary>
        /// <param name="gap">
        /// Clocks between the accesses.
        /// </param>
        /// <param name="expected">
        /// What the pin does.
        /// </param>
        [TestCase(1, "11 PC 0,13 PC 1")]
        [TestCase(2, "11 PC 0,12 PC 1")]
        [TestCase(3, "11 PC 0,12 PC 1,14 PC 0,15 PC 1")]
        public void Pc_TwoAccesses(int gap, string expected)
        {
            NewChip();
            RunTo(10);
            AccessPortB(write: true);
            RunTo(10 + gap);
            AccessPortB(write: true);
            RunTo(40);
            Assert.That(string.Join(",", _log), Is.EqualTo(expected));
        }

        private void AccessPortB(bool write)
        {
            if (write)
            {
                _cia.WriteByte(PortB, 0);
            }
            else
            {
                _cia.ReadByte(PortB);
            }
        }

        // ── Interrupt logic of the later chips ──────────────────────────────

        /// <summary>
        /// The clock of flag and pin in each version. Latch 5 without the load bit: the timer runs out in clock 7.
        /// </summary>
        /// <param name="device">
        /// The version.
        /// </param>
        /// <param name="flag">
        /// Clock of the flag.
        /// </param>
        /// <param name="pin">
        /// Clock of bit 7 and the pin.
        /// </param>
        [TestCase(DeviceType.CIA6526R1, 7, 8)]
        [TestCase(DeviceType.CIA6526R2, 7, 7)]
        [TestCase(DeviceType.CIA8520, 8, 8)]
        public void Interrupt_ClockOfFlagAndPin(DeviceType device, int flag, int pin)
        {
            NewChip(device);
            _cia.WriteByte(Interrupt, 0x81);
            Start(TimerA, 5, 0x09);
            for (int clock = 1; clock < 12; clock++)
            {
                RunTo(clock);
                int expected = (clock >= flag ? 0x01 : 0) | (clock >= pin ? 0x80 : 0);
                Assert.That(_cia.PeekByte(Interrupt), Is.EqualTo(expected), $"clock {clock}");
                Assert.That(_cia.FlagIrq, Is.EqualTo(clock >= pin), $"pin in clock {clock}");
            }
        }

        /// <summary>
        /// A 6526A read in the clock before the flag: the interrupt comes, its pin one clock later than bit 7.
        /// </summary>
        [Test]
        public void LaterInterrupt_ReadJustBeforeTheFlag_HoldsThePinForOneClock()
        {
            NewChip(DeviceType.CIA6526R2);
            _cia.WriteByte(Interrupt, 0x82);
            Start(TimerB, 5, 0x09);
            RunTo(6);
            Assert.That(_cia.ReadByte(Interrupt), Is.Zero);
            RunTo(7);
            Assert.That(_cia.PeekByte(Interrupt), Is.EqualTo(0x82), "and timer B keeps its flag");
            Assert.That(_cia.FlagIrq, Is.False);
            RunTo(8);
            Assert.That(_cia.FlagIrq, Is.True);
        }

        /// <summary>
        /// The bits that were read can be read once more in the next clock, and then they are gone. A source that
        /// comes in between stays.
        /// </summary>
        [Test]
        public void LaterInterrupt_ReadBits_ShowForOneMoreClock()
        {
            NewChip(DeviceType.CIA6526R2);
            _cia.WriteByte(Interrupt, 0x83);
            Start(TimerA, 5, 0x09);
            Start(TimerB, 6, 0x09);
            RunTo(7);
            Assert.That(_cia.ReadByte(Interrupt), Is.EqualTo(0x81));
            RunTo(8);
            Assert.That(_cia.PeekByte(Interrupt), Is.EqualTo(0x83));
            Assert.That(_cia.FlagIrq, Is.False);
            RunTo(9);
            Assert.That(_cia.PeekByte(Interrupt), Is.EqualTo(0x82));
            Assert.That(_cia.FlagIrq, Is.True);
        }

        // ── Outputs that are pulled low ─────────────────────────────────────

        /// <summary>
        /// All bits outputs and high, a part outside pulls pins 0 to 3 as a pressed key does. Port A of the first 6526
        /// reads the pull, port B does not (ciaports of the C64 test programs); with an 8520 it is the other way round,
        /// by the drivers of its ports (8520 specification 1.5.1). A pin connected to ground reads 0 always.
        /// </summary>
        /// <param name="device">
        /// The version.
        /// </param>
        /// <param name="register">
        /// Port register.
        /// </param>
        /// <param name="expected">
        /// What the read gives.
        /// </param>
        [TestCase(DeviceType.CIA6526R1, 0u, 0x70)]
        [TestCase(DeviceType.CIA6526R1, 1u, 0x7F)]
        [TestCase(DeviceType.CIA6526R2, 0u, 0x70)]
        [TestCase(DeviceType.CIA6526R2, 1u, 0x7F)]
        [TestCase(DeviceType.CIA8520, 0u, 0x7F)]
        [TestCase(DeviceType.CIA8520, 1u, 0x70)]
        public void Port_HighOutputPulledLow(DeviceType device, uint register, int expected)
        {
            NewChip(device);
            _cia.OnPortRead += (PortType port, ref byte value) => value = 0xF0;
            _cia.SetPortAInputMask(0x7F);
            _cia.SetPortBInputMask(0x7F);
            _cia.WriteByte(register, 0xFF);
            _cia.WriteByte(register + 2, 0xFF);
            Assert.That(_cia.ReadByte(register), Is.EqualTo(expected));
            _cia.Reset();
            Assert.That(_cia.ReadByte(register), Is.EqualTo(0x70), "an input, and still connected after the reset");
        }

        // ── Counter of the 8520 ─────────────────────────────────────────────

        /// <summary>
        /// The upper 12 bits change one clock after the lower ones.
        /// </summary>
        [Test]
        public void EventCounter_CarryTakesOneClock()
        {
            NewChip(DeviceType.CIA8520);
            _cia.SetTodInput(false);
            _cia.WriteByte(CountHigh, 0x12);
            _cia.WriteByte(CountMiddle, 0x3F);
            _cia.WriteByte(CountLow, 0xFF);
            RunTo(5);
            _cia.SetTodInput(true);
            Assert.That(Counter(), Is.EqualTo(0x123000));
            RunTo(6);
            Assert.That(Counter(), Is.EqualTo(0x124000));
        }

        private int Counter()
        {
            return (_cia.PeekByte(CountHigh) << 16) | (_cia.PeekByte(CountMiddle) << 8) | _cia.PeekByte(CountLow);
        }

        // ── Sleeping ────────────────────────────────────────────────────────

        /// <summary>
        /// One chip gets every clock; the other gets the clocks it sleeps through in one call, and is woken by what
        /// comes from outside. Registers, pins and events are the same in every clock.
        /// </summary>
        /// <param name="device">
        /// The version.
        /// </param>
        /// <param name="seed">
        /// Start of the random numbers.
        /// </param>
        [Test]
        public void Asleep_IsTheSameAsAwake([Values] DeviceType device, [Range(1, 20)] int seed)
        {
            const int Clocks = 60_000;
            Sleeper awake = new Sleeper(device, maySleep: false);
            Sleeper asleep = new Sleeper(device, maySleep: true);
            Random random = new Random(seed);
            int gap = seed % 4 == 0 ? 3 : seed * 10;
            int next = 1;
            for (int clock = 1; clock <= Clocks; clock++)
            {
                awake.PassClock();
                asleep.PassClock();
                if (--next == 0)
                {
                    next = random.Next(1, gap);
                    int action = random.Next(12);
                    int register = random.Next(16);
                    byte value = (byte)random.Next(256);
                    awake.Act(action, register, value);
                    asleep.Act(action, register, value);
                }
                if (awake.Seen != asleep.Seen)
                {
                    Assert.Fail($"clock {clock}: {awake.Last} awake, {asleep.Last} asleep");
                }
            }
            Assert.That(awake.Events, Is.GreaterThan(100));
            Assert.That(asleep.Calls, Is.LessThan(awake.Calls));
        }

        // A chip on its own small scheduler.
        private sealed class Sleeper
        {
            private readonly MOS6526 _cia;
            private readonly bool _maySleep;
            private long _due = 1;
            private long _passed;
            private long _now;

            public Sleeper(DeviceType device, bool maySleep)
            {
                _maySleep = maySleep;
                _cia = new MOS6526("sleeper", device);
                _cia.SetAddressRange(0, 15);
                _cia.SetTodPinRate(1000, 37);
                _cia.AttachWake(Wake, 1_000_000);
                _cia.OnInterruptChanged += level => Note("irq", level ? 1 : 0);
                _cia.OnCntOutput += level => Note("cnt", level ? 1 : 0);
                _cia.OnSpOutput += level => Note("sp", level ? 1 : 0);
                _cia.OnPcOutput += level => Note("pc", level ? 1 : 0);
                _cia.OnPortWrite += (port, value) => Note(port.ToString(), value);
                _cia.OnSerialOutput += value => Note("sent", value);
                _cia.OnSerialInput += value => Note("received", value);
                _cia.OnSerialBitInput += level => Note("bit", level ? 1 : 0);
            }

            public int Seen { get; private set; }

            public int Events { get; private set; }

            public long Calls { get; private set; }

            public string Last { get; private set; } = string.Empty;

            public void PassClock()
            {
                _now++;
                _passed++;
                if (_now < _due)
                {
                    return;
                }
                CatchUp();
                long quiet = _maySleep ? _cia.ClocksUntilWork() : 0;
                _due = quiet == IWakeableDevice.NoWorkUntilWoken ? long.MaxValue : _now + quiet + 1;
            }

            public void Act(int action, int register, byte value)
            {
                switch (action)
                {
                    case 0:
                    case 1:
                        Note("read", (register << 8) | _cia.ReadByte((uint)register));
                        break;
                    case 2:
                        Note("peek", (register << 8) | _cia.PeekByte((uint)register));
                        break;
                    case 3:
                        _cia.SetFlagInput(value < 128);
                        break;
                    case 4:
                    case 5:
                        _cia.SetSpInput((value & 2) != 0);
                        _cia.SetCntInput((value & 1) != 0);
                        break;
                    case 6:
                        _cia.SetTodInput(value < 128);
                        break;
                    case 7:
                    case 8:
                        _cia.WriteByte((uint)(4 + (register & 2)), value);
                        _cia.WriteByte((uint)(5 + (register & 2)), (byte)(value < 200 ? 0 : 1));
                        _cia.WriteByte((uint)(14 + ((register >> 1) & 1)), (byte)(value | 1));
                        break;
                    default:
                        _cia.WriteByte((uint)register, value);
                        break;
                }
            }

            private void Wake()
            {
                if (_passed != 0)
                {
                    CatchUp();
                }
                _due = _now + 1;
            }

            private void CatchUp()
            {
                long clocks = _passed;
                _passed = 0;
                Calls++;
                _cia.Clock(new SchedulerTick(0, 0, clocks));
            }

            private void Note(string what, int value)
            {
                Events++;
                Last = $"{_now} {what} {value:X}";
                Seen = (Seen * 31) + Hashed(what) + value + (int)_now;
            }

            private static int Hashed(string text)
            {
                int hash = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    hash = (hash * 31) + text[i];
                }
                return hash;
            }
        }
    }
}
