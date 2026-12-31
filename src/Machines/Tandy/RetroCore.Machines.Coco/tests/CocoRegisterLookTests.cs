//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Coco.Keyboard;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Looking at the registers of the Color Computer with the chip tools must not change the machine.
    /// </summary>
    [TestFixture]
    public class CocoRegisterLookTests
    {
        /// <summary>
        /// A read of the keyboard port counts as a scan and moves the queue of typed keys on. A look at it must not.
        /// </summary>
        /// <param name="coco3">
        /// True for the Color Computer 3, false for the Color Computer 2.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ALookAtTheKeyboardPort_LeavesTheTypedKeys(bool coco3)
        {
            RetroCore.Testing.TestRoms.Require(coco3 ? typeof(Coco3Machine) : typeof(Coco2Machine));
            RetroCore.SystemBus.SystemBus bus;
            CocoKeyboardMatrix keyboard;
            if (coco3)
            {
                Coco3Machine machine = new Coco3Machine();
                bus = (RetroCore.SystemBus.SystemBus)machine.Bus;
                keyboard = machine.Keyboard;
            }
            else
            {
                Coco2Machine machine = new Coco2Machine();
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
    }
}
