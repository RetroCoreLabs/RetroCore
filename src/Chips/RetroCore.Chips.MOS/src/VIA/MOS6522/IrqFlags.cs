//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// The interrupt sources, as the Interrupt Flag Register (IFR) and the Interrupt Enable Register (IER) hold them.
    /// </summary>
    [Flags]
    public enum IrqFlags : byte
    {
        /// <summary>
        /// No flags set.
        /// </summary>
        None = 0,

        /// <summary>
        /// CA2 - bit 0.
        /// </summary>
        /// <remarks>
        /// Set by: active transition of the signal on the CA2 pin.
        /// Cleared by: reading or writing the A Port Output Register (ORA) using address 0001.
        /// </remarks>
        CA2 = 1 << 0,

        /// <summary>
        /// CA1 - bit 1.
        /// </summary>
        /// <remarks>
        /// Set by: active transition of the signal on the CA1 pin.
        /// Cleared by: reading or writing the A Port Output Register (ORA) using address 0001.
        /// </remarks>
        CA1 = 1 << 1,

        /// <summary>
        /// Shift register - bit 2.
        /// </summary>
        /// <remarks>
        /// Set by: completion of eight shifts.
        /// Cleared by: reading or writing the Shift Register.
        /// </remarks>
        ShiftRegister = 1 << 2,

        /// <summary>
        /// CB2 - bit 3.
        /// </summary>
        /// <remarks>
        /// Set by: active transition of the signal on the CB2 pin.
        /// Cleared by: reading or writing the B Port Output Register.
        /// </remarks>
        CB2 = 1 << 3,

        /// <summary>
        /// CB1 - bit 4.
        /// </summary>
        /// <remarks>
        /// Set by: active transition of the signal on the CB1 pin.
        /// Cleared by: reading or writing the B Port Output Register.
        /// </remarks>
        CB1 = 1 << 4,

        /// <summary>
        /// Timer 2 - bit 5.
        /// </summary>
        /// <remarks>
        /// Set by: time-out of Timer 2.
        /// Cleared by: reading the T2 low order counter, or writing the T2 high order counter.
        /// </remarks>
        Timer2 = 1 << 5,

        /// <summary>
        /// Timer 1 - bit 6.
        /// </summary>
        /// <remarks>
        /// Set by: time-out of Timer 1.
        /// Cleared by: reading the T1 low order counter, or writing the T1 high order latch.
        /// </remarks>
        Timer1 = 1 << 6,

        /// <summary>
        /// Bit 7 indicates the status of the IRQ output.
        /// </summary>
        /// <remarks>
        /// The IFR bit 7 is not a flag. Therefore, this bit is not directly cleared by writing a logic 1 into it. It can only
        /// be cleared by clearing all the flags in the register or by disabling all the active interrupts.
        /// </remarks>
        IrqBit7 = 1 << 7,

        /// <summary>
        /// All seven real flag bits (CA1/CA2/CB1/CB2/SR/T1/T2), without bit 7.
        /// </summary>
        AllSources = CA2 | CA1 | ShiftRegister | CB2 | CB1 | Timer2 | Timer1,
    }
}
