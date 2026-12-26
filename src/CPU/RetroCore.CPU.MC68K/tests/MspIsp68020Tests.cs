// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68020 MSP/ISP (Master/Interrupt Stack Pointer) behavior.
    ///
    /// On 68020+, the M bit (bit 12 of SR) selects which stack pointer is active
    /// in supervisor mode:
    ///   M=1 (Master mode): A7 = MSP
    ///   M=0 (Interrupt mode): A7 = ISP (mapped to SSP field)
    ///
    /// These tests validate:
    ///   - RegisterAccess: A7 resolves to MSP when M=1 on 68020+
    ///   - SRHelpers.SetSR: M-bit transition swaps MSP↔ISP correctly
    ///   - ExceptionHandling: M bit cleared on exception entry, stack switch to ISP
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class MspIsp68020Tests
    {
        private CpuState _cpu;

        [SetUp]
        public void SetUp()
        {
            _cpu = default;
            _cpu.AddressMask = 0xFFFFFFFF; // 68020 has full 32-bit address space
            _cpu.Is020Plus = 1;
            _cpu.Is010Plus = 1;
            _cpu.SupervisorFlag = 1;
        }

        // =====================================================================
        // RegisterAccess: A7 should resolve to MSP when M=1 on 68020+
        // =====================================================================

        [Test]
        public void ReadA7_Supervisor_MasterMode_ReturnsMSP()
        {
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0xAA000000;
            _cpu.SSP = 0xBB000000;
            _cpu.USP = 0xCC000000;

            uint a7 = RegisterAccess.ReadA(ref _cpu, 7);
            Assert.That(a7, Is.EqualTo(0xAA000000u), "A7 should return MSP when M=1 in supervisor mode on 68020+");
        }

        [Test]
        public void ReadA7_Supervisor_InterruptMode_ReturnsISP()
        {
            _cpu.MasterFlag = 0;
            _cpu.MSP = 0xAA000000;
            _cpu.SSP = 0xBB000000; // ISP maps to SSP field
            _cpu.USP = 0xCC000000;

            uint a7 = RegisterAccess.ReadA(ref _cpu, 7);
            Assert.That(a7, Is.EqualTo(0xBB000000u), "A7 should return ISP (SSP) when M=0 in supervisor mode");
        }

        [Test]
        public void ReadA7_User_IgnoresMFlag()
        {
            _cpu.SupervisorFlag = 0;
            _cpu.MasterFlag = 1; // Irrelevant in user mode
            _cpu.MSP = 0xAA000000;
            _cpu.SSP = 0xBB000000;
            _cpu.USP = 0xCC000000;

            uint a7 = RegisterAccess.ReadA(ref _cpu, 7);
            Assert.That(a7, Is.EqualTo(0xCC000000u), "A7 should return USP in user mode regardless of M flag");
        }

        [Test]
        public void ReadA7_68000_IgnoresMFlag()
        {
            // On 68000/010, M flag does not exist — always use SSP in supervisor mode
            _cpu.Is020Plus = 0;
            _cpu.MasterFlag = 1; // Should be ignored
            _cpu.MSP = 0xAA000000;
            _cpu.SSP = 0xBB000000;

            uint a7 = RegisterAccess.ReadA(ref _cpu, 7);
            Assert.That(a7, Is.EqualTo(0xBB000000u), "68000 should always use SSP in supervisor mode");
        }

        [Test]
        public void WriteA7_Supervisor_MasterMode_WritesMSP()
        {
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0;
            _cpu.SSP = 0xBB000000;

            RegisterAccess.WriteA(ref _cpu, 7, 0x12345678);

            Assert.That(_cpu.MSP, Is.EqualTo(0x12345678u), "WriteA7 should write MSP when M=1 on 68020+");
            Assert.That(_cpu.SSP, Is.EqualTo(0xBB000000u), "SSP should be unchanged when writing MSP");
        }

        [Test]
        public void WriteA7_Supervisor_InterruptMode_WritesISP()
        {
            _cpu.MasterFlag = 0;
            _cpu.MSP = 0xAA000000;
            _cpu.SSP = 0;

            RegisterAccess.WriteA(ref _cpu, 7, 0x12345678);

            Assert.That(_cpu.SSP, Is.EqualTo(0x12345678u), "WriteA7 should write ISP (SSP) when M=0");
            Assert.That(_cpu.MSP, Is.EqualTo(0xAA000000u), "MSP should be unchanged when writing ISP");
        }

        [Test]
        public void IncA7_Supervisor_MasterMode_IncrementsMSP()
        {
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0x10000;
            _cpu.SSP = 0x20000;

            RegisterAccess.IncA(ref _cpu, 7, OperationSize.Long);

            Assert.That(_cpu.MSP, Is.EqualTo(0x10004u), "IncA7 should increment MSP when M=1 on 68020+");
            Assert.That(_cpu.SSP, Is.EqualTo(0x20000u), "SSP should be unchanged");
        }

        [Test]
        public void DecA7_Supervisor_MasterMode_DecrementsMSP()
        {
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0x10000;
            _cpu.SSP = 0x20000;

            RegisterAccess.DecA(ref _cpu, 7, OperationSize.Long);

            Assert.That(_cpu.MSP, Is.EqualTo(0x0FFfcu), "DecA7 should decrement MSP when M=1 on 68020+");
            Assert.That(_cpu.SSP, Is.EqualTo(0x20000u), "SSP should be unchanged");
        }

        [Test]
        public void IncA7_Byte_MasterMode_IncrementsBy2()
        {
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0x10000;

            RegisterAccess.IncA(ref _cpu, 7, OperationSize.Byte);

            Assert.That(_cpu.MSP, Is.EqualTo(0x10002u), "A7 byte increment should be 2 for word alignment (MSP)");
        }

        // =====================================================================
        // SRHelpers.SetSR: M-bit transitions should swap MSP↔ISP
        // =====================================================================

        [Test]
        public void SetSR_MasterToInterrupt_SwapsMSPtoISP()
        {
            // Start in master mode (M=1), supervisor
            _cpu.SupervisorFlag = 1;
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0xAA000000; // Current A7 should be MSP
            _cpu.SSP = 0xBB000000; // Stored ISP

            // Switch to interrupt mode (M=0) while staying in supervisor
            // SR with S=1, M=0: 0x2000
            SRHelpers.SetSR(ref _cpu, 0x2000);

            Assert.That(_cpu.MasterFlag, Is.EqualTo(0), "M flag should be 0 after SetSR");
            Assert.That(_cpu.SupervisorFlag, Is.EqualTo(1), "Should remain in supervisor mode");
            // After M 1→0: save MSP, load ISP into A7
            Assert.That(_cpu.MSP, Is.EqualTo(0xAA000000u), "MSP should be saved");
            Assert.That(RegisterAccess.ReadA(ref _cpu, 7), Is.EqualTo(0xBB000000u),
                "A7 should now be ISP (SSP) after M bit cleared");
        }

        [Test]
        public void SetSR_InterruptToMaster_SwapsISPtoMSP()
        {
            // Start in interrupt mode (M=0), supervisor
            _cpu.SupervisorFlag = 1;
            _cpu.MasterFlag = 0;
            _cpu.SSP = 0xBB000000; // Current A7 should be ISP (SSP)
            _cpu.MSP = 0xAA000000; // Stored MSP

            // Switch to master mode (M=1) while staying in supervisor
            // SR with S=1, M=1: 0x3000
            SRHelpers.SetSR(ref _cpu, 0x3000);

            Assert.That(_cpu.MasterFlag, Is.EqualTo(1), "M flag should be 1 after SetSR");
            Assert.That(_cpu.SupervisorFlag, Is.EqualTo(1), "Should remain in supervisor mode");
            // After M 0→1: save ISP, load MSP into A7
            Assert.That(_cpu.SSP, Is.EqualTo(0xBB000000u), "ISP (SSP) should be saved");
            Assert.That(RegisterAccess.ReadA(ref _cpu, 7), Is.EqualTo(0xAA000000u),
                "A7 should now be MSP after M bit set");
        }

        [Test]
        public void SetSR_SupervisorToUser_FromMasterMode_SavesMSP()
        {
            // Start in master mode (M=1), supervisor
            _cpu.SupervisorFlag = 1;
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0xAA000000;
            _cpu.SSP = 0xBB000000;
            _cpu.USP = 0xCC000000;

            // Switch to user mode: S=0, M=0 (M is meaningless in user mode)
            SRHelpers.SetSR(ref _cpu, 0x0000);

            Assert.That(_cpu.SupervisorFlag, Is.EqualTo(0), "Should be in user mode");
            Assert.That(RegisterAccess.ReadA(ref _cpu, 7), Is.EqualTo(0xCC000000u),
                "A7 should be USP in user mode");
            // MSP should have been saved from the active A7
            Assert.That(_cpu.MSP, Is.EqualTo(0xAA000000u), "MSP should be preserved");
        }

        // =====================================================================
        // ExceptionHandling: M bit must be cleared on exception entry
        // =====================================================================

        [Test]
        public void ProcessException_68020_ClearsMBit()
        {
            MockSystemBus bus = new MockSystemBus();
            // Set up vector table
            bus.WriteLong(0x00, 0x10000); // SSP
            bus.WriteLong(0x04, 0x1000);  // Reset PC
            bus.WriteLong(0x80, 0x2000);  // TRAP #0 handler (vector 32, offset 0x80)

            _cpu.Bus = bus;
            _cpu.SupervisorFlag = 1;
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0x10000;
            _cpu.SSP = 0x20000; // ISP
            _cpu.PC = 0x1000;

            ExceptionHandling.ProcessException(ref _cpu, TrapVector.Trap0);

            Assert.That(_cpu.MasterFlag, Is.EqualTo(0),
                "M bit must be cleared during exception processing on 68020+");
        }

        [Test]
        public void ProcessInterrupt_68020_ClearsMBit()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x64, 0x3000); // Auto-vector level 1 (vector 25, offset 0x64)

            _cpu.Bus = bus;
            _cpu.SupervisorFlag = 1;
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0x10000;
            _cpu.SSP = 0x20000; // ISP
            _cpu.PC = 0x1000;

            ExceptionHandling.ProcessInterrupt(ref _cpu, 1, 25);

            Assert.That(_cpu.MasterFlag, Is.EqualTo(0),
                "M bit must be cleared during interrupt processing on 68020+");
        }

        [Test]
        public void ProcessException_68020_MasterMode_SwitchesToISP()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x80, 0x2000); // TRAP #0 handler

            _cpu.Bus = bus;
            _cpu.SupervisorFlag = 1;
            _cpu.MasterFlag = 1;
            _cpu.MSP = 0x10000; // Current A7 (master stack)
            _cpu.SSP = 0x20000; // ISP (stored)
            _cpu.PC = 0x1000;

            ExceptionHandling.ProcessException(ref _cpu, TrapVector.Trap0);

            // After exception: M=0, stack frame should be on ISP
            Assert.That(_cpu.MasterFlag, Is.EqualTo(0), "M should be 0 after exception");
            // The SP after exception should be ISP minus the frame size
            // 68020 Format 0 frame = 8 bytes (SR + PC + format/vector)
            // But on M=1→M=0 transition, 68020 pushes Format 1 throwaway frame on MSP first,
            // then the real frame on ISP. For simplicity, check that ISP was used.
            uint sp = RegisterAccess.ReadA(ref _cpu, 7);
            Assert.That(sp, Is.LessThan(0x20000u),
                "Stack frame should have been pushed on ISP (SSP), not MSP");
            Assert.That(sp, Is.GreaterThanOrEqualTo(0x1FFF0u),
                "SP should be ISP minus frame size (8 bytes for Format 0)");
        }

        // =====================================================================
        // GetSR round-trip with M bit
        // =====================================================================

        [Test]
        public void GetSR_MBitSet_ReturnsBit12()
        {
            _cpu.NotZFlag = 1;
            _cpu.MasterFlag = 1;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x1000, Is.EqualTo(0x1000), "M flag should be bit 12 in SR");
        }

        [Test]
        public void RoundTrip_SR_68020_AllBits()
        {
            // 68020 SR: T1=1, T0=1, S=1, M=1, I=7, X=1, N=1, Z=1, V=1, C=1
            // That's 0xF71F
            _cpu.SupervisorFlag = 1;
            SRHelpers.SetSR(ref _cpu, 0xF71F);
            ushort result = SRHelpers.GetSR(ref _cpu);
            Assert.That(result, Is.EqualTo((ushort)0xF71F), "SR round-trip should preserve all 68020 bits");
        }
    }
}
