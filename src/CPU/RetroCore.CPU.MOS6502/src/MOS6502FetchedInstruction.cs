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
    /// MOS 6502 / WDC 65C02 fetched-instruction record — extends
    /// <see cref="FetchedInstructionBase"/> with the decoded operand bytes and
    /// page-crossing flag the instruction's Execute delegate will consume. A single
    /// instance is held on <see cref="MOS6502Registers"/> and <see cref="Clear"/>ed
    /// between fetches to stay allocation-free on the hot path.
    /// </summary>
    public class MOS6502FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>
        /// Decoded operand value — interpretation depends on the instruction's
        /// <see cref="MOS6502Instruction.AddressingMode"/>. For <see cref="AddressingMode.Immediate"/>
        /// it is the 8-bit constant; for <see cref="AddressingMode.Relative"/> it is the
        /// sign-extended 8-bit branch offset; for absolute / indirect modes it is the
        /// 16-bit effective address.
        /// </summary>
        public int OpcodeArgument;

        /// <summary>
        /// True when the effective address in an indexed mode (AbsoluteX, AbsoluteY,
        /// IndirectY) crossed a page boundary during fetch. Read instructions pay +1
        /// cycle when this is set; write instructions always pay the extra cycle and
        /// ignore this flag.
        /// </summary>
        public bool PageCrossed;

        /// <summary>
        /// Convenience accessor that returns the base instruction reference already
        /// typed as the 6502-specific subclass — lets handler code avoid casting on
        /// every access.
        /// </summary>
        public MOS6502Instruction? Instruction
        {
            get
            {
                if (base.instruction is MOS6502Instruction inst)
                {
                    return inst;
                }
                return null;
            }
        }

        /// <summary>Construct a fetched-instruction descriptor for the instruction at <paramref name="address"/>.</summary>
        /// <param name="address">PC value at fetch time — passed through to <see cref="FetchedInstructionBase.StartAddress"/>.</param>
        public MOS6502FetchedInstruction(uint address)
        {
            StartAddress = address;
        }

        /// <summary>Default constructor so the fetch pipeline can lazily create / pool instances.</summary>
        public MOS6502FetchedInstruction()
        {
        }

        /// <summary>Reset every field (including the 6502-specific <see cref="OpcodeArgument"/> and <see cref="PageCrossed"/>) so the record can be reused from a pool.</summary>
        public override void Clear()
        {
            base.Clear();
            OpcodeArgument = 0;
            PageCrossed = false;
        }
    }
}
