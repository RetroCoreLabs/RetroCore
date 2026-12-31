// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68030/68040 MMU instruction support.
    /// PMOVE, PFLUSH, PTEST, and their 68040 short forms.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class MmuTests
    {
        private MockSystemBus _bus = null!;
        private uint _runAt;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _runAt = 0x4000;
            _bus.WriteLong(0x000000, 0x00010000);
            _bus.WriteLong(0x000004, 0x00001000);
            _bus.WriteLong(0x000010, 0x00002000); // Illegal
            _bus.WriteLong(0x00002C, 0x00002100); // Line-F
            _bus.WriteLong(0x000020, 0x00005000); // Privilege violation
        }

        private MC68KCpu Create030()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68030);
            cpu.Reset();
            return cpu;
        }

        private MC68KCpu Create040()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68040);
            cpu.Reset();
            return cpu;
        }

        // ================================================================
        // PMOVE — 68030 MMU register access
        // Reference: 68030 Assembly Language Reference p.611 / MC68030 UM Table 9-1.
        // Extension word: bit 15 = 0; bits 14-10 = MMU Register field (FIVE bits,
        // NOT bits 12-10); bit 9 = direction (0=to MMU, 1=from MMU); bit 8 = FD.
        //   00010=TT0 00011=TT1 10000=TC 10010=SRP 10011=CRP 11000=MMUSR
        //   write ext: TT0=0x0800 TT1=0x0C00 TC=0x4000 SRP=0x4800 CRP=0x4C00 MMUSR=0x6000
        // Reading only bits 12-10 makes TT0/TT1 alias SRP/CRP — bit 14 distinguishes them.
        // Opcode: 0xF000 | EA
        // ================================================================

        [Test]
        public void Reset_TurnsTranslationOff_AndFetchesTheVectorsUntranslated()
        {
            // MC68030 User's Manual, section 9: a reset clears the E bit of TC. A Mac IIci warm
            // reset with the MMU still on walked the old page tables for the reset vector and
            // took a bus error at address 0 (2026-11-02).
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x2000, 0x80C07760);
            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4000);
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(1), "precondition: the MMU is on");
            // Page tables that would send every logical address somewhere unmapped.
            cpu.State.CRP = 0xFFFF_FFF0u;
            cpu.State.SRP = 0xFFFF_FFF0u;

            cpu.Reset();

            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(0), "reset turns translation off");
            Assert.That(cpu.State.TC & 0x80000000u, Is.EqualTo(0u), "the E bit of TC is cleared");
            Assert.That(cpu.State.SSP, Is.EqualTo(0x00010000u), "the reset vectors were read untranslated (SetUp wrote them)");
            Assert.That(cpu.State.PC, Is.EqualTo(0x00001000u));
        }

        [Test]
        public void PMOVE_WriteTC_EnablesMMU()
        {
            // pmove (A0),TC — opGroup=010, regSelect=000(TC), dir=0, fd=0
            // ext = 0x4000
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x2000, 0x80C07760); // E bit set, 4 KB pages, 7 + 7 + 6 bits of index: 32 in all

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4000); // opGroup=010, regSelect=TC, dir=toMMU, fd=0
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.TC, Is.EqualTo(0x80C07760u), "TC should be written");
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(1), "MMU should be enabled");
        }

        /// <summary>
        /// MC68EC030/D, instruction table: PFLUSH and PLOAD have no effect, PMOVE reaches the access control registers. No
        /// exception is named for any of them.
        /// </summary>
        [Test]
        public void ThePmove_OfA68EC030_ReachesOnlyTheAccessControlRegisters()
        {
            MC68KCpu cpu = Create030();
            cpu.HasMmu = false;
            _bus.WriteLong(0x2000, 0x80000000);
            int[] extensions = { 0x4000, 0x0800, 0x0C00, 0x2400, 0x2010 };
            uint pc = cpu.State.PC;
            for (int i = 0; i < extensions.Length; i++)
            {
                cpu.State.A0 = 0x2000;
                _bus.WriteWord(pc, 0xF010);
                _bus.WriteWord(pc + 2, (ushort)extensions[i]);
                cpu.ExecuteOneSafe();
                pc += 4;
                Assert.That(cpu.State.PC, Is.EqualTo(pc), "no exception for " + extensions[i].ToString("X4"));
            }
            Assert.That(cpu.State.MmuEnabled, Is.Zero);
            Assert.That(cpu.State.TC, Is.Zero);
            Assert.That(cpu.State.ITT0, Is.EqualTo(0x80000000u));
            Assert.That(cpu.State.ITT1, Is.EqualTo(0x80000000u));
            cpu.Reset();
            Assert.That(cpu.HasMmu, Is.False, "a reset does not bring an MMU");
        }

        /// <summary>
        /// Another processor has its MMU, and only a 68030 can be told to have none.
        /// </summary>
        [Test]
        public void HasMmu_BelongsToTheProcessorInTheSocket()
        {
            MC68KCpu cpu = Create030();
            Assert.That(cpu.HasMmu, Is.True);
            cpu.HasMmu = false;
            cpu.Replace(CpuLevel.M68030);
            Assert.That(cpu.HasMmu, Is.True);
            cpu.Replace(CpuLevel.M68000);
            Assert.That(cpu.HasMmu, Is.False);
            Assert.Throws<System.InvalidOperationException>(() => cpu.HasMmu = false);
        }

        [Test]
        public void PMOVE_ReadTC()
        {
            // pmove TC,(A0) — opGroup=010, regSelect=000(TC), dir=1(from MMU)
            // ext = 0x4200
            MC68KCpu cpu = Create030();
            cpu.State.TC = 0x80004000;

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4200); // opGroup=010, regSelect=TC, dir=fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x80004000u), "TC should be read to memory");
        }

        [Test]
        public void PMOVE_WriteTT0()
        {
            // pmove (A0),TT0 — MMU Register field (bits 14-10) = 00010, dir=0
            // ext = 0x0800
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x2000, 0xFF008000);

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x0800); // MMU Register field=00010 (TT0), toMMU
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.ITT0, Is.EqualTo(0xFF008000u), "TT0 should be written");
        }

        [Test]
        public void PMOVE_WriteSRP_64bit()
        {
            // pmove (A0),SRP — opGroup=010, regSelect=010(SRP), dir=0
            // ext = 0x4800
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x2000, 0x80000002); // DT=valid short, limit
            _bus.WriteLong(0x2004, 0x00100000); // Table base

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4800); // opGroup=010, regSelect=SRP
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.SRP, Is.EqualTo(0x00100000u), "SRP table base should be written");
            Assert.That(cpu.State.SRPLimit, Is.EqualTo(0x80000002u), "SRP limit/DT should be written");
        }

        [Test]
        public void PMOVE_WriteCRP_64bit()
        {
            // pmove (A0),CRP — opGroup=010, regSelect=011(CRP), dir=0
            // ext = 0x4C00
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x2000, 0x80000002);
            _bus.WriteLong(0x2004, 0x00200000);

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4C00); // opGroup=010, regSelect=CRP
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.CRP, Is.EqualTo(0x00200000u), "CRP table base should be written");
            Assert.That(cpu.State.CRPLimit, Is.EqualTo(0x80000002u), "CRP limit/DT should be written");
        }

        [Test]
        public void PMOVE_ReadSRP_64bit()
        {
            // pmove SRP,(A0) — opGroup=010, regSelect=010(SRP), dir=1
            // ext = 0x4A00
            MC68KCpu cpu = Create030();
            cpu.State.SRPLimit = 0x80000002;
            cpu.State.SRP = 0x00100000;

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4A00); // opGroup=010, regSelect=SRP, dir=fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x80000002u), "SRP limit/DT");
            Assert.That(_bus.ReadMemory32(0x2004), Is.EqualTo(0x00100000u), "SRP table base");
        }

        // ================================================================
        // PMOVE encoding regression tests — Sun-3x/80 PROM sequences
        // These verify the fix for the bits 15-13 misinterpretation bug
        // ================================================================

        [Test]
        public void PMOVEFD_TC_LoadsTranslationControl()
        {
            // Sun-3x PROM at 0xFEFE02AA: pmovefd (A0),TC  [ext=0x4100]
            // opGroup=010, regSelect=000(TC), dir=0, fd=1
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x100, 0x80D07660);

            cpu.State.A0 = 0x100;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4100); // ext=0x4100: TC, toMMU, fd=1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.TC, Is.EqualTo(0x80D07660u), "TC should be loaded");
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(1), "MMU should be enabled (bit 31 set)");
            Assert.That(cpu.State.ITT0, Is.EqualTo(0u), "TT0 must NOT be modified");
        }

        [Test]
        public void PMOVE_TC_ReadsTranslationControl()
        {
            // Sun-3x PROM at 0xFEFE07C4: pmove TC,(A0)  [ext=0x4200]
            // opGroup=010, regSelect=000(TC), dir=1(from MMU)
            MC68KCpu cpu = Create030();
            cpu.State.TC = 0x80D07660;

            cpu.State.A0 = 0x200;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4200); // ext=0x4200: TC, fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x200), Is.EqualTo(0x80D07660u), "TC should be read back");
            Assert.That(cpu.State.ITT0, Is.EqualTo(0u), "TT0 must NOT be modified");
        }

        [Test]
        public void PMOVE_TC_WithoutFD_FlushesATC()
        {
            // pmove (A0),TC — fd=0 (should flush ATC, no-op in emulation but must work)
            // ext = 0x4000
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x100, 0x80D07660);

            cpu.State.A0 = 0x100;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4000); // ext=0x4000: TC, toMMU, fd=0
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.TC, Is.EqualTo(0x80D07660u), "TC should be loaded");
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(1), "MMU should be enabled");
        }

        [Test]
        public void PMOVE_TC_DisableClearsMmuEnabled()
        {
            // Write TC=0 to disable MMU
            MC68KCpu cpu = Create030();
            // A root pointer of type 1 with offset 0: every address maps to itself.
            cpu.State.CRPLimit = 0x7FFF0001;
            cpu.State.TC = 0x80D07660;
            cpu.State.MmuEnabled = 1;
            _bus.WriteLong(0x100, 0x00000000);

            cpu.State.A0 = 0x100;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4100); // pmovefd (A0),TC
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.TC, Is.EqualTo(0u), "TC should be zero");
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(0), "MMU should be disabled");
        }

        [Test]
        public void PMOVE_SRP_LoadsSupervisorRootPointer()
        {
            // pmove (A0),SRP — ext=0x4800 (opGroup=010, regSelect=010=SRP)
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x100, 0x80000002); // DT + limit
            _bus.WriteLong(0x104, 0x00300000); // Table base

            cpu.State.A0 = 0x100;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4800);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.SRP, Is.EqualTo(0x00300000u), "SRP table base");
            Assert.That(cpu.State.SRPLimit, Is.EqualTo(0x80000002u), "SRP limit/DT");
            Assert.That(cpu.State.TC, Is.EqualTo(0u), "TC must be unchanged");
        }

        [Test]
        public void PMOVE_CRP_LoadsCpuRootPointer()
        {
            // pmove (A0),CRP — ext=0x4C00 (opGroup=010, regSelect=011=CRP)
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x100, 0x80000002);
            _bus.WriteLong(0x104, 0x00400000);

            cpu.State.A0 = 0x100;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4C00);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.CRP, Is.EqualTo(0x00400000u), "CRP table base");
            Assert.That(cpu.State.CRPLimit, Is.EqualTo(0x80000002u), "CRP limit/DT");
            Assert.That(cpu.State.ITT0, Is.EqualTo(0u), "TT0 must NOT be modified");
        }

        [Test]
        public void PMOVE_TC_DoesNotModifyTTRegisters()
        {
            // Regression: loading TC must not touch TT0/TT1
            MC68KCpu cpu = Create030();
            cpu.State.ITT0 = 0xDEADBEEF;
            cpu.State.ITT1 = 0xCAFEBABE;
            _bus.WriteLong(0x100, 0x80D07660);

            cpu.State.A0 = 0x100;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4100); // pmovefd (A0),TC
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.TC, Is.EqualTo(0x80D07660u), "TC should be loaded");
            Assert.That(cpu.State.ITT0, Is.EqualTo(0xDEADBEEFu), "TT0 must be unchanged");
            Assert.That(cpu.State.ITT1, Is.EqualTo(0xCAFEBABEu), "TT1 must be unchanged");
        }

        [Test]
        public void Sun3x_ColdBoot_TC_Sequence()
        {
            // Sun-3x/80 PROM cold boot sequence:
            //   pmovefd (A0),TC  — enable PMMU
            //   pmove TC,(A1)    — read TC back to verify
            MC68KCpu cpu = Create030();
            // A root pointer of type 1 with offset 0: every address maps to itself.
            cpu.State.CRPLimit = 0x7FFF0001;
            _bus.WriteLong(0x0, 0x80D07660); // TC value at address 0

            // Step 1: pmovefd (A0),TC  [A0=0, ext=0x4100]
            cpu.State.A0 = 0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4100);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.TC, Is.EqualTo(0x80D07660u), "TC loaded in step 1");
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(1), "MMU enabled in step 1");

            // Step 2: pmove TC,(A1)  [A1=0x100, ext=0x4200]
            cpu.State.A1 = 0x100;
            pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF011);     // EA = (A1)
            _bus.WriteWord(pc + 2, 0x4200); // TC, fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x100), Is.EqualTo(0x80D07660u), "TC read back correctly");
        }

        // ================================================================
        // PMOVE — remaining register read/write paths
        // ================================================================

        [Test]
        public void PMOVE_WriteTT1()
        {
            // pmove (A0),TT1 — MMU Register field (bits 14-10) = 00011, dir=0
            // ext = 0x0C00
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x2000, 0x00FF8000);

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x0C00); // MMU Register field=00011 (TT1), toMMU
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.ITT1, Is.EqualTo(0x00FF8000u), "TT1 should be written");
        }

        [Test]
        public void PMOVE_ReadTT0()
        {
            // pmove TT0,(A0) — MMU Register field (bits 14-10) = 00010, dir=1
            // ext = 0x0A00
            MC68KCpu cpu = Create030();
            cpu.State.ITT0 = 0xFF008000;

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x0A00); // MMU Register field=00010 (TT0), fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xFF008000u), "TT0 should be read to memory");
        }

        [Test]
        public void PMOVE_ReadTT1()
        {
            // pmove TT1,(A0) — MMU Register field (bits 14-10) = 00011, dir=1
            // ext = 0x0E00
            MC68KCpu cpu = Create030();
            cpu.State.ITT1 = 0x00FF8000;

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x0E00); // MMU Register field=00011 (TT1), fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x00FF8000u), "TT1 should be read to memory");
        }

        [Test]
        public void PMOVE_ReadCRP_64bit()
        {
            // pmove CRP,(A0) — opGroup=010, regSelect=011(CRP), dir=1
            // ext = 0x4E00
            MC68KCpu cpu = Create030();
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00200000;

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4E00); // opGroup=010, regSelect=CRP, dir=fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x80000002u), "CRP limit/DT");
            Assert.That(_bus.ReadMemory32(0x2004), Is.EqualTo(0x00200000u), "CRP table base");
        }

        [Test]
        public void PMOVE_WriteMMUSR()
        {
            // pmove (A0),MMUSR — MMU Register field (bits 14-10) = 11000, dir=0
            // ext = 0x6000
            MC68KCpu cpu = Create030();
            _bus.WriteWord(0x2000, 0x1234);

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x6000); // MMU Register field=11000 (MMUSR), toMMU
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.MMUSR, Is.EqualTo(0x1234u), "MMUSR should be written");
        }

        [Test]
        public void PMOVE_ReadMMUSR()
        {
            // pmove MMUSR,(A0) — MMU Register field (bits 14-10) = 11000, dir=1
            // ext = 0x6200
            MC68KCpu cpu = Create030();
            cpu.State.MMUSR = 0xABCD;

            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x6200); // MMU Register field=11000 (MMUSR), fromMMU
            cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory16(0x2000), Is.EqualTo((ushort)0xABCD), "MMUSR should be read to memory");
        }

        // ================================================================
        // PLOAD — Preload ATC (no-op in emulation, verify no crash)
        // ================================================================

        [Test]
        public void PLOAD_030_DoesNotCrash()
        {
            // PLOAD: (ext & 0xFDE0) == 0x2000
            // ext = 0x2000 (PLOAD read, FC=0)
            MC68KCpu cpu = Create030();
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x2000); // PLOAD
            cpu.ExecuteOneSafe();

            // Just verify it didn't crash and PC advanced past the instruction
            Assert.That(cpu.State.PC, Is.EqualTo(pc + 4), "PLOAD should advance PC past opcode + ext word");
        }

        // ================================================================
        // PTEST 030 — via instruction execution (not just MmuTranslator directly)
        // ================================================================

        [Test]
        public void PTEST_030_ViaInstruction()
        {
            // PTESTR SFC,(A0),#0. With nothing in the translation cache only the I bit is set (table 9-3 of
            // the MC68030 User's Manual), also with translation off.
            MC68KCpu cpu = Create030();
            cpu.State.A0 = 0x12345000;

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x8200); // level 0, bit 9 = read
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.MMUSR, Is.EqualTo(0x0400u), "I: no entry");
        }

        // ================================================================
        // 68040 PTEST — additional coverage
        // ================================================================

        [Test]
        public void PTESTW_040()
        {
            // PTESTW (A0): 0xF548
            MC68KCpu cpu = Create040();
            cpu.State.A0 = 0x12345000;
            _bus.WriteWord(cpu.State.PC, 0xF548); // PTESTW
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.MMUSR & 0x0001, Is.EqualTo(1u), "PTESTW R bit should be set");
        }

        [Test]
        public void PTEST040_RequiresSupervisor()
        {
            MC68KCpu cpu = Create040();
            cpu.State.SupervisorFlag = 0;
            cpu.State.A0 = 0x2000;
            _bus.WriteWord(cpu.State.PC, 0xF568); // PTESTR
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x5000u),
                "PTEST in user mode should trigger privilege violation");
        }

        // ================================================================
        // PFLUSH — Flush ATC (no-op in emulation, just verify no crash)
        // ================================================================

        [Test]
        public void PFLUSH_030_DoesNotCrash()
        {
            MC68KCpu cpu = Create030();
            cpu.State.A0 = 0x2000;
            // PFLUSH: extension with (modes & 0xe200) == 0x2000
            // ext = 0x2400 = PFLUSH all
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x2400);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(0x2000u));
        }

        [Test]
        public void PFLUSHA_040_DoesNotCrash()
        {
            MC68KCpu cpu = Create040();
            uint pcBefore = cpu.State.PC;
            _bus.WriteWord(pcBefore, 0xF518); // PFLUSHA

            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.PC, Is.EqualTo(pcBefore + 2));
        }

        // ================================================================
        // PTEST — Test address translation
        // ================================================================

        [Test]
        public void PTEST_040_SetsMMUSR()
        {
            MC68KCpu cpu = Create040();
            cpu.State.A0 = 0x12345000; // Address to test
            // PTESTR (A0): 0xF568
            _bus.WriteWord(cpu.State.PC, 0xF568);
            cpu.ExecuteOneSafe();

            // Stub sets R bit and physical = logical
            Assert.That(cpu.State.MMUSR & 0x0001, Is.EqualTo(1u), "R bit should be set (resident)");
        }

        // ================================================================
        // MMU instructions require supervisor mode
        // ================================================================

        [Test]
        public void PMOVE_RequiresSupervisor()
        {
            MC68KCpu cpu = Create030();
            cpu.State.SupervisorFlag = 0; // User mode
            cpu.State.A0 = 0x2000;
            _bus.WriteLong(0x2000, 0x80000000);

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4800);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x5000u),
                "PMOVE in user mode should trigger privilege violation");
        }

        [Test]
        public void PFLUSH040_RequiresSupervisor()
        {
            MC68KCpu cpu = Create040();
            cpu.State.SupervisorFlag = 0;
            _bus.WriteWord(cpu.State.PC, 0xF518);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x5000u),
                "PFLUSH in user mode should trigger privilege violation");
        }

        // ================================================================
        // MMU instructions on wrong CPU level
        // ================================================================

        [Test]
        public void MMU030_IllegalOn68020()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            cpu.Reset();
            cpu.State.A0 = 0x2000;
            _bus.WriteLong(0x2000, 0x80000000);

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF010);
            _bus.WriteWord(pc + 2, 0x4800);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x2100u),
                "68030 MMU instructions should trigger Line-F on 68020");
        }

        [Test]
        public void PFLUSH040_IllegalOn68030()
        {
            MC68KCpu cpu = Create030();
            _bus.WriteWord(cpu.State.PC, 0xF518); // 68040 PFLUSHA

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x2100u),
                "68040 PFLUSH should trigger Line-F on 68030");
        }

        // ================================================================
        // MMU Page Table Walker — Real Translation
        // ================================================================

        [Test]
        public void MMU_PageTableWalk_2Level_4K()
        {
            // Set up a simple 2-level page table with 4K pages
            // TC: enable, PS=12 (4K), IS=0, TIA=7, TIB=7, TIC=6
            // For simplicity use TIA=8, TIB=0, TIC=0 (1-level: 256 entries, 16M pages)
            // Actually let's do TIA=10, TIB=10, TIC=0 — 2 level with 12-bit pages
            // Simpler: just use 1 level: TIA=20, rest=0, PS=12

            MC68KCpu cpu = Create030();

            // Build a simple 1-level page table
            // TC: Enable, PS=12 (4K pages), IS=0, TIA=20, TIB=0, TIC=0
            // This means top 20 bits index into a 1M-entry table (too large)
            // Better: TIA=8, TIB=12, TIC=0 with PS=12
            // Top 8 bits → level A (256 entries), next 12 → level B (4096 entries), 12 bits offset

            // Even simpler: Use IS=24, TIA=4, TIB=0, TIC=0, PS=4 (16-byte pages)
            // This gives: top 4 bits as index (16 entries), 4-bit page offset
            // Skip top 24 bits (IS=24), use 4 bits for table A, no B/C, 4 bits offset (16-byte pages)
            // Wait, IS+TIA+TIB+TIC+PS must equal 32

            // Practical: IS=0, TIA=4, TIB=4, TIC=0, PS=24 (16M pages — silly but testable)
            // 0+4+4+0+24 = 32. OK.
            // Table A: top 4 bits of address → 16 entries
            // Table B: next 4 bits → 16 entries
            // Page offset: 24 bits

            // TC = 0x80000000 | (24 << 24) | (0 << 20) | (4 << 16) | (4 << 12)
            // But PS field is only 4 bits (log2 of page size). PS=24 doesn't fit!
            // PS max = 15 (32K pages). Let me use a standard config.

            // Standard 68030 config: IS=0, TIA=7, TIB=7, TIC=6, PS=12
            // Top 7 bits → root (128 entries), next 7 → pointer (128 entries),
            // next 6 → page (64 entries), 12 bits offset (4K page)

            // Set up TC
            // TC per MC68030 UM 9.5.2: PS@23-20, IS@19-16, TIA@15-12, TIB@11-8, TIC@7-4, TID@3-0
            // PS=12 (4K page), IS=0, TIA=7, TIB=7, TIC=6 → 7+7+6+12 = 32 bits
            uint tc = 0x80000000 | (12u << 20) | (0u << 16) | (7u << 12) | (7u << 8) | (6u << 4);
            cpu.State.TC = tc;
            cpu.State.MmuEnabled = 1;

            // Root table at 0x8000, with 4-byte descriptors (DT=10).
            // CRPLimit DT bits (1:0) select descriptor size at level A:
            //   10 = 4-byte descriptors, 11 = 8-byte. Must match the table layout.
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00008000;      // Root table at 0x8000

            // Logical address to translate: 0x00001000
            // With IS=0, TIA=7: index_A = (0x00001000 << 0) >> (32-7) = 0x00001000 >> 25 = 0
            // Table A entry at 0x8000 + 0*4 = 0x8000
            _bus.WriteLong(0x8000, 0x00009002); // Valid 4-byte table (DT=10), next table at 0x9000

            // TIB=7: index_B = (0x00001000 << 7) >> (32-7) = (0x00080000) >> 25 = 0
            // Table B entry at 0x9000 + 0*4 = 0x9000
            _bus.WriteLong(0x9000, 0x0000A002); // Valid 4-byte table (DT=10), next table at 0xA000

            // TIC=6: index_C = (0x00001000 << 14) >> (32-6) = (0x04000000) >> 26 = 1
            // Table C entry at 0xA000 + 1*4 = 0xA004
            _bus.WriteLong(0xA004, 0x00020001); // Page descriptor (DT=01), phys page base = 0x20000

            // Now do translation: logical 0x00001000 → physical 0x00020000 + offset
            // Offset = bottom 12 bits = 0x000
            // Expected physical = 0x00020000

            // Write test data at physical address
            _bus.WriteLong(0x20000, 0xDEADBEEF);

            // Read through the CPU — should go through MMU
            uint value = MemoryAccess.ReadLong(ref cpu.State, 0x00001000);
            Assert.That(value, Is.EqualTo(0xDEADBEEFu),
                "MMU should translate logical 0x1000 to physical 0x20000");
        }

        [Test]
        public void MMU_InvalidDescriptor_ThrowsBusError()
        {
            MC68KCpu cpu = Create030();
            _bus.WriteLong(0x00000008, 0x00004000); // Bus error vector

            // Enable MMU with simple config
            // TC per MC68030 UM 9.5.2: PS@23-20, IS@19-16, TIA@15-12, TIB@11-8, TIC@7-4, TID@3-0
            // PS=12 (4K page), IS=0, TIA=7, TIB=7, TIC=6 → 7+7+6+12 = 32 bits
            uint tc = 0x80000000 | (12u << 20) | (0u << 16) | (7u << 12) | (7u << 8) | (6u << 4);
            cpu.State.TC = tc;
            cpu.State.MmuEnabled = 1;
            // CRPLimit DT field (bits 1:0) selects table descriptor size:
            //   10 = 4-byte descriptors, 11 = 8-byte. The test tables use DT=10
            //   (4-byte) so CRPLimit DT must match.
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00008000;

            // Write INVALID descriptor (DT=00) at root table
            _bus.WriteLong(0x8000, 0x00000000); // Invalid

            // Translation should throw bus error
            Assert.Throws<Cpu68KTrapException>(() =>
            {
                MemoryAccess.ReadLong(ref cpu.State, 0x00001000);
            }, "Invalid page table descriptor should throw bus error");
        }

        [Test]
        public void MMU_TTR_Match_BypassesWalk()
        {
            MC68KCpu cpu = Create030();

            // Enable MMU
            cpu.State.TC = 0x80000000;
            cpu.State.MmuEnabled = 1;

            // TT0 takes 0xFF000000-0xFFFFFFFF: base FF, mask 00, E, reads and writes, every function code
            cpu.State.ITT0 = 0xFF008107;

            // Write test data at 0xFF001000 (physical = logical for TTR)
            _bus.WriteLong(0xFF001000, 0xCAFEBABE);

            // Should read directly without page table walk
            uint value = MemoryAccess.ReadLong(ref cpu.State, 0xFF001000);
            Assert.That(value, Is.EqualTo(0xCAFEBABEu),
                "TTR match should bypass page table walk (transparent translation)");
        }

        [Test]
        public void MMU_Disabled_IdentityMapping()
        {
            MC68KCpu cpu = Create030();
            cpu.State.MmuEnabled = 0; // Explicitly disabled

            _bus.WriteLong(0x1000, 0x12345678);
            uint value = MemoryAccess.ReadLong(ref cpu.State, 0x1000);
            Assert.That(value, Is.EqualTo(0x12345678u),
                "MMU disabled should give identity mapping");
        }

        [Test]
        public void MMU_PTEST_WithRealTranslation()
        {
            // The status register of a 68040 holds the physical page; the 68030's is in Mc68030MmuRulesTests.
            MC68KCpu cpu = Create040();

            // TC per MC68030 UM 9.5.2: PS@23-20, IS@19-16, TIA@15-12, TIB@11-8, TIC@7-4, TID@3-0
            // PS=12 (4K page), IS=0, TIA=7, TIB=7, TIC=6 → 7+7+6+12 = 32 bits
            uint tc = 0x80000000 | (12u << 20) | (0u << 16) | (7u << 12) | (7u << 8) | (6u << 4);
            cpu.State.TC = tc;
            cpu.State.MmuEnabled = 1;
            // CRPLimit DT field (bits 1:0) selects table descriptor size:
            //   10 = 4-byte descriptors, 11 = 8-byte. The test tables use DT=10
            //   (4-byte) so CRPLimit DT must match.
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00008000;

            // Set up page tables for address 0x00001000 → physical 0x00030000
            _bus.WriteLong(0x8000, 0x00009002);
            _bus.WriteLong(0x9000, 0x0000A002);
            _bus.WriteLong(0xA004, 0x00030001); // Page at 0x30000

            // PTEST should populate MMUSR with physical address and R bit
            MmuTranslator.TestAddress(ref cpu.State, 0x00001000, true);

            Assert.That(cpu.State.MMUSR & 0x0001, Is.EqualTo(1u), "R bit should be set");
            Assert.That(cpu.State.MMUSR & 0xFFFFF000, Is.EqualTo(0x00030000u),
                "Physical page frame should be 0x30000");
        }

        [Test]
        public void MMU_PTEST_InvalidPage_SetsBBit()
        {
            // The status register of a 68040 holds the physical page; the 68030's is in Mc68030MmuRulesTests.
            MC68KCpu cpu = Create040();

            // TC per MC68030 UM 9.5.2: PS@23-20, IS@19-16, TIA@15-12, TIB@11-8, TIC@7-4, TID@3-0
            // PS=12 (4K page), IS=0, TIA=7, TIB=7, TIC=6 → 7+7+6+12 = 32 bits
            uint tc = 0x80000000 | (12u << 20) | (0u << 16) | (7u << 12) | (7u << 8) | (6u << 4);
            cpu.State.TC = tc;
            cpu.State.MmuEnabled = 1;
            // CRPLimit DT field (bits 1:0) selects table descriptor size:
            //   10 = 4-byte descriptors, 11 = 8-byte. The test tables use DT=10
            //   (4-byte) so CRPLimit DT must match.
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00008000;

            _bus.WriteLong(0x8000, 0x00000000); // Invalid descriptor

            MmuTranslator.TestAddress(ref cpu.State, 0x00001000, true);

            Assert.That(cpu.State.MMUSR & 0x0800, Is.Not.EqualTo(0u), "B bit should be set for invalid page");
            Assert.That(cpu.State.MMUSR & 0x0001, Is.EqualTo(0u), "R bit should be clear");
        }

        [Test]
        public void MMU_InstructionFetch_Translated()
        {
            // Verify that instruction fetches (FetchWord) also go through MMU translation.
            // Set up MMU so logical 0x00001000 maps to physical 0x00020000.
            // Put a NOP at physical 0x20000, set PC to logical 0x1000, execute.
            MC68KCpu cpu = Create030();

            // TC per MC68030 UM 9.5.2: PS@23-20, IS@19-16, TIA@15-12, TIB@11-8, TIC@7-4, TID@3-0
            // PS=12 (4K page), IS=0, TIA=7, TIB=7, TIC=6 → 7+7+6+12 = 32 bits
            uint tc = 0x80000000 | (12u << 20) | (0u << 16) | (7u << 12) | (7u << 8) | (6u << 4);
            cpu.State.TC = tc;
            cpu.State.MmuEnabled = 1;
            // CRPLimit DT field (bits 1:0) selects table descriptor size:
            //   10 = 4-byte descriptors, 11 = 8-byte. The test tables use DT=10
            //   (4-byte) so CRPLimit DT must match.
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00008000;

            // Page tables: logical 0x1000 → physical 0x20000
            _bus.WriteLong(0x8000, 0x00009002); // Root → table at 0x9000
            _bus.WriteLong(0x9000, 0x0000A002); // Ptr → table at 0xA000
            _bus.WriteLong(0xA004, 0x00020001); // Page → phys base 0x20000

            // Also map logical 0x10000 (where SSP is) to itself for stack access
            // Root index for 0x10000: (0x10000 >> 25) = 0 → same root entry
            // Ptr index: (0x10000 << 7) >> 25 = 0 → same ptr entry
            // Page index: (0x10000 << 14) >> 26 = 4
            _bus.WriteLong(0xA010, 0x00010001); // Page → phys 0x10000 (identity for stack)

            // Write NOP at physical 0x20000
            _bus.WriteWord(0x20000, 0x4E71); // NOP

            // Set D0 to a known value to verify instruction executed
            cpu.State.D0 = 0x12345678;

            // Point PC to logical 0x1000 (which maps to physical 0x20000 via MMU)
            cpu.State.PC = 0x00001000;
            cpu.State.PPC = 0x00001000;
            cpu.ExecuteOneSafe();

            // If MMU translated the instruction fetch, NOP executed and PC advanced
            Assert.That(cpu.State.PC, Is.EqualTo(0x00001002u),
                "Instruction fetch must be MMU-translated: NOP at phys 0x20000 via logical 0x1000");
            Assert.That(cpu.State.D0, Is.EqualTo(0x12345678u),
                "NOP should not modify D0");
        }

        /// <summary>
        /// Two pages that follow each other in the program lie apart in memory. Amiga Unix lost the first bytes of a file
        /// this way: the end of a long word went to the page that comes next in memory.
        /// </summary>
        [TestCase(1u, false)]
        [TestCase(2u, false)]
        [TestCase(3u, false)]
        [TestCase(1u, true)]
        [TestCase(2u, true)]
        [TestCase(3u, true)]
        public void ALongOverThePageBorder_GoesToBothPages(uint bytesInFirst, bool isClocked)
        {
            MC68KCpu cpu = Create030();
            if (isClocked) cpu.AttachAccessClock(new WideMemoryClock());
            MapTwoPagesApart(cpu);
            uint first = 0x21000 - bytesInFirst;   // the end of the first page, in memory
            _bus.WriteLong(0x21000, 0xEEEEEEEE);   // follows it in memory, but is another page
            _bus.WriteLong(0x30000, 0xEEEEEEEE);
            for (uint i = 0; i < 4; i++) _bus.WriteMemory(i < bytesInFirst ? first + i : 0x30000 + i - bytesInFirst, (byte)(0x11 * (i + 1)));
            cpu.State.A0 = 0x2000 - bytesInFirst;

            RunNext(cpu, 0x2210);                    // MOVE.L (A0),D1
            Assert.That(cpu.State.D1, Is.EqualTo(0x11223344u), "read");

            cpu.State.D2 = 0xA1B2C3D4;
            RunNext(cpu, 0x2082);                    // MOVE.L D2,(A0)
            Assert.That(_bus.ReadMemory32(0x21000), Is.EqualTo(0xEEEEEEEEu), "the page next in memory is left alone");
            for (uint i = 0; i < 4; i++)
            {
                uint place = i < bytesInFirst ? first + i : 0x30000 + i - bytesInFirst;
                Assert.That(_bus.ReadMemory(place), Is.EqualTo((byte)(0xA1B2C3D4u >> (int)(24 - (8 * i)))), $"byte {i}");
            }
        }

        /// <summary>
        /// The same for a word at an odd address.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AWordOverThePageBorder_GoesToBothPages(bool isClocked)
        {
            MC68KCpu cpu = Create030();
            if (isClocked) cpu.AttachAccessClock(new WideMemoryClock());
            MapTwoPagesApart(cpu);
            _bus.WriteMemory(0x20FFF, 0x12);
            _bus.WriteMemory(0x21000, 0xEE);
            _bus.WriteMemory(0x30000, 0x34);
            cpu.State.A0 = 0x1FFF;

            RunNext(cpu, 0x3210);                    // MOVE.W (A0),D1
            Assert.That(cpu.State.D1 & 0xFFFF, Is.EqualTo(0x1234u), "read");

            cpu.State.D2 = 0xA1B2;
            RunNext(cpu, 0x3082);                    // MOVE.W D2,(A0)
            Assert.That(_bus.ReadMemory(0x20FFF), Is.EqualTo((byte)0xA1));
            Assert.That(_bus.ReadMemory(0x30000), Is.EqualTo((byte)0xB2));
            Assert.That(_bus.ReadMemory(0x21000), Is.EqualTo((byte)0xEE), "the page next in memory is left alone");
        }

        /// <summary>
        /// A long constant in the program, with one word in each page.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AConstantOverThePageBorder_IsReadFromBothPages(bool isClocked)
        {
            MC68KCpu cpu = Create030();
            if (isClocked) cpu.AttachAccessClock(new WideMemoryClock());
            MapTwoPagesApart(cpu);
            _bus.WriteWord(0x20FFC, 0x223C);       // MOVE.L #$12345678,D1
            _bus.WriteWord(0x20FFE, 0x1234);
            _bus.WriteWord(0x21000, 0xEEEE);
            _bus.WriteWord(0x30000, 0x5678);
            cpu.State.PC = 0x1FFC;
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.D1, Is.EqualTo(0x12345678u));
            Assert.That(cpu.State.PC, Is.EqualTo(0x2002u));
        }

        /// <summary>
        /// The second page is not there: the instruction runs again when the system has brought it in.
        /// </summary>
        [Test]
        public void ALongOverThePageBorder_WithoutTheSecondPage_IsABusErrorThere()
        {
            MC68KCpu cpu = Create030();
            MapTwoPagesApart(cpu);
            _bus.WriteLong(0xA008, 0);
            _bus.WriteLong(0x000008, 0x00006000);
            cpu.State.A0 = 0x1FFE;
            RunNext(cpu, 0x2210);                    // MOVE.L (A0),D1
            Assert.That(cpu.State.PC, Is.EqualTo(0x6000u), "bus error");
            Assert.That(_bus.ReadMemory32(cpu.State.SSP + 0x10), Is.EqualTo(0x2000u), "the address of the fault in the stack frame");
        }

        // Pages of 4 KB: 0x1000 is at 0x20000 and 0x2000 at 0x30000. The program, the vectors and the stack stay where they are.
        private void MapTwoPagesApart(MC68KCpu cpu)
        {
            cpu.State.TC = 0x80000000 | (12u << 20) | (7u << 12) | (7u << 8) | (6u << 4);
            cpu.State.MmuEnabled = 1;
            cpu.State.CRPLimit = 0x80000002;
            cpu.State.CRP = 0x00008000;
            _bus.WriteLong(0x8000, 0x00009002);
            _bus.WriteLong(0x9000, 0x0000A002);
            for (uint page = 0; page < 0x20; page++) _bus.WriteLong(0xA000 + (page * 4), (page << 12) | 1);
            _bus.WriteLong(0xA004, 0x00020001);
            _bus.WriteLong(0xA008, 0x00030001);
        }

        // Each instruction gets a long of its own: the CPU keeps the long it fetched last.
        private void RunNext(MC68KCpu cpu, ushort opcode)
        {
            _runAt += 4;
            _bus.WriteWord(_runAt, opcode);
            cpu.State.PC = _runAt;
            cpu.ExecuteOneSafe();
        }

        private sealed class WideMemoryClock : ICpuAccessClock
        {
            public int BeforeAccess(int clocks, uint address, bool isWrite) => 0;

            public void AfterInstruction(int clocks)
            {
            }

            public bool Is32BitsWide(uint address) => true;
        }

        // ================================================================
        // 68040 PTEST/PFLUSH still work
        // ================================================================

        [Test]
        public void PTEST040_IllegalOn68030()
        {
            MC68KCpu cpu = Create030();
            cpu.State.A0 = 0x2000;
            _bus.WriteWord(cpu.State.PC, 0xF568); // 68040 PTESTR

            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x2100u),
                "68040 PTEST should trigger Line-F on 68030");
        }
    }
}
