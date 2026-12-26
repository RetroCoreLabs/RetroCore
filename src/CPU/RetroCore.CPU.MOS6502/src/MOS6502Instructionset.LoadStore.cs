//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Load / Store instruction category — <c>LDA / LDX / LDY / STA / STX / STY</c>.
    /// Ported verbatim from legacy <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs</c>
    /// with only the register surface rewritten (<c>regs.A</c> → <c>_regs.State.A</c>,
    /// <c>regs.SetA(...)</c> → <c>SetA(...)</c>).
    /// </summary>
    public partial class MOS6502Instructionset
    {
        internal void LDA()
        {
            SetA(_regs.FetchedValue);
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        internal void STA()
        {
            store(_regs.State.A);
        }

        internal void LDX()
        {
            SetX(_regs.FetchedValue);
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        internal void STX()
        {
            store(_regs.State.X);
        }

        internal void LDY()
        {
            SetY(_regs.FetchedValue);
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        internal void STY()
        {
            store(_regs.State.Y);
        }
    }
}
