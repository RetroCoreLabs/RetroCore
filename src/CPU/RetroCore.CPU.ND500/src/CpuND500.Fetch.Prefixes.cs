//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 DESC and ALT Prefix Handling
    ///
    /// DESC Prefix: Descriptor-based array bounds checking
    /// ALT Prefix: Alternative domain data access
    ///
    /// Reference: RetroCore/Emulated.HW/ND/CPU/ND500/spec/instructions.md
    /// </summary>
    public partial class CpuND500
    {
        // How many times the current instruction has counted each index register because of descriptor addressing (8.15). A trap that stops the
        // instruction takes the counts back, because it starts again.
        private readonly uint[] _descriptorCounts = new uint[4];

        /// <summary>
        /// True when the last operand with a DESC prefix was outside its array. JUMPG asks: it goes to the next instruction then (13.2; ND-5000 003103B,
        /// 003110B).
        /// </summary>
        internal bool DescriptorOutside { get; private set; }

        private void ClearDescriptorCounts()
        {
            System.Array.Clear(_descriptorCounts);
        }

        private void TakeBackDescriptorCounts()
        {
            for (int i = 0; i < _descriptorCounts.Length; i++)
            {
                if (_descriptorCounts[i] != 0)
                {
                    SetIndexRegister(i + 1, IndexRegister(i + 1) - _descriptorCounts[i]);
                    _descriptorCounts[i] = 0;
                }
            }
        }

        private uint IndexRegister(int number)
        {
            return number switch { 1 => regs.I1, 2 => regs.I2, 3 => regs.I3, 4 => regs.I4, _ => 0u };
        }

        private void SetIndexRegister(int number, uint value)
        {
            switch (number)
            {
                case 1: regs.I1 = value; break;
                case 2: regs.I2 = value; break;
                case 3: regs.I3 = value; break;
                case 4: regs.I4 = value; break;
                default: break;
            }
        }

        /// <summary>
        /// The effective address of one operand, with its prefixes.
        /// </summary>
        /// <param name="operand">
        /// The operand.
        /// </param>
        /// <param name="use">
        /// What the instruction does with it.
        /// </param>
        /// <returns>
        /// The address, or 0 for a constant or a register and after a trap.
        /// </returns>
        private uint AddressOperand(DecodedOperand operand, OperandUse use)
        {
            bool described = (operand.Prefix & OperandPrefix.DESC) != 0;

            // The operand of a string or decimal instruction is a descriptor by itself, and there are no descriptors of descriptors (14.1).
            if (operand.HasIllegalPrefix || (described && use == OperandUse.Descriptor))
            {
                if (_insideStep)
                {
                    TrapIllegalOperand(regs.PC, "ALT or DESC prefix where it is not allowed, or an address code that is not used");
                }

                return 0;
            }

            if (!operand.NeedsMemoryRead)
            {
                // A constant and a register have no address (8.12: illegal as arguments, "as they have no address"; the trap also comes for LADDR, CHAIN and the
                // strings, 5109 sheet 4, gates 17B and 16B).
                if (use != OperandUse.Data && _insideStep)
                {
                    TrapIllegalOperand(regs.PC, "a constant or a register where an address is wanted");
                }

                return 0;
            }

            uint address;
            if (!described)
            {
                // A post-index counts descriptors, of 8 bytes, when the operand is one (8.2.2: "8 (descriptor)").
                address = ComputeAddress(operand, use == OperandUse.Descriptor ? DataType.D : operand.ActualDataType);
            }
            else
            {
                // The operand inside DESC() may be post-indexed, in an array of descriptors.
                uint descriptorAddress = ComputeAddress(operand, DataType.D);
                if (_insideStep && InstructionAborted)
                {
                    return 0;
                }

                address = DescriptorElement(operand, descriptorAddress, use);
            }

            return address;
        }

        /// <summary>
        /// DESC(operand)(Rn), ND-05.009.4 8.15: the element Rn of the array that a descriptor describes.
        /// </summary>
        /// <remarks>
        /// The first word of the 8 bytes is the number of elements, the second the address of element 0.
        ///  - The last element sets K, and so does an access outside the array. K is never reset here ("may set but never clear the K flag", 6.5.1).
        ///  - Outside the array the descriptor range bit, 25, is set; inside it is reset. Without the trap the access is carried out. With it the
        ///    instruction is not: the handler gets the index registers as they were before it (CONT-STORE-10611 565B to 616B, and the trap entry 627B).
        ///  - The index is unsigned for the check, so a negative one is outside.
        ///  - A data access counts the register, once also for an operand that is read and written.
        /// A listing or a debugger that decodes an instruction changes nothing.
        /// </remarks>
        /// <param name="operand">
        /// The operand.
        /// </param>
        /// <param name="descriptorAddress">
        /// The address of the descriptor.
        /// </param>
        /// <param name="use">
        /// What the instruction does with the operand.
        /// </param>
        /// <returns>
        /// The address of the element, or 0 after a trap.
        /// </returns>
        private uint DescriptorElement(DecodedOperand operand, uint descriptorAddress, OperandUse use)
        {
            uint arrayLength = ReadUInt32BE(descriptorAddress);
            if (_insideStep && InstructionAborted)
            {
                return 0;
            }

            uint baseAddress = ReadUInt32BE(descriptorAddress + 4);
            if (_insideStep && InstructionAborted)
            {
                return 0;
            }

            uint index = IndexRegister(operand.DescRegister);
            uint address = AddPostIndex(operand, baseAddress, index, operand.ActualDataType, out _);
            if (!_insideStep)
            {
                return address;
            }

            bool outside = index >= arrayLength;
            DescriptorOutside = outside;
            StatusRegister st = regs.ST;
            if (outside || index + 1 == arrayLength)
            {
                st.K = true;
            }

            st.DR = false;
            if (outside)
            {
                TrapDescriptorRange(regs.PC, descriptorAddress, operand.DescRegister, index, arrayLength);
                if (InstructionAborted)
                {
                    return 0;
                }
            }

            if (use == OperandUse.Data)
            {
                SetIndexRegister(operand.DescRegister, index + 1);
                _descriptorCounts[operand.DescRegister - 1]++;
            }

            return address;
        }

        // True around the last access of an operand with the ALT prefix.
        private bool _useAlternativeDomain;

        /// <summary>
        /// Turns on or off that a data access goes to the alternative domain, CAD, and not to the current one, CED.
        /// </summary>
        /// <remarks>
        /// "Instructions will always be fetched from CED, but data will be taken from CAD when the address code prefix ALT is used" (4.2.2). Only the
        /// last access, to the data itself, is such an access: an indirect address and a descriptor come from the current domain (8.14). An instruction
        /// turns it on right before that access and off right after. A trap turns it off too.
        /// Purpose: a called routine reads and writes data of the domain that called it.
        /// </remarks>
        /// <param name="on">
        /// True to turn it on.
        /// </param>
        internal void UseAlternativeDomain(bool on)
        {
            _useAlternativeDomain = on;
        }

        /// <summary>
        /// The domain whose capabilities an access goes through.
        /// </summary>
        /// <param name="isInstruction">
        /// True for an instruction fetch, which is always in the current domain.
        /// </param>
        /// <returns>
        /// The domain number.
        /// </returns>
        private uint AccessDomain(bool isInstruction)
        {
            return _useAlternativeDomain && !isInstruction ? regs.CAD : regs.CED;
        }
    }
}
