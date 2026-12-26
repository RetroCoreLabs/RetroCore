//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// MacClassic <see cref="IInputMachine"/> wiring tests.
    /// </summary>
    [TestFixture]
    public class MacClassicKeyboardInputTests
    {
        [Test]
        public void MacClassic_IsAnIInputMachine()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
        }

        [Test]
        public void KeyDown_QueuesEventOnMacKeyboard()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Assert.That(machine.Keyboard.HasPendingEvent, Is.False);

            ((IInputMachine)machine).KeyDown(HostKey.A);

            Assert.That(machine.Keyboard.HasPendingEvent, Is.True);
        }

        [Test]
        public void TextInput_DeliversCharToKeyboard()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");

            ((IInputMachine)machine).TextInput('a');

            Assert.That(machine.Keyboard.HasPendingEvent, Is.True,
                "TextInput must drive the keyboard's pending-event slot.");
        }

        [Test]
        public void PasteQueue_DrivesTextInput()
        {
            // PRIMARY INVARIANT: PasteQueue.Tick → TextInput.
            MacClassicMachine machine = new MacClassicMachine("Plus");
            PasteQueue queue = new PasteQueue(framesBetweenBatches: 0);
            queue.Enqueue("a");
            queue.Tick(machine);

            Assert.That(machine.Keyboard.HasPendingEvent, Is.True);
        }
    }
}
