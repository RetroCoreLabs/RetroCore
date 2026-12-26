//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// AtariST <see cref="IInputMachine"/> wiring tests. Drains the IKBD
    /// reset delay first, then subscribes to <c>OnSendByte</c> to capture
    /// the make/break burst.
    /// </summary>
    [TestFixture]
    public class AtariSTKeyboardInputTests
    {
        private const byte ScancodeA = 0x1E; // Atari ST scancode for 'A'.

        private static void DrainResetDelay(AtariSTMachine machine)
        {
            // IKBD power-on enters a 400_000-cycle reset delay before draining
            // its output queue. Tick past it once per instance.
            for (int i = 0; i < 400_001; i++) machine.IKBD.Tick();
            machine.IKBD.Tick(); // emit the 0xF0 reset response
        }

        private static List<byte> CaptureBurst(AtariSTMachine machine, System.Action action, int ticks = 8)
        {
            DrainResetDelay(machine);
            List<byte> captured = new List<byte>();
            void OnByte(byte b) => captured.Add(b);
            machine.IKBD.OnSendByte += OnByte;
            try
            {
                action();
                for (int i = 0; i < ticks; i++) machine.IKBD.Tick();
            }
            finally
            {
                machine.IKBD.OnSendByte -= OnByte;
            }
            return captured;
        }

        [Test]
        public void AtariST_IsAnIInputMachine()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
        }

        [Test]
        public void KeyDown_EmitsScancode()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            List<byte> burst = CaptureBurst(machine, () => ((IInputMachine)machine).KeyDown(HostKey.A));
            Assert.That(burst, Contains.Item(ScancodeA));
        }

        [Test]
        public void KeyUp_EmitsScancodeWithBit7Set()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            List<byte> burst = CaptureBurst(machine, () => ((IInputMachine)machine).KeyUp(HostKey.A));
            Assert.That(burst, Contains.Item((byte)(ScancodeA | 0x80)));
        }

        [Test]
        public void TextInput_DeliversMakeBreakBurst()
        {
            AtariSTMachine machine = new AtariSTMachine("1040");
            List<byte> burst = CaptureBurst(machine, () => ((IInputMachine)machine).TextInput('a'));
            Assert.That(burst, Contains.Item(ScancodeA), "make scancode");
            Assert.That(burst, Contains.Item((byte)(ScancodeA | 0x80)), "break scancode");
        }

        [Test]
        public void PasteQueue_DrivesTextInput()
        {
            // PRIMARY INVARIANT: PasteQueue.Tick → TextInput.
            AtariSTMachine machine = new AtariSTMachine("1040");
            DrainResetDelay(machine);
            List<byte> captured = new List<byte>();
            void OnByte(byte b) => captured.Add(b);
            machine.IKBD.OnSendByte += OnByte;
            try
            {
                PasteQueue queue = new PasteQueue(framesBetweenBatches: 0);
                queue.Enqueue("a");
                queue.Tick(machine);
                for (int i = 0; i < 8; i++) machine.IKBD.Tick();
            }
            finally
            {
                machine.IKBD.OnSendByte -= OnByte;
            }
            Assert.That(captured, Contains.Item(ScancodeA));
        }
    }
}
