//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Single-step tests for the DD-prefix (IX) and FD-prefix (IY) opcode
    /// families. Both are implemented by the same handlers parameterized on
    /// <c>isIY</c>, so we cover IX in depth and then sanity-check that the
    /// equivalent FD opcode targets IY.
    /// </summary>
    [TestFixture]
    public class CpuZ80InstructionTests_DDFD : CpuZ80TestFixture
    {
        // ─── LD IX,nn / LD IY,nn ───────────────────────────────────────────

        [Test]
        public void DD_LD_IX_nn_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0xDD, 0x21, 0x34, 0x12); // LD IX,0x1234
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(14));
        }

        [Test]
        public void FD_LD_IY_nn_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0xFD, 0x21, 0x78, 0x56); // LD IY,0x5678
            Assert.That(cpu.Registers.IY, Is.EqualTo((ushort)0x5678));
            Assert.That(cycles, Is.EqualTo(14));
        }

        // ─── LD (nn),IX / LD IX,(nn) ───────────────────────────────────────

        [Test]
        public void DD_LD_ann_IX_StoresToMemory()
        {
            cpu.Registers.IX = 0xBEEF;
            int cycles = LoadAndExecute(0xDD, 0x22, 0x00, 0x40); // LD (0x4000),IX
            Assert.That(bus.Memory[0x4000], Is.EqualTo((byte)0xEF));
            Assert.That(bus.Memory[0x4001], Is.EqualTo((byte)0xBE));
            Assert.That(cycles, Is.EqualTo(20));
        }

        [Test]
        public void DD_LD_IX_ann_LoadsFromMemory()
        {
            bus.Memory[0x4000] = 0xCD;
            bus.Memory[0x4001] = 0xAB;
            int cycles = LoadAndExecute(0xDD, 0x2A, 0x00, 0x40); // LD IX,(0x4000)
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0xABCD));
            Assert.That(cycles, Is.EqualTo(20));
        }

        // ─── INC/DEC IX ────────────────────────────────────────────────────

        [Test]
        public void DD_INC_IX_Increments_NoFlagChange()
        {
            cpu.Registers.IX = 0x1234;
            cpu.Registers.F = Z80Flags.C | Z80Flags.Z;
            int cycles = LoadAndExecute(0xDD, 0x23);
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0x1235));
            Assert.That(cpu.Registers.F, Is.EqualTo(Z80Flags.C | Z80Flags.Z), "16-bit INC IX doesn't touch flags.");
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void DD_DEC_IX_Decrements_WrapsPastZero()
        {
            cpu.Registers.IX = 0x0000;
            LoadAndExecute(0xDD, 0x2B);
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0xFFFF));
        }

        // ─── PUSH IX / POP IX ──────────────────────────────────────────────

        [Test]
        public void DD_PUSH_POP_IX_RoundTrip()
        {
            cpu.Registers.IX = 0xCAFE;
            cpu.Registers.SP = 0xFF00;
            LoadAndExecute(0xDD, 0xE5);                        // PUSH IX
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFEFE));
            Assert.That(bus.Memory[0xFEFE], Is.EqualTo((byte)0xFE));
            Assert.That(bus.Memory[0xFEFF], Is.EqualTo((byte)0xCA));

            cpu.Registers.IX = 0x0000;
            int cycles = LoadAndExecute(0xDD, 0xE1);           // POP IX
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0xCAFE));
            Assert.That(cycles, Is.EqualTo(14));
        }

        // ─── ADD IX,rp ─────────────────────────────────────────────────────

        [Test]
        public void DD_ADD_IX_BC_SumsAndSetsCarryOn16BitOverflow()
        {
            cpu.Registers.IX = 0xFFFF;
            cpu.Registers.BC = 0x0001;
            int cycles = LoadAndExecute(0xDD, 0x09);
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0x0000));
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(cycles, Is.EqualTo(15));
        }

        [Test]
        public void DD_ADD_IX_IX_DoublesItself()
        {
            cpu.Registers.IX = 0x1000;
            LoadAndExecute(0xDD, 0x29);
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0x2000));
        }

        // ─── LD r,(IX+d) / LD (IX+d),r ─────────────────────────────────────

        [Test]
        public void DD_LD_A_IXplusD_ReadsThroughIndex()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4005] = 0x42;
            int cycles = LoadAndExecute(0xDD, 0x7E, 0x05); // LD A,(IX+5)
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(cycles, Is.EqualTo(19));
        }

        [Test]
        public void DD_LD_A_IXminusD_HandlesNegativeDisplacement()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x3FFB] = 0x99;
            LoadAndExecute(0xDD, 0x7E, 0xFB); // LD A,(IX-5) — d = 0xFB = -5
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x99));
        }

        [Test]
        public void DD_LD_IXplusD_B_WritesThroughIndex()
        {
            cpu.Registers.IX = 0x4000;
            cpu.Registers.B = 0x77;
            int cycles = LoadAndExecute(0xDD, 0x70, 0x03); // LD (IX+3),B
            Assert.That(bus.Memory[0x4003], Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(19));
        }

        [Test]
        public void DD_LD_IXplusD_n_WritesImmediate()
        {
            cpu.Registers.IX = 0x4000;
            int cycles = LoadAndExecute(0xDD, 0x36, 0x02, 0xAA); // LD (IX+2),0xAA
            Assert.That(bus.Memory[0x4002], Is.EqualTo((byte)0xAA));
            Assert.That(cycles, Is.EqualTo(19));
        }

        // ─── ALU with (IX+d) ───────────────────────────────────────────────

        [Test]
        public void DD_ADD_A_IXplusD_AddsMemoryValue()
        {
            cpu.Registers.A = 0x10;
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4001] = 0x20;
            int cycles = LoadAndExecute(0xDD, 0x86, 0x01); // ADD A,(IX+1)
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x30));
            Assert.That(cycles, Is.EqualTo(19));
        }

        [Test]
        public void DD_CP_IXplusD_ComparesWithoutModifying()
        {
            cpu.Registers.A = 0x42;
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4000] = 0x42;
            LoadAndExecute(0xDD, 0xBE, 0x00); // CP (IX+0)
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42), "CP preserves A.");
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.N), Is.True);
        }

        // ─── INC/DEC (IX+d) ────────────────────────────────────────────────

        [Test]
        public void DD_INC_IXplusD_IncrementsMemory()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4001] = 0x0F;
            int cycles = LoadAndExecute(0xDD, 0x34, 0x01); // INC (IX+1)
            Assert.That(bus.Memory[0x4001], Is.EqualTo((byte)0x10));
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.H), Is.True, "0x0F + 1 half-carry.");
            Assert.That(cycles, Is.EqualTo(23));
        }

        // ─── JP (IX) ───────────────────────────────────────────────────────

        [Test]
        public void DD_JP_IX_JumpsToIX()
        {
            cpu.Registers.IX = 0x8000;
            int cycles = LoadAndExecute(0xDD, 0xE9);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(cycles, Is.EqualTo(8));
        }

        // ─── LD SP,IX ──────────────────────────────────────────────────────

        [Test]
        public void DD_LD_SP_IX_CopiesIX_IntoSP()
        {
            cpu.Registers.IX = 0xC000;
            LoadAndExecute(0xDD, 0xF9);
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xC000));
        }

        // ─── EX (SP),IX ────────────────────────────────────────────────────

        [Test]
        public void DD_EX_SP_IX_SwapsTopOfStack()
        {
            cpu.Registers.IX = 0x1234;
            cpu.Registers.SP = 0xFF00;
            bus.Memory[0xFF00] = 0x78;
            bus.Memory[0xFF01] = 0x56;
            int cycles = LoadAndExecute(0xDD, 0xE3);
            Assert.That(cpu.Registers.IX, Is.EqualTo((ushort)0x5678));
            Assert.That(bus.Memory[0xFF00], Is.EqualTo((byte)0x34));
            Assert.That(bus.Memory[0xFF01], Is.EqualTo((byte)0x12));
            Assert.That(cycles, Is.EqualTo(23));
        }

        // ─── FD (IY) smoke test — one opcode per category ─────────────────

        [Test]
        public void FD_LD_A_IYplusD_ReadsThroughIY()
        {
            cpu.Registers.IY = 0x5000;
            bus.Memory[0x5007] = 0xAA;
            LoadAndExecute(0xFD, 0x7E, 0x07);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void FD_PUSH_IY_PushesIY()
        {
            cpu.Registers.IY = 0xBEEF;
            cpu.Registers.SP = 0xFF00;
            LoadAndExecute(0xFD, 0xE5);
            Assert.That(bus.Memory[0xFEFE], Is.EqualTo((byte)0xEF));
            Assert.That(bus.Memory[0xFEFF], Is.EqualTo((byte)0xBE));
        }

        [Test]
        public void FD_JP_IY_JumpsToIY()
        {
            cpu.Registers.IY = 0x9000;
            LoadAndExecute(0xFD, 0xE9);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x9000));
        }

        // ─── Prefix fallback: DD + unknown opcode runs as root instruction with +4 T-states ─

        [Test]
        public void DD_Fallback_TreatsUnknownPrefixAsNoop_ThenExecutesRoot()
        {
            // DD 00 → DD is ignored (prefix cost 4 cycles), 00 = NOP (4 cycles).
            int cycles = LoadAndExecute(0xDD, 0x00);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0002));
            Assert.That(cycles, Is.EqualTo(8), "4 for prefix + 4 for NOP.");
        }
    }
}
