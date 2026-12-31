//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Motorola.PIA.MC6821;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The TimeMaster II H.O. of Applied Engineering: a clock with a battery, read through a 6821.
    /// </summary>
    /// <remarks>
    /// <para>Sources: the card's User Manual 1.2 (the digits and their numbers on page 21, the interrupts on page 22) and
    /// its ROM, revision 5.</para>
    /// <para>Port B of the 6821 asks: bits 0 to 3 are the number of a digit, bit 5 reads it and bit 4 holds the
    /// time still. Port A, bits 0 to 3, is the digit. Digit 15 is not one: with it the four interrupts, 1,024 in a second, every
    /// second, minute and hour, come through on CA1, CA2, CB1 and CB2.</para>
    /// <para>Switch 2 is open, the TimeMaster mode, which is the one that ProDOS knows; switch 4 is closed and switch 3
    /// open, so the interrupts are IRQ and never NMI. The clock starts with the time of the host and cannot be set: how the card writes
    /// a digit is not in these sources.</para>
    /// </remarks>
    public sealed class TimeMasterCard : IAppleIICard, ISchedulableDevice, IChipHost
    {
        /// <summary>The size of the ROM file. Its first half is empty.</summary>
        public const int RomSize = 0x1000;

        /// <summary>The rate of the fastest interrupt, and the clock of this card.</summary>
        public const int TicksPerSecond = 1024;

        // The program of the TimeMaster mode, at $Cn00 and at $C800. The one of the other mode is at $800.
        private const int RomStart = 0xC00;
        private const int RomMask = 0x3FF;

        private const byte DigitMask = 0x0F;
        private const byte Hold = 0x10;
        private const byte Read = 0x20;
        private const byte InterruptsThrough = Read | DigitMask;

        private const int SecondsPerMinute = 60;
        private const int SecondsPerHour = 3600;

        private readonly byte[] _rom;
        private readonly DateTime? _fixedStart;
        private readonly MC6821PIA _pia = new MC6821PIA(0, 4, "TimeMaster II 6821");
        private AppleIISlot? _slot;
        private DateTime _start;
        private long _ticks;
        private DateTime _held;
        private byte _portB;

        /// <summary>Makes the card.</summary>
        /// <param name="rom">Its ROM, revision 5.</param>
        /// <param name="start">The time when the power comes on; without it the time of the host.</param>
        /// <exception cref="ArgumentException">The ROM is not 4,096 bytes long.</exception>
        public TimeMasterCard(byte[] rom, DateTime? start = null)
        {
            if (rom.Length != RomSize) throw new ArgumentException("The ROM of the TimeMaster II H.O. has 4,096 bytes.", nameof(rom));
            _rom = rom;
            _fixedStart = start;
            _start = start ?? DateTime.Now;
            _pia.OnPortWrite += WritePort;
            _pia.OnPortRead += ReadPort;
            _pia.OnInterrupt += asserted => _slot?.SetIrq(asserted);
        }

        /// <inheritdoc/>
        public string Name => "TimeMaster II H.O.";

        /// <summary>None: see <see cref="PeekSlotPage"/>.</summary>
        public byte[]? SlotRom => null;

        /// <summary>None: see <see cref="ReadExpansion"/>.</summary>
        public byte[]? ExpansionRom => null;

        /// <inheritdoc/>
        public bool HasExpansion => true;

        // The time of the card: the machine's clock counts it, so a run repeats exactly.
        private DateTime Time => _start.AddTicks(_ticks * TimeSpan.TicksPerSecond / TicksPerSecond);

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            slot.Schedule(this, TicksPerSecond, Name);
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            if (_slot == null) return;
            _slot.Unschedule(this);
            _slot.SetIrq(false);
            _slot = null;
        }

        /// <inheritdoc/>
        public byte PeekSlotPage(byte offset, byte openBus) => _rom[RomStart + offset];

        /// <inheritdoc/>
        public byte ReadExpansion(int offset, byte openBus) => _rom[RomStart + (offset & RomMask)];

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus) => _pia.ReadByte((uint)(reg & 3));

        /// <inheritdoc/>
        public byte PeekIo(byte reg) => _pia.PeekByte((uint)(reg & 3));

        /// <summary>
        /// The 6821 of the card.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _pia };

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value) => _pia.WriteByte((uint)(reg & 3), value);

        /// <summary>The clock ran on its battery: it has the time of the host again.</summary>
        public void PowerOn()
        {
            _start = _fixedStart ?? DateTime.Now;
            _ticks = 0;
        }

        /// <summary>The RESET line goes to the 6821, which stops the interrupts (the manual, page 23). The clock goes on.</summary>
        public void Reset() => _pia.Reset();

        /// <summary>One tick of the clock, 1/1024 of a second.</summary>
        /// <param name="tick">The scheduler's tick.</param>
        public void Clock(in SchedulerTick tick)
        {
            _ticks++;
            if ((_portB & InterruptsThrough) != InterruptsThrough) return;
            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);
            if (_ticks % TicksPerSecond != 0) return;

            DateTime time = Time;
            int second = time.Minute * SecondsPerMinute + time.Second;
            _pia.SetControlLine(ControlPin.CA2, SignalEdge.HIGH_LOW);
            if (second % SecondsPerMinute == 0) _pia.SetControlLine(ControlPin.CB1, SignalEdge.HIGH_LOW);
            if (second % SecondsPerHour == 0) _pia.SetControlLine(ControlPin.CB2, SignalEdge.HIGH_LOW);
        }

        private void WritePort(PortType port, byte value)
        {
            if (port != PortType.PORT_B) return;
            if ((value & Hold) != 0 && (_portB & Hold) == 0) _held = Time;
            _portB = value;
        }

        private void ReadPort(PortType port, ref byte value)
        {
            if (port != PortType.PORT_A || (_portB & Read) == 0) return;
            DateTime time = (_portB & Hold) != 0 ? _held : Time;
            value = (byte)((value & ~DigitMask) | Digit(_portB & DigitMask, time));
        }

        // The manual, page 21. Sunday is day 0 of the week: the names in the ROM start with it.
        private static int Digit(int number, DateTime time) => number switch
        {
            0 => time.Second % 10,
            1 => time.Second / 10,
            2 => time.Minute % 10,
            3 => time.Minute / 10,
            4 => time.Hour % 10,
            5 => time.Hour / 10,
            6 => (int)time.DayOfWeek,
            7 => time.Day % 10,
            8 => time.Day / 10,
            9 => time.Month % 10,
            10 => time.Month / 10,
            11 => time.Year % 10,
            12 => time.Year / 10 % 10,
            _ => DigitMask,
        };
    }
}
