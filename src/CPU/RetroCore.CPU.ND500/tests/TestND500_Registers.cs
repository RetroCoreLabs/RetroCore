//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 CPU Registers
    /// Covers all 37 registers organized by groups
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Registers")]
    public class TestND500_Registers
    {
        private CpuND500 cpu;
        private SystemBusAdapter systemBus;
        private GenericMachineMemory mem;
        private Registers regs;

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(64 * 1024);
            systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND500(new Registers(), systemBus);
            regs = cpu.regs;
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        // ═══════════════════════════════════════════════════════
        // CORE REGISTERS TESTS (PC, FLAGS, ST)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_CoreRegister_PC_ProgramCounter()
        {
            // PC - Program Counter (32-bit)
            regs.PC = 0x12345678;
            Assert.That(regs.PC, Is.EqualTo(0x12345678), "PC should be 32-bit");

            regs.PC = 0xFFFFFFFF;
            Assert.That(regs.PC, Is.EqualTo(0xFFFFFFFF), "PC max value");

            regs.PC = 0;
            Assert.That(regs.PC, Is.EqualTo(0), "PC zero");
        }

        [Test]
        public void Test_CoreRegister_FLAGS_StatusRegister()
        {
            // FLAGS exposes lower 32 bits of ST register
            regs.ST.Z = true;
            regs.ST.C = true;
            uint flags = regs.FLAGS;

            Assert.That(flags, Is.Not.EqualTo(0), "FLAGS should reflect ST bits");
        }

        [Test]
        public void Test_CoreRegister_ST_StatusRegisterStructure()
        {
            // ST is a StatusRegister object
            Assert.That(regs.ST, Is.Not.Null, "ST should not be null");

            regs.ST.Z = true;
            Assert.That(regs.ST.Z, Is.True, "ST.Z flag");

            regs.ST.Clear();
            Assert.That(regs.ST.Z, Is.False, "ST.Z should clear");
        }

        // ═══════════════════════════════════════════════════════
        // INTEGER REGISTERS TESTS (I1-I4)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_IntegerRegister_I1()
        {
            // I1 - Integer register 1 (32-bit)
            regs.I1 = 0x12345678;
            Assert.That(regs.I1, Is.EqualTo(0x12345678), "I1 should be 32-bit");

            regs.I1 = 0xFFFFFFFF;
            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFFF), "I1 max value");
        }

        [Test]
        public void Test_IntegerRegister_I2()
        {
            // I2 - Integer register 2 (32-bit)
            regs.I2 = 0xABCDEF01;
            Assert.That(regs.I2, Is.EqualTo(0xABCDEF01), "I2 should be 32-bit");
        }

        [Test]
        public void Test_IntegerRegister_I3()
        {
            // I3 - Integer register 3 (32-bit)
            regs.I3 = 0x55AA55AA;
            Assert.That(regs.I3, Is.EqualTo(0x55AA55AA), "I3 should be 32-bit");
        }

        [Test]
        public void Test_IntegerRegister_I4()
        {
            // I4 - Integer register 4 (32-bit)
            regs.I4 = 0xDEADBEEF;
            Assert.That(regs.I4, Is.EqualTo(0xDEADBEEF), "I4 should be 32-bit");
        }

        [Test]
        public void Test_IntegerRegister_HelperMethods_Get()
        {
            // Test GetIntegerRegister helper
            regs.I1 = 0x1111;
            regs.I2 = 0x2222;
            regs.I3 = 0x3333;
            regs.I4 = 0x4444;

            Assert.That(regs.GetIntegerRegister(1), Is.EqualTo(0x1111), "Get I1");
            Assert.That(regs.GetIntegerRegister(2), Is.EqualTo(0x2222), "Get I2");
            Assert.That(regs.GetIntegerRegister(3), Is.EqualTo(0x3333), "Get I3");
            Assert.That(regs.GetIntegerRegister(4), Is.EqualTo(0x4444), "Get I4");
        }

        [Test]
        public void Test_IntegerRegister_HelperMethods_Set()
        {
            // Test SetIntegerRegister helper
            regs.SetIntegerRegister(1, 0xAAAA);
            regs.SetIntegerRegister(2, 0xBBBB);
            regs.SetIntegerRegister(3, 0xCCCC);
            regs.SetIntegerRegister(4, 0xDDDD);

            Assert.That(regs.I1, Is.EqualTo(0xAAAA), "Set I1");
            Assert.That(regs.I2, Is.EqualTo(0xBBBB), "Set I2");
            Assert.That(regs.I3, Is.EqualTo(0xCCCC), "Set I3");
            Assert.That(regs.I4, Is.EqualTo(0xDDDD), "Set I4");
        }

        // ═══════════════════════════════════════════════════════
        // FLOAT ACCUMULATOR TESTS (A1-A4)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_FloatAccumulator_A1()
        {
            // A1 - Float accumulator 1 (32-bit)
            regs.A1 = 0x3F800000;  // IEEE 754 single precision 1.0
            Assert.That(regs.A1, Is.EqualTo(0x3F800000), "A1 should be 32-bit");
        }

        [Test]
        public void Test_FloatAccumulator_A2()
        {
            // A2 - Float accumulator 2 (32-bit)
            regs.A2 = 0x40000000;  // IEEE 754 single precision 2.0
            Assert.That(regs.A2, Is.EqualTo(0x40000000), "A2 should be 32-bit");
        }

        [Test]
        public void Test_FloatAccumulator_A3()
        {
            // A3 - Float accumulator 3 (32-bit)
            regs.A3 = 0x40400000;  // IEEE 754 single precision 3.0
            Assert.That(regs.A3, Is.EqualTo(0x40400000), "A3 should be 32-bit");
        }

        [Test]
        public void Test_FloatAccumulator_A4()
        {
            // A4 - Float accumulator 4 (32-bit)
            regs.A4 = 0x40800000;  // IEEE 754 single precision 4.0
            Assert.That(regs.A4, Is.EqualTo(0x40800000), "A4 should be 32-bit");
        }

        [Test]
        public void Test_FloatAccumulator_HelperMethods()
        {
            // Test GetFloatAccumulator/SetFloatAccumulator
            regs.SetFloatAccumulator(1, 0x1111);
            regs.SetFloatAccumulator(2, 0x2222);
            regs.SetFloatAccumulator(3, 0x3333);
            regs.SetFloatAccumulator(4, 0x4444);

            Assert.That(regs.GetFloatAccumulator(1), Is.EqualTo(0x1111), "Get A1");
            Assert.That(regs.GetFloatAccumulator(2), Is.EqualTo(0x2222), "Get A2");
            Assert.That(regs.GetFloatAccumulator(3), Is.EqualTo(0x3333), "Get A3");
            Assert.That(regs.GetFloatAccumulator(4), Is.EqualTo(0x4444), "Get A4");
        }

        // ═══════════════════════════════════════════════════════
        // FLOAT EXTENSION TESTS (E1-E4)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_FloatExtension_E1()
        {
            // E1 - Float extension 1 (high 32 bits of double precision)
            regs.E1 = 0x12345678;
            Assert.That(regs.E1, Is.EqualTo(0x12345678), "E1 should be 32-bit");
        }

        [Test]
        public void Test_FloatExtension_E2()
        {
            // E2 - Float extension 2
            regs.E2 = 0x9ABCDEF0;
            Assert.That(regs.E2, Is.EqualTo(0x9ABCDEF0), "E2 should be 32-bit");
        }

        [Test]
        public void Test_FloatExtension_E3()
        {
            // E3 - Float extension 3
            regs.E3 = 0xFEDCBA98;
            Assert.That(regs.E3, Is.EqualTo(0xFEDCBA98), "E3 should be 32-bit");
        }

        [Test]
        public void Test_FloatExtension_E4()
        {
            // E4 - Float extension 4
            regs.E4 = 0x76543210;
            Assert.That(regs.E4, Is.EqualTo(0x76543210), "E4 should be 32-bit");
        }

        [Test]
        public void Test_FloatExtension_DoublePrecision_Combination()
        {
            // Dn = An:En with An the HIGH half and En the LOW half - see
            // Registers.GetDoublePrecision and TestND500_DoubleRegisterHalves for the
            // 1988 evidence (shared "neg f"/"neg d" opcode 0224).
            regs.A1 = 0x12345678;  // High 32 bits
            regs.E1 = 0x9ABCDEF0;  // Low 32 bits

            ulong expected = 0x123456789ABCDEF0ul;
            ulong actual = regs.GetDoublePrecision(1);

            Assert.That(actual, Is.EqualTo(expected), "D1 = A1:E1");
        }

        [Test]
        public void Test_FloatExtension_DoublePrecision_SetGet()
        {
            // Test SetDoublePrecision/GetDoublePrecision
            ulong value = 0xFEDCBA9876543210ul;
            regs.SetDoublePrecision(2, value);

            Assert.That(regs.A2, Is.EqualTo(0xFEDCBA98), "A2 should have the HIGH 32 bits");
            Assert.That(regs.E2, Is.EqualTo(0x76543210), "E2 should have the LOW 32 bits");
            Assert.That(regs.GetDoublePrecision(2), Is.EqualTo(value), "Round-trip D2");
        }

        // ═══════════════════════════════════════════════════════
        // ADDRESSING REGISTER TESTS (P, L, B, R)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_AddressingRegister_P_Alias()
        {
            // P is alias for PC
            regs.P = 0x12340000;
            Assert.That(regs.PC, Is.EqualTo(0x12340000), "P should update PC");

            regs.PC = 0x56780000;
            Assert.That(regs.P, Is.EqualTo(0x56780000), "PC should update P");
        }

        [Test]
        public void Test_AddressingRegister_L_LinkRegister()
        {
            // L - Link register (return address)
            regs.L = 0xABCD1234;
            Assert.That(regs.L, Is.EqualTo(0xABCD1234), "L should be 32-bit");
        }

        [Test]
        public void Test_AddressingRegister_B_BaseRegister()
        {
            // B - Base register (stack frame base)
            regs.B = 0x10000000;
            Assert.That(regs.B, Is.EqualTo(0x10000000), "B should be 32-bit");
        }

        [Test]
        public void Test_AddressingRegister_R_RecordRegister()
        {
            // R - Record register (structure base)
            regs.R = 0x20000000;
            Assert.That(regs.R, Is.EqualTo(0x20000000), "R should be 32-bit");
        }

        // ═══════════════════════════════════════════════════════
        // SPECIAL PURPOSE REGISTER TESTS (TOS, LL, HL, THA)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SpecialRegister_TOS_TopOfStack()
        {
            // TOS - Stack overflow detection limit
            regs.TOS = 0x80000000;
            Assert.That(regs.TOS, Is.EqualTo(0x80000000), "TOS should be 32-bit");
        }

        [Test]
        public void Test_SpecialRegister_LL_LowLimit()
        {
            // LL - Lower memory bound
            regs.LL = 0x00001000;
            Assert.That(regs.LL, Is.EqualTo(0x00001000), "LL should be 32-bit");
        }

        [Test]
        public void Test_SpecialRegister_HL_HighLimit()
        {
            // HL - Upper memory bound (ND-500 doesn't use, ND-100 compat)
            regs.HL = 0xFFFF0000;
            Assert.That(regs.HL, Is.EqualTo(0xFFFF0000), "HL should be 32-bit");
        }

        [Test]
        public void Test_SpecialRegister_THA_TrapHandlerAddress()
        {
            // THA - Exception entry point
            regs.THA = 0x00002000;
            Assert.That(regs.THA, Is.EqualTo(0x00002000), "THA should be 32-bit");
        }

        // ═══════════════════════════════════════════════════════
        // MEMORY MANAGEMENT REGISTER TESTS (CED, CAD, PS, DITBASE)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_MemoryManagement_CED_CurrentExecutingDomain()
        {
            // CED - Current Executing Domain
            regs.CED = 5;
            Assert.That(regs.CED, Is.EqualTo(5), "CED should be 32-bit");

            regs.CED = 0;
            Assert.That(regs.CED, Is.EqualTo(0), "CED zero (kernel)");

            regs.CED = 255;
            Assert.That(regs.CED, Is.EqualTo(255), "CED max domain");
        }

        [Test]
        public void Test_MemoryManagement_CAD_CurrentAlternativeDomain()
        {
            // CAD - Current Alternative Domain
            regs.CAD = 10;
            Assert.That(regs.CAD, Is.EqualTo(10), "CAD should be 32-bit");

            regs.CAD = 0;
            Assert.That(regs.CAD, Is.EqualTo(0), "CAD zero");
        }

        [Test]
        public void Test_MemoryManagement_PS_ProcessSegment()
        {
            // PS - Process Segment register
            regs.PS = 0x1000;
            Assert.That(regs.PS, Is.EqualTo(0x1000), "PS should be 32-bit");
        }

        [Test]
        public void Test_MemoryManagement_DITBASE_DomainInfoTableBase()
        {
            // DITBASE - Domain Information Table base address
            regs.DITBASE = 0x10000;
            Assert.That(regs.DITBASE, Is.EqualTo(0x10000), "DITBASE should be 32-bit");
        }

        // ═══════════════════════════════════════════════════════
        // CONTROL REGISTER TESTS (OTE, CTE, MTE, TEMM pairs)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_ControlRegister_OTE1_OwnTrapEnable_Low()
        {
            // OTE1 - Own Trap Enable (lower 32 bits)
            regs.OTE1 = 0x12345678;
            Assert.That(regs.OTE1, Is.EqualTo(0x12345678), "OTE1 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_OTE2_OwnTrapEnable_High()
        {
            // OTE2 - Own Trap Enable (upper 32 bits)
            regs.OTE2 = 0x9ABCDEF0;
            Assert.That(regs.OTE2, Is.EqualTo(0x9ABCDEF0), "OTE2 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_OTE_64Bit_Combination()
        {
            // OTE1 + OTE2 form 64-bit trap enable mask
            regs.OTE1 = 0xFFFFFFFF;
            regs.OTE2 = 0xFFFFFFFF;

            ulong ote64 = ((ulong)regs.OTE2 << 32) | regs.OTE1;
            Assert.That(ote64, Is.EqualTo(0xFFFFFFFFFFFFFFFFul), "OTE full 64-bit");
        }

        [Test]
        public void Test_ControlRegister_CTE1_ChildTrapEnable_Low()
        {
            // CTE1 - Child Trap Enable (lower 32 bits)
            regs.CTE1 = 0xAAAAAAAA;
            Assert.That(regs.CTE1, Is.EqualTo(0xAAAAAAAA), "CTE1 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_CTE2_ChildTrapEnable_High()
        {
            // CTE2 - Child Trap Enable (upper 32 bits)
            regs.CTE2 = 0xBBBBBBBB;
            Assert.That(regs.CTE2, Is.EqualTo(0xBBBBBBBB), "CTE2 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_MTE1_MotherTrapEnable_Low()
        {
            // MTE1 - Mother Trap Enable (lower 32 bits)
            regs.MTE1 = 0xCCCCCCCC;
            Assert.That(regs.MTE1, Is.EqualTo(0xCCCCCCCC), "MTE1 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_MTE2_MotherTrapEnable_High()
        {
            // MTE2 - Mother Trap Enable (upper 32 bits)
            regs.MTE2 = 0xDDDDDDDD;
            Assert.That(regs.MTE2, Is.EqualTo(0xDDDDDDDD), "MTE2 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_TEMM1_TrapEnableModMask_Low()
        {
            // TEMM1 - Trap Enable Modification Mask (lower 32 bits)
            regs.TEMM1 = 0xEEEEEEEE;
            Assert.That(regs.TEMM1, Is.EqualTo(0xEEEEEEEE), "TEMM1 should be 32-bit");
        }

        [Test]
        public void Test_ControlRegister_TEMM2_TrapEnableModMask_High()
        {
            // TEMM2 - Trap Enable Modification Mask (upper 32 bits)
            regs.TEMM2 = 0xFFFF0000;
            Assert.That(regs.TEMM2, Is.EqualTo(0xFFFF0000), "TEMM2 should be 32-bit");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER INITIALIZATION AND RESET TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterInitialization_Constructor()
        {
            // New Registers() should initialize all to zero
            var newRegs = new Registers();

            Assert.That(newRegs.PC, Is.EqualTo(0), "PC should be zero");
            Assert.That(newRegs.I1, Is.EqualTo(0), "I1 should be zero");
            Assert.That(newRegs.ST, Is.Not.Null, "ST should be initialized");
        }

        [Test]
        public void Test_RegisterClear_ResetsAllRegisters()
        {
            // Set various registers
            regs.PC = 0x1234;
            regs.I1 = 0x5678;
            regs.A1 = 0x9ABC;
            regs.L = 0xDEF0;
            regs.TOS = 0xAAAA;
            regs.CED = 5;

            // Clear all
            regs.Clear();

            // Verify all reset to zero
            Assert.That(regs.PC, Is.EqualTo(0), "PC should clear");
            Assert.That(regs.I1, Is.EqualTo(0), "I1 should clear");
            Assert.That(regs.A1, Is.EqualTo(0), "A1 should clear");
            Assert.That(regs.L, Is.EqualTo(0), "L should clear");
            Assert.That(regs.TOS, Is.EqualTo(0), "TOS should clear");
            Assert.That(regs.CED, Is.EqualTo(0), "CED should clear");
        }

        [Test]
        public void Test_RegisterClear_ClearsStatusRegister()
        {
            // Set status flags
            regs.ST.Z = true;
            regs.ST.C = true;
            regs.ST.O = true;

            // Clear registers (should clear ST)
            regs.Clear();

            // Verify ST flags cleared
            Assert.That(regs.ST.Z, Is.False, "Z flag should clear");
            Assert.That(regs.ST.C, Is.False, "C flag should clear");
            Assert.That(regs.ST.O, Is.False, "O flag should clear");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER INDEPENDENCE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterIndependence_IntegerRegisters()
        {
            // Verify registers are independent
            regs.I1 = 0x1111;
            regs.I2 = 0x2222;
            regs.I3 = 0x3333;
            regs.I4 = 0x4444;

            Assert.That(regs.I1, Is.EqualTo(0x1111), "I1 independent");
            Assert.That(regs.I2, Is.EqualTo(0x2222), "I2 independent");
            Assert.That(regs.I3, Is.EqualTo(0x3333), "I3 independent");
            Assert.That(regs.I4, Is.EqualTo(0x4444), "I4 independent");
        }

        [Test]
        public void Test_RegisterIndependence_FloatAccumulators()
        {
            // Verify float accumulators are independent
            regs.A1 = 0xAAAA;
            regs.A2 = 0xBBBB;
            regs.A3 = 0xCCCC;
            regs.A4 = 0xDDDD;

            Assert.That(regs.A1, Is.EqualTo(0xAAAA), "A1 independent");
            Assert.That(regs.A2, Is.EqualTo(0xBBBB), "A2 independent");
            Assert.That(regs.A3, Is.EqualTo(0xCCCC), "A3 independent");
            Assert.That(regs.A4, Is.EqualTo(0xDDDD), "A4 independent");
        }

        [Test]
        public void Test_RegisterIndependence_AddressingRegisters()
        {
            // Verify addressing registers are independent (except P/PC)
            regs.P = 0x1000;
            regs.L = 0x2000;
            regs.B = 0x3000;
            regs.R = 0x4000;

            Assert.That(regs.P, Is.EqualTo(0x1000), "P independent");
            Assert.That(regs.L, Is.EqualTo(0x2000), "L independent");
            Assert.That(regs.B, Is.EqualTo(0x3000), "B independent");
            Assert.That(regs.R, Is.EqualTo(0x4000), "R independent");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER BIT WIDTH TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterBitWidth_AllRegisters32Bit()
        {
            // All ND-500 registers are 32-bit
            uint maxValue = 0xFFFFFFFF;

            regs.PC = maxValue;
            Assert.That(regs.PC, Is.EqualTo(maxValue), "PC is 32-bit");

            regs.I1 = maxValue;
            Assert.That(regs.I1, Is.EqualTo(maxValue), "I1 is 32-bit");

            regs.A1 = maxValue;
            Assert.That(regs.A1, Is.EqualTo(maxValue), "A1 is 32-bit");

            regs.L = maxValue;
            Assert.That(regs.L, Is.EqualTo(maxValue), "L is 32-bit");

            regs.TOS = maxValue;
            Assert.That(regs.TOS, Is.EqualTo(maxValue), "TOS is 32-bit");
        }

        [Test]
        public void Test_RegisterBitWidth_DoublePrecision64Bit()
        {
            // Double precision floats are 64-bit (A+E pairs)
            ulong maxValue = 0xFFFFFFFFFFFFFFFFul;

            regs.SetDoublePrecision(1, maxValue);
            Assert.That(regs.GetDoublePrecision(1), Is.EqualTo(maxValue), "D1 is 64-bit");
        }

        [Test]
        public void Test_RegisterBitWidth_StatusRegister64Bit()
        {
            // Status register is 64-bit (ST1 + ST2)
            ulong maxBits = 0xFFFFFFFFFFFFFFFFul;

            regs.ST.WriteBits(maxBits);
            Assert.That(regs.ST.ST1, Is.EqualTo(0xFFFFFFFF), "ST1 is 32-bit");
            Assert.That(regs.ST.ST2, Is.EqualTo(0xFFFFFFFF), "ST2 is 32-bit");

            ulong readBits = regs.ST.ReadBits();
            Assert.That(readBits, Is.Not.EqualTo(0), "ST read/write 64-bit");
        }
    }
}
