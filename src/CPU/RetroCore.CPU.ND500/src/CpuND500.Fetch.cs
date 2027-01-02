//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class CpuND500
    {
        /// <summary>
        /// Current byte offset during instruction fetch/decode
        /// </summary>
        private uint fetchOffset;

        /// <summary>
        /// Fetch and decode an ND-500 instruction from the given address
        /// </summary>
        /// <param name="address">Virtual Memory address</param>
        /// <returns>Fully decoded instruction</returns>
        public FetchedInstruction FetchInstruction(uint address)
        {
            fetchOffset = address;
            FetchedInstruction fi = new FetchedInstruction(address);

            // STEP 1: Read opcode (1 or 2 bytes)
            byte firstByte = ReadByteAtOffset();
            byte secondByte = PeekByteAtOffset();
            ushort opcode;
            byte opcodeLength;

            // ===================================================================
            // CRITICAL: Big-endian byte order for ND-500 target
            // ===================================================================
            // ND-500 CPU: Big-endian
            // Binary files: Big-endian format (for ND-500 target)
            // Host machine: Little-endian (x86), but we READ big-endian data
            //
            // OPCODE FORMAT (ND-500 big-endian):
            //   1-byte opcodes: 0x00-0xFB (first byte < 0xFC)
            //   2-byte opcodes: 0xFC00-0xFFFF (first byte >= 0xFC)
            //
            // IN MEMORY (big-endian file):
            //   2-byte opcode 0xFDBB: [FD][BB] (high byte first)
            //   1-byte opcode 0xBB:   [BB] (single byte)
            //
            // DETECTION:
            //   Check FIRST byte: if >= 0xFC, it's a 2-byte opcode
            //   Otherwise, it's a 1-byte opcode
            // ===================================================================
            if (firstByte >= 0xFC)  // Check FIRST byte for big-endian
            {
                // 2-byte opcode: Big-endian format
                secondByte = ReadByteAtOffset(); // Consume the second byte
                opcode = (ushort)((firstByte << 8) | secondByte);  // Big-endian: high byte first
                opcodeLength = 2;
            }
            else
            {
                // 1-byte opcode
                opcode = firstByte;
                opcodeLength = 1;
            }

            fi.OpcodeLength = opcodeLength;
            fi.OpCode = opcode;  // Base class property

            // STEP 2: Look up instruction metadata
            fi.instruction = instructionset.FindInstruction(opcode);

            // Extract mnemonic from instruction (temporary until dictionary is populated)
            if (fi.Instruction != null)
            {
                fi.Mnemonic = fi.Instruction.OpCodeName ?? "UNKNOWN";
            }

            // STEP 3: Extract instruction prefixes and determine data type
            if (fi.Instruction != null)
            {
                // Check if instruction has register variants
                fi.HasRegisterVariant = fi.Instruction.NeedsRegister;
                if (fi.HasRegisterVariant)
                {
                    fi.TargetRegister = (byte)((opcode & 0x03) + 1); // Register number from bits 1-0
                }

                // Determine data type from variant and prefixes
                fi.DataType = DetermineDataType(fi.Instruction);
                fi.DataWidth = FetchedInstruction.GetDataWidth(fi.DataType);
                fi.UsesFloatRegisters = (fi.DataType == DataType.F || fi.DataType == DataType.D);

                // Get operand count from instruction
                fi.OperandCount = fi.Instruction.OperandCount;
            }
            else
            {
                // Unknown instruction - use defaults
                fi.DataType = DataType.W;
                fi.DataWidth = 4;
                fi.OperandCount = 0;
            }

            // STEP 4: Decode operands - check for O_DIR (inline bytes) vs normal (address code)
            for (int i = 0; i < fi.OperandCount; i++)
            {
                // Get metadata for this operand from instruction
                AddressingModes allowedModes = AddressingModes.ALL;
                OperandMetadata metadata = new OperandMetadata(OperandRole.Operand, OperandAccess.Read, OperandDataTypeConstraint.SameAsInstruction);

                if (fi.Instruction != null && fi.Instruction.AllowedModes != null && i < fi.Instruction.AllowedModes.Length)
                {
                    allowedModes = fi.Instruction.AllowedModes[i];
                    metadata = fi.Instruction.Metadata[i];
                }

                // Check if this operand is O_DIR (direct/inline bytes, no address code)
                bool isDirectOperand = fi.Instruction != null && (fi.Instruction.DirectOperandMask & (1 << i)) != 0;

                if (isDirectOperand)
                {
                    // O_DIR operand: read inline bytes directly (no address code)
                    int size = (fi.Instruction != null && i < fi.Instruction.DirectOperandSizes.Length)
                        ? fi.Instruction.DirectOperandSizes[i]
                        : 4;

                    // Read inline value (big-endian - ND-500 is big-endian)
                    uint value = 0;
                    for (int b = 0; b < size; b++)
                    {
                        value = (value << 8) | ReadByteAtOffset();
                    }

                    // Create constant operand
                    fi.Operands[i] = new DecodedOperand
                    {
                        Mode = AddressingMode.CONSTANT,
                        ConstantValue = value,
                        DataSize = size switch { 1 => DataPartSize.BYTE, 2 => DataPartSize.HALFWORD, 4 => DataPartSize.WORD, 8 => DataPartSize.DOUBLE, _ => DataPartSize.NONE },
                        NeedsMemoryRead = false,
                        IsWritable = false,
                        Role = metadata.Role,
                        Access = metadata.Access,
                        TypeConstraint = metadata.DataTypeConstraint,
                        ActualDataType = GetOperandDataType(metadata.DataTypeConstraint, fi.DataType)
                    };
                }
                else
                {
                    // Normal operand: decode using address code
                    fi.Operands[i] = DecodeOperand(fi.DataWidth, allowedModes, metadata, fi.DataType);
                }
            }

            // STEP 5: Handle variable operands for CALL/CALLG/POLY
            // For these instructions, operand 1 contains the count of additional argument operands
            if (fi.Instruction != null && fi.Instruction.HasVariableOperands && fi.OperandCount >= 2)
            {
                // Get argument count from operand 1 (already decoded as constant)
                uint varArgCount = 0;
                if (fi.Operands[1] != null)
                {
                    varArgCount = (uint)fi.Operands[1].ConstantValue;
                }

                // POLY (manual: tn POLY <x>,<m>,<cm>..<c0>) carries the polynomial
                // DEGREE m in the count operand but m+1 coefficient operands follow.
                // Without this bias a degree-0 POLY decoded zero extras, leaving the
                // trailing coefficient bytes in the stream and derailing the PC.
                uint extraCount = varArgCount;
                if (fi.Instruction.FunctionName == "Poly")
                {
                    // ND-05.009.4 12.3: "<m> must always be a positive constant less than 256,
                    // otherwise an illegal operand specifier trap condition occurs." A degree that
                    // is not a constant gives no coefficient count, so no coefficient is decoded;
                    // Poly() raises IOS. (ConstantValue of such an operand is not a degree.)
                    extraCount = fi.Operands[1] != null && fi.Operands[1].IsConstant ? varArgCount + 1 : 0;
                }

                // Decode additional argument operands (up to 256)
                if (extraCount > 0 && extraCount <= 256)
                {
                    // Default metadata for argument operands (address operands)
                    OperandMetadata argMetadata = new OperandMetadata(OperandRole.Source, OperandAccess.Read, OperandDataTypeConstraint.WordOnly);
                    OperandMetadata coefficientMetadata = new OperandMetadata(OperandRole.Source, OperandAccess.Read, OperandDataTypeConstraint.SameAsInstruction);

                    for (uint i = 0; i < extraCount; i++)
                    {
                        int opIndex = 2 + (int)i;
                        if (opIndex >= FetchedInstruction.MaxVariableOperands)
                            break;

                        // Decode argument operand - all argument addresses use general addressing (W size),
                        // and the coefficients of POLY have the type of the instruction
                        fi.Operands[opIndex] = fi.Instruction.FunctionName == "Poly"
                            ? DecodeOperand(fi.DataWidth, AddressingModes.ALL, coefficientMetadata, fi.DataType)
                            : DecodeOperand(4, AddressingModes.ALL, argMetadata, DataType.W);
                    }

                    // Update operand count to include variable arguments
                    fi.OperandCount = (byte)(2 + extraCount);
                }
            }

            // STEP 6: Compute effective address for memory operands (requires CPU state)
            // An operand is finished before the next one: its descriptor may count an index register that the next one uses. After a trap no
            // further operand is looked at.
            ClearDescriptorCounts();
            for (int i = 0; i < fi.OperandCount; i++)
            {
                if (_insideStep && InstructionAborted)
                {
                    break;
                }

                ref var op = ref fi.Operands[i];
                if (op != null)
                {
                    // CALL and CALLG: "ALT prefix on routine argument ... or non-constant number of arguments" is an illegal operand specifier (6.5.3.2).
                    if (_insideStep && (fi.OpCode == 0xC3 || fi.OpCode == 0xB5)
                        && ((i == 1 && !op.IsConstant) || (i >= 2 && (op.Prefix & OperandPrefix.ALT) != 0)))
                    {
                        TrapIllegalOperand(regs.PC, "CALL: ALT prefix on an argument, or a number of arguments that is not a constant");
                        break;
                    }

                    op.EffectiveAddress = AddressOperand(op, fi.Instruction != null ? fi.Instruction.UseOf(i) : OperandUse.Data);
                }
            }

            // STEP 7: Set total instruction length
            fi.TotalLength = (byte)(fetchOffset - address);
            fi.InstructionSize = fi.TotalLength;

            // STEP 8: Set execution metadata (from instruction lookup)
            SetExecutionMetadata(fi);

            return fi;
        }

        /// <summary>
        /// Compute effective memory address for a decoded operand.
        /// Handles base registers (B, R, I1-I4), displacements, absolute addressing,
        /// optional indirection and post-indexing. Hooks are provided for DESC/ALT.
        /// </summary>
        /// <summary>
        /// Compute effective memory address for a decoded operand.
        /// NOTE: Made internal so CALL/CALLG can recompute at execution time.
        /// </summary>
        /// <summary>
        /// Description of the most recent operand whose effective address was computed:
        /// addressing mode, index register, displacement and the address that came out.
        /// </summary>
        /// <remarks>
        /// A trap reports only the address it refused. That is not enough to tell an operand
        /// the program meant from one the emulator mis-decoded - "read of 0x0000000A" could be
        /// a pre-indexed operand off a zero index register, an indirect read through a null
        /// pointer, or a bad displacement, and they have completely different causes. This
        /// records which it was, so the MMU's refusal can name it.
        /// </remarks>
        public string LastOperandAddressing { get; private set; }

        /// <summary>
        /// Which instruction <see cref="LastOperandAddressing"/> was computed for, and a counter
        /// that increases every time it is rewritten.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a trap record cannot just print the operand</b></para>
        /// The operand description survives past the instruction that produced it, so a trap
        /// raised by anything OTHER than the current instruction prints a description belonging
        /// to an earlier one - and it reads perfectly. Standoff 275 hit exactly that: a
        /// protection record showed the swapper's <c>B</c> and <c>R</c> beside the domain's live
        /// registers, and the mismatch was only caught because those two register sets happened
        /// to be recognisable. Standoff 277 is then blocked on the same doubt from the other
        /// side - an <c>ea</c> that looks meaningfully related to a fault address, with no way to
        /// tell whether the two came from one access.
        /// Stamping the record with its instruction turns that from a judgement call into a
        /// comparison: if this does not equal the trap's <c>P1</c>, the operand is stale and must
        /// not be reasoned about.
        /// </remarks>
        public uint LastOperandForInstruction { get; private set; }

        /// <summary>
        /// Increments every time <see cref="LastOperandAddressing"/> is rewritten.
        /// </summary>
        public ulong LastOperandSeq { get; private set; }


        internal uint ComputeEffectiveAddress(DecodedOperand operand)
        {
            if (!operand.NeedsMemoryRead) return 0;

            // The decoder has done it, and a second look at the descriptor would count its index register again.
            if ((operand.Prefix & OperandPrefix.DESC) != 0) return operand.EffectiveAddress;

            return ComputeAddress(operand, operand.ActualDataType);
        }

        /// <summary>
        /// The address that the address code gives, before a DESC prefix is looked at.
        /// </summary>
        /// <param name="operand">
        /// The operand.
        /// </param>
        /// <param name="dataType">
        /// The type of the elements that a post-index counts.
        /// </param>
        /// <returns>
        /// The address, or 0 after a trap.
        /// </returns>
        private uint ComputeAddress(DecodedOperand operand, DataType dataType)
        {

            uint address = 0;
            int displacement = operand.Displacement;

            switch (operand.Mode)
            {
                case AddressingMode.ABSOLUTE:
                case AddressingMode.ABSOLUTE_PI:
                    // Absolute address read from data part
                    address = (uint)operand.AbsoluteAddress;
                    break;

                case AddressingMode.LOCAL:
                case AddressingMode.LOCAL_PI:
                case AddressingMode.LOCAL_IND:
                case AddressingMode.LOCAL_IND_PI:
                    // B + displacement
                    address = (uint)((int)regs.B + displacement);
                    break;

                case AddressingMode.LOCAL_SHORT:
                    // B + (embedded * 4) already stored in Displacement
                    address = (uint)((int)regs.B + displacement);
                    break;

                case AddressingMode.RECORD:
                    // R + displacement
                    address = (uint)((int)regs.R + displacement);
                    break;

                case AddressingMode.RECORD_SHORT:
                    // R + (embedded * 4) already in Displacement
                    address = (uint)((int)regs.R + displacement);
                    break;

                case AddressingMode.PREINDEXED:
                // I[n] + displacement
                {
                    uint baseReg = operand.RegisterNumber switch { 1 => regs.I1, 2 => regs.I2, 3 => regs.I3, 4 => regs.I4, _ => 0u };
                    address = (uint)((int)baseReg + displacement);
                }
                break;

                case AddressingMode.CONSTANT:
                case AddressingMode.CONSTANT_SHORT:
                case AddressingMode.REGISTER:
                    // Not a memory operand
                    return 0;

                default:
                    return 0;
            }

            // Record the pre-indirection address too: an indirect operand that lands somewhere
            // wild is usually a NULL POINTER IN MEMORY, not a bad base or displacement, and
            // only the before/after pair tells them apart.
            uint addressBeforeIndirect = address;

            // Record BEFORE the indirect read: that read goes through the data MMU and can
            // itself trap, in which case this is the only description that survives.
            LastOperandForInstruction = _currentInstructionAddress;
            LastOperandSeq++;
            LastOperandAddressing =
                $"mode={operand.Mode} reg={operand.RegisterNumber} disp={displacement} "
                + $"B=0x{regs.B:X8} R=0x{regs.R:X8} "
                + $"I1=0x{regs.I1:X8} I2=0x{regs.I2:X8} I3=0x{regs.I3:X8} I4=0x{regs.I4:X8} "
                + $"-> ea=0x{address:X8}"
                + (operand.IsIndirect ? " (about to indirect through it)" : "");

            // Indirection: read the 32-bit address pointed to by current address
            if (operand.IsIndirect)
            {
                address = ReadUInt32BE(address);
                LastOperandForInstruction = _currentInstructionAddress;
                LastOperandSeq++;
                LastOperandAddressing =
                    $"mode={operand.Mode} reg={operand.RegisterNumber} disp={displacement} "
                    + $"B=0x{regs.B:X8} R=0x{regs.R:X8} "
                    + $"I1=0x{regs.I1:X8} I2=0x{regs.I2:X8} I3=0x{regs.I3:X8} I4=0x{regs.I4:X8} "
                    + $"-> pointer@0x{addressBeforeIndirect:X8} held 0x{address:X8}";
            }

            // Post-indexing: add I[reg] * scale for *_PI modes
            // CRITICAL: Index register value is multiplied by data type size (scale factor)
            // Per ND-500 Reference Manual: post-indexed addressing scales by element size
            // EXCEPTION: BIT (BI) type uses special bit addressing where index is a BIT offset
            if (operand.IsPostIndexed)
            {
                uint idx = operand.RegisterNumber switch { 1 => regs.I1, 2 => regs.I2, 3 => regs.I3, 4 => regs.I4, _ => 0u };

                address = AddPostIndex(operand, address, idx, dataType, out bool tooLarge);
                if (tooLarge)
                {
                    if (_insideStep)
                    {
                        RaiseTrap(TrapCondition.XSE, _currentInstructionAddress, 0, $"index scaling error: I{operand.RegisterNumber}=0x{idx:X8}");
                    }

                    return 0;
                }
            }

            return address;
        }

        /// <summary>
        /// Adds an index register to an address, in elements of the data type (8.2.2). For a bit it also gives the bit number in the byte.
        /// </summary>
        /// <param name="operand">
        /// The operand, which gets the bit number.
        /// </param>
        /// <param name="address">
        /// The address of element 0.
        /// </param>
        /// <param name="idx">
        /// The index register.
        /// </param>
        /// <param name="dataType">
        /// The type of the elements.
        /// </param>
        /// <param name="tooLarge">
        /// True when the index in bytes does not go into 32 bits with its sign: index scaling error, trap 32 (6.5.3.2). It never comes for bits and bytes.
        /// </param>
        /// <returns>
        /// The address of the element.
        /// </returns>
        private static uint AddPostIndex(DecodedOperand operand, uint address, uint idx, DataType dataType, out bool tooLarge)
        {
            tooLarge = false;
            // BIT addressing special case: index is bit offset, not byte offset
            // Per ND-500 Reference Manual page 133-134:
            // "Post indexing always counts the data elements from the left"
            // bn = 7 - REM(index/8) = 7 - (index % 8)
            // - Byte address = base + (bit_index / 8)
            // - Bit position = 7 - (bit_index % 8), counting from MSB
            if (dataType == DataType.BI)
            {
                operand.BitPosition = (byte)(7 - (idx & 0x07));  // bit position, counted from left
                // THE INDEX IS SIGNED, so the divide-by-8 must be an ARITHMETIC shift.
                //
                // `idx` is a uint, so `idx >> 3` is a LOGICAL shift and a small negative bit
                // index turns into a huge positive byte offset: -8 (0xFFFFFFF8) >> 3 gives
                // 0x1FFFFFFF instead of -1. Adding 0x1FFFFFFF to the base carries straight
                // out of the segment, because 0x20000000 is exactly four segments' worth on
                // the ND500 (segment = address >> 27).
                //
                // MEASURED 2026-08-28 on CONVERT-DOM-A03: `bi test $0x800A0C0+` at
                // P=0x080069ED faulted on 0x2800A0BF - the instruction names SEGMENT 1 and
                // the reference landed in SEGMENT 5, giving "PROTECT VIOLATION / DATA segment
                // READ access". Segment 5 was mapped correctly (cap 0xA001 psn=1 WRITE
                // SHARED); we simply had no business being there. Signed, the same operand
                // resolves to 0x0800A0BF - one byte back, inside the program's own data.
                //
                // Note every OTHER data type below already casts to int BEFORE scaling
                // (`scale * (int)idx`), so the BIT path was the only one getting this wrong.
                //
                // CONFIRMED AGAINST THE HARDWARE, not just against the failing program.
                // ND-05.020.01 EN ND-5000 Hardware Description, ch.9 section 9.11 "Scaling of
                // X-register": "When p = 1/8, the three MSBs shall be loaded with BIT 31 of
                // the selected X-register." That is sign extension wired in, and section 9.12
                // adds that the scaling-error check exists only for p > 1, so a 1/8 scale
                // never traps on a large result.
                //
                // The ND500 store agrees via the companion signal. CONT-STORE-10611 word
                // 004527B computes the bit position and the address in ONE microword:
                //     ALU,ANDCB A,XD,SARG B,X#0 D,BMR ... AA+AB AB,1/8IX     (short arg 7)
                // `BMR := 7 AND NOT(X#0)` is identically `7 - (x MOD 8)`, which is exactly
                // the rule the hardware description gives for its BABM signal beside the
                // sign-extended 1/8 scaler. The two halves only stay coherent for a negative
                // index if the address half floors.
                // ND-05.017.01 states it outright: "The contents of the post-index register
                // could be positive or negative."
                // CAVEAT, kept deliberately: the wire-level quote is from the ND-5000 manual;
                // the ND500 listing corroborates through the paired formula rather than
                // stating the shift itself. The scaling is selected by the AB field and no
                // microword performs the divide explicitly, so the listing alone cannot
                // settle the sign.
                // BitPosition needs no change: `7 - (idx & 7)` picks the same low bits either
                // way, so only the byte offset was affected.
                return (uint)((int)address + (((int)idx) >> 3));  // base + (bit_index / 8), SIGNED
            }

            // Standard scaling for other data types
            int scale = dataType switch
            {
                DataType.BY => 1,   // Byte
                DataType.H => 2,    // Halfword
                DataType.W => 4,    // Word
                DataType.F => 4,    // Float (same as word)
                DataType.D => 8,    // Double, and an array of descriptors
                _ => 1              // Default to byte scale
            };

            long offset = (long)scale * (int)idx;
            tooLarge = offset != (int)offset;
            return address + (uint)offset;
        }

        /// <summary>
        /// Read 32-bit big-endian value from DATA segment (for operand indirection).
        /// CRITICAL: Must use DATA MMU (ReadVirtualMemory) not PROG MMU (FetchVirtualMemory)
        /// because indirect operands read from stack/data areas, not code segment.
        /// </summary>
        private uint ReadUInt32BE(uint address)
        {
            // Read 4 bytes from DATA segment using DATA MMU translation. One request of the instruction.
            NoteDataAddress(address, false);
            bool checks = SuspendDataChecks();
            uint v = (uint)((ReadVirtualMemory(address) << 24) |
                        (ReadVirtualMemory(address + 1) << 16) |
                        (ReadVirtualMemory(address + 2) << 8) |
                        ReadVirtualMemory(address + 3));
            ResumeDataChecks(checks);
            return v;
        }

        /// <summary>
        /// Determine data type from instruction prefixes and variant
        /// </summary>
        private DataType DetermineDataType(Instruction instr)
        {
            // Count how many data type prefixes are set
            InstructionPrefixes prefixes = instr.Prefixes;
            int variantNum = instr.VariantNumber;
            int totalVariants = instr.TotalVariants;

            // If no prefixes, default to WORD (matches C implementation)
            // This is important for instructions like CALLG that use post-indexed
            // addressing - the scale factor depends on data type (W=4)
            if (prefixes == InstructionPrefixes.NONE)
                return DataType.W;

            // Build list of available data types
            var dataTypes = new System.Collections.Generic.List<DataType>();
            if ((prefixes & InstructionPrefixes.BI) != 0) dataTypes.Add(DataType.BI);
            if ((prefixes & InstructionPrefixes.BY) != 0) dataTypes.Add(DataType.BY);
            if ((prefixes & InstructionPrefixes.H) != 0) dataTypes.Add(DataType.H);
            if ((prefixes & InstructionPrefixes.W) != 0) dataTypes.Add(DataType.W);
            if ((prefixes & InstructionPrefixes.F) != 0) dataTypes.Add(DataType.F);
            if ((prefixes & InstructionPrefixes.D) != 0) dataTypes.Add(DataType.D);

            if (dataTypes.Count == 0)
                return DataType.NONE;

            // Variant number cycles through data types first, then registers
            bool hasRegVariants = (prefixes & InstructionPrefixes.R_N) != 0;
            int dataTypeCount = dataTypes.Count;
            int regCount = hasRegVariants ? 4 : 1;

            // Data type = variantNumber % dataTypeCount. The nd500-opcodes exporter emits variantNumber
            // as a DISPLACEMENT-MAJOR logical index (fixed at the source 2026-07-27 - previously it
            // emitted the raw DATATYPE-MAJOR codes[] index, which made this modulo decode e.g. H LOOPD:B
            // (opcode 0xFD24, now variant 1) as W). With the corrected numbering this modulo is right for
            // every family: single-axis instructions number 0..dataTypeCount-1, and dual-axis
            // LOOP/LOOPI/LOOPD number BY:B,H:B,W:B,F:B,D:B,BY:H,... so % dataTypeCount recovers the
            // datatype and / dataTypeCount would give the displacement size. See pcc-nd500
            // src/nd500-opcodes/nd500-opcodes.c logical_variant_number().
            int dataTypeIdx = variantNum % dataTypeCount;

            if (dataTypeIdx < dataTypes.Count)
                return dataTypes[dataTypeIdx];

            return DataType.W; // Default fallback
        }

        /// <summary>
        /// Convert AddressingMode enum value to AddressingModes bit flag
        ///
        /// AddressingMode enum values (0-14) do NOT directly map to AddressingModes bit positions.
        /// This function provides the correct mapping between decoded addressing modes and allowed mode flags.
        ///
        /// Example: AddressingMode.CONSTANT (11) maps to AddressingModes.CONSTANT (0x04), not to bit 11 (0x800).
        /// </summary>
        private AddressingModes ConvertToAllowedMode(AddressingMode mode)
        {
            switch (mode)
            {
                case AddressingMode.CONSTANT_SHORT:
                case AddressingMode.CONSTANT:
                    return AddressingModes.CONSTANT;

                case AddressingMode.LOCAL_SHORT:
                case AddressingMode.LOCAL:
                    return AddressingModes.LOCAL;

                case AddressingMode.LOCAL_PI:
                    return AddressingModes.LOCAL_POST_INDEXED;

                case AddressingMode.LOCAL_IND:
                    return AddressingModes.LOCAL_INDIRECT;

                case AddressingMode.LOCAL_IND_PI:
                    return AddressingModes.LOCAL_INDIRECT_PI;

                case AddressingMode.RECORD_SHORT:
                case AddressingMode.RECORD:
                    return AddressingModes.RECORD;

                case AddressingMode.PREINDEXED:
                    return AddressingModes.PRE_INDEXED;

                case AddressingMode.ABSOLUTE:
                    return AddressingModes.ABSOLUTE;

                case AddressingMode.ABSOLUTE_PI:
                    return AddressingModes.ABSOLUTE_PI;

                case AddressingMode.REGISTER:
                    return AddressingModes.REGISTER;

                case AddressingMode.DESCRIPTOR:
                    return AddressingModes.DESCRIPTOR_PREFIX;

                case AddressingMode.ALTERNATIVE:
                    return AddressingModes.ALTERNATIVE_PREFIX;

                default:
                    return AddressingModes.NONE;
            }
        }

        /// <summary>
        /// Validate operand addressing mode against allowed modes
        ///
        /// Special handling for O_DIR flag:
        /// O_DIR (0x20000) is a semantic flag indicating the operand represents a
        /// direct/immediate value. When O_DIR is set, CONSTANT and CONSTANT_SHORT
        /// addressing modes are implicitly allowed, even if not explicitly listed.
        /// </summary>
        private bool ValidateOperandMode(AddressingMode mode, AddressingModes allowedModes)
        {
            // Convert AddressingMode to correct AddressingModes flag
            AddressingModes modeFlag = ConvertToAllowedMode(mode);

            // Check if this flag is set in allowed modes
            bool directMatch = ((uint)allowedModes & (uint)modeFlag) != 0;
            if (directMatch)
                return true;

            // Special case: O_DIR flag allows CONSTANT addressing modes
            // Even if CONSTANT is not explicitly listed, O_DIR permits it
            bool hasODir = ((uint)allowedModes & (uint)AddressingModes.O_DIR) != 0;
            bool isConstantMode = (mode == AddressingMode.CONSTANT || mode == AddressingMode.CONSTANT_SHORT);

            if (hasODir && isConstantMode)
                return true;

            return false;
        }

        /// <summary>
        /// Get actual data type for operand considering constraints
        /// </summary>
        private DataType GetOperandDataType(OperandDataTypeConstraint constraint, DataType instructionDataType)
        {
            switch (constraint)
            {
                case OperandDataTypeConstraint.SameAsInstruction:
                    return instructionDataType;
                case OperandDataTypeConstraint.WordOnly:
                    return DataType.W;
                case OperandDataTypeConstraint.ByteOnly:
                    return DataType.BY;
                case OperandDataTypeConstraint.HalfwordOnly:
                    return DataType.H;
                case OperandDataTypeConstraint.FloatOnly:
                    return DataType.F;
                case OperandDataTypeConstraint.DoubleOnly:
                    return DataType.D;
                case OperandDataTypeConstraint.BitfieldOnly:
                    return DataType.BI;
                default:
                    return instructionDataType;
            }
        }

        /// <summary>
        /// Decode a single operand including prefixes and addressing mode
        /// </summary>
        private DecodedOperand DecodeOperand(byte dataWidth, AddressingModes allowedModes, OperandMetadata metadata, DataType instructionDataType)
        {
            DecodedOperand operand = new DecodedOperand();

            // Set metadata from instruction
            operand.Role = metadata.Role;
            operand.Access = metadata.Access;
            operand.TypeConstraint = metadata.DataTypeConstraint;
            operand.ActualDataType = GetOperandDataType(metadata.DataTypeConstraint, instructionDataType);

            // STEP 1: Check for prefixes (ALT and/or DESC)
            // Legal are ALT, DESC and ALT(DESC()) (8.2.1). Anything after that is an operand specifier that traps, and nothing more is read as a prefix.
            bool checkingPrefixes = true;
            while (checkingPrefixes && !operand.HasIllegalPrefix)
            {
                byte prefixByte = PeekByteAtOffset();
                if ((prefixByte == 0xC8 && operand.Prefix != 0) || (prefixByte >= 0xF0 && prefixByte <= 0xF3 && (operand.Prefix & OperandPrefix.DESC) != 0))
                {
                    operand.HasIllegalPrefix = true;
                }

                if (prefixByte == 0xC8)
                {
                    // ALT prefix
                    operand.Prefix |= OperandPrefix.ALT;
                    ReadByteAtOffset(); // Consume prefix
                }
                else if (prefixByte >= 0xF0 && prefixByte <= 0xF3)
                {
                    // DESC prefix (descriptor register)
                    operand.Prefix |= OperandPrefix.DESC;
                    operand.DescRegister = (byte)((prefixByte & 0x03) + 1); // 1-4
                    ReadByteAtOffset(); // Consume prefix
                }
                else
                {
                    checkingPrefixes = false;
                }
            }

            // STEP 2: Read address code byte
            byte addressCode = ReadByteAtOffset();

            // STEP 3: Classify addressing mode from address code
            operand.Mode = ClassifyAddressingMode(addressCode);

            // "All address codes except constant and register" may have a prefix (8.14, 8.15).
            if (operand.Prefix != 0
                && (operand.Mode == AddressingMode.REGISTER || operand.Mode == AddressingMode.CONSTANT || operand.Mode == AddressingMode.CONSTANT_SHORT))
            {
                operand.HasIllegalPrefix = true;
            }

            // 0C0H, 300B, is the one address code that is "not used" (the table of address codes), and an illegal operand specifier too.
            if (operand.Mode == AddressingMode.UNKNOWN)
            {
                operand.HasIllegalPrefix = true;
            }

            // STEP 3.5: Validate addressing mode against allowed modes
            if (!ValidateOperandMode(operand.Mode, allowedModes))
            {
                Logger.Log($"WARNING: Operand addressing mode {operand.Mode} not allowed at PC=0x{regs.PC:X8}. Opcode=0x{regs.fetchedInstruction?.OpCode:X4} ({regs.fetchedInstruction?.Mnemonic}). Allowed: {allowedModes}", Logger.LogLevel.Warning);
                // Continue anyway for now - actual validation can throw exception in stricter mode
            }

            // STEP 4: Decode mode-specific data
            switch (operand.Mode)
            {
                case AddressingMode.CONSTANT_SHORT:
                    // Store the raw 6 bits (0-63) here; the value is SIGN-extended when READ, in
                    // SignExtendConstant, per ND-500 Ref Manual Table 13 (SX for :S with ALL data
                    // types): 0x00-0x1F = 0..31, 0x20-0x3F = -32..-1. (Earlier comment claimed short
                    // constants were "unsigned per SINTRAN" - that is WRONG; ReadOperandValue ->
                    // SignExtendConstant sign-extends, and both nd500x and the ND-5000 microword agree.)
                    operand.ConstantValue = (int)(addressCode & 0x3F);
                    operand.DataSize = DataPartSize.NONE;
                    operand.NeedsMemoryRead = false;
                    operand.IsWritable = false;
                    break;

                case AddressingMode.LOCAL_SHORT:
                    // Displacement in bits 5-0, multiplied by 4
                    operand.Displacement = (addressCode & 0x3F) * 4;
                    operand.BaseReg = BaseRegister.B;
                    operand.DataSize = DataPartSize.NONE;
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.RECORD_SHORT:
                    // Displacement in bits 5-0, multiplied by 4
                    operand.Displacement = (addressCode & 0x3F) * 4;
                    operand.BaseReg = BaseRegister.R;
                    operand.DataSize = DataPartSize.NONE;
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.LOCAL:
                    // Local with data part (0xC1-0xC3)
                    // IMPORTANT: Per ND-05.009.4 Section 8.4, displacements are UNSIGNED
                    // Quote: "Displacement values are treated as unsigned."
                    operand.BaseReg = BaseRegister.B;
                    operand.DataSize = GetDataPartSize(addressCode);
                    operand.Displacement = (int)ReadUnsignedDataPart(operand.DataSize);
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.LOCAL_PI:
                    // Local post-indexed (0xD4-0xDF)
                    // IMPORTANT: Per ND-05.009.4 Section 8.4, displacements are UNSIGNED
                    operand.BaseReg = BaseRegister.B;
                    operand.RegisterNumber = (byte)((addressCode & 0x03) + 1); // I1-I4
                    operand.DataSize = GetDataPartSizeFromBits(addressCode, 2, 3); // Bits 2-3 (startBit, endBit)
                    operand.Displacement = (int)ReadUnsignedDataPart(operand.DataSize);
                    operand.IsPostIndexed = true;
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.LOCAL_IND:
                    // Local indirect (0xC5-0xC7)
                    // IMPORTANT: Per ND-05.009.4 Section 8.4, displacements are UNSIGNED
                    operand.BaseReg = BaseRegister.B;
                    operand.DataSize = GetDataPartSize(addressCode);
                    operand.Displacement = (int)ReadUnsignedDataPart(operand.DataSize);
                    operand.IsIndirect = true;
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.LOCAL_IND_PI:
                    // Local indirect post-indexed (0xE4-0xEF)
                    // IMPORTANT: Per ND-05.009.4 Section 8.4, displacements are UNSIGNED
                    operand.BaseReg = BaseRegister.B;
                    operand.RegisterNumber = (byte)((addressCode & 0x03) + 1);
                    operand.DataSize = GetDataPartSizeFromBits(addressCode, 2, 3); // Bits 2-3 (startBit, endBit)
                    operand.Displacement = (int)ReadUnsignedDataPart(operand.DataSize);
                    operand.IsIndirect = true;
                    operand.IsPostIndexed = true;
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.RECORD:
                    // Record with data part (0xC9-0xCB)
                    // IMPORTANT: Per ND-05.009.4 Section 8.4, displacements are UNSIGNED
                    operand.BaseReg = BaseRegister.R;
                    operand.DataSize = GetDataPartSize(addressCode);
                    operand.Displacement = (int)ReadUnsignedDataPart(operand.DataSize);
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.PREINDEXED:
                    // Pre-indexed (0xF4-0xFF)
                    // IMPORTANT: Per ND-05.009.4 Section 8.4, displacements are UNSIGNED
                    operand.BaseReg = BaseRegister.I_REG;
                    operand.RegisterNumber = (byte)((addressCode & 0x03) + 1); // I1-I4
                    operand.DataSize = GetDataPartSizeFromBits(addressCode, 2, 3); // Bits 2-3 (startBit, endBit)
                    operand.Displacement = (int)ReadUnsignedDataPart(operand.DataSize);
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.ABSOLUTE:
                    // Absolute address (0xC4)
                    operand.DataSize = DataPartSize.WORD;
                    operand.AbsoluteAddress = (uint)ReadSignedDataPart(DataPartSize.WORD);
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.ABSOLUTE_PI:
                    // Absolute post-indexed (0xE0-0xE3)
                    operand.RegisterNumber = (byte)((addressCode & 0x03) + 1);
                    operand.DataSize = DataPartSize.WORD;
                    operand.AbsoluteAddress = (uint)ReadSignedDataPart(DataPartSize.WORD);
                    operand.IsPostIndexed = true;
                    operand.NeedsMemoryRead = true;
                    operand.IsWritable = true;
                    break;

                case AddressingMode.CONSTANT:
                    // Constant with data part (0xCD-0xCF, 0xCC)
                    // Constants are unsigned - do NOT sign-extend
                    operand.DataSize = GetDataPartSize(addressCode);
                    operand.ConstantValue = (long)ReadUnsignedDataPart(operand.DataSize);
                    operand.NeedsMemoryRead = false;
                    operand.IsWritable = false;
                    break;

                case AddressingMode.REGISTER:
                    // Direct register (0xD0-0xD3)
                    operand.RegisterNumber = (byte)((addressCode & 0x03) + 1);
                    operand.DataSize = DataPartSize.NONE;
                    operand.NeedsMemoryRead = false;
                    operand.IsWritable = true;
                    break;

                default:
                    Logger.Log($"Unknown addressing mode for address code: 0x{addressCode:X2}", Logger.LogLevel.Warning);
                    break;
            }

            return operand;
        }

        /// <summary>
        /// Classify addressing mode from address code byte
        /// </summary>
        private AddressingMode ClassifyAddressingMode(byte addressCode)
        {
            // Classification based on bits 7-6
            byte highBits = (byte)((addressCode >> 6) & 0x03);

            switch (highBits)
            {
                case 0x00: // 0x00-0x3F
                    return AddressingMode.CONSTANT_SHORT;

                case 0x01: // 0x40-0x7F
                    return AddressingMode.LOCAL_SHORT;

                case 0x02: // 0x80-0xBF
                    return AddressingMode.RECORD_SHORT;

                case 0x03: // 0xC0-0xFF - Extended modes
                    return ClassifyExtendedMode(addressCode);

                default:
                    return AddressingMode.UNKNOWN;
            }
        }

        /// <summary>
        /// Classify extended addressing modes (0xC0-0xFF range)
        /// </summary>
        private AddressingMode ClassifyExtendedMode(byte addressCode)
        {
            switch (addressCode)
            {
                case 0xC1:
                case 0xC2:
                case 0xC3:
                    return AddressingMode.LOCAL;

                case 0xC4:
                    return AddressingMode.ABSOLUTE;

                case 0xC5:
                case 0xC6:
                case 0xC7:
                    return AddressingMode.LOCAL_IND;

                case 0xC8:
                    return AddressingMode.ALTERNATIVE; // Prefix

                case 0xC9:
                case 0xCA:
                case 0xCB:
                    return AddressingMode.RECORD;

                case 0xCC:
                case 0xCD:
                case 0xCE:
                case 0xCF:
                    return AddressingMode.CONSTANT;

                case 0xD0:
                case 0xD1:
                case 0xD2:
                case 0xD3:
                    return AddressingMode.REGISTER;

                default:
                    if (addressCode >= 0xD4 && addressCode <= 0xDF)
                        return AddressingMode.LOCAL_PI;
                    else if (addressCode >= 0xE0 && addressCode <= 0xE3)
                        return AddressingMode.ABSOLUTE_PI;
                    else if (addressCode >= 0xE4 && addressCode <= 0xEF)
                        return AddressingMode.LOCAL_IND_PI;
                    else if (addressCode >= 0xF0 && addressCode <= 0xF3)
                        return AddressingMode.DESCRIPTOR; // Also a prefix
                    else if (addressCode >= 0xF4 && addressCode <= 0xFF)
                        return AddressingMode.PREINDEXED;
                    else
                        return AddressingMode.UNKNOWN;
            }
        }

        /// <summary>
        /// Get data part size from address code byte (0xC1-0xC3, etc.)
        /// Note: Case 0 (DOUBLE/8 bytes) is only valid for CONSTANT mode (0xCC).
        /// For LOCAL mode (0xC1-0xC3) and similar, only cases 1-3 are valid encodings.
        /// The assembler never generates 0xC0, so case 0 is unreachable for LOCAL.
        /// </summary>
        private DataPartSize GetDataPartSize(byte addressCode)
        {
            byte sizeCode = (byte)(addressCode & 0x03);
            switch (sizeCode)
            {
                case 0: return DataPartSize.DOUBLE; // 8 bytes - only valid for CONSTANT (0xCC)
                case 1: return DataPartSize.BYTE;    // 1 byte
                case 2: return DataPartSize.HALFWORD; // 2 bytes
                case 3: return DataPartSize.WORD;     // 4 bytes
                default: return DataPartSize.NONE;
            }
        }

        /// <summary>
        /// Get data part size from specific bits in address code
        /// </summary>
        private DataPartSize GetDataPartSizeFromBits(byte addressCode, int startBit, int endBit)
        {
            int bitCount = endBit - startBit + 1;
            int mask = (1 << bitCount) - 1;
            byte sizeCode = (byte)((addressCode >> startBit) & mask);

            switch (sizeCode)
            {
                case 1: return DataPartSize.BYTE;
                case 2: return DataPartSize.HALFWORD;
                case 3: return DataPartSize.WORD;
                default: return DataPartSize.NONE;
            }
        }

        /// <summary>
        /// Read signed data part of specified size (big-endian per ND-500 architecture)
        ///
        /// IMPORTANT: This is ONLY used for BRANCH displacements which ARE signed.
        /// For LOCAL, RECORD, and PREINDEXED addressing modes, use ReadUnsignedDataPart
        /// instead, as per ND-05.009.4 Section 8.4: "Displacement values are treated as unsigned."
        ///
        /// ND-500 is a big-endian architecture: MSB is stored at lowest address.
        /// </summary>
        private int ReadSignedDataPart(DataPartSize size)
        {
            switch (size)
            {
                case DataPartSize.BYTE:
                    return (sbyte)ReadByteAtOffset();

                case DataPartSize.HALFWORD:
                    // Big-endian: first byte is MSB (matches nd500-as output)
                    return (short)((ReadByteAtOffset() << 8) | ReadByteAtOffset());

                case DataPartSize.WORD:
                    // Big-endian: first byte is MSB (matches nd500-as output)
                    return (int)((ReadByteAtOffset() << 24) |
                                (ReadByteAtOffset() << 16) |
                                (ReadByteAtOffset() << 8) |
                                ReadByteAtOffset());

                case DataPartSize.DOUBLE:
                    // Big-endian: first 4 bytes are high word, next 4 are low word
                    long word0 = (uint)((ReadByteAtOffset() << 24) |
                                       (ReadByteAtOffset() << 16) |
                                       (ReadByteAtOffset() << 8) |
                                       ReadByteAtOffset());
                    long word1 = (uint)((ReadByteAtOffset() << 24) |
                                       (ReadByteAtOffset() << 16) |
                                       (ReadByteAtOffset() << 8) |
                                       ReadByteAtOffset());
                    return (int)(word0 | (word1 << 32));

                default:
                    return 0;
            }
        }

        /// <summary>
        /// Read unsigned data part of specified size (big-endian per ND-500 architecture)
        /// Used for constants which should NOT be sign-extended.
        /// ND-500 is a big-endian architecture: MSB is stored at lowest address.
        /// </summary>
        private ulong ReadUnsignedDataPart(DataPartSize size)
        {
            switch (size)
            {
                case DataPartSize.BYTE:
                    return ReadByteAtOffset();

                case DataPartSize.HALFWORD:
                    // Big-endian: first byte is MSB (matches nd500-as output)
                    return (uint)((ReadByteAtOffset() << 8) | ReadByteAtOffset());

                case DataPartSize.WORD:
                    // Big-endian: first byte is MSB (matches nd500-as output)
                    return (uint)((ReadByteAtOffset() << 24) |
                                (ReadByteAtOffset() << 16) |
                                (ReadByteAtOffset() << 8) |
                                ReadByteAtOffset());

                case DataPartSize.DOUBLE:
                    // Big-endian: first 4 bytes are high word, next 4 are low word
                    ulong word0 = (uint)((ReadByteAtOffset() << 24) |
                                       (ReadByteAtOffset() << 16) |
                                       (ReadByteAtOffset() << 8) |
                                       ReadByteAtOffset());
                    ulong word1 = (uint)((ReadByteAtOffset() << 24) |
                                       (ReadByteAtOffset() << 16) |
                                       (ReadByteAtOffset() << 8) |
                                       ReadByteAtOffset());
                    return (word0 << 32) | word1;

                default:
                    return 0;
            }
        }

        /// <summary>
        /// Read byte at current fetch offset and increment
        /// </summary>
        private byte ReadByteAtOffset()
        {
            byte value = (byte)FetchVirtualMemory(fetchOffset);
            fetchOffset++;
            return value;
        }

        /// <summary>
        /// Peek byte at current fetch offset without incrementing
        /// </summary>
        private byte PeekByteAtOffset()
        {
            return (byte)FetchVirtualMemory(fetchOffset);
        }


        /// <summary>
        /// Set execution metadata from instruction properties.
        /// Uses InstructionClass from instruction definition for accurate control flow detection.
        /// </summary>
        private void SetExecutionMetadata(FetchedInstruction fi)
        {
            string mnemonic = fi.Mnemonic.ToLower();

            // Use InstructionClass (Category property) for accurate branch/call detection
            if (fi.Instruction != null)
            {
                InstructionClass instrClass = fi.Instruction.Category;

                // Branch detection: BRANCH class includes go, jump, loop, conditional branches
                fi.IsBranch = instrClass == InstructionClass.BRANCH;

                // Call detection: CALL class includes call, callg, and all ent* variants
                // Note: Entry points (ent*) and returns (ret*) are both in CALL class
                fi.IsCall = instrClass == InstructionClass.CALL &&
                            (mnemonic.StartsWith("call") || mnemonic.StartsWith("ent"));

                // Return detection: ret, retk, retd, rett, retb, retbk, ifkret, lev
                fi.IsReturn = instrClass == InstructionClass.CALL &&
                              (mnemonic.StartsWith("ret") || mnemonic == "lev" || mnemonic.Contains("ret"));
            }
            else
            {
                // Fallback to heuristics for unknown instructions
                fi.IsBranch = mnemonic.Contains("go") || mnemonic.Contains("jump") ||
                              mnemonic.StartsWith("loop");
                fi.IsCall = mnemonic.StartsWith("call") || mnemonic.StartsWith("ent");
                fi.IsReturn = mnemonic.StartsWith("ret") || mnemonic == "lev";
            }

            // Conditional detection: if* prefix indicates conditional execution
            fi.IsConditional = mnemonic.StartsWith("if");

            // Flag updates (arithmetic, logical, compare)
            fi.UpdatesFlags = mnemonic.Contains("+") || mnemonic.Contains("-") ||
                              mnemonic.Contains("comp") || mnemonic.Contains("test");

            // Memory access
            fi.AccessesMemory = fi.OperandCount > 0; // Most instructions access memory

            // Side effects
            fi.HasSideEffects = !mnemonic.StartsWith("comp") && !mnemonic.StartsWith("test");
        }
    }
}
