//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Validation of the RDY input pin (<see cref="CpuMOS6502.SetRdy"/>): while RDY
    /// is held low the CPU stalls — used by the C64 VIC-II to steal cycles during a
    /// bad line. Each <c>ExecuteOne</c> call while stalled must consume one cycle and
    /// retire no instruction; releasing RDY must resume normal execution.
    /// </summary>
    [TestFixture]
    public class Cpu6502RdyTests : Cpu6502TestFixture
    {
        // A tiny program at $1000: NOP; NOP; JMP $1000 (so PC keeps advancing).
        private void LoadNopLoop()
        {
            Bus.Load(0x1000, 0xEA, 0xEA, 0x4C, 0x00, 0x10);
            Cpu.Registers.State.PC = 0x1000;
        }

        [Test]
        public void Rdy_ReleasedByDefault()
        {
            Assert.That(Cpu.Rdy, Is.True, "RDY should be released after reset");
        }

        [Test]
        public void RdyLow_StallsCpu_NoInstructionRetired()
        {
            LoadNopLoop();
            ushort pcBefore = (ushort)Cpu.Registers.State.PC;

            Cpu.SetRdy(false);
            int cycles = Cpu.ExecuteOne();

            Assert.That(cycles, Is.EqualTo(1), "a stalled step consumes one cycle");
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(pcBefore), "PC must not advance while stalled");
        }

        [Test]
        public void RdyLow_ThenReleased_ResumesExecution()
        {
            LoadNopLoop();
            ushort pcStart = (ushort)Cpu.Registers.State.PC;

            // Stall for several cycles — PC frozen the whole time.
            Cpu.SetRdy(false);
            for (int i = 0; i < 10; i++) Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo(pcStart), "PC frozen during the stall");

            // Release RDY — the next step retires the first NOP and advances PC.
            Cpu.SetRdy(true);
            Cpu.ExecuteOne();
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)(pcStart + 1)), "execution resumes after RDY high");
        }

        [Test]
        public void RdyLow_DoesNotServiceInterrupts()
        {
            LoadNopLoop();

            // Arrange an IRQ vector and enable IRQ.
            Bus.Load(0xFFFE, 0x00, 0x20);     // IRQ vector -> $2000
            Cpu.Registers.State.I = false;    // IRQ enabled (I flag clear)

            Cpu.SetRdy(false);
            Cpu.RaiseInterrupt(IrqType.IRQ);
            Cpu.ExecuteOne();

            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x1000),
                "a stalled CPU must not vector to the IRQ handler");
        }
    }
}
