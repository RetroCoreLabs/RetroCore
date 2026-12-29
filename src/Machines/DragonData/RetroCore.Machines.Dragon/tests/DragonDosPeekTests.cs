//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;
using RetroCore.Machines.Dragon.Cartridge;
using RetroCore.Machines.Dragon.Floppy;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Looking at the DragonDOS registers in the debugger's memory window leaves the disk controller
    /// as it was.
    /// </summary>
    [TestFixture]
    [Category("DragonDOS")]
    public class DragonDosPeekTests
    {
        /// <summary>
        /// A read of the WD2797's status register takes its interrupt line down (WD279X data sheet,
        /// "INTERRUPTS": the line is reset by reading the status register). A look must not: a program
        /// stopped in the debugger would lose the NMI it waits for.
        /// </summary>
        [Test]
        public void ALookAtTheStatusRegister_LeavesTheInterruptUp()
        {
            DragonDosFloppyController controller = new DragonDosFloppyController();
            bool nmi = false;
            controller.OnNmi += level => nmi = level;
            controller.WriteByte(0xFF48, 0x24);   // motor on, NMI on, drive 0
            controller.WriteByte(0xFF40, 0x00);   // Restore: raises the interrupt when it is done
            controller.Clock(new SchedulerTick(2_000_000_000, 0));
            Assert.That(nmi, Is.True, "the controller has raised its interrupt");

            byte seen = ((IMemoryDevice)controller).PeekByte(0xFF40);

            Assert.That(nmi, Is.True, "the interrupt is still up after a look");
            Assert.That(controller.ReadByte(0xFF40), Is.EqualTo(seen), "a look shows what the program reads");
            Assert.That(nmi, Is.False, "the program's read takes the interrupt down");
        }

        /// <summary>
        /// The same through the machine, with the windows of the debugger: the memory and watch windows
        /// read through <see cref="CpuBase.ReadByteForDebugger"/>, the disassembly window decodes the
        /// registers as if they were code.
        /// </summary>
        /// <param name="disassembly">
        /// True for the disassembly window.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void TheDebuggersWindowsOnTheStatusRegister_LeaveTheInterruptUp(bool disassembly)
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            Dragon32Machine machine = new Dragon32Machine();
            byte[] rom = new byte[8 * 1024];
            rom[0] = 0x7E;
            machine.Storage.Mount("cart", 0, new MemoryStream(rom), "DragonDOS.rom", true);
            DragonDosFloppyController controller = ((DragonDosCartridge)machine.InstalledCartridge!).FloppyController;
            bool nmi = false;
            controller.OnNmi += level => nmi = level;
            machine.Bus.WriteMemory(0xFF48, 0x24);
            machine.Bus.WriteMemory(0xFF40, 0x00);
            controller.Clock(new SchedulerTick(2_000_000_000, 0));
            Assert.That(nmi, Is.True, "the controller has raised its interrupt");

            if (disassembly) DisassemblyWindow.Build(machine.Cpu, 0xFF40, 2, 4, 0);
            else machine.Cpu.ReadByteForDebugger(0xFF40);

            Assert.That(nmi, Is.True, "the interrupt is still up after a look");
            machine.Bus.ReadMemory(0xFF40);
            Assert.That(nmi, Is.False, "the program's read takes the interrupt down");
        }

        /// <summary>
        /// The control register at $FF48 shows the same byte to a look and to a read.
        /// </summary>
        [Test]
        public void ALookAtTheControlRegister_ShowsTheByteWritten()
        {
            DragonDosFloppyController controller = new DragonDosFloppyController();
            controller.WriteByte(0xFF48, 0x26);
            Assert.That(((IMemoryDevice)controller).PeekByte(0xFF48), Is.EqualTo(0x26));
        }
    }
}
