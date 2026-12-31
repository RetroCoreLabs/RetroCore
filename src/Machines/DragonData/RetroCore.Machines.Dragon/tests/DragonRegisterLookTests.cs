//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Dragon.Cartridge;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The registers of the Dragon and its cartridges as the chip tools show them. Looking must not change the machine.
    /// </summary>
    [TestFixture]
    public class DragonRegisterLookTests
    {
        /// <summary>
        /// A read of the keyboard port counts as a scan and moves the queue of typed keys on. A look at it must not.
        /// </summary>
        /// <param name="dragon64">
        /// True for the Dragon 64.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ALookAtTheKeyboardPort_LeavesTheTypedKeys(bool dragon64)
        {
            RetroCore.Testing.TestRoms.Require(dragon64 ? typeof(Dragon64Machine) : typeof(Dragon32Machine));
            RetroCore.SystemBus.SystemBus bus;
            RetroCore.Machines.Dragon.Keyboard.DragonKeyboardMatrix keyboard;
            if (dragon64)
            {
                Dragon64Machine machine = new Dragon64Machine();
                bus = (RetroCore.SystemBus.SystemBus)machine.Bus;
                keyboard = machine.Keyboard;
            }
            else
            {
                Dragon32Machine machine = new Dragon32Machine();
                bus = (RetroCore.SystemBus.SystemBus)machine.Bus;
                keyboard = machine.Keyboard;
            }
            bus.WriteMemory(0xFF01, 0x04);   // the port, not its direction
            keyboard.QueueText("A");
            int queued = keyboard.QueuedCount;

            for (int i = 0; i < 200; i++) bus.PeekMemory(0xFF00);
            Assert.That(keyboard.QueuedCount, Is.EqualTo(queued), "a look leaves the queue");

            for (int i = 0; i < 200; i++) bus.ReadMemory(0xFF00);
            Assert.That(keyboard.QueuedCount, Is.LessThan(queued), "a read takes the key");
        }

        /// <summary>
        /// The write-only registers of the MOOH show what was written, though a program reads $FF.
        /// </summary>
        [Test]
        public void Mooh_WriteOnlyRegisters_ShowWhatWasWritten()
        {
            MoohDat dat = new MoohDat();
            dat.WriteByte(0xFF90, 0x48);
            dat.WriteByte(0xFF91, 0x01);
            dat.WriteByte(0xFFA3, 0x12);
            MoohRomBank bank = new MoohRomBank(new byte[0x2000]);
            bank.WriteByte(0xFF64, 0x0A);

            Assert.That(((IMemoryDevice)dat).PeekByte(0xFF90), Is.EqualTo(0x48));
            Assert.That(((IMemoryDevice)dat).PeekByte(0xFF91), Is.EqualTo(0x01));
            Assert.That(((IMemoryDevice)dat).PeekByte(0xFFA3), Is.EqualTo(0x12));
            Assert.That(((IMemoryDevice)bank).PeekByte(0xFF64), Is.EqualTo(0x0A));
            Assert.That(dat.ReadByte(0xFF90), Is.EqualTo(0xFF));
        }
    }
}
