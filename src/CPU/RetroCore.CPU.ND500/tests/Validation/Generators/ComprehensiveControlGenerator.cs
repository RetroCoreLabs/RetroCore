//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for CONTROL instruction class
    ///
    /// CONTROL instructions include:
    /// - set1 - Set one bit
    /// - init - Initialize
    /// - noop - No operation
    /// - setk - Set key
    /// - solo - Solo operation (single-step)
    /// - tset - Test and set
    /// - bp - Breakpoint
    /// - sete - Set trap enable
    /// - clte - Clear trap enable
    /// </summary>
    public class ComprehensiveControlGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "CONTROL";

        private const int SIZE_CONTROL = 2;

        /// <summary>
        /// The base driver skips non-integer (F/D) data types, so the float/double
        /// SET1 variants never reached GenerateForVariant and had ZERO coverage.
        /// SET1 F/D were previously writing the integer bit pattern 0x00000001 (a
        /// tiny denormal) instead of floating 1.0; both emulators now write 1.0
        /// (see docs/SYNC-FLOAT-ARITHMETIC-FIXES.md). Emit one F and one D SET1
        /// scenario here (the data type comes from the assembly prefix, not the
        /// VariantNumber, so we generate them exactly once).
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = base.GenerateForMnemonic(mnemonic, variants);

            if (mnemonic.ToLowerInvariant() == "set1" && variants.Count > 0)
            {
                scenarios.Add(CreateSet1FloatScenario(variants[0], "F"));
                scenarios.Add(CreateSet1FloatScenario(variants[0], "D"));
            }

            return scenarios;
        }

        /// <summary>
        /// SET1 for float/double: writes floating 1.0 to the operand and clears the
        /// data status bits. The operand is stored in ND-500 NATIVE bias-256 format
        /// (the emulator's nd500_write_operand_from_ieee_float now converts IEEE->native),
        /// so the expected bits are ND500Float/ND500Double.FromIeee754(1.0), NOT the raw
        /// IEEE patterns. Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
        /// </summary>
        private ComprehensiveTestScenario CreateSet1FloatScenario(InstructionSpec variant, string dataType)
        {
            bool isDouble = dataType == "D";
            string assembly = $"{dataType} SET1 A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Set1_{dataType}_One",
                Category = "Set1Float",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "set1",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = 0x12345678; // any value; overwritten with 1.0
            if (isDouble)
                scenario.InitialRegisters["e1"] = 0x12345678;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["st"] = 0; // all data status bits cleared
            if (isDouble)
            {
                ulong oneNative = ND500Double.FromDoubleNative(1.0, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low (Registers.cs).
                scenario.ExpectedRegisters["a1"] = (uint)(oneNative >> 32);        // high word, native 1.0
                scenario.ExpectedRegisters["e1"] = (uint)(oneNative & 0xFFFFFFFF); // low word, native 1.0
            }
            else
            {
                scenario.ExpectedRegisters["a1"] = ND500Float.FromDoubleNative(1.0, out _, out _).Bits; // native 1.0f
            }

            scenario.Tags.Add("control");
            scenario.Tags.Add("set");
            scenario.Tags.Add("float");
            scenario.Tags.Add(isDouble ? "double" : "single");

            scenario.GenerateId();
            return scenario;
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "noop":
                    scenarios.AddRange(GenerateNoopScenarios(variant, dataType));
                    break;
                case "set1":
                    scenarios.AddRange(GenerateSet1Scenarios(variant, dataType));
                    break;
                case "setk":
                    scenarios.AddRange(GenerateSetkScenarios(variant, dataType));
                    break;
                case "init":
                    scenarios.AddRange(GenerateInitScenarios(variant, dataType));
                    break;
                case "solo":
                    scenarios.AddRange(GenerateSoloScenarios(variant, dataType));
                    break;
                case "tset":
                    scenarios.AddRange(GenerateTsetScenarios(variant, dataType));
                    break;
                case "bp":
                    scenarios.AddRange(GenerateBpScenarios(variant, dataType));
                    break;
                case "sete":
                    scenarios.AddRange(GenerateSeteScenarios(variant, dataType));
                    break;
                case "clte":
                    scenarios.AddRange(GenerateClteScenarios(variant, dataType));
                    break;
            }

            return scenarios;
        }

        #region NOOP Scenarios

        private List<ComprehensiveTestScenario> GenerateNoopScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // NOOP does nothing except advance PC
            scenarios.Add(CreateNoopScenario(variant));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateNoopScenario(InstructionSpec variant)
        {
            string assembly = "noop";

            var scenario = new ComprehensiveTestScenario
            {
                Name = "Noop_Default",
                Category = "Noop",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "noop",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0x12345678; // Any value
            // Unchanged but for 18 and 21: the trace conditions 17, 18, 19 and 21 are made new at the end of every instruction, and none is enabled

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["st"] = 0x12105678;

            scenario.Tags.Add("control");
            scenario.Tags.Add("noop");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SET1 Scenarios

        private List<ComprehensiveTestScenario> GenerateSet1Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SET1 writes value 1 to the operand (NOT set bit - that would be SETBI)
            // Format: tn SET1 <operand> - writes 1 to operand
            scenarios.Add(CreateSet1Scenario(variant, dataType));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSet1Scenario(InstructionSpec variant, string dataType)
        {
            // SET1 writes value 1 to the operand
            // Assembly: W SET1 I1 - prefix mnemonic operand
            string prefix = dataType.ToUpperInvariant();
            string assembly = $"{prefix} SET1 I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Set1_{dataType}",
                Category = "Set1",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "set1",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = 0x12345678; // Any value
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["i1"] = 1; // SET1 writes 1 to operand

            scenario.Tags.Add("control");
            scenario.Tags.Add("set");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SETK Scenarios

        private List<ComprehensiveTestScenario> GenerateSetkScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SETK sets key register
            scenarios.Add(CreateSetkScenario(variant, 0));
            scenarios.Add(CreateSetkScenario(variant, 1));
            scenarios.Add(CreateSetkScenario(variant, 0xFF));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSetkScenario(InstructionSpec variant, uint keyValue)
        {
            // SETK takes no operands - key value comes from instruction itself
            string assembly = "setk";

            // SETK sets the K flag in status register
            uint expectedST = FlagCalculator.ST_K;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Setk_{keyValue:X}",
                Category = "Setk",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "setk",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            // Add I1 for preservation validation
            scenario.InitialRegisters["i1"] = 0xDEADBEEF;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["st"] = expectedST;
            scenario.ExpectedRegisters["i1"] = 0xDEADBEEF; // Preserved

            scenario.Tags.Add("control");
            scenario.Tags.Add("key");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INIT Scenarios

        private List<ComprehensiveTestScenario> GenerateInitScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // INIT initializes system state
            scenarios.Add(CreateInitScenario(variant));

            // Documented: stack overflow (STO). Section 13.9 states the rule with no
            // room for interpretation: "A value of <stack demand of main program>
            // greater than or equal to <total system stack demand> will cause a
            // stack overflow trap condition."
            //
            // Both halves of "greater than or equal" are generated - equal, and
            // greater. The boundary is the whole point of the sentence, and a rule
            // implemented as ">" instead of ">=" passes the greater case and fails
            // only the equal one.
            scenarios.Add(CreateInitStackOverflowScenario(variant, 0x1000u, 0x1000u, "mainEqualsTotal"));
            scenarios.Add(CreateInitStackOverflowScenario(variant, 0x2000u, 0x1000u, "mainGreaterThanTotal"));

            return scenarios;
        }

        /// <summary>
        /// INIT with a main-program stack demand that meets or exceeds the total.
        /// </summary>
        /// <remarks>
        /// Asserts the trap condition only. The manual says the condition occurs; it
        /// does not say what B, TOS or the frame hold afterwards, and inventing a
        /// value would only test that the code agrees with the invention.
        /// </remarks>
        private ComprehensiveTestScenario CreateInitStackOverflowScenario(
            InstructionSpec variant, uint mainStackDemand, uint totalStackDemand, string why)
        {
            uint bottomOfStack = 0x10000;
            string assembly = $"init $0x{bottomOfStack:X},$0x{mainStackDemand:X},$0x{totalStackDemand:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Init_documented_StackOverflow_{why}",
                Category = "DocumentedTrap",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "init",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedTrap = TrapType.StackOverflow,
                ExpectedTrapBits = 1UL << 27,   // STO
                ValidateNoTrap = false,
                Description = $"INIT main demand 0x{mainStackDemand:X} vs total 0x{totalStackDemand:X} - documented stack overflow",
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.Tags.Add("control");
            scenario.Tags.Add("init");
            scenario.Tags.Add("stack");
            scenario.Tags.Add("documented-trap");
            scenario.Tags.Add("stack_overflow");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateInitScenario(InstructionSpec variant)
        {
            // INIT - Initialize Stack (ND-500 Reference Manual Section 13.9)
            // Format: INIT <bottom_of_stack>, <main_program_stack_demand>, <total_system_stack_demand>
            // Operation:
            //   B = bottom_of_stack
            //   TOS = bottom_of_stack + total_system_stack_demand
            //   B.SP = bottom_of_stack + main_program_stack_demand
            //   B.PREVB = 0, B.RETA = L = 0

            uint bottomOfStack = 0x10000;
            uint mainStackDemand = 0x100;    // Main program needs 256 bytes
            uint totalStackDemand = 0x1000;  // Total system needs 4096 bytes

            string assembly = $"init $0x{bottomOfStack:X},$0x{mainStackDemand:X},$0x{totalStackDemand:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = "Init_Default",
                Category = "Init",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "init",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Expected register changes after INIT
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["b"] = bottomOfStack;               // B = bottom of stack
            scenario.ExpectedRegisters["tos"] = bottomOfStack + totalStackDemand;  // TOS = bottom + total
            scenario.ExpectedRegisters["l"] = 0;  // L = 0 (from B.RETA = 0)

            // Stack frame layout (from C implementation Init.c):
            //   OFFSET_PREVB = 0 (Previous B pointer)
            //   OFFSET_RETA  = 4 (Return address)
            //   OFFSET_SP    = 8 (Stack pointer)

            // B.PREVB at offset 0 should be 0
            scenario.ExpectedMemory[bottomOfStack + 0] = 0;
            scenario.ExpectedMemory[bottomOfStack + 1] = 0;
            scenario.ExpectedMemory[bottomOfStack + 2] = 0;
            scenario.ExpectedMemory[bottomOfStack + 3] = 0;

            // B.RETA at offset 4 should be 0
            scenario.ExpectedMemory[bottomOfStack + 4] = 0;
            scenario.ExpectedMemory[bottomOfStack + 5] = 0;
            scenario.ExpectedMemory[bottomOfStack + 6] = 0;
            scenario.ExpectedMemory[bottomOfStack + 7] = 0;

            // B.SP at offset 8 should be bottom + main demand (big-endian)
            uint spAddr = bottomOfStack + 8;
            uint spValue = bottomOfStack + mainStackDemand;
            scenario.ExpectedMemory[spAddr + 0] = (spValue >> 24) & 0xFF;
            scenario.ExpectedMemory[spAddr + 1] = (spValue >> 16) & 0xFF;
            scenario.ExpectedMemory[spAddr + 2] = (spValue >> 8) & 0xFF;
            scenario.ExpectedMemory[spAddr + 3] = spValue & 0xFF;

            scenario.Tags.Add("control");
            scenario.Tags.Add("init");
            scenario.Tags.Add("stack");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SOLO Scenarios

        private List<ComprehensiveTestScenario> GenerateSoloScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SOLO - single step mode
            scenarios.Add(CreateSoloScenario(variant));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSoloScenario(InstructionSpec variant)
        {
            string assembly = "solo";

            var scenario = new ComprehensiveTestScenario
            {
                Name = "Solo_Default",
                Category = "Solo",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "solo",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // The process switch is not disabled before (bit 4 is off), so this is the first SOLO of a region. A SOLO inside an
            // open region is not the same in the two machines (a switch error in the ND-500, nothing in the ND-5000) and is
            // tested for each machine in TestND500_SoloTuttiRules.
            scenario.InitialRegisters["st"] = 0x12345668;
            scenario.InitialRegisters["i1"] = 0xCAFEBABE;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["st"] = 0x12105678; // Bit 4 is on now; the rest is preserved, but for the trace conditions 18 and 21, which are made new at the end
            scenario.ExpectedRegisters["i1"] = 0xCAFEBABE; // Preserved

            scenario.Tags.Add("control");
            scenario.Tags.Add("debug");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region TSET Scenarios (Test and Set)

        private List<ComprehensiveTestScenario> GenerateTsetScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // TSET - Test and Set (atomic operation)
            // Register-based tests
            scenarios.Add(CreateTsetScenario(variant, 0, "NotSet"));
            scenarios.Add(CreateTsetScenario(variant, 1, "AlreadySet"));

            // Memory-based test
            scenarios.Add(CreateTsetMemoryScenario(variant, 0, "Memory_NotSet"));
            scenarios.Add(CreateTsetMemoryScenario(variant, 0x42, "Memory_AlreadySet"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateTsetScenario(InstructionSpec variant, uint initialValue, string suffix)
        {
            // TSET requires BY prefix and operand: BY TSET I1
            string assembly = "BY TSET I1";

            // TSET sets ZERO flag if original value was 0
            uint flags = (initialValue == 0) ? FlagCalculator.ST_ZERO : 0;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Tset_{suffix}",
                Category = "Tset",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "tset",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                // A REGISTER operand is illegal for TSET - manual s16.3: "Register
                // and constant operands are illegal, and will cause an illegal
                // operand specifier trap condition." The atomic read-modify-write
                // only means anything against memory (the bus lock protects memory,
                // not a CPU register), so this form traps and changes nothing. The
                // Memory_* scenarios beside this one cover the working path.
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.IllegalOperandSpecifier,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            // Trapped: the destination is NOT written and no flags are set.
            scenario.ExpectedRegisters["i1"] = initialValue;

            scenario.Tags.Add("control");
            scenario.Tags.Add("atomic");
            scenario.Tags.Add("synchronization");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateTsetMemoryScenario(InstructionSpec variant, byte initialValue, string suffix)
        {
            // TSET on memory: BY TSET b.0 - uses base-relative addressing
            const uint baseAddress = 0x10000;
            string assembly = "BY TSET b.0";

            // TSET sets ZERO flag if original value was 0
            uint flags = (initialValue == 0) ? FlagCalculator.ST_ZERO : 0;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Tset_{suffix}",
                Category = "Tset",
                Assembly = assembly,
                DataType = "BY",
                Mnemonic = "tset",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = baseAddress;
            scenario.InitialRegisters["st"] = 0;

            // Set up initial memory
            scenario.InitialMemory[baseAddress] = initialValue;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["b"] = baseAddress; // Unchanged
            scenario.ExpectedRegisters["st"] = flags;

            // MEMORY VALIDATION: TSET writes 0xFF to memory
            scenario.ExpectedMemory[baseAddress] = 0xFF;

            scenario.Tags.Add("control");
            scenario.Tags.Add("atomic");
            scenario.Tags.Add("synchronization");
            scenario.Tags.Add("memory_write");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region BP Scenarios (Breakpoint)

        private List<ComprehensiveTestScenario> GenerateBpScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // BP - Breakpoint instruction
            scenarios.Add(CreateBpScenario(variant));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateBpScenario(InstructionSpec variant)
        {
            string assembly = "bp";

            var scenario = new ComprehensiveTestScenario
            {
                Name = "Bp_Breakpoint",
                Category = "Bp",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "bp",
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                // BP ALWAYS traps: BPT when the breakpoint trap is enabled, IIC
                // when it is not (manual trap conditions: "Break point instruction
                // trap (BPT), Illegal instruction code (IIC)"). This scenario
                // enables neither, so IIC is the correct outcome. The old comment
                // "BP halts execution, doesn't trap" was wrong.
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.IllegalInstructionCode,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // Without 30 and 31: a disable process switch error that is on is taken before the BP is even fetched
            scenario.InitialRegisters["st"] = 0x07654321;
            scenario.InitialRegisters["i1"] = 0xFEEDFACE;

            scenario.ExpectedRegisters["i1"] = 0xFEEDFACE; // Preserved

            scenario.Tags.Add("control");
            scenario.Tags.Add("breakpoint");
            scenario.Tags.Add("debug");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SETE/CLTE Scenarios (Trap Enable)

        private List<ComprehensiveTestScenario> GenerateSeteScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SETE - Set trap enable
            scenarios.Add(CreateTrapEnableScenario(variant, "sete", true));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateClteScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // CLTE - Clear trap enable
            scenarios.Add(CreateTrapEnableScenario(variant, "clte", false));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateTrapEnableScenario(InstructionSpec variant, string mnemonic, bool enable)
        {
            // SETE and CLTE require 1 operand (trap mask)
            string assembly = $"{mnemonic} $0";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_TrapEnable{(enable ? "Set" : "Clear")}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "CONTROL",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0x11223344;
            scenario.InitialRegisters["i1"] = 0xAABBCCDD;

            // ND-05.009.4 10.24 (SETE/CLTE): a trap enable bit may be changed only when
            // the matching bit of the trap enable modification mask (TEMM) is set, else
            // the instruction gives an illegal operand value trap. TEMM is a per-domain
            // value (Table 6, Domain Information Table, "Trap enable modification mask
            // 256B"), so the case sets the bit it changes instead of relying on a
            // machine's power-on value. Bit 0 is the bit "$0" names.
            scenario.InitialRegisters["temm1"] = 0x00000001;
            scenario.InitialRegisters["ote1"] = enable ? 0x00000000u : 0x00000001u;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_CONTROL;
            scenario.ExpectedRegisters["st"] = 0x11003344; // Preserved, but for the trace conditions 17 and 21, which are made new at the end
            scenario.ExpectedRegisters["i1"] = 0xAABBCCDD; // Preserved
            scenario.ExpectedRegisters["temm1"] = 0x00000001; // Preserved
            scenario.ExpectedRegisters["ote1"] = enable ? 0x00000001u : 0x00000000u;

            scenario.Tags.Add("control");
            scenario.Tags.Add("trap");
            scenario.Tags.Add(enable ? "enable" : "disable");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
