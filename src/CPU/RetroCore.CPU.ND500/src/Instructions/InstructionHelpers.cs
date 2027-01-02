//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Helper methods for ND-500 instruction implementation
    /// Provides common operations for reading/writing operands and updating status flags
    /// </summary>
    public partial class Instructionset
    {
        /// <summary>
        /// ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS for an instruction with a source string
        /// (pointer I1) and a destination string (pointer I2).
        /// </summary>
        /// <remarks>
        /// 14.1: "If the pointer register points outside the string when the instruction starts
        /// execution, a descriptor range trap condition arises ... Addressing a string of length
        /// zero will always be outside the string." "If any string operand is addressed outside
        /// its legal range, no string elements will be examined, moved, or compared. The I1 and I2
        /// registers are then unmodified ... If a &lt;source&gt; operand or both &lt;source&gt; and
        /// &lt;dest&gt; are addressed outside the strings, the instruction will terminate with K=0.
        /// Addressing outside the &lt;dest&gt; string, but within the &lt;source&gt; string, will
        /// cause termination with K=1." Z=0 in every instruction page that lists the two rows
        /// (14.2 - 14.7); S, C, O are zero (14.1 DATA STATUS BITS). Same rule as nd500x
        /// nd500_string_outside_check.
        /// </remarks>
        /// <returns>True when the instruction must stop (the DR trap condition is raised).</returns>
        private bool StringOutsideCheck(uint sourceIndex, uint sourceCount, uint sourceDescAddress,
            uint destIndex, uint destCount, uint destDescAddress)
        {
            if (sourceIndex < sourceCount && destIndex < destCount)
                return false;

            bool outsideSource = sourceIndex >= sourceCount;
            regs.ST.K = !outsideSource;
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
            if (outsideSource)
                cpu.TrapDescriptorRange(regs.PC, sourceDescAddress, 1, sourceIndex, sourceCount);
            else
                cpu.TrapDescriptorRange(regs.PC, destDescAddress, 2, destIndex, destCount);
            return true;
        }

        /// <summary>
        /// ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS for a string instruction that examines but
        /// does not move (SCOMP, SCOTR, SSKIP, SLOCA, SSCAN, SSPAN, SMATCH, SCHPAR).
        /// </summary>
        /// <remarks>
        /// 14.1: "If any string operand is addressed outside its legal range, no string elements
        /// will be examined, moved, or compared. The I1 and I2 registers are then unmodified, and a
        /// descriptor-range trap condition occurs." Every one of these instructions lists K=0 for
        /// its outside row; Z and S come from the instruction's own terminating conditions and are
        /// passed in. C and O are zero (14.1 DATA STATUS BITS). A page fault while the descriptors
        /// were read also stops the instruction, with nothing changed (see InstructionAborted).
        /// Same rule as nd500x nd500_string_examine_outside.
        /// </remarks>
        /// <param name="outside">True when an operand is addressed outside its string.</param>
        /// <param name="z">Z for the outside row of this instruction.</param>
        /// <param name="s">S for the outside row of this instruction.</param>
        /// <param name="descAddress">Address of the descriptor that is outside (for the trap).</param>
        /// <param name="indexRegister">1 for I1, 2 for I2 (for the trap).</param>
        /// <param name="index">The pointer value (for the trap).</param>
        /// <param name="count">The string length (for the trap).</param>
        /// <returns>True when the instruction must stop.</returns>
        private bool StringExamineOutside(bool outside, bool z, bool s, uint descAddress,
            byte indexRegister, uint index, uint count)
        {
            if (cpu.InstructionAborted)
                return true;
            if (!outside)
                return false;

            regs.ST.K = false;
            regs.ST.Z = z;
            regs.ST.S = s;
            regs.ST.C = false;
            regs.ST.O = false;
            cpu.TrapDescriptorRange(regs.PC, descAddress, indexRegister, index, count);
            return true;
        }

        /// <summary>
        /// ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS for a string instruction that goes on after
        /// it: SCOPA (14.12) and SCOPT (14.13), where a string that is addressed outside its length
        /// counts as pad bytes only, and SSPAR (14.19), which finds nothing to set parity in.
        /// </summary>
        /// <remarks>
        /// 14.12: "The pointer registers are unmodified. In either case a descriptor-range trap
        /// condition arises." The status bit is set and the instruction goes on, unless the trap is
        /// enabled: then the control store (CONT-STORE-10611) goes to the trap entry 000627B from
        /// the word that sets DR (004364B, 004367B and 005236B in SCOPA; 004430B, 004433B and
        /// 005236B in SCOPT; 005236B in SSPAR), before anything is compared or written.
        /// </remarks>
        /// <param name="outside">
        /// True when an operand is addressed outside its string.
        /// </param>
        /// <param name="descAddress">
        /// Address of the descriptor that is outside (for the trap).
        /// </param>
        /// <param name="indexRegister">
        /// 1 for I1, 2 for I2 (for the trap).
        /// </param>
        /// <param name="index">
        /// The pointer value (for the trap).
        /// </param>
        /// <param name="count">
        /// The string length (for the trap).
        /// </param>
        /// <returns>
        /// True when the instruction must stop, with the pointers and the data status as they were.
        /// </returns>
        private bool StringOutsideStops(bool outside, uint descAddress, byte indexRegister,
            uint index, uint count)
        {
            if (cpu.InstructionAborted)
                return true;
            if (!outside)
                return false;

            bool drEnabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.DR);
            cpu.TrapDescriptorRange(regs.PC, descAddress, indexRegister, index, count);
            return drEnabled || cpu.InstructionAborted;
        }

        #region String / array descriptor helpers

        /// <summary>
        /// Address of the descriptor an operand denotes, for the STRING and array instructions.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The operand's EFFECTIVE ADDRESS is the descriptor's address - the instruction must not
        /// read through it. ND-05.009.4 section 8.15 "Descriptor addressing": "&lt;operand&gt; is the
        /// address of a descriptor, and it can be any operand specifier except ALT, constant or
        /// register." The manual's SMOVE example makes the distinction plain:
        /// <code>    D SMOVE IND(B.DATABLOCK), B.COPY</code>
        /// B.COPY names a descriptor sitting AT B+COPY, while IND(...) is how a program asks for
        /// one more level - so indirection belongs to the operand specifier, not the instruction.
        /// </para>
        /// A constant or a register has no address and never comes here: the operand traps first (CpuND500.AddressOperand).
        /// </remarks>
        /// <param name="operand">The operand naming the descriptor.</param>
        /// <returns>Physical/virtual byte address of the 8-byte descriptor.</returns>
        private uint GetDescriptorAddress(DecodedOperand operand)
        {
            return operand.EffectiveAddress;
        }

        #endregion

        #region Status Flag Helpers

        /// <summary>
        /// Update Z (Zero) and S (Sign) status flags based on value and data type
        /// 
        /// Z flag: Set if value is zero
        /// S flag: Set if sign bit is set (varies by data type)
        /// 
        /// Sign bit positions:
        ///   BI (bit):       bit 0
        ///   BY (byte):      bit 7
        ///   H (halfword):   bit 15
        ///   W (word):       bit 31
        ///   F (float):      bit 31
        ///   D (double):     bit 63
        /// </summary>
        /// <param name="value">Value to test</param>
        /// <param name="dataType">Data type determines which bit is the sign bit</param>
        protected void SetStatusZS(ulong value, DataType dataType)
        {
            // C and O are cleared here because every data status bit an instruction's list
            // does not name is reset: manual ND-05.009.4 section 6.5.1, "Bits that are set,
            // reset or left unaffected are mentioned explicitly. All data status bits not
            // mentioned are reset", which is what the microcode's ST,SAVA status save does.
            // Callers that do name C or O set them after this (SetStatusZSC, SetStatusZSCO).
            // K is NOT a data status bit and is left alone (Table 7; "descriptor addressing
            // may set but never clear the K flag"). Ported from nd500x nd500_set_flags_zs.
            regs.ST.C = false;
            regs.ST.O = false;

            // S flag: Set if sign bit is set (position varies by data type)
            // Z flag: Set if value (masked to data width) is zero
            switch (dataType)
            {
                case DataType.BI:
                    // BIT type: single bit, no sign bit
                    // Z = 1 if bit is 0, Z = 0 if bit is 1
                    regs.ST.Z = (value & 0x01) == 0;
                    regs.ST.S = false;  // Single bit has no sign
                    return;

                case DataType.BY:
                    regs.ST.Z = (value & 0xFF) == 0;
                    regs.ST.S = (value & 0x80) != 0;
                    break;

                case DataType.H:
                    regs.ST.Z = (value & 0xFFFF) == 0;
                    regs.ST.S = (value & 0x8000) != 0;
                    break;

                case DataType.W:
                    regs.ST.Z = (value & 0xFFFFFFFF) == 0;
                    regs.ST.S = (value & 0x80000000) != 0;
                    break;

                case DataType.F:
                    // The BIT PATTERN, not the numeric value: a store saves its status with
                    // ST,SAVA over the word it wrote, so a minus zero (0x80000000, exponent field
                    // zero with the sign bit set) leaves Z clear and S set. Float ARITHMETIC uses
                    // the other rule - see SetStatusZSFloat - exactly as the C reference splits
                    // nd500_set_flags_zs from nd500_set_flags_zs_float.
                    regs.ST.Z = (value & 0xFFFFFFFF) == 0;
                    regs.ST.S = (value & 0x80000000) != 0;
                    break;

                case DataType.D:
                    // Same bit-pattern rule at 64 bits.
                    regs.ST.Z = value == 0;
                    regs.ST.S = (value & 0x8000000000000000ul) != 0;
                    break;

                default:
                    regs.ST.Z = value == 0;
                    regs.ST.S = false;
                    break;
            }
        }

        /// <summary>
        /// Z and S for a float or double ARITHMETIC result, where Z follows the VALUE: a result of
        /// minus zero is zero, so Z is set and S with it. C and O are reset as everywhere else.
        /// A store uses the bit-pattern rule instead (SetStatusZS).
        /// </summary>
        /// <param name="value">The result, as the bits of a float or a double.</param>
        /// <param name="isDouble">True for a double, false for a float.</param>
        protected void SetStatusZSFloat(ulong value, bool isDouble)
        {
            regs.ST.C = false;
            regs.ST.O = false;
            if (isDouble)
            {
                regs.ST.Z = (value & 0x7FFFFFFFFFFFFFFFul) == 0;
                regs.ST.S = (value & 0x8000000000000000ul) != 0;
            }
            else
            {
                regs.ST.Z = (value & 0x7FFFFFFF) == 0;
                regs.ST.S = (value & 0x80000000) != 0;
            }
        }

        /// <summary>
        /// Update Z, S, and C (Carry) status flags
        /// Used by arithmetic instructions
        /// </summary>
        /// <param name="value">Result value</param>
        /// <param name="dataType">Data type</param>
        /// <param name="carry">Carry flag value</param>
        protected void SetStatusZSC(ulong value, DataType dataType, bool carry)
        {
            SetStatusZS(value, dataType);
            regs.ST.C = carry;
        }

        /// <summary>
        /// Update Z, S, C, and O (Overflow) status flags
        /// Used by arithmetic instructions with overflow detection
        /// </summary>
        /// <param name="value">Result value</param>
        /// <param name="dataType">Data type</param>
        /// <param name="carry">Carry flag value</param>
        /// <param name="overflow">Overflow flag value</param>
        protected void SetStatusZSCO(ulong value, DataType dataType, bool carry, bool overflow)
        {
            SetStatusZS(value, dataType);
            regs.ST.C = carry;
            regs.ST.O = overflow;
        }

        /// <summary>
        /// Clear all status flags
        /// </summary>
        protected void ClearAllStatusFlags()
        {
            regs.ST.Clear();
        }

        /// <summary>
        /// Set only Z flag (value is zero)
        /// Used by instructions that only affect Z flag
        /// </summary>
        /// <param name="value">Value to test</param>
        protected void SetStatusZ(ulong value)
        {
            regs.ST.Z = (value == 0);
        }

        /// <summary>
        /// The quotient and the status an integer divide by zero leaves, from the B30 routine
        /// DIV_INT @024120, which "/", DIV2, DIV3 and DIV4 all run. ST,SAVA @024130 resets Z S C O;
        /// then a positive dividend gives the greatest positive value of the data type (@024133 to
        /// @024135, OR BM14 = DZ), a negative one the most negative value (INTDN @024136 to @024140,
        /// OR SARG 010200 = DZ + S) and a zero one zero (INTDZRO @024141 to @024143, OR SARG 010040
        /// = DZ + Z). Manual 6.5.1 says the same: "A division with zero will leave the largest
        /// possible value in the destination with the sign of the dividend, unless the dividend is
        /// also zero. Zero divided by zero gives a result of zero."
        /// UDIV (UDIV_COMM @027502 to @027505) is the unsigned form: all ones, or zero for a zero
        /// dividend, with ST,SAVA on that value and then DZ.
        /// The caller stores the returned quotient, and a zero remainder where it has one, and then
        /// raises the trap. Ported from nd500x nd500_int_divide_by_zero.
        /// </summary>
        protected uint IntegerDivideByZero(uint dividend, DataType dataType, bool isUnsigned = false)
        {
            uint sign = dataType switch
            {
                DataType.BY => 0x80u,
                DataType.H => 0x8000u,
                _ => 0x80000000u,
            };
            uint mask = (sign << 1) - 1u;   // BY 0xFF, H 0xFFFF, W 0xFFFFFFFF
            dividend &= mask;

            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.DZ = true;

            if (dividend == 0)
            {
                regs.ST.Z = true;
                return 0;
            }
            if (isUnsigned)
            {
                regs.ST.S = true;
                return mask;
            }
            if ((dividend & sign) != 0)
            {
                regs.ST.S = true;
                return sign;
            }
            return sign - 1u;
        }

        /// <summary>
        /// Check if a specific bit in the status register is set
        ///
        /// Status register bit mapping (0-29):
        ///   0-3:   Z, S, C, O (Zero, Sign, Carry, Overflow)
        ///   4-7:   K, BO, IX, DR (Key, BCD Overflow, Index, Descriptor Range)
        ///   8-15:  Reserved
        ///   16-23: Trap enable bits (MTE)
        ///   24-29: Reserved
        /// </summary>
        /// <param name="bitNumber">Bit number to check (0-29)</param>
        /// <returns>True if the bit is set, false otherwise</returns>
        protected bool IsStatusBitSet(uint bitNumber)
        {
            // The bit IS its position in ST1, so read the word rather than mapping a handful
            // of bits by hand: the old switch knew Z C S O and BO only, put K at bit 4 when
            // Table 7 has it at 8, and answered "clear" for every other bit, which made
            // IF ST GO and IF -ST GO decide wrongly on all of them.
            if (bitNumber > 29)
            {
                return false;
            }
            return (regs.ST.ST1 & (1u << (int)bitNumber)) != 0;
        }

        /// <summary>
        /// Read element value from string at given index with proper data type handling
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <param name="index">Element index</param>
        /// <param name="dataType">Data type enum</param>
        /// <returns>Element value as ulong</returns>
        protected ulong ReadElementValue(StringDescriptor descriptor, uint index, DataType dataType)
        {
            if (!descriptor.InAlternativeDomain)
            {
                return ReadElementHere(descriptor, index, dataType);
            }

            cpu.UseAlternativeDomain(true);
            ulong value = ReadElementHere(descriptor, index, dataType);
            cpu.UseAlternativeDomain(false);
            return value;
        }

        private ulong ReadElementHere(StringDescriptor descriptor, uint index, DataType dataType)
        {
            // Check descriptor range
            if (index >= descriptor.ElementCount)
            {
                cpu.TrapProtectViolation(regs.PC, descriptor.BaseAddress + index, "Descriptor range violation");
                return 0;
            }

            // BI is bit-addressed, so it never goes through the byte-strided element address.
            if (dataType == DataType.BI)
            {
                return ReadBitValue(descriptor.BaseAddress, index);
            }

            uint elementAddress = descriptor.GetElementAddress((int)index, dataType);

            return dataType switch
            {
                DataType.BY => ReadByteValue(elementAddress),
                DataType.H => ReadHalfwordValue(elementAddress),
                DataType.W => ReadWordValue(elementAddress),
                DataType.F => ReadFloatValue(elementAddress),
                DataType.D => ReadDoubleValue(elementAddress),
                _ => 0
            };
        }

        /// <summary>
        /// Write element value to string at given index with proper data type handling
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <param name="index">Element index</param>
        /// <param name="value">Value to write</param>
        /// <param name="dataType">Data type enum</param>
        protected void WriteElementValue(StringDescriptor descriptor, uint index, ulong value, DataType dataType)
        {
            cpu.UseAlternativeDomain(descriptor.InAlternativeDomain);
            WriteElementHere(descriptor, index, value, dataType);
            cpu.UseAlternativeDomain(false);
        }

        private void WriteElementHere(StringDescriptor descriptor, uint index, ulong value, DataType dataType)
        {
            // Check descriptor range
            if (index >= descriptor.ElementCount)
            {
                cpu.TrapProtectViolation(regs.PC, descriptor.BaseAddress + index, "Descriptor range violation");
                return;
            }

            // BI is bit-addressed, so it never goes through the byte-strided element address.
            if (dataType == DataType.BI)
            {
                WriteBitValue(descriptor.BaseAddress, index, (byte)value);
                return;
            }

            uint elementAddress = descriptor.GetElementAddress((int)index, dataType);

            switch (dataType)
            {
                case DataType.BY:
                    WriteByteValue(elementAddress, (byte)value);
                    break;
                case DataType.H:
                    WriteHalfwordValue(elementAddress, (ushort)value);
                    break;
                case DataType.W:
                    WriteWordValue(elementAddress, (uint)value);
                    break;
                case DataType.F:
                    WriteFloatValue(elementAddress, (uint)value);
                    break;
                case DataType.D:
                    WriteDoubleValue(elementAddress, value);
                    break;
            }
        }

        /// <summary>
        /// Reads one bit of a BI string, by ELEMENT INDEX rather than by address.
        /// </summary>
        /// <remarks>
        /// A BI array is addressed in BITS, not bytes. ND-05.009.4 EN, worked example "Load bit
        /// register 2 ... from the bit array BITA", gives the mapping:
        ///  - byte = base + INT(index / 8).
        ///  - bit = 7 - REM(index / 8), because "post indexing always counts the data elements from
        ///    the left" - MSB first.
        /// Corrected 2026-07-26 to match that, and to match the nd500x C port, which already carried
        /// this rule and its citation. The previous version read the byte at the BIT address and took
        /// the bit number from its low 3 bits, LSB-first - wrong byte and wrong bit.
        /// </remarks>
        /// <param name="baseAddress">Byte address of element 0 of the string.</param>
        /// <param name="index">Zero-based element (bit) index.</param>
        /// <returns>The selected bit, 0 or 1.</returns>
        private byte ReadBitValue(uint baseAddress, uint index)
        {
            uint byteAddress = baseAddress + (index >> 3);
            int bitNo = (int)(7 - (index & 7));
            byte byteValue = (byte)(cpu.ReadVirtualMemory(byteAddress) & 0xFF);
            return (byte)((byteValue >> bitNo) & 1);
        }

        /// <summary>
        /// Writes one bit of a BI string, by ELEMENT INDEX rather than by address.
        /// </summary>
        /// <remarks>
        /// Read-modify-write of the single bit selected by the same rule as
        /// <see cref="ReadBitValue(uint, uint)"/> - see its remarks for the ND-05.009.4 citation.
        /// </remarks>
        /// <param name="baseAddress">Byte address of element 0 of the string.</param>
        /// <param name="index">Zero-based element (bit) index.</param>
        /// <param name="value">Bit value; only bit 0 is used.</param>
        private void WriteBitValue(uint baseAddress, uint index, byte value)
        {
            uint byteAddress = baseAddress + (index >> 3);
            int bitNo = (int)(7 - (index & 7));
            byte byteValue = (byte)(cpu.ReadVirtualMemory(byteAddress) & 0xFF);
            byte mask = (byte)(1 << bitNo);

            if ((value & 1) != 0)
                byteValue |= mask;
            else
                byteValue &= (byte)~mask;

            cpu.WriteVirtualMemory(byteAddress, byteValue);
        }

        /// <summary>
        /// Read byte value from memory
        /// </summary>
        private byte ReadByteValue(uint address)
        {
            return (byte)(cpu.ReadVirtualMemory(address) & 0xFF);
        }

        /// <summary>
        /// Write byte value to memory
        /// </summary>
        private void WriteByteValue(uint address, byte value)
        {
            cpu.WriteVirtualMemory(address, value);
        }

        /// <summary>
        /// Read halfword value from memory (uses SystemBus endianness)
        /// </summary>
        private ushort ReadHalfwordValue(uint address)
        {
            return cpu.ReadVirtualMemory16(address);
        }

        /// <summary>
        /// Write halfword value to memory (uses SystemBus endianness)
        /// </summary>
        private void WriteHalfwordValue(uint address, ushort value)
        {
            cpu.WriteVirtualMemory16(address, value);
        }

        /// <summary>
        /// Read word value from memory (uses SystemBus endianness)
        /// </summary>
        private uint ReadWordValue(uint address)
        {
            return cpu.ReadVirtualMemory32(address);
        }

        /// <summary>
        /// Write word value to memory (uses SystemBus endianness)
        /// </summary>
        private void WriteWordValue(uint address, uint value)
        {
            cpu.WriteVirtualMemory32(address, value);
        }

        /// <summary>
        /// Read float value from memory
        /// </summary>
        private uint ReadFloatValue(uint address)
        {
            return ReadWordValue(address); // Float is 32-bit word
        }

        /// <summary>
        /// Write float value to memory
        /// </summary>
        private void WriteFloatValue(uint address, uint value)
        {
            WriteWordValue(address, value); // Float is 32-bit word
        }

        /// <summary>
        /// Read a D (double, 8-byte) string element from memory.
        /// </summary>
        /// <remarks>
        /// ND-500 IS BIG ENDIAN: the HIGH 32 bits live at the LOWER address and the LOW 32 bits at
        /// address+4 (matching the D register pair En=high, An=low). This is the SAME order as
        /// <see cref="ReadMemoryValue"/> case 8, and is the order the real B30 microcode uses when
        /// SMOVN/SMOVE copy a D element (CpuND5000UC double memory read = (dmem[ea]&lt;&lt;32)|dmem[ea+4],
        /// see CpuND5000UC.cs "big-endian high:low"). Fixed 2026-07-30: this helper previously wrote
        /// low@address / high@address+4 (descending) which the microword adjudication proved wrong
        /// and caused ~160 STRING_smovn D-type sweep diverges. Route through ReadVirtualMemory64 so
        /// the abort guard (nd_split_faulted) and byte order are identical to the register/scalar D
        /// path.
        /// </remarks>
        private ulong ReadDoubleValue(uint address)
        {
            return cpu.ReadVirtualMemory64(address);
        }

        /// <summary>
        /// Write a D (double, 8-byte) string element to memory.
        /// </summary>
        /// <remarks>
        /// Mirror image of <see cref="ReadDoubleValue"/>: BIG-ENDIAN, HIGH 32 bits to the lower
        /// address, LOW 32 bits to address+4 - the order the B30 microword uses (CpuND5000UC stores a
        /// memory double high half at OcaEa, low half at OcaEa+4). Fixed 2026-07-30 to match the
        /// microword authority; the old low@address ordering was the SMOVN D-type divergence.
        /// </remarks>
        private void WriteDoubleValue(uint address, ulong value)
        {
            cpu.WriteVirtualMemory64(address, value);
        }

        #endregion

        #region Constant Sign-Extension

        /// <summary>
        /// The value as a SIGNED number of its data type. The bounds instructions LIND and
        /// CIND compare signed: "BY2 LIND IX, -10, 10" in the manual has a negative lower
        /// bound, and an unsigned comparison calls every ordinary index out of bounds.
        /// </summary>
        protected static long SignExtendByDataType(ulong value, DataType dataType)
        {
            switch (dataType)
            {
                case DataType.BI: return (long)(value & 1);
                case DataType.BY: return (sbyte)(value & 0xFF);
                case DataType.H: return (short)(value & 0xFFFF);
                case DataType.D: return (long)value;
                default: return (int)(uint)value;
            }
        }

        /// <summary>
        /// Sign-extend constant value to match instruction data type.
        ///
        /// Per ND-500 Reference Manual Table 13 "Treatment of constants as operands":
        /// Constants must be SIGN-EXTENDED (SX) when constant size &lt; operation type size.
        ///
        /// | Instruction type | :S (6-bit) | :B (byte) | :H (half) | :W (word) |
        /// |------------------|------------|-----------|-----------|-----------|
        /// | BY               | SX         | NC        | IOS       | IOS       |
        /// | H                | SX         | SX        | NC        | IOS       |
        /// | W                | SX         | SX        | SX        | NC        |
        ///
        /// SX = sign extended, NC = no conversion, IOS = illegal operand specifier
        ///
        /// Note: D operations use 32LZ (32 least significant bits zero filled)
        /// </summary>
        /// <param name="constantValue">Raw constant value (unsigned 0-63 for SHORT constants)</param>
        /// <param name="constantSize">Size of constant in instruction stream</param>
        /// <param name="dataType">Instruction data type (BY, H, W, F, D)</param>
        /// <returns>Sign-extended constant value</returns>
        protected ulong SignExtendConstant(long constantValue, DataPartSize constantSize, DataType dataType)
        {
            // CONSTANT_SHORT (6-bit) values 0-63 are stored raw during fetch.
            // Extended constants (0xCD-0xCF) are also stored raw.
            // Sign extension is applied HERE based on constant size vs data type per Table 13.
            // CRITICAL: Table 13 shows SX (sign extend) for :S (6-bit) with ALL data types!

            switch (dataType)
            {
                case DataType.D:
                case DataType.F:
                    // F and D take their own Table 13 row: CF/CDF for :S, :B, :H, NC or 32LZ for
                    // :W and :F, IOS or NC for :D. They are NOT sign extended integers.
                    return ConvertConstantToFloatType(constantValue, constantSize, dataType);

                case DataType.W:
                    // W operations: SX for short, byte, and halfword constants per Table 13
                    switch (constantSize)
                    {
                        case DataPartSize.NONE:
                            // CONSTANT_SHORT (6-bit): Sign-extend from 6 bits to 32 bits
                            // Values 0-31 are positive, values 32-63 are negative (-32 to -1)
                            // Sign extension: shift left 26, arithmetic shift right 26
                            return (ulong)(uint)((int)(constantValue << 26) >> 26);
                        case DataPartSize.BYTE:
                            // Sign-extend byte to word
                            return (ulong)(uint)(int)(sbyte)constantValue;
                        case DataPartSize.HALFWORD:
                            // Sign-extend halfword to word
                            return (ulong)(uint)(int)(short)constantValue;
                        case DataPartSize.DOUBLE:
                            // Table 13, type W with a :D constant: IOS.
                            cpu.TrapIllegalOperand(regs.PC, "Double constant as operand of a W instruction (Table 13: IOS)");
                            return 0;
                        default:
                            // NC for word constant
                            return (ulong)(uint)constantValue;
                    }

                case DataType.H:
                    // H operations: SX for short and byte constants per Table 13
                    switch (constantSize)
                    {
                        case DataPartSize.NONE:
                            // CONSTANT_SHORT (6-bit): Sign-extend from 6 bits to 16 bits
                            // Values 0-31 are positive, values 32-63 are negative (-32 to -1)
                            return (ulong)(ushort)(short)((int)(constantValue << 26) >> 26);
                        case DataPartSize.BYTE:
                            // Sign-extend byte to halfword
                            return (ulong)(ushort)(short)(sbyte)constantValue;
                        case DataPartSize.WORD:
                        case DataPartSize.DOUBLE:
                            // Table 13, type H with a :W, :F or :D constant: IOS.
                            cpu.TrapIllegalOperand(regs.PC, "Word or double constant as operand of an H instruction (Table 13: IOS)");
                            return 0;
                        default:
                            // NC for halfword constant
                            return (ulong)(ushort)constantValue;
                    }

                case DataType.BY:
                case DataType.BI:
                    // BY/BI operations: SX for short constant per Table 13
                    if (constantSize == DataPartSize.NONE)
                    {
                        // CONSTANT_SHORT (6-bit): Sign-extend from 6 bits, then truncate to byte
                        // Values 0-31 are positive, values 32-63 are negative (-32 to -1)
                        return (ulong)(byte)((int)(constantValue << 26) >> 26);
                    }
                    // Table 13 (ND-05.009.4 page 119), type BI: every constant longer than :S is IOS. Type BY: :B is NC;
                    // :H, :W, :F and :D are IOS, on the ND-500 and on the ND-5000. The ND-5000 description (ND-05.020.01,
                    // hardware reasons for IOS) has "illegal constant", and its microprogram converts only to F and D
                    // (000060B-000062B, all other entries of the constant mismatch go to ILL_OP_SPEC).
                    //
                    // The PLANC-500 G compiler writes BY := 128 as 06 CE 00 80 (a :H constant) for an ABS of a set. That
                    // is a fault of the compiler: such a program stops here with trap 34.
                    if (dataType == DataType.BI || constantSize != DataPartSize.BYTE)
                    {
                        cpu.TrapIllegalOperand(regs.PC, "Constant wider than the instruction's operand type (Table 13: IOS)");
                        return 0;
                    }
                    return (ulong)(byte)constantValue;

                default:
                    return (ulong)constantValue;
            }
        }

        /// <summary>
        /// A constant operand of an F (float) or D (double float) instruction, per the F and D rows
        /// of ND-500 Reference Manual Table 13, "Treatment of constants as operands". The manual
        /// says "These are solved by sign extension or data conversion if possible, done
        /// automatically by hardware. If no conversion is meaningful an illegal operand specifier
        /// trap condition occurs."
        /// <code>
        /// Instruction operand type | c:S | c:B | c:H | c:W  | c:F  | c:D
        /// F                        | CF  | CF  | CF  | NC   | NC   | IOS
        /// D                        | CDF | CDF | CDF | 32LZ | 32LZ | NC
        /// </code>
        /// CF = convert to float, CDF = convert to double float, NC = no conversion,
        /// 32LZ = 32 least significant bits zero filled, IOS = illegal operand specifier trap.
        /// </summary>
        /// <param name="constantValue">The raw data part, or the 6 bits of a short constant (0-63).</param>
        /// <param name="constantSize">Size of the constant: NONE is the 6-bit :S form, then BYTE (:B), HALFWORD (:H), WORD (:W or :F) and DOUBLE (:D).</param>
        /// <param name="dataType">The instruction operand type, F or D.</param>
        /// <returns>The 32-bit float or 64-bit double the arithmetic works on.</returns>
        /// <remarks>
        /// The :S, :B and :H constants are SIGNED integers (Table 13 gives SX for the integer
        /// types), so the 6 bits 32..63 are -32..-1. Converting runs the same normalising steps as
        /// the FCONV and DCONV instructions (ND500Float.FromInt32, ND500Double.FromInt64), which
        /// find the top set bit, set the exponent field to that position plus 257 and drop the
        /// hidden bit. A :S, :B or :H value has at most 16 significant bits, so neither the
        /// float's 23 nor the double's 55 mantissa bits can lose any of it.
        /// </remarks>
        protected ulong ConvertConstantToFloatType(long constantValue, DataPartSize constantSize, DataType dataType)
        {
            bool isDouble = dataType == DataType.D;
            int integer;
            switch (constantSize)
            {
                case DataPartSize.NONE:
                    // :S, 6 bits: shift the sign bit (bit 5) up to bit 31 and back down.
                    integer = (int)(constantValue << 26) >> 26;
                    break;

                case DataPartSize.BYTE:
                    integer = (sbyte)constantValue;
                    break;

                case DataPartSize.HALFWORD:
                    integer = (short)constantValue;
                    break;

                case DataPartSize.WORD:
                    // :W and :F. F: NC, the 32 bits are the float. D: 32LZ, the 32 bits are the
                    // MOST significant half of the double and the low 32 bits are zero.
                    return isDouble
                        ? (ulong)(uint)constantValue << 32
                        : (ulong)(uint)constantValue;

                case DataPartSize.DOUBLE:
                    // :D. D: NC, the 64 bits are the double. F: no meaningful conversion, IOS.
                    if (isDouble)
                    {
                        return (ulong)constantValue;
                    }

                    cpu.TrapIllegalOperand(regs.PC, "Double constant as operand of an F instruction (Table 13: IOS)");
                    return 0;

                default:
                    cpu.TrapIllegalOperand(regs.PC, "Constant with an unknown data part size");
                    return 0;
            }

            return isDouble
                ? ND500Double.FromInt64(integer).Bits
                : (ulong)(uint)ND500Float.FromInt32(integer);
        }

        #endregion

        #region Operand Read/Write Helpers

        /// <summary>
        /// Read operand value based on addressing mode
        ///
        /// Supported modes:
        /// - CONSTANT: Immediate value with data part ($0x1234)
        /// - CONSTANT_SHORT: Embedded constant 0-63 ($5)
        /// - REGISTER: Direct register access (r1-r4)
        /// - LOCAL: Base-relative addressing (b.100)
        /// - LOCAL_SHORT: Base-relative 0-252 (b.40)
        /// - RECORD: Record-relative addressing (r.50)
        /// - RECORD_SHORT: Record-relative 0-252 (r.20)
        /// - PREINDEXED: Indexed addressing (r2.100)
        /// - ABSOLUTE: Direct memory address ($0x8000)
        /// - And all variants (PI, IND, etc.)
        /// </summary>
        /// <summary>
        /// Bit mask covering exactly the significant bits of a data type. Used to bound an
        /// operand to its datatype width before deriving status flags, so a value that
        /// arrives with dirty bits ABOVE the type width (e.g. a register last written as W
        /// and then read as H/BY, whose upper bits ReadIntegerRegister does not clear)
        /// cannot corrupt the compare/subtract result. Mirrors the nd500x reference, which
        /// masks both operands to width before the Z/C/S derivation.
        /// </summary>
        protected static ulong DataTypeWidthMask(DataType dataType)
        {
            switch (dataType)
            {
                case DataType.BI: return 0x1UL;
                case DataType.BY: return 0xFFUL;
                case DataType.H: return 0xFFFFUL;
                case DataType.W:
                case DataType.F: return 0xFFFFFFFFUL;
                case DataType.D: return 0xFFFFFFFFFFFFFFFFUL;
                default: return 0xFFFFFFFFFFFFFFFFUL;
            }
        }

        /// <param name="operand">Decoded operand information with addressing mode</param>
        /// <param name="dataType">Data type for proper interpretation (affects register selection)</param>
        /// <param name="dataWidth">Data width in bytes (1=BY, 2=H, 4=W/F, 8=D)</param>
        /// <returns>Operand value (0 to 64 bits)</returns>
        protected ulong ReadOperandValue(DecodedOperand operand, DataType dataType, byte dataWidth)
        {
            // Handle register or constant operands (no memory access)
            if (!operand.NeedsMemoryRead)
            {
                // Constants: Both CONSTANT (with data part) and CONSTANT_SHORT (embedded)
                // Per ND-500 Reference Manual Table 13 "Treatment of constants as operands":
                // Constants must be SIGN-EXTENDED (SX) when constant size < operation type size.
                if (operand.Mode == AddressingMode.CONSTANT || operand.Mode == AddressingMode.CONSTANT_SHORT)
                {
                    return SignExtendConstant(operand.ConstantValue, operand.DataSize, dataType);
                }
                // Registers: Direct register access - dispatch based on data type
                // Per ND-500 Reference Manual (page 901):
                // - I1-I4: integer registers for word and partial word operations
                // - A1-A4: float registers for real number arithmetic
                // - D1-D4 (A+E): double registers for double precision
                else if (operand.Mode == AddressingMode.REGISTER)
                {
                    return ReadRegisterValue(operand.RegisterNumber, dataType, dataWidth);
                }
            }

            // Memory operand - use pre-computed effective address
            // Covers: LOCAL, LOCAL_SHORT, RECORD, RECORD_SHORT, PREINDEXED,
            //         ABSOLUTE, and all PI/IND variants

            // BIT type special case: extract single bit from byte
            // Per ND-500 Reference Manual Section 7.2.1: bit 0 = LSB (rightmost)
            if (dataType == DataType.BI)
            {
                byte byteValue = (byte)ReadDataOf(operand, operand.EffectiveAddress, 1);
                return (ulong)((byteValue >> operand.BitPosition) & 1);
            }

            return ReadDataOf(operand, operand.EffectiveAddress, dataWidth);
        }

        /// <summary>
        /// Reads data that an operand points at: in the alternative domain when it has the ALT prefix, else in the current one.
        /// </summary>
        /// <param name="operand">
        /// The operand.
        /// </param>
        /// <param name="address">
        /// The address of the data, which is the operand's own or one counted from it.
        /// </param>
        /// <param name="width">
        /// Number of bytes: 1, 2, 4 or 8.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        protected ulong ReadDataOf(DecodedOperand operand, uint address, byte width)
        {
            if ((operand.Prefix & OperandPrefix.ALT) == 0)
            {
                return ReadMemoryValue(address, width);
            }

            cpu.UseAlternativeDomain(true);
            ulong value = ReadMemoryValue(address, width);
            cpu.UseAlternativeDomain(false);
            return value;
        }

        /// <summary>
        /// Writes data that an operand points at, in the same domain as <see cref="ReadDataOf"/> reads it.
        /// </summary>
        /// <param name="operand">
        /// The operand.
        /// </param>
        /// <param name="address">
        /// The address of the data.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="width">
        /// Number of bytes: 1, 2, 4 or 8.
        /// </param>
        protected void WriteDataOf(DecodedOperand operand, uint address, ulong value, byte width)
        {
            if ((operand.Prefix & OperandPrefix.ALT) == 0)
            {
                WriteMemoryValue(address, value, width);
                return;
            }

            cpu.UseAlternativeDomain(true);
            WriteMemoryValue(address, value, width);
            cpu.UseAlternativeDomain(false);
        }

        /// <summary>
        /// Read multi-byte value from memory (uses SystemBus endianness)
        /// </summary>
        /// <param name="address">Starting address</param>
        /// <param name="width">Number of bytes to read (1, 2, 4, or 8)</param>
        /// <returns>Value read from memory</returns>
        protected ulong ReadMemoryValue(uint address, byte width)
        {
            switch (width)
            {
                case 1: // BY (byte)
                    return cpu.ReadVirtualMemory(address) & 0xFF;

                case 2: // H (halfword)
                    return cpu.ReadVirtualMemory16(address);

                case 4: // W, F (word/float)
                    return cpu.ReadVirtualMemory32(address);

                case 8: // D (double float)
                    // ND-500 is BIG ENDIAN: the HIGH 32 bits live at the lower address and the
                    // LOW 32 bits at address+4 (matching the D register pair En=high, An=low).
                    // ReadVirtualMemory64 does exactly that AND stops at the first fault between
                    // the two halves (see its remarks / nd_split_faulted), so a page fault on the
                    // first half does not issue the second from inside the dispatched handler.
                    return cpu.ReadVirtualMemory64(address);

                default:
                    // DEBUG: Logger.Log($"ND-500: Invalid data width {width} in ReadMemoryValue at PC={regs.PC:X8}", Logger.LogLevel.Warning);
                    return 0;
            }
        }

        /// <summary>
        /// Write operand value based on addressing mode.
        ///
        /// Handles the following addressing modes:
        /// - REGISTER (0xD0-0xD3): Direct write to integer register I1-I4
        /// - Memory modes (LOCAL, RECORD, ABSOLUTE, etc.): Write to computed effective address
        ///
        /// Constants (CONSTANT, CONSTANT_SHORT) are write-protected and will raise a trap.
        ///
        /// ND-500 Reference Manual: "When using the integer registers for BIt, BYte
        /// and Halfword, the unused upper part of the register is always zero-filled
        /// rather than sign-extended when data is loaded to the register."
        /// </summary>
        /// <param name="operand">Decoded operand information containing addressing mode and target</param>
        /// <param name="value">Value to write (masked to data width)</param>
        /// <param name="dataType">Data type determines which register set to use for REGISTER mode</param>
        /// <param name="dataWidth">Data width in bytes (1=BY, 2=H, 4=W, 8=D)</param>
        protected void WriteOperandValue(DecodedOperand operand, ulong value, DataType dataType, byte dataWidth)
        {
            // DEBUG: Debug.WriteLine($"[WriteOperandValue] Mode={operand.Mode}, RegNum={operand.RegisterNumber}, NeedsMemoryRead={operand.NeedsMemoryRead}, value=0x{value:X8}");

            // Constants cannot be written to (both CONSTANT and CONSTANT_SHORT)
            if (DestinationRefused(operand))
            {
                return;
            }

            // Register write - dispatch based on data type
            // Per ND-500 Reference Manual (page 901):
            // - I1-I4: integer registers for word and partial word operations
            // - A1-A4: float registers for real number arithmetic
            // - D1-D4 (A+E): double registers for double precision
            if (operand.Mode == AddressingMode.REGISTER)
            {
                // DEBUG: Debug.WriteLine($"[WriteOperandValue] Writing 0x{value:X16} to register {operand.RegisterNumber} (dataType={dataType}, dataWidth={dataWidth})");
                WriteRegisterValue(operand.RegisterNumber, value, dataType, dataWidth);
                return;
            }

            // Memory write (covers all memory-based addressing modes)
            if (operand.NeedsMemoryRead)
            {
                // DEBUG: Debug.WriteLine($"[WriteOperandValue] Writing to memory at 0x{operand.EffectiveAddress:X8}");

                // BIT type special case: read-modify-write single bit in byte
                // Per ND-500 Reference Manual Section 7.2.1: bit 0 = LSB (rightmost)
                if (dataType == DataType.BI)
                {
                    byte byteValue = (byte)ReadDataOf(operand, operand.EffectiveAddress, 1);
                    byte mask = (byte)(1 << operand.BitPosition);
                    if ((value & 1) != 0)
                    {
                        byteValue |= mask;  // Set bit
                    }
                    else
                    {
                        byteValue &= (byte)~mask;  // Clear bit
                    }
                    WriteDataOf(operand, operand.EffectiveAddress, byteValue, 1);
                    return;
                }

                WriteDataOf(operand, operand.EffectiveAddress, value, dataWidth);
                return;
            }

            // Unknown/unsupported mode - this should not happen for valid operands
            // DEBUG: Logger.Log($"ND-500: ERROR - Unsupported addressing mode {operand.Mode} for write at PC={regs.PC:X8}", Logger.LogLevel.Warning);
            // DEBUG: Logger.Log($"  Operand details: IsWritable={operand.IsWritable}, BaseReg={operand.BaseReg}, Displacement={operand.Displacement}", Logger.LogLevel.Warning);
        }

        /// <summary>
        /// A constant as destination is an illegal operand specifier (ND-05.009.4, 6.5.3.2).
        /// </summary>
        /// <remarks>
        /// An instruction that can find another trap before its store calls this first, so that only this one comes.
        /// </remarks>
        /// <param name="operand">
        /// The destination.
        /// </param>
        /// <returns>
        /// True when the operand is a constant and the trap is given.
        /// </returns>
        private bool DestinationRefused(DecodedOperand operand)
        {
            if (!operand.IsConstant)
            {
                return false;
            }

            // DEBUG: Logger.Log($"ND-500: Attempt to write to constant at PC={regs.PC:X8}", Logger.LogLevel.Warning);
            cpu.TrapIllegalOperand(regs.PC, "Write to constant operand");
            return true;
        }

        /// <summary>
        /// The same as <see cref="DestinationRefused"/> for the quotient of DIV3, DIV4, UDIV and REM, which is only written.
        /// </summary>
        /// <remarks>
        /// The ND-500 refuses it before the division. The ND-5000 finds it at the store, when a zero divisor has set DZ. (Norsk Data's test
        /// program, TRAP-N-4, has both machines.) The destination of DIV2 is read first, and both machines refuse it then.
        /// </remarks>
        /// <param name="operand">
        /// The quotient operand.
        /// </param>
        /// <param name="divisorIsZero">
        /// The divisor is zero.
        /// </param>
        /// <returns>
        /// True when the operand is a constant and the trap is given.
        /// </returns>
        private bool QuotientRefused(DecodedOperand operand, bool divisorIsZero)
        {
            if (operand.IsConstant && divisorIsZero && cpu.Generation == Servicer.Nd500Generation.ND5000)
            {
                regs.ST.DZ = true;
            }

            return DestinationRefused(operand);
        }

        /// <summary>
        /// Write multi-byte value to memory (uses SystemBus endianness)
        /// </summary>
        /// <param name="address">Starting address</param>
        /// <param name="value">Value to write</param>
        /// <param name="width">Number of bytes to write (1, 2, 4, or 8)</param>
        protected void WriteMemoryValue(uint address, ulong value, byte width)
        {
            switch (width)
            {
                case 1: // BY (byte)
                    cpu.WriteVirtualMemory(address, (byte)(value & 0xFF));
                    break;

                case 2: // H (halfword)
                    cpu.WriteVirtualMemory16(address, (ushort)(value & 0xFFFF));
                    break;

                case 4: // W, F (word/float)
                    cpu.WriteVirtualMemory32(address, (uint)(value & 0xFFFFFFFF));
                    break;

                case 8: // D (double float)
                    // ND-500 is BIG ENDIAN: write the HIGH 32 bits to the lower address and the
                    // LOW 32 bits to address+4. WriteVirtualMemory64 does exactly that AND stops at
                    // the first fault between halves (mirror image of the width-8 read above), so a
                    // page fault on the high half does not store the low half from inside a handler.
                    cpu.WriteVirtualMemory64(address, value);
                    break;

                default:
                    // DEBUG: Logger.Log($"ND-500: Invalid data width {width} in WriteMemoryValue at PC={regs.PC:X8}", Logger.LogLevel.Warning);
                    break;
            }
        }

        #endregion

        #region Integer Register Access Helpers

        /// <summary>
        /// Write to integer register (I1-I4)
        /// Accessible as BIn, BYn, Hn, Wn depending on data type
        /// </summary>
        /// <param name="regNum">Register number (1-4)</param>
        /// <param name="value">Value to write (32-bit)</param>
        protected void WriteIntegerRegister(byte regNum, uint value)
        {
            switch (regNum)
            {
                case 1: regs.I1 = value; break;
                case 2: regs.I2 = value; break;
                case 3: regs.I3 = value; break;
                case 4: regs.I4 = value; break;
                default:
                    // DEBUG: Logger.Log($"ND-500: Invalid integer register {regNum} at PC={regs.PC:X8}", Logger.LogLevel.Warning);
                    break;
            }
        }

        /// <summary>
        /// Read from integer register (I1-I4)
        /// </summary>
        /// <param name="regNum">Register number (1-4)</param>
        /// <returns>Register value (32-bit)</returns>
        protected uint ReadIntegerRegister(byte regNum)
        {
            return regNum switch
            {
                1 => regs.I1,
                2 => regs.I2,
                3 => regs.I3,
                4 => regs.I4,
                _ => 0
            };
        }

        #endregion

        #region Float Register Access Helpers

        /// <summary>
        /// Write to single-precision float register (A1-A4)
        /// </summary>
        /// <param name="regNum">Register number (1-4)</param>
        /// <param name="value">Value to write (32-bit float)</param>
        protected void WriteFloatRegister(byte regNum, uint value)
        {
            switch (regNum)
            {
                case 1: regs.A1 = value; break;
                case 2: regs.A2 = value; break;
                case 3: regs.A3 = value; break;
                case 4: regs.A4 = value; break;
                default:
                    // DEBUG: Logger.Log($"ND-500: Invalid float register {regNum} at PC={regs.PC:X8}", Logger.LogLevel.Warning);
                    break;
            }
        }

        /// <summary>
        /// Read from single-precision float register (A1-A4)
        /// </summary>
        /// <param name="regNum">Register number (1-4)</param>
        /// <returns>Register value (32-bit)</returns>
        protected uint ReadFloatRegister(byte regNum)
        {
            return regNum switch
            {
                1 => regs.A1,
                2 => regs.A2,
                3 => regs.A3,
                4 => regs.A4,
                _ => 0
            };
        }

        /// <summary>
        /// Write to double-precision float register (Dn = An:En)
        /// D1 = A1:E1, D2 = A2:E2, D3 = A3:E3, D4 = A4:E4 - An is the HIGH half,
        /// En the LOW half. See <see cref="ReadDoubleRegister"/> for the evidence.
        /// </summary>
        /// <param name="regNum">Register number (1-4)</param>
        /// <param name="value">Value to write (64-bit double)</param>
        protected void WriteDoubleRegister(byte regNum, ulong value)
        {
            uint highPart = (uint)(value >> 32);
            uint lowPart = (uint)(value & 0xFFFFFFFF);

            // Store in An (HIGH 32 bits) and En (LOW 32 bits)
            switch (regNum)
            {
                case 1:
                    regs.A1 = highPart;
                    regs.E1 = lowPart;
                    break;
                case 2:
                    regs.A2 = highPart;
                    regs.E2 = lowPart;
                    break;
                case 3:
                    regs.A3 = highPart;
                    regs.E3 = lowPart;
                    break;
                case 4:
                    regs.A4 = highPart;
                    regs.E4 = lowPart;
                    break;
                default:
                    // DEBUG: Logger.Log($"ND-500: Invalid double register {regNum} at PC={regs.PC:X8}", Logger.LogLevel.Warning);
                    break;
            }
        }

        /// <summary>
        /// Read from double-precision float register (Dn = An:En), where An is the
        /// HIGH half and En the LOW half.
        /// </summary>
        /// <remarks>
        /// Primary evidence (1988): the dbx opcode table baseline/ucb/dbx/ops.nd500 gives
        /// "neg f" and "neg d" the SAME octal opcode 0224 (0x94) - one instruction serves
        /// both widths. That is only possible if a float and a double keep their sign bit in
        /// the same physical register, i.e. An. It also matches the data formats: an ND-500
        /// single (sign|exp9|mant22) is bit-for-bit the top 32 bits of an ND-500 double
        /// (sign|exp9|mant54) - verified against the 1988 libc, where genlib/atof.o stores
        /// 10.0 as 0x4110000000000000 and the assembler emits ".float 10.0" as 0x41100000.
        ///
        /// With the halves swapped, NEG on a negative double flipped a bit in the mantissa's
        /// low word instead of the sign, so the 1988 libc's iszero_d() never took the absolute
        /// value of its argument and ecvt() decided every value was "close enough" to every
        /// power of ten - printf("%f") printed a 170-digit run of 1000...000 for any double.
        /// </remarks>
        /// <param name="regNum">Register number (1-4)</param>
        /// <returns>Register value (64-bit)</returns>
        protected ulong ReadDoubleRegister(byte regNum)
        {
            return regNum switch
            {
                1 => ((ulong)regs.A1 << 32) | regs.E1,
                2 => ((ulong)regs.A2 << 32) | regs.E2,
                3 => ((ulong)regs.A3 << 32) | regs.E3,
                4 => ((ulong)regs.A4 << 32) | regs.E4,
                _ => 0
            };
        }

        #endregion

        #region Float Operand IEEE-754 Conversion Helpers

        /// <summary>
        /// Read a float/double operand (register or memory) as an IEEE-754 double.
        ///
        /// Used only by LOOP/LOOPI/LOOPD (Loop.cs/Loopi.cs/Loopd.cs). For those
        /// instructions the A/E float registers hold raw IEEE-754 bits directly
        /// (single precision in An, double precision split low32=An/high32=En) --
        /// NOT the ND-500 native bias-256 format (<see cref="ND500Float"/>/
        /// <see cref="ND500Double"/>). This mirrors the C reference's
        /// nd500_read_operand_as_ieee_float(), whose comment states "Register values
        /// are stored as IEEE-754 format directly (matching C# emulator)". This helper
        /// simply reinterprets the raw operand bits (via <see cref="ReadOperandValue"/>)
        /// as IEEE-754 so callers can do ordinary floating point arithmetic/comparisons,
        /// then write the result back with <see cref="WriteOperandAsIeeeFloat"/>.
        ///
        /// Does NOT special-case CONSTANT operands -- callers that must treat a constant
        /// operand as an integer-to-float conversion (e.g. LOOP/LOOPI/LOOPD step/limit
        /// operands, which may be integer constants even in F/D variants) must check
        /// <c>operand.Mode</c> themselves before calling this.
        /// </summary>
        /// <param name="operand">Decoded float or double operand (register or memory)</param>
        /// <param name="isDouble">True to read as double (D) precision, false for single (F)</param>
        /// <returns>The operand's value converted to an IEEE-754 double</returns>
        protected double ReadOperandAsIeeeFloat(DecodedOperand operand, bool isDouble)
        {
            // Read ND-500 NATIVE float/double bits (bias-256, M in [0.5,1), exp==0 => 0)
            // and CONVERT to an IEEE-754 value for arithmetic -- mirrors the native
            // reference path (Add.cs: ND500Float/ND500Double.ToIeee754*) and the now-native
            // C reference nd500_read_operand_as_ieee_float().
            // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
            if (isDouble)
            {
                ulong bits = ReadOperandValue(operand, DataType.D, 8);
                return ((ND500Double)bits).NativeToDouble();
            }
            else
            {
                uint bits = (uint)ReadOperandValue(operand, DataType.F, 4);
                return ((ND500Float)bits).NativeToDouble();
            }
        }

        /// <summary>
        /// Write an IEEE-754 double value to a float/double operand (register or memory),
        /// CONVERTING it to ND-500 NATIVE bias-256 bits first (see
        /// <see cref="ReadOperandAsIeeeFloat"/>). Reference: ND-500 Reference Manual 2.5.1.4 / 2.5.3.6.
        /// </summary>
        /// <param name="operand">Decoded float or double operand (register or memory)</param>
        /// <param name="value">Value to write, expressed as an IEEE-754 double</param>
        /// <param name="isDouble">True to write as double (D) precision, false for single (F)</param>
        /// <returns>The ND-500 native bias-256 bits that were written (useful for Z/S flag updates)</returns>
        protected ulong WriteOperandAsIeeeFloat(DecodedOperand operand, double value, bool isDouble)
        {
            // CONVERT the IEEE-754 result back to ND-500 NATIVE float/double bits
            // (bias-256, M in [0.5,1)) before storing -- mirrors the native reference
            // path (Add.cs: ND500Float/ND500Double.FromIeee754*) and the now-native
            // C reference nd500_write_operand_from_ieee_float().
            // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
            if (isDouble)
            {
                ulong bits = (ulong)ND500Double.FromDoubleNative(value, out _, out _);
                WriteOperandValue(operand, bits, DataType.D, 8);
                return bits;
            }
            else
            {
                uint bits = (uint)ND500Float.FromDoubleNative(value, out _, out _);
                WriteOperandValue(operand, bits, DataType.F, 4);
                return bits;
            }
        }

        /// <summary>
        /// Read a float/double REGISTER as an IEEE-754 double. Register mirror of
        /// <see cref="ReadOperandAsIeeeFloat"/>: the A/E float registers hold ND-500
        /// NATIVE bias-256 bits (single precision in An, double precision split
        /// low32=An/high32=En), so this CONVERTS those native bits to an IEEE-754
        /// value (ToIeee754*). Used by MULAD's float path (multiply-add against Rn).
        /// Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
        /// </summary>
        /// <param name="regNum">Register number (1-4)</param>
        /// <param name="isDouble">True to read as double (D) precision, false for single (F)</param>
        /// <returns>The register's value converted to an IEEE-754 double</returns>
        protected double ReadRegisterAsIeeeFloat(byte regNum, bool isDouble)
        {
            // ND-500 NATIVE float/double register bits CONVERTED to IEEE-754.
            // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
            return isDouble
                ? ((ND500Double)ReadDoubleRegister(regNum)).NativeToDouble()
                : ((ND500Float)ReadFloatRegister(regNum)).NativeToDouble();
        }

        /// <summary>
        /// Shared tail for floating-point arithmetic instructions (ADD3/SUB2/SUB3/
        /// MUL2/MUL3/MULAD/DIV2/DIV3 float paths). Mirrors the C reference
        /// nd500_float_finish(). Given the IEEE-754 result, sets Z,S from the result,
        /// clears C and O (Reference "unlisted-bit" rule 4040), sets FU/FO conditionally,
        /// and raises the FO/FU trap. Returns the ND-500 NATIVE bias-256 result bits
        /// (float in low 32, double in 64) -- Z/S are taken from those native bits --
        /// for the caller to store to a register (matches <see cref="WriteOperandAsIeeeFloat"/>).
        /// Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
        /// </summary>
        /// <param name="result">The arithmetic result as an IEEE-754 double</param>
        /// <param name="isDouble">True for double (D) precision, false for single (F)</param>
        /// <returns>The ND-500 native bias-256 result bits</returns>
        protected ulong FloatFinish(double result, bool isDouble)
        {
            // Convert the result to ND-500 NATIVE bias-256 bits via the full-range codec,
            // which also reports floating overflow/underflow by the native exponent range
            // (Reference Manual: a signed exponent requiring more than 9 bits -> e_field>511
            // = FO, e_field<1 = FU). Z/S are taken from those native bits. This replaces the
            // earlier host-double isinf/1e-38 heuristic (which used the narrower IEEE range).
            ulong resultBits;
            bool zero, sign;
            bool codecOvfl, codecUnfl;
            if (isDouble)
            {
                resultBits = (ulong)ND500Double.FromDoubleNative(result, out codecOvfl, out codecUnfl);
                zero = (resultBits & 0x7FFFFFFFFFFFFFFFul) == 0;   // native zero (exp==0 => all-zero)
                sign = (resultBits & 0x8000000000000000ul) != 0;
            }
            else
            {
                resultBits = (uint)ND500Float.FromDoubleNative(result, out codecOvfl, out codecUnfl);
                zero = ((uint)resultBits & 0x7FFFFFFF) == 0;       // native zero (exp==0 => all-zero)
                sign = ((uint)resultBits & 0x80000000) != 0;
            }

            bool fovfl = codecOvfl || double.IsInfinity(result) || double.IsNaN(result);
            bool funfl = !fovfl && codecUnfl;

            regs.ST.Z = zero && !funfl;   // off after an underflow, see FloatArithmeticStatus
            regs.ST.S = sign;
            regs.ST.C = false;   // cleared (rule 4040)
            regs.ST.O = false;   // cleared (rule 4040)
            regs.ST.FO = fovfl;
            regs.ST.FU = funfl;

            if (fovfl)
                cpu.TrapFloatingOverflow(regs.PC, "floating overflow");
            else if (funfl)
                cpu.TrapFloatingUnderflow(regs.PC, "floating underflow");

            return resultBits;
        }

        /// <summary>
        /// Read a LOOP/LOOPI/LOOPD step or limit operand as an IEEE-754 double. A CONSTANT
        /// operand follows ND-05.009.4 Table 13 as in every other F and D instruction: a short,
        /// byte or halfword constant is an integer and is converted; a word constant is the float
        /// itself (F) or the upper half of the double (D); a :D constant is the double itself (D)
        /// or an illegal operand specifier (F). <see cref="ReadOperandAsIeeeFloat"/> does all of it.
        /// </summary>
        /// <param name="operand">Decoded step/limit operand (constant, register, or memory)</param>
        /// <param name="isDouble">True to read the operand as double (D) precision, false for single (F)</param>
        /// <returns>The operand's value converted to an IEEE-754 double</returns>
        protected double ReadOperandAsIeeeFloatOrIntConstant(DecodedOperand operand, bool isDouble)
        {
            // Until 2026-12-30 every constant was read here as a 32-bit INTEGER. A word constant
            // 2.0 became the limit 1082130432, and a :D constant ended in an illegal operand trap.
            return ReadOperandAsIeeeFloat(operand, isDouble);
        }

        #endregion

        #region Register Value Access Helpers

        /// <summary>
        /// Read register value based on data type (integer or float registers)
        /// BI, BY and H take only their own bits of the register: what an earlier word left in the
        /// upper part does not count.
        /// </summary>
        /// <param name="registerNumber">Register number (1-4)</param>
        /// <param name="dataType">Data type determines which register set to use</param>
        /// <param name="dataWidth">Data width in bytes</param>
        /// <returns>Register value as ulong</returns>
        protected ulong ReadRegisterValue(byte registerNumber, DataType dataType, byte dataWidth)
        {
            if (dataType == DataType.F)
            {
                return ReadFloatRegister(registerNumber);
            }
            else if (dataType == DataType.D)
            {
                return ReadDoubleRegister(registerNumber);
            }
            else
            {
                return MaskToDataType(ReadIntegerRegister(registerNumber), dataType);
            }
        }

        /// <summary>
        /// Write register value based on data type (integer or float registers)
        /// ND-500 Reference Manual: "When using the integer registers for BIt, BYte
        /// and Halfword, the unused upper part of the register is always zero-filled
        /// rather than sign-extended when data is loaded to the register."
        /// </summary>
        /// <param name="registerNumber">Register number (1-4)</param>
        /// <param name="value">Value to write</param>
        /// <param name="dataType">Data type determines which register set to use</param>
        /// <param name="dataWidth">Data width in bytes</param>
        protected void WriteRegisterValue(byte registerNumber, ulong value, DataType dataType, byte dataWidth)
        {
            if (dataType == DataType.F)
            {
                WriteFloatRegister(registerNumber, (uint)(value & 0xFFFFFFFF));
            }
            else if (dataType == DataType.D)
            {
                WriteDoubleRegister(registerNumber, value);
            }
            else
            {
                // Zero-fill upper bits for BI, BY, and H data types
                uint maskedValue = dataType switch
                {
                    DataType.BI => (uint)(value & 0x1),
                    DataType.BY => (uint)(value & 0xFF),
                    DataType.H => (uint)(value & 0xFFFF),
                    _ => (uint)(value & 0xFFFFFFFF)  // W - full 32-bit
                };
                WriteIntegerRegister(registerNumber, maskedValue);
            }
        }

        /// <summary>
        /// Check if a result value is negative based on data type
        /// </summary>
        /// <param name="value">Value to check</param>
        /// <param name="dataType">Data type determines which bit is the sign bit</param>
        /// <returns>True if value is negative</returns>
        protected bool IsNegativeResult(ulong value, DataType dataType)
        {
            return dataType switch
            {
                DataType.BI => (value & 0x01) != 0,
                DataType.BY => (value & 0x80) != 0,
                DataType.H => (value & 0x8000) != 0,
                DataType.W => (value & 0x80000000) != 0,
                DataType.F => (value & 0x80000000) != 0,
                DataType.D => (value & 0x8000000000000000ul) != 0,
                _ => false
            };
        }

        #endregion

        #region Arithmetic Helpers

        /// <summary>
        /// Mask value to data type width (with zero-extension)
        /// Used for BI, BY, H types to clear upper bits
        /// </summary>
        /// <param name="value">Value to mask</param>
        /// <param name="dataType">Data type</param>
        /// <returns>Masked value</returns>
        protected uint MaskToDataType(uint value, DataType dataType)
        {
            return dataType switch
            {
                DataType.BI => value & 0x1,
                DataType.BY => value & 0xFF,
                DataType.H => value & 0xFFFF,
                _ => value  // W, F, D - no masking needed
            };
        }

        /// <summary>
        /// Detect integer overflow for addition
        /// Overflow occurs when adding two numbers of the same sign produces opposite sign
        /// </summary>
        /// <param name="a">First operand</param>
        /// <param name="b">Second operand</param>
        /// <param name="result">Result</param>
        /// <param name="dataType">Data type (determines sign bit position)</param>
        /// <returns>True if overflow occurred</returns>
        protected bool DetectAddOverflow(ulong a, ulong b, ulong result, DataType dataType)
        {
            ulong signBit = dataType switch
            {
                DataType.BY => 0x80,
                DataType.H => 0x8000,
                DataType.W => 0x80000000,
                _ => 0
            };

            // Overflow if both operands have same sign and result has different sign
            bool aSign = (a & signBit) != 0;
            bool bSign = (b & signBit) != 0;
            bool resultSign = (result & signBit) != 0;

            return (aSign == bSign) && (aSign != resultSign);
        }

        /// <summary>
        /// Detect integer overflow for subtraction
        /// Overflow occurs when subtracting numbers of opposite sign produces wrong sign
        /// </summary>
        /// <param name="a">Minuend</param>
        /// <param name="b">Subtrahend</param>
        /// <param name="result">Result</param>
        /// <param name="dataType">Data type (determines sign bit position)</param>
        /// <returns>True if overflow occurred</returns>
        protected bool DetectSubOverflow(ulong a, ulong b, ulong result, DataType dataType)
        {
            ulong signBit = dataType switch
            {
                DataType.BY => 0x80,
                DataType.H => 0x8000,
                DataType.W => 0x80000000,
                _ => 0
            };

            // Overflow if operands have opposite signs and result has wrong sign
            bool aSign = (a & signBit) != 0;
            bool bSign = (b & signBit) != 0;
            bool resultSign = (result & signBit) != 0;

            return (aSign != bSign) && (aSign != resultSign);
        }

        #endregion

        #region BCD and String Descriptor Helpers

        /// <summary>
        /// Load a string descriptor from memory for BCD/ASCII operations
        /// </summary>
        /// <param name="operand">Operand containing descriptor address</param>
        /// <param name="isBcdPacked">True if this is for BCD packed operations</param>
        /// <param name="isAscii">True if this is for ASCII operations</param>
        /// <returns>Loaded string descriptor</returns>
        protected StringDescriptor LoadStringDescriptor(DecodedOperand operand, bool isBcdPacked = false, bool isAscii = false)
        {
            // Get descriptor address from operand
            uint descriptorAddress = operand.EffectiveAddress;
            return LoadStringDescriptor(descriptorAddress, operand, isBcdPacked, isAscii);
        }

        /// <summary>
        /// Loads a string descriptor. "If the ALT prefix is used, the descriptor is found in the current domain. Only the byte string is found in the
        /// alternative domain" (14.1).
        /// </summary>
        /// <param name="descriptorAddress">
        /// The address of the descriptor.
        /// </param>
        /// <param name="operand">
        /// The operand that names it.
        /// </param>
        /// <param name="isBcdPacked">
        /// True for a packed decimal number.
        /// </param>
        /// <param name="isAscii">
        /// True for an ASCII number.
        /// </param>
        /// <returns>
        /// The descriptor.
        /// </returns>
        protected StringDescriptor LoadStringDescriptor(uint descriptorAddress, DecodedOperand operand, bool isBcdPacked = false, bool isAscii = false)
        {
            StringDescriptor descriptor = StringDescriptor.LoadFromMemory(cpu, descriptorAddress, isBcdPacked, isAscii);
            descriptor.InAlternativeDomain = (operand.Prefix & OperandPrefix.ALT) != 0;
            return descriptor;
        }

        /// <summary>
        /// Read the raw signed decimal digit value encoded by a packed BCD descriptor,
        /// WITHOUT applying the descriptor's scaling factor. Shared by
        /// <see cref="ReadPackedBcdValue"/> (which applies the "storage" scaling
        /// direction used by PADD/PSUB/PMPY/PUPACK/PCOMP/PSHIFT) and
        /// <see cref="ReadPackedBcdValueScaledForPwconv"/> (PWCONV needs the opposite
        /// scaling direction -- see that method's remarks).
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <returns>The unscaled signed BCD digit value, or 0 if the descriptor/digits are invalid (a trap has already been raised)</returns>
        private decimal ReadPackedBcdDigitsRaw(StringDescriptor descriptor)
        {
            // Calculate bytes needed based on sign representation
            int bytesNeeded = CalculateBcdBytesNeeded(descriptor.FieldWidth, descriptor.SignRepresentation);
            var bcdData = new byte[bytesNeeded];

            // Read BCD data from memory
            for (int i = 0; i < bytesNeeded; i++)
            {
                bcdData[i] = (byte)(cpu.ReadVirtualMemory(descriptor.BaseAddress + (uint)i) & 0xFF);
            }

            // Extract sign and determine digit start position based on sign representation
            int signNibble = 0x0C; // Default positive
            int digitStartNibble = 0;
            int digitCount = descriptor.FieldWidth;

            switch (descriptor.SignRepresentation)
            {
                case SignRepresentation.EmbeddedTrailing:
                    // Sign is in low nibble of last byte
                    signNibble = bcdData[bytesNeeded - 1] & 0x0F;
                    break;

                case SignRepresentation.SeparateTrailing:
                    // Sign is in the last byte (low nibble)
                    signNibble = bcdData[bytesNeeded - 1] & 0x0F;
                    break;

                case SignRepresentation.EmbeddedLeading:
                    // Sign is in high nibble of first byte
                    signNibble = (bcdData[0] >> 4) & 0x0F;
                    digitStartNibble = 1; // Skip first nibble
                    break;

                case SignRepresentation.SeparateLeading:
                    // Sign is in first byte (low nibble)
                    signNibble = bcdData[0] & 0x0F;
                    digitStartNibble = 2; // Skip first byte = 2 nibbles
                    break;

                case SignRepresentation.Unsigned:
                    signNibble = 0x0F; // Unsigned
                    break;
            }

            bool isNegative = IsNegativeBcdSign(signNibble);

            // Extract digits and build value (most significant first)
            decimal value = 0;
            int nibbleIndex = digitStartNibble;

            for (int i = 0; i < digitCount; i++)
            {
                int byteIdx = nibbleIndex / 2;
                bool highNibble = (nibbleIndex % 2) == 0;

                int nibble;
                if (highNibble)
                {
                    nibble = (bcdData[byteIdx] >> 4) & 0x0F;
                }
                else
                {
                    nibble = bcdData[byteIdx] & 0x0F;
                }

                // Validate BCD digit (0-9)
                if (nibble > 9)
                {
                    cpu.TrapInvalidOperation(regs.PC, $"Invalid BCD digit: {nibble:X}");
                    return 0;
                }

                value = value * 10 + nibble;
                nibbleIndex++;
            }

            // Apply sign
            if (isNegative)
            {
                value = -value;
            }

            return value;
        }

        /// <summary>
        /// Read a packed BCD value from memory using a string descriptor
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <returns>BCD value as decimal</returns>
        protected decimal ReadPackedBcdValue(StringDescriptor descriptor)
        {
            if (!descriptor.IsBcdPacked)
            {
                throw new InvalidOperationException("Descriptor is not for BCD packed operations");
            }

            // "A field width of zero will cause a descriptor-range trap condition. The
            // address is not checked" (manual, DESCRIPTOR FORMAT FOR ASCII AND BCD). It was
            // raising an invalid operation, a different condition and a different bit.
            if (descriptor.FieldWidth == 0)
            {
                cpu.TrapDescriptorRange(regs.PC, 0, 0, 0, 0);
                return 0;
            }

            if (!descriptor.IsValid())
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid BCD descriptor");
                return 0;
            }

            decimal value = ReadPackedBcdDigitsRaw(descriptor);

            // Apply scaling factor
            if (descriptor.ScalingFactor != 0)
            {
                decimal scaleFactor = (decimal)Math.Pow(10, -descriptor.ScalingFactor);
                value *= scaleFactor;
            }

            return value;
        }

        /// <summary>
        /// Read a packed BCD value from memory for PWCONV, applying PWCONV's scaling
        /// direction. PWCONV (packed-BCD -&gt; binary word) and WPCONV (binary word -&gt;
        /// packed-BCD) are inverses: WPCONV stores <c>digits = binaryValue * 10^-SC</c>
        /// (see <see cref="WritePackedBcdValue"/> and the ComprehensiveBcdGenerator
        /// reference model's CreateWpconvScenario), so recovering the binary value must
        /// invert that: <c>binaryValue = digits * 10^SC</c> -- the OPPOSITE sign exponent
        /// from the shared <see cref="ReadPackedBcdValue"/> used by PADD/PSUB/PMPY/etc.
        /// Confirmed against ComprehensiveBcdGenerator.CreatePwconvScenario, which scales
        /// the raw digit value by literal <c>10^SC</c> (multiply for SC&gt;0, divide for SC&lt;0).
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <returns>BCD value as decimal, scaled per PWCONV's convention</returns>
        protected decimal ReadPackedBcdValueScaledForPwconv(StringDescriptor descriptor)
        {
            if (!descriptor.IsBcdPacked)
            {
                throw new InvalidOperationException("Descriptor is not for BCD packed operations");
            }

            if (!descriptor.IsValid())
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid BCD descriptor");
                return 0;
            }

            decimal value = ReadPackedBcdDigitsRaw(descriptor);

            if (descriptor.ScalingFactor != 0)
            {
                decimal scaleFactor = (decimal)Math.Pow(10, descriptor.ScalingFactor);
                value *= scaleFactor;
            }

            return value;
        }

        /// <summary>
        /// Write a packed BCD value to memory using a string descriptor
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <param name="value">Decimal value to write</param>
        protected void WritePackedBcdValue(StringDescriptor descriptor, decimal value)
        {
            if (!descriptor.IsBcdPacked)
            {
                throw new InvalidOperationException("Descriptor is not for BCD packed operations");
            }

            if (!descriptor.IsValid())
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid BCD descriptor");
                return;
            }

            // Apply scaling factor for BCD storage
            // Note: For WPCONV, negative scaling means multiply by 10^|SC| to get BCD digits
            if (descriptor.ScalingFactor != 0)
            {
                decimal scaleFactor = (decimal)Math.Pow(10, -descriptor.ScalingFactor);
                value *= scaleFactor;
            }

            // Convert decimal to BCD
            bool isNegative = value < 0;
            decimal absValue = Math.Abs(value);
            long intValue = (long)Math.Truncate(absValue);

            // Check if value fits in field width
            long maxValue = (long)Math.Pow(10, descriptor.FieldWidth) - 1;
            if (intValue > maxValue)
            {
                // NOTE: The reference model (ComprehensiveBcdGenerator.CalculateWpconvFlags)
                // encodes "BCD field-width overflow" using the O (Overflow, bit 9, 0x200)
                // and K (bit 8, 0x100) status bits -- e.g. ST=0x300 for Wpconv_Overflow_FW4
                // -- NOT the BO (BCD Overflow, bit 15, 0x8000) bit despite the name. BO is
                // reserved for a different (ignorable-trap) condition the corpus does not
                // exercise here; match the corpus exactly.
                regs.ST.O = true;
                regs.ST.K = true;
                // Truncate to field width (keep lower digits)
                intValue = intValue % (maxValue + 1);
            }

            // Calculate bytes needed based on sign representation
            int bytesNeeded = CalculateBcdBytesNeeded(descriptor.FieldWidth, descriptor.SignRepresentation);
            var bcdData = new byte[bytesNeeded];

            // Extract digits from value (most significant first)
            var digits = new byte[descriptor.FieldWidth];
            long temp = intValue;
            for (int i = descriptor.FieldWidth - 1; i >= 0; i--)
            {
                digits[i] = (byte)(temp % 10);
                temp /= 10;
            }

            // Pack digits into bytes based on sign representation
            int nibbleIndex = 0;

            switch (descriptor.SignRepresentation)
            {
                case SignRepresentation.EmbeddedLeading:
                    // High nibble of first byte is sign
                    bcdData[0] = (byte)(GetBcdSignNibble(isNegative, descriptor.SignRepresentation) << 4);
                    nibbleIndex = 1;
                    break;

                case SignRepresentation.SeparateLeading:
                    // First byte is sign
                    bcdData[0] = (byte)GetBcdSignNibble(isNegative, descriptor.SignRepresentation);
                    nibbleIndex = 2;
                    break;

                default:
                    nibbleIndex = 0;
                    break;
            }

            // Pack digits
            for (int i = 0; i < descriptor.FieldWidth; i++)
            {
                int byteIdx = nibbleIndex / 2;
                bool highNibble = (nibbleIndex % 2) == 0;

                if (highNibble)
                {
                    bcdData[byteIdx] |= (byte)(digits[i] << 4);
                }
                else
                {
                    bcdData[byteIdx] |= digits[i];
                }
                nibbleIndex++;
            }

            // Add trailing sign if needed
            switch (descriptor.SignRepresentation)
            {
                case SignRepresentation.EmbeddedTrailing:
                    // Per the reference model (ComprehensiveBcdGenerator.SetupBcdData):
                    //   ODD field width  -> the last digit already occupies the HIGH nibble
                    //                       of the last byte (packed by the loop above); OR
                    //                       the sign into the LOW nibble of that SAME byte.
                    //   EVEN field width -> all digit pairs fully filled the preceding
                    //                       bytes, so the sign gets its OWN trailing byte,
                    //                       and the sign nibble goes in the LOW nibble of
                    //                       THAT byte (e.g. 0x0C), never the high nibble of
                    //                       a following byte (0xC0). The previous code used
                    //                       (nibbleIndex % 2 == 0) to decide high-vs-low,
                    //                       which put an even-width sign in the wrong (high)
                    //                       nibble of the fresh separate byte -- corpus
                    //                       byte layout mismatch for every even field width.
                    if (descriptor.FieldWidth % 2 == 1)
                    {
                        bcdData[bytesNeeded - 1] |= (byte)GetBcdSignNibble(isNegative, descriptor.SignRepresentation);
                    }
                    else
                    {
                        bcdData[bytesNeeded - 1] = (byte)GetBcdSignNibble(isNegative, descriptor.SignRepresentation);
                    }
                    break;

                case SignRepresentation.SeparateTrailing:
                    // Last byte is sign
                    bcdData[bytesNeeded - 1] = (byte)GetBcdSignNibble(isNegative, descriptor.SignRepresentation);
                    break;
            }

            // Write BCD data to memory
            for (int i = 0; i < bytesNeeded; i++)
            {
                cpu.WriteVirtualMemory(descriptor.BaseAddress + (uint)i, bcdData[i]);
            }
        }

        /// <summary>
        /// Check if a BCD sign nibble represents a negative value
        /// </summary>
        /// <param name="signNibble">BCD sign nibble</param>
        /// <returns>True if negative</returns>
        private bool IsNegativeBcdSign(int signNibble)
        {
            return signNibble == 0x0B || signNibble == 0x0D; // 1011 or 1101
        }

        /// <summary>
        /// Calculate the number of bytes needed to store BCD data with given field width and sign representation
        /// </summary>
        /// <param name="fieldWidth">Number of digits in the BCD field</param>
        /// <param name="signRep">Sign representation type</param>
        /// <returns>Number of bytes needed to store the BCD data</returns>
        private int CalculateBcdBytesNeeded(int fieldWidth, SignRepresentation signRep)
        {
            // Each digit takes one nibble (4 bits), so 2 digits per byte
            // Sign handling depends on representation:
            switch (signRep)
            {
                case SignRepresentation.EmbeddedTrailing:
                case SignRepresentation.EmbeddedLeading:
                    // Sign embedded in one nibble, so total nibbles = fieldWidth + 1
                    return (fieldWidth + 1 + 1) / 2; // +1 for sign nibble, +1 for rounding up

                case SignRepresentation.SeparateTrailing:
                case SignRepresentation.SeparateLeading:
                    // Sign takes a separate byte, digits take (fieldWidth + 1) / 2 bytes
                    return 1 + (fieldWidth + 1) / 2; // 1 byte for sign + bytes for digits

                case SignRepresentation.Unsigned:
                default:
                    // No sign, just digits: (fieldWidth + 1) / 2 bytes (rounded up)
                    return (fieldWidth + 1) / 2;
            }
        }

        /// <summary>
        /// Get BCD sign nibble for the given sign and representation
        /// </summary>
        /// <param name="isNegative">True if value is negative</param>
        /// <param name="signRep">Sign representation</param>
        /// <returns>BCD sign nibble</returns>
        private int GetBcdSignNibble(bool isNegative, SignRepresentation signRep)
        {
            if (signRep == SignRepresentation.Unsigned)
            {
                return 0x0F; // Unsigned
            }

            return isNegative ? 0x0D : 0x0C; // Minus or Plus (1101 or 1100)
        }

        /// <summary>
        /// Perform packed BCD addition
        /// </summary>
        /// <param name="a">First BCD value</param>
        /// <param name="b">Second BCD value</param>
        /// <returns>Sum as decimal</returns>
        protected decimal PackedBcdAdd(decimal a, decimal b)
        {
            decimal result = a + b;

            // Check for BCD overflow (result exceeds field capacity)
            // This is a simplified check - real implementation would check against descriptor field width
            if (Math.Abs(result) > 9999999999999999999999999999m) // Max 28-digit decimal
            {
                regs.ST.BO = true; // BCD overflow
                regs.ST.K = true;  // K flag set on overflow
            }

            return result;
        }

        /// <summary>
        /// Perform packed BCD subtraction
        /// </summary>
        /// <param name="a">Minuend</param>
        /// <param name="b">Subtrahend</param>
        /// <returns>Difference as decimal</returns>
        protected decimal PackedBcdSubtract(decimal a, decimal b)
        {
            decimal result = a - b;

            // Check for BCD overflow
            if (Math.Abs(result) > 9999999999999999999999999999m)
            {
                regs.ST.BO = true;
                regs.ST.K = true;
            }

            return result;
        }

        /// <summary>
        /// Perform packed BCD multiplication
        /// </summary>
        /// <param name="a">First BCD value</param>
        /// <param name="b">Second BCD value</param>
        /// <returns>Product as decimal</returns>
        protected decimal PackedBcdMultiply(decimal a, decimal b)
        {
            decimal result = a * b;

            // Check for BCD overflow
            if (Math.Abs(result) > 9999999999999999999999999999m)
            {
                regs.ST.BO = true;
                regs.ST.K = true;
            }

            return result;
        }

        /// <summary>
        /// Read an ASCII decimal value from memory using a string descriptor
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <returns>ASCII value as decimal</returns>
        protected decimal ReadAsciiValue(StringDescriptor descriptor)
        {
            if (!descriptor.IsAscii)
            {
                throw new InvalidOperationException("Descriptor is not for ASCII operations");
            }

            if (!descriptor.IsValid())
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid ASCII descriptor");
                return 0;
            }

            // Read ASCII data from memory
            var asciiData = new byte[descriptor.FieldWidth];
            for (int i = 0; i < descriptor.FieldWidth; i++)
            {
                asciiData[i] = (byte)(cpu.ReadVirtualMemory(descriptor.BaseAddress + (uint)i) & 0xFF);
            }

            // Convert ASCII to decimal
            decimal value = 0;
            decimal multiplier = 1;
            bool isNegative = false;
            bool foundDigit = false;

            // Process ASCII characters based on sign representation
            switch (descriptor.SignRepresentation)
            {
                case SignRepresentation.EmbeddedTrailing:
                    // Process from left to right, handle embedded sign in rightmost byte
                    for (int i = 0; i < descriptor.FieldWidth - 1; i++)
                    {
                        byte asciiByte = asciiData[i];
                        if (asciiByte >= 0x30 && asciiByte <= 0x39) // '0' to '9'
                        {
                            value = value * 10 + (asciiByte - 0x30);
                            foundDigit = true;
                        }
                        else if (asciiByte == 0x20) // Space - skip
                        {
                            continue;
                        }
                        else
                        {
                            cpu.TrapInvalidOperation(regs.PC, $"Invalid ASCII digit: {asciiByte:X2}");
                            return 0;
                        }
                    }
                    // Handle embedded sign in rightmost byte
                    byte signByte = asciiData[descriptor.FieldWidth - 1];
                    if (signByte >= 0x70 && signByte <= 0x79) // Overpunch negative 0-9
                    {
                        isNegative = true;
                        value = value * 10 + (signByte - 0x70);
                        foundDigit = true;
                    }
                    else if (signByte >= 0x60 && signByte <= 0x69) // Overpunch positive 0-9
                    {
                        value = value * 10 + (signByte - 0x60);
                        foundDigit = true;
                    }
                    else if (signByte >= 0x30 && signByte <= 0x39) // Regular digit
                    {
                        value = value * 10 + (signByte - 0x30);
                        foundDigit = true;
                    }
                    else
                    {
                        cpu.TrapInvalidOperation(regs.PC, $"Invalid ASCII sign digit: {signByte:X2}");
                        return 0;
                    }
                    break;

                case SignRepresentation.SeparateTrailing:
                    // Process digits, then handle separate sign
                    for (int i = 0; i < descriptor.FieldWidth - 1; i++)
                    {
                        byte asciiByte = asciiData[i];
                        if (asciiByte >= 0x30 && asciiByte <= 0x39) // '0' to '9'
                        {
                            value = value * 10 + (asciiByte - 0x30);
                            foundDigit = true;
                        }
                        else if (asciiByte == 0x20) // Space - skip
                        {
                            continue;
                        }
                        else
                        {
                            cpu.TrapInvalidOperation(regs.PC, $"Invalid ASCII digit: {asciiByte:X2}");
                            return 0;
                        }
                    }
                    // Handle separate sign
                    byte signChar = asciiData[descriptor.FieldWidth - 1];
                    if (signChar == 0x2D) // '-'
                    {
                        isNegative = true;
                    }
                    else if (signChar != 0x2B && signChar != 0x20) // Not '+' or space
                    {
                        cpu.TrapInvalidOperation(regs.PC, $"Invalid ASCII sign: {signChar:X2}");
                        return 0;
                    }
                    break;

                case SignRepresentation.Unsigned:
                    // Process all bytes as digits
                    for (int i = 0; i < descriptor.FieldWidth; i++)
                    {
                        byte asciiByte = asciiData[i];
                        if (asciiByte >= 0x30 && asciiByte <= 0x39) // '0' to '9'
                        {
                            value = value * 10 + (asciiByte - 0x30);
                            foundDigit = true;
                        }
                        else if (asciiByte == 0x20) // Space - skip
                        {
                            continue;
                        }
                        else
                        {
                            cpu.TrapInvalidOperation(regs.PC, $"Invalid ASCII digit: {asciiByte:X2}");
                            return 0;
                        }
                    }
                    break;

                default:
                    cpu.TrapInvalidOperation(regs.PC, $"Unsupported ASCII sign representation: {descriptor.SignRepresentation}");
                    return 0;
            }

            if (!foundDigit)
            {
                cpu.TrapInvalidOperation(regs.PC, "No valid digits found in ASCII field");
                return 0;
            }

            if (isNegative)
            {
                value = -value;
            }

            // Apply scaling factor
            if (descriptor.ScalingFactor != 0)
            {
                decimal scaleFactor = (decimal)Math.Pow(10, -descriptor.ScalingFactor);
                value *= scaleFactor;
            }

            return value;
        }

        /// <summary>
        /// Write an ASCII decimal value to memory using a string descriptor
        /// </summary>
        /// <param name="descriptor">String descriptor</param>
        /// <param name="value">Decimal value to write</param>
        protected void WriteAsciiValue(StringDescriptor descriptor, decimal value)
        {
            if (!descriptor.IsAscii)
            {
                throw new InvalidOperationException("Descriptor is not for ASCII operations");
            }

            if (!descriptor.IsValid())
            {
                cpu.TrapInvalidOperation(regs.PC, "Invalid ASCII descriptor");
                return;
            }

            // Apply scaling factor
            if (descriptor.ScalingFactor != 0)
            {
                decimal scaleFactor = (decimal)Math.Pow(10, descriptor.ScalingFactor);
                value *= scaleFactor;
            }

            // Convert decimal to ASCII
            decimal absValue = Math.Abs(value);
            int intValue = (int)Math.Truncate(absValue);
            bool isNegative = (value < 0);

            // Convert to string of digits
            string digitString = intValue.ToString();

            // Pad with leading zeros if needed
            if (digitString.Length < descriptor.FieldWidth)
            {
                digitString = digitString.PadLeft(descriptor.FieldWidth, '0');
            }

            var asciiData = new byte[descriptor.FieldWidth];

            // Convert based on sign representation
            switch (descriptor.SignRepresentation)
            {
                case SignRepresentation.EmbeddedTrailing:
                    // Convert digits to ASCII, embed sign in rightmost
                    for (int i = 0; i < descriptor.FieldWidth; i++)
                    {
                        if (i < digitString.Length)
                        {
                            char digit = digitString[i];
                            if (i == digitString.Length - 1) // Last digit
                            {
                                // Embed sign
                                if (isNegative)
                                {
                                    asciiData[i] = (byte)(digit + 0x40); // Overpunch negative
                                }
                                else
                                {
                                    asciiData[i] = (byte)(digit + 0x30); // Regular digit
                                }
                            }
                            else
                            {
                                asciiData[i] = (byte)digit;
                            }
                        }
                        else
                        {
                            asciiData[i] = 0x30; // '0'
                        }
                    }
                    break;

                case SignRepresentation.SeparateTrailing:
                    // Convert digits, add separate sign
                    for (int i = 0; i < descriptor.FieldWidth - 1; i++)
                    {
                        if (i < digitString.Length)
                        {
                            asciiData[i] = (byte)digitString[i];
                        }
                        else
                        {
                            asciiData[i] = 0x30; // '0'
                        }
                    }
                    // Add separate sign
                    asciiData[descriptor.FieldWidth - 1] = isNegative ? (byte)0x2D : (byte)0x2B; // '-' or '+'
                    break;

                case SignRepresentation.Unsigned:
                    // Convert all digits
                    for (int i = 0; i < descriptor.FieldWidth; i++)
                    {
                        if (i < digitString.Length)
                        {
                            asciiData[i] = (byte)digitString[i];
                        }
                        else
                        {
                            asciiData[i] = 0x30; // '0'
                        }
                    }
                    break;

                default:
                    cpu.TrapInvalidOperation(regs.PC, $"Unsupported ASCII sign representation: {descriptor.SignRepresentation}");
                    return;
            }

            // Write ASCII data to memory
            for (int i = 0; i < descriptor.FieldWidth; i++)
            {
                cpu.WriteVirtualMemory(descriptor.BaseAddress + (uint)i, asciiData[i]);
            }
        }

        #endregion

    }
}

