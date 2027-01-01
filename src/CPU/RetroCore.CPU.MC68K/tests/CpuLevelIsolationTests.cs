// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests that verify CPU-level isolation: instructions from higher CPU levels
    /// must trigger illegal instruction exceptions on lower CPU levels.
    /// 68030 opcodes must NOT work in 68020 mode.
    /// 68040 opcodes must NOT work in 68020 or 68030 mode.
    /// Also verifies MOVEC register availability per CPU level.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class CpuLevelIsolationTests
    {
        private const uint ILLEGAL_HANDLER = 0x00002000;
        private const uint LINEF_HANDLER = 0x00002100;
        private const uint PRIV_HANDLER = 0x00005000;

        private static MC68KCpu CreateCpu(MockSystemBus bus, CpuLevel level)
        {
            bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            bus.WriteLong(0x000004, 0x00001000); // Initial PC
            bus.WriteLong(0x000010, ILLEGAL_HANDLER); // Illegal instruction vector
            bus.WriteLong(0x00002C, LINEF_HANDLER);   // Line-F vector
            bus.WriteLong(0x000020, PRIV_HANDLER);    // Privilege violation

            MC68KCpu cpu = new MC68KCpu(bus, level);
            cpu.Reset();
            return cpu;
        }

        private static int Execute(MC68KCpu cpu, MockSystemBus bus, ushort opcode)
        {
            bus.WriteWord(cpu.State.PC, opcode);
            return cpu.ExecuteOneSafe();
        }

        private static int Execute(MC68KCpu cpu, MockSystemBus bus, ushort opcode, ushort ext)
        {
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, opcode);
            bus.WriteWord(pc + 2, ext);
            return cpu.ExecuteOneSafe();
        }

        private static ushort MovecExt(int regNum, int crCode)
        {
            return (ushort)((regNum << 12) | crCode);
        }

        // ================================================================
        // 68020 instructions must be ILLEGAL on 68000 and 68010
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void EXTB_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0x49C0); // EXTB.L D0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"EXTB.L should be illegal on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void MULL_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0x4C01, 0x0000); // MULU.L D1,D0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"MULL should be illegal on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void DIVL_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0x4C41, 0x0000); // DIVU.L D1,D0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"DIVL should be illegal on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void BFTST_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0xE8C0, 0x0008); // BFTST D0{0:8}

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"BFTST should be illegal on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void TRAPcc_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0x50FC); // TRAPT (no operand)

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"TRAPcc should be illegal on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void CAS_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            cpu.State.A0 = 0x2000;
            Execute(cpu, bus, 0x0CD0, 0x0040); // CAS.W D0,D1,(A0)

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"CAS should be illegal on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void PACK_IllegalOnPre020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0x8141, 0x0000); // PACK D1,D0,#0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                $"PACK should be illegal on {level}");
        }

        // ================================================================
        // 68040 instructions must be ILLEGAL on 68020 and 68030
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        public void MOVE16_IllegalOnPre040(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0xF620, 0x1000); // MOVE16 (A0)+,(A1)+

            // Line-F opcodes → Line-F exception on pre-040
            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER),
                $"MOVE16 should trigger Line-F on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        public void CINVA_IllegalOnPre040(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0xF4D8); // CINVA

            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER),
                $"CINVA should trigger Line-F on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        public void CPUSHA_IllegalOnPre040(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            Execute(cpu, bus, 0xF4F8); // CPUSHA

            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER),
                $"CPUSHA should trigger Line-F on {level}");
        }

        // ================================================================
        // CALLM/RTM must be ILLEGAL on 68040 (removed)
        // ================================================================

        [Test]
        public void CALLM_WorksOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.A0 = 0x2000;
            uint pcBefore = cpu.State.PC;
            Execute(cpu, bus, 0x06D0, 0x0000); // CALLM #0,(A0)

            // Should NOT illegal — stubbed but accepted
            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "CALLM should be accepted on 68020");
        }

        [Test]
        public void CALLM_WorksOn68030()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
            cpu.State.A0 = 0x2000;
            Execute(cpu, bus, 0x06D0, 0x0000);

            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "CALLM should be accepted on 68030");
        }

        [Test]
        public void CALLM_IllegalOn68040()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);
            cpu.State.A0 = 0x2000;
            Execute(cpu, bus, 0x06D0, 0x0000);

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "CALLM must be illegal on 68040");
        }

        [Test]
        public void RTM_IllegalOn68040()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);
            Execute(cpu, bus, 0x06C0); // RTM D0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "RTM must be illegal on 68040");
        }

        // ================================================================
        // MOVEC register isolation per CPU level
        // ================================================================

        [Test]
        public void MOVEC_CACR_IllegalOn68010()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68010);
            cpu.State.D0 = 0x03;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x002)); // MOVEC D0,CACR

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "CACR should be illegal on 68010");
        }

        [Test]
        public void MOVEC_CAAR_IllegalOn68040()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);
            cpu.State.D0 = 0x12345678;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x802)); // MOVEC D0,CAAR

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "CAAR must be illegal on 68040 (removed)");
        }

        [Test]
        public void MOVEC_TC_IllegalOn68030()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
            cpu.State.D0 = 0x80000000;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x003)); // MOVEC D0,TC

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "TC (0x003) must be illegal on 68030 (68040 only)");
        }

        [Test]
        public void MOVEC_ITT0_IllegalOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.D0 = 0xFF008000;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x004)); // MOVEC D0,ITT0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "ITT0 must be illegal on 68020 (68040 only)");
        }

        [Test]
        public void MOVEC_SRP_IllegalOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.D0 = 0x00100000;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x807)); // MOVEC D0,SRP

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "SRP (0x807) must be illegal on 68020 (68040 only)");
        }

        [Test]
        public void MOVEC_TC_WorksOn68040()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);
            cpu.State.D0 = 0x8000;   // E, bit 15 of the 16-bit register of a 68040
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x003));

            Assert.That(cpu.State.TC, Is.EqualTo(0x8000u),
                "TC should work on 68040");
        }

        [Test]
        public void MOVEC_CAAR_WorksOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.D0 = 0x12345678;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x802));

            Assert.That(cpu.State.CAAR, Is.EqualTo(0x12345678u),
                "CAAR should work on 68020");
        }

        [Test]
        public void MOVEC_CAAR_WorksOn68030()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
            cpu.State.D0 = 0xABCDEF00;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x802));

            Assert.That(cpu.State.CAAR, Is.EqualTo(0xABCDEF00u),
                "CAAR should work on 68030");
        }

        // ================================================================
        // 68020 instructions still work on 68030 and 68040
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void EXTB_WorksOnAllPost020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            cpu.State.D0 = 0xFFFF0080;
            Execute(cpu, bus, 0x49C0); // EXTB.L D0

            Assert.That(cpu.State.D0, Is.EqualTo(0xFFFFFF80u),
                $"EXTB.L should work on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void BFEXTU_WorksOnAllPost020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            cpu.State.D0 = 0xAB000000;
            Execute(cpu, bus, 0xE9C0, (ushort)((1 << 12) | (0 << 6) | 8)); // BFEXTU D0{0:8},D1

            Assert.That(cpu.State.D1, Is.EqualTo(0x000000ABu),
                $"BFEXTU should work on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void MULL_WorksOnAllPost020(CpuLevel level)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            cpu.State.D0 = 100;
            cpu.State.D1 = 200;
            Execute(cpu, bus, 0x4C01, 0x0000); // MULU.L D1,D0

            Assert.That(cpu.State.D0, Is.EqualTo(20000u),
                $"MULU.L should work on {level}");
        }

        // ================================================================
        // EA mode expansions on 68020+
        // ================================================================

        [Test]
        public void TST_Long_An_WorksOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.A1 = 0x00000000;
            // TST.L A1: opcode = 0x4A89 (size=10, mode=001, reg=001)
            Execute(cpu, bus, 0x4A89);

            // Should NOT illegal — A1=0 → Z set
            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "TST.L An should work on 68020");
            ushort sr = SRHelpers.GetSR(ref cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z should be set for TST.L A1=0");
        }

        [Test]
        public void TST_Long_An_IllegalOn68000()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68000);
            Execute(cpu, bus, 0x4A89); // TST.L A1

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "TST.L An should be illegal on 68000");
        }

        [Test]
        public void CMPI_PCRelative_WorksOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            // CMPI.L #$12345678,(d16,PC): opcode=0x0CBA, imm=0x1234,0x5678, disp=0x0000
            // EA mode=111, reg=010 (PC displacement)
            // Write the immediate value and displacement
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0x0CBA);     // CMPI.L, EA = (d16,PC)
            bus.WriteWord(pc + 2, 0x0000); // Immediate high
            bus.WriteWord(pc + 4, 0x0000); // Immediate low (0)
            bus.WriteWord(pc + 6, 0x0000); // Displacement (0 = points to the displacement word itself)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "CMPI.L with PC-relative EA should work on 68020");
        }

        [Test]
        public void CMPI_PCRelative_IllegalOn68000()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68000);
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0x0CBA);     // CMPI.L, EA = (d16,PC)
            bus.WriteWord(pc + 2, 0x0000);
            bus.WriteWord(pc + 4, 0x0000);
            bus.WriteWord(pc + 6, 0x0000);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "CMPI.L with PC-relative should be illegal on 68000");
        }

        [Test]
        public void CHK_Long_WorksOn68020()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x000018, 0x00004000); // CHK vector
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.D0 = 5;  // Value to check
            cpu.State.D1 = 10; // Upper bound
            // CHK.L D1,D0: opcode = 0x4101 (rrr=000, opmode=100, EA=Dn reg=001)
            Execute(cpu, bus, 0x4101);

            // 5 is in bounds [0,10] → no trap
            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "CHK.L should work on 68020");
            Assert.That(cpu.State.PC, Is.Not.EqualTo(0x4000u),
                "Value in bounds should not trap");
        }

        [Test]
        public void CHK_Long_IllegalOn68000()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68000);
            cpu.State.D0 = 5;
            cpu.State.D1 = 10;
            Execute(cpu, bus, 0x4101); // CHK.L D1,D0

            Assert.That(cpu.State.PC, Is.EqualTo(ILLEGAL_HANDLER),
                "CHK.L should be illegal on 68000");
        }

        [Test]
        public void CHK_Long_OutOfBounds_Traps()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x000018, 0x00004000); // CHK vector
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.D0 = 20; // Out of bounds
            cpu.State.D1 = 10; // Upper bound
            Execute(cpu, bus, 0x4101);

            Assert.That(cpu.State.PC, Is.EqualTo(0x4000u),
                "CHK.L out of bounds should trap");
        }

        // ================================================================
        // CACR mask differs per CPU level
        // ================================================================

        [Test]
        public void MOVEC_CACR_020_MaskTo0F()
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);
            cpu.State.D0 = 0xFFFFFFFF;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x002));

            Assert.That(cpu.State.CACR, Is.EqualTo(0x0Fu),
                "68020 CACR write should mask to 0x0F");
        }

        /// <summary>
        /// MC68030 User's Manual, section 6.3.1: WA, DBE, FD, ED, IBE, FI and EI can be read back; CD, CED, CI and CEI
        /// are always read as zero, and so are the reserved bits.
        /// </summary>
        [Test]
        public void MOVEC_CACR_030_ReadsBackEveryBitThatIsKept()
        {
            Assert.That(ReadBackCacr(CpuLevel.M68030, 0xFFFFFFFF), Is.EqualTo(0x3313u));
        }

        /// <summary>
        /// Amiga Kickstart 2.04 and 3.1 know a 68030 by this: they write 0A09h and look whether FD, bit 9, is kept.
        /// A 68020 has no such bit.
        /// </summary>
        [Test]
        public void MOVEC_CACR_030_KeepsTheFreezeBitOfTheDataCache()
        {
            Assert.That(ReadBackCacr(CpuLevel.M68030, 0x0A09), Is.EqualTo(0x0201u));
        }

        private static uint ReadBackCacr(CpuLevel level, uint written)
        {
            MockSystemBus bus = new MockSystemBus();
            MC68KCpu cpu = CreateCpu(bus, level);
            cpu.State.D0 = written;
            Execute(cpu, bus, 0x4E7B, MovecExt(0, 0x002));
            Execute(cpu, bus, 0x4E7A, MovecExt(1, 0x002));
            Assert.That(cpu.State.CACR, Is.EqualTo(cpu.State.D1), "a debugger sees the register as a program reads it");
            return cpu.State.D1;
        }

        /// <summary>
        /// Figure 4-4 of the M68040 User's Manual has two bits, figure 5-5 of the M68060 User's Manual eleven, of which the
        /// two that clear the branch cache always read 0.
        /// </summary>
        [TestCase(CpuLevel.M68040, 0x8000_8000u)]
        [TestCase(CpuLevel.M68060, 0xF880_E000u)]
        public void MOVEC_CACR_040_And_060_KeepOnlyTheBitsTheyHave(CpuLevel level, uint kept)
        {
            Assert.That(ReadBackCacr(level, 0xFFFFFFFF), Is.EqualTo(kept));
        }

        /// <summary>
        /// Amiga Kickstart 3.1 knows a 68040 and a 68060 by this: it writes 0A09h and looks whether bit 0 reads 0.
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void MOVEC_CACR_040_And_060_LoseTheEnableBitOfThe68030(CpuLevel level)
        {
            Assert.That(ReadBackCacr(level, 0x0A09), Is.Zero);
        }
    }
}
