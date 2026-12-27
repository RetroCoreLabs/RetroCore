//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Executes small hand-assembled microprograms through the engine and asserts
    /// register/flag/sequencer outcomes. Words are built through the same
    /// <see cref="Bits128"/> insertion path the compiler validates, so these tests
    /// exercise the real decode.
    /// </summary>
    [TestFixture]
    public class MicroEngineTests
    {
        /// <summary>
        /// Fluent builder for one 128-bit microword.
        /// </summary>
        private sealed class W
        {
            private ulong _hi;
            private ulong _lo;

            public W Alu(int op, int carry = 0)
            {
                Bits128.Insert(ref _hi, ref _lo, 127, 124, (ulong)op);
                Bits128.Insert(ref _hi, ref _lo, 123, 122, (ulong)carry);
                return this;
            }

            public W A(int sel)
            {
                Bits128.Insert(ref _hi, ref _lo, 96, 89, (ulong)sel);
                return this;
            }

            public W B(int sel)
            {
                Bits128.Insert(ref _hi, ref _lo, 88, 84, (ulong)sel);
                return this;
            }

            public W Dest(int sel)
            {
                Bits128.Insert(ref _hi, ref _lo, 83, 76, (ulong)sel);
                return this;
            }

            public W Sarg(int value)
            {
                Bits128.Insert(ref _hi, ref _lo, 15, 0, (ulong)value);
                return this;
            }

            public W Addr(int addr)
            {
                Bits128.Insert(ref _hi, ref _lo, 31, 16, (ulong)addr);
                return this;
            }

            public W Seq(int trueType, int trueStack = Sequencer.StackHold)
            {
                Bits128.Insert(ref _hi, ref _lo, 68, 67, (ulong)trueType);
                Bits128.Insert(ref _hi, ref _lo, 66, 65, (ulong)trueStack);
                return this;
            }

            public W SeqFalse(int falseType, int falseStack = Sequencer.StackHold)
            {
                Bits128.Insert(ref _hi, ref _lo, 64, 63, (ulong)falseType);
                Bits128.Insert(ref _hi, ref _lo, 62, 61, (ulong)falseStack);
                return this;
            }

            public W Cond(int testObj, bool invert = false)
            {
                Bits128.Insert(ref _hi, ref _lo, 69, 69, 1);
                Bits128.Insert(ref _hi, ref _lo, 58, 53, (ulong)testObj);
                Bits128.Insert(ref _hi, ref _lo, 60, 60, invert ? 1UL : 0UL);
                return this;
            }

            public W Status(int op)
            {
                Bits128.Insert(ref _hi, ref _lo, 75, 72, (ulong)op);
                return this;
            }

            public W LcDecr()
            {
                Bits128.Insert(ref _hi, ref _lo, 70, 70, 1);
                return this;
            }

            public W Exuc()
            {
                Bits128.Insert(ref _hi, ref _lo, 115, 115, 1);
                return this;
            }

            public W Stop()
            {
                Bits128.Insert(ref _hi, ref _lo, 43, 43, 1);
                return this;
            }

            public void Store(CpuND5000UC cpu, int address)
            {
                cpu.Cs.WriteWord(address, _hi, _lo);
            }
        }

        // Operand select values (microcode-5000-def.json encodings).
        private const int ASarg = 238;
        private const int AluPass = 4;
        private const int AluAdd = 13;
        private const int AluAnd = 2;
        private const int AluFzro = 0;
        private const int DestSc1 = 8;
        private const int DestSc2 = 9;
        private const int DestSc3 = 10;
        private const int DestSc4 = 11;
        private const int DestSc13 = 22;
        private const int DestRfa1 = 130;
        private const int DestRf1d = 142;
        private const int BSc1 = 8;
        private const int CondMzro = 9;
        private const int CondLcz = 28;

        /// <summary>
        /// ALU,A with an SARG constant lands in the WRF destination; STOP parks the engine.
        /// </summary>
        [Test]
        public void LoadConstant_ToWrf_AndStop()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            new W().Alu(AluPass).A(ASarg).Sarg(0x1234).Dest(DestSc13).Stop().Store(cpu, 0);

            int ticks = cpu.Run(10);

            Assert.That(ticks, Is.EqualTo(1));
            Assert.That(cpu.State.Stopped, Is.Not.Zero);
            Assert.That(cpu.Regs.Wrf[22], Is.EqualTo(0x1234u));
        }

        /// <summary>
        /// ALU,A+B with CRY,ONE adds the carry-in (SARG 10 + SC1 5 + 1 = 16).
        /// </summary>
        [Test]
        public void Add_WithCarryOne()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Regs.Wrf[8] = 5;
            new W().Alu(AluAdd, carry: 1).A(ASarg).Sarg(10).B(BSc1).Dest(DestSc2).Stop().Store(cpu, 0);

            cpu.Run(10);

            Assert.That(cpu.Regs.Wrf[9], Is.EqualTo(16u));
        }

        /// <summary>
        /// LC_DECR + COND,LCZ + INVSEQ spin loop: jumps to itself while LC is nonzero,
        /// falls through on zero (the IDLE-poll idiom).
        /// </summary>
        [Test]
        public void LoopCounter_SpinUntilZero()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Regs.Lc = 3;
            // Word 0: decrement LC; condition LCZ; INVSEQ so true path (JMP 0) runs while
            // LC != 0 and the false path (NEXT) exits on zero. The condition is evaluated
            // BEFORE the body (previous-word timing), so the exit pass sees LC == 0 from
            // the previous iteration's decrement: 4 passes of word 0 + the stop word.
            new W().Alu(AluFzro).LcDecr().Cond(CondLcz, invert: true)
                .Seq(Sequencer.TypeJmp).Addr(0)
                .SeqFalse(Sequencer.TypeNext)
                .Store(cpu, 0);
            new W().Alu(AluFzro).Stop().Store(cpu, 1);

            int ticks = cpu.Run(20);

            Assert.That(ticks, Is.EqualTo(5), "4 passes of the spin word + the stop word");
            Assert.That(cpu.State.Stopped, Is.Not.Zero);
        }

        /// <summary>
        /// BMG mask AND drives a COND,MZRO conditional branch both ways; the K flag records
        /// which path ran.
        /// </summary>
        [Test]
        public void BitTest_BranchesOnMzro()
        {
            // Real-microcode timing: the AND runs on word 0, and the CONDITIONAL word 1 is
            // a dummy delay word (the ubiquitous XOR BM00,X1 filler) whose COND,MZRO tests
            // word 0's result - the one-word condition delay calibrated from B30
            // ACCP_READ1/016373. INVSEQ makes the true path = JMP 3 when nonzero.
            // Word 2 (zero path): K,ZRO + stop. Word 3 (nonzero path): K,ONE + stop.
            static CpuND5000UC Build(uint sc1)
            {
                CpuND5000UC cpu = new CpuND5000UC();
                cpu.Regs.Wrf[8] = sc1;
                new W().Alu(AluAnd).A(4).B(BSc1).Dest(24)
                    .Seq(Sequencer.TypeNext)
                    .Store(cpu, 0);
                new W().Alu(5).A(0).Dest(24)
                    .Cond(CondMzro, invert: true)
                    .Seq(Sequencer.TypeJmp).Addr(3)
                    .SeqFalse(Sequencer.TypeNext)
                    .Store(cpu, 1);
                new W().Alu(AluFzro).Status(2).Stop().Store(cpu, 2);
                new W().Alu(AluFzro).Status(1).Stop().Store(cpu, 3);
                return cpu;
            }

            CpuND5000UC bitSet = Build(0x10);
            bitSet.Run(10);
            Assert.That(bitSet.Regs.K, Is.EqualTo(1), "bit 4 set -> nonzero path");

            CpuND5000UC bitClear = Build(0x20);
            bitClear.Run(10);
            Assert.That(bitClear.Regs.K, Is.EqualTo(0), "bit 4 clear -> zero path");
        }

        /// <summary>
        /// D,RF1D writes descend through the SRF via post-decrementing RFA1 (the
        /// TRAP_TO_SRF record-write pattern).
        /// </summary>
        [Test]
        public void SrfDescendingWrites_ViaRf1d()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            new W().Alu(AluPass).A(ASarg).Sarg(0x21).Dest(DestRfa1).Seq(Sequencer.TypeNext).Store(cpu, 0);
            new W().Alu(AluPass).A(ASarg).Sarg(0xAA).Dest(DestRf1d).Seq(Sequencer.TypeNext).Store(cpu, 1);
            new W().Alu(AluPass).A(ASarg).Sarg(0xBB).Dest(DestRf1d).Stop().Store(cpu, 2);

            cpu.Run(10);

            Assert.That(cpu.Regs.Srf[0x21], Is.EqualTo(0xAAu));
            Assert.That(cpu.Regs.Srf[0x20], Is.EqualTo(0xBBu));
            Assert.That(cpu.Regs.Rfa1, Is.EqualTo(0x1Fu), "post-decremented twice");
        }

        /// <summary>
        /// JMP + PUSH calls a subroutine; RETURN + POP unwinds to the pushed address.
        /// </summary>
        [Test]
        public void Subroutine_CallAndReturn()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            // Word 0: call word 5 (push return address 1).
            new W().Alu(AluFzro).Seq(Sequencer.TypeJmp, Sequencer.StackPush).Addr(5).Store(cpu, 0);
            // Word 1: the return landing site.
            new W().Alu(AluFzro).Stop().Store(cpu, 1);
            // Word 5: do work, return + pop.
            new W().Alu(AluPass).A(ASarg).Sarg(0x77).Dest(DestSc3)
                .Seq(Sequencer.TypeReturn, Sequencer.StackPop).Store(cpu, 5);

            int ticks = cpu.Run(10);

            Assert.That(cpu.Regs.Wrf[10], Is.EqualTo(0x77u));
            Assert.That(cpu.State.Mpc, Is.EqualTo((ushort)1));
            Assert.That(ticks, Is.EqualTo(3), "call + subroutine + stop");
        }

        /// <summary>
        /// The EXUC constant-word trick (CPU_READ pattern): NEXT + EXUC + ADDR=constant
        /// sneak-executes the word at ADDR, whose own DEST deposits its SARG constant;
        /// execution then continues sequentially.
        /// </summary>
        [Test]
        public void Exuc_SneakExecutesGuessedTargetWord()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            // Word 0: NEXT with EXUC, jump-guess address = 7 (the "constant word").
            new W().Alu(AluFzro).Exuc().Seq(Sequencer.TypeNext).Addr(7).Store(cpu, 0);
            // Word 1: the real next instruction.
            new W().Alu(AluFzro).Stop().Store(cpu, 1);
            // Word 7: sneak word - deposits its constant into SC4; its own sequence field
            // (JMP 0, which would loop) must be suppressed during the sneak.
            new W().Alu(AluPass).A(ASarg).Sarg(0x38).Dest(DestSc4)
                .Seq(Sequencer.TypeJmp).Addr(0).Store(cpu, 7);

            int ticks = cpu.Run(10);

            Assert.That(cpu.Regs.Wrf[11], Is.EqualTo(0x38u), "sneak word deposited its constant");
            Assert.That(cpu.State.Mpc, Is.EqualTo((ushort)1), "continued at NEXT target, not the sneak's jump");
            Assert.That(ticks, Is.EqualTo(2), "sneak executes within the NEXT word's tick");
        }

        /// <summary>
        /// Without EXUC the guessed-target word is annulled: no architectural effect.
        /// </summary>
        [Test]
        public void NoExuc_SneakAnnulled()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            new W().Alu(AluFzro).Seq(Sequencer.TypeNext).Addr(7).Store(cpu, 0);
            new W().Alu(AluFzro).Stop().Store(cpu, 1);
            new W().Alu(AluPass).A(ASarg).Sarg(0x38).Dest(DestSc4).Store(cpu, 7);

            cpu.Run(10);

            Assert.That(cpu.Regs.Wrf[11], Is.EqualTo(0u), "annulled sneak must not write");
        }

        /// <summary>
        /// K,1IFZ sets K from the zero flag of the same word's ALU result.
        /// </summary>
        [Test]
        public void Status_K1ifz_TracksZero()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            new W().Alu(AluFzro).Status(3).Seq(Sequencer.TypeNext).Store(cpu, 0);
            new W().Alu(AluPass).A(ASarg).Sarg(5).Dest(24).Status(3).Stop().Store(cpu, 1);

            cpu.Tick();
            Assert.That(cpu.Regs.K, Is.EqualTo(1), "FZRO result is zero");
            cpu.Tick();
            Assert.That(cpu.Regs.K, Is.EqualTo(0), "nonzero result clears K");
        }
    }
}
