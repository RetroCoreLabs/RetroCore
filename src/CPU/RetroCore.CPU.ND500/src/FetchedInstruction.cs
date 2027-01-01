//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Decoded operand information for ND-500 instructions
    /// Contains all addressing mode details and operand values
    /// </summary>
    public class DecodedOperand
    {
        /// <summary>
        /// Addressing mode classification
        /// </summary>
        public AddressingMode Mode { get; set; }

        /// <summary>
        /// Operand prefix flags (ALT/DESC)
        /// </summary>
        public OperandPrefix Prefix { get; set; }

        /// <summary>
        /// True when ALT or DESC is used where 8.2.1 and 8.15 do not allow it: the operand gives trap 34.
        /// </summary>
        public bool HasIllegalPrefix { get; set; }

        /// <summary>
        /// Descriptor register number (1-4) if DESC prefix present
        /// </summary>
        public byte DescRegister { get; set; }

        /// <summary>
        /// Base register used for addressing
        /// </summary>
        public BaseRegister BaseReg { get; set; }

        /// <summary>
        /// Register number (1-4) for register-based modes
        /// </summary>
        public byte RegisterNumber { get; set; }

        /// <summary>
        /// Displacement value for memory addressing modes
        /// </summary>
        public int Displacement { get; set; }

        /// <summary>
        /// Absolute address for ABSOLUTE mode
        /// </summary>
        public uint AbsoluteAddress { get; set; }

        /// <summary>
        /// Constant/immediate value
        /// </summary>
        public long ConstantValue { get; set; }

        /// <summary>
        /// True when the operand is a constant: short constant (address codes 00H-3FH) or a
        /// constant with a data part (Appendix A). Only then is <see cref="ConstantValue"/> the
        /// operand's value.
        /// </summary>
        public bool IsConstant => Mode == AddressingMode.CONSTANT_SHORT || Mode == AddressingMode.CONSTANT;

        /// <summary>
        /// Is indirect addressing (@b.N modes)
        /// </summary>
        public bool IsIndirect { get; set; }

        /// <summary>
        /// Is post-indexed (b.N+ modes)
        /// </summary>
        public bool IsPostIndexed { get; set; }

        /// <summary>
        /// Data part size in bytes (0, 1, 2, 4, 8)
        /// </summary>
        public DataPartSize DataSize { get; set; }

        /// <summary>
        /// Effective address (calculated during address computation)
        /// </summary>
        public uint EffectiveAddress { get; set; }

        /// <summary>
        /// Needs memory read (false for register/constant modes)
        /// </summary>
        public bool NeedsMemoryRead { get; set; }

        /// <summary>
        /// Can be destination operand (writable)
        /// </summary>
        public bool IsWritable { get; set; }

        // ═══════════════════════════════════════════════════════
        // OPERAND METADATA (from instruction definition)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Operand role (Source, Destination, etc.)
        /// Set from instruction metadata during decode
        /// </summary>
        public OperandRole Role { get; set; }

        /// <summary>
        /// Access pattern (Read, Write, ReadWrite)
        /// Set from instruction metadata during decode
        /// </summary>
        public OperandAccess Access { get; set; }

        /// <summary>
        /// Data type constraint for this operand
        /// Set from instruction metadata during decode
        /// </summary>
        public OperandDataTypeConstraint TypeConstraint { get; set; }

        /// <summary>
        /// Actual data type used for this operand
        /// Computed from instruction's data type and constraint
        /// </summary>
        public DataType ActualDataType { get; set; }

        /// <summary>
        /// Bit position (0-7) for BIT type operands.
        /// Used with BIT (BI) addressing where the index register provides
        /// a bit offset from the base address. The effective address is
        /// computed as: byte_addr = base + (bit_index / 8), and this field
        /// stores (bit_index % 8).
        /// </summary>
        public byte BitPosition { get; set; }
    }

    /// <summary>
    /// Fetched and decoded ND-500 instruction
    /// Contains raw opcode, instruction metadata, and decoded operands
    /// </summary>
    public class FetchedInstruction : FetchedInstructionBase
    {
        /// <summary>
        /// Maximum operands for variable-operand instructions (CALL, CALLG)
        /// 2 fixed operands + up to 256 argument operands
        /// </summary>
        public const int MaxVariableOperands = 258;

        public FetchedInstruction(uint address)
        {
            base.StartAddress = address;
            Operands = new DecodedOperand[MaxVariableOperands]; // Support variable operand instructions
        }

        public Instruction? Instruction { get { if (base.instruction is Instruction) { return (Instruction)base.instruction; } else { return null; } } }

        #region Instruction Metadata

        // Note: Raw opcode is available as base.OpCode (inherited from FetchedInstructionBase)

        /// <summary>
        /// Opcode length in bytes (1 or 2)
        /// </summary>
        public byte OpcodeLength { get; set; }

        /// <summary>
        /// Instruction mnemonic (from lookup)
        /// </summary>
        public string Mnemonic { get; set; } = "UNKNOWN";

        /// <summary>
        /// Instruction class/category
        /// </summary>
        public InstructionClass InstructionClass { get; set; } = InstructionClass.UNKNOWN;

        /// <summary>
        /// Data type (bi, by, h, w, f, d)
        /// </summary>
        public DataType DataType { get; set; }

        /// <summary>
        /// Data width in bytes (0, 1, 2, 4, 8)
        /// </summary>
        public byte DataWidth { get; set; }

        /// <summary>
        /// Has register variant (r1-4 in instruction)
        /// </summary>
        public bool HasRegisterVariant { get; set; }

        /// <summary>
        /// Target register number (1-4) if HasRegisterVariant
        /// </summary>
        public byte TargetRegister { get; set; }

        /// <summary>
        /// Uses float registers (A1-A4) vs integer (I1-I4)
        /// </summary>
        public bool UsesFloatRegisters { get; set; }

        /// <summary>
        /// Number of operands (0-4)
        /// </summary>
        public byte OperandCount { get; set; }

        /// <summary>
        /// Decoded operands array
        /// </summary>
        public DecodedOperand[] Operands { get; set; }

        #endregion

        #region Execution Metadata

        /// <summary>
        /// Total instruction length in bytes (for PC increment)
        /// </summary>
        public byte TotalLength { get; set; }

        /// <summary>
        /// Updates status flags (ST register)
        /// </summary>
        public bool UpdatesFlags { get; set; }

        /// <summary>
        /// Is branch instruction (changes PC)
        /// </summary>
        public bool IsBranch { get; set; }

        /// <summary>
        /// Is conditional branch
        /// </summary>
        public bool IsConditional { get; set; }

        /// <summary>
        /// Is subroutine call
        /// </summary>
        public bool IsCall { get; set; }

        /// <summary>
        /// Is return from subroutine
        /// </summary>
        public bool IsReturn { get; set; }

        /// <summary>
        /// Accesses memory (read or write)
        /// </summary>
        public bool AccessesMemory { get; set; }

        /// <summary>
        /// Has side effects (memory write, I/O, etc.)
        /// </summary>
        public bool HasSideEffects { get; set; }

        #endregion

        #region Helper Methods

        /// <summary>
        /// Get operand by index (0-3)
        /// </summary>
        public DecodedOperand GetOperand(int index)
        {
            if (index < 0 || index >= OperandCount)
                throw new IndexOutOfRangeException($"Operand index {index} out of range (count={OperandCount})");
            return Operands[index];
        }

        /// <summary>
        /// Get data width from data type
        /// </summary>
        public static byte GetDataWidth(DataType dataType)
        {
            switch (dataType)
            {
                case DataType.NONE: return 0;
                case DataType.BI: return 1; // Bit operations access single bytes (bit extracted from byte)
                case DataType.BY: return 1;
                case DataType.H: return 2;
                case DataType.W: return 4;
                case DataType.F: return 4;
                case DataType.D: return 8;
                default: return 0;
            }
        }

        #endregion
    }
}
