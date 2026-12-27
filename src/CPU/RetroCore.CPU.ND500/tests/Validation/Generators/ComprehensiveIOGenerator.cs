//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for IO instruction class
    /// IO instructions - device input/output operations
    ///
    /// RIOM: Read I/O processor memory
    /// - H RIOM &lt;ND-100 addr&gt;,&lt;buffer&gt;,&lt;no of halfwords&gt;
    /// - Privileged instruction (supervisor mode)
    /// </summary>
    public class ComprehensiveIOGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "IO";

        private const int SIZE_IO = 2;

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "riom":
                    scenarios.AddRange(GenerateRiomScenarios(variant, dataType));
                    break;
                default:
                    // Generic IO scenario for any other IO mnemonics
                    scenarios.Add(CreateGenericIOScenario(variant, dataType, mnemonic));
                    break;
            }

            return scenarios;
        }

        #region RIOM Scenarios

        private List<ComprehensiveTestScenario> GenerateRiomScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // RIOM: H RIOM <ND-100 addr>,<buffer>,<count>
            // Reads 'count' halfwords from ND-100 address space to ND-500 buffer
            // Physical address: cpu->nd100_memory_offset + (nd100_addr * 2)

            // Test 1: Small transfer (4 halfwords)
            scenarios.Add(CreateRiomScenarioWithData(variant, 0x1000u, 0x2000u, 4u, "Transfer4Words"));

            // Test 2: Single halfword transfer
            scenarios.Add(CreateRiomScenarioWithData(variant, 0x2000u, 0x3000u, 1u, "Transfer1Word"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateRiomScenarioWithData(InstructionSpec variant, uint nd100Addr, uint bufferAddr, uint count, string suffix)
        {
            // RIOM syntax: H RIOM <src>,<dest>,<count>
            // The DEST operand is a memory buffer: RIOM writes the transferred
            // halfwords to that operand's ADDRESS, so a register cannot be used
            // (it has no address in memory - ND-05.009.4 section 15.4). Use
            // base-relative b.0 with B holding the buffer address, the same form
            // the TSET memory scenarios use. This used to pass "I2", which could
            // only ever raise an illegal-operand trap.
            string assembly = "H RIOM I1,b.0,I3";

            // Test data: sequence of halfwords
            ushort[] testData = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                testData[i] = (ushort)(0x1234 + i * 0x1111);
            }

            // RIOM is PRIVILEGED (manual s16.23; the ND-5000 microcode ANDs MIC
            // with bit 1 and branches to ILLEG when the bit is clear), so PIA -
            // ST1 bit 1 - must be set or the instruction can only raise IIC. The
            // scenario used to run with ST = 0, so the transfer it means to test
            // never actually ran. PIA is a mode bit, so it survives into ST after.
            const uint ST_PIA = 0x2;

            // RIOM sets Z flag if count was 0, otherwise clears it
            uint expectedFlags = ((count == 0) ? FlagCalculator.ST_ZERO : 0) | ST_PIA;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Riom_{suffix}",
                Category = "Riom",
                Assembly = assembly,
                DataType = "H",
                Mnemonic = "riom",
                InstructionClass = "IO",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = nd100Addr;   // ND-100 source address
            scenario.InitialRegisters["b"] = bufferAddr;   // ND-500 destination buffer (b.0)
            scenario.InitialRegisters["i3"] = count;       // Number of halfwords
            scenario.InitialRegisters["st"] = ST_PIA;      // privileged - see above

            // Setup ND-100 memory with test data
            for (uint i = 0; i < count; i++)
            {
                scenario.Nd100Memory[nd100Addr + i] = testData[i];
            }

            // Expected: ND-100 memory should be UNCHANGED after RIOM (read-only operation)
            for (uint i = 0; i < count; i++)
            {
                scenario.ExpectedNd100Memory[nd100Addr + i] = testData[i];
            }

            // Initialize destination buffer with pattern (to detect partial writes)
            for (uint i = 0; i < (count + 2) * 2; i++)
            {
                scenario.InitialMemory[bufferAddr + i] = 0xDE;
            }

            // Expected: destination contains transferred data (big-endian)
            for (uint i = 0; i < count; i++)
            {
                uint destOffset = bufferAddr + (i * 2);
                scenario.ExpectedMemory[destOffset] = (uint)((testData[i] >> 8) & 0xFF);
                scenario.ExpectedMemory[destOffset + 1] = (uint)(testData[i] & 0xFF);
            }

            // Expected registers after transfer
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_IO;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("io");
            scenario.Tags.Add("riom");
            scenario.Tags.Add("nd100_memory");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        private ComprehensiveTestScenario CreateGenericIOScenario(InstructionSpec variant, string dataType, string mnemonic)
        {
            string assembly = mnemonic;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_Default",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "IO",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_IO;

            scenario.Tags.Add("io");

            scenario.GenerateId();
            return scenario;
        }
    }
}
