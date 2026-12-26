//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.PIT
{
    /// <summary>
    /// The four I/O registers of the Intel 8253 / 8254 PIT, as offsets from the base port.
    /// </summary>
    /// <remarks>
    /// A counter port reads the count (or, on the 8254, a latched status byte), one byte per
    /// read in the order the control word chose, so a read moves the LSB/MSB flip-flop on and
    /// uses up a latch: those reads have side effects. The count is a number, not bit fields,
    /// so the counter ports carry no bit decode; only the control word does (8254 data sheet,
    /// "Control Word Format").
    /// </remarks>
    public enum I8253Register
    {
        /// <summary>Counter 0 read/write port (system timer on the IBM PC).</summary>
        [Description("Counter 0 — 16-bit down counter (IBM PC system timer)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Counter0 = 0,

        /// <summary>Counter 1 read/write port (DRAM-refresh timer on the IBM PC).</summary>
        [Description("Counter 1 — 16-bit down counter (IBM PC DRAM refresh)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Counter1 = 1,

        /// <summary>Counter 2 read/write port (PC-speaker tone generator on the IBM PC).</summary>
        [Description("Counter 2 — 16-bit down counter (IBM PC speaker tone)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Counter2 = 2,

        /// <summary>Control-word register (write-only) — selects counter, read/load order, mode and BCD.</summary>
        [Description("Control word — counter select + read/load + mode + BCD (write-only)")]
        [ChipRegisterBits(typeof(PitControlBits), Access = RegisterAccess.WriteOnly)]
        ControlWord = 3,
    }

    /// <summary>
    /// Field layout of the 8253 control word. The fields are multi-bit groups; the
    /// masks below name each group for the chip browser's decode.
    /// </summary>
    [Flags]
    public enum PitControlBits : byte
    {
        /// <summary>Bit 0 — counting format: 0 = binary (16-bit), 1 = BCD (4 decades).</summary>
        [Description("BCD: 0 = binary 16-bit, 1 = BCD 4-decade")]
        Bcd = 0x01,

        /// <summary>Bits 1-3 — operating mode 0-5.</summary>
        [Description("Mode select (bits 1-3): 0-5")]
        Mode = 0x0E,

        /// <summary>Bits 4-5 — read/load order: 00 latch, 01 LSB, 10 MSB, 11 LSB then MSB.</summary>
        [Description("Read/load (bits 4-5): 0 latch, 1 LSB, 2 MSB, 3 LSB+MSB")]
        ReadLoad = 0x30,

        /// <summary>Bits 6-7 — select counter 0/1/2 (11 is illegal / read-back on the 8254).</summary>
        [Description("Select counter (bits 6-7): 0=C0, 1=C1, 2=C2, 3=illegal")]
        SelectCounter = 0xC0,
    }

    /// <summary>Counter-select field (bits 6-7) of the control word, masked in place.</summary>
    [Flags]
    public enum CounterSelect : byte
    {
        /// <summary>Select counter 0.</summary>
        Counter0 = 0b00 << 6,

        /// <summary>Select counter 1.</summary>
        Counter1 = 0b01 << 6,

        /// <summary>Select counter 2.</summary>
        Counter2 = 0b10 << 6,

        /// <summary>Mask covering the counter-select field.</summary>
        CounterSelectMask = 0b11 << 6,
    }

    /// <summary>Read/load order field (bits 4-5) of the control word, masked in place.</summary>
    public enum ReadLoad : byte
    {
        /// <summary>Counter-latch command (00).</summary>
        Latch = 0b00 << 4,

        /// <summary>Read/load least-significant byte only (01).</summary>
        Lsb = 0b01 << 4,

        /// <summary>Read/load most-significant byte only (10).</summary>
        Msb = 0b10 << 4,

        /// <summary>Read/load LSB then MSB (11).</summary>
        LsbMsb = 0b11 << 4,

        /// <summary>Mask covering the read/load field.</summary>
        ReadLoadMask = 0b11 << 4,
    }

    /// <summary>Operating-mode field (bits 1-3) of the control word, masked in place.</summary>
    public enum Mode : byte
    {
        /// <summary>Mode 0 — interrupt on terminal count.</summary>
        Mode0 = 0b000 << 1,

        /// <summary>Mode 1 — hardware-retriggerable one-shot.</summary>
        Mode1 = 0b001 << 1,

        /// <summary>Mode 2 — rate generator (divide-by-N).</summary>
        Mode2 = 0b010 << 1,

        /// <summary>Mode 3 — square-wave generator.</summary>
        Mode3 = 0b011 << 1,

        /// <summary>Mode 4 — software-triggered strobe.</summary>
        Mode4 = 0b100 << 1,

        /// <summary>Mode 5 — hardware-triggered strobe.</summary>
        Mode5 = 0b101 << 1,

        /// <summary>Mask covering the mode field.</summary>
        ModeMask = 0b111 << 1,
    }

    /// <summary>Counting-format field (bit 0) of the control word.</summary>
    public enum BCDMode : byte
    {
        /// <summary>Binary 16-bit counting.</summary>
        BinaryCounter = 0,

        /// <summary>BCD (four-decade) counting.</summary>
        BinaryCodedDecimalCounter = 1,

        /// <summary>Mask covering the BCD bit.</summary>
        BCDMask = 0b1,
    }

    /// <summary>Decoded counter-select value taken from control-word bits 6-7.</summary>
    internal enum SelectCounter
    {
        /// <summary>Counter 0 selected.</summary>
        SelectCounter0,

        /// <summary>Counter 1 selected.</summary>
        SelectCounter1,

        /// <summary>Counter 2 selected.</summary>
        SelectCounter2,

        /// <summary>Illegal selection (bits 6-7 = 11).</summary>
        Illegal,
    }
}
