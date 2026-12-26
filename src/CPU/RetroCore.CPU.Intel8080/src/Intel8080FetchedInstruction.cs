//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Intel 8080 / 8085 fetched-instruction record — extends
    /// <see cref="FetchedInstructionBase"/> with the decoded operand bytes the
    /// instruction's Execute delegate will consume. A single instance is typically
    /// held on <see cref="Intel8080Registers"/> and cleared between fetches to stay
    /// allocation-free on the hot path.
    /// </summary>
    public class Intel8080FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>Decoded operand value — 8-bit or 16-bit depending on the instruction's <see cref="Intel8080Instruction.OpcodeData"/>.</summary>
        public int OpcodeArgument;

        /// <summary>
        /// Convenience accessor that returns the base instruction reference already
        /// typed as the 8080-specific subclass — lets handler code avoid casting on
        /// every access.
        /// </summary>
        public Intel8080Instruction? Instruction
        {
            get
            {
                if (base.instruction is Intel8080Instruction inst)
                {
                    return inst;
                }
                return null;
            }
        }

        /// <summary>Construct a fetched-instruction descriptor for the instruction at <paramref name="address"/>.</summary>
        /// <param name="address">PC value at fetch time — passed through to <see cref="FetchedInstructionBase.StartAddress"/>.</param>
        public Intel8080FetchedInstruction(uint address)
        {
            StartAddress = address;
        }

        /// <summary>Reset every field (including the 8080-specific <see cref="OpcodeArgument"/>) so the record can be reused from a pool.</summary>
        public override void Clear()
        {
            base.Clear();
            OpcodeArgument = 0;
        }
    }
}
