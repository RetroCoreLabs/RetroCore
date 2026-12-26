// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68020+ exception frame formats:
    ///   Format $0: 4-word normal frame (8 bytes)
    ///   Format $1: 4-word throwaway frame (pushed on MSP during M=1 interrupt)
    ///   Format $2: 6-word instruction exception frame (12 bytes) — CHK, TRAPV, DivByZero, Trace
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class ExceptionFrame020Tests
    {
        private const uint INITIAL_SSP = 0x10000;
        private const uint INITIAL_MSP = 0x20000;

        private static MC68KCpu Create020(MockSystemBus bus)
        {
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68020);
            cpu.Reset();
            return cpu;
        }

        private static ushort ReadWord(MockSystemBus bus, uint addr) => bus.ReadMemory16(addr);
        private static uint ReadLong(MockSystemBus bus, uint addr) => bus.ReadMemory32(addr);

        // ================================================================
        // Format $2 — 6-word frame for CHK, TRAPV, DivByZero, Trace
        // Layout: SR (2) + PC (4) + Format/Vector (2) + Instruction Address (4) = 12 bytes
        // ================================================================

        [Test]
        public void Format2_TRAPV_HasInstructionAddress()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x1C, 0x3000); // TRAPV handler (vector 7)

            MC68KCpu cpu = Create020(bus);
            cpu.State.PPC = 0x1000; // Instruction that caused trap
            cpu.State.PC = 0x1002;  // PC after the instruction

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.TrapVInstruction);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);

            // Frame should be 12 bytes (6 words)
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 12), "Format $2 frame = 12 bytes");

            // SP+0: SR
            // SP+2: PC (4 bytes)
            uint framePC = ReadLong(bus, sp + 2);
            Assert.That(framePC, Is.EqualTo(0x1002u), "PC in frame should be current PC");

            // SP+6: Format/Vector word
            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0x2000), "Format nibble should be $2");
            Assert.That(fvWord & 0x0FFF, Is.EqualTo(7 * 4), "Vector offset should be 7*4=28");

            // SP+8: Instruction address (PPC)
            uint instrAddr = ReadLong(bus, sp + 8);
            Assert.That(instrAddr, Is.EqualTo(0x1000u), "Instruction address should be PPC");
        }

        [Test]
        public void Format2_DivByZero_HasFormat2()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x14, 0x3000); // DivByZero handler (vector 5)

            MC68KCpu cpu = Create020(bus);
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1004;

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.DivideByZero);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0x2000), "DivByZero should use Format $2");
        }

        [Test]
        public void Format2_CHK_HasFormat2()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x18, 0x3000); // CHK handler (vector 6)

            MC68KCpu cpu = Create020(bus);
            cpu.State.PPC = 0x1000;
            cpu.State.PC = 0x1004;

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.ChkInstruction);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0x2000), "CHK should use Format $2");
        }

        [Test]
        public void Format0_TRAP_DoesNotUseFormat2()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x80, 0x3000); // TRAP #0 handler (vector 32)

            MC68KCpu cpu = Create020(bus);

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.Trap0);

            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);

            // Format $0 frame = 8 bytes
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 8), "Format $0 frame = 8 bytes");

            ushort fvWord = ReadWord(bus, sp + 6);
            Assert.That(fvWord & 0xF000, Is.EqualTo(0x0000), "TRAP should use Format $0");
        }

        // ================================================================
        // Format $1 — Throwaway frame on MSP during M=1 interrupt
        // ================================================================

        [Test]
        public void Interrupt_M1_PushesThrowawayOnMSP()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x64, 0x4000); // Auto-vector level 1 (vector 25)

            MC68KCpu cpu = Create020(bus);
            cpu.State.SupervisorFlag = 1;
            cpu.State.MasterFlag = 1;
            cpu.State.MSP = INITIAL_MSP;
            cpu.State.SSP = INITIAL_SSP; // ISP
            cpu.State.PC = 0x1000;

            ExceptionHandling.ProcessInterrupt(ref cpu.State, 1, 25);

            // After interrupt: M=0, throwaway frame on MSP, real frame on ISP
            Assert.That(cpu.State.MasterFlag, Is.EqualTo(0), "M should be 0 after interrupt");

            // Check throwaway frame on MSP (8 bytes = 4 words)
            uint msp = cpu.State.MSP;
            Assert.That(msp, Is.EqualTo(INITIAL_MSP - 8), "Throwaway frame = 8 bytes on MSP");

            ushort throwawayFV = ReadWord(bus, msp + 6);
            Assert.That(throwawayFV & 0xF000, Is.EqualTo(0x1000),
                "Throwaway frame should have Format $1");

            // Check real frame on ISP (current SP)
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp, Is.LessThan(INITIAL_SSP), "Real frame should be on ISP");
        }

        [Test]
        public void Interrupt_M0_NoThrowawayFrame()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x64, 0x4000);

            MC68KCpu cpu = Create020(bus);
            cpu.State.SupervisorFlag = 1;
            cpu.State.MasterFlag = 0;
            cpu.State.SSP = INITIAL_SSP;
            cpu.State.MSP = INITIAL_MSP;
            cpu.State.PC = 0x1000;

            ExceptionHandling.ProcessInterrupt(ref cpu.State, 1, 25);

            // No throwaway: MSP should be unchanged
            Assert.That(cpu.State.MSP, Is.EqualTo(INITIAL_MSP), "MSP should be unchanged when M=0");

            // Real frame on ISP (SSP)
            uint sp = RegisterAccess.ReadA(ref cpu.State, 7);
            Assert.That(sp, Is.EqualTo(INITIAL_SSP - 8), "Format $0 frame = 8 bytes on ISP");
        }

        [Test]
        public void Exception_M1_PushesThrowawayOnMSP()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x00, INITIAL_SSP);
            bus.WriteLong(0x04, 0x1000);
            bus.WriteLong(0x80, 0x4000); // TRAP #0 vector

            MC68KCpu cpu = Create020(bus);
            cpu.State.SupervisorFlag = 1;
            cpu.State.MasterFlag = 1;
            cpu.State.MSP = INITIAL_MSP;
            cpu.State.SSP = INITIAL_SSP;
            cpu.State.PC = 0x1000;

            ExceptionHandling.ProcessException(ref cpu.State, TrapVector.Trap0);

            // Throwaway frame on MSP
            uint msp = cpu.State.MSP;
            Assert.That(msp, Is.EqualTo(INITIAL_MSP - 8), "Throwaway frame = 8 bytes on MSP");

            ushort throwawayFV = ReadWord(bus, msp + 6);
            Assert.That(throwawayFV & 0xF000, Is.EqualTo(0x1000), "Should be Format $1");
        }
    }
}
