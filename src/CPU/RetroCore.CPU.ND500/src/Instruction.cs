//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500
{
    public partial class Instruction : InstructionBase
    {


        // ═══════════════════════════════════════════════════════
        // CORE PROPERTIES
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Supported instruction prefixes (data types and register variants)
        /// Example: InstructionPrefixes.BI | InstructionPrefixes.BY | InstructionPrefixes.H | InstructionPrefixes.W | InstructionPrefixes.F | InstructionPrefixes.D | InstructionPrefixes.R_N
        /// Matches the assembler's prefixes field
        /// </summary>
        public InstructionPrefixes Prefixes { get; set; }


        /// <summary>
        /// Category, just for informational purposes
        /// </summary>
        public InstructionClass Category { get; private set; }

        // Computed properties (derived from Prefixes enum)
        public bool SupportsBit => (Prefixes & InstructionPrefixes.BI) != 0;
        public bool SupportsByte => (Prefixes & InstructionPrefixes.BY) != 0;
        public bool SupportsHalfword => (Prefixes & InstructionPrefixes.H) != 0;
        public bool SupportsWord => (Prefixes & InstructionPrefixes.W) != 0;
        public bool SupportsFloat => (Prefixes & InstructionPrefixes.F) != 0;
        public bool SupportsDouble => (Prefixes & InstructionPrefixes.D) != 0;
        public bool NeedsRegister => (Prefixes & InstructionPrefixes.R_N) != 0;

        // ═══════════════════════════════════════════════════════
        // VARIANT INFORMATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Which variant this instruction is (0 to TotalVariants-1)
        /// Example: For ":=" with 14 variants:
        ///   0 = BI1 :=, 1 = BI2 :=, 2 = BI3 :=, ..., 13 = D4 :=
        /// </summary>
        public byte VariantNumber { get; set; }

        /// <summary>
        /// Total number of variants for this mnemonic
        /// Example: ":=" has 14 variants (BI1-4, BY1-4, H1-4, W1-4, F1-4, D1-4)
        /// </summary>
        public byte TotalVariants { get; set; }

        // ═══════════════════════════════════════════════════════
        // OPERAND INFORMATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Number of operands (0-4)
        /// </summary>
        public byte OperandCount { get; set; }

        /// <summary>
        /// Allowed addressing modes for each operand
        /// Array length = OperandCount (0-4)
        /// Each element is a bitmask specifying which addressing modes are valid for that operand position
        /// 
        /// WHY IT'S AN ARRAY:
        ///   Instructions have multiple operands (0-4), and EACH operand has different restrictions
        ///   Example: "w move src, dest"
        ///     - Operand 0 (source): can be ANY mode including constants
        ///     - Operand 1 (dest): can be ANY mode EXCEPT constants (can't write to constant!)
        /// </summary>
        public AddressingModes[] AllowedModes { get; set; }

        /// <summary>
        /// Metadata for each operand (role, access pattern, data type constraint)
        /// Array length = OperandCount (0-4)
        /// Each element describes the semantic properties of that operand position
        ///
        /// WHY IT'S AN ARRAY:
        ///   Each operand has different properties (source vs dest, read vs write, type constraints)
        ///   Example: "w move src, dest"
        ///     - Operand 0: Source, Read-only, SameAsInstruction type
        ///     - Operand 1: Destination, Write-only, SameAsInstruction type
        /// </summary>
        public OperandMetadata[] Metadata { get; set; }

        /// <summary>
        /// Raw operand templates from the assembler's oprnd_tab[].
        /// Array length = OperandCount (0-4)
        /// Each element is a bitmask of OperandFlags defining:
        ///   - Allowed sizes (O_BS, O_HS, O_WS, O_DS)
        ///   - Allowed addressing modes (O_LOC, O_REC, O_ABS, O_CON, O_REG, etc.)
        ///   - Special flags (O_DIR, O_DES, O_DISP)
        ///
        /// Use this for complete operand validation or advanced analysis.
        /// For simple addressing mode checks, use AllowedModes[] instead.
        /// </summary>
        public OperandFlags[] OperandTemplates { get; set; }


        /// <summary>
        /// Alternative name to tne mnemonic, typically the function name implementing the logic
        /// </summary>
        public string FunctionName { get; private set; }

        /// <summary>
        /// The trap bits of ST1 that the instruction sets or resets (ND-05.009.4, 6.5.1 and 6.5.3.1).
        /// </summary>
        public uint ReplacedStatus { get; }

        // ═══════════════════════════════════════════════════════
        // CONSTRUCTOR
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Direct operand mask - bitmask indicating which operands are direct (embedded in instruction)
        /// Bit N set means operand N is direct (no address code, just raw bytes after opcode)
        /// </summary>
        public byte DirectOperandMask { get; set; }

        /// <summary>
        /// Size in bytes of each direct operand
        /// Array length = OperandCount
        /// Non-direct operands have size 0
        /// </summary>
        public byte[] DirectOperandSizes { get; set; }

        /// <summary>
        /// Indicates instruction has variable number of operands (CALL, CALLG, POLY).
        /// For CALL/CALLG: operand 1 contains count of additional operands to decode.
        /// The decoder handles fixed operands, execution method decodes remaining operands.
        /// </summary>
        public bool HasVariableOperands { get; set; }

        /// <summary>
        /// Decoded addressing modes allowed for repeating operands.
        /// Only valid when HasVariableOperands is true.
        /// Used by decoder to validate each additional operand.
        /// </summary>
        public AddressingModes RepeatingOperandModes { get; set; }

        public Instruction(
            ushort opcode,
            string mnemonic,
            string functionName,
            InstructionExecute operationsLogic,
            InstructionClass category,
            InstructionPrefixes prefixes,
            byte operandCount,
            bool hasVariableOperands,
            AddressingModes repeatingOperandModes,
            byte variantNumber,
            byte totalVariants,
            AddressingModes[] allowedModes,
            OperandMetadata[] metadata,
            OperandFlags[] operandTemplates,
            byte directOperandMask,
            byte[] directOperandSizes)
        {
            OpCode = opcode;
            OpCodeName = mnemonic;
            FunctionName = functionName;
            ReplacedStatus = CpuND500.ReplacedStatusOf(category, functionName);
            Execute = operationsLogic;
            Category = category;
            Prefixes = prefixes;
            OperandCount = operandCount;
            HasVariableOperands = hasVariableOperands;
            RepeatingOperandModes = repeatingOperandModes;
            VariantNumber = variantNumber;
            TotalVariants = totalVariants;
            AllowedModes = allowedModes;
            Metadata = metadata;
            OperandTemplates = operandTemplates;
            DirectOperandMask = directOperandMask;
            DirectOperandSizes = directOperandSizes;

            // Set InstructionFlags for CodeAnalyzer integration
            // Maps ND500 InstructionClass to generic InstructionFlags
            Flags = MapCategoryToFlags(category, mnemonic);
        }

        /// <summary>
        /// Map ND500 InstructionClass to generic InstructionFlags for CodeAnalyzer.
        /// </summary>
        private static InstructionFlags MapCategoryToFlags(InstructionClass category, string mnemonic)
        {
            string mn = mnemonic.ToLowerInvariant();

            switch (category)
            {
                case InstructionClass.BRANCH:
                    // Branch instructions: go, jump, loop, if*go
                    if (mn.StartsWith("if"))
                    {
                        // Conditional branches: if=go, if><go, if>go, if<go, etc.
                        return InstructionFlags.IsConditionalBranch | InstructionFlags.IsControlInstruction;
                    }
                    else if (mn.StartsWith("loop"))
                    {
                        // Loop instructions are conditional branches
                        return InstructionFlags.IsConditionalBranch | InstructionFlags.IsControlInstruction;
                    }
                    else
                    {
                        // Unconditional branches: go, jumpg
                        return InstructionFlags.IsControlInstruction;
                    }

                case InstructionClass.CALL:
                    // Call class includes: call, callg, ent*, ret*, lev
                    if (mn.StartsWith("ret") || mn == "lev" || mn.Contains("ret"))
                    {
                        // Return instructions
                        if (mn.StartsWith("if"))
                        {
                            // Conditional return: ifkret
                            return InstructionFlags.IsReturnInstruction | InstructionFlags.IsConditionalReturn;
                        }
                        return InstructionFlags.IsReturnInstruction;
                    }
                    else if (mn.StartsWith("call") || mn.StartsWith("ent"))
                    {
                        // Call/entry instructions
                        return InstructionFlags.IsCallInstruction;
                    }
                    break;

                case InstructionClass.CONTROL:
                    // Control instructions (may transfer control)
                    return InstructionFlags.IsControlInstruction;

                case InstructionClass.MOVE:
                    // Move instructions read and write memory
                    return InstructionFlags.ReadsMemory | InstructionFlags.WritesMemory;

                case InstructionClass.STACK:
                    return InstructionFlags.IsStackInstruction;
            }

            return InstructionFlags.None;
        }
    }
}
