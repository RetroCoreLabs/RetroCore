//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// The trap bits of the status register that an instruction sets or resets.
    /// </summary>
    /// <remarks>
    /// ND-05.009.4, 6.5.1: "In the description of the instruction set, the effect on the data status bits are listed with every instruction.
    /// Bits that are set, reset or left unaffected are mentioned explicitly. All data status bits not mentioned are reset." 6.5.3.1 says the same
    /// of IOV ("set/reset in all instructions where a limit is given for the operand values"), DR ("set/reset at the end of all string instructions")
    /// and STU ("set/reset at each return from a stack subroutine"). Go, call, control and most system instructions leave the data status bits as they are.
    /// The list was compared with the ND-500 microprogram, CONT-STORE-10611: test StatusBitsLeftOnTests of the microcode processor.
    /// </remarks>
    public partial class CpuND500
    {
        private const uint FloatAndDivideBits = 1u << 11 | 1u << 12 | 1u << 13 | 1u << 14;  // IVO, DZ, FU, FO
        private const uint DataBits = FloatAndDivideBits | 1u << 15;                        // and BO
        private const uint LimitBit = 1u << 16;                                             // IOV
        private const uint DescriptorBit = 1u << 25;                                        // DR
        private const uint UnderflowBit = 1u << 28;                                         // STU

        /// <summary>
        /// Resets IOV after IF ST GO or IF -ST GO has read the bit it tests, which can be IOV itself.
        /// </summary>
        /// <remarks>
        /// ND-500: 002235B copies S1, then 002227B and 002232B reset BM#20. ND-5000: 003644B.
        /// </remarks>
        internal void ResetLimitBit()
        {
            regs.ST.ST1 &= ~LimitBit;
        }

        // The bits that were on when the current instruction started and that it replaces.
        private uint _replacedStatus;

        /// <summary>
        /// The trap bits that an instruction replaces.
        /// </summary>
        /// <param name="category">
        /// The group of the instruction.
        /// </param>
        /// <param name="name">
        /// The name of the method that carries it out.
        /// </param>
        /// <returns>
        /// The bits, by their place in ST1.
        /// </returns>
        internal static uint ReplacedStatusOf(InstructionClass category, string name)
        {
            switch (name)
            {
                // The status register itself, and moves that leave it alone.
                case "St1Get":
                case "St1Set":
                case "Clrk":
                case "PsSet":
                    return 0;
                // Packed decimal: BO is set and reset by the instruction itself.
                case "Padd":
                case "Paddr":
                case "Psub":
                case "Psubr":
                case "Pmpy":
                case "Pmpyr":
                case "Ppack":
                case "Ppackr":
                case "Pupack":
                case "Pupackr":
                case "Pcomp":
                case "Pshift":
                case "Pshiftr":
                    return FloatAndDivideBits;
                case "Axi":
                case "Ixi":
                case "Ote1Set":
                case "Ote2Set":
                case "Loop":
                case "Chain":
                    return DataBits | LimitBit;
                case "Sspar":
                case "Schpar":
                    return DataBits | LimitBit | DescriptorBit;
                // K,1IFZ resets DR too: 004475B on the ND-500, 010130B and 010150B on the ND-5000.
                case "Sloca":
                    return DataBits | DescriptorBit;
                case "Loopi":
                case "Loopd":
                case "Set1":
                case "Tset":
                case "Bladdr":
                case "Laddr":
                case "Rladdr":
                case "Lind":
                case "Cind":
                case "Int":
                case "Intr":
                case "Rdus":
                case "Rpgu":
                case "Rwip":
                    return DataBits;
                // They look at IOV before they reset it, so they do it themselves.
                case "Ifstgo":
                case "IfStackGo":
                    return 0;
                case "Sete":
                case "Clte":
                    return LimitBit;
                case "Retd":
                    return UnderflowBit;
                case "Getb":
                    return 0;
            }

            switch (category)
            {
                case InstructionClass.MOVE:
                case InstructionClass.COMPARE:
                case InstructionClass.ARITHMETIC:
                case InstructionClass.LOGICAL:
                case InstructionClass.FLOAT_MATH:
                    return name == "Scomp" ? DataBits | DescriptorBit : DataBits;
                case InstructionClass.SHIFT:
                case InstructionClass.BITFIELD:
                    return DataBits | LimitBit;
                case InstructionClass.STRING:
                    return DataBits | DescriptorBit;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Resets the bits that the instruction replaces. The instruction sets those that it finds.
        /// </summary>
        /// <param name="replaced">
        /// The bits.
        /// </param>
        private void ResetReplacedStatus(uint replaced)
        {
            _replacedStatus = 0;
            StatusRegister st = regs.ST;
            if (replaced == 0 || !(st.IVO | st.DZ | st.FU | st.FO | st.BO | st.IOV | st.DR | st.STU))
            {
                return;
            }

            uint status = regs.ST.ST1;
            uint on = status & replaced;
            if (on != 0)
            {
                _replacedStatus = on;
                regs.ST.ST1 = status & ~on;
            }
        }

        /// <summary>
        /// The instruction has saved its status: a trap from here on does not bring the old bits back.
        /// </summary>
        internal void KeepReplacedStatus()
        {
            _replacedStatus = 0;
        }

        // An instruction that is broken off, by a page fault for one, has not replaced anything: the handler sees the old bits.
        // The same for one that ends as a NOOP: OTE1:= and OTE2:= that the mask refuses (6.5.3.1) call it themselves.
        internal void RestoreReplacedStatus()
        {
            if (_replacedStatus != 0)
            {
                regs.ST.ST1 |= _replacedStatus;
                _replacedStatus = 0;
            }
        }
    }
}
