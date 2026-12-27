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
    /// Tests for ND-500 Status Register (ST) - All 40+ status bits
    /// Organized by: Data Status, Tracing, Instruction/Operand, Miscellaneous, System Error
    /// Reference: ND-500 Reference Manual, Chapter 6.5
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("StatusBits")]
    public class TestND500_StatusBits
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
        // DATA STATUS BITS (Chapter 6.5.1)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_DataStatus_Z_Zero_Bit5()
        {
            // Z - Zero flag (bit 5)
            regs.ST.Z = true;
            Assert.That(regs.ST.Z, Is.True, "Z flag should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 5), Is.Not.EqualTo(0), "Z should be bit 5");

            regs.ST.Z = false;
            Assert.That(regs.ST.Z, Is.False, "Z flag should be clear");
        }

        [Test]
        public void Test_DataStatus_C_Carry_Bit6()
        {
            // C - Carry flag (bit 6)
            regs.ST.C = true;
            Assert.That(regs.ST.C, Is.True, "C flag should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 6), Is.Not.EqualTo(0), "C should be bit 6");
        }

        [Test]
        public void Test_DataStatus_S_Sign_Bit7()
        {
            // S - Sign flag (bit 7)
            regs.ST.S = true;
            Assert.That(regs.ST.S, Is.True, "S flag should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 7), Is.Not.EqualTo(0), "S should be bit 7");
        }

        [Test]
        public void Test_DataStatus_K_Flag_Bit8()
        {
            // K - Flag bit (bit 8) - signalling/synchronization
            regs.ST.K = true;
            Assert.That(regs.ST.K, Is.True, "K flag should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 8), Is.Not.EqualTo(0), "K should be bit 8");
        }

        [Test]
        public void Test_DataStatus_O_Overflow_Bit9()
        {
            // O - Overflow flag (bit 9)
            regs.ST.O = true;
            Assert.That(regs.ST.O, Is.True, "O flag should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 9), Is.Not.EqualTo(0), "O should be bit 9");
        }

        [Test]
        public void Test_DataStatus_IVO_InvalidOperation_Bit11()
        {
            // IVO - Invalid Operation (bit 11)
            regs.ST.IVO = true;
            Assert.That(regs.ST.IVO, Is.True, "IVO should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 11), Is.Not.EqualTo(0), "IVO should be bit 11");
        }

        [Test]
        public void Test_DataStatus_DZ_DivideByZero_Bit12()
        {
            // DZ - Divide by Zero (bit 12)
            regs.ST.DZ = true;
            Assert.That(regs.ST.DZ, Is.True, "DZ should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 12), Is.Not.EqualTo(0), "DZ should be bit 12");
        }

        [Test]
        public void Test_DataStatus_FU_FloatUnderflow_Bit13()
        {
            // FU - Floating Underflow (bit 13)
            regs.ST.FU = true;
            Assert.That(regs.ST.FU, Is.True, "FU should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 13), Is.Not.EqualTo(0), "FU should be bit 13");
        }

        [Test]
        public void Test_DataStatus_FO_FloatOverflow_Bit14()
        {
            // FO - Floating Overflow (bit 14)
            regs.ST.FO = true;
            Assert.That(regs.ST.FO, Is.True, "FO should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 14), Is.Not.EqualTo(0), "FO should be bit 14");
        }

        [Test]
        public void Test_DataStatus_BO_BCDOverflow_Bit15()
        {
            // BO - BCD Overflow (bit 15)
            regs.ST.BO = true;
            Assert.That(regs.ST.BO, Is.True, "BO should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 15), Is.Not.EqualTo(0), "BO should be bit 15");
        }

        // ═══════════════════════════════════════════════════════
        // TRACING STATUS BITS (Chapter 6.5.2)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Tracing_SIT_SingleInstructionTrap_Bit17()
        {
            // SIT - Single Instruction Trap (bit 17)
            regs.ST.SIT = true;
            Assert.That(regs.ST.SIT, Is.True, "SIT should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 17), Is.Not.EqualTo(0), "SIT should be bit 17");
        }

        [Test]
        public void Test_Tracing_BT_BranchTrap_Bit18()
        {
            // BT - Branch Trap (bit 18)
            regs.ST.BT = true;
            Assert.That(regs.ST.BT, Is.True, "BT should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 18), Is.Not.EqualTo(0), "BT should be bit 18");
        }

        [Test]
        public void Test_Tracing_CT_CallTrap_Bit19()
        {
            // CT - Call Trap (bit 19)
            regs.ST.CT = true;
            Assert.That(regs.ST.CT, Is.True, "CT should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 19), Is.Not.EqualTo(0), "CT should be bit 19");
        }

        [Test]
        public void Test_Tracing_BPT_BreakpointTrap_Bit20()
        {
            // BPT - Breakpoint Instruction Trap (bit 20)
            regs.ST.BPT = true;
            Assert.That(regs.ST.BPT, Is.True, "BPT should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 20), Is.Not.EqualTo(0), "BPT should be bit 20");
        }

        // ═══════════════════════════════════════════════════════
        // INSTRUCTION/OPERAND REFERENCE STATUS BITS (Chapter 6.5.3)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_InstructionOperand_IOV_IllegalOperandValue_Bit16()
        {
            // IOV - Illegal Operand Value (bit 16)
            regs.ST.IOV = true;
            Assert.That(regs.ST.IOV, Is.True, "IOV should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 16), Is.Not.EqualTo(0), "IOV should be bit 16");
        }

        [Test]
        public void Test_InstructionOperand_ATF_AddressTrapFetch_Bit21()
        {
            // ATF - Address Trap Fetch (bit 21)
            regs.ST.ATF = true;
            Assert.That(regs.ST.ATF, Is.True, "ATF should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 21), Is.Not.EqualTo(0), "ATF should be bit 21");
        }

        [Test]
        public void Test_InstructionOperand_ATR_AddressTrapRead_Bit22()
        {
            // ATR - Address Trap Read (bit 22)
            regs.ST.ATR = true;
            Assert.That(regs.ST.ATR, Is.True, "ATR should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 22), Is.Not.EqualTo(0), "ATR should be bit 22");
        }

        [Test]
        public void Test_InstructionOperand_ATW_AddressTrapWrite_Bit23()
        {
            // ATW - Address Trap Write (bit 23)
            regs.ST.ATW = true;
            Assert.That(regs.ST.ATW, Is.True, "ATW should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 23), Is.Not.EqualTo(0), "ATW should be bit 23");
        }

        [Test]
        public void Test_InstructionOperand_AZ_AddressZeroAccess_Bit24()
        {
            // AZ - Address Zero Access (bit 24)
            regs.ST.AZ = true;
            Assert.That(regs.ST.AZ, Is.True, "AZ should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 24), Is.Not.EqualTo(0), "AZ should be bit 24");
        }

        [Test]
        public void Test_InstructionOperand_DR_DescriptorRange_Bit25()
        {
            // DR - Descriptor Range (bit 25)
            regs.ST.DR = true;
            Assert.That(regs.ST.DR, Is.True, "DR should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 25), Is.Not.EqualTo(0), "DR should be bit 25");
        }

        [Test]
        public void Test_InstructionOperand_IX_IllegalIndex_Bit26()
        {
            // IX - Illegal Index (bit 26)
            regs.ST.IX = true;
            Assert.That(regs.ST.IX, Is.True, "IX should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 26), Is.Not.EqualTo(0), "IX should be bit 26");
        }

        [Test]
        public void Test_InstructionOperand_STO_StackOverflow_Bit27()
        {
            // STO - Stack Overflow (bit 27)
            regs.ST.STO = true;
            Assert.That(regs.ST.STO, Is.True, "STO should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 27), Is.Not.EqualTo(0), "STO should be bit 27");
        }

        [Test]
        public void Test_InstructionOperand_STU_StackUnderflow_Bit28()
        {
            // STU - Stack Underflow (bit 28)
            regs.ST.STU = true;
            Assert.That(regs.ST.STU, Is.True, "STU should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 28), Is.Not.EqualTo(0), "STU should be bit 28");
        }

        [Test]
        public void Test_InstructionOperand_XSE_IndexScalingError_Bit32()
        {
            // XSE - Index Scaling Error (bit 32) - NON-IGNORABLE
            regs.ST.XSE = true;
            Assert.That(regs.ST.XSE, Is.True, "XSE should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 32), Is.Not.EqualTo(0), "XSE should be bit 32");
        }

        [Test]
        public void Test_InstructionOperand_IIC_IllegalInstructionCode_Bit33()
        {
            // IIC - Illegal Instruction Code (bit 33) - NON-IGNORABLE
            regs.ST.IIC = true;
            Assert.That(regs.ST.IIC, Is.True, "IIC should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 33), Is.Not.EqualTo(0), "IIC should be bit 33");
        }

        [Test]
        public void Test_InstructionOperand_IOS_IllegalOperandSpecifier_Bit34()
        {
            // IOS - Illegal Operand Specifier (bit 34) - NON-IGNORABLE
            regs.ST.IOS = true;
            Assert.That(regs.ST.IOS, Is.True, "IOS should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 34), Is.Not.EqualTo(0), "IOS should be bit 34");
        }

        [Test]
        public void Test_InstructionOperand_ISE_InstructionSequenceError_Bit35()
        {
            // ISE - Instruction Sequence Error (bit 35) - NON-IGNORABLE
            regs.ST.ISE = true;
            Assert.That(regs.ST.ISE, Is.True, "ISE should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 35), Is.Not.EqualTo(0), "ISE should be bit 35");
        }

        [Test]
        public void Test_InstructionOperand_PV_ProtectViolation_Bit36()
        {
            // PV - Protect Violation (bit 36) - NON-IGNORABLE
            regs.ST.PV = true;
            Assert.That(regs.ST.PV, Is.True, "PV should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 36), Is.Not.EqualTo(0), "PV should be bit 36");
        }

        [Test]
        public void Test_InstructionOperand_THM_TrapHandlerMissing_Bit37()
        {
            // THM - Trap Handler Missing (bit 37) - FATAL
            regs.ST.THM = true;
            Assert.That(regs.ST.THM, Is.True, "THM should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 37), Is.Not.EqualTo(0), "THM should be bit 37");
        }

        [Test]
        public void Test_InstructionOperand_PGF_PageFault_Bit38()
        {
            // PGF - Page Fault (bit 38) - FATAL
            regs.ST.PGF = true;
            Assert.That(regs.ST.PGF, Is.True, "PGF should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 38), Is.Not.EqualTo(0), "PGF should be bit 38");
        }

        // ═══════════════════════════════════════════════════════
        // MISCELLANEOUS STATUS BITS (Chapter 6.5.4)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Miscellaneous_PIA_PrivilegedInstructionsAllowed_Bit1()
        {
            // PIA - Privileged Instructions Allowed (bit 1)
            regs.ST.PIA = true;
            Assert.That(regs.ST.PIA, Is.True, "PIA should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 1), Is.Not.EqualTo(0), "PIA should be bit 1");
        }

        [Test]
        public void Test_Miscellaneous_PD_PartDone_Bit2()
        {
            // PD - Part Done (bit 2)
            regs.ST.PD = true;
            Assert.That(regs.ST.PD, Is.True, "PD should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 2), Is.Not.EqualTo(0), "PD should be bit 2");
        }

        [Test]
        public void Test_Miscellaneous_IR_InstructionReference_Bit3()
        {
            // IR - Instruction Reference (bit 3)
            regs.ST.IR = true;
            Assert.That(regs.ST.IR, Is.True, "IR should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 3), Is.Not.EqualTo(0), "IR should be bit 3");
        }

        [Test]
        public void Test_Miscellaneous_PSD_ProcessSwitchDisabled_Bit4()
        {
            // PSD - Process Switch Disabled (bit 4)
            regs.ST.PSD = true;
            Assert.That(regs.ST.PSD, Is.True, "PSD should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 4), Is.Not.EqualTo(0), "PSD should be bit 4");
        }

        [Test]
        public void Test_Miscellaneous_PRT_ProgrammedTrap_Bit29()
        {
            // PRT - Programmed Trap (bit 29)
            regs.ST.PRT = true;
            Assert.That(regs.ST.PRT, Is.True, "PRT should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 29), Is.Not.EqualTo(0), "PRT should be bit 29");
        }

        [Test]
        public void Test_Miscellaneous_DT_DisableProcessSwitchTimeout_Bit30()
        {
            // DT - Disable Process Switch Timeout (bit 30)
            regs.ST.DT = true;
            Assert.That(regs.ST.DT, Is.True, "DT should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 30), Is.Not.EqualTo(0), "DT should be bit 30");
        }

        [Test]
        public void Test_Miscellaneous_DE_DisableProcessSwitchError_Bit31()
        {
            // DE - Disable Process Switch Error (bit 31)
            regs.ST.DE = true;
            Assert.That(regs.ST.DE, Is.True, "DE should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 31), Is.Not.EqualTo(0), "DE should be bit 31");
        }

        // ═══════════════════════════════════════════════════════
        // SYSTEM ERROR STATUS BITS (Chapter 6.5.5)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SystemError_PWF_PowerFailure_Bit39()
        {
            // PWF - Power Failure (bit 39) - FATAL
            regs.ST.PWF = true;
            Assert.That(regs.ST.PWF, Is.True, "PWF should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 39), Is.Not.EqualTo(0), "PWF should be bit 39");
        }

        [Test]
        public void Test_SystemError_PRF_ProcessorFault_Bit40()
        {
            // PRF - Processor Fault (bit 40) - FATAL
            regs.ST.PRF = true;
            Assert.That(regs.ST.PRF, Is.True, "PRF should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 40), Is.Not.EqualTo(0), "PRF should be bit 40");
        }

        [Test]
        public void Test_SystemError_HF_HardwareFault_Bit41()
        {
            // HF - Hardware Fault (bit 41) - FATAL
            regs.ST.HF = true;
            Assert.That(regs.ST.HF, Is.True, "HF should be set");

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 41), Is.Not.EqualTo(0), "HF should be bit 41");
        }

        // ═══════════════════════════════════════════════════════
        // STATUS REGISTER READ/WRITE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_StatusRegister_ReadBits_64Bit()
        {
            // Test reading ST as 64-bit value
            regs.ST.Clear();
            regs.ST.Z = true;  // Bit 5
            regs.ST.C = true;  // Bit 6
            regs.ST.IIC = true;  // Bit 33

            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 5), Is.Not.EqualTo(0), "Bit 5 should be set");
            Assert.That(bits & (1ul << 6), Is.Not.EqualTo(0), "Bit 6 should be set");
            Assert.That(bits & (1ul << 33), Is.Not.EqualTo(0), "Bit 33 should be set");
        }

        [Test]
        public void Test_StatusRegister_WriteBits_64Bit()
        {
            // Test writing ST from 64-bit value
            ulong bits = (1ul << 5) | (1ul << 6) | (1ul << 33);
            regs.ST.WriteBits(bits);

            Assert.That(regs.ST.Z, Is.True, "Z should be set from bit 5");
            Assert.That(regs.ST.C, Is.True, "C should be set from bit 6");
            Assert.That(regs.ST.IIC, Is.True, "IIC should be set from bit 33");
        }

        [Test]
        public void Test_StatusRegister_ReadWrite_RoundTrip()
        {
            // Test round-trip read/write
            ulong original = (1ul << 7) | (1ul << 9) | (1ul << 15) | (1ul << 36);
            regs.ST.WriteBits(original);
            ulong readBack = regs.ST.ReadBits();

            Assert.That(readBack & (1ul << 7), Is.Not.EqualTo(0), "Bit 7 preserved");
            Assert.That(readBack & (1ul << 9), Is.Not.EqualTo(0), "Bit 9 preserved");
            Assert.That(readBack & (1ul << 15), Is.Not.EqualTo(0), "Bit 15 preserved");
            Assert.That(readBack & (1ul << 36), Is.Not.EqualTo(0), "Bit 36 preserved");
        }

        [Test]
        public void Test_StatusRegister_ST1_ST2_Split()
        {
            // Test ST1/ST2 split representation
            regs.ST.Clear();
            regs.ST.Z = true;  // Bit 5 - in ST1
            regs.ST.IIC = true;  // Bit 33 - in ST2

            Assert.That(regs.ST.ST1, Is.Not.EqualTo(0), "ST1 should have bit 5");
            Assert.That(regs.ST.ST2, Is.Not.EqualTo(0), "ST2 should have bit 33");
        }

        [Test]
        public void Test_StatusRegister_Clear_AllBits()
        {
            // Set various bits
            regs.ST.Z = true;
            regs.ST.C = true;
            regs.ST.O = true;
            regs.ST.IIC = true;
            regs.ST.PGF = true;
            regs.ST.PWF = true;

            // Clear all
            regs.ST.Clear();

            // Verify all cleared
            Assert.That(regs.ST.Z, Is.False, "Z should be clear");
            Assert.That(regs.ST.C, Is.False, "C should be clear");
            Assert.That(regs.ST.O, Is.False, "O should be clear");
            Assert.That(regs.ST.IIC, Is.False, "IIC should be clear");
            Assert.That(regs.ST.PGF, Is.False, "PGF should be clear");
            Assert.That(regs.ST.PWF, Is.False, "PWF should be clear");

            Assert.That(regs.ST.ST1, Is.EqualTo(0), "ST1 should be zero");
            Assert.That(regs.ST.ST2, Is.EqualTo(0), "ST2 should be zero");
        }

        // ═══════════════════════════════════════════════════════
        // FLAG STRING REPRESENTATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_StatusRegister_ReadString_CommonFlags()
        {
            // Test string representation of common flags (ZSCKO)
            regs.ST.Clear();
            regs.ST.Z = true;
            regs.ST.S = true;
            regs.ST.C = false;
            regs.ST.K = true;
            regs.ST.O = false;

            string flags = regs.ST.ReadString();
            Assert.That(flags, Contains.Substring("Z"), "Should contain Z");
            Assert.That(flags, Contains.Substring("S"), "Should contain S");
            Assert.That(flags, Contains.Substring("K"), "Should contain K");
        }

        [Test]
        public void Test_StatusRegister_WriteString_SetFlags()
        {
            // Test setting flags from string
            regs.ST.Clear();
            regs.ST.WriteString("ZSC");

            Assert.That(regs.ST.Z, Is.True, "Z should be set");
            Assert.That(regs.ST.S, Is.True, "S should be set");
            Assert.That(regs.ST.C, Is.True, "C should be set");
            Assert.That(regs.ST.K, Is.False, "K should not be set");
            Assert.That(regs.ST.O, Is.False, "O should not be set");
        }

        [Test]
        public void Test_StatusRegister_WriteString_LegacyCompatibility()
        {
            // Test legacy flag names (N=S, V=O, P=K)
            regs.ST.Clear();
            regs.ST.WriteString("NVP");

            Assert.That(regs.ST.S, Is.True, "N should set S (sign)");
            Assert.That(regs.ST.O, Is.True, "V should set O (overflow)");
            Assert.That(regs.ST.K, Is.True, "P should set K (flag)");
        }

        // ═══════════════════════════════════════════════════════
        // TRAP CATEGORY TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_TrapCategory_Ignorable_Traps()
        {
            // Ignorable traps: IVO, DZ, FU, FO, BO, SIT, BT, CT, BPT, etc.
            regs.ST.IVO = true;  // Bit 11
            regs.ST.DZ = true;   // Bit 12
            regs.ST.FU = true;   // Bit 13

            Assert.That(regs.ST.IVO, Is.True, "IVO is ignorable trap");
            Assert.That(regs.ST.DZ, Is.True, "DZ is ignorable trap");
            Assert.That(regs.ST.FU, Is.True, "FU is ignorable trap");
        }

        [Test]
        public void Test_TrapCategory_NonIgnorable_Traps()
        {
            // Non-ignorable traps: XSE, IIC, IOS, ISE, PV (bits 32-36)
            regs.ST.XSE = true;  // Bit 32
            regs.ST.IIC = true;  // Bit 33
            regs.ST.PV = true;   // Bit 36

            Assert.That(regs.ST.XSE, Is.True, "XSE is non-ignorable trap");
            Assert.That(regs.ST.IIC, Is.True, "IIC is non-ignorable trap");
            Assert.That(regs.ST.PV, Is.True, "PV is non-ignorable trap");
        }

        [Test]
        public void Test_TrapCategory_Fatal_Traps()
        {
            // Fatal traps: THM, PGF, PWF, PRF, HF (bits 37-41)
            regs.ST.THM = true;  // Bit 37
            regs.ST.PGF = true;  // Bit 38
            regs.ST.PWF = true;  // Bit 39
            regs.ST.PRF = true;  // Bit 40
            regs.ST.HF = true;   // Bit 41

            Assert.That(regs.ST.THM, Is.True, "THM is fatal trap");
            Assert.That(regs.ST.PGF, Is.True, "PGF is fatal trap");
            Assert.That(regs.ST.PWF, Is.True, "PWF is fatal trap");
            Assert.That(regs.ST.PRF, Is.True, "PRF is fatal trap");
            Assert.That(regs.ST.HF, Is.True, "HF is fatal trap");
        }
    }
}
