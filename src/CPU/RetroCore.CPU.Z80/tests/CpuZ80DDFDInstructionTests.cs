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
    public class CpuZ80DDFDInstructionTests : CpuZ80TestFixture
    {
        private const ushort IndexValue = 0x91C6;
        private const ushort OtherIndexValue = 0x2B3D;
        private const ushort HlValue = 0x5E7A;

        // ─── LD IX,nn / LD IY,nn ───────────────────────────────────────────

        [Test]
        public void DD_LD_IX_nn_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0xDD, 0x21, 0x34, 0x12); // LD IX,0x1234
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(14));
        }

        [Test]
        public void FD_LD_IY_nn_LoadsImmediate()
        {
            int cycles = LoadAndExecute(0xFD, 0x21, 0x78, 0x56); // LD IY,0x5678
            Assert.That(Cpu.Registers.IY, Is.EqualTo((ushort)0x5678));
            Assert.That(cycles, Is.EqualTo(14));
        }

        // ─── LD (nn),IX / LD IX,(nn) ───────────────────────────────────────

        [Test]
        public void DD_LD_ann_IX_StoresToMemory()
        {
            Cpu.Registers.IX = 0xBEEF;
            int cycles = LoadAndExecute(0xDD, 0x22, 0x00, 0x40); // LD (0x4000),IX
            Assert.That(Bus.Memory[0x4000], Is.EqualTo((byte)0xEF));
            Assert.That(Bus.Memory[0x4001], Is.EqualTo((byte)0xBE));
            Assert.That(cycles, Is.EqualTo(20));
        }

        [Test]
        public void DD_LD_IX_ann_LoadsFromMemory()
        {
            Bus.Memory[0x4000] = 0xCD;
            Bus.Memory[0x4001] = 0xAB;
            int cycles = LoadAndExecute(0xDD, 0x2A, 0x00, 0x40); // LD IX,(0x4000)
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0xABCD));
            Assert.That(cycles, Is.EqualTo(20));
        }

        // ─── INC/DEC IX ────────────────────────────────────────────────────

        [Test]
        public void DD_INC_IX_Increments_NoFlagChange()
        {
            Cpu.Registers.IX = 0x1234;
            Cpu.Registers.F = Z80Flags.C | Z80Flags.Z;
            int cycles = LoadAndExecute(0xDD, 0x23);
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0x1235));
            Assert.That(Cpu.Registers.F, Is.EqualTo(Z80Flags.C | Z80Flags.Z), "16-bit INC IX doesn't touch flags.");
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void DD_DEC_IX_Decrements_WrapsPastZero()
        {
            Cpu.Registers.IX = 0x0000;
            LoadAndExecute(0xDD, 0x2B);
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0xFFFF));
        }

        // ─── PUSH IX / POP IX ──────────────────────────────────────────────

        [Test]
        public void DD_PUSH_POP_IX_RoundTrip()
        {
            Cpu.Registers.IX = 0xCAFE;
            Cpu.Registers.SP = 0xFF00;
            LoadAndExecute(0xDD, 0xE5);                        // PUSH IX
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xFEFE));
            Assert.That(Bus.Memory[0xFEFE], Is.EqualTo((byte)0xFE));
            Assert.That(Bus.Memory[0xFEFF], Is.EqualTo((byte)0xCA));

            Cpu.Registers.IX = 0x0000;
            int cycles = LoadAndExecute(0xDD, 0xE1);           // POP IX
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0xCAFE));
            Assert.That(cycles, Is.EqualTo(14));
        }

        // ─── ADD IX,rp ─────────────────────────────────────────────────────

        [Test]
        public void DD_ADD_IX_BC_SumsAndSetsCarryOn16BitOverflow()
        {
            Cpu.Registers.IX = 0xFFFF;
            Cpu.Registers.BC = 0x0001;
            int cycles = LoadAndExecute(0xDD, 0x09);
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0x0000));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(cycles, Is.EqualTo(15));
        }

        [Test]
        public void DD_ADD_IX_IX_DoublesItself()
        {
            Cpu.Registers.IX = 0x1000;
            LoadAndExecute(0xDD, 0x29);
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0x2000));
        }

        // ─── LD r,(IX+d) / LD (IX+d),r ─────────────────────────────────────

        [Test]
        public void DD_LD_A_IXplusD_ReadsThroughIndex()
        {
            Cpu.Registers.IX = 0x4000;
            Bus.Memory[0x4005] = 0x42;
            int cycles = LoadAndExecute(0xDD, 0x7E, 0x05); // LD A,(IX+5)
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(cycles, Is.EqualTo(19));
        }

        [Test]
        public void DD_LD_A_IXminusD_HandlesNegativeDisplacement()
        {
            Cpu.Registers.IX = 0x4000;
            Bus.Memory[0x3FFB] = 0x99;
            LoadAndExecute(0xDD, 0x7E, 0xFB); // LD A,(IX-5) — d = 0xFB = -5
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x99));
        }

        [Test]
        public void DD_LD_IXplusD_B_WritesThroughIndex()
        {
            Cpu.Registers.IX = 0x4000;
            Cpu.Registers.B = 0x77;
            int cycles = LoadAndExecute(0xDD, 0x70, 0x03); // LD (IX+3),B
            Assert.That(Bus.Memory[0x4003], Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(19));
        }

        [Test]
        public void DD_LD_IXplusD_n_WritesImmediate()
        {
            Cpu.Registers.IX = 0x4000;
            int cycles = LoadAndExecute(0xDD, 0x36, 0x02, 0xAA); // LD (IX+2),0xAA
            Assert.That(Bus.Memory[0x4002], Is.EqualTo((byte)0xAA));
            Assert.That(cycles, Is.EqualTo(19));
        }

        // ─── ALU with (IX+d) ───────────────────────────────────────────────

        [Test]
        public void DD_ADD_A_IXplusD_AddsMemoryValue()
        {
            Cpu.Registers.A = 0x10;
            Cpu.Registers.IX = 0x4000;
            Bus.Memory[0x4001] = 0x20;
            int cycles = LoadAndExecute(0xDD, 0x86, 0x01); // ADD A,(IX+1)
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x30));
            Assert.That(cycles, Is.EqualTo(19));
        }

        [Test]
        public void DD_CP_IXplusD_ComparesWithoutModifying()
        {
            Cpu.Registers.A = 0x42;
            Cpu.Registers.IX = 0x4000;
            Bus.Memory[0x4000] = 0x42;
            LoadAndExecute(0xDD, 0xBE, 0x00); // CP (IX+0)
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42), "CP preserves A.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.True);
        }

        // ─── INC/DEC (IX+d) ────────────────────────────────────────────────

        [Test]
        public void DD_INC_IXplusD_IncrementsMemory()
        {
            Cpu.Registers.IX = 0x4000;
            Bus.Memory[0x4001] = 0x0F;
            int cycles = LoadAndExecute(0xDD, 0x34, 0x01); // INC (IX+1)
            Assert.That(Bus.Memory[0x4001], Is.EqualTo((byte)0x10));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True, "0x0F + 1 half-carry.");
            Assert.That(cycles, Is.EqualTo(23));
        }

        // ─── JP (IX) ───────────────────────────────────────────────────────

        [Test]
        public void DD_JP_IX_JumpsToIX()
        {
            Cpu.Registers.IX = 0x8000;
            int cycles = LoadAndExecute(0xDD, 0xE9);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(cycles, Is.EqualTo(8));
        }

        // ─── LD SP,IX ──────────────────────────────────────────────────────

        [Test]
        public void DD_LD_SP_IX_CopiesIX_IntoSP()
        {
            Cpu.Registers.IX = 0xC000;
            LoadAndExecute(0xDD, 0xF9);
            Assert.That(Cpu.Registers.SP, Is.EqualTo((ushort)0xC000));
        }

        // ─── EX (SP),IX ────────────────────────────────────────────────────

        [Test]
        public void DD_EX_SP_IX_SwapsTopOfStack()
        {
            Cpu.Registers.IX = 0x1234;
            Cpu.Registers.SP = 0xFF00;
            Bus.Memory[0xFF00] = 0x78;
            Bus.Memory[0xFF01] = 0x56;
            int cycles = LoadAndExecute(0xDD, 0xE3);
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0x5678));
            Assert.That(Bus.Memory[0xFF00], Is.EqualTo((byte)0x34));
            Assert.That(Bus.Memory[0xFF01], Is.EqualTo((byte)0x12));
            Assert.That(cycles, Is.EqualTo(23));
        }

        // ─── FD (IY) smoke test — one opcode per category ─────────────────

        [Test]
        public void FD_LD_A_IYplusD_ReadsThroughIY()
        {
            Cpu.Registers.IY = 0x5000;
            Bus.Memory[0x5007] = 0xAA;
            LoadAndExecute(0xFD, 0x7E, 0x07);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void FD_PUSH_IY_PushesIY()
        {
            Cpu.Registers.IY = 0xBEEF;
            Cpu.Registers.SP = 0xFF00;
            LoadAndExecute(0xFD, 0xE5);
            Assert.That(Bus.Memory[0xFEFE], Is.EqualTo((byte)0xEF));
            Assert.That(Bus.Memory[0xFEFF], Is.EqualTo((byte)0xBE));
        }

        [Test]
        public void FD_JP_IY_JumpsToIY()
        {
            Cpu.Registers.IY = 0x9000;
            LoadAndExecute(0xFD, 0xE9);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x9000));
        }

        // ─── IXH / IXL / IYH / IYL — the two halves of an index register ───
        // Zilog's manual leaves these out. Source: Sean Young, "The Undocumented Z80
        // Documented", the chapter on the DD and FD prefixes: an opcode that names H or L
        // works on the high or low half of IX (DD) or IY (FD), unless it also uses (HL).
        // Such an opcode then takes 4 T-states more than without the prefix.

        /// <summary>
        /// LD r,r' for each pair that names H or L and does not use (HL): the halves of the
        /// index register take the place of H and L, on both sides, and HL is left alone.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <param name="destination">
        /// Number of the destination register in the opcode.
        /// </param>
        /// <param name="source">
        /// Number of the source register in the opcode.
        /// </param>
        [Test]
        public void IndexHalf_LD_r_r_UsesTheIndexRegisterInPlaceOfHL(
            [Values((byte)0xDD, (byte)0xFD)] byte prefix,
            [Values(0, 1, 2, 3, 4, 5, 7)] int destination,
            [Values(0, 1, 2, 3, 4, 5, 7)] int source)
        {
            byte[] before = { 0x10, 0x21, 0x32, 0x43, 0x91, 0xC6, 0, 0x54 };
            SetIndexAndHl(prefix);
            for (int r = 0; r < 8; r++)
            {
                if (r < 4 || r == 7) SetReg(r, before[r]);
            }

            int cycles = LoadAndExecute(prefix, (byte)(0x40 | (destination << 3) | source));

            byte[] after = (byte[])before.Clone();
            after[destination] = before[source];
            for (int r = 0; r < 8; r++)
            {
                if (r < 4 || r == 7) Assert.That(GetReg(r), Is.EqualTo(after[r]), $"register {r}");
            }
            Assert.That(IndexOf(prefix), Is.EqualTo((ushort)((after[4] << 8) | after[5])), "index register");
            Assert.That(OtherIndexOf(prefix), Is.EqualTo(OtherIndexValue));
            Assert.That(Cpu.Registers.HL, Is.EqualTo(HlValue));
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)2));
            Assert.That(cycles, Is.EqualTo(8));
        }

        /// <summary>
        /// LD IXH,n and LD IXL,n: one half changes, 11 T-states.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <param name="opcode">
        /// The opcode after it.
        /// </param>
        /// <param name="expected">
        /// The index register after the load of 77h.
        /// </param>
        [TestCase((byte)0xDD, (byte)0x26, (ushort)0x77C6)]
        [TestCase((byte)0xDD, (byte)0x2E, (ushort)0x9177)]
        [TestCase((byte)0xFD, (byte)0x26, (ushort)0x77C6)]
        [TestCase((byte)0xFD, (byte)0x2E, (ushort)0x9177)]
        public void IndexHalf_LD_n_LoadsOneHalf(byte prefix, byte opcode, ushort expected)
        {
            SetIndexAndHl(prefix);
            int cycles = LoadAndExecute(prefix, opcode, 0x77);
            Assert.That(IndexOf(prefix), Is.EqualTo(expected));
            Assert.That(Cpu.Registers.HL, Is.EqualTo(HlValue));
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)3));
            Assert.That(cycles, Is.EqualTo(11));
        }

        /// <summary>
        /// INC and DEC of one half: no carry into the other half, and the flags of an 8-bit
        /// INC or DEC (C is kept).
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <param name="opcode">
        /// The opcode after it.
        /// </param>
        /// <param name="start">
        /// The index register before.
        /// </param>
        /// <param name="expected">
        /// The index register after.
        /// </param>
        /// <param name="subtracts">
        /// True when N has to be set.
        /// </param>
        [TestCase((byte)0xDD, (byte)0x24, (ushort)0xFFFF, (ushort)0x00FF, false)]
        [TestCase((byte)0xDD, (byte)0x2C, (ushort)0x12FF, (ushort)0x1200, false)]
        [TestCase((byte)0xFD, (byte)0x25, (ushort)0x0134, (ushort)0x0034, true)]
        [TestCase((byte)0xFD, (byte)0x2D, (ushort)0x1201, (ushort)0x1200, true)]
        public void IndexHalf_INC_DEC_ChangesOneHalfAndSetsTheFlags(byte prefix, byte opcode, ushort start, ushort expected, bool subtracts)
        {
            SetIndexAndHl(prefix);
            if (prefix == 0xDD) Cpu.Registers.IX = start; else Cpu.Registers.IY = start;
            Cpu.Registers.F = Z80Flags.C;
            int cycles = LoadAndExecute(prefix, opcode);
            Assert.That(IndexOf(prefix), Is.EqualTo(expected));
            Assert.That(Cpu.Registers.HL, Is.EqualTo(HlValue));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.EqualTo(subtracts));
            Assert.That(cycles, Is.EqualTo(8));
        }

        /// <summary>
        /// The eight sums and tests on A with one half: the same A and flags as the plain
        /// opcode gives with that value in H or L.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <param name="operation">
        /// Number of the operation in the opcode, ADD to CP.
        /// </param>
        /// <param name="half">
        /// 4 for the high half, 5 for the low one.
        /// </param>
        [Test]
        public void IndexHalf_ALU_GivesWhatThePlainOpcodeGivesForTheSameValue(
            [Values((byte)0xDD, (byte)0xFD)] byte prefix,
            [Range(0, 7)] int operation,
            [Values(4, 5)] int half)
        {
            byte opcode = (byte)(0x80 | (operation << 3) | half);
            Cpu.Registers.A = 0x3C;
            Cpu.Registers.F = Z80Flags.C;
            Cpu.Registers.HL = IndexValue;
            LoadAndExecute(opcode);
            byte plainA = Cpu.Registers.A;
            Z80Flags plainF = Cpu.Registers.F;

            SetIndexAndHl(prefix);
            Cpu.Registers.A = 0x3C;
            Cpu.Registers.F = Z80Flags.C;
            int cycles = LoadAndExecute(prefix, opcode);
            Assert.That(Cpu.Registers.A, Is.EqualTo(plainA));
            Assert.That(Cpu.Registers.F, Is.EqualTo(plainF));
            Assert.That(cycles, Is.EqualTo(8));
        }

        /// <summary>
        /// An opcode that uses (IX+d) keeps the real H and L as its other operand:
        /// LD H,(IX+1) and LD (IX+1),L.
        /// </summary>
        [Test]
        public void IndexHalf_OpcodesWithMemoryKeepTheRealHAndL()
        {
            SetIndexAndHl(0xDD);
            Bus.Memory[IndexValue + 1] = 0x66;
            LoadAndExecute(0xDD, 0x66, 0x01);
            Assert.That(Cpu.Registers.H, Is.EqualTo((byte)0x66));
            LoadAndExecute(0xDD, 0x75, 0x01);
            Assert.That(Bus.Memory[IndexValue + 1], Is.EqualTo((byte)0x7A));
            Assert.That(Cpu.Registers.IX, Is.EqualTo(IndexValue));
        }

        /// <summary>
        /// The disassembler names the half that the opcode works on.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <param name="opcode">
        /// The opcode after it.
        /// </param>
        /// <param name="expected">
        /// The text of the instruction.
        /// </param>
        [TestCase((byte)0xDD, (byte)0x6F, "LD IXL,A")]
        [TestCase((byte)0xFD, (byte)0x7C, "LD A,IYH")]
        [TestCase((byte)0xDD, (byte)0x26, "LD IXH,$77")]
        public void IndexHalf_Disassembly(byte prefix, byte opcode, string expected)
        {
            Bus.Memory[0] = prefix;
            Bus.Memory[1] = opcode;
            Bus.Memory[2] = 0x77;
            Assert.That(new CpuZ80Disassembler(Cpu, Cpu.Registers, Bus).DisassembleSingleInstruction(0), Is.EqualTo(expected));
        }

        // ─── One prefix after another ──────────────────────────────────────
        // Sean Young, "The Undocumented Z80 Documented", section 3.7: a DD or FD only says "use IX
        // or IY instead of HL"; in a row of them the last one counts, and CB or ED with the byte
        // after it makes an instruction of its own. Zilog's manual says nothing about it.

        /// <summary>
        /// The last of a row of prefixes counts: DD FD 21 is LD IY,nn after 4 lost T-states.
        /// </summary>
        [Test]
        public void PrefixRow_TheLastOneCounts()
        {
            Cpu.Registers.HL = 0x1111;
            Cpu.Registers.IX = 0x2222;
            int lost = LoadAndExecute(0xDD, 0xFD, 0x21, 0x34, 0x12);
            Assert.That(lost, Is.EqualTo(4));
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)1), "only the first prefix is used up");
            int cycles = Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.IY, Is.EqualTo((ushort)0x1234));
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)0x2222));
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x1111));
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)5));
            Assert.That(cycles, Is.EqualTo(14));
        }

        /// <summary>
        /// A prefix before ED is lost: DD ED 44 is NEG, on A as always.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        [TestCase((byte)0xDD)]
        [TestCase((byte)0xFD)]
        public void PrefixBeforeED_IsLost(byte prefix)
        {
            Cpu.Registers.A = 0x01;
            int lost = LoadAndExecute(prefix, 0xED, 0x44);
            Assert.That(lost, Is.EqualTo(4));
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)3));
        }

        /// <summary>
        /// No interrupt is accepted inside a row of prefixes (same book, section 5.5).
        /// </summary>
        [Test]
        public void PrefixRow_IsNotInterrupted()
        {
            Cpu.Registers.IFF1 = true;
            Cpu.Registers.InterruptMode = InterruptMode.Mode1;
            LoadAndExecute(0xDD, 0xDD, 0x23);   // the first DD; then INC IX
            Cpu.SetINT();
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.IX, Is.EqualTo((ushort)1), "INC IX ran");
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0038));
        }

        /// <summary>
        /// The disassembler shows the lost prefix as one byte and goes on at the next.
        /// </summary>
        [Test]
        public void PrefixRow_Disassembly()
        {
            Bus.Memory[0] = 0xDD;
            Bus.Memory[1] = 0xFD;
            Bus.Memory[2] = 0x23;
            System.Collections.Generic.Dictionary<uint, string> list = new CpuZ80Disassembler(Cpu, Cpu.Registers, Bus).Disassemble(0, 3);
            Assert.That(list[0], Is.EqualTo("DB $DD"));
            Assert.That(list[1], Is.EqualTo("INC IY"));
        }

        // ─── Prefix fallback: DD + unknown opcode runs as root instruction with +4 T-states ─

        [Test]
        public void DD_Fallback_TreatsUnknownPrefixAsNoop_ThenExecutesRoot()
        {
            // DD 00 → DD is ignored (prefix cost 4 cycles), 00 = NOP (4 cycles).
            int cycles = LoadAndExecute(0xDD, 0x00);
            Assert.That(Cpu.Registers.PC, Is.EqualTo((ushort)0x0002));
            Assert.That(cycles, Is.EqualTo(8), "4 for prefix + 4 for NOP.");
        }

        /// <summary>
        /// Gives IX, IY and HL three different values, so a write to the wrong one shows.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte under test, DD or FD.
        /// </param>
        private void SetIndexAndHl(byte prefix)
        {
            Cpu.Registers.IX = prefix == 0xDD ? IndexValue : OtherIndexValue;
            Cpu.Registers.IY = prefix == 0xDD ? OtherIndexValue : IndexValue;
            Cpu.Registers.HL = HlValue;
        }

        /// <summary>
        /// Reads the index register the prefix chooses.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <returns>
        /// IX for DD, IY for FD.
        /// </returns>
        private ushort IndexOf(byte prefix) => prefix == 0xDD ? Cpu.Registers.IX : Cpu.Registers.IY;

        /// <summary>
        /// Reads the index register the prefix does not choose.
        /// </summary>
        /// <param name="prefix">
        /// The prefix byte, DD or FD.
        /// </param>
        /// <returns>
        /// IY for DD, IX for FD.
        /// </returns>
        private ushort OtherIndexOf(byte prefix) => prefix == 0xDD ? Cpu.Registers.IY : Cpu.Registers.IX;
    }
}
