//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// A CIA after reset, with its own count of clocks, for the tests in the files that start with Cia.
    /// In each clock the chip runs first and the processor's access of that clock comes after it. A pin
    /// that a test moves in clock E is moved after the chip has run clock E, and after the processor's access.
    /// </summary>
    internal sealed class CiaTestChip
    {
        /// <summary>
        /// Port A, pins on reading and the output latch on writing.
        /// </summary>
        public const uint PortA = 0x0;
        /// <summary>
        /// Port B.
        /// </summary>
        public const uint PortB = 0x1;
        /// <summary>
        /// Direction of port A, 1 = output.
        /// </summary>
        public const uint DirectionA = 0x2;
        /// <summary>
        /// Direction of port B.
        /// </summary>
        public const uint DirectionB = 0x3;
        /// <summary>
        /// Timer A, low byte; the high byte follows it.
        /// </summary>
        public const uint TimerA = 0x4;
        /// <summary>
        /// Timer B, low byte; the high byte follows it.
        /// </summary>
        public const uint TimerB = 0x6;
        /// <summary>
        /// Tenths of the time of day; low byte of the counter of an 8520.
        /// </summary>
        public const uint Tenths = 0x8;
        /// <summary>
        /// Seconds; middle byte of the counter of an 8520.
        /// </summary>
        public const uint Seconds = 0x9;
        /// <summary>
        /// Minutes; high byte of the counter of an 8520.
        /// </summary>
        public const uint Minutes = 0xA;
        /// <summary>
        /// Hours; not connected in an 8520.
        /// </summary>
        public const uint Hours = 0xB;
        /// <summary>
        /// Serial data.
        /// </summary>
        public const uint SerialData = 0xC;
        /// <summary>
        /// Interrupt flags on reading, mask on writing.
        /// </summary>
        public const uint Interrupt = 0xD;
        /// <summary>
        /// Control register A.
        /// </summary>
        public const uint ControlA = 0xE;
        /// <summary>
        /// Control register B.
        /// </summary>
        public const uint ControlB = 0xF;

        /// <summary>
        /// Interrupt bit of timer A.
        /// </summary>
        public const byte FromTimerA = 0x01;
        /// <summary>
        /// Interrupt bit of timer B.
        /// </summary>
        public const byte FromTimerB = 0x02;
        /// <summary>
        /// Interrupt bit of the alarm.
        /// </summary>
        public const byte FromAlarm = 0x04;
        /// <summary>
        /// Interrupt bit of the serial port.
        /// </summary>
        public const byte FromSerial = 0x08;
        /// <summary>
        /// Interrupt bit of the FLAG pin.
        /// </summary>
        public const byte FromFlagPin = 0x10;

        /// <summary>
        /// Clocks after which every change of a control register, a mask or an alarm has gone through.
        /// </summary>
        public const int Settle = 12;

        /// <summary>
        /// The chip compares time and alarm once in so many clocks, by a divider that never stops (study of the
        /// 8521R1, section 14g).
        /// </summary>
        public const int AlarmLooks = 4;

        /// <summary>
        /// Makes a chip and resets it.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        public CiaTestChip(DeviceType part = DeviceType.CIA6526R1)
        {
            Part = part;
            Chip = new MOS6526("CIA-Test", part);
            Chip.SetAddressRange(0x0000, 0x000F);
            Chip.Reset();
            Chip.OnInterruptChanged += level =>
            {
                LineLow = level;
                LineChanges++;
                LineChangedAt = Now;
            };
        }

        // A source that is to come by itself, and the clock at whose end it does.
        private byte _later;
        private long _laterClock;

        /// <summary>
        /// The chip itself.
        /// </summary>
        public MOS6526 Chip { get; }

        /// <summary>
        /// Which chip it is.
        /// </summary>
        public DeviceType Part { get; }

        /// <summary>
        /// Number of the present clock.
        /// </summary>
        public long Now { get; private set; }

        /// <summary>
        /// True while the interrupt pin is pulled low.
        /// </summary>
        public bool LineLow { get; private set; }

        /// <summary>
        /// How often the interrupt pin has changed.
        /// </summary>
        public int LineChanges { get; private set; }

        /// <summary>
        /// Clock of the last change of the interrupt pin.
        /// </summary>
        public long LineChangedAt { get; private set; }

        /// <summary>
        /// Lets clocks go by.
        /// </summary>
        /// <param name="clocks">
        /// How many.
        /// </param>
        public void Run(int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                if (_later != 0 && Now == _laterClock)
                {
                    byte source = _later;
                    _later = 0;
                    Fire(source);
                }
                Now++;
                Chip.Tick();
            }
        }

        /// <summary>
        /// Goes on to a clock that has not been yet.
        /// </summary>
        /// <param name="clock">
        /// Number of the clock.
        /// </param>
        public void RunTo(long clock)
        {
            Assert.That(clock, Is.GreaterThanOrEqualTo(Now), "the test asks for a clock that is over");
            Run((int)(clock - Now));
        }

        /// <summary>
        /// The processor reads a register in the present clock.
        /// </summary>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public byte Read(uint register) => Chip.ReadByte(register);

        /// <summary>
        /// Looks at a register without an effect on the chip.
        /// </summary>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public byte Peek(uint register) => Chip.PeekByte(register);

        /// <summary>
        /// The processor writes a register in the present clock.
        /// </summary>
        /// <param name="register">
        /// Register number.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void Write(uint register, int value) => Chip.WriteByte(register, (byte)value);

        /// <summary>
        /// The 16 bits of a timer's counter.
        /// </summary>
        /// <param name="timer">
        /// <see cref="TimerA"/> or <see cref="TimerB"/>.
        /// </param>
        /// <returns>
        /// The count.
        /// </returns>
        public int Counter(uint timer) => Chip.ReadByte(timer) | (Chip.ReadByte(timer + 1) << 8);

        /// <summary>
        /// Writes a timer's latch, low byte first.
        /// </summary>
        /// <param name="timer">
        /// <see cref="TimerA"/> or <see cref="TimerB"/>.
        /// </param>
        /// <param name="value">
        /// The 16 bits.
        /// </param>
        public void SetLatch(uint timer, int value)
        {
            Write(timer, value);
            Write(timer + 1, value >> 8);
        }

        /// <summary>
        /// Writes a stopped timer's latch, high byte first, so that the counter gets another value: the high byte
        /// loads the counter, the low byte some clocks after it does not.
        /// </summary>
        /// <param name="timer">
        /// <see cref="TimerA"/> or <see cref="TimerB"/>.
        /// </param>
        /// <param name="value">
        /// The 16 bits; the low byte is not the one the latch had.
        /// </param>
        public void SetLatchOnly(uint timer, int value)
        {
            Write(timer + 1, value >> 8);
            Run(Settle);
            Write(timer, value);
        }

        /// <summary>
        /// The control register of a timer.
        /// </summary>
        /// <param name="timer">
        /// <see cref="TimerA"/> or <see cref="TimerB"/>.
        /// </param>
        /// <returns>
        /// Register number.
        /// </returns>
        public static uint ControlOf(uint timer) => timer == TimerA ? ControlA : ControlB;

        /// <summary>
        /// The interrupt bit of a timer.
        /// </summary>
        /// <param name="timer">
        /// <see cref="TimerA"/> or <see cref="TimerB"/>.
        /// </param>
        /// <returns>
        /// The bit.
        /// </returns>
        public static byte FlagOf(uint timer) => timer == TimerA ? FromTimerA : FromTimerB;

        /// <summary>
        /// Writes the four time registers, hours first; with bit 7 of control B set they are the alarm.
        /// </summary>
        /// <param name="hours">
        /// Hours as the register has them.
        /// </param>
        /// <param name="minutes">
        /// Minutes.
        /// </param>
        /// <param name="seconds">
        /// Seconds.
        /// </param>
        /// <param name="tenths">
        /// Tenths.
        /// </param>
        public void SetTime(int hours, int minutes, int seconds, int tenths)
        {
            Write(Hours, hours);
            Write(Minutes, minutes);
            Write(Seconds, seconds);
            Write(Tenths, tenths);
        }

        /// <summary>
        /// Reads the time in one number, hours in the top byte. Freezes and lets go again.
        /// </summary>
        /// <returns>
        /// Hours, minutes, seconds, tenths.
        /// </returns>
        public uint ReadTime()
        {
            uint time = (uint)Read(Hours) << 24;
            time |= (uint)Read(Minutes) << 16;
            time |= (uint)Read(Seconds) << 8;
            return time | Read(Tenths);
        }

        /// <summary>
        /// Writes the counter (or, with bit 7 of control B set, the alarm) of an 8520, high byte first.
        /// </summary>
        /// <param name="value">
        /// 24 bits.
        /// </param>
        public void SetCount(int value)
        {
            Write(Minutes, value >> 16);
            Write(Seconds, value >> 8);
            Write(Tenths, value);
        }

        /// <summary>
        /// Reads the counter of an 8520, high byte first.
        /// </summary>
        /// <returns>
        /// 24 bits.
        /// </returns>
        public int ReadCount()
        {
            int value = Read(Minutes) << 16;
            value |= Read(Seconds) << 8;
            return value | Read(Tenths);
        }

        /// <summary>
        /// Writes the alarm and leaves bit 7 of control B at 0.
        /// </summary>
        /// <param name="value">
        /// For an 8520 the 24 bits, else hours, minutes, seconds and tenths, a byte each.
        /// </param>
        public void SetAlarm(uint value)
        {
            Write(ControlB, 0x80);
            if (Part == DeviceType.CIA8520)
            {
                SetCount((int)value);
            }
            else
            {
                SetTime((int)(value >> 24), (int)(value >> 16), (int)(value >> 8), (int)value);
            }
            Write(ControlB, 0x00);
        }

        /// <summary>
        /// Rising edges on the TOD pin of an 8520, slow enough for a chip that looks at it now and then.
        /// </summary>
        /// <param name="count">
        /// How many.
        /// </param>
        public void PulseTod(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Chip.SetTodInput(false);
                Run(8);
                Chip.SetTodInput(true);
                Run(8);
            }
        }

        /// <summary>
        /// Clocks bits in from outside, bit 7 first. SP changes four clocks before the rising edge and stays
        /// four clocks after it.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="bits">
        /// How many of its bits.
        /// </param>
        /// <returns>
        /// Clock of the last rising edge.
        /// </returns>
        public long ReceiveBits(int value, int bits)
        {
            long edge = Now;
            for (int i = 0; i < bits; i++)
            {
                Chip.SetCntInput(false);
                Chip.SetSpInput(((value << i) & 0x80) != 0);
                Run(4);
                Chip.SetCntInput(true);
                edge = Now;
                if (i < bits - 1)
                {
                    Run(4);
                }
            }
            return edge;
        }

        /// <summary>
        /// Gets everything ready for an interrupt source, so that only <see cref="Fire"/> is left to do.
        /// </summary>
        /// <param name="source">
        /// Its interrupt bit.
        /// </param>
        public void Prepare(byte source)
        {
            switch (source)
            {
                case FromTimerA:
                    SetLatch(TimerA, 9);
                    break;
                case FromTimerB:
                    SetLatch(TimerB, 9);
                    break;
                case FromAlarm:
                    SetAlarm(5);
                    break;
                case FromSerial:
                    ReceiveBits(0x5A, 7);
                    Run(4);
                    Chip.SetCntInput(false);
                    break;
                default:
                    Chip.SetFlagInput(true);
                    break;
            }
            Run(Settle);
        }

        /// <summary>
        /// Makes a prepared source come, within the next 12 clocks.
        /// </summary>
        /// <param name="source">
        /// Its interrupt bit.
        /// </param>
        public void Fire(byte source)
        {
            switch (source)
            {
                case FromTimerA:
                    Write(ControlA, 0x09);
                    break;
                case FromTimerB:
                    Write(ControlB, 0x09);
                    break;
                case FromAlarm when Part == DeviceType.CIA8520:
                    SetCount(5);
                    break;
                case FromAlarm:
                    SetTime(0, 0, 0, 5);
                    break;
                case FromSerial:
                    Chip.SetCntInput(true);
                    break;
                default:
                    Chip.SetFlagInput(false);
                    break;
            }
        }

        /// <summary>
        /// Makes a prepared source come by itself while the clocks go by, at the end of a clock some time ahead.
        /// </summary>
        /// <param name="source">
        /// Its interrupt bit.
        /// </param>
        /// <param name="clocks">
        /// Clocks from now.
        /// </param>
        /// <returns>
        /// The clock in which its flag can first be seen, if nobody reads the register.
        /// </returns>
        public long FireLater(byte source, int clocks)
        {
            _later = source;
            _laterClock = Now + clocks;
            return _laterClock + ClocksToFlag(Part, source, (int)(_laterClock % AlarmLooks));
        }

        /// <summary>
        /// Clocks from <see cref="Fire"/> to the clock in which the flag can first be seen, measured on a chip of
        /// its own that nobody reads. Where the clock itself is known from a document, other tests check it.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="source">
        /// The interrupt bit.
        /// </param>
        /// <param name="phase">
        /// The clock of <see cref="Fire"/> modulo <see cref="AlarmLooks"/>: how long the alarm takes depends on it.
        /// </param>
        /// <returns>
        /// Number of clocks.
        /// </returns>
        public static int ClocksToFlag(DeviceType part, byte source, int phase)
        {
            CiaTestChip cia = new CiaTestChip(part);
            cia.Prepare(source);
            while (cia.Now % AlarmLooks != phase)
            {
                cia.Run(1);
            }
            Assert.That(cia.Peek(Interrupt) & source, Is.Zero, "too early");
            cia.Fire(source);
            for (int clocks = 1; clocks < 100; clocks++)
            {
                cia.Run(1);
                if ((cia.Peek(Interrupt) & source) != 0)
                {
                    return clocks;
                }
            }
            Assert.That(false, $"source ${source:X2} never came");
            return 0;
        }
    }
}
