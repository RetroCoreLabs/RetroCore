//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Validation of the two R65C22 VIAs: bus-forwarded register access (including the
    /// <c>$70</c> mirror), the <c>$F800</c>/<c>$F880</c> placement, and the wired-OR of both
    /// VIA IRQ outputs onto the 65C02 IRQ line.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdViaTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        // VIA register offsets (low nibble): RB=0, RA=1, DDRB=2, DDRA=3.
        private const uint Via0Ddra = 0xF803;
        private const uint Via0DdraMirror = 0xF813; // $70 mirror folds back to $F803
        private const uint Via1Ddra = 0xF883;

        [Test]
        public void Via0_RegisterAccess_ThroughBus()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Bus.WriteMemory(Via0Ddra, 0xAA);
            Assert.That(machine.Bus.ReadMemory(Via0Ddra), Is.EqualTo(0xAA));
        }

        [Test]
        public void Via0_Mirror_FoldsBackToSameRegister()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Bus.WriteMemory(Via0DdraMirror, 0x5C);
            // The mirrored write must be visible at the canonical register address.
            Assert.That(machine.Bus.ReadMemory(Via0Ddra), Is.EqualTo(0x5C));
        }

        [Test]
        public void Via1_IsDecodedAt_F880()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Bus.WriteMemory(Via1Ddra, 0x33);
            Assert.That(machine.Bus.ReadMemory(Via1Ddra), Is.EqualTo(0x33));
            // VIA0 must be independent — its DDRA is untouched.
            Assert.That(machine.Bus.ReadMemory(Via0Ddra), Is.Not.EqualTo(0x33));
        }

        [Test]
        public void Via0_Irq_AssertsCpuIrqLine()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            // Enable the Timer-1 interrupt in IER, then force the IFR flag — the VIA asserts its
            // IRQ output, which the machine wires onto the 65C02 IRQ latch.
            machine.Via0.WriteByte(0xF80E, 0x80 | (byte)IrqFlags.Timer1); // IER: set Timer1
            machine.Via0.TriggerIrq(IrqFlags.Timer1);

            Assert.That(machine.Cpu65C02.CpuRegisters!.ReadIrqFlag(IrqType.IRQ), Is.True,
                "A VIA0 interrupt must assert the CPU IRQ line.");
        }

        /// <summary>
        /// A read of the VIA's timer 1 counter takes its interrupt away (R6522 data sheet, IFR bit 6).
        /// The memory, watch and disassembly windows on that address must leave it up.
        /// </summary>
        /// <param name="disassembly">
        /// True for the disassembly window, false for the memory and watch windows, which both read
        /// through <see cref="CpuBase.ReadByteForDebugger"/>.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ADebuggersLookAtVia0_LeavesTheInterruptUp(bool disassembly)
        {
            const uint timer1CounterLow = 0xF804;
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Via0.WriteByte(0xF80E, 0x80 | (byte)IrqFlags.Timer1);
            machine.Via0.TriggerIrq(IrqFlags.Timer1);

            if (disassembly) DisassemblyWindow.Build(machine.Cpu65C02, timer1CounterLow, 4, 4, 0);
            else machine.Cpu65C02.ReadByteForDebugger(timer1CounterLow);

            Assert.That(machine.Cpu65C02.CpuRegisters!.ReadIrqFlag(IrqType.IRQ), Is.True, "after a look");
            machine.Bus.ReadMemory(timer1CounterLow);
            Assert.That(machine.Cpu65C02.CpuRegisters!.ReadIrqFlag(IrqType.IRQ), Is.False, "after the program's read");
        }

        [Test]
        public void ViaIrq_Releases_WhenBothDeassert()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            machine.Via1.WriteByte(0xF88E, 0x80 | (byte)IrqFlags.Timer1); // VIA1 IER: Timer1
            machine.Via1.TriggerIrq(IrqFlags.Timer1);
            Assert.That(machine.Cpu65C02.CpuRegisters!.ReadIrqFlag(IrqType.IRQ), Is.True);

            // Acknowledge by clearing the IFR flag (write 1 to the IFR bit) → IRQ output releases.
            machine.Via1.WriteByte(0xF88D, (byte)IrqFlags.Timer1); // IFR: clear Timer1
            Assert.That(machine.Cpu65C02.CpuRegisters!.ReadIrqFlag(IrqType.IRQ), Is.False,
                "The CPU IRQ line must release when both VIAs deassert.");
        }
    }
}
