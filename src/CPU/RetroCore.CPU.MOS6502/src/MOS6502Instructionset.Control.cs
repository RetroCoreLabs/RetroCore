//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Control / flag-manipulation / register-transfer category — status-register
    /// bit manipulation (<c>CLC / SEC / CLI / SEI / CLD / SED / CLV</c>), the register
    /// transfer family (<c>TAX / TXA / TAY / TYA / TSX / TXS</c>), <c>NOP</c> with
    /// the legacy multi-byte NOP cycle-penalty handling, and the CPU-halt <c>JAM</c>
    /// opcode used by the 81 NMOS illegals.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>
        /// NOP — No Operation.
        /// </summary>
        /// <remarks>
        /// The 4-cycle multi-byte NOPs (<c>$1C / $3C / $5C / $7C / $DC / $FC</c>) take one more
        /// cycle when their AbsoluteX address crosses a page, as a read does; the addressing mode
        /// already adds that cycle, so nothing is added here. The legacy port added a cycle on
        /// every one of them, page cross or not, which SingleStepTests/65x02 shows is wrong
        /// (2026-11-01).
        /// </remarks>
        internal void NOP()
        {
        }

        // ── Status-register bit manipulation ──────────────────────────────────

        internal void SEC() => _regs.State.C = true;
        internal void CLC() => _regs.State.C = false;
        internal void SED() => _regs.State.D = true;
        internal void CLD() => _regs.State.D = false;
        internal void SEI() => _regs.State.I = true;
        internal void CLI() => _regs.State.I = false;
        internal void CLV() => _regs.State.V = false;

        // ── Register transfers ────────────────────────────────────────────────

        /// <summary>TAX — Transfer Accumulator to X; updates N / Z.</summary>
        internal void TAX() => SetX(_regs.State.A);

        /// <summary>TAY — Transfer Accumulator to Y; updates N / Z.</summary>
        internal void TAY() => SetY(_regs.State.A);

        /// <summary>TSX — Transfer Stack Pointer to X; updates N / Z.</summary>
        internal void TSX() => SetX(_regs.State.SP);

        /// <summary>TXA — Transfer X to Accumulator; updates N / Z.</summary>
        internal void TXA() => SetA(_regs.State.X);

        /// <summary>TYA — Transfer Y to Accumulator; updates N / Z.</summary>
        internal void TYA() => SetA(_regs.State.Y);

        /// <summary>TXS — Transfer X to Stack Pointer. Does NOT update flags (silicon quirk).</summary>
        internal void TXS() => _regs.State.SP = _regs.State.X;

        // ── CPU halt (used by NMOS illegals $02 / $12 / $22 / $32 / $42 / $52 / $62 / $72 / $92 / $B2 / $D2 / $F2) ──

        /// <summary>
        /// JAM — "Jam" the CPU. Halts execution until reset. Legacy observation: the
        /// data bus would be pulled to $FF on real silicon, but we simply latch
        /// <see cref="StopMode.STOP"/> on <see cref="CpuState6502.stopMode"/> so the
        /// ExecuteOne loop stops retiring instructions.
        /// </summary>
        internal void JAM()
        {
            _regs.State.stopMode |= StopMode.STOP;
        }
    }
}
