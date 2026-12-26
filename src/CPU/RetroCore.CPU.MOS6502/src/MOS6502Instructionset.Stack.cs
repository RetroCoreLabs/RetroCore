//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Stack instruction category — <c>PHA / PLA / PHP / PLP</c> plus the 65C02
    /// additions <c>PHX / PHY / PLX / PLY</c>. All rely on the
    /// <see cref="MOS6502Instructionset.Push"/> / <see cref="MOS6502Instructionset.Pop"/>
    /// pipeline helpers so the stack-pointer wrap behaviour is shared.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>PHA — Push Accumulator.</summary>
        internal void PHA()
        {
            Push(_regs.State.A);
        }

        /// <summary>PLA — Pull Accumulator. Z / N flags updated from the popped value.</summary>
        internal void PLA()
        {
            SetA(Pop());
        }

        /// <summary>
        /// PHP — Push Processor Status. Temporarily sets the B bit in the pushed copy
        /// (B is not a true hardware latch; it only lives in the stack image), then
        /// restores the stored B flag.
        /// </summary>
        internal void PHP()
        {
            bool bsave = _regs.State.B;

            _regs.State.B = true;
            Push(_regs.GetStatusRegister());

            _regs.State.B = bsave;
        }

        /// <summary>PLP — Pull Processor Status. Popped status byte drives every flag (bit 5 is silicon-hardwired high and ignored on input).</summary>
        internal void PLP()
        {
            byte flags = Pop();
            _regs.SetStatusRegister(flags);
        }

        // ── 65C02 additions ───────────────────────────────────────────────────

        /// <summary>PHX — 65C02. Push X register.</summary>
        internal void PHX()
        {
            Push(_regs.State.X);
        }

        /// <summary>PHY — 65C02. Push Y register.</summary>
        internal void PHY()
        {
            Push(_regs.State.Y);
        }

        /// <summary>PLX — 65C02. Pull X register. Z / N flags updated from the popped value.</summary>
        internal void PLX()
        {
            SetX(Pop());
        }

        /// <summary>PLY — 65C02. Pull Y register. Z / N flags updated from the popped value.</summary>
        internal void PLY()
        {
            SetY(Pop());
        }
    }
}
