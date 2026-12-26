//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Sun-4m <see cref="IInputMachine"/> wiring tests. SDL → HostKey →
    /// KeyDown / KeyUp / TextInput → SunKeyboardMapper → SCC0 channel A,
    /// the path OpenBIOS reads at the OBP prompt.
    /// </summary>
    [TestFixture]
    public class Sun4mKeyboardInputTests
    {
        // Sun4m SCC0 keyboard at 0x71000000, channelPin=2, dataCommandPin=1.
        // Channel A data port = base + (1<<2) + (1<<1) = base + 6.
        private const uint Zs1KbdChADataPort = 0x71000000u + 4u + 2u;

        [Test]
        public void Sun4m_IsAnIInputMachine()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
        }

        [Test]
        public void KeyDown_QueuesSunScancode_OnSccKeyboard()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            ((IInputMachine)machine).KeyDown(HostKey.A);

            byte expected = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: true);
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(expected));
        }

        [Test]
        public void KeyUp_QueuesScancodeWithBit7Set()
        {
            // A key is released only after it was pressed: a Sun keyboard never sends a break
            // code for a key that is not down (SunKeyboardKeys), so press it first.
            Sun4mMachine machine = new Sun4mMachine("ss5");
            ((IInputMachine)machine).KeyDown(HostKey.A);
            ((IInputMachine)machine).KeyUp(HostKey.A);

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            byte expected = (byte)(make | SunKeyboardMapper.KEY_UP_BIT);
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(make));
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(expected));
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(SunKeyboardKeys.Idle),
                "IDLE once the last key is up");
        }

        [Test]
        public void UnmappedHostKey_DoesNotEnqueueAnything()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            ((IInputMachine)machine).KeyDown(HostKey.VolumeUp);

            Assert.That(machine.SccKeyboard.PeekByte(Zs1KbdChADataPort), Is.EqualTo((byte)0));
        }

        [Test]
        public void TextInput_DeliversMakeBreakBurst()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            ((IInputMachine)machine).TextInput('a');

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            byte brk = (byte)(make | SunKeyboardMapper.KEY_UP_BIT);
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(make));
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(brk));
        }

        [Test]
        public void PasteQueue_DrivesTextInput()
        {
            // PRIMARY INVARIANT: PasteQueue.Tick must call TextInput;
            // kb.queue / kb.paste must always reach the chip.
            Sun4mMachine machine = new Sun4mMachine("ss5");
            PasteQueue queue = new PasteQueue(framesBetweenBatches: 0);
            queue.Enqueue("a");
            queue.Tick(machine);

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            Assert.That(machine.Bus.ReadMemory(Zs1KbdChADataPort), Is.EqualTo(make));
        }
    }
}
