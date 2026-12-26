//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Logical / bit-manipulation / shift + rotate category — <c>AND / ORA / EOR /
    /// BIT / ASL / LSR / ROL / ROR</c>. All shift / rotate handlers preserve the
    /// legacy pre-write-back behaviour so C64 IO devices observe the same bus cycle
    /// pattern the silicon produces.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>AND — bitwise AND accumulator with memory.</summary>
        internal void AND()
        {
            SetA(_regs.State.A & _regs.FetchedValue);
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        /// <summary>ORA — bitwise OR accumulator with memory.</summary>
        internal void ORA()
        {
            SetA(_regs.State.A | _regs.FetchedValue);
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        /// <summary>EOR — bitwise exclusive-OR accumulator with memory.</summary>
        internal void EOR()
        {
            SetA(_regs.State.A ^ _regs.FetchedValue);
            // No cycle is added here: the table holds the full count and the addressing mode adds
            // the page-cross cycle (checked against SingleStepTests/65x02, 2026-11-01).
        }

        /// <summary>
        /// ASL — Arithmetic Shift Left. Shifts the operand left by 1; bit 7 → C, 0 shifted in.
        /// Legacy pre-write-back (write the read byte back to memory before the shift result)
        /// preserved for IO-device side-effect compatibility.
        /// </summary>
        internal void ASL()
        {
            _regs.State.C = (_regs.FetchedValue & 0x80) != 0;

            store(_regs.FetchedValue);   // Pre-write the read byte back (matters for IO devices).

            byte calculated = (byte)(_regs.FetchedValue << 1);
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;

            store(calculated);
        }

        /// <summary>LSR — Logical Shift Right. Bit 0 → C, 0 shifted in at the top. Pre-write-back preserved.</summary>
        internal void LSR()
        {
            _regs.State.C = (_regs.FetchedValue & 0x01) != 0;

            store(_regs.FetchedValue);

            byte calculated = (byte)(_regs.FetchedValue >> 1);
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;

            store(calculated);
        }

        /// <summary>ROL — Rotate Left through carry. Bit 7 → C, old C → bit 0. Pre-write-back preserved.</summary>
        internal void ROL()
        {
            byte calculated = (byte)((_regs.FetchedValue << 1) | (_regs.State.C ? 1 : 0));

            store(_regs.FetchedValue);

            _regs.State.C = (_regs.FetchedValue & 0x80) != 0;
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;

            store(calculated);
        }

        /// <summary>ROR — Rotate Right through carry. Bit 0 → C, old C → bit 7. Pre-write-back preserved.</summary>
        internal void ROR()
        {
            byte calculated = (byte)((_regs.FetchedValue >> 1) | (_regs.State.C ? 0x80 : 0));

            store(_regs.FetchedValue);

            _regs.State.C = (_regs.FetchedValue & 0x01) != 0;
            _regs.State.Z = calculated == 0;
            _regs.State.N = (calculated & 0x80) != 0;

            store(calculated);
        }

        /// <summary>
        /// BIT — Bit Test. Tests bits in memory against accumulator. Z = A AND operand == 0;
        /// N = operand bit 7; V = operand bit 6. Accumulator unchanged.
        /// </summary>
        internal void BIT()
        {
            _regs.State.Z = (_regs.State.A & _regs.FetchedValue) == 0;
            _regs.State.N = (_regs.FetchedValue & 0x80) != 0;
            _regs.State.V = (_regs.FetchedValue & 0x40) != 0;
        }
    }
}
