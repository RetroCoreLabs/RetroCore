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
    /// The machine cycles of each group of instructions as the Z80 tells them to an <see cref="IZ80BusClock"/>: their
    /// order, their length and the address on the bus.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lengths and totals: Zilog, "Z80 CPU User Manual", UM008011-0816, the "M Cycles / T States" line of the
    /// instruction on the page each test names, and "Timing", p. 7 to 15.
    /// </para>
    /// <para>
    /// Zilog does not give the address that stands on the bus in the T-states without a data move. Those are from
    /// Sinclair Wiki, "Contended memory", section "Instruction breakdown",
    /// https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory, which lists every cycle of every instruction as
    /// "address:T-states".
    /// </para>
    /// </remarks>
    [TestFixture]
    public class CpuZ80BusCycleTests
    {
        private const int Pc = 0x8000;
        private const int Sp = 0xF000;
        private const int Hl = 0x4123;
        private const int De = 0x5234;
        private const int Bc = 0x0302;
        private const int Ix = 0x6000;
        private const int Iy = 0x7000;
        private const byte I = 0x3F;
        private const byte R = 0x10;

        private CpuZ80TestFixture.TestBus _bus = null!;
        private CpuZ80 _cpu = null!;
        private RecordingBusClock _clock = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new CpuZ80TestFixture.TestBus();
            _cpu = new CpuZ80(_bus);
            _cpu.Reset();
            _clock = new RecordingBusClock();
            _cpu.AttachBusClock(_clock);
            _cpu.Registers.PC = Pc;
            _cpu.Registers.SP = Sp;
            _cpu.Registers.H = Hl >> 8;
            _cpu.Registers.L = Hl & 0xFF;
            _cpu.Registers.D = De >> 8;
            _cpu.Registers.E = De & 0xFF;
            _cpu.Registers.B = Bc >> 8;
            _cpu.Registers.C = Bc & 0xFF;
            _cpu.Registers.IX = Ix;
            _cpu.Registers.IY = Iy;
            _cpu.Registers.I = I;
            _cpu.Registers.R = R;
        }

        // ---- Loads ----

        [Test]
        public void Nop_IsOneFetch()
        {
            // Zilog p. 180: NOP, 1 cycle, 4 T-states. Figure 5, p. 9: PC in T1 and T2, the refresh address in T3, T4.
            int tStates = Run(0x00);

            Expect().Fetch(Pc).AssertSameAs(_clock);
            Assert.That(tStates, Is.EqualTo(4));
        }

        [Test]
        public void LdRN_ReadsTheByteAfterTheOpcode()
        {
            // Zilog p. 72: LD r,n, 7 (4, 3). Wiki: pc:4, pc+1:3.
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1), 7, 0x06, 0x55);
        }

        [Test]
        public void LdRHl_ReadsAtHl()
        {
            // Zilog p. 74: LD r,(HL), 7 (4, 3). Wiki: pc:4, hl:3.
            AssertRuns(Expect().Fetch(Pc).Read(Hl), 7, 0x7E);
        }

        [Test]
        public void LdHlR_WritesAtHl()
        {
            // Zilog p. 79: LD (HL),r, 7 (4, 3).
            AssertRuns(Expect().Fetch(Pc).Write(Hl), 7, 0x77);
        }

        [Test]
        public void LdHlN_ReadsThenWrites()
        {
            // Zilog p. 85: LD (HL),n, 10 (4, 3, 3). Wiki: pc:4, pc+1:3, hl:3.
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Write(Hl), 10, 0x36, 0x55);
        }

        [Test]
        public void LdRIxD_AddsTheDisplacementInFiveTStates()
        {
            // Zilog p. 75: LD r,(IX+d), 19 (4, 4, 3, 5, 3). Wiki: pc:4, pc+1:4, pc+2:3, pc+2:1 x 5, ii+n:3.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Idle(Pc + 2, 5).Read(Ix + 5), 19, 0xDD, 0x7E, 0x05);
        }

        [Test]
        public void LdIyDR_WritesAfterTheFiveTStates()
        {
            // Zilog p. 83: LD (IY+d),r, 19 (4, 4, 3, 5, 3). The displacement is -2.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Idle(Pc + 2, 5).Write(Iy - 2), 19, 0xFD, 0x70, 0xFE);
        }

        [Test]
        public void LdIxDN_ReadsNWhileItAdds()
        {
            // Zilog p. 86: LD (IX+d),n, 19 (4, 4, 3, 5, 3). Wiki: pc:4, pc+1:4, pc+2:3, pc+3:3, pc+3:1 x 2, ii+n:3.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Read(Pc + 3).Idle(Pc + 3, 2).Write(Ix + 5), 19, 0xDD, 0x36, 0x05, 0x77);
            Assert.That(_bus.Memory[Ix + 5], Is.EqualTo(0x77));
        }

        [Test]
        public void LdANn_ReadsTheAddressLowByteFirst()
        {
            // Zilog p. 90: LD A,(nn), 13 (4, 3, 3, 3).
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2).Read(0x4455), 13, 0x3A, 0x55, 0x44);
        }

        [Test]
        public void LdNnHl_WritesTheLowByteFirst()
        {
            // Zilog p. 107: LD (nn),HL, 16 (4, 3, 3, 3, 3). Wiki: pc:4, pc+1:3, pc+2:3, nn:3, nn+1:3.
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2).Write(0x4455).Write(0x4456), 16, 0x22, 0x55, 0x44);
        }

        [Test]
        public void LdDdNn_WithEdPrefix_HasTwoFetches()
        {
            // Zilog p. 103: LD dd,(nn), 20 (4, 4, 3, 3, 3, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Read(Pc + 3).Read(0x4455).Read(0x4456), 20, 0xED, 0x4B, 0x55, 0x44);
        }

        [Test]
        public void LdAI_HasOneTStateWithIrOnTheBus()
        {
            // Zilog p. 94: LD A,I, 9 (4, 5). Wiki: pc:4, pc+1:4, ir:1.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(1), 9, 0xED, 0x57);
        }

        [Test]
        public void LdSpHl_HasTwoTStatesWithIrOnTheBus()
        {
            // Zilog p. 112: LD SP,HL, 6. Wiki: pc:4, ir:1 x 2.
            AssertRuns(Expect().Fetch(Pc).IdleIr(2), 6, 0xF9);
        }

        // ---- Stack and exchange ----

        [Test]
        public void Push_WritesTheHighByteFirst()
        {
            // Zilog p. 115: PUSH qq, 11 (5, 3, 3). Wiki: pc:4, ir:1, sp-1:3, sp-2:3.
            AssertRuns(Expect().Fetch(Pc).IdleIr(1).Write(Sp - 1).Write(Sp - 2), 11, 0xC5);
        }

        [Test]
        public void Pop_ReadsTheLowByteFirst()
        {
            // Zilog p. 119: POP qq, 10 (4, 3, 3). Wiki: pc:4, sp:3, sp+1:3.
            AssertRuns(Expect().Fetch(Pc).Read(Sp).Read(Sp + 1), 10, 0xC1);
        }

        [Test]
        public void PushIx_HasThePrefixFetchInFront()
        {
            // Zilog p. 117: PUSH IX, 15 (4, 5, 3, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(1).Write(Sp - 1).Write(Sp - 2), 15, 0xDD, 0xE5);
        }

        [Test]
        public void ExSpHl_WritesTheHighByteFirst()
        {
            // Zilog p. 127: EX (SP),HL, 19 (4, 3, 4, 3, 5).
            // Wiki: pc:4, sp:3, sp+1:3, sp+1:1, sp+1(write):3, sp(write):3, sp(write):1 x 2.
            _bus.Memory[Sp] = 0x11;
            _bus.Memory[Sp + 1] = 0x22;

            AssertRuns(Expect().Fetch(Pc).Read(Sp).Read(Sp + 1).Idle(Sp + 1, 1).Write(Sp + 1).Write(Sp).Idle(Sp, 2), 19, 0xE3);

            Assert.That(_bus.Memory[Sp], Is.EqualTo(Hl & 0xFF));
            Assert.That(_bus.Memory[Sp + 1], Is.EqualTo(Hl >> 8));
            Assert.That(_cpu.Registers.H, Is.EqualTo(0x22));
            Assert.That(_cpu.Registers.L, Is.EqualTo(0x11));
        }

        [Test]
        public void ExSpIx_IsTheSameAfterThePrefix()
        {
            // Zilog p. 128: EX (SP),IX, 23 (4, 4, 3, 4, 3, 5).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Sp).Read(Sp + 1).Idle(Sp + 1, 1).Write(Sp + 1).Write(Sp).Idle(Sp, 2), 23, 0xDD, 0xE3);
        }

        // ---- Block moves and searches ----

        [Test]
        public void Ldi_HasTwoTStatesAfterTheWrite()
        {
            // Zilog p. 130: LDI, 16 (4, 4, 3, 5). Wiki: pc:4, pc+1:4, hl:3, de:3, de:1 x 2.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Write(De).Idle(De, 2), 16, 0xED, 0xA0);
        }

        [Test]
        public void Ldir_ThatRepeats_HasFiveTStatesMore()
        {
            // Zilog p. 132: LDIR with BC not 0 after it, 21 (4, 4, 3, 5, 5). Wiki: ... de:1 x 2, [de:1 x 5].
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Write(De).Idle(De, 7), 21, 0xED, 0xB0);
            Assert.That(_cpu.Registers.PC, Is.EqualTo(Pc), "the instruction runs again");
        }

        [Test]
        public void Ldir_ThatEnds_IsAsLongAsLdi()
        {
            // Zilog p. 132: LDIR with BC 0 after it, 16 (4, 4, 3, 5).
            _cpu.Registers.B = 0;
            _cpu.Registers.C = 1;

            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Write(De).Idle(De, 2), 16, 0xED, 0xB0);
        }

        [Test]
        public void Cpi_HasFiveTStatesAfterTheRead()
        {
            // Zilog p. 138: CPI, 16 (4, 4, 3, 5). Wiki: pc:4, pc+1:4, hl:3, hl:1 x 5.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 5), 16, 0xED, 0xA1);
        }

        [Test]
        public void Cpir_ThatRepeats_HasFiveTStatesMore()
        {
            // Zilog p. 139: CPIR with BC not 0 and no match, 21 (4, 4, 3, 5, 5). Wiki: hl:1 x 5, [hl:1 x 5].
            _cpu.Registers.A = 0x99;

            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 10), 21, 0xED, 0xB1);
        }

        // ---- Arithmetic ----

        [Test]
        public void AddAHl_ReadsAtHl()
        {
            // Zilog p. 148: ADD A,(HL), 7 (4, 3).
            AssertRuns(Expect().Fetch(Pc).Read(Hl), 7, 0x86);
        }

        [Test]
        public void AddAN_ReadsTheByteAfterTheOpcode()
        {
            // Zilog p. 147: ADD A,n, 7 (4, 3).
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1), 7, 0xC6, 0x01);
        }

        [Test]
        public void AddAIxD_IsAsLdRIxD()
        {
            // Zilog p. 149: ADD A,(IX+d), 19 (4, 4, 3, 5, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Idle(Pc + 2, 5).Read(Ix + 5), 19, 0xDD, 0x86, 0x05);
        }

        [Test]
        public void IncHl_HasOneTStateBetweenReadAndWrite()
        {
            // Zilog p. 167: INC (HL), 11 (4, 4, 3). Wiki: pc:4, hl:3, hl:1, hl(write):3.
            AssertRuns(Expect().Fetch(Pc).Read(Hl).Idle(Hl, 1).Write(Hl), 11, 0x34);
        }

        [Test]
        public void DecHl_IsAsIncHl()
        {
            // Zilog p. 171: DEC (HL), 11 (4, 4, 3).
            AssertRuns(Expect().Fetch(Pc).Read(Hl).Idle(Hl, 1).Write(Hl), 11, 0x35);
        }

        [Test]
        public void IncIxD_HasBothWaits()
        {
            // Zilog p. 168: INC (IX+d), 23 (4, 4, 3, 5, 4, 3).
            // Wiki: pc:4, pc+1:4, pc+2:3, pc+2:1 x 5, ii+n:3, ii+n:1, ii+n(write):3.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Idle(Pc + 2, 5).Read(Ix + 5).Idle(Ix + 5, 1).Write(Ix + 5), 23, 0xDD, 0x34, 0x05);
        }

        [Test]
        public void IncSs_HasTwoTStatesWithIrOnTheBus()
        {
            // Zilog p. 198: INC ss, 6. Wiki: pc:4, ir:1 x 2.
            AssertRuns(Expect().Fetch(Pc).IdleIr(2), 6, 0x03);
        }

        [Test]
        public void DecIx_HasTwoTStatesAfterBothFetches()
        {
            // Zilog p. 202: DEC IX, 10 (4, 6).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(2), 10, 0xDD, 0x2B);
        }

        [Test]
        public void AddHlSs_HasSevenTStatesWithIrOnTheBus()
        {
            // Zilog p. 188: ADD HL,ss, 11 (4, 4, 3). Wiki: pc:4, ir:1 x 7.
            AssertRuns(Expect().Fetch(Pc).IdleIr(7), 11, 0x09);
        }

        [Test]
        public void AdcHlSs_HasSevenTStatesAfterBothFetches()
        {
            // Zilog p. 190: ADC HL,ss, 15 (4, 4, 4, 3). Wiki: pc:4, pc+1:4, ir:1 x 7.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(7), 15, 0xED, 0x4A);
        }

        [Test]
        public void AddIxPp_HasSevenTStatesAfterBothFetches()
        {
            // Zilog p. 194: ADD IX,pp, 15 (4, 4, 4, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(7), 15, 0xDD, 0x09);
        }

        // ---- Rotates and bits ----

        [Test]
        public void RlcR_IsTwoFetches()
        {
            // Zilog p. 213: RLC r, 8 (4, 4). Wiki: pc:4, pc+1:4.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1), 8, 0xCB, 0x00);
        }

        [Test]
        public void RlcHl_HasOneTStateBetweenReadAndWrite()
        {
            // Zilog p. 215: RLC (HL), 15 (4, 4, 4, 3). Wiki: pc:4, pc+1:4, hl:3, hl:1, hl(write):3.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 1).Write(Hl), 15, 0xCB, 0x06);
        }

        [Test]
        public void BitHl_HasOneTStateAfterTheRead()
        {
            // Zilog p. 245: BIT b,(HL), 12 (4, 4, 4). Wiki: pc:4, pc+1:4, hl:3, hl:1.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 1), 12, 0xCB, 0x46);
        }

        [Test]
        public void SetHl_IsAsRlcHl()
        {
            // Zilog p. 253: SET b,(HL), 15 (4, 4, 4, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 1).Write(Hl), 15, 0xCB, 0xC6);
        }

        [Test]
        public void RlcIxD_ReadsDisplacementAndOpcodeAsData()
        {
            // Zilog p. 217: RLC (IX+d), 23 (4, 4, 3, 5, 4, 3).
            // Wiki: pc:4, pc+1:4, pc+2:3, pc+3:3, pc+3:1 x 2, ii+n:3, ii+n:1, ii+n(write):3.
            AssertRuns(
                Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Read(Pc + 3).Idle(Pc + 3, 2).Read(Ix + 5).Idle(Ix + 5, 1).Write(Ix + 5),
                23, 0xDD, 0xCB, 0x05, 0x06);
        }

        [Test]
        public void BitIyD_HasNoWrite()
        {
            // Zilog p. 249: BIT b,(IY+d), 20 (4, 4, 3, 5, 4). Wiki: ... pc+3:3, pc+3:1 x 2, ii+n:3, ii+n:1.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2).Read(Pc + 3).Idle(Pc + 3, 2).Read(Iy + 5).Idle(Iy + 5, 1), 20, 0xFD, 0xCB, 0x05, 0x46);
        }

        [Test]
        public void Rld_HasFourTStatesBetweenReadAndWrite()
        {
            // Zilog p. 238: RLD, 18 (4, 4, 3, 4, 3). Wiki: pc:4, pc+1:4, hl:3, hl:1 x 4, hl(write):3.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 4).Write(Hl), 18, 0xED, 0x6F);
        }

        [Test]
        public void Rrd_IsAsRld()
        {
            // Zilog p. 240: RRD, 18 (4, 4, 3, 4, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Hl).Idle(Hl, 4).Write(Hl), 18, 0xED, 0x67);
        }

        // ---- Jumps, calls and returns ----

        [Test]
        public void JpNn_ReadsBothAddressBytes()
        {
            // Zilog p. 262: JP nn, 10 (4, 3, 3).
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2), 10, 0xC3, 0x00, 0x90);
        }

        [Test]
        public void JpCcNn_NotTaken_IsAsLong()
        {
            // Zilog p. 263, 264: JP cc,nn, 10 (4, 3, 3), taken or not. Z is clear after reset here, so JP Z is not taken.
            _cpu.Registers.F = Z80Flags.None;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2), 10, 0xCA, 0x00, 0x90);
            Assert.That(_cpu.Registers.PC, Is.EqualTo(Pc + 3));
        }

        [Test]
        public void Jr_HasFiveTStatesAtTheDisplacementByte()
        {
            // Zilog p. 265: JR e, 12 (4, 3, 5). Wiki: pc:4, pc+1:3, pc+1:1 x 5.
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Idle(Pc + 1, 5), 12, 0x18, 0x10);
            Assert.That(_cpu.Registers.PC, Is.EqualTo(Pc + 0x12));
        }

        [Test]
        public void JrCc_NotTaken_EndsAfterTheRead()
        {
            // Zilog p. 271: JR Z,e with Z clear, 7 (4, 3).
            _cpu.Registers.F = Z80Flags.None;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1), 7, 0x28, 0x10);
        }

        [Test]
        public void JrCc_Taken_IsAsJr()
        {
            // Zilog p. 271: JR Z,e with Z set, 12 (4, 3, 5).
            _cpu.Registers.F = Z80Flags.Z;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Idle(Pc + 1, 5), 12, 0x28, 0x10);
        }

        [Test]
        public void Djnz_Taken_HasItsLongFetchBeforeTheRead()
        {
            // Zilog p. 278: DJNZ e with B not 0 after it, 13 (5, 3, 5). Wiki: pc:4, ir:1, pc+1:3, pc+1:1 x 5.
            AssertRuns(Expect().Fetch(Pc).IdleIr(1).Read(Pc + 1).Idle(Pc + 1, 5), 13, 0x10, 0x10);
        }

        [Test]
        public void Djnz_NotTaken_EndsAfterTheRead()
        {
            // Zilog p. 278: DJNZ e with B 0 after it, 8 (5, 3).
            _cpu.Registers.B = 1;

            AssertRuns(Expect().Fetch(Pc).IdleIr(1).Read(Pc + 1), 8, 0x10, 0x10);
        }

        [Test]
        public void Call_HasOneTStateBeforeThePush()
        {
            // Zilog p. 281: CALL nn, 17 (4, 3, 4, 3, 3). Wiki: pc:4, pc+1:3, pc+2:3, pc+2:1, sp-1:3, sp-2:3.
            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2).Idle(Pc + 2, 1).Write(Sp - 1).Write(Sp - 2), 17, 0xCD, 0x00, 0x90);
            Assert.That(_bus.Memory[Sp - 1], Is.EqualTo((Pc + 3) >> 8));
            Assert.That(_bus.Memory[Sp - 2], Is.EqualTo((Pc + 3) & 0xFF));
        }

        [Test]
        public void CallCc_NotTaken_EndsAfterTheAddress()
        {
            // Zilog p. 283: CALL cc,nn with cc false, 10 (4, 3, 3).
            _cpu.Registers.F = Z80Flags.None;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2), 10, 0xCC, 0x00, 0x90);
        }

        [Test]
        public void CallCc_Taken_IsAsCall()
        {
            // Zilog p. 283: CALL cc,nn with cc true, 17 (4, 3, 4, 3, 3).
            _cpu.Registers.F = Z80Flags.Z;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).Read(Pc + 2).Idle(Pc + 2, 1).Write(Sp - 1).Write(Sp - 2), 17, 0xCC, 0x00, 0x90);
        }

        [Test]
        public void Ret_ReadsTheLowByteFirst()
        {
            // Zilog p. 285: RET, 10 (4, 3, 3).
            AssertRuns(Expect().Fetch(Pc).Read(Sp).Read(Sp + 1), 10, 0xC9);
        }

        [Test]
        public void RetCc_NotTaken_IsOneLongFetch()
        {
            // Zilog p. 287: RET cc with cc false, 5. Wiki: pc:4, ir:1.
            _cpu.Registers.F = Z80Flags.None;

            AssertRuns(Expect().Fetch(Pc).IdleIr(1), 5, 0xC8);
        }

        [Test]
        public void RetCc_Taken_ReadsAfterTheLongFetch()
        {
            // Zilog p. 287: RET cc with cc true, 11 (5, 3, 3). Wiki: pc:4, ir:1, sp:3, sp+1:3.
            _cpu.Registers.F = Z80Flags.Z;

            AssertRuns(Expect().Fetch(Pc).IdleIr(1).Read(Sp).Read(Sp + 1), 11, 0xC8);
        }

        [Test]
        public void Reti_HasTwoFetches()
        {
            // Zilog p. 288: RETI, 14 (4, 4, 3, 3).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Sp).Read(Sp + 1), 14, 0xED, 0x4D);
        }

        [Test]
        public void Rst_IsAsPush()
        {
            // Zilog p. 292, 293: RST p, 11 (5, 3, 3). Wiki: pc:4, ir:1, sp-1:3, sp-2:3.
            AssertRuns(Expect().Fetch(Pc).IdleIr(1).Write(Sp - 1).Write(Sp - 2), 11, 0xFF);
        }

        // ---- Ports ----

        [Test]
        public void InAN_HasAPortCycleOfFourTStates()
        {
            // Zilog p. 295: IN A,(n), 11 (4, 3, 4); figure 7, p. 11: T1, T2, TW, T3. The port address has A in its
            // high byte (p. 295).
            _cpu.Registers.A = 0x12;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).PortIn(0x12FE), 11, 0xDB, 0xFE);
        }

        [Test]
        public void OutNA_HasAPortCycleOfFourTStates()
        {
            // Zilog p. 306: OUT (n),A, 11 (4, 3, 4).
            _cpu.Registers.A = 0x12;

            AssertRuns(Expect().Fetch(Pc).Read(Pc + 1).PortOut(0x12FE), 11, 0xD3, 0xFE);
        }

        [Test]
        public void InRC_HasBcAsThePortAddress()
        {
            // Zilog p. 296: IN r,(C), 12 (4, 4, 4).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).PortIn(Bc), 12, 0xED, 0x78);
        }

        [Test]
        public void OutCR_HasBcAsThePortAddress()
        {
            // Zilog p. 307: OUT (C),r, 12 (4, 4, 4).
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).PortOut(Bc), 12, 0xED, 0x79);
        }

        [Test]
        public void Ini_ReadsThePortThenWrites()
        {
            // Zilog p. 298: INI, 16 (4, 5, 3, 4). Wiki: pc:4, pc+1:4, ir:1, I/O, hl:3.
            _cpu.Registers.B = 1;

            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(1).PortIn(0x0102).Write(Hl), 16, 0xED, 0xA2);
        }

        [Test]
        public void Inir_ThatRepeats_HasFiveTStatesMore()
        {
            // Zilog p. 300: INIR with B not 0 after it, 21 (4, 5, 3, 4, 5). Wiki: ... hl:3, [hl:1 x 5].
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(1).PortIn(Bc).Write(Hl).Idle(Hl, 5), 21, 0xED, 0xB2);
        }

        [Test]
        public void Outi_ReadsThenWritesThePort()
        {
            // Zilog p. 309: OUTI, 16 (4, 5, 3, 4). Wiki: pc:4, pc+1:4, ir:1, hl:3, I/O. B counts down before the
            // port cycle, so the port address has the new B (p. 309).
            _cpu.Registers.B = 1;

            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(1).Read(Hl).PortOut(0x0002), 16, 0xED, 0xA3);
        }

        [Test]
        public void Otir_ThatRepeats_HasFiveTStatesWithBcOnTheBus()
        {
            // Zilog p. 311: OTIR with B not 0 after it, 21 (4, 5, 3, 4, 5). Wiki: ... I/O, [bc:1 x 5], with BC as it
            // was at the start.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).IdleIr(1).Read(Hl).PortOut(Bc - 0x100).Idle(Bc, 5), 21, 0xED, 0xB3);
        }

        // ---- Prefixes that do nothing, and HALT ----

        [Test]
        public void PrefixBeforeAnInstructionWithoutHl_AddsOneFetch()
        {
            // Wiki, note under "Instruction breakdown": a DD or FD prefix on an instruction that does not use HL
            // "just adds an initial pc:4". DD before LD B,n.
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1).Read(Pc + 2), 11, 0xDD, 0x06, 0x55);
        }

        [Test]
        public void PrefixBeforeAnotherPrefix_IsOneFetchOfItsOwn()
        {
            int tStates = Run(0xDD, 0xFD, 0x21, 0x34, 0x12);

            Expect().Fetch(Pc).AssertSameAs(_clock);
            Assert.That(tStates, Is.EqualTo(4));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(Pc + 1));
        }

        [Test]
        public void UnknownEdOpcode_IsTwoFetches()
        {
            AssertRuns(Expect().Fetch(Pc).Fetch(Pc + 1), 8, 0xED, 0x00);
        }

        [Test]
        public void Halt_FetchesTheHaltAgainAndAgain()
        {
            // Zilog p. 14, 15: "Each cycle in the HALT state is a normal M1 (fetch) cycle"; note to figure 11: "The
            // HALT instruction is repeated".
            int first = Run(0x76);
            _clock.Clear();
            int second = _cpu.ExecuteOne();

            new ExpectedCycles(_clock, I, (byte)(R + 1)).Fetch(Pc).AssertSameAs(_clock);
            Assert.That(first, Is.EqualTo(4));
            Assert.That(second, Is.EqualTo(4));
        }

        // ---- Interrupts ----

        [Test]
        public void Nmi_IsAFetchThatIsThrownAway_AndAPush()
        {
            // Zilog p. 13 and figure 10: "similar to a normal memory read operation ... the contents of the data bus
            // are ignored". 11 T-states, as the restart it is (p. 293: 5, 3, 3).
            _cpu.SetNMI();

            int tStates = _cpu.ExecuteOne();

            Expect().Fetch(Pc).IdleIr(1).Write(Sp - 1).Write(Sp - 2).AssertSameAs(_clock);
            Assert.That(tStates, Is.EqualTo(11));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(0x0066));
        }

        [Test]
        public void InterruptMode1_IsAnAcknowledgeOfSevenTStates_AndAPush()
        {
            // Zilog p. 12 and figure 9: the acknowledge cycle has two wait states. p. 19: mode 1 is a restart to
            // 0038h that takes two T-states more than RST, 13.
            _cpu.Registers.InterruptMode = InterruptMode.Mode1;
            _cpu.Registers.IFF1 = true;
            _cpu.SetINT();

            int tStates = _cpu.ExecuteOne();

            Expect().Acknowledge(Pc).IdleIr(1).Write(Sp - 1).Write(Sp - 2).AssertSameAs(_clock);
            Assert.That(tStates, Is.EqualTo(13));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(0x0038));
        }

        [Test]
        public void InterruptMode2_PushesBeforeItReadsTheTable()
        {
            // Zilog p. 20: "19 clock periods to complete (seven to fetch the lower eight bits from the interrupting
            // device, six to save the program counter, and six to obtain the jump address)".
            _bus.Memory[0x3F20] = 0x00;
            _bus.Memory[0x3F21] = 0x90;
            _cpu.Registers.InterruptMode = InterruptMode.Mode2;
            _cpu.Registers.IFF1 = true;
            _cpu.SetINT(0x20);

            int tStates = _cpu.ExecuteOne();

            Expect().Acknowledge(Pc).IdleIr(1).Write(Sp - 1).Write(Sp - 2).Read(0x3F20).Read(0x3F21).AssertSameAs(_clock);
            Assert.That(tStates, Is.EqualTo(19));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(0x9000));
        }

        [Test]
        public void InterruptMode0_WithARestartOnTheBus_TakesTwoTStatesMoreThanTheRestart()
        {
            // Zilog p. 19: mode 0, "two more than the normal" for the instruction on the bus. RST 38H: 11 + 2.
            _cpu.Registers.InterruptMode = InterruptMode.Mode0;
            _cpu.Registers.IFF1 = true;
            _cpu.SetINT(0xFF);

            int tStates = _cpu.ExecuteOne();

            Expect().Acknowledge(Pc).IdleIr(1).Write(Sp - 1).Write(Sp - 2).AssertSameAs(_clock);
            Assert.That(tStates, Is.EqualTo(13));
            Assert.That(_cpu.Registers.PC, Is.EqualTo(0x0038));
        }

        [Test]
        public void RefreshAddress_IsIAndR_AndRCountsAfterEachFetch()
        {
            // Zilog p. 3: "Seven bits of this 8-bit register are automatically incremented after each instruction
            // fetch." Two fetches: the first refresh has R as it was, the second one more.
            Run(0xCB, 0x00);

            Assert.That(_clock.Kinds[1], Is.EqualTo(Z80BusCycle.Refresh));
            Assert.That(_clock.Addresses[1], Is.EqualTo((I << 8) | R));
            Assert.That(_clock.Addresses[3], Is.EqualTo((I << 8) | (R + 1)));
            Assert.That(_cpu.Registers.R, Is.EqualTo(R + 2));
        }

        private ExpectedCycles Expect() => new ExpectedCycles(_clock, I, R);

        private int Run(params byte[] program)
        {
            for (int n = 0; n < program.Length; n++) _bus.Memory[Pc + n] = program[n];
            _clock.Clear();
            return _cpu.ExecuteOne();
        }

        // Runs one instruction and compares its cycles with the expected ones, and its length with the total that
        // Zilog prints.
        private void AssertRuns(ExpectedCycles expected, int zilogTStates, params byte[] program)
        {
            int tStates = Run(program);

            expected.AssertSameAs(_clock);
            Assert.That(expected.TStates, Is.EqualTo(zilogTStates), "the expected cycles add up to Zilog's total");
            Assert.That(tStates, Is.EqualTo(zilogTStates), "T-states returned");
            Assert.That(_clock.Now, Is.EqualTo(zilogTStates), "T-states told to the clock");
        }
    }
}
