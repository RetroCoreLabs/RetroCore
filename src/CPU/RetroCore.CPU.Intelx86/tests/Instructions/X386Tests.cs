//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase B-1 (2026-05-18) — functional tests for the top-3 80386+
    /// secondary opcodes prioritised by the Phase A audit:
    /// MOVZX / MOVSX / SETcc / Jcc-near. Every CPU constructed here uses
    /// <see cref="CpuLevel.Intel80386"/> so the per-instance dispatch
    /// table populates Secondary[0x80..0x9F, 0xB6, 0xB7, 0xBE, 0xBF].
    /// </summary>
    /// <remarks>
    /// The CpuLevel filter is asserted separately in the per-CpuLevel
    /// dispatch tests — this fixture exercises only the happy path with
    /// a valid level. 80286 / 80186 / 8086 CPUs would resolve these
    /// Secondary slots to <c>OpInvalid</c>.
    /// </remarks>
    [TestFixture]
    public class X386Tests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── 0x0F 0xB6 — MOVZX r16, r/m8 ───────────────────────────────

        [Test]
        public void Movzx_0FB6_R16_R8_RegisterDirect_ZeroExtends()
        {
            // MOVZX AX, BL — bytes: 0F B6 C3
            //   reg=000 (AX), rm=011 (BL via the 8-bit alias map, but the
            //   port's Operand.ReadRm8 honours the 8-bit register set, so
            //   BL is the low byte of BX).
            // Initial BX = 0x12FF → BL = 0xFF.
            // Expected AX = 0x00FF (zero-extended; AH cleared).
            var (cpu, _) = MakeCpu386(0x0F, 0xB6, 0xC3);
            cpu.Registers.BX = 0x12FF;
            cpu.Registers.AX = 0xAAAA;   // poison AH to prove it's cleared
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x00FF), "MOVZX zero-extends BL into AX");
        }

        [Test]
        public void Movzx_0FB6_HighByteSource_RegistersDecodeCorrectly()
        {
            // MOVZX CX, AH — bytes: 0F B6 CC
            //   reg=001 (CX), rm=100 (AH).
            // Initial AX = 0x80xx → AH = 0x80.
            // Expected CX = 0x0080.
            var (cpu, _) = MakeCpu386(0x0F, 0xB6, 0xCC);
            cpu.Registers.AX = 0x8011;
            cpu.Registers.CX = 0xFFFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CX, Is.EqualTo(0x0080));
        }

        // ── 0x0F 0xBE — MOVSX r16, r/m8 ───────────────────────────────

        [Test]
        public void Movsx_0FBE_R16_R8_NegativeByte_SignExtends()
        {
            // MOVSX AX, BL — bytes: 0F BE C3
            // Initial BL = 0xFF (= -1 as signed byte).
            // Expected AX = 0xFFFF.
            var (cpu, _) = MakeCpu386(0x0F, 0xBE, 0xC3);
            cpu.Registers.BX = 0x12FF;
            cpu.Registers.AX = 0x0000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFFFF), "MOVSX sign-extends 0xFF to 0xFFFF");
        }

        [Test]
        public void Movsx_0FBE_R16_R8_PositiveByte_ZeroFillsUpper()
        {
            // MOVSX AX, BL — Initial BL = 0x7F (= +127, sign bit clear).
            // Expected AX = 0x007F.
            var (cpu, _) = MakeCpu386(0x0F, 0xBE, 0xC3);
            cpu.Registers.BX = 0x127F;
            cpu.Registers.AX = 0xAAAA;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x007F));
        }

        // ── 0x0F 0x9X — SETcc r/m8 ────────────────────────────────────

        [Test]
        public void Setcc_0F94_SETE_ZfSet_WritesOneByte()
        {
            // SETE BL — bytes: 0F 94 C3   (reg field ignored; rm=011 → BL)
            // ZF=1 → write 1.
            var (cpu, _) = MakeCpu386(0x0F, 0x94, 0xC3);
            cpu.Registers.BX = 0x12FE;
            cpu.Registers.ZF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1201), "SETE writes BL=1 when ZF=1");
        }

        [Test]
        public void Setcc_0F94_SETE_ZfClear_WritesZeroByte()
        {
            // SETE BL when ZF=0 → write 0.
            var (cpu, _) = MakeCpu386(0x0F, 0x94, 0xC3);
            cpu.Registers.BX = 0x12FE;
            cpu.Registers.ZF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1200), "SETE writes BL=0 when ZF=0");
        }

        [Test]
        public void Setcc_0F9F_SETG_TakesGreaterPath()
        {
            // SETG (signed greater) BL — bytes: 0F 9F C3
            // Condition: !ZF && SF == OF.  Set ZF=0, SF=0, OF=0 → take.
            var (cpu, _) = MakeCpu386(0x0F, 0x9F, 0xC3);
            cpu.Registers.BX = 0x12FE;
            cpu.Registers.ZF = false;
            cpu.Registers.SF = false;
            cpu.Registers.OF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1201));
        }

        [Test]
        public void Setcc_0F92_SETB_CfSet_WritesOne()
        {
            // SETB (= SETC = SETNAE) BL — bytes: 0F 92 C3
            var (cpu, _) = MakeCpu386(0x0F, 0x92, 0xC3);
            cpu.Registers.BX = 0x12FE;
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1201));
        }

        // ── 0x0F 0x8X — Jcc near rel16 ────────────────────────────────

        [Test]
        public void Jcc_0F84_JE_Taken_AdvancesIpByDisplacement()
        {
            // JE rel16 — bytes: 0F 84 0A 00   (rel16 = +10, so target = IP_after + 10)
            // After fetching the 4 instruction bytes, IP advances to 0x0004.
            // Take the branch → IP = 0x0004 + 0x000A = 0x000E.
            var (cpu, _) = MakeCpu386(0x0F, 0x84, 0x0A, 0x00);
            cpu.Registers.ZF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x000E));
        }

        [Test]
        public void Jcc_0F84_JE_NotTaken_IpAtNextInstruction()
        {
            // JE rel16 — ZF=0 means branch NOT taken; IP just past the instruction.
            var (cpu, _) = MakeCpu386(0x0F, 0x84, 0x0A, 0x00);
            cpu.Registers.ZF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0004));
        }

        [Test]
        public void Jcc_0F85_JNE_BackwardBranch_Wraps()
        {
            // JNE rel16 — bytes: 0F 85 F8 FF   (rel16 = -8, two's complement)
            // After fetch IP = 0x0004; take branch → IP = 0x0004 + (-8) = 0xFFFC (mod 64 KB).
            var (cpu, _) = MakeCpu386(0x0F, 0x85, 0xF8, 0xFF);
            cpu.Registers.ZF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0xFFFC));
        }

        [Test]
        public void Jcc_0F8C_JL_ConditionSfNeOf()
        {
            // JL rel16 — bytes: 0F 8C 04 00.   Condition: SF != OF.
            var (cpu, _) = MakeCpu386(0x0F, 0x8C, 0x04, 0x00);
            cpu.Registers.SF = true;
            cpu.Registers.OF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0008), "JL takes branch when SF != OF");
        }

        // ── Phase B-3 — BT family ──────────────────────────────────────

        [Test]
        public void Bt_0FA3_BitSet_PicksUpCF()
        {
            // BT BX, AX — bytes: 0F A3 C3   (ModR/M: reg=000=AX, rm=011=BX)
            // BX = 0x00FF, AX = 5 → test bit 5 of BX (which is set: 0x20).
            // CF expected = 1; BX unchanged.
            var (cpu, _) = MakeCpu386(0x0F, 0xA3, 0xC3);
            cpu.Registers.BX = 0x00FF;
            cpu.Registers.AX = 5;
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x00FF));
        }

        [Test]
        public void Bts_0FAB_SetsBit_AndCfHoldsOriginal()
        {
            // BTS BX, AX — set bit 8 in BX (which was 0).
            var (cpu, _) = MakeCpu386(0x0F, 0xAB, 0xC3);
            cpu.Registers.BX = 0x00FF;
            cpu.Registers.AX = 8;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.False, "CF picks up original bit (was 0)");
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x01FF), "BTS sets bit 8");
        }

        [Test]
        public void Btr_0FB3_ClearsBit()
        {
            // BTR BX, AX — clear bit 0 of BX (which was 1).
            var (cpu, _) = MakeCpu386(0x0F, 0xB3, 0xC3);
            cpu.Registers.BX = 0x00FF;
            cpu.Registers.AX = 0;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x00FE));
        }

        [Test]
        public void Btc_0FBB_TogglesBit()
        {
            // BTC BX, AX — toggle bit 7 (was 1 → becomes 0).
            var (cpu, _) = MakeCpu386(0x0F, 0xBB, 0xC3);
            cpu.Registers.BX = 0x00FF;
            cpu.Registers.AX = 7;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x007F));
        }

        // ── BT family, memory operand with the bit number in a register ──────
        //
        // Intel 80386 Programmer's Reference Manual (1986), BT / BTS / BTR / BTC: with a memory
        // destination the register bit number is a SIGNED offset into a bit string starting at
        // the operand. The word used is at EffectiveAddress + 2 * (BitOffset DIV 16) (16-bit
        // operand size) or the dword at EffectiveAddress + 4 * (BitOffset DIV 32) (32-bit), and
        // the bit is BitOffset MOD 16 / MOD 32 within it. The immediate form uses only the low
        // 4 / 5 bits.

        [Test]
        public void Bt_0FA3_Memory_BitNumberBeyondTheWord_TestsTheNextWord()
        {
            // BT [BX], AX — bytes: 0F A3 07 (mod=00 reg=000=AX rm=111=[BX]).
            // AX = 17 -> bit 1 of the word at [BX + 2]. DS = 0x2000, BX = 0x0100.
            var (cpu, bus) = MakeCpu386(0x0F, 0xA3, 0x07);
            cpu.Registers.BX = 0x0100;
            cpu.Registers.AX = 17;
            bus.Memory[0x20100] = 0x00;   // the addressed word: bit 1 clear
            bus.Memory[0x20101] = 0x00;
            bus.Memory[0x20102] = 0x02;   // the next word: bit 1 set
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True, "bit 17 of [BX] is bit 1 of [BX+2]");
        }

        [Test]
        public void Bts_0FAB_Memory_NegativeBitNumber_SetsABitBeforeTheOperand()
        {
            // BTS [BX], AX — bytes: 0F AB 07. AX = 0xFFFF (-1) -> bit 15 of the word at [BX - 2].
            var (cpu, bus) = MakeCpu386(0x0F, 0xAB, 0x07);
            cpu.Registers.BX = 0x0100;
            cpu.Registers.AX = 0xFFFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.False, "the bit was clear");
            Assert.That(bus.Memory[0x200FF], Is.EqualTo(0x80), "bit -1 is bit 15 of the word at [BX-2], the high byte at BX-1");
            Assert.That(bus.Memory[0x20101], Is.EqualTo(0x00), "the addressed word's bit 15 is untouched");
        }

        [Test]
        public void Btc_0FBB_Memory_32BitOperand_UsesTheDwordHoldingTheBit()
        {
            // BTC [BX], EAX — bytes: 66 0F BB 07. EAX = 70 -> dword at [BX + 8], bit 6.
            var (cpu, bus) = MakeCpu386(0x66, 0x0F, 0xBB, 0x07);
            cpu.Registers.BX = 0x0100;
            cpu.Registers.State.EAX = 70;
            bus.Memory[0x20108] = 0x40;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True, "bit 70 of [BX] is bit 6 of the dword at [BX+8], which was set");
            Assert.That(bus.Memory[0x20108], Is.EqualTo(0x00), "BTC complements it");
            Assert.That(bus.Memory[0x20100], Is.EqualTo(0x00), "the addressed dword is untouched");
        }

        [Test]
        public void Btr_0FB3_Memory_32BitAddress_ReachesTheWordAtTheBitOffset()
        {
            // BTR [EBX], SI — bytes: 67 0F B3 33 (mod=00 reg=110=SI rm=011=[EBX]).
            // SI = 0x7755 -> word at [EBX + 2 * 0x775] = [EBX + 0xEEA], bit 5.
            var (cpu, bus) = MakeCpu386(0x67, 0x0F, 0xB3, 0x33);
            cpu.Registers.State.EBX = 0x0100;
            cpu.Registers.SI = 0x7755;
            bus.Memory[0x20100 + 0xEEA] = 0x33;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True, "bit 5 of the word at [EBX+0xEEA] was set");
            Assert.That(bus.Memory[0x20100 + 0xEEA], Is.EqualTo(0x13), "BTR clears it");
        }

        [Test]
        public void Bt_0FBA_Memory_Immediate_UsesOnlyTheLowFourBits()
        {
            // BT word [BX], 17 — bytes: 0F BA 27 11 (mod=00 reg=100=BT rm=111=[BX]).
            // The immediate is taken modulo 16 even for memory: bit 1 of [BX] itself.
            var (cpu, bus) = MakeCpu386(0x0F, 0xBA, 0x27, 0x11);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0x02;
            bus.Memory[0x20102] = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True, "an immediate bit number does not reach the next word");
        }

        // ── 0xE0-0xE3 — LOOP, LOOPE, LOOPNE, JCXZ and the address size ─

        [Test]
        public void Loop_67E2_32BitAddress_CountsInEcx()
        {
            // 80386 PRM, LOOP: "IF AddressSize = 16 THEN CountReg is CX ELSE CountReg is ECX".
            // ECX = 00010001: ECX becomes 00010000, not zero, so the jump is taken. Counting in
            // CX alone would reach 0 and fall through.
            var (cpu, bus) = MakeCpu386(0x67, 0xE2, 0x10);
            cpu.Registers.State.ECX = 0x00010001u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0x00010000u), "ECX is the count");
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0013), "taken: 3 + 10h");
        }

        [Test]
        public void Loop_E2_16BitAddress_CountsInCxAndKeepsTheHighHalf()
        {
            var (cpu, bus) = MakeCpu386(0xE2, 0x10);
            cpu.Registers.State.ECX = 0x00010001u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0x00010000u), "CX counts, the high half stays");
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002), "CX reached 0: not taken");
        }

        [Test]
        public void Loope_67E1_32BitAddress_CountsInEcx()
        {
            var (cpu, bus) = MakeCpu386(0x67, 0xE1, 0x10);
            cpu.Registers.State.ECX = 0x00010001u;
            cpu.Registers.ZF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0x00010000u));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0013), "ECX not zero and ZF = 1: taken");
        }

        [Test]
        public void Loopne_67E0_32BitAddress_CountsInEcx()
        {
            var (cpu, bus) = MakeCpu386(0x67, 0xE0, 0x10);
            cpu.Registers.State.ECX = 0x00010001u;
            cpu.Registers.ZF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0x00010000u));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0013), "ECX not zero and ZF = 0: taken");
        }

        [Test]
        public void Jecxz_67E3_32BitAddress_TestsAllOfEcx()
        {
            // 80386 PRM, JCXZ/JECXZ: E3 with a 32-bit address size is JECXZ. ECX = 00010000 is
            // not zero, so there is no jump, although CX is 0.
            var (cpu, bus) = MakeCpu386(0x67, 0xE3, 0x10);
            cpu.Registers.State.ECX = 0x00010000u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0003), "ECX is not zero: not taken");
        }

        [Test]
        public void Jcxz_E3_16BitAddress_TestsCxOnly()
        {
            var (cpu, bus) = MakeCpu386(0xE3, 0x10);
            cpu.Registers.State.ECX = 0x00010000u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0012), "CX is 0: taken");
        }

        // ── 0xD7 — XLAT and the address size ──────────────────────────

        [Test]
        public void Xlat_D7_16BitAddress_WrapsAt64K()
        {
            // Intel 80386 PRM, XLAT: with a 16-bit address size the base is BX
            // and BX + AL wraps inside the segment. BX = FFFF, AL = 02 -> DS:0001.
            var (cpu, bus) = MakeCpu386(0xD7);
            cpu.Registers.State.EBX = 0x0001FFFFu;   // the high half must not count
            cpu.Registers.AX = 0x0002;
            bus.Memory[0x20001] = 0x5A;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX & 0xFF, Is.EqualTo(0x5A), "16-bit XLAT reads DS:(BX+AL) mod 64 KB");
        }

        [Test]
        public void Xlat_67D7_RealMode_TableBeyond64K_RaisesGeneralProtection()
        {
            // 67 D7: XLAT with a 32-bit address size in real mode. EBX + AL =
            // 10000h is past the 64 KB real-mode segment limit -> #GP (vector 13).
            var (cpu, bus) = MakeCpu386(0x67, 0xD7);
            bus.Memory[13 * 4 + 0] = 0x23; bus.Memory[13 * 4 + 1] = 0x01;   // IP = 0123
            bus.Memory[13 * 4 + 2] = 0x00; bus.Memory[13 * 4 + 3] = 0x50;   // CS = 5000
            cpu.Registers.State.EBX = 0x00010000u;
            cpu.Registers.AX = 0x0000;
            bus.Memory[0x20000] = 0x77;   // the 16-bit alias DS:0000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x5000), "#GP goes through vector 13");
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0123));
            Assert.That(cpu.Registers.AX & 0xFF, Is.EqualTo(0x00), "AL is not loaded when the read faults");
        }

        [Test]
        public void Group8_0FBA_4_BT_WithImm8()
        {
            // BT BX, 3 — bytes: 0F BA E3 03   (ModR/M: reg=100=BT, rm=011=BX)
            // BX = 0x0008 → bit 3 set.
            var (cpu, _) = MakeCpu386(0x0F, 0xBA, 0xE3, 0x03);
            cpu.Registers.BX = 0x0008;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x0008), "BT does not mutate r/m");
        }

        [Test]
        public void Group8_0FBA_5_BTS_WithImm8_SetsBit()
        {
            // BTS BX, 4 — bytes: 0F BA EB 04   (reg=101=BTS, rm=011=BX)
            var (cpu, _) = MakeCpu386(0x0F, 0xBA, 0xEB, 0x04);
            cpu.Registers.BX = 0x0000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CF, Is.False, "Original bit 4 was 0");
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x0010));
        }

        // ── Phase B-3 — BSF / BSR ──────────────────────────────────────

        [Test]
        public void Bsf_0FBC_NonZeroSource_FindsLowestBit()
        {
            // BSF AX, BX — bytes: 0F BC C3   (reg=000=AX, rm=011=BX)
            // BX = 0x0028 (bits 3 + 5) → lowest = 3.
            var (cpu, _) = MakeCpu386(0x0F, 0xBC, 0xC3);
            cpu.Registers.BX = 0x0028;
            cpu.Registers.AX = 0xAAAA;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.AX, Is.EqualTo(3));
        }

        [Test]
        public void Bsf_0FBC_ZeroSource_SetsZF_DestUnchanged()
        {
            var (cpu, _) = MakeCpu386(0x0F, 0xBC, 0xC3);
            cpu.Registers.BX = 0x0000;
            cpu.Registers.AX = 0xAAAA;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xAAAA), "Destination undefined per spec; we leave it");
        }

        [Test]
        public void Bsr_0FBD_NonZeroSource_FindsHighestBit()
        {
            // BSR AX, BX — BX = 0x4001 (bits 0 + 14) → highest = 14.
            var (cpu, _) = MakeCpu386(0x0F, 0xBD, 0xC3);
            cpu.Registers.BX = 0x4001;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.AX, Is.EqualTo(14));
        }

        // ── Phase B-3 — SHLD / SHRD ─────────────────────────────────────

        [Test]
        public void Shld_0FA4_Imm8_ShiftsLeft_FillsLowFromSrc()
        {
            // SHLD BX, AX, 4 — bytes: 0F A4 C3 04   (rm=011=BX, reg=000=AX, imm=4)
            // BX = 0x1234, AX = 0xABCD.
            // combined (BX:AX) = 0x1234_ABCD
            // combined << 4   = 0x234A_BCD0
            // new dest (top 16) = 0x234A.
            // CF = bit (16 - 4) = bit 12 of original BX = bit12 of 0x1234 = 1.
            var (cpu, _) = MakeCpu386(0x0F, 0xA4, 0xC3, 0x04);
            cpu.Registers.BX = 0x1234;
            cpu.Registers.AX = 0xABCD;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x234A));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void Shld_0FA5_Cl_UsesCxLowByte()
        {
            // SHLD BX, AX, CL — bytes: 0F A5 C3
            // CL = 4, BX = 0x1234, AX = 0xABCD. Same expected dest as imm 4 case.
            var (cpu, _) = MakeCpu386(0x0F, 0xA5, 0xC3);
            cpu.Registers.BX = 0x1234;
            cpu.Registers.AX = 0xABCD;
            cpu.Registers.CX = 0x0004;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x234A));
        }

        [Test]
        public void Shrd_0FAC_Imm8_ShiftsRight_FillsHighFromSrc()
        {
            // SHRD BX, AX, 4 — bytes: 0F AC C3 04
            // BX = 0x1234, AX = 0xABCD.
            // (AX:BX) >> 4 = ABCD1234 >> 4 → low 16 bits = D123.
            // CF = bit (n-1) = bit 3 of original BX = bit3 of 0x1234 = 0.
            var (cpu, _) = MakeCpu386(0x0F, 0xAC, 0xC3, 0x04);
            cpu.Registers.BX = 0x1234;
            cpu.Registers.AX = 0xABCD;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xD123));
            Assert.That(cpu.Registers.CF, Is.False);
        }

        // ── Phase B-4 — two-operand IMUL (0x0F 0xAF) ────────────────────

        [Test]
        public void Imul_0FAF_TwoOperand_FitsInDest_ClearsCfOf()
        {
            // IMUL AX, BX — bytes: 0F AF C3
            // BX = 7, AX = 6 → product = 42 = 0x002A, fits in 16 bits.
            var (cpu, _) = MakeCpu386(0x0F, 0xAF, 0xC3);
            cpu.Registers.AX = 6;
            cpu.Registers.BX = 7;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(42));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void Imul_0FAF_TwoOperand_Overflow_SetsCfOf()
        {
            // IMUL AX, BX — BX = 0x1000, AX = 0x1000 → product = 0x01000000.
            // Low 16 bits = 0x0000; full result doesn't fit in 16 bits.
            var (cpu, _) = MakeCpu386(0x0F, 0xAF, 0xC3);
            cpu.Registers.AX = 0x1000;
            cpu.Registers.BX = 0x1000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0000));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True);
        }

        [Test]
        public void Imul_0FAF_TwoOperand_SignedNegative_FitsClearsFlags()
        {
            // IMUL AX, BX — AX = -3 (0xFFFD), BX = 5.
            // Product = -15 = 0xFFF1 in 16-bit two's complement. Fits.
            var (cpu, _) = MakeCpu386(0x0F, 0xAF, 0xC3);
            cpu.Registers.AX = 0xFFFD;
            cpu.Registers.BX = 0x0005;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFFF1));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        // ── Phase B-5 — Group 7 (SGDT/SIDT/LGDT/LIDT/SMSW/LMSW) ────────
        //
        // Real-mode stub semantics: SGDT/SIDT write 6 zero bytes; LGDT/LIDT
        // read 6 bytes and discard (with a Logger.Log); SMSW returns 0xFFF0;
        // LMSW reads + discards. Phase C will replace these with real
        // GDTR/IDTR/CR0 storage when ProtectedModeSegmenter lands.

        [Test]
        public void Smsw_0F01_4_ReturnsRealModeImage()
        {
            // SMSW BX — bytes: 0F 01 E3   (ModR/M: mod=11 reg=100=SMSW rm=011=BX)
            var (cpu, _) = MakeCpu386(0x0F, 0x01, 0xE3);
            cpu.Registers.BX = 0x1234;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xFFF0),
                "SMSW returns the real-mode CR0 image (PE=0, low bits 4..15 set)");
        }

        /// <summary>
        /// On a 486, CR0 after reset is 60000010h and SMSW reads its low word, 0010h.
        /// </summary>
        /// <remarks>
        /// i486 Programmer's Reference Manual (1992), Figure 10-2 "Contents of the CR0 Register
        /// After Reset": CD = 1, NW = 1, ET = 1, every other bit 0; section on ET: "This bit is one
        /// to indicate support of Intel387 DX math coprocessor instructions". The 386 manual
        /// leaves bits 5 to 30 undefined, so the 386 keeps its reset image (test above). The AMI
        /// BIOS of 11/11/92 for the CS4031 board tells a 486 from a 386 by exactly this: SMSW AX,
        /// then AH zero means 486 (ROM offset 38EBh); with the 386 image it named the 486
        /// "80386DX" and reported no numeric processor.
        /// </remarks>
        [Test]
        public void Reset_486_Cr0IsTheManualValue_AndSmswReadsItsLowWord()
        {
            // SMSW BX — bytes: 0F 01 E3
            var (cpu, _) = MakeCpu486(0x0F, 0x01, 0xE3);
            Assert.That(cpu.Registers.State.CR0, Is.EqualTo(0x60000010u), "CR0 after reset on a 486");
            cpu.Registers.BX = 0x1234;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x0010), "SMSW gives the low word of CR0: ET set, PE clear");
        }

        [Test]
        public void Lmsw_0F01_6_ReadsAndDiscards()
        {
            // LMSW BX — bytes: 0F 01 F3   (mod=11 reg=110=LMSW rm=011=BX)
            // Stub: reads BX but doesn't update any CR0 state we model.
            // Test just verifies it doesn't trap and leaves BX intact.
            var (cpu, _) = MakeCpu386(0x0F, 0x01, 0xF3);
            cpu.Registers.BX = 0x0001;
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x0001));
            Assert.That(cpu.Registers.IP, Is.GreaterThan(ipBefore));
        }

        [Test]
        public void Sgdt_0F01_0_WritesSixZeroBytesToMemoryOperand()
        {
            // SGDT [BX] — bytes: 0F 01 07   (mod=00 reg=000=SGDT rm=111=[BX])
            // Default seg=DS, BX=0x100 → linear DS:0x100 = 0x20100 (DS=0x2000).
            // Stub writes 6 zeros to that address.
            var (cpu, bus) = MakeCpu386(0x0F, 0x01, 0x07);
            cpu.Registers.BX = 0x0100;
            // Pre-fill with non-zero pattern so we know the writes actually
            // landed.
            for (int i = 0; i < 6; i++) bus.Memory[0x20100 + i] = 0xAA;
            cpu.ExecuteOne();
            // Phase 0 (mode-handling fix): GDTR resets to base 0 / limit 0xFFFF
            // (Intel SDM Vol 3A Table 9-1; undefined in the 80386 PRM). The m48 image is limit (2 bytes, LE)
            // then base (4 bytes, LE on a 386): FF FF 00 00 00 00.
            byte[] expected = { 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00 };
            for (int i = 0; i < 6; i++)
            {
                Assert.That(bus.Memory[0x20100 + i], Is.EqualTo(expected[i]),
                    $"SGDT m48 byte {i} mismatch");
            }
        }

        [Test]
        public void Sidt_0F01_1_AlsoWritesZeros()
        {
            // SIDT [BX] — bytes: 0F 01 0F   (reg=001=SIDT rm=111=[BX])
            var (cpu, bus) = MakeCpu386(0x0F, 0x01, 0x0F);
            cpu.Registers.BX = 0x0200;
            for (int i = 0; i < 6; i++) bus.Memory[0x20200 + i] = 0xAA;
            cpu.ExecuteOne();
            // Phase 0 (mode-handling fix): IDTR resets to base 0 / limit 0x3FF.
            // m48 image = limit (LE) FF 03, then base (LE) 00 00 00 00.
            byte[] expected = { 0xFF, 0x03, 0x00, 0x00, 0x00, 0x00 };
            for (int i = 0; i < 6; i++)
            {
                Assert.That(bus.Memory[0x20200 + i], Is.EqualTo(expected[i]),
                    $"SIDT m48 byte {i} mismatch");
            }
        }

        [Test]
        public void Lgdt_0F01_2_ReadsMemoryWithoutCrashing()
        {
            // LGDT [BX] — bytes: 0F 01 17   (reg=010=LGDT rm=111=[BX])
            // Stub reads 6 bytes from memory and logs them, then continues.
            // We just verify the instruction doesn't trap and IP advances.
            var (cpu, bus) = MakeCpu386(0x0F, 0x01, 0x17);
            cpu.Registers.BX = 0x0300;
            // Plant a fake pseudo-descriptor at DS:0x300.
            bus.Memory[0x20300] = 0xFF; bus.Memory[0x20301] = 0x07;       // limit 0x07FF
            bus.Memory[0x20302] = 0x00; bus.Memory[0x20303] = 0x00;       // base low 16
            bus.Memory[0x20304] = 0x10; bus.Memory[0x20305] = 0x00;       // base high 16 = 0x0010
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.GreaterThan(ipBefore));
        }

        // ── Phase B-6 — 80486 XADD / CMPXCHG ───────────────────────────

        private static (Cpu8086 cpu, TestBus bus) MakeCpu486(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        [Test]
        public void Xadd_0FC0_Byte_RegisterDirect()
        {
            // XADD BL, AL — bytes: 0F C0 C3   (ModR/M: mod=11 reg=000=AL rm=011=BL)
            // AL = 7, BL = 5 → sum = 12. After: BL = 12, AL = 5 (original BL).
            var (cpu, _) = MakeCpu486(0x0F, 0xC0, 0xC3);
            cpu.Registers.AX = 0x0007;       // AL=7, AH=0
            cpu.Registers.BX = 0x0005;       // BL=5
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX & 0xFF, Is.EqualTo(12), "BL gets the sum");
            Assert.That(cpu.Registers.AX & 0xFF, Is.EqualTo(5), "AL gets the original BL");
        }

        [Test]
        public void Xadd_0FC1_Word_RegisterDirect_FlagsLikeAdd()
        {
            // XADD BX, AX — bytes: 0F C1 C3
            // AX = 0x0001, BX = 0xFFFF → sum = 0x10000, BX = 0x0000, AX = 0xFFFF,
            // CF=1 (carry out), ZF=1 (low 16 == 0).
            var (cpu, _) = MakeCpu486(0x0F, 0xC1, 0xC3);
            cpu.Registers.AX = 0x0001;
            cpu.Registers.BX = 0xFFFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x0000));
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFFFF));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void Cmpxchg_0FB0_Byte_EqualPath_WritesRegToRm_SetsZF()
        {
            // CMPXCHG BL, CL — bytes: 0F B0 CB   (reg=001=CL, rm=011=BL)
            // AL=5, BL=5  → equal: BL = CL, ZF=1.
            var (cpu, _) = MakeCpu486(0x0F, 0xB0, 0xCB);
            cpu.Registers.AX = 0x0005;       // AL=5
            cpu.Registers.BX = 0x0005;       // BL=5
            cpu.Registers.CX = 0x0099;       // CL=0x99
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX & 0xFF, Is.EqualTo(0x99), "Equal path: BL gets CL");
            Assert.That(cpu.Registers.AX & 0xFF, Is.EqualTo(5), "AL unchanged on equal path");
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void Cmpxchg_0FB0_Byte_NotEqualPath_LoadsRmIntoAccumulator()
        {
            // CMPXCHG BL, CL — AL=5, BL=7  → not equal: AL = BL, ZF=0.
            var (cpu, _) = MakeCpu486(0x0F, 0xB0, 0xCB);
            cpu.Registers.AX = 0x0005;
            cpu.Registers.BX = 0x0007;
            cpu.Registers.CX = 0x0099;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX & 0xFF, Is.EqualTo(7), "Not equal: AL gets original BL");
            Assert.That(cpu.Registers.BX & 0xFF, Is.EqualTo(7), "Not equal: BL unchanged");
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        [Test]
        public void Cmpxchg_0FB1_Word_EqualPath()
        {
            // CMPXCHG BX, CX — bytes: 0F B1 CB
            // AX=0x1234, BX=0x1234 → equal: BX = CX, ZF=1.
            var (cpu, _) = MakeCpu486(0x0F, 0xB1, 0xCB);
            cpu.Registers.AX = 0x1234;
            cpu.Registers.BX = 0x1234;
            cpu.Registers.CX = 0xBEEF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xBEEF));
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        // ── Phase B-7 — 80486 INVD / WBINVD / INVLPG ────────────────────

        [Test]
        public void Invd_0F08_NoOp_IpAdvances()
        {
            // INVD — bytes: 0F 08. Stub no-op; just verify IP advances.
            var (cpu, _) = MakeCpu486(0x0F, 0x08);
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 2));
        }

        [Test]
        public void Wbinvd_0F09_NoOp_IpAdvances()
        {
            // WBINVD — bytes: 0F 09.
            var (cpu, _) = MakeCpu486(0x0F, 0x09);
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 2));
        }

        [Test]
        public void Invlpg_0F01_7_NoOp_IpAdvances()
        {
            // INVLPG [BX] — bytes: 0F 01 3F   (mod=00 reg=111=INVLPG rm=111=[BX])
            var (cpu, _) = MakeCpu486(0x0F, 0x01, 0x3F);
            cpu.Registers.BX = 0x0400;
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 3));
        }

        // ── Phase B-8 — 80386 segment loads ─────────────────────────────

        [Test]
        public void Push_0FA0_Fs_PushesFsRegister()
        {
            // PUSH FS — bytes: 0F A0
            var (cpu, bus) = MakeCpu386(0x0F, 0xA0);
            cpu.Registers.FS = 0xBEEF;
            cpu.ExecuteOne();
            // After push: SP decremented by 2, [SS:newSP] = 0xBEEF.
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            ushort top = (ushort)(bus.Memory[0x300FE] | (bus.Memory[0x300FF] << 8));
            Assert.That(top, Is.EqualTo(0xBEEF));
        }

        [Test]
        public void Pop_0FA1_Fs_PopsIntoFs()
        {
            // POP FS — bytes: 0F A1
            var (cpu, bus) = MakeCpu386(0x0F, 0xA1);
            // Plant a word at top-of-stack [SS:SP].
            bus.Memory[0x30100] = 0xAD;
            bus.Memory[0x30101] = 0xDE;     // 0xDEAD
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.FS, Is.EqualTo(0xDEAD));
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x0102));
        }

        [Test]
        public void Push_0FA8_Gs_PushesGsRegister()
        {
            var (cpu, bus) = MakeCpu386(0x0F, 0xA8);
            cpu.Registers.GS = 0x1234;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SP, Is.EqualTo(0x00FE));
            ushort top = (ushort)(bus.Memory[0x300FE] | (bus.Memory[0x300FF] << 8));
            Assert.That(top, Is.EqualTo(0x1234));
        }

        [Test]
        public void Pop_0FA9_Gs_PopsIntoGs()
        {
            var (cpu, bus) = MakeCpu386(0x0F, 0xA9);
            bus.Memory[0x30100] = 0xCD;
            bus.Memory[0x30101] = 0xAB;     // 0xABCD
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.GS, Is.EqualTo(0xABCD));
        }

        [Test]
        public void Lfs_0FB4_LoadsRegAndFs()
        {
            // LFS BX, [SI] — bytes: 0F B4 1C   (reg=011=BX, mod=00 rm=100=[SI])
            // SI = 0x100; plant 4 bytes at DS:0x100 = 0x20100.
            var (cpu, bus) = MakeCpu386(0x0F, 0xB4, 0x1C);
            cpu.Registers.SI = 0x0100;
            bus.Memory[0x20100] = 0x34; bus.Memory[0x20101] = 0x12;   // offset = 0x1234
            bus.Memory[0x20102] = 0xEF; bus.Memory[0x20103] = 0xBE;   // segment = 0xBEEF
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.FS, Is.EqualTo(0xBEEF));
        }

        [Test]
        public void Lgs_0FB5_LoadsRegAndGs()
        {
            // LGS CX, [SI] — bytes: 0F B5 0C   (reg=001=CX, mod=00 rm=100=[SI])
            var (cpu, bus) = MakeCpu386(0x0F, 0xB5, 0x0C);
            cpu.Registers.SI = 0x0200;
            bus.Memory[0x20200] = 0xFE; bus.Memory[0x20201] = 0xCA;   // offset = 0xCAFE
            bus.Memory[0x20202] = 0x01; bus.Memory[0x20203] = 0x10;   // segment = 0x1001
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CX, Is.EqualTo(0xCAFE));
            Assert.That(cpu.Registers.GS, Is.EqualTo(0x1001));
        }

        [Test]
        public void Lss_0FB2_LoadsRegAndSs()
        {
            // LSS BX, [SI] — bytes: 0F B2 1C
            var (cpu, bus) = MakeCpu386(0x0F, 0xB2, 0x1C);
            cpu.Registers.SI = 0x0300;
            bus.Memory[0x20300] = 0x00; bus.Memory[0x20301] = 0x10;   // offset = 0x1000
            bus.Memory[0x20302] = 0x00; bus.Memory[0x20303] = 0x40;   // segment = 0x4000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1000));
            Assert.That(cpu.Registers.SS, Is.EqualTo(0x4000));
        }

        // ── Phase B-9 — 80386 MOV r, CR/DR/TR ───────────────────────────

        [Test]
        public void MovRegFromCr0_0F20_ReturnsRealModeCr0Image()
        {
            // MOV EAX, CR0 — bytes: 0F 20 C0   (ModR/M: mod=11 reg=000=CR0 rm=000=EAX)
            // Real-mode stub returns 0xFFF0 for CR0 (consistent with SMSW).
            var (cpu, _) = MakeCpu386(0x0F, 0x20, 0xC0);
            cpu.Registers.EAX = 0xDEADBEEF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xFFF0u));
        }

        /// <summary>
        /// MOV from and to a control, debug or test register always names a general register in the r/m
        /// field, whatever the mod field says, so no address byte or displacement follows.
        /// </summary>
        /// <remarks>
        /// i486 Programmer's Reference Manual 1990, page 26-214: "The two bits in the mod field are
        /// always 11". Intel's later Software Developer's Manual, Volume 2, MOV to and from control and
        /// debug registers, says what happens otherwise: "The 2 bits in the mod field are ignored."
        /// </remarks>
        /// <param name="opcode">Second opcode byte.</param>
        /// <param name="modRm">The ModR/M byte, with mod 00, 01 or 10.</param>
        /// <param name="addressSize">True for 32-bit addresses (prefix 67).</param>
        [TestCase(0x20, 0x16, false)]   // mov esi, cr2; as memory it is [disp16]
        [TestCase(0x20, 0x56, false)]   // as memory [bp+disp8]
        [TestCase(0x20, 0x96, false)]   // as memory [bp+disp16]
        [TestCase(0x20, 0x54, true)]    // mov esp, cr2; as memory a SIB byte and disp8
        [TestCase(0x21, 0x1E, false)]   // mov esi, dr3
        [TestCase(0x22, 0x16, false)]   // mov cr2, esi
        [TestCase(0x23, 0x1E, false)]   // mov dr3, esi
        [TestCase(0x24, 0x3E, false)]   // mov esi, tr7
        [TestCase(0x26, 0x3E, false)]   // mov tr7, esi
        public void MovSpecialRegister_IgnoresTheModField(int opcode, int modRm, bool addressSize)
        {
            byte[] code = addressSize
                ? new byte[] { 0x67, 0x0F, (byte)opcode, (byte)modRm, 0x11, 0x22, 0x33, 0x44 }
                : new byte[] { 0x0F, (byte)opcode, (byte)modRm, 0x11, 0x22, 0x33, 0x44 };
            var (cpu, _) = MakeCpu486(code);
            cpu.Registers.State.CR2 = 0x12345678;
            cpu.Registers.State.DR3 = 0x12345678;
            cpu.Registers.State.ESI = 0x9ABCDEF0;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo(addressSize ? 4 : 3), "length");
            if (opcode == 0x20 || opcode == 0x21)
            {
                Assert.That((modRm & 7) == 4 ? cpu.Registers.State.ESP : cpu.Registers.State.ESI, Is.EqualTo(0x12345678u));
            }
            if (opcode == 0x22) Assert.That(cpu.Registers.State.CR2, Is.EqualTo(0x9ABCDEF0u));
            if (opcode == 0x23) Assert.That(cpu.Registers.State.DR3, Is.EqualTo(0x9ABCDEF0u));
        }

        [Test]
        public void MovRegFromCr3_0F20_ReturnsZero()
        {
            // MOV EAX, CR3 — bytes: 0F 20 D8   (reg=011=CR3 rm=000=EAX)
            var (cpu, _) = MakeCpu386(0x0F, 0x20, 0xD8);
            cpu.Registers.EAX = 0xDEADBEEF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0u));
        }

        [Test]
        public void MovCrFromReg_0F22_LogsAndDiscards()
        {
            // MOV CR0, EAX — bytes: 0F 22 C0
            // Stub: log + discard. We verify IP advances and EAX unchanged.
            var (cpu, _) = MakeCpu386(0x0F, 0x22, 0xC0);
            cpu.Registers.EAX = 0xFFF0_0001;     // PE bit set (would enter protected mode on real silicon)
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 3));
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xFFF0_0001u), "Source register unchanged after CR write");
        }

        [Test]
        public void MovRegFromDr_0F21_ReturnsZero()
        {
            // MOV EAX, DR0 — bytes: 0F 21 C0
            var (cpu, _) = MakeCpu386(0x0F, 0x21, 0xC0);
            cpu.Registers.EAX = 0xCAFEBABE;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0u));
        }

        [Test]
        public void MovRegFromTr_0F24_486Only()
        {
            // MOV EAX, TR6 — bytes: 0F 24 F0   (reg=110=TR6 rm=000=EAX)
            // 80486-only opcode; on a 80386 CPU the Secondary[0x24] slot
            // would be OpInvalid. We test the happy path on 80486.
            var (cpu, _) = MakeCpu486(0x0F, 0x24, 0xF0);
            cpu.Registers.EAX = 0xDEADBEEF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0u));
        }

        // ── Phase B-10 — 80286 cleanup (LAR/LSL/CLTS/ARPL) ──────────────

        private static (Cpu8086 cpu, TestBus bus) MakeCpu286(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        [Test]
        public void Lar_0F02_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; LAR is not recognized in Real Address Mode" (286prm.txt line 11916).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x02, 0xC3);   // LAR AX,BX
            cpu.Registers.BX = 0x0008;
            cpu.Registers.AX = 0xAAAA;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "LAR");
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xAAAA), "Destination unchanged");
        }

        [Test]
        public void Lsl_0F03_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; LSL is not recognized in Real Address Mode" (286prm.txt line 12296).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var (cpu, bus) = MakeCpu286(0x0F, 0x03, 0xC3);   // LSL AX,BX
            cpu.Registers.BX = 0x0008;
            cpu.Registers.AX = 0xBEEF;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "LSL");
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xBEEF), "Destination unchanged");
        }

        [Test]
        public void Clts_0F06_NoOp_IpAdvances()
        {
            // CLTS — bytes: 0F 06. Stub no-op.
            var (cpu, _) = MakeCpu286(0x0F, 0x06);
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 2));
        }

        [Test]
        public void Arpl_63_RealMode_RaisesInvalidOpcode()
        {
            // ARPL BX, AX — bytes: 63 C3   (mod=11 reg=000=AX rm=011=BX).
            // In real mode ARPL is not recognized: interrupt 6 (80386 PRM, ARPL,
            // 386INTEL.PT2 lines 3103-3106; the 80286 manual says the same). Until
            // 2026-11-09 this test expected it to run and clear ZF.
            var (cpu, bus) = MakeCpu286(0x63, 0xC3);
            // INT 6 vector -> 0700:0040.
            bus.Memory[6 * 4 + 0] = 0x40;
            bus.Memory[6 * 4 + 1] = 0x00;
            bus.Memory[6 * 4 + 2] = 0x00;
            bus.Memory[6 * 4 + 3] = 0x07;
            cpu.Registers.BX = 0x1234;
            cpu.Registers.AX = 0x5678;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x0700), "interrupt 6 taken");
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0040), "interrupt 6 taken");
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1234), "BX not touched");
            // The pushed IP names the ARPL itself (a fault).
            uint top = 0x30000u + cpu.Registers.SP;
            int pushedIp = bus.Memory[top] | (bus.Memory[top + 1] << 8);
            Assert.That(pushedIp, Is.EqualTo(0x0000), "the saved IP is the ARPL");
        }

        // ── Phase B-11 — ICEBP + LOADALL exotica ────────────────────────

        [Test]
        public void Icebp_F1_NoOp_IpAdvances()
        {
            // ICEBP — bytes: F1 (one-byte INT 1 alias on 80386+).
            var (cpu, _) = MakeCpu386(0xF1);
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 1));
        }

        [Test]
        public void Loadall286_0F05_OnlyWiredOn286_NoOp()
        {
            // LOADALL286 — bytes: 0F 05. 80286-only opcode.
            var (cpu, _) = MakeCpu286(0x0F, 0x05);
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 2));
        }

        [Test]
        public void Loadall386_0F07_OnlyWiredOn386Plus_NoOp()
        {
            // LOADALL386 — bytes: 0F 07. 80386+ opcode.
            var (cpu, _) = MakeCpu386(0x0F, 0x07);
            ushort ipBefore = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore + 2));
        }

        [Test]
        public void Loadall286_OpcodeNotWiredOn386_RaisesUd()
        {
            // 0x0F 0x05 is LOADALL286 — a 80286-only opcode. Intel reclaimed
            // the slot on the 80386 (LOADALL386 moved to 0F 07), so 0F 05 is
            // an UNDEFINED opcode on a 386. Our DispatchTable wires
            // Secondary[0x05] only when level == Intel80286, so on a 386 it
            // falls through to OpInvalid.
            //
            // On any 80186+ part an undefined opcode is a #UD FAULT (INT 6),
            // NOT a silent no-op: OpInvalid restores IP to the faulting
            // instruction's start and vectors through IVT[6]. (This is the
            // behaviour the AT BIOS POST "PROCESSOR EXCEPTION INTERRUPTS"
            // step relies on.) Seed IVT[6] with a known handler and assert
            // the CPU dispatches there.
            var (cpu, bus) = MakeCpu386(0x0F, 0x05);

            // IVT entry 6 lives at physical 6*4 = 0x18: IP low word at 0x18,
            // CS high word at 0x1A (little-endian).
            const ushort HandlerIp = 0x1234;
            const ushort HandlerCs = 0x9000;
            bus.Memory[0x18] = HandlerIp & 0xFF;
            bus.Memory[0x19] = (HandlerIp >> 8) & 0xFF;
            bus.Memory[0x1A] = HandlerCs & 0xFF;
            bus.Memory[0x1B] = (HandlerCs >> 8) & 0xFF;

            ushort spBefore = cpu.Registers.SP;
            cpu.ExecuteOne();

            // Vectored to the #UD handler...
            Assert.That(cpu.Registers.CS, Is.EqualTo(HandlerCs),
                "0F 05 on a 386 must vector #UD (INT 6) — CS loaded from IVT[6]");
            Assert.That(cpu.Registers.IP, Is.EqualTo(HandlerIp),
                "0F 05 on a 386 must vector #UD (INT 6) — IP loaded from IVT[6]");
            // ...and the real-mode INT frame (FLAGS, CS, IP) was pushed: SP-=6.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(spBefore - 6)),
                "#UD must push the FLAGS/CS/IP frame (3 words)");
        }
    }
}
