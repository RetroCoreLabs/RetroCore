//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.MMU.MOS6510
{
    // No class definition here, just the named delegate for the CPU I/O port.

    /// <summary>
    /// Raised when the 6510/8502 CPU I/O port output changes (a write to <c>$00</c>
    /// or <c>$01</c> that alters the driven bits). The host re-evaluates its PLA
    /// bank control from the new value.
    /// </summary>
    /// <param name="portValue">Effective $01 output (driven bits from the latch, input bits high).</param>
    public delegate void CpuPortOutputChanged(byte portValue);

    /// <summary>Called when the CPU writes one of the two port registers.</summary>
    /// <param name="register">0 for the direction register ($00), 1 for the data register ($01).</param>
    public delegate void CpuPortWritten(int register);
}
