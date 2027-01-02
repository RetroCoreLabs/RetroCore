//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for BITFIELD instruction class
    /// GETBI - Get bit (extract single bit)
    /// GETBF - Get bitfield (extract multiple bits)
    /// PUTBI - Put bit (set/clear single bit)
    /// PUTBF - Put bitfield (insert multiple bits)
    /// </summary>
    public class ComprehensiveBitfieldGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "BITFIELD";

        private const int SIZE_BITFIELD = 2;

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "getbi":
                    scenarios.AddRange(GenerateGetbiScenarios(variant, dataType));
                    break;
                case "getbf":
                    scenarios.AddRange(GenerateGetbfScenarios(variant, dataType));
                    break;
                case "getb":
                    scenarios.AddRange(GenerateGetbScenarios(variant, dataType));
                    break;
                case "putbi":
                    scenarios.AddRange(GeneratePutbiScenarios(variant, dataType));
                    break;
                case "putbf":
                    scenarios.AddRange(GeneratePutbfScenarios(variant, dataType));
                    break;
                case "setbi":
                    scenarios.AddRange(GenerateSetbiScenarios(variant, dataType));
                    break;
                case "clebi":
                    scenarios.AddRange(GenerateClebiScenarios(variant, dataType));
                    break;
                case "test":
                    // BI TEST with POST-INDEXED addressing - critical for bit position bug
                    if (dataType.ToUpperInvariant() == "BI")
                    {
                        scenarios.AddRange(GeneratePostIndexedBitTestScenarios(variant, dataType));
                    }
                    break;
            }

            return scenarios;
        }

        #region GETBI Scenarios

        private List<ComprehensiveTestScenario> GenerateGetbiScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get the maximum bit position for this data type
            int maxBits = dataType.ToUpperInvariant() switch
            {
                "BY" => 8,
                "H" => 16,
                _ => 32  // W, F, D
            };

            // Test extracting bits at various positions (only valid for data type)
            uint[] sourceValues = { 0x00000000, 0xFFFFFFFF };

            for (int v = 0; v < sourceValues.Length; v++)
            {
                // Bit 0 and 1 - valid for all types
                scenarios.Add(CreateGetbiScenario(variant, dataType, sourceValues[v], 0));
                scenarios.Add(CreateGetbiScenario(variant, dataType, sourceValues[v], 1));

                // Bit 7 - valid for all types (last bit of byte)
                if (maxBits >= 8)
                {
                    scenarios.Add(CreateGetbiScenario(variant, dataType, sourceValues[v], 7));
                }

                // Bit 15 - only valid for H and W
                if (maxBits >= 16)
                {
                    scenarios.Add(CreateGetbiScenario(variant, dataType, sourceValues[v], 15));
                }

                // Bit 31 - only valid for W
                if (maxBits >= 32)
                {
                    scenarios.Add(CreateGetbiScenario(variant, dataType, sourceValues[v], 31));
                }
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateGetbiScenario(InstructionSpec variant, string dataType, uint source, uint bitPos)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked = EdgeCaseValues.MaskToSize(source, dataType);
            uint result = (masked >> (int)bitPos) & 1;
            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix} GETBI I1,${bitPos}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getbi_{source:X}_Bit{bitPos}",
                Category = "Getbi",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "getbi",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = masked;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("extract");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region GETBF Scenarios

        private List<ComprehensiveTestScenario> GenerateGetbfScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get the maximum bit position for this data type
            int maxBits = dataType.ToUpperInvariant() switch
            {
                "BY" => 8,
                "H" => 16,
                _ => 32  // W, F, D
            };

            // Test extracting fields of various widths - only add valid scenarios for data type
            // Low bits extraction (valid for all types)
            scenarios.Add(CreateGetbfScenario(variant, dataType, 0x12345678, 0, 4)); // Get low nibble

            if (maxBits >= 8)
            {
                scenarios.Add(CreateGetbfScenario(variant, dataType, 0x12345678, 0, 8)); // Get low byte
            }

            if (maxBits >= 16)
            {
                scenarios.Add(CreateGetbfScenario(variant, dataType, 0xFF00FF00, 8, 8)); // Get middle byte
            }

            if (maxBits >= 32)
            {
                scenarios.Add(CreateGetbfScenario(variant, dataType, 0xABCDEF01, 16, 16)); // Get high word
            }

            return scenarios;
        }

        /// <summary>
        /// Z and S of a bit field, 10.31 and 10.32: "bit field = 0 -> Z" and "bit field.leftmost bit -> S".
        /// </summary>
        /// <remarks>
        /// The ND-500 does this for BY, H and W: 001522B and 001533B save Z, then 001550B selects the leftmost bit of the field and 001552B puts it in S.
        /// </remarks>
        private static uint FieldFlags(uint field, uint width)
        {
            uint flags = field == 0 ? DataStatusSpec.Z : 0;
            if (((field >> ((int)width - 1)) & 1) != 0)
            {
                flags |= DataStatusSpec.S;
            }
            return flags;
        }

        private ComprehensiveTestScenario CreateGetbfScenario(InstructionSpec variant, string dataType, uint source, uint startBit, uint width)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked = EdgeCaseValues.MaskToSize(source, dataType);
            uint fieldMask = (width >= 32) ? 0xFFFFFFFF : ((1u << (int)width) - 1);
            uint result = (masked >> (int)startBit) & fieldMask;
            uint flags = FieldFlags(result, width);

            string assembly = $"{prefix} GETBF I1,${startBit},${width}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getbf_{source:X}_Start{startBit}_Width{width}",
                Category = "Getbf",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "getbf",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = masked;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("extract");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region PUTBI Scenarios

        // PUTBI - Put Bit
        // Format: tn PUTBI <operand/w/t>,<bit no/r/BY>
        // Operation: bit 0 of Rn -> bit <bit No.> of <operand>
        // Takes 2 operands: destination operand and bit position
        private List<ComprehensiveTestScenario> GeneratePutbiScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get the maximum bit position for this data type
            int maxBits = dataType.ToUpperInvariant() switch
            {
                "BY" => 8,
                "H" => 16,
                _ => 32  // W
            };

            // Test putting bit 0 of register into various bit positions of destination
            // Bit 0 - valid for all types
            scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 0, 1)); // Put 1 into bit 0
            scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 0, 0)); // Put 0 into bit 0

            // Bit 7 - last bit of byte, valid for all types
            if (maxBits >= 8)
            {
                scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 7, 1)); // Put 1 into bit 7
                scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 7, 0)); // Put 0 into bit 7
            }

            // Bit 15 - only valid for H and W
            if (maxBits >= 16)
            {
                scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 15, 1)); // Put 1 into bit 15
                scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 15, 0)); // Put 0 into bit 15
            }

            // Bit 31 - only valid for W
            if (maxBits >= 32)
            {
                scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 31, 1)); // Put 1 into bit 31
                scenarios.Add(CreatePutbiScenario(variant, dataType, 0x00000000, 31, 0)); // Put 0 into bit 31
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreatePutbiScenario(InstructionSpec variant, string dataType, uint dest, uint bitPos, uint bitValue)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked = EdgeCaseValues.MaskToSize(dest, dataType);
            uint result;
            if (bitValue != 0)
                result = masked | (1u << (int)bitPos);
            else
                result = masked & ~(1u << (int)bitPos);
            result = EdgeCaseValues.MaskToSize(result, dataType);
            // PUTBI: Z flag set if transferred bit = 0, S flag NOT affected (per ND-500 spec)
            uint flags = (bitValue == 0) ? FlagCalculator.ST_ZERO : 0;

            // PUTBI format: tn PUTBI <operand>,<bit no>
            // We use I2 as destination operand, bit position as immediate
            string assembly = $"{prefix}1 PUTBI I2,${bitPos}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Putbi_Dest{dest:X}_Bit{bitPos}_Val{bitValue}",
                Category = "Putbi",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "putbi",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = bitValue;  // Source register - bit 0 will be transferred
            scenario.InitialRegisters["i2"] = masked;    // Destination operand
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["i1"] = bitValue; // Source unchanged
            scenario.ExpectedRegisters["i2"] = result;   // Destination modified
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("insert");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region PUTBF Scenarios

        // PUTBF - Put Bit Field
        // Format: tn PUTBF <operand/w/t>,<bit no/r/BY>,<field size/r/BY>
        // Operation: Rn -> specified bit field
        // Takes 3 operands: destination operand, starting bit, field size
        private List<ComprehensiveTestScenario> GeneratePutbfScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get the maximum bit position for this data type
            int maxBits = dataType.ToUpperInvariant() switch
            {
                "BY" => 8,
                "H" => 16,
                _ => 32  // W
            };

            // Test inserting fields of various widths (only valid for data type)
            // Low nibble insert - valid for all types (put 4 bits starting at bit 0)
            scenarios.Add(CreatePutbfScenario(variant, dataType, 0x00000000, 0xF, 0, 4));

            if (maxBits >= 8)
            {
                // Put 8 bits starting at bit 0
                scenarios.Add(CreatePutbfScenario(variant, dataType, 0x00000000, 0xFF, 0, 8));
            }

            if (maxBits >= 16)
            {
                // Put 8 bits starting at bit 8
                scenarios.Add(CreatePutbfScenario(variant, dataType, 0x00000000, 0xFF, 8, 8));
            }

            if (maxBits >= 32)
            {
                // Put 16 bits starting at bit 0
                scenarios.Add(CreatePutbfScenario(variant, dataType, 0x00000000, 0xFFFF, 0, 16));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreatePutbfScenario(InstructionSpec variant, string dataType, uint dest, uint srcValue, uint startBit, uint width)
        {
            string prefix = dataType.ToUpperInvariant();
            uint maskedDest = EdgeCaseValues.MaskToSize(dest, dataType);
            uint fieldMask = (width >= 32) ? 0xFFFFFFFF : ((1u << (int)width) - 1);
            uint clearMask = ~(fieldMask << (int)startBit);
            uint result = (maskedDest & clearMask) | ((srcValue & fieldMask) << (int)startBit);
            result = EdgeCaseValues.MaskToSize(result, dataType);
            // PUTBF: Z and S are those of the field, wherever it is put (manual 10.32, "bit field.leftmost bit -> S";
            // ND-500 microprogram 001550B to 001552B). The ND-5000 first saves the status of the field at its place
            // (PUTBF_TAB, 003503B) and then replaces S by the leftmost bit of the field (003545B to 003547B).
            uint flags = FieldFlags(srcValue & fieldMask, width);

            // PUTBF format: tn PUTBF <operand>,<bit no>,<field size>
            // Source is in Rn (register n), dest is operand, bit no and field size are 2nd/3rd operands
            string assembly = $"{prefix}1 PUTBF I2,${startBit},${width}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Putbf_Dest{dest:X}_Src{srcValue:X}_Start{startBit}_Width{width}",
                Category = "Putbf",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "putbf",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = srcValue;   // Source register - bits 0 to width-1 transferred
            scenario.InitialRegisters["i2"] = maskedDest; // Destination operand
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["i1"] = srcValue;  // Source unchanged
            scenario.ExpectedRegisters["i2"] = result;    // Destination modified
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("insert");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region GETB Scenarios

        // GETB - Get Buddy element from heap
        // Format: Wn GETB <log size/r/BY>
        // Allocates element of size 2^<log size> words from heap
        // This is a HEAP operation, not a bit operation!
        private List<ComprehensiveTestScenario> GenerateGetbScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Allocation from a real heap (manual 3.3 and 15.13), for this variant's register.
            int reg = Convert.ToInt32(variant.Opcode.Substring(2), 16) - 0xFE4C + 1;
            scenarios.AddRange(CreateGetbHeapScenarios(variant, reg));

            // Documented: stack overflow (STO). The cases above never set TOS at all,
            // so GETB reads its heap variables from wherever address 0 points and
            // they cannot test the documented condition. These two set up a REAL
            // (empty) heap and hit both documented triggers.
            //
            // Emitted once, on the first register variant, and always as "W1 GETB".
            //
            // GETB's format is "Wn GETB <log size/r/BY>" - the TARGET is always a
            // word register and only the log-size operand is a byte. Two things in
            // the pipeline fight that:
            //
            //   The old CreateGetbScenario built the mnemonic prefix from the
            //   variant's data type, so it emits "BY1 GETB $2".
            //
            //   Worse, it can emit nothing else. GETB's four opcodes 0xFE4C..0xFE4F
            //   are the four REGISTERS W1..W4, not four data types, and all four
            //   carry variantNumber 0 in instructions.json. The framework maps
            //   variant number to data type (0=BY, 1=H, 2=W...), so every GETB
            //   variant is generated as BY and NOT ONE of them is ever generated
            //   as W.
            //
            // The assembler answers "Instruction not found: GETB (DataType=BY,
            // Register=1)" for all of them, the exporter drops them, and the corpus
            // has had ZERO GETB cases the whole time - a grep for GETB finds only
            // GETBF and GETBI. Gating this on dataType == "W" would therefore have
            // emitted nothing at all, so the gate is on the opcode instead.
            //
            // The existing scenarios are left alone: their expectation (allocation
            // returns 0 with Z set) comes from a heap pointer of zero, which is a
            // separate question from trap coverage.
            if (string.Equals(variant.Opcode, "0xFE4C", StringComparison.OrdinalIgnoreCase))
            {
                scenarios.Add(CreateGetbStackOverflowScenario(variant, 2, "emptyFreelists"));
                scenarios.Add(CreateGetbStackOverflowScenario(variant, 5, "logSizeAboveMaxl"));
            }

            return scenarios;
        }

        /// <summary>
        /// GETB against a heap that cannot satisfy the request - documented STO.
        /// </summary>
        /// <remarks>
        /// Heap variables live at TOS (ND-500 Reference Manual section 3.3, Figure 4):
        ///
        ///   TOS +0   MAXL   highest log size the heap allows
        ///       +4   STAH   start of heap - reserved for the trap handler,
        ///       +8   ENDH   end of heap   - GETB must not touch either
        ///       +12  FLOG0  freelist head for 2^0-word elements
        ///       +16  FLOG1  ... +12+4k for 2^k
        ///
        /// A freelist head of zero means nothing of that size is free. With MAXL=4
        /// and every head zero, both documented triggers are reachable:
        ///
        ///   logSize 2 - nothing free at 2 or at any larger size up to MAXL
        ///   logSize 5 - above MAXL, so the request can never be served
        ///
        /// MAXL is written as four explicit bytes, NOT as the number 4. The runner
        /// picks byte-vs-word by VALUE: anything &lt;= 255 is written as a single
        /// byte. Writing 4 at TOS+0 would put it in the most significant byte of a
        /// big-endian word, giving MAXL = 0x04000000, and the "above MAXL" case
        /// would quietly stop testing anything. The freelist heads are left unwritten
        /// because they are already zero, which is the value the case needs.
        /// </remarks>
        private ComprehensiveTestScenario CreateGetbStackOverflowScenario(
            InstructionSpec variant, uint logSize, string why)
        {
            const uint HeapVars = 0x30000;   // where TOS points
            const uint Maxl = 4;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Getb_documented_StackOverflow_{why}_log{logSize}",
                Category = "DocumentedTrap",
                Assembly = $"W1 GETB ${logSize}",
                DataType = "W",
                Mnemonic = "getb",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedTrap = TrapType.StackOverflow,
                ExpectedTrapBits = 1UL << 27,   // STO
                ValidateNoTrap = false,
                Description = $"GETB log size {logSize} against an empty heap with MAXL={Maxl} - documented stack overflow",
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["tos"] = HeapVars;
            scenario.InitialRegisters["i1"] = 0xDEADBEEF;   // must be left alone on refusal

            // MAXL as a big-endian 32-bit word, one byte at a time - see remarks.
            scenario.InitialMemory[HeapVars + 0] = (Maxl >> 24) & 0xFF;
            scenario.InitialMemory[HeapVars + 1] = (Maxl >> 16) & 0xFF;
            scenario.InitialMemory[HeapVars + 2] = (Maxl >> 8) & 0xFF;
            scenario.InitialMemory[HeapVars + 3] = Maxl & 0xFF;

            // Condition only. The manual says the allocation fails and STO is raised;
            // it does not promise what the register holds afterwards.

            scenario.Tags.Add("heap");
            scenario.Tags.Add("allocate");
            scenario.Tags.Add("documented-trap");
            scenario.Tags.Add("stack_overflow");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// GETB against a heap laid out by the manual (section 3.3, Figure 4): TOS points at
        /// MAXL, STAH, ENDH, then FLOG0..FLOG&lt;MAXL&gt;, one word each; an element of log size k is
        /// 2**k words and its first word links to the next free element (0 ends the list).
        /// </summary>
        /// <remarks>
        /// "If an element of the given size is available, it is removed from the freelist and its
        /// address is returned ... If a larger element is found, it is removed from its freelist
        /// and chopped into halves until an element of the desired size can be allocated. The other
        /// half of the chopped element(s) will be added to the appropriate freelists." Which half
        /// is kept is not in the manual; the B30 microcode keeps the lower one (HEAPWR_0 @004362
        /// writes SC3+Q, the block plus the half size, into the smaller freelists, and ZROBDY
        /// @004354 zeroes their link words - the split only happens when those lists are empty).
        /// Data status bits: "Unaffected".
        /// </remarks>
        private List<ComprehensiveTestScenario> CreateGetbHeapScenarios(InstructionSpec variant, int reg)
        {
            const uint Tos = 0x30000;
            const uint Maxl = 4;
            var list = new List<ComprehensiveTestScenario>();
            uint Flog(uint k) => Tos + 12 + 4 * k;

            ComprehensiveTestScenario Make(string name, uint logSize, uint initialSt,
                Dictionary<uint, uint> heapBefore, uint result, Dictionary<uint, uint> heapAfter)
            {
                var sc = new ComprehensiveTestScenario
                {
                    Name = $"Getb_Heap_{name}_W{reg}",
                    Category = "Getb",
                    Assembly = $"W{reg} GETB ${logSize}",
                    DataType = "W",
                    Mnemonic = "getb",
                    InstructionClass = "BITFIELD",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = initialSt,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                };
                sc.InitialRegisters["pc"] = DefaultPC;
                sc.InitialRegisters["st"] = initialSt;
                sc.InitialRegisters["tos"] = Tos;
                sc.InitialRegisters[$"i{reg}"] = 0xDEADBEEF;
                void Word(Dictionary<uint, uint> mem, uint a, uint w)
                {
                    mem[a] = (w >> 24) & 0xFF; mem[a + 1] = (w >> 16) & 0xFF;
                    mem[a + 2] = (w >> 8) & 0xFF; mem[a + 3] = w & 0xFF;
                }
                Word(sc.InitialMemory, Tos, Maxl);
                for (uint k = 0; k <= Maxl; k++) Word(sc.InitialMemory, Flog(k), 0);
                foreach (var kv in heapBefore) Word(sc.InitialMemory, kv.Key, kv.Value);
                foreach (var kv in heapAfter) Word(sc.ExpectedMemory, kv.Key, kv.Value);
                sc.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
                sc.ExpectedRegisters[$"i{reg}"] = result;
                sc.ExpectedRegisters["st"] = initialSt;
                sc.Tags.Add("heap");
                sc.Tags.Add("getb");
                sc.GenerateId();
                return sc;
            }

            // Exact size available, with a successor: the head moves to the successor.
            list.Add(Make("ExactWithNext", 2, 0,
                new Dictionary<uint, uint> { [Flog(2)] = 0x31000, [0x31000] = 0x31100 }, 0x31000,
                new Dictionary<uint, uint> { [Flog(2)] = 0x31100 }));
            // Exact size, last element: the list becomes empty.
            list.Add(Make("ExactLast", 1, 0,
                new Dictionary<uint, uint> { [Flog(1)] = 0x31200, [0x31200] = 0 }, 0x31200,
                new Dictionary<uint, uint> { [Flog(1)] = 0 }));
            // Status bits are unaffected (Z C S K O preset stay set).
            list.Add(Make("StatusUnaffected", 0, 0x3E0,
                new Dictionary<uint, uint> { [Flog(0)] = 0x31300, [0x31300] = 0 }, 0x31300,
                new Dictionary<uint, uint> { [Flog(0)] = 0 }));
            // One split: log 3 block for a log 2 request; the upper half (block + 4 words * 4)
            // becomes the only log 2 element.
            list.Add(Make("SplitOnce", 2, 0,
                new Dictionary<uint, uint> { [Flog(3)] = 0x32000, [0x32000] = 0 }, 0x32000,
                new Dictionary<uint, uint> { [Flog(3)] = 0, [Flog(2)] = 0x32010, [0x32010] = 0 }));
            // Three splits: log 3 block with a successor for a log 0 request.
            list.Add(Make("SplitThrice", 0, 0,
                new Dictionary<uint, uint> { [Flog(3)] = 0x33000, [0x33000] = 0x33800 }, 0x33000,
                new Dictionary<uint, uint>
                {
                    [Flog(3)] = 0x33800,
                    [Flog(2)] = 0x33010, [0x33010] = 0,
                    [Flog(1)] = 0x33008, [0x33008] = 0,
                    [Flog(0)] = 0x33004, [0x33004] = 0,
                }));
            return list;
        }

        #endregion

        #region SETBI Scenarios

        // SETBI - Set Bit Indexed (set a bit to 1)
        private List<ComprehensiveTestScenario> GenerateSetbiScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            int maxBits = dataType.ToUpperInvariant() switch
            {
                "BY" => 8,
                "H" => 16,
                _ => 32
            };

            // Test setting bits at various positions
            scenarios.Add(CreateSetbiScenario(variant, dataType, 0x00000000, 0));  // Set bit 0

            if (maxBits >= 8)
                scenarios.Add(CreateSetbiScenario(variant, dataType, 0x00000000, 7));  // Set bit 7

            if (maxBits >= 16)
                scenarios.Add(CreateSetbiScenario(variant, dataType, 0x00000000, 15)); // Set bit 15

            if (maxBits >= 32)
                scenarios.Add(CreateSetbiScenario(variant, dataType, 0x00000000, 31)); // Set bit 31

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSetbiScenario(InstructionSpec variant, string dataType, uint dest, uint bitPos)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked = EdgeCaseValues.MaskToSize(dest, dataType);
            uint result = masked | (1u << (int)bitPos);
            result = EdgeCaseValues.MaskToSize(result, dataType);
            // SETBI: All flags cleared (Z=0, S=0, O=0, C=0) per ND-500 spec
            uint flags = 0;

            string assembly = $"{prefix} SETBI I1,${bitPos}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Setbi_{dest:X}_Bit{bitPos}",
                Category = "Setbi",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "setbi",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = masked;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("set");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region CLEBI Scenarios

        // CLEBI - Clear Bit Indexed (set a bit to 0)
        private List<ComprehensiveTestScenario> GenerateClebiScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            int maxBits = dataType.ToUpperInvariant() switch
            {
                "BY" => 8,
                "H" => 16,
                _ => 32
            };

            // Test clearing bits at various positions
            scenarios.Add(CreateClebiScenario(variant, dataType, 0xFFFFFFFF, 0));  // Clear bit 0

            if (maxBits >= 8)
                scenarios.Add(CreateClebiScenario(variant, dataType, 0x00000080, 7));  // Clear bit 7

            if (maxBits >= 16)
                scenarios.Add(CreateClebiScenario(variant, dataType, 0x00008000, 15)); // Clear bit 15

            if (maxBits >= 32)
                scenarios.Add(CreateClebiScenario(variant, dataType, 0x80000000, 31)); // Clear bit 31

            return scenarios;
        }

        private ComprehensiveTestScenario CreateClebiScenario(InstructionSpec variant, string dataType, uint dest, uint bitPos)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked = EdgeCaseValues.MaskToSize(dest, dataType);
            uint result = masked & ~(1u << (int)bitPos);
            result = EdgeCaseValues.MaskToSize(result, dataType);
            // CLEBI: Z flag always set to 1, S flag NOT affected per ND-500 spec
            uint flags = FlagCalculator.ST_ZERO;

            string assembly = $"{prefix} CLEBI I1,${bitPos}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Clebi_{dest:X}_Bit{bitPos}",
                Category = "Clebi",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "clebi",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = masked;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("clear");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region POST-INDEXED BIT TEST Scenarios (CRITICAL - catches bit position bug)

        /// <summary>
        /// Generate POST-INDEXED BIT TEST scenarios
        /// These tests are CRITICAL for validating the bit position calculation:
        ///   bit_position = 7 - (index % 8)  -- count from MSB (bit 7)
        ///   byte_offset = index / 8
        ///
        /// The bug that went undetected: using (index % 8) instead of 7 - (index % 8)
        /// caused infinite loops in NC compiler's bit table iterator.
        /// </summary>
        private List<ComprehensiveTestScenario> GeneratePostIndexedBitTestScenarios(
            InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Test all bit positions 0-7 (within first byte)
            // Index 0 -> bit 7 (MSB), Index 7 -> bit 0 (LSB)
            for (int index = 0; index < 8; index++)
            {
                // Test bit is SET (memory has correct bit = 1)
                scenarios.Add(CreatePostIndexedBitTestScenario(
                    variant, dataType, index, bitIsSet: true,
                    $"BitPos{7 - (index % 8)}_Set"));

                // Test bit is CLEAR (memory has correct bit = 0)
                scenarios.Add(CreatePostIndexedBitTestScenario(
                    variant, dataType, index, bitIsSet: false,
                    $"BitPos{7 - (index % 8)}_Clear"));
            }

            // Test byte boundary crossings (index 8, 9, 15, 16, etc.)
            int[] boundaryIndices = { 8, 9, 15, 16, 23, 24, 31, 32, 63, 64 };
            foreach (int index in boundaryIndices)
            {
                scenarios.Add(CreatePostIndexedBitTestScenario(
                    variant, dataType, index, bitIsSet: true,
                    $"Index{index}_Set"));
            }

            // Add ABSOLUTE_PI mode tests (same formula, different addressing)
            foreach (var mode in AddressingModeTestMatrix.GetPostIndexedModes())
            {
                if (mode.Name == "ABSOLUTE_PI")
                {
                    // Test a few key indices with ABSOLUTE_PI
                    scenarios.Add(CreateAbsolutePostIndexedBitTestScenario(
                        variant, dataType, 0, bitIsSet: true, mode));
                    scenarios.Add(CreateAbsolutePostIndexedBitTestScenario(
                        variant, dataType, 1, bitIsSet: true, mode));
                    scenarios.Add(CreateAbsolutePostIndexedBitTestScenario(
                        variant, dataType, 7, bitIsSet: true, mode));
                    scenarios.Add(CreateAbsolutePostIndexedBitTestScenario(
                        variant, dataType, 8, bitIsSet: true, mode));
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a POST-INDEXED BIT TEST scenario using LOCAL_PI mode (b.0(r1))
        /// Formula: byte_addr = B + disp + (index / 8), bit_pos = 7 - (index % 8)
        /// </summary>
        private ComprehensiveTestScenario CreatePostIndexedBitTestScenario(
            InstructionSpec variant,
            string dataType,
            int indexValue,
            bool bitIsSet,
            string testName)
        {
            const uint baseAddr = 0x10000;
            const uint displacement = 0;

            // Calculate expected byte address and bit position
            var (byteAddr, bitPos) = CalculateBitEffectiveAddress(baseAddr, displacement, indexValue);

            // Create memory pattern: set the specific bit
            byte memoryValue = bitIsSet ? (byte)(1 << bitPos) : (byte)0;

            // BI TEST: Z flag = 1 if bit is 0, Z flag = 0 if bit is 1
            // and C is on (10.11: "1 -> C (integer)")
            uint expectedFlags = FlagCalculator.ST_CARRY | (bitIsSet ? 0 : FlagCalculator.ST_ZERO);

            // Assembly: bi test b.0+ (trailing + indicates post-indexed by register)
            // Register is implicit from instruction variant (bi1 uses I1)
            string assembly = $"bi1 test b.{displacement}+";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"BiTest_PostIndexed_{testName}_Idx{indexValue}",
                Category = "BiTestPostIndexed",
                Assembly = assembly,
                DataType = "BI",
                Mnemonic = "test",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = baseAddr;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register
            scenario.InitialRegisters["st"] = 0;

            // Initial memory - place test byte at calculated address
            SetupInitialMemoryValue(scenario, byteAddr, memoryValue, "BY");

            // Expected registers - PC advances, flags set based on bit
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add("bit-position-critical");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create a POST-INDEXED BIT TEST scenario using ABSOLUTE_PI mode ($addr(r1))
        /// This tests the same bit position formula with a different addressing mode.
        /// </summary>
        private ComprehensiveTestScenario CreateAbsolutePostIndexedBitTestScenario(
            InstructionSpec variant,
            string dataType,
            int indexValue,
            bool bitIsSet,
            AddressingModeInfo mode)
        {
            const uint absoluteAddr = 0x20000;

            // Calculate expected byte address and bit position
            var (byteAddr, bitPos) = CalculateBitEffectiveAddress(absoluteAddr, 0, indexValue);

            // Create memory pattern
            byte memoryValue = bitIsSet ? (byte)(1 << bitPos) : (byte)0;

            // BI TEST: Z flag = 1 if bit is 0, and C is on (10.11: "1 -> C (integer)")
            uint expectedFlags = FlagCalculator.ST_CARRY | (bitIsSet ? 0 : FlagCalculator.ST_ZERO);

            // Assembly: bi1 test 0x20000+ (trailing + indicates post-indexed)
            // No $ prefix for absolute post-indexed (per parser syntax)
            string assembly = $"bi1 test 0x{absoluteAddr:X}+";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"BiTest_AbsolutePI_Idx{indexValue}_{(bitIsSet ? "Set" : "Clear")}",
                Category = "BiTestAbsolutePI",
                Assembly = assembly,
                DataType = "BI",
                Mnemonic = "test",
                InstructionClass = "BITFIELD",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)indexValue;
            scenario.InitialRegisters["st"] = 0;

            // Initial memory
            SetupInitialMemoryValue(scenario, byteAddr, memoryValue, "BY");

            // Expected
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_BITFIELD;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("bitfield");
            scenario.Tags.Add("absolute-post-indexed");
            scenario.Tags.Add("bit-position-critical");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
