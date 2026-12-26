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
    /// Exercises the 6809 interrupt-recognition synchroniser — the one-instruction
    /// delay between a peripheral asserting NMI / IRQ / FIRQ and the CPU acting on it
    /// (modelled with a delayed flip-flop over the pending-line bitmask, following
    /// the datasheet interrupt timing; the reference VCC <c>mc6809.cpp</c> core
    /// differs only in letting NMI skip the delay).
    ///
    /// Contract locked in here:
    ///  - A freshly-asserted NMI / IRQ / FIRQ is recognised on the FOLLOWING
    ///    instruction boundary, never the one it was asserted on; one instruction
    ///    always retires in between (MC6809 datasheet page 9 footnote: "One cycle is
    ///    required for synchronization before these interrupts are recognized. The
    ///    pending interrupt(s) will not be serviced until completion of the current
    ///    instruction unless a SYNC or CWAI condition is present.").
    ///  - An NMI that arrives while the CPU is halted is held ("latched for later
    ///    response", datasheet page 6) and the instruction after the halt completes
    ///    before it is serviced.
    ///  - Any line raised while parked in SYNC / CWAI latches immediately, so it is
    ///    recognised on the very next step.
    ///  - The CC mask is sampled live: ORCC during the delay window suppresses a
    ///    pending IRQ; ANDCC re-enables a still-pending one.
    ///  - A serviced line does not re-fire on its own until re-raised (latch model).
    /// </summary>
    [TestFixture]
    public class MC6809InterruptLatchTests : CpuMC6809TestFixture
    {
        private void SetVector(ushort address, ushort target)
        {
            bus.Memory[address] = (byte)(target >> 8);
            bus.Memory[address + 1] = (byte)(target & 0xFF);
        }

        // ── IRQ / FIRQ one-instruction delay ─────────────────────────────────

        [Test]
        public void Irq_NotRecognisedOnAssertionBoundary_ServicedOneInstructionLater()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x12;     // NOP
            bus.Memory[start + 1] = 0x12; // NOP

            cpu.RaiseInterrupt(IrqType.IRQ);

            // Boundary the IRQ was asserted on only latches it — the NOP retires.
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 1)), "the pending instruction retires during the recognition delay.");

            // Next boundary: the IRQ is taken.
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100), "IRQ serviced one instruction after assertion.");
        }

        [Test]
        public void Firq_NotRecognisedOnAssertionBoundary_ServicedOneInstructionLater()
        {
            SetVector(CpuMC6809.FirqVector, 0x3200);
            cpu.Registers.CC_F = false;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x12;
            bus.Memory[start + 1] = 0x12;

            cpu.RaiseInterrupt(IrqType.FIRQ);

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 1)));

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3200));
        }

        // ── NMI goes through the same synchroniser ───────────────────────────

        [Test]
        public void Nmi_NotRecognisedOnAssertionBoundary_ServicedOneInstructionLater()
        {
            SetVector(CpuMC6809.NmiVector, 0x3000);
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x12;     // NOP — completes first
            bus.Memory[start + 1] = 0x12; // NOP

            cpu.RaiseInterrupt(IrqType.NMI);

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 1)), "the pending instruction completes during the synchronisation delay.");

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3000), "NMI serviced one instruction after assertion.");
        }

        [Test]
        public void Nmi_RaisedWhileHalted_InstructionAfterTheHaltCompletesFirst()
        {
            // The CoCo Disk BASIC HALT-mode read: the CPU halts after LDB $FF4B reads
            // the last byte; the controller's end-of-command signal releases HALT and
            // raises NMI together. The STB that stores the byte must run before the NMI.
            SetVector(CpuMC6809.NmiVector, 0x3000);
            cpu.Registers.S = 0xFF00;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x86; bus.Memory[start + 1] = 0x5A;     // LDA #$5A
            bus.Memory[start + 2] = 0xB7; bus.Memory[start + 3] = 0x40; // STA $4000
            bus.Memory[start + 4] = 0x00;
            bus.Memory[start + 5] = 0x12;                               // NOP

            cpu.ExecuteOne();                      // LDA
            cpu.HaltLine = true;
            int idle = cpu.ExecuteOne();           // halted: nothing fetched
            Assert.That(idle, Is.EqualTo(1));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 2)), "PC holds while halted.");

            cpu.RaiseInterrupt(IrqType.NMI);       // arrives during the halt
            cpu.ExecuteOne();                      // still halted
            cpu.HaltLine = false;

            cpu.ExecuteOne();                      // STA completes first
            Assert.That(bus.Memory[0x4000], Is.EqualTo((byte)0x5A), "the instruction after the halt stored its byte.");
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 5)));

            cpu.ExecuteOne();                      // then the NMI is taken
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3000), "NMI serviced after that instruction.");
        }

        // ── Mask interaction across the delay window ─────────────────────────

        [Test]
        public void Orcc_DuringDelayWindow_SuppressesPendingIrq()
        {
            // IRQ is asserted while unmasked, but ORCC sets the I mask before the
            // synchroniser promotes the line to the serviced stage — so the IRQ is
            // held off, exactly the window NitrOS-9 relies on.
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x1A; bus.Memory[start + 1] = 0x10; // ORCC #$10 (set I)
            bus.Memory[start + 2] = 0x12;                            // NOP
            bus.Memory[start + 3] = 0x12;                            // NOP

            cpu.RaiseInterrupt(IrqType.IRQ);

            cpu.ExecuteOne(); // ORCC executes (latch happened with Q still 0) → I now set
            cpu.ExecuteOne(); // Q now shows IRQ, but I is masked → not serviced
            Assert.That(cpu.Registers.PC, Is.Not.EqualTo((uint)0x3100), "ORCC masked the IRQ before it was recognised.");
            Assert.That(cpu.Registers.CC_I, Is.True);
        }

        [Test]
        public void MaskedIrq_StaysPending_ThenServicedAfterAndccClearsMask()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = true; // start masked
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x12;                                // NOP
            bus.Memory[start + 1] = 0x1C; bus.Memory[start + 2] = 0xEF; // ANDCC #$EF (clear I)
            bus.Memory[start + 3] = 0x12;                            // NOP

            cpu.RaiseInterrupt(IrqType.IRQ);

            cpu.ExecuteOne(); // NOP — masked, pending
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 1)));
            Assert.That(cpu.Registers.PC, Is.Not.EqualTo((uint)0x3100), "must stay pending while I masked.");

            cpu.ExecuteOne(); // ANDCC clears I (still not serviced on this boundary)
            cpu.ExecuteOne(); // I now clear, line already latched → serviced
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100), "IRQ serviced once I is cleared.");
        }

        // ── Level/latch model: no spontaneous re-fire ────────────────────────

        [Test]
        public void ServicedIrq_DoesNotRefireUntilReRaised()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false;
            cpu.Registers.S = 0xFF00;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x12; bus.Memory[start + 1] = 0x12;

            // Service the IRQ.
            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100), "IRQ serviced.");

            // RTI back. Put a small frame so RTI lands somewhere harmless (E clear).
            // The IRQ handler entry masked I; clear it again so a re-fire WOULD be
            // visible if the latch model were wrong.
            cpu.Registers.CC_I = false;
            bus.Memory[0x3100] = 0x12; // NOP
            bus.Memory[0x3101] = 0x12; // NOP

            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3102), "no spontaneous re-fire — line was consumed on service.");

            // Re-raising fires again.
            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne(); // latch
            cpu.ExecuteOne(); // serviced
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100), "re-raised IRQ is serviced again.");
        }

        // ── SYNC ─────────────────────────────────────────────────────────────

        [Test]
        public void Sync_StaysIdleUntilAnyLineAsserts()
        {
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x13; // SYNC

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.WaitingForSync, Is.True);

            int cycles = cpu.ExecuteOne();
            Assert.That(cpu.Registers.WaitingForSync, Is.True, "still idle without an interrupt.");
            Assert.That(cycles, Is.EqualTo(1));
        }

        [Test]
        public void Sync_MaskedInterrupt_WakesButDoesNotVector()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = true; // IRQ masked
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x13;     // SYNC
            bus.Memory[start + 1] = 0x12; // NOP after SYNC

            cpu.ExecuteOne(); // enter SYNC wait
            cpu.ExecuteOne(); // idle

            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne(); // wakes; masked → resumes at the instruction after SYNC

            Assert.That(cpu.Registers.WaitingForSync, Is.False, "a masked interrupt still wakes SYNC.");
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 2)), "execution resumes after SYNC.");
            Assert.That(cpu.Registers.PC, Is.Not.EqualTo((uint)0x3100), "masked interrupt is not vectored.");
        }

        [Test]
        public void Sync_UnmaskedInterrupt_WakesAndVectors()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false; // IRQ enabled
            cpu.Registers.S = 0xFF00;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x13; // SYNC

            cpu.ExecuteOne(); // enter SYNC wait
            cpu.ExecuteOne(); // idle

            cpu.RaiseInterrupt(IrqType.IRQ);
            cpu.ExecuteOne(); // wakes + vectors (immediate latch because parked in SYNC)

            Assert.That(cpu.Registers.WaitingForSync, Is.False);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100), "unmasked interrupt vectors out of SYNC.");
        }

        // ── CWAI — pre-pushed frame, served via the same immediate-latch path ─

        [Test]
        public void Cwai_PrePushesFrame_ThenServicesArrivingInterruptWithoutDoublePush()
        {
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = true; // masked before CWAI
            cpu.Registers.S = 0xFF00;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x3C; bus.Memory[start + 1] = 0xEF; // CWAI #$EF (clear I)

            cpu.ExecuteOne(); // CWAI: clear I, push full frame, enter wait
            Assert.That(cpu.Registers.WaitingForCwai, Is.True);
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)(0xFF00 - 12)), "CWAI pushes the entire frame up front.");

            cpu.RaiseInterrupt(IrqType.IRQ); // immediate latch (parked in CWAI)
            cpu.ExecuteOne();                // serviced — handler skips the push

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3100));
            Assert.That(cpu.Registers.WaitingForCwai, Is.False);
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)(0xFF00 - 12)), "no second frame pushed on service.");
        }

        // ── NMI priority over a simultaneously-pending IRQ ───────────────────

        [Test]
        public void Nmi_TakesPriorityOverPendingIrq()
        {
            SetVector(CpuMC6809.NmiVector, 0x3000);
            SetVector(CpuMC6809.IrqVector, 0x3100);
            cpu.Registers.CC_I = false;
            ushort start = (ushort)cpu.Registers.PC;
            bus.Memory[start] = 0x12;
            bus.Memory[start + 1] = 0x12;

            cpu.RaiseInterrupt(IrqType.IRQ); // both through the synchroniser
            cpu.RaiseInterrupt(IrqType.NMI);
            cpu.ExecuteOne();                // the NOP completes during the delay
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(start + 1)));
            cpu.ExecuteOne();                // both recognised; NMI wins

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x3000), "NMI is serviced before the pending IRQ.");
        }
    }
}
