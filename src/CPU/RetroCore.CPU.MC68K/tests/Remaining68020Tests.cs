// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for remaining 68020 instructions: TRAPcc, CAS, CHK2/CMP2, PACK, UNPK.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class Remaining68020Tests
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
            _bus.WriteLong(0x00001C, 0x00003000); // TRAPV vector (vector 7)
            _bus.WriteLong(0x000018, 0x00004000); // CHK vector (vector 6)

            _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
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

        // ================================================================
        // TRAPcc — Trap on Condition
        // No operand: 0101cccc11111100 (mask 0xF0FF, match 0x50FC)
        // Word operand: 0101cccc11111010 (mask 0xF0FF, match 0x50FA)
        // Long operand: 0101cccc11111011 (mask 0xF0FF, match 0x50FB)
        // Condition true → trap vector 7
        // ================================================================

        [Test]
        public void TRAPcc_ConditionFalse_NoTrap()
        {
            // TRAPNE (cc=6, NE) with Z=1 → condition false, no trap
            _cpu.State.NotZFlag = 0; // Z=1
            uint pcBefore = _cpu.State.PC;
            Execute(0x56FC); // TRAPne, no operand (cc=6=NE, 0101 0110 1111 1100)

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2),
                "TRAPcc with false condition should just advance PC");
        }

        [Test]
        public void TRAPcc_ConditionTrue_Traps()
        {
            // TRAPNE (cc=6, NE) with Z=0 → condition true, trap
            _cpu.State.NotZFlag = 1; // Z=0
            Execute(0x56FC); // TRAPne, no operand

            Assert.That(_cpu.State.PC, Is.EqualTo(0x3000u),
                "TRAPcc with true condition should vector to TRAPV handler");
        }

        [Test]
        public void TRAPcc_WordOperand_SkipsOnFalse()
        {
            // TRAPNE.W with Z=1 → false, skip word operand
            _cpu.State.NotZFlag = 0;
            uint pcBefore = _cpu.State.PC;
            Execute(0x56FA, 0x1234); // TRAPne.W #$1234

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4),
                "TRAPcc.W with false condition should skip 4 bytes (opcode + word)");
        }

        [Test]
        public void TRAPcc_LongOperand_SkipsOnFalse()
        {
            _cpu.State.NotZFlag = 0;
            uint pcBefore = _cpu.State.PC;
            Execute(0x56FB, 0x1234, 0x5678); // TRAPne.L #$12345678

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 6),
                "TRAPcc.L with false condition should skip 6 bytes (opcode + long)");
        }

        [Test]
        public void TRAPT_AlwaysTraps()
        {
            // TRAPT = TRAPcc with cc=0 (True) → always traps
            Execute(0x50FC); // TRAPT, no operand (cc=0)

            Assert.That(_cpu.State.PC, Is.EqualTo(0x3000u), "TRAPT should always trap");
        }

        [Test]
        public void TRAPF_NeverTraps()
        {
            // TRAPF = TRAPcc with cc=1 (False) → never traps
            uint pcBefore = _cpu.State.PC;
            Execute(0x51FC); // TRAPF, no operand (cc=1)

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2), "TRAPF should never trap");
        }

        // ================================================================
        // CAS — Compare and Swap
        // Byte: mask 0xFFC0, match 0x0AC0
        // Word: mask 0xFFC0, match 0x0CC0
        // Long: mask 0xFFC0, match 0x0EC0
        // Extension word: bits 2:0 = Dc (compare reg), bits 8:6 = Du (update reg)
        // ================================================================

        [Test]
        public void CAS_Word_Equal_Swaps()
        {
            // CAS.W D0,D1,(A0)
            // D0 (compare) = 0x1234, mem[(A0)] = 0x1234 → equal → write D1 to mem
            _cpu.State.D0 = 0x1234;
            _cpu.State.D1 = 0xABCD;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0x1234);

            // CAS.W D0,D1,(A0): opcode = 0x0CD0 (word, EA=(A0)), ext = (1<<6)|0 = 0x0040
            Execute(0x0CD0, 0x0040); // Dc=D0, Du=D1

            ushort memVal = _bus.ReadMemory16(0x2000);
            Assert.That(memVal, Is.EqualTo((ushort)0xABCD), "Memory should be updated with D1 on match");
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag should be set (compare equal)");
        }

        [Test]
        public void CAS_Word_NotEqual_LoadsCompare()
        {
            // CAS.W D0,D1,(A0)
            // D0 (compare) = 0x1234, mem[(A0)] = 0x5678 → not equal → D0 ← mem
            _cpu.State.D0 = 0x1234;
            _cpu.State.D1 = 0xABCD;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0x5678);

            Execute(0x0CD0, 0x0040);

            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x5678u),
                "D0 (compare reg) should be loaded with memory value on mismatch");
            ushort memVal = _bus.ReadMemory16(0x2000);
            Assert.That(memVal, Is.EqualTo((ushort)0x5678), "Memory should be unchanged on mismatch");
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x00), "Z flag should be clear (compare not equal)");
        }

        [Test]
        public void CAS_Long_Equal_Swaps()
        {
            _cpu.State.D0 = 0xDEADBEEF;
            _cpu.State.D1 = 0x12345678;
            _cpu.State.A0 = 0x2000;
            _bus.WriteLong(0x2000, 0xDEADBEEF);

            // CAS.L D0,D1,(A0): opcode = 0x0ED0, ext = 0x0040
            Execute(0x0ED0, 0x0040);

            uint memVal = _bus.ReadMemory32(0x2000);
            Assert.That(memVal, Is.EqualTo(0x12345678u), "Memory should be updated on match");
        }

        // ================================================================
        // CHK2 / CMP2 — Check Register Against Bounds
        // Byte: mask 0xFFC0, match 0x00C0
        // Word: mask 0xFFC0, match 0x02C0
        // Long: mask 0xFFC0, match 0x04C0
        // Extension word: bits 15:12 = register (0-7=Dn, 8-15=An), bit 11 = CHK2 flag
        // ================================================================

        [Test]
        public void CHK2_InBounds_NoCFlag()
        {
            // CHK2.W (A0),D0 — D0 within [lower, upper]
            _cpu.State.D0 = 50;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 10);  // Lower bound
            _bus.WriteWord(0x2002, 100); // Upper bound

            // CHK2.W (A0),D0: opcode = 0x02D0 (word, EA=(A0))
            // ext = (0 << 12) | 0x0800 = 0x0800 (D0, CHK2 bit set)
            Execute(0x02D0, 0x0800);

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C should be clear when value is in bounds");
        }

        [Test]
        public void CHK2_OutOfBounds_Traps()
        {
            // CHK2.W (A0),D0 — D0 outside [lower, upper] with CHK2 bit → trap
            _cpu.State.D0 = 200;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 10);  // Lower bound
            _bus.WriteWord(0x2002, 100); // Upper bound

            Execute(0x02D0, 0x0800);

            Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u),
                "CHK2 with out-of-bounds value should trap to CHK vector");
        }

        [Test]
        public void CMP2_OutOfBounds_SetsCFlag_NoTrap()
        {
            // CMP2.W (A0),D0 — same as CHK2 but bit 11 = 0 → no trap, just set flags
            _cpu.State.D0 = 200;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 10);
            _bus.WriteWord(0x2002, 100);

            // ext = (0 << 12) | 0x0000 = 0x0000 (D0, CMP2 — no CHK2 bit)
            Execute(0x02D0, 0x0000);

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x01), "C should be set when value is out of bounds");
            // Should NOT have trapped
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x4000u), "CMP2 should not trap");
        }

        [Test]
        public void CHK2_WrappingRange_InBounds_NearLower()
        {
            // Wrapping range: lower=0xFFF6 (-10), upper=0x0005 (+5)
            // In-bounds: 0xFFFB (-5) is >= 0xFFF6, so in [lower, MAX] segment
            _cpu.State.D0 = 0xFFFB; // -5
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0xFFF6); // lower = -10 unsigned
            _bus.WriteWord(0x2002, 0x0005); // upper = +5

            Execute(0x02D0, 0x0800); // CHK2.W (A0),D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C clear: -5 is in [0xFFF6, MAX] segment");
        }

        [Test]
        public void CHK2_WrappingRange_InBounds_NearUpper()
        {
            // In-bounds: 0x0003 (+3) is <= 0x0005, so in [0, upper] segment
            _cpu.State.D0 = 0x0003;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0xFFF6);
            _bus.WriteWord(0x2002, 0x0005);

            Execute(0x02D0, 0x0800);

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C clear: +3 is in [0, 0x0005] segment");
        }

        [Test]
        public void CHK2_WrappingRange_InBounds_Zero()
        {
            _cpu.State.D0 = 0x0000;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0xFFF6);
            _bus.WriteWord(0x2002, 0x0005);

            Execute(0x02D0, 0x0800);

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C clear: 0 is in [0, 0x0005] segment");
        }

        [Test]
        public void CHK2_WrappingRange_OutOfBounds_BelowLower()
        {
            // Out-of-bounds: 0xFFEC (-20) is < 0xFFF6 AND > 0x0005 → out of both segments
            _cpu.State.D0 = 0xFFEC; // -20
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0xFFF6);
            _bus.WriteWord(0x2002, 0x0005);

            Execute(0x02D0, 0x0000); // CMP2 (no trap, just flags)

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x01), "C set: -20 is out of wrapping range");
        }

        [Test]
        public void CHK2_WrappingRange_OutOfBounds_AboveUpper()
        {
            // Out-of-bounds: 0x000A (+10) is > 0x0005 AND < 0xFFF6 → out of both segments
            _cpu.State.D0 = 0x000A; // +10
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 0xFFF6);
            _bus.WriteWord(0x2002, 0x0005);

            Execute(0x02D0, 0x0000);

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0x01), "C set: +10 is out of wrapping range");
        }

        [Test]
        public void CHK2_EqualToLower_ZSet()
        {
            _cpu.State.D0 = 10;
            _cpu.State.A0 = 0x2000;
            _bus.WriteWord(0x2000, 10);
            _bus.WriteWord(0x2002, 100);

            Execute(0x02D0, 0x0800);

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z should be set when value equals a bound");
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C should be clear (value is in bounds)");
        }

        // ================================================================
        // PACK — Pack BCD (register-to-register form)
        // Encoding: 1000 xxx 10100 0yyy (mask 0xF1F8, match 0x8140)
        //   xxx = Dx (destination), yyy = Dy (source)
        // Extension word: 16-bit adjustment
        // ================================================================

        [Test]
        public void PACK_RegisterToRegister()
        {
            // PACK D1,D0,#0
            // D1 (source) = 0x00003039 → pack: upper nibble from (0x30), lower from (0x39)
            // Result: 0x39 packed → (3 << 4) | 9 = 0x39... wait
            // PACK: src = Dy + adj, result = ((src >> 4) & 0xF0) | (src & 0x0F)
            _cpu.State.D1 = 0x00000302; // Source (will pack digits from low word)
            _cpu.State.D0 = 0xFFFF0000; // Destination (upper bits preserved)

            // PACK D1,D0,#0: opcode bits: 1000 (Dx=0) 10100 0 (Dy=1) = 0x8141
            // Adjustment = 0
            Execute(0x8141, 0x0000);

            // src = 0x0302 + 0 = 0x0302
            // result = ((0x0302 >> 4) & 0xF0) | (0x0302 & 0x0F) = (0x030 & 0xF0) | (0x02) = 0x30 | 0x02 = 0x32
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x32u),
                "PACK should pack nibbles: 0x0302 → 0x32");
            Assert.That(_cpu.State.D0 & 0xFFFFFF00, Is.EqualTo(0xFFFF0000u),
                "Upper bytes should be preserved");
        }

        [Test]
        public void PACK_WithAdjustment()
        {
            _cpu.State.D1 = 0x00000302;
            _cpu.State.D0 = 0x00000000;

            Execute(0x8141, 0x0030); // adj = 0x30

            // src = 0x0302 + 0x30 = 0x0332
            // result = ((0x0332 >> 4) & 0xF0) | (0x0332 & 0x0F) = 0x30 | 0x02 = 0x32
            // Wait: (0x0332 >> 4) = 0x0033, & 0xF0 = 0x30. (0x0332 & 0x0F) = 0x02. → 0x32
            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x32u));
        }

        // ================================================================
        // UNPK — Unpack BCD (register-to-register form)
        // Encoding: 1000 xxx 11000 0yyy (mask 0xF1F8, match 0x8180)
        //   xxx = Dx (destination), yyy = Dy (source)
        // Extension word: 16-bit adjustment
        // ================================================================

        [Test]
        public void UNPK_RegisterToRegister()
        {
            // UNPK D1,D0,#0
            // D1 (source byte) = 0x39 → unpack: ((0x39 << 4) & 0x0F00) | (0x39 & 0x0F) = 0x0309
            _cpu.State.D1 = 0x00000039;
            _cpu.State.D0 = 0xFFFF0000;

            // UNPK D1,D0,#0: 1000 (Dx=0) 11000 0 (Dy=1) = 0x8181
            Execute(0x8181, 0x0000);

            // src = 0x39
            // unpacked = ((0x39 << 4) & 0x0F00) | (0x39 & 0x0F) = (0x390 & 0x0F00) | 0x09 = 0x0300 | 0x09 = 0x0309
            // + adj(0) = 0x0309
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0309u),
                "UNPK should unpack byte: 0x39 → 0x0309");
            Assert.That(_cpu.State.D0 & 0xFFFF0000, Is.EqualTo(0xFFFF0000u),
                "Upper word should be preserved");
        }

        [Test]
        public void UNPK_WithAdjustment()
        {
            _cpu.State.D1 = 0x00000039;
            _cpu.State.D0 = 0x00000000;

            Execute(0x8181, 0x0030); // adj = 0x30

            // unpacked = 0x0309 + 0x0030 = 0x0339
            Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0339u));
        }

        // ================================================================
        // CAS2 — Compare and Swap Two
        // Word: 0x0CFC, Long: 0x0EFC
        // Two extension words encode register fields
        // ================================================================

        [Test]
        public void CAS2_Long_BothEqual_Swaps()
        {
            // Set up two memory locations
            _bus.WriteLong(0x2000, 0xAAAAAAAA); // dest1
            _bus.WriteLong(0x3000, 0xBBBBBBBB); // dest2

            // Rn1=A0 (points to 0x2000), Rn2=A1 (points to 0x3000)
            _cpu.State.A0 = 0x2000;
            _cpu.State.A1 = 0x3000;

            // Dc1=D0 (compare1), Dc2=D1 (compare2)
            _cpu.State.D0 = 0xAAAAAAAA; // matches dest1
            _cpu.State.D1 = 0xBBBBBBBB; // matches dest2

            // Du1=D2 (update1), Du2=D3 (update2)
            _cpu.State.D2 = 0x11111111;
            _cpu.State.D3 = 0x22222222;

            // CAS2.L Dc1:Dc2,Du1:Du2,(Rn1):(Rn2)
            // ext high word: Rn1=A0(8) in bits 15:12, Du1=D2(2) in bits 8:6, Dc1=D0(0) in bits 2:0
            //   = (8 << 12) | (2 << 6) | 0 = 0x8080
            // ext low word: Rn2=A1(9) in bits 15:12, Du2=D3(3) in bits 8:6, Dc2=D1(1) in bits 2:0
            //   = (9 << 12) | (3 << 6) | 1 = 0x90C1
            Execute(0x0EFC, 0x8080, 0x90C1);

            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x11111111u), "dest1 should be updated with Du1");
            Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0x22222222u), "dest2 should be updated with Du2");
        }

        [Test]
        public void CAS2_Long_FirstNotEqual_LoadsBoth()
        {
            _bus.WriteLong(0x2000, 0xAAAAAAAA);
            _bus.WriteLong(0x3000, 0xBBBBBBBB);
            _cpu.State.A0 = 0x2000;
            _cpu.State.A1 = 0x3000;
            _cpu.State.D0 = 0x99999999; // doesn't match dest1
            _cpu.State.D1 = 0xBBBBBBBB;
            _cpu.State.D2 = 0x11111111;
            _cpu.State.D3 = 0x22222222;

            Execute(0x0EFC, 0x8080, 0x90C1);

            // Memory unchanged
            Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xAAAAAAAAu), "dest1 should be unchanged");
            Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0xBBBBBBBBu), "dest2 should be unchanged");
            // Compare registers loaded with memory values
            Assert.That(_cpu.State.D0, Is.EqualTo(0xAAAAAAAAu), "Dc1 should be loaded with dest1");
            Assert.That(_cpu.State.D1, Is.EqualTo(0xBBBBBBBBu), "Dc2 should be loaded with dest2");
        }

        // ================================================================
        // CALLM / RTM — Module Call/Return (stubbed)
        // ================================================================

        [Test]
        public void CALLM_DoesNotCrash()
        {
            // CALLM #0,(A0) — just verify it doesn't crash
            _cpu.State.A0 = 0x2000;
            uint pcBefore = _cpu.State.PC;
            // opcode = 0x06D0 (CALLM with EA=(A0), mode 010 reg 000)
            Execute(0x06D0, 0x0000); // arg count = 0

            // Should advance PC past opcode + extension word
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4));
        }

        [Test]
        public void RTM_DoesNotCrash()
        {
            uint pcBefore = _cpu.State.PC;
            // RTM D0 = 0x06C0
            Execute(0x06C0);

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
        }

        // ================================================================
        // All illegal on 68000
        // ================================================================

        [Test]
        public void TRAPcc_IsIllegalOn68000()
        {
            MockSystemBus bus68k = new MockSystemBus();
            bus68k.WriteLong(0x000000, 0x00010000);
            bus68k.WriteLong(0x000004, 0x00001000);
            bus68k.WriteLong(0x000010, 0x00002000);

            MC68KCpu cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
            cpu68k.Reset();
            bus68k.WriteWord(cpu68k.State.PC, 0x50FC); // TRAPT
            cpu68k.ExecuteOneSafe();

            Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u));
        }
    }
}
