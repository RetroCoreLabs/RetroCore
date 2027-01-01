// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68040-specific instructions and register changes.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class Instruction68040Tests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC
            _bus.WriteLong(0x000010, 0x00002000); // Illegal instruction vector

            _cpu = new MC68KCpu(_bus, CpuLevel.M68040);
            _cpu.Reset();
        }

        private int Execute(ushort opcode)
        {
            _bus.WriteWord(_cpu.State.PC, opcode);
            return _cpu.ExecuteOneSafe();
        }

        private int Execute(ushort opcode, ushort ext1)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            return _cpu.ExecuteOneSafe();
        }

        // Helper for MOVEC extension word
        private static ushort MovecExt(int regNum, int crCode)
        {
            return (ushort)((regNum << 12) | crCode);
        }

        // ================================================================
        // MOVE16 — Move 16 Bytes
        // ================================================================

        [Test]
        public void MOVE16_Copies16Bytes()
        {
            // Write 16 bytes at 0x2000 (aligned)
            _bus.WriteLong(0x2000, 0x11111111);
            _bus.WriteLong(0x2004, 0x22222222);
            _bus.WriteLong(0x2008, 0x33333333);
            _bus.WriteLong(0x200C, 0x44444444);

            _cpu.State.A0 = 0x2000; // Source
            _cpu.State.A1 = 0x3000; // Destination

            // MOVE16 (A0)+,(A1)+: opcode = 0xF620 | 0 = 0xF620, ext = (1 << 12) = 0x1000
            Execute(0xF620, 0x1000);

            Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0x11111111u));
            Assert.That(_bus.ReadMemory32(0x3004), Is.EqualTo(0x22222222u));
            Assert.That(_bus.ReadMemory32(0x3008), Is.EqualTo(0x33333333u));
            Assert.That(_bus.ReadMemory32(0x300C), Is.EqualTo(0x44444444u));
        }

        [Test]
        public void MOVE16_PostIncrementsBothRegisters()
        {
            _cpu.State.A0 = 0x2000;
            _cpu.State.A1 = 0x3000;

            Execute(0xF620, 0x1000);

            Assert.That(_cpu.State.A0, Is.EqualTo(0x2010u), "A0 should be incremented by 16");
            Assert.That(_cpu.State.A1, Is.EqualTo(0x3010u), "A1 should be incremented by 16");
        }

        [Test]
        public void MOVE16_IsIllegalOn68030()
        {
            MockSystemBus bus030 = new MockSystemBus();
            bus030.WriteLong(0x000000, 0x00010000);
            bus030.WriteLong(0x000004, 0x00001000);
            bus030.WriteLong(0x00002C, 0x00002000); // Line-F vector (vector 11, offset 0x2C)

            MC68KCpu cpu030 = new MC68KCpu(bus030, CpuLevel.M68030);
            cpu030.Reset();

            uint pc = cpu030.State.PC;
            bus030.WriteWord(pc, 0xF620);
            bus030.WriteWord(pc + 2, 0x1000);
            cpu030.ExecuteOneSafe();

            Assert.That(cpu030.State.PC, Is.EqualTo(0x2000u),
                "MOVE16 on 68030 should trigger Line-F exception");
        }

        // ================================================================
        // CINV/CPUSH — Cache Operations (stubbed as no-op)
        // ================================================================

        [Test]
        public void CINVA_DoesNotCrash()
        {
            uint pcBefore = _cpu.State.PC;
            // CINVA (invalidate all, both caches): 0xF4D8 = 1111 0100 1101 1000
            Execute(0xF4D8);
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
        }

        [Test]
        public void CPUSHA_DoesNotCrash()
        {
            uint pcBefore = _cpu.State.PC;
            // CPUSHA (push all, both caches): 0xF4F8 = 1111 0100 1111 1000
            Execute(0xF4F8);
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
        }

        [Test]
        public void CINV_RequiresSupervisor()
        {
            _cpu.State.SupervisorFlag = 0; // User mode
            _bus.WriteLong(0x000020, 0x00005000); // Privilege violation vector
            Execute(0xF4D8); // CINVA

            Assert.That(_cpu.State.PC, Is.EqualTo(0x5000u),
                "CINV in user mode should trigger privilege violation");
        }

        // ================================================================
        // CALLM/RTM — Must be ILLEGAL on 68040
        // ================================================================

        [Test]
        public void CALLM_IsIllegalOn68040()
        {
            uint pc = _cpu.State.PC;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(pc, 0x06D0);    // CALLM (A0)
            _bus.WriteWord(pc + 2, 0x0000); // arg count
            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u),
                "CALLM on 68040 should trigger illegal instruction");
        }

        [Test]
        public void RTM_IsIllegalOn68040()
        {
            _bus.WriteWord(_cpu.State.PC, 0x06C0); // RTM D0
            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u),
                "RTM on 68040 should trigger illegal instruction");
        }

        // ================================================================
        // MOVEC — 68040 registers
        // ================================================================

        [Test]
        public void MOVEC_68040_WriteTC()
        {
            // The register has 16 bits, and only E (bit 15) and P (bit 14) exist: the others read as zero.
            // M68040 User's Manual, figure 3-4.
            _cpu.State.D0 = 0xFFFFFFFF;
            Execute(0x4E7B, MovecExt(0, 0x003)); // MOVEC D0,TC

            Assert.That(_cpu.State.TC, Is.EqualTo(0xC000u));
        }

        [Test]
        public void MOVEC_68040_ReadTC()
        {
            _cpu.State.TC = 0x12345678;
            Execute(0x4E7A, MovecExt(0, 0x003)); // MOVEC TC,D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0x12345678u));
        }

        [Test]
        public void MOVEC_68040_WriteITT0()
        {
            _cpu.State.D0 = 0xFF008000; // Enable, match range
            Execute(0x4E7B, MovecExt(0, 0x004));

            Assert.That(_cpu.State.ITT0, Is.EqualTo(0xFF008000u));
        }

        [Test]
        public void MOVEC_68040_WriteDTT0()
        {
            _cpu.State.D0 = 0xAA008000;
            Execute(0x4E7B, MovecExt(0, 0x006));

            Assert.That(_cpu.State.DTT0, Is.EqualTo(0xAA008000u));
        }

        [Test]
        public void MOVEC_68040_WriteSRP()
        {
            _cpu.State.D0 = 0x00100000;
            Execute(0x4E7B, MovecExt(0, 0x807));

            Assert.That(_cpu.State.SRP, Is.EqualTo(0x00100000u));
        }

        [Test]
        public void MOVEC_68040_WriteURP()
        {
            _cpu.State.D0 = 0x00200000;
            Execute(0x4E7B, MovecExt(0, 0x806));

            Assert.That(_cpu.State.URP, Is.EqualTo(0x00200000u));
        }

        [Test]
        public void MOVEC_68040_CAAR_IsIllegal()
        {
            // CAAR (0x802) removed in 68040
            _cpu.State.D0 = 0x12345678;
            Execute(0x4E7B, MovecExt(0, 0x802));

            Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u),
                "CAAR on 68040 should trigger illegal instruction");
        }

        [Test]
        public void MOVEC_68040_TC_IsIllegalOn68030()
        {
            MockSystemBus bus030 = new MockSystemBus();
            bus030.WriteLong(0x000000, 0x00010000);
            bus030.WriteLong(0x000004, 0x00001000);
            bus030.WriteLong(0x000010, 0x00002000);

            MC68KCpu cpu030 = new MC68KCpu(bus030, CpuLevel.M68030);
            cpu030.Reset();

            cpu030.State.D0 = 0x80000000;
            uint pc = cpu030.State.PC;
            bus030.WriteWord(pc, 0x4E7B);
            bus030.WriteWord(pc + 2, MovecExt(0, 0x003)); // TC
            cpu030.ExecuteOneSafe();

            Assert.That(cpu030.State.PC, Is.EqualTo(0x2000u),
                "TC register on 68030 should trigger illegal instruction");
        }

        // ================================================================
        // Verify 68020 instructions still work on 68040
        // ================================================================

        [Test]
        public void EXTB_WorksOn68040()
        {
            _cpu.State.D0 = 0xFFFF0080;
            Execute(0x49C0); // EXTB.L D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFF80u));
        }

        [Test]
        public void BitfieldWorksOn68040()
        {
            _cpu.State.D0 = 0xFF000000;
            // BFEXTU D0{0:8},D1
            Execute(0xE9C0, (ushort)((1 << 12) | (0 << 6) | 8));

            Assert.That(_cpu.State.D1, Is.EqualTo(0x000000FFu));
        }
    }
}
