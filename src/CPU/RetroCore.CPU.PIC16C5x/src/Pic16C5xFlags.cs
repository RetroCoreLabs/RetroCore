//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Bits of the STATUS register, file 03h (DS30453D, Register 6-1, page 29).
    /// </summary>
    /// <remarks>
    /// TO and PD are active low: a 0 says that it happened. The NMOS parts have only C, DC and Z; their bits
    /// 3 to 7 "are defined as logic ones" (DS33013A, page 4-38).
    /// </remarks>
    [Flags]
    public enum StatusBits : byte
    {
        /// <summary>
        /// No bits set.
        /// </summary>
        None = 0,
        /// <summary>
        /// Bit 0 — Carry / Borrow (carry out of bit 7; an inverted borrow on subtraction).
        /// </summary>
        C = 1 << 0,
        /// <summary>
        /// Bit 1 — Digit Carry / Borrow (carry out of bit 3; an inverted borrow on subtraction).
        /// </summary>
        DC = 1 << 1,
        /// <summary>
        /// Bit 2 — Zero result.
        /// </summary>
        Z = 1 << 2,
        /// <summary>
        /// Bit 3 — Power-Down (/PD): 0 after SLEEP, 1 after power-up / CLRWDT.
        /// </summary>
        PD = 1 << 3,
        /// <summary>
        /// Bit 4 — Time-Out (/TO): 0 after a watchdog timeout, 1 after power-up / CLRWDT / SLEEP.
        /// </summary>
        TO = 1 << 4,
        /// <summary>
        /// Bit 5 — Program-page preselect PA0.
        /// </summary>
        PA0 = 1 << 5,
        /// <summary>
        /// Bit 6 — Program-page preselect PA1.
        /// </summary>
        PA1 = 1 << 6,
        /// <summary>
        /// Bit 7 — PA2, which no device uses; it can be written and read.
        /// </summary>
        PA2 = 1 << 7,
        /// <summary>
        /// Bits 7:5 — the three page bits, which a reset clears.
        /// </summary>
        PA = PA0 | PA1 | PA2
    }

    /// <summary>
    /// Bits of the OPTION register of the CMOS parts (DS30453D, Register 6-2, page 30).
    /// </summary>
    [Flags]
    public enum OptionBits : byte
    {
        /// <summary>
        /// No bits set.
        /// </summary>
        None = 0,
        /// <summary>
        /// Bit 0 — Prescaler rate select PS0.
        /// </summary>
        PS0 = 1 << 0,
        /// <summary>
        /// Bit 1 — Prescaler rate select PS1.
        /// </summary>
        PS1 = 1 << 1,
        /// <summary>
        /// Bit 2 — Prescaler rate select PS2.
        /// </summary>
        PS2 = 1 << 2,
        /// <summary>
        /// Bits 2:0 — the full prescaler rate field (Timer0: 1:2..1:256; WDT: 1:1..1:128).
        /// </summary>
        PS = PS0 | PS1 | PS2,
        /// <summary>
        /// Bit 3 — Prescaler assignment: 0 = Timer0, 1 = WDT.
        /// </summary>
        PSA = 1 << 3,
        /// <summary>
        /// Bit 4 — Timer0 source edge select: 0 = low→high, 1 = high→low.
        /// </summary>
        T0SE = 1 << 4,
        /// <summary>
        /// Bit 5 — Timer0 clock source: 0 = internal instruction cycle, 1 = T0CKI pin.
        /// </summary>
        T0CS = 1 << 5,
        /// <summary>
        /// All defined bits (bits 6-7 are unused) — the mask the OPTION instruction loads.
        /// </summary>
        Defined = T0CS | T0SE | PSA | PS
    }

    /// <summary>
    /// Bits of the configuration word of the CMOS parts, programmed together with the program and given here
    /// with <see cref="Pic16C5xCpu.SetConfig"/> (DS30453D, Registers 9-1 and 9-2, pages 44 and 45).
    /// </summary>
    [Flags]
    public enum ConfigBits : ushort
    {
        /// <summary>
        /// No bits set.
        /// </summary>
        None = 0,
        /// <summary>
        /// Bit 0 — Oscillator select FOSC0.
        /// </summary>
        FOSC0 = 1 << 0,
        /// <summary>
        /// Bit 1 — Oscillator select FOSC1.
        /// </summary>
        FOSC1 = 1 << 1,
        /// <summary>
        /// Bits 1:0 — the oscillator-select field (LP / XT / HS / RC). It changes nothing here.
        /// </summary>
        FOSC = FOSC0 | FOSC1,
        /// <summary>
        /// Bit 2 — Watchdog Timer Enable (WDTE).
        /// </summary>
        WDTE = 1 << 2
        // The bits above are code protection, which keeps a programmer from reading the program.
    }
}
