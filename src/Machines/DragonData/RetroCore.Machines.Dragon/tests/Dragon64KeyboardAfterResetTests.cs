//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using RetroCore.Machines.Dragon;

using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Verifies typed input still reaches the Dragon 64 keyboard matrix after soft and cold resets —
    /// the exact path the host uses (MachineInputHelper.InjectLive → QueueChar).
    /// </summary>
    [TestFixture]
    public sealed class Dragon64KeyboardAfterResetTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
            DragonTestRoms.DragonDos(typeof(Dragon64Machine));
        }

        /// <summary>
        /// Injecting a character on a freshly-reset machine queues it on the matrix.
        /// </summary>
        [Test]
        public void InjectLive_AfterReset_QueuesChar()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();

            bool injected = MachineInputHelper.InjectLive(machine, 'A');

            Assert.That(injected, Is.True, "InjectLive returned false");
            Assert.That(machine.Keyboard.QueuedCount, Is.GreaterThan(0), "char not queued after soft reset");
        }

        /// <summary>
        /// Injecting a character after a cold reset (cartridge insert path) still queues it.
        /// </summary>
        [Test]
        public void InjectLive_AfterColdReset_QueuesChar()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            machine.ColdReset();

            bool injected = MachineInputHelper.InjectLive(machine, 'B');

            Assert.That(injected, Is.True, "InjectLive returned false after cold reset");
            Assert.That(machine.Keyboard.QueuedCount, Is.GreaterThan(0), "char not queued after cold reset");
        }

        /// <summary>
        /// Injecting after inserting the built-in DragonDOS (which cold-resets) still queues input.
        /// </summary>
        [Test]
        public void InjectLive_AfterInsertDragonDos_QueuesChar()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            ((ICartridgeMachine)machine).InsertBuiltInCartridge("dragondos");

            bool injected = MachineInputHelper.InjectLive(machine, 'C');

            Assert.That(injected, Is.True, "InjectLive returned false after DragonDOS insert");
            Assert.That(machine.Keyboard.QueuedCount, Is.GreaterThan(0), "char not queued after DragonDOS insert");
        }
    }
}
