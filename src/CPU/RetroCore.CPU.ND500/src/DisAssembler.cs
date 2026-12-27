//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    internal class DisAssembler : DisassemblerBase
    {
        private CpuND500 _cpu;

        public DisAssembler(CpuContext ctx) : base(ctx)
        {
            _cpu = (CpuND500)ctx.Cpu;
        }

        // =====================================================
        // IMPLEMENT ABSTRACT METHODS FROM DisassemblerBase
        // =====================================================

        protected override FetchedInstructionBase? FetchInstruction(uint address)
        {
            return _cpu.FetchInstruction(address);
        }

        // FormatDisassemblyAddress is inherited - uses Numeric.Num2Str() which respects
        // the global currentNumericPresentation setting (hex/octal/decimal)

        protected override void FormatInstructionBytes(FetchedInstructionBase fetched, uint address, StringBuilder builder)
        {
            // ND-500: BYTE-addressed architecture - show individual BYTES
            // Format: uppercase hex without 0x prefix, space separated (nd500-dis compatible)
            // Example: "DC E8 00 10 00 14 CE 40 00"
            var nd500Fetched = (FetchedInstruction)fetched;
            uint totalBytes = (uint)nd500Fetched.TotalLength;

            for (uint i = 0; i < totalBytes; i++)
            {
                byte b = (byte)_cpu.FetchVirtualMemory(address + i);
                if (i > 0) builder.Append(' ');
                builder.Append(b.ToString("X2")); // Uppercase hex, 2 digits, no prefix
            }
        }

        protected override void FormatInstructionText(FetchedInstructionBase fetched, uint address, StringBuilder builder)
        {
            // Build instruction text directly from FetchedInstruction (nd500-dis compatible)
            // Format: "mnemonic         operand1,operand2"
            var nd500Fetched = (FetchedInstruction)fetched;

            // Build mnemonic with dtype prefix
            string mnemonic = BuildMnemonicString(nd500Fetched);
            builder.Append(mnemonic);

            // Append operands
            if (nd500Fetched.OperandCount > 0)
            {
                // Pad mnemonic to 12 chars for alignment (nd500-dis style)
                int padNeeded = 13 - mnemonic.Length;
                if (padNeeded > 0)
                {
                    builder.Append(' ', padNeeded);
                }
                else
                {
                    builder.Append(' ');
                }

                // Check if this is CALL (0xC3) or CALLG (0xB5)
                // For these, arguments (operand index >= 2) should show effective address values
                bool isCallOrCallg = nd500Fetched.OpCode == 0x00C3 || nd500Fetched.OpCode == 0x00B5;

                for (int i = 0; i < nd500Fetched.OperandCount; i++)
                {
                    if (i > 0) builder.Append(',');
                    DataType opType = GetOperandDataType(nd500Fetched, i);
                    // For CALL/CALLG: arguments (index >= 2) show effective address value
                    if (isCallOrCallg && i >= 2)
                    {
                        builder.Append(FormatCallArgument(nd500Fetched.Operands[i]));
                    }
                    else
                    {
                        builder.Append(FormatOperand(nd500Fetched.Operands[i], opType));
                    }
                }
            }
        }

        // =====================================================
        // LEGACY METHODS (IDisassembler interface)
        // =====================================================

        public override Dictionary<uint, string> Disassemble(uint address, uint endAddress)
        {
            Dictionary<uint, string> list = new Dictionary<uint, string>();

            while (address < endAddress)
            {
                var di = _cpu.FetchInstruction(address);

                string decoded = DissasmLine(di, address);
                list.Add(address, decoded);

                // Advance by actual instruction length in BYTES (TotalLength is already in bytes)
                address += (uint)di.TotalLength; // ND-500 is byte-addressed, TotalLength is in bytes
            }

            return list;
        }

        public override string DisassembleSingleInstruction(uint address)
        {
            var di = _cpu.FetchInstruction(address);
            return DissasmLine(di, address);
        }

        // DisassembleToResult() and DisassembleToPool() are now inherited from DisassemblerBase!
        // No need to implement them here - they use the abstract methods above


        internal string DissasmLine(FetchedInstruction di, uint address, int extraInfo = 0)
        {
            // Is there a breakpoint on this address?
            bool isbp = cpu.IsBreakpoint(address, BreakpointType.Execution);
            string bp = isbp ? " * " : "    ";

            // Format address prefix (4 chars for BP + 10 chars for address)
            byte addrLen = (byte)((cpu.MemoryAddressBits + 7) / 8);
            string preFix = bp + Numeric.Num2Str(address, len: addrLen).PadRight(10);

            // Build byte string (ND-500 is BYTE-addressed)
            // Show ALL bytes for this instruction
            StringBuilder hexBuilder = new StringBuilder();
            uint totalBytes = (uint)di.TotalLength; // TotalLength is already in bytes!

            for (uint i = 0; i < totalBytes; i++)
            {
                byte b = (byte)_cpu.FetchVirtualMemory(address + i); // Read via MMU translation
                if (i > 0) hexBuilder.Append(' ');
                hexBuilder.Append(Numeric.Num2Str(b, len: 1)); // 8-bit: 2 hex or 3 octal
            }

            // Build instruction text (mnemonic + operands)
            StringBuilder insBuilder = new StringBuilder();
            string mnemonic = BuildMnemonicString(di);
            insBuilder.Append(mnemonic);

            // Check if this is CALL (0xC3) or CALLG (0xB5)
            // For these, arguments (operand index >= 2) should show effective address values
            bool isCallOrCallg = di.OpCode == 0x00C3 || di.OpCode == 0x00B5;

            if (di.OperandCount > 0)
            {
                insBuilder.Append(" ");
                for (int i = 0; i < di.OperandCount; i++)
                {
                    if (i > 0) insBuilder.Append(",");
                    DataType opType = GetOperandDataType(di, i);
                    // For CALL/CALLG: arguments (index >= 2) show effective address value
                    if (isCallOrCallg && i >= 2)
                    {
                        insBuilder.Append(FormatCallArgument(di.Operands[i]));
                    }
                    else
                    {
                        insBuilder.Append(FormatOperand(di.Operands[i], opType));
                    }
                }
            }

            // Calculate padding for byte display
            // Variable length: 1-22 bytes per instruction
            // Hex: ~3 chars/byte, Octal: ~4 chars/byte
            // Use generous padding: 35 chars for typical 6-10 byte instructions
            int padLen = 35;
            string hex = hexBuilder.ToString().PadRight(padLen, ' ');
            string ins = insBuilder.ToString();
            string line = $"{preFix} {hex} {ins}";

            // Check for symbol label at this address
            string symbolLabel = _cpu.GetSymbols(address, SymbolType.Text | SymbolType.Code);

            // Check for unresolved external reference ANYWHERE within this instruction's byte range
            // Relocations typically occur at the operand bytes, not the opcode byte
            // ARCHITECTURE FIX: Query CPU directly instead of reaching back into loader!
            string unresolvedName = null;
            uint instructionEnd = address + totalBytes;
            for (uint checkAddr = address; checkAddr < instructionEnd && unresolvedName == null; checkAddr++)
            {
                unresolvedName = _cpu.GetUnresolvedSymbolNameAt(checkAddr);
            }
            string unresolvedComment = unresolvedName != null ? $"  ; {unresolvedName} (UNRESOLVED)" : "";

            // Build final output
            if (!string.IsNullOrEmpty(symbolLabel))
            {
                // Symbol label on its own line, then instruction with optional UNRESOLVED comment
                return $"{symbolLabel}:\n{line.TrimEnd()}{unresolvedComment}";
            }

            return line.TrimEnd() + unresolvedComment;
        }

        /// <summary>
        /// Build mnemonic string with data type prefix and register variant
        /// Based on C disassembler build_mnemonic_string()
        /// </summary>
        private string BuildMnemonicString(FetchedInstruction instr)
        {
            // Get data type from variant and prefixes
            string dataType = GetDataTypePrefix(instr);

            // Check for register variant
            bool hasRegVariant = instr.HasRegisterVariant;

            if (hasRegVariant)
            {
                // Has both data type and register: "w1 :=" or "f2 +"
                if (!string.IsNullOrEmpty(dataType))
                {
                    return $"{dataType}{instr.TargetRegister} {instr.Mnemonic}";
                }
                else
                {
                    // Just register (rare case)
                    return instr.Mnemonic;
                }
            }
            else
            {
                // No register variant
                if (!string.IsNullOrEmpty(dataType))
                {
                    // Just data type: "w move" or "d +"
                    return $"{dataType} {instr.Mnemonic}";
                }
                else
                {
                    // Plain mnemonic: "ret" or "nop"
                    return instr.Mnemonic;
                }
            }
        }

        /// <summary>
        /// Get data type prefix from variant index and prefixes enum
        /// Based on C disassembler get_data_type_prefix()
        /// </summary>
        private string GetDataTypePrefix(FetchedInstruction instr)
        {
            if (instr.Instruction == null)
                return "";

            InstructionPrefixes prefixes = instr.Instruction.Prefixes;

            // If no prefixes, no data type
            if (prefixes == InstructionPrefixes.NONE)
                return "";

            // Build list of available data types from prefix flags
            var dataTypes = new List<string>();
            if ((prefixes & InstructionPrefixes.BI) != 0) dataTypes.Add("bi");
            if ((prefixes & InstructionPrefixes.BY) != 0) dataTypes.Add("by");
            if ((prefixes & InstructionPrefixes.H) != 0) dataTypes.Add("h");
            if ((prefixes & InstructionPrefixes.W) != 0) dataTypes.Add("w");
            if ((prefixes & InstructionPrefixes.F) != 0) dataTypes.Add("f");
            if ((prefixes & InstructionPrefixes.D) != 0) dataTypes.Add("d");

            if (dataTypes.Count == 0)
                return "";

            // Variant maps to data type index
            int variant = instr.Instruction.VariantNumber;
            bool hasRegVariants = (prefixes & InstructionPrefixes.R_N) != 0;

            // Calculate data type index from variant number
            int dataTypeCount = dataTypes.Count;
            int dataTypeIdx = variant % dataTypeCount;

            if (dataTypeIdx >= 0 && dataTypeIdx < dataTypes.Count)
                return dataTypes[dataTypeIdx];

            return "";
        }

        /// <summary>
        /// Get data type for an operand, checking for fixed type constraints from template.
        /// CONV instructions have fixed destination types encoded in the operand template flags.
        /// For example, BYCONV destination has O_BS only (no O_HS/O_WS/O_DS) = ByteOnly.
        /// </summary>
        private DataType GetOperandDataType(FetchedInstruction instr, int operandIndex)
        {
            // Check if operand has a fixed size constraint from template
            if (instr.Instruction?.OperandTemplates != null && operandIndex < instr.Instruction.OperandTemplates.Length)
            {
                var template = instr.Instruction.OperandTemplates[operandIndex];

                // Single size flag means fixed type constraint
                if ((template & OperandFlags.O_BS) != 0 && (template & (OperandFlags.O_HS | OperandFlags.O_WS | OperandFlags.O_DS)) == 0)
                    return DataType.BY;
                if ((template & OperandFlags.O_HS) != 0 && (template & (OperandFlags.O_BS | OperandFlags.O_WS | OperandFlags.O_DS)) == 0)
                    return DataType.H;
                if ((template & OperandFlags.O_WS) != 0 && (template & (OperandFlags.O_BS | OperandFlags.O_HS | OperandFlags.O_DS)) == 0)
                    return DataType.W;
                if ((template & OperandFlags.O_DS) != 0 && (template & (OperandFlags.O_BS | OperandFlags.O_HS | OperandFlags.O_WS)) == 0)
                    return DataType.D;
            }

            // Default to instruction data type
            return instr.DataType;
        }

        /// <summary>
        /// Format a decoded operand for display
        /// Based on C disassembler decode_addressing_mode() and nd500-dis conventions
        ///
        /// Operand syntax (nd500-as/nd500-dis compatible):
        /// - CONSTANT: $value (e.g., $0xDEADBEEF)
        /// - REGISTER: W1-W4 (integer), F1-F4 (float), D1-D4 (double)
        /// - PREINDEXED: rN.(disp) (e.g., r1.(0x0), r2.(0x100))
        /// - LOCAL: b.disp (e.g., b.0x10)
        /// - RECORD: r.disp (e.g., r.0x8)
        /// - ABSOLUTE: address (e.g., 0x1000)
        /// </summary>
        /// <param name="op">Decoded operand</param>
        /// <param name="dataType">Data type (determines register bank for REGISTER mode)</param>
        private string FormatOperand(DecodedOperand op, DataType dataType)
        {
            // Format the base operand first
            string baseFormat = FormatBaseOperand(op, dataType);

            // Apply prefix wrappers if present
            if ((op.Prefix & OperandPrefix.DESC) != 0)
            {
                // DESC(base_operand)(Dn) - descriptor addressing
                baseFormat = $"DESC({baseFormat})(R{op.DescRegister})";
            }

            if ((op.Prefix & OperandPrefix.ALT) != 0)
            {
                // ALT(operand) - alternative domain addressing
                baseFormat = $"ALT({baseFormat})";
            }

            return baseFormat;
        }

        /// <summary>
        /// Format base operand with data type awareness for REGISTER mode.
        /// Per ND-500 Reference Manual (page 901):
        /// - I1-I4: "32-bit general registers for word and partial word operations"
        /// - A1-A4: "32-bit floating-point accumulators for real number arithmetic"
        /// - D1-D4 (A+E): "64-bit floating point accumulators for double precision"
        /// </summary>
        private string FormatBaseOperand(DecodedOperand op, DataType dataType)
        {
            switch (op.Mode)
            {
                case AddressingMode.CONSTANT_SHORT:
                    // Short constant: 6-bit signed value (-32 to +31)
                    // Sign-extend from 6 bits: values 32-63 become -32 to -1
                    int shortVal = (int)op.ConstantValue;
                    if (shortVal >= 32)
                        shortVal -= 64;  // Two's complement sign extension
                    if (shortVal < 0)
                        return shortVal.ToString();  // "-1", "-32", etc.
                    else
                        return "$" + shortVal.ToString();  // "$0", "$31", etc.

                case AddressingMode.LOCAL_SHORT:
                    return $"B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.RECORD_SHORT:
                    return $"R.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.LOCAL:
                    return $"B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.LOCAL_PI:
                    // Post-indexed: B.disp(Rn) - register Rn added to effective address
                    return $"B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}(R{op.RegisterNumber})";

                case AddressingMode.LOCAL_IND:
                    // Indirect: IND(B.disp) - per ND-500 reference manual
                    return $"IND(B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)})";

                case AddressingMode.LOCAL_IND_PI:
                    // Indirect post-indexed: IND(B.disp)(Rn) - per ND-500 reference manual
                    return $"IND(B.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)})(R{op.RegisterNumber})";

                case AddressingMode.RECORD:
                    return $"R.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.PREINDEXED:
                    // Pre-indexed: Rn.disp - per ND-500 reference manual (no parentheses)
                    // RegisterNumber is already 1-4 from decode
                    return $"R{op.RegisterNumber}.{Numeric.Num2Str((uint)op.Displacement, len: 2, trim: true)}";

                case AddressingMode.ABSOLUTE:
                    return Numeric.Num2Str(op.AbsoluteAddress, len: 4, trim: false);

                case AddressingMode.ABSOLUTE_PI:
                    // Absolute post-indexed: addr(Rn) - register Rn added to address
                    return $"{Numeric.Num2Str(op.AbsoluteAddress, len: 4, trim: false)}(R{op.RegisterNumber})";

                case AddressingMode.CONSTANT:
                    // Extended constant: check if byte-sized and display as signed if negative
                    if (op.DataSize == DataPartSize.BYTE)
                    {
                        // Byte constant: interpret as signed (-128 to +127)
                        sbyte byteVal = (sbyte)(op.ConstantValue & 0xFF);
                        if (byteVal < 0)
                            return byteVal.ToString();  // "-1", "-128", etc.
                        else
                            return "$" + ((byte)byteVal).ToString();  // "$0", "$127", etc.
                    }
                    // Halfword/Word constants remain unsigned hex
                    return "$" + Numeric.Num2Str((uint)op.ConstantValue, len: 4, trim: true);

                case AddressingMode.REGISTER:
                    // Register: Show correct register bank based on data type
                    // - FLOAT: F1-F4 (A registers)
                    // - DOUBLE: D1-D4 (A+E pairs)
                    // - Otherwise: W1-W4 (I registers)
                    string prefix = dataType switch
                    {
                        DataType.F => "F",
                        DataType.D => "D",
                        _ => "W"
                    };
                    return $"{prefix}{op.RegisterNumber}";

                case AddressingMode.UNKNOWN:
                    return $"[UNKNOWN OPERAND/MODE]";
                default:
                    return $"[UNKNOWN mode:{Numeric.Num2Str((byte)op.Mode, len: 1)}]";
            }
        }

        /// <summary>
        /// Format CALL/CALLG argument to show effective address value
        /// Arguments are addresses that point to the actual values
        /// </summary>
        private string FormatCallArgument(DecodedOperand op)
        {
            // For arguments with computed effective address, show the value
            if (op.NeedsMemoryRead && op.EffectiveAddress != 0)
            {
                return Numeric.Num2Str(op.EffectiveAddress, len: 4, trim: true);
            }
            // Constants are shown directly
            else if (op.Mode == AddressingMode.CONSTANT || op.Mode == AddressingMode.CONSTANT_SHORT)
            {
                return Numeric.Num2Str((uint)op.ConstantValue, len: 4, trim: true);
            }
            // Non-memory operands (like B.N for local variable) show addressing mode
            else
            {
                return FormatOperand(op, DataType.W);
            }
        }
    }
}
