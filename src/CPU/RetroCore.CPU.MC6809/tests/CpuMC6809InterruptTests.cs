//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Tests the 6809 interrupt-service pipeline — NMI always serviced,
    /// FIRQ / IRQ honour their CC mask bits, vector fetches are
    /// big-endian, and <c>RTI</c> reverses the frame pushed on entry.
    /// </summary>
    [TestFixture]
    public class CpuMC6809InterruptTests : CpuMC6809TestFixture
    {
        private void SetVector(ushort address, ushort target)
        {
            bus.Memory[address] = (byte)(target >> 8);
            bus.Memory[address + 1] = (byte)(target & 0xFF);
        }

        [Test]
        public void NMI_AlwaysServiced_EvenWithMasksSet()
        {
            SetVector(CpuMC6809.NmiVector, 0x3000);
            cpu.Registers.CC_I = true;
            cpu.Registers.CC_F = true;
            cpu.Registers.S = 0xFF00;
            bus.Memory[cpu.Registers.PC] = 0x12;     // NOP at current PC; NMI checked at instruction boundary.
            bus.Memory[cpu.Registers.PC + 1] = 0x12; // NOP

            cpu.RaiseInterrupt(IrqType.NMI);
            cpu.ExecuteOne(); // the NOP completes during the one-instruction synchronisation delay
            cpu.ExecuteOne(); // NMI recognised

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3000), "NMI must vector to 0xFFFC target.");
            Assert.That(cpu.Registers.CC_I, Is.True, "NMI entry masks IRQ.");
            Assert.That(cpu.Registers.CC_F, Is.True, "NMI entry masks FIRQ.");
            Assert.That(cpu.Registers.CC_E, Is.True, "Entire frame was pushed — E flag set.");
            // Full frame = PC(2) + U(2) + Y(2) + X(2) + DP(1) + B(1) + A(1) + CC(1) = 12 bytes.
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)(0xFF00 - 12)));
        }

        [Test]
        public void IRQ_IgnoredWhenIMasked()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = true;
            bus.Memory[cpu.Registers.PC] = 0x12;

            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.Not.EqualTo((uint)0x3100), "IRQ must be suppressed when CC_I is set.");
        }

        [Test]
        public void IRQ_ServicedWhenIClear_AfterOneInstructionDelay()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false;
            bus.Memory[cpu.Registers.PC] = 0x12;     // NOP — retires during the recognition delay
            bus.Memory[cpu.Registers.PC + 1] = 0x12; // NOP

            cpu.RaiseInterrupt(IrqType.IRQ);

            // The 6809 samples a freshly-asserted IRQ through a one-instruction
            // synchroniser: the boundary it was asserted on only latches it; the
            // pending NOP retires and the IRQ is taken at the FOLLOWING boundary.
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.Not.EqualTo((uint)0x3100), "IRQ must not be taken on the boundary it was asserted.");

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100), "IRQ is serviced one instruction later.");
            Assert.That(cpu.Registers.CC_I, Is.True, "IRQ entry masks IRQ.");
        }

        [Test]
        public void FIRQ_PushesSmallFrameOnly()
        {
            SetVector(CpuMC6809.FirqVector, 0x3200);
            cpu.Registers.CC_F = false;
            cpu.Registers.S = 0xFF00;
            bus.Memory[cpu.Registers.PC] = 0x12;     // NOP — retires during the recognition delay
            bus.Memory[cpu.Registers.PC + 1] = 0x12; // NOP

            cpu.RaiseInterrupt(IrqType.FIRQ);
            cpu.ExecuteOne(); // synchroniser latch + NOP retires
            cpu.ExecuteOne(); // FIRQ taken one instruction later

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3200));
            Assert.That(cpu.Registers.CC_E, Is.False, "FIRQ entry clears E (compact frame).");
            // Compact frame = PC(2) + CC(1) = 3 bytes.
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)(0xFF00 - 3)));
            Assert.That(cpu.Registers.CC_I, Is.True);
            Assert.That(cpu.Registers.CC_F, Is.True);
        }

        [Test]
        public void SWI_AlwaysPushesFullFrameAndMasksIF()
        {
            SetVector(CpuMC6809.SwiVector, 0x3300);
            cpu.Registers.CC_I = false;
            cpu.Registers.CC_F = false;
            cpu.Registers.S = 0xFF00;

            LoadAndExecute(0x3F); // SWI

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3300));
            Assert.That(cpu.Registers.CC_E, Is.True);
            Assert.That(cpu.Registers.CC_I, Is.True);
            Assert.That(cpu.Registers.CC_F, Is.True);
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)(0xFF00 - 12)));
        }

        [Test]
        public void SWI2_DoesNotMaskInterrupts()
        {
            SetVector(CpuMC6809.Swi2Vector, 0x3400);
            cpu.Registers.CC_I = false;
            cpu.Registers.CC_F = false;

            LoadAndExecute(0x10, 0x3F); // SWI2

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3400));
            Assert.That(cpu.Registers.CC_I, Is.False);
            Assert.That(cpu.Registers.CC_F, Is.False);
        }

        [Test]
        public void SWI3_VectorsTo0xFFF2()
        {
            SetVector(CpuMC6809.Swi3Vector, 0x3500);
            LoadAndExecute(0x11, 0x3F); // SWI3
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3500));
        }

        [Test]
        public void RTI_RestoresFullFrameWhenESet()
        {
            // Build an E-flagged frame on the stack: CC, A, B, DP, X, Y, U, PC (top of frame == CC).
            cpu.Registers.S = 0xFF00 - 12;
            ushort sp = cpu.Registers.S;
            bus.Memory[sp + 0] = (byte)CCFlags.E; // CC with E set
            bus.Memory[sp + 1] = 0xAA;            // A
            bus.Memory[sp + 2] = 0xBB;            // B
            bus.Memory[sp + 3] = 0xCC;            // DP
            bus.Memory[sp + 4] = 0x11; bus.Memory[sp + 5] = 0x22; // X
            bus.Memory[sp + 6] = 0x33; bus.Memory[sp + 7] = 0x44; // Y
            bus.Memory[sp + 8] = 0x55; bus.Memory[sp + 9] = 0x66; // U
            bus.Memory[sp + 10] = 0x07; bus.Memory[sp + 11] = 0x77; // PC = 0x0777

            LoadAndExecute(0x3B); // RTI

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAA));
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0xBB));
            Assert.That(cpu.Registers.DP, Is.EqualTo((byte)0xCC));
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0x1122));
            Assert.That(cpu.Registers.Y, Is.EqualTo((ushort)0x3344));
            Assert.That(cpu.Registers.U, Is.EqualTo((ushort)0x5566));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0777));
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)0xFF00));
        }

        [Test]
        public void RTI_RestoresSmallFrameWhenEClear()
        {
            cpu.Registers.S = 0xFF00 - 3;
            ushort sp = cpu.Registers.S;
            bus.Memory[sp + 0] = 0x00;  // CC with E clear
            bus.Memory[sp + 1] = 0x08; bus.Memory[sp + 2] = 0x88; // PC

            LoadAndExecute(0x3B);

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0888));
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)0xFF00));
        }

        [Test]
        public void HaltLine_FreezesCpuAtInstructionBoundary()
        {
            // Two NOPs at PC. With HALT asserted the CPU must not fetch either —
            // PC stays put and every ExecuteOne is a 1-cycle idle.
            uint startPc = cpu.Registers.PC;
            bus.Memory[startPc] = 0x12;     // NOP
            bus.Memory[startPc + 1] = 0x12; // NOP

            cpu.HaltLine = true;

            int cycles = cpu.ExecuteOne();
            Assert.That(cycles, Is.EqualTo(1), "halted CPU consumes one idle cycle.");
            Assert.That(cpu.Registers.PC, Is.EqualTo(startPc), "PC must not advance while halted.");

            // A second tick stays frozen too.
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo(startPc));

            // Releasing the line resumes execution — the first NOP retires.
            cpu.HaltLine = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(startPc + 1)),
                "releasing HALT lets the next instruction retire.");
        }

        [Test]
        public void HaltLine_DefersMaskableInterrupt()
        {
            // IRQ must not be serviced while HALT is asserted — the latch persists
            // and is honoured once the line releases (real 6809 tri-states the bus
            // on HALT and defers IRQ/FIRQ; NMI is latched for later).
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false;
            uint startPc = cpu.Registers.PC;
            bus.Memory[startPc] = 0x12; // NOP

            bus.Memory[startPc + 1] = 0x12; // NOP after the one at startPc

            cpu.HaltLine = true;
            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo(startPc),
                "IRQ must be deferred while halted — PC stays put.");

            // The interrupt synchroniser is frozen during HALT; once the line
            // releases it resumes, so the pending NOP retires and the IRQ is
            // recognised one instruction later.
            cpu.HaltLine = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(startPc + 1)),
                "the NOP retires as the synchroniser re-latches the deferred IRQ.");

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100),
                "the deferred IRQ is serviced one instruction after HALT releases.");
        }

        [Test]
        public void SYNC_WaitsForUnmaskedInterrupt()
        {
            // First execute — SYNC enters wait mode.
            LoadAndExecute(0x13);
            Assert.That(cpu.Registers.WaitingForSync, Is.True);

            // Without an interrupt latched, further ticks stay idle.
            int cycles = cpu.ExecuteOne();
            Assert.That(cpu.Registers.WaitingForSync, Is.True);
            Assert.That(cycles, Is.EqualTo(1));

            // Raising IRQ wakes the CPU.
            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.WaitingForSync, Is.False);
        }
    }
}
