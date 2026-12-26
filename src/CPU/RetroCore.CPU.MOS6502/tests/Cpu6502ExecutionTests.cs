//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// End-to-end execution tests — load a short program into flat RAM, run
    /// <see cref="CpuMOS6502.ExecuteOne"/> one or more times, and verify the final
    /// register / memory state. Exercises the full pipeline (fetch → address-mode
    /// resolution → fetch byte → dispatch → store → cycle accounting).
    /// </summary>
    [TestFixture]
    public class Cpu6502ExecutionTests : Cpu6502TestFixture
    {
        [Test]
        public void LDA_Immediate_LoadsAccumulator_UpdatesFlags()
        {
            // LDA #$42
            Bus.Load(0x8000, 0xA9, 0x42);
            Cpu.Registers.State.PC = 0x8000;

            int cycles = Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(Cpu.Registers.Z, Is.False);
            Assert.That(Cpu.Registers.N, Is.False);
            // LDA Immediate takes 2 cycles (MOS datasheet; every SingleStepTests/65x02 vector for
            // $A9). This test used to expect 3, pinning a handler that added a cycle the chip never
            // spends (corrected 2026-11-01).
            Assert.That(cycles, Is.EqualTo(2));
            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8002u));
        }

        [Test]
        public void LDA_ZeroPage_ReadsFromMemory()
        {
            // LDA $42 ; target byte at $0042 = $5A
            Bus.Memory[0x0042] = 0x5A;
            Bus.Load(0x8000, 0xA5, 0x42);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void LDA_ZeroValue_SetsZFlag()
        {
            Bus.Load(0x8000, 0xA9, 0x00);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.Z, Is.True);
            Assert.That(Cpu.Registers.N, Is.False);
        }

        [Test]
        public void LDA_NegativeValue_SetsNFlag()
        {
            Bus.Load(0x8000, 0xA9, 0x80);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.N, Is.True);
            Assert.That(Cpu.Registers.Z, Is.False);
        }

        [Test]
        public void STA_Absolute_WritesToMemory()
        {
            // STA $1234
            Bus.Load(0x8000, 0x8D, 0x34, 0x12);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x42;

            Cpu.ExecuteOne();

            Assert.That(Bus.Memory[0x1234], Is.EqualTo((byte)0x42));
        }

        [Test]
        public void ADC_Immediate_AddsWithCarry_SetsFlags()
        {
            // CLC ; ADC #$10 ; start A=$30 → expect A=$40, C=0, V=0
            Bus.Load(0x8000, 0x18, 0x69, 0x10);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x30;

            Cpu.ExecuteOne();   // CLC
            Cpu.ExecuteOne();   // ADC #$10

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x40));
            Assert.That(Cpu.Registers.C, Is.False);
            Assert.That(Cpu.Registers.V, Is.False);
            Assert.That(Cpu.Registers.Z, Is.False);
        }

        [Test]
        public void ADC_Overflow_SetsVFlag()
        {
            // CLC ; ADC #$50 with A=$50 → signed overflow → V=1
            Bus.Load(0x8000, 0x18, 0x69, 0x50);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x50;

            Cpu.ExecuteOne();   // CLC
            Cpu.ExecuteOne();   // ADC #$50

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0xA0));
            Assert.That(Cpu.Registers.V, Is.True);
            Assert.That(Cpu.Registers.N, Is.True);
        }

        [Test]
        public void SBC_Immediate_SubtractsWithBorrow()
        {
            // SEC ; SBC #$10 with A=$30 → A=$20, C=1 (no borrow)
            Bus.Load(0x8000, 0x38, 0xE9, 0x10);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.A = 0x30;

            Cpu.ExecuteOne();   // SEC
            Cpu.ExecuteOne();   // SBC #$10

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x20));
            Assert.That(Cpu.Registers.C, Is.True, "No borrow — C stays set.");
        }

        [Test]
        public void AND_Immediate_MasksAccumulator()
        {
            // LDA #$F0 ; AND #$0F → A=$00, Z=1
            Bus.Load(0x8000, 0xA9, 0xF0, 0x29, 0x0F);
            Cpu.Registers.State.PC = 0x8000;

            Cpu.ExecuteOne();   // LDA
            Cpu.ExecuteOne();   // AND

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.Z, Is.True);
        }

        [Test]
        public void INX_Increments_WrapsAtFF()
        {
            // INX with X=$FF → X=$00, Z=1
            Bus.Load(0x8000, 0xE8);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.X = 0xFF;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.X, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.Z, Is.True);
        }

        [Test]
        public void BEQ_TakenBranch_AdvancesPCByOffset_ChargesExtraCycle()
        {
            // BEQ +2 with Z=1 → PC = 0x8000 + 2 (opcode + operand) + 2 (offset) = 0x8004
            Bus.Load(0x8000, 0xF0, 0x02);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.Z = true;

            int cycles = Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8004u));
            Assert.That(cycles, Is.EqualTo(3), "Taken branch in same page costs 2 (base) + 1 (taken) cycles.");
        }

        [Test]
        public void BEQ_NotTaken_FallsThrough()
        {
            Bus.Load(0x8000, 0xF0, 0x02);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.Z = false;

            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8002u), "Not-taken branch falls through to the next instruction.");
        }

        [Test]
        public void JSR_RTS_RoundTrip_ReturnsToCallerAdvancedByOne()
        {
            // JSR $9000 at $8000; subroutine at $9000 is RTS ($60). After RTS the
            // return PC should be $8003 (byte after the 3-byte JSR).
            Bus.Load(0x8000, 0x20, 0x00, 0x90);
            Bus.Load(0x9000, 0x60);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.SP = 0xFF;

            Cpu.ExecuteOne();   // JSR
            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x9000u));
            Assert.That(Cpu.Registers.SP, Is.EqualTo((byte)0xFD));

            Cpu.ExecuteOne();   // RTS

            Assert.That(Cpu.Registers.PC, Is.EqualTo(0x8003u));
            Assert.That(Cpu.Registers.SP, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void PHA_PLA_RoundTrip()
        {
            Bus.Load(0x8000, 0xA9, 0x42, 0x48, 0xA9, 0x00, 0x68);
            Cpu.Registers.State.PC = 0x8000;
            Cpu.Registers.State.SP = 0xFF;

            Cpu.ExecuteOne();   // LDA #$42
            Cpu.ExecuteOne();   // PHA
            Cpu.ExecuteOne();   // LDA #$00
            Cpu.ExecuteOne();   // PLA

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(Cpu.Registers.SP, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void FullRegisterTransferChain_TAX_TXA_TAY_TYA()
        {
            // LDA #$55 ; TAX ; LDA #$00 ; TXA ; TAY ; LDA #$FF ; TYA
            Bus.Load(0x8000, 0xA9, 0x55, 0xAA, 0xA9, 0x00, 0x8A, 0xA8, 0xA9, 0xFF, 0x98);
            Cpu.Registers.State.PC = 0x8000;

            for (int i = 0; i < 7; i++) Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x55));
            Assert.That(Cpu.Registers.X, Is.EqualTo((byte)0x55));
            Assert.That(Cpu.Registers.Y, Is.EqualTo((byte)0x55));
        }

        [Test]
        public void StoppedCpu_ReturnsOneCycle_DoesNotRetire()
        {
            Cpu.Registers.State.stopMode = RetroCore.CPU.Base.StopMode.STOP;
            long instrBefore = Cpu.TotalInstructionsExecuted;

            int cycles = Cpu.ExecuteOne();

            Assert.That(cycles, Is.EqualTo(1));
            Assert.That(Cpu.TotalInstructionsExecuted, Is.EqualTo(instrBefore),
                "A stopped CPU must not retire instructions.");
        }
    }
}
