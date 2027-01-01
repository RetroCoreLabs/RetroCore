// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68060-specific features:
    /// - New instructions (HALT, PULSE, LPSTOP, PLPAR, PLPAW)
    /// - Removed integer instructions (MOVEP, CAS2, CHK2/CMP2) → vector 61
    /// - FPU instructions the chip does not have (transcendentals, FMOVECR): vector 11
    /// - PCR control register via MOVEC
    /// - CAAR removed on 68060
    /// - Is060 feature flag
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class Instruction68060Tests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        // Exception vector offsets
        private const uint VEC_ILLEGAL = 0x10;         // vector 4 * 4
        private const uint VEC_PRIV_VIOL = 0x20;       // vector 8 * 4
        private const uint VEC_LINEF = 0x2C;           // vector 11 * 4
        private const uint VEC_FPU_UNIMPL = 0xDC;      // vector 55 * 4
        private const uint VEC_UNIMPL_INT = 0xF4;      // vector 61 * 4
        private const uint HANDLER_ADDR = 0x00005000;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC

            // Set up exception vectors for testing
            _bus.WriteLong(VEC_ILLEGAL, HANDLER_ADDR);
            _bus.WriteLong(VEC_PRIV_VIOL, HANDLER_ADDR + 0x100);
            _bus.WriteLong(VEC_LINEF, HANDLER_ADDR + 0x200);
            _bus.WriteLong(VEC_FPU_UNIMPL, HANDLER_ADDR + 0x300);
            _bus.WriteLong(VEC_UNIMPL_INT, HANDLER_ADDR + 0x400);

            _cpu = new MC68KCpu(_bus, CpuLevel.M68060);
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

        private int Execute(ushort opcode, ushort ext1, ushort ext2)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            _bus.WriteWord(pc + 4, ext2);
            return _cpu.ExecuteOneSafe();
        }

        private static ushort MovecExt(int regNum, int crCode)
        {
            return (ushort)((regNum << 12) | crCode);
        }

        // ================================================================
        // Feature Flags
        // ================================================================

        [Test]
        public void Is060_SetCorrectly()
        {
            Assert.That(_cpu.State.Is060, Is.EqualTo(1), "Is060 should be set for M68060");
            Assert.That(_cpu.State.Is040Plus, Is.EqualTo(1), "Is040Plus should be set for M68060");
            Assert.That(_cpu.State.Is020Plus, Is.EqualTo(1), "Is020Plus should be set for M68060");
            Assert.That(_cpu.State.Is010Plus, Is.EqualTo(1), "Is010Plus should be set for M68060");
            Assert.That(_cpu.State.CpuLevel, Is.EqualTo(CpuLevel.M68060));
        }

        [Test]
        public void Is060_NotSetOn68040()
        {
            var cpu040 = new MC68KCpu(_bus, CpuLevel.M68040);
            Assert.That(cpu040.State.Is060, Is.EqualTo(0), "Is060 should NOT be set for M68040");
        }

        // ================================================================
        // HALT — Halt CPU (68060 only, privileged)
        // ================================================================

        [Test]
        public void HALT_SetsCpuHaltedFlag()
        {
            Execute(0x4AC8); // HALT
            Assert.That(_cpu.State.HaltedFlag, Is.Not.EqualTo(0), "HALT should set HaltedFlag");
        }

        [Test]
        public void HALT_RequiresSupervisor()
        {
            _cpu.State.SupervisorFlag = 0;
            Execute(0x4AC8); // HALT in user mode
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x100),
                "HALT in user mode should trigger privilege violation");
        }

        [Test]
        public void HALT_IsIllegalOn68040()
        {
            var bus040 = new MockSystemBus();
            bus040.WriteLong(0x000000, 0x00010000);
            bus040.WriteLong(0x000004, 0x00001000);
            bus040.WriteLong(VEC_ILLEGAL, HANDLER_ADDR);
            var cpu040 = new MC68KCpu(bus040, CpuLevel.M68040);
            cpu040.Reset();

            bus040.WriteWord(cpu040.State.PC, 0x4AC8);
            cpu040.ExecuteOneSafe();
            Assert.That(cpu040.State.PC, Is.EqualTo(HANDLER_ADDR),
                "HALT on 68040 should be illegal instruction");
        }

        // ================================================================
        // PULSE — No-op signal (68060 only)
        // ================================================================

        [Test]
        public void PULSE_AdvancesPC()
        {
            uint pcBefore = _cpu.State.PC;
            Execute(0x4ACC); // PULSE
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2), "PULSE should advance PC by 2");
        }

        [Test]
        public void PULSE_DoesNotAffectRegisters()
        {
            _cpu.State.D0 = 0x12345678;
            _cpu.State.A0 = 0xDEADBEEF;
            Execute(0x4ACC); // PULSE
            Assert.That(_cpu.State.D0, Is.EqualTo(0x12345678u));
            Assert.That(_cpu.State.A0, Is.EqualTo(0xDEADBEEFu));
        }

        // ================================================================
        // LPSTOP — Low-Power Stop (68060 only, privileged)
        // ================================================================

        [Test]
        public void LPSTOP_SetsStopFlag()
        {
            // LPSTOP: 0xF800, 0x01C0, then immediate SR
            // SR = 0x2700 (supervisor, IPL=7)
            Execute(0xF800, 0x01C0, 0x2700);
            Assert.That(_cpu.State.StopFlag, Is.Not.EqualTo(0), "LPSTOP should set StopFlag");
        }

        [Test]
        public void LPSTOP_LoadsSR()
        {
            Execute(0xF800, 0x01C0, 0x2000); // SR = 0x2000 (supervisor, IPL=0)
            Assert.That(_cpu.State.InterruptMask, Is.EqualTo(0), "LPSTOP should load SR: IPL=0");
            Assert.That(_cpu.State.SupervisorFlag, Is.Not.EqualTo(0), "LPSTOP should keep supervisor mode");
        }

        [Test]
        public void LPSTOP_RequiresSupervisor()
        {
            _cpu.State.SupervisorFlag = 0;
            Execute(0xF800, 0x01C0, 0x2700);
            // Should trigger privilege violation instead of stopping
            Assert.That(_cpu.State.StopFlag, Is.EqualTo(0), "LPSTOP in user mode should not stop");
        }

        [Test]
        public void LPSTOP_RejectsInvalidSecondWord()
        {
            // Second word must be 0x01C0; anything else is illegal
            Execute(0xF800, 0x0000, 0x2700);
            Assert.That(_cpu.State.StopFlag, Is.EqualTo(0),
                "LPSTOP with wrong second word should be illegal instruction");
        }

        // ================================================================
        // PLPAR / PLPAW — Physical Address Lookup (68060 only, privileged)
        // ================================================================

        [Test]
        public void PLPAR_DoesNotModifyRegister_WithoutMMU()
        {
            _cpu.State.A0 = 0x00123456;
            Execute(0xF5C8); // PLPAR A0
            // Without MMU emulation: identity mapping, register unchanged
            Assert.That(_cpu.State.A0, Is.EqualTo(0x00123456u));
        }

        [Test]
        public void PLPAW_DoesNotModifyRegister_WithoutMMU()
        {
            _cpu.State.A3 = 0x00ABCDEF;
            Execute((ushort)(0xF588 | 3)); // PLPAW A3
            Assert.That(_cpu.State.A3, Is.EqualTo(0x00ABCDEFu));
        }

        [Test]
        public void PLPAR_RequiresSupervisor()
        {
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.A0 = 0x00123456;
            Execute(0xF5C8);
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x100),
                "PLPAR in user mode should trigger privilege violation");
        }

        // ================================================================
        // PCR — Processor Configuration Register (MOVEC 0x808)
        // ================================================================

        [Test]
        public void MOVEC_WritePCR()
        {
            // MOVEC D0→PCR: opcode=0x4E7B, ext=(D0<<12)|0x808 = 0x0808
            // M68060 User's Manual, figure 3-5: EDEBUG is bit 7, DFP bit 1, ESS bit 0; bits 31 to 16 tell that it is a 68060.
            _cpu.State.D0 = 0x00000083;
            Execute(0x4E7B, MovecExt(0, 0x808));
            Assert.That(_cpu.State.PCR, Is.EqualTo(0x04300083u));
        }

        [Test]
        public void MOVEC_ReadPCR()
        {
            _cpu.State.PCR = 0x0000002A;
            // MOVEC PCR→D1: opcode=0x4E7A, ext=(D1<<12)|0x808 = 0x1808
            Execute(0x4E7A, MovecExt(1, 0x808));
            Assert.That(_cpu.State.D1, Is.EqualTo(0x0000002Au));
        }

        [Test]
        public void MOVEC_PCR_MasksNonWritableBits()
        {
            _cpu.State.D0 = 0xFFFFFFFF; // Try to set all bits
            Execute(0x4E7B, MovecExt(0, 0x808));
            // Only EDEBUG, DFP and ESS can be written; the identification and the revision are ignored.
            Assert.That(_cpu.State.PCR, Is.EqualTo(0x04300083u));
        }

        [Test]
        public void MOVEC_PCR_IsIllegalOn68040()
        {
            var bus040 = new MockSystemBus();
            bus040.WriteLong(0x000000, 0x00010000);
            bus040.WriteLong(0x000004, 0x00001000);
            bus040.WriteLong(VEC_ILLEGAL, HANDLER_ADDR);
            var cpu040 = new MC68KCpu(bus040, CpuLevel.M68040);
            cpu040.Reset();

            cpu040.State.D0 = 0;
            uint pc = cpu040.State.PC;
            bus040.WriteWord(pc, 0x4E7B);
            bus040.WriteWord(pc + 2, MovecExt(0, 0x808));
            cpu040.ExecuteOneSafe();

            Assert.That(cpu040.State.PC, Is.EqualTo(HANDLER_ADDR),
                "MOVEC PCR on 68040 should be illegal instruction");
        }

        // ================================================================
        // CAAR removed on 68060
        // ================================================================

        [Test]
        public void MOVEC_CAAR_IsIllegalOn68060()
        {
            _cpu.State.D0 = 0;
            Execute(0x4E7B, MovecExt(0, 0x802)); // MOVEC D0→CAAR
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR),
                "MOVEC CAAR on 68060 should be illegal (removed in 68040+)");
        }

        // ================================================================
        // Removed Integer Instructions → vector 61
        // ================================================================

        [Test]
        public void MOVEP_Word_MemToReg_ThrowsUnimplOn68060()
        {
            // MOVEP.W (d16,A0),D0: opcode = 0x0108, displacement follows
            _cpu.State.A0 = 0x2000;
            Execute(0x0108, 0x0000); // MOVEP.W (0,A0),D0

            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x400),
                "MOVEP on 68060 should trigger UnimplementedInteger exception (vector 61)");
        }

        [Test]
        public void MOVEP_Long_RegToMem_ThrowsUnimplOn68060()
        {
            // MOVEP.L D0,(d16,A0): opcode = 0x01C8
            _cpu.State.A0 = 0x2000;
            _cpu.State.D0 = 0x12345678;
            Execute(0x01C8, 0x0000);

            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x400),
                "MOVEP.L on 68060 should trigger vector 61");
        }

        [Test]
        public void MOVEP_StillWorksOn68040()
        {
            var bus040 = new MockSystemBus();
            bus040.WriteLong(0x000000, 0x00010000);
            bus040.WriteLong(0x000004, 0x00001000);
            var cpu040 = new MC68KCpu(bus040, CpuLevel.M68040);
            cpu040.Reset();
            cpu040.State.A0 = 0x2000;
            bus040.WriteMemory(0x2000, 0xAB);
            bus040.WriteMemory(0x2002, 0xCD);

            uint pc = cpu040.State.PC;
            bus040.WriteWord(pc, 0x0108);     // MOVEP.W (0,A0),D0
            bus040.WriteWord(pc + 2, 0x0000); // displacement = 0
            cpu040.ExecuteOneSafe();

            Assert.That(cpu040.State.D0 & 0xFFFF, Is.EqualTo(0xABCDu),
                "MOVEP should work normally on 68040");
        }

        [Test]
        public void CAS2_Word_ThrowsUnimplOn68060()
        {
            // CAS2.W: fixed opcode 0x0CFC
            Execute(0x0CFC, 0x0000); // CAS2.W (ext words follow)

            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x400),
                "CAS2.W on 68060 should trigger vector 61");
        }

        [Test]
        public void CAS2_Long_ThrowsUnimplOn68060()
        {
            // CAS2.L: fixed opcode 0x0EFC
            Execute(0x0EFC, 0x0000);

            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x400),
                "CAS2.L on 68060 should trigger vector 61");
        }

        [Test]
        public void CHK2_Byte_ThrowsUnimplOn68060()
        {
            // CHK2.B (A0): opcode=0x00D0, ext=0x0800 (D0, CHK2 mode)
            _cpu.State.A0 = 0x2000;
            _bus.WriteMemory(0x2000, 0x00); // lower
            _bus.WriteMemory(0x2001, 0xFF); // upper
            Execute(0x00D0, 0x0800);

            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x400),
                "CHK2.B on 68060 should trigger vector 61");
        }

        // ================================================================
        // Removed FPU Instructions: vector 11
        // ================================================================

        [Test]
        public void FSIN_ThrowsFpuUnimplOn68060()
        {
            // FPU general: opcode=0xF200 (mode 000, reg 000 for FP reg)
            // Extension word: type=0 (reg-to-reg), src=FP0, dst=FP0, opcode=0x0E (FSIN)
            // ext = 0b 0_000_0000_000_01110 = 0x000E
            Execute(0xF200, 0x000E);

            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200),
                "FSIN on 68060 should trigger the line F exception (vector 11)");
        }

        [Test]
        public void FCOS_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x001D); // FCOS FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200),
                "FCOS on 68060 should trigger vector 11");
        }

        [Test]
        public void FTAN_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x000F); // FTAN FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FSINH_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0002); // FSINH FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FCOSH_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0019); // FCOSH FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FATAN_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x000A); // FATAN FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FETOX_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0010); // FETOX FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FLOGN_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0014); // FLOGN FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FLOG10_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0015); // FLOG10 FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FLOG2_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0016); // FLOG2 FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FMOD_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0021); // FMOD FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FREM_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0025); // FREM FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FSCALE_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0026); // FSCALE FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FSINCOS_ThrowsFpuUnimplOn68060()
        {
            Execute(0xF200, 0x0030); // FSINCOS FP0,FP0:FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200));
        }

        [Test]
        public void FINT_RunsOn68060()
        {
            // FINT and FINTRZ are not in table 6-11 of the M68060 User's Manual: the chip runs them.
            _cpu.State.Fpu.FP0 = 2.25;
            uint pc = _cpu.State.PC;
            Execute(0xF200, 0x0001); // FINT FP0,FP0
            Assert.That(_cpu.State.PC, Is.EqualTo(pc + 4));
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(2.0));
        }

        [Test]
        public void FMOVECR_ThrowsFpuUnimplOn68060()
        {
            // FMOVECR #Pi,FP0: type=0, ext = 0x5C00 | 0x00 = 0x5C00
            Execute(0xF200, 0x5C00);
            Assert.That(_cpu.State.PC, Is.EqualTo(HANDLER_ADDR + 0x200),
                "FMOVECR on 68060 should trigger vector 11");
        }

        // ================================================================
        // FPU Instructions That REMAIN on 68060
        // ================================================================

        [Test]
        public void FADD_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 1.0;
            _cpu.State.Fpu.FP1 = 2.0;
            // FADD FP1,FP0: ext = src=FP1(001), dst=FP0(000), op=0x22 → 0x0422
            Execute(0xF200, 0x0422);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(3.0), "FADD should work on 68060");
        }

        [Test]
        public void FSUB_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 5.0;
            _cpu.State.Fpu.FP1 = 2.0;
            // FSUB FP1,FP0: ext = src=FP1(001), dst=FP0(000), op=0x28 → 0x0428
            Execute(0xF200, 0x0428);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(3.0), "FSUB should work on 68060");
        }

        [Test]
        public void FMUL_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 3.0;
            _cpu.State.Fpu.FP1 = 4.0;
            // FMUL FP1,FP0: ext = src=FP1(001), dst=FP0(000), op=0x23 → 0x0423
            Execute(0xF200, 0x0423);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(12.0), "FMUL should work on 68060");
        }

        [Test]
        public void FDIV_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 10.0;
            _cpu.State.Fpu.FP1 = 2.0;
            // FDIV FP1,FP0: op=0x20 → ext = 0x0420
            Execute(0xF200, 0x0420);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(5.0), "FDIV should work on 68060");
        }

        [Test]
        public void FSQRT_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 9.0;
            // FSQRT FP0,FP0: op=0x04 → ext = 0x0004
            Execute(0xF200, 0x0004);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(3.0), "FSQRT should work on 68060");
        }

        [Test]
        public void FABS_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = -42.0;
            Execute(0xF200, 0x0018); // FABS FP0,FP0
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(42.0), "FABS should work on 68060");
        }

        [Test]
        public void FNEG_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 42.0;
            Execute(0xF200, 0x001A); // FNEG FP0,FP0
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(-42.0), "FNEG should work on 68060");
        }

        [Test]
        public void FINTRZ_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 3.7;
            Execute(0xF200, 0x0003); // FINTRZ FP0,FP0
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(3.0), "FINTRZ should work on 68060 (only FINT removed)");
        }

        [Test]
        public void FCMP_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = 5.0;
            _cpu.State.Fpu.FP1 = 3.0;
            // FCMP FP1,FP0: op=0x38 → ext = 0x0438
            Execute(0xF200, 0x0438);
            // FP0 should be unchanged (FCMP doesn't store)
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(5.0), "FCMP should not modify destination");
        }

        [Test]
        public void FTST_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP0 = -1.0;
            Execute(0xF200, 0x003A); // FTST FP0
            Assert.That((_cpu.State.Fpu.FPSR & FpuState.FPCC_N), Is.Not.EqualTo(0u),
                "FTST of negative should set N flag");
        }

        [Test]
        public void FMOVE_StillWorksOn68060()
        {
            _cpu.State.Fpu.FP1 = 99.0;
            // FMOVE FP1,FP0: op=0x00 → ext = 0x0400
            Execute(0xF200, 0x0400);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(99.0), "FMOVE should work on 68060");
        }

        // ================================================================
        // 68040 instructions should still work on 68060
        // ================================================================

        [Test]
        public void MOVE16_StillWorksOn68060()
        {
            _bus.WriteLong(0x2000, 0x11111111);
            _bus.WriteLong(0x2004, 0x22222222);
            _bus.WriteLong(0x2008, 0x33333333);
            _bus.WriteLong(0x200C, 0x44444444);

            _cpu.State.A0 = 0x2000;
            _cpu.State.A1 = 0x3000;

            Execute(0xF620, 0x1000); // MOVE16 (A0)+,(A1)+

            Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0x11111111u));
            Assert.That(_bus.ReadMemory32(0x300C), Is.EqualTo(0x44444444u));
        }

        [Test]
        public void CINVA_StillWorksOn68060()
        {
            uint pcBefore = _cpu.State.PC;
            Execute(0xF4D8); // CINVA both caches
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
        }

        // ================================================================
        // FSAVE version byte for 68060
        // ================================================================

        [Test]
        public void FsaveVersionByte_Is0x60()
        {
            Assert.That(_cpu.State.Fpu.FsaveVersionByte, Is.EqualTo(0x60),
                "68060 FSAVE version byte should be 0x60");
        }

        [Test]
        public void FsaveIdleFrameSize_Is0x00()
        {
            Assert.That(_cpu.State.Fpu.FsaveIdleFrameSize, Is.EqualTo(0x00),
                "68060 FSAVE idle frame size should be 0x00 (4-byte frame)");
        }
    }
}
