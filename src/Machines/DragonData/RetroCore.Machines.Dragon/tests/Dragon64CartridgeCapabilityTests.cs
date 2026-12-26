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
    /// Covers the <see cref="ICartridgeMachine"/> capability on the Dragon 64: built-in DragonDOS
    /// insert, current-cartridge reporting, and eject.
    /// </summary>
    [TestFixture]
    public sealed class Dragon64CartridgeCapabilityTests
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
        /// A fresh Dragon 64 has an empty slot and offers DragonDOS as a built-in.
        /// </summary>
        [Test]
        public void FreshMachine_HasNoCartridge_AndOffersDragonDos()
        {
            Dragon64Machine machine = new Dragon64Machine();
            ICartridgeMachine cart = machine;

            Assert.That(cart.CurrentCartridge, Is.Null, "slot should start empty");
            Assert.That(cart.BuiltInCartridges.Count, Is.GreaterThan(0), "DragonDOS built-in missing");

            bool hasDragonDos = false;
            for (int i = 0; i < cart.BuiltInCartridges.Count; i++)
            {
                if (cart.BuiltInCartridges[i].Id == "dragondos")
                {
                    hasDragonDos = true;
                    break;
                }
            }

            Assert.That(hasDragonDos, Is.True, "expected a 'dragondos' built-in cartridge");
        }

        /// <summary>
        /// Inserting the built-in DragonDOS reports a built-in cartridge; ejecting clears the slot.
        /// </summary>
        [Test]
        public void InsertBuiltInDragonDos_ThenEject()
        {
            Dragon64Machine machine = new Dragon64Machine();
            ICartridgeMachine cart = machine;

            Assert.That(cart.InsertBuiltInCartridge("dragondos"), Is.True, "insert failed");

            CartridgeInfo? current = cart.CurrentCartridge;
            Assert.That(current, Is.Not.Null, "no cartridge reported after insert");
            Assert.That(current!.IsBuiltIn, Is.True, "DragonDOS should report as built-in");

            Assert.That(cart.EjectCartridge(), Is.True, "eject failed");
            Assert.That(cart.CurrentCartridge, Is.Null, "slot should be empty after eject");
        }

        /// <summary>
        /// An unknown built-in id is rejected and leaves the slot empty.
        /// </summary>
        [Test]
        public void InsertUnknownBuiltIn_IsRejected()
        {
            Dragon64Machine machine = new Dragon64Machine();
            ICartridgeMachine cart = machine;

            Assert.That(cart.InsertBuiltInCartridge("does-not-exist"), Is.False);
            Assert.That(cart.CurrentCartridge, Is.Null);
        }

        /// <summary>
        /// Ejecting an empty slot reports nothing to eject.
        /// </summary>
        [Test]
        public void EjectEmptySlot_ReturnsFalse()
        {
            Dragon64Machine machine = new Dragon64Machine();
            ICartridgeMachine cart = machine;

            Assert.That(cart.EjectCartridge(), Is.False);
        }
    }
}
