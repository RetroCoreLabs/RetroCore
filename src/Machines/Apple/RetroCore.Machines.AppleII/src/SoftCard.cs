//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.CPU.Z80;

namespace RetroCore.Machines.AppleII
{
    /// <summary>The SoftCard of Microsoft: a Z80 that takes the bus of the Apple II and runs CP/M.</summary>
    /// <remarks>
    /// <para>Sources: SoftCard manual, volume 2, part 2, chapter 3 "Hardware Description", and the drawing of the card by
    /// P. Schaefer, 18 September 1993.</para>
    /// <para>A write to the card's page <c>$Cn00</c> stops the 6502 and starts the Z80. The next write there, which the
    /// Z80 does itself, stops the Z80 and lets the 6502 go on. RESET gives the bus to the 6502 and resets the Z80. The Z80
    /// goes on where it stopped, and so does the 6502.</para>
    /// <para>The four switches are off, as the manual wants them for CP/M: the addresses are moved
    /// (<see cref="SoftCardBus"/>), and the interrupts of the Apple do not reach the Z80. The 6502 takes them when it has the
    /// bus again.</para>
    /// </remarks>
    public sealed class SoftCard : IAppleIICard, IAppleIIProcessor
    {
        /// <summary>The clock of the Z80: two pulses in each clock of the 6502 (manual, "Timing Scheme": 2.041 MHz).</summary>
        public const double ClockHz = AppleIIClock.CpuHz * 2;

        private CpuZ80? _cpu;
        private AppleIISlot? _slot;
        private bool _on;
        private int _halfClock;     // a Z80 clock that is not yet a whole one of the 6502

        /// <inheritdoc/>
        public string Name => "SoftCard";

        /// <summary>None: the page is the switch between the processors.</summary>
        public byte[]? SlotRom => null;

        /// <inheritdoc/>
        public byte[]? ExpansionRom => null;

        /// <inheritdoc/>
        public string CpuName => "z80";

        /// <summary>The Z80. It is there while the card is in a slot.</summary>
        public CpuZ80 Z80 => _cpu ?? throw new InvalidOperationException("The SoftCard is not in a slot.");

        /// <inheritdoc/>
        CpuBase IAppleIIProcessor.Cpu => Z80;

        /// <summary>Whether the Z80 has the bus. The card shows it with a red lamp.</summary>
        public bool IsOn => _on;

        /// <inheritdoc/>
        public void PlugIn(AppleIISlot slot)
        {
            _slot = slot;
            _cpu = new SoftCardProcessor(new SoftCardBus(slot.Bus)) { ClockSpeed = (float)ClockHz };
        }

        /// <inheritdoc/>
        public void PullOut()
        {
            Switch(false);
            _slot = null;
        }

        /// <inheritdoc/>
        public int ExecuteOne()
        {
            int clocks = Z80.ExecuteOne() + _halfClock;
            _halfClock = clocks & 1;
            return clocks >> 1;
        }

        /// <inheritdoc/>
        public byte ReadIo(byte reg, byte openBus) => openBus;

        /// <inheritdoc/>
        public byte PeekIo(byte reg) => 0;

        /// <inheritdoc/>
        public void WriteIo(byte reg, byte value) { }

        /// <inheritdoc/>
        public void WriteSlotPage(byte offset, byte value) => Switch(!_on);

        /// <inheritdoc/>
        public void Reset()
        {
            Switch(false);
            _halfClock = 0;
            _cpu?.Reset();
        }

        private void Switch(bool on)
        {
            if (_on == on || _slot == null) return;
            _on = on;
            if (on) _slot.TakeBus(this);
            else _slot.GiveBusBack();
        }
    }
}
