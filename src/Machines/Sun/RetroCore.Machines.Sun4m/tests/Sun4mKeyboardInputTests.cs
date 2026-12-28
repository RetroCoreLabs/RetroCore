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
        // Channel A data of the keyboard's serial chip: channel pin A2, data pin A1. The chip is at
        // 0x71000000 on the OpenBIOS board and at PA 0xF_F1000000 on the SPARCstation 10.
        private const uint KeyboardData = 6;
        private const uint OpenBiosKeyboard = 0x7100_0000u;
        private const uint Ss10Keyboard = 0xF100_0000u;
        private const int Ss10ObioSpace = 0xF;

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Sun4m_IsAnIInputMachine(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void KeyDown_QueuesSunScancode_OnSccKeyboard(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            ((IInputMachine)machine).KeyDown(HostKey.A);

            byte expected = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: true);
            Assert.That(ReadKeyboard(machine), Is.EqualTo(expected));
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void KeyUp_QueuesScancodeWithBit7Set(string configId)
        {
            // A key is released only after it was pressed: a Sun keyboard never sends a break
            // code for a key that is not down (SunKeyboardKeys), so press it first.
            Sun4mMachine machine = new Sun4mMachine(configId);
            ((IInputMachine)machine).KeyDown(HostKey.A);
            ((IInputMachine)machine).KeyUp(HostKey.A);

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            byte expected = (byte)(make | SunKeyboardMapper.KEY_UP_BIT);
            Assert.That(ReadKeyboard(machine), Is.EqualTo(make));
            Assert.That(ReadKeyboard(machine), Is.EqualTo(expected));
            Assert.That(ReadKeyboard(machine), Is.EqualTo(SunKeyboardKeys.Idle),
                "IDLE once the last key is up");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void UnmappedHostKey_DoesNotEnqueueAnything(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            ((IInputMachine)machine).KeyDown(HostKey.VolumeUp);

            Assert.That(machine.SccKeyboard.PeekByte(machine.SccKeyboard.StartAddress + KeyboardData), Is.EqualTo((byte)0));
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void TextInput_DeliversMakeBreakBurst(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            ((IInputMachine)machine).TextInput('a');

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            byte brk = (byte)(make | SunKeyboardMapper.KEY_UP_BIT);
            Assert.That(ReadKeyboard(machine), Is.EqualTo(make));
            Assert.That(ReadKeyboard(machine), Is.EqualTo(brk));
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void PasteQueue_DrivesTextInput(string configId)
        {
            // PRIMARY INVARIANT: PasteQueue.Tick must call TextInput;
            // kb.queue / kb.paste must always reach the chip.
            Sun4mMachine machine = new Sun4mMachine(configId);
            PasteQueue queue = new PasteQueue(framesBetweenBatches: 0);
            queue.Enqueue("a");
            queue.Tick(machine);

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            Assert.That(ReadKeyboard(machine), Is.EqualTo(make));
        }

        // Reads as the machine does, over the bus.
        private static byte ReadKeyboard(Sun4mMachine machine)
        {
            return machine.Config.Variant == Sun4mMachineVariant.OpenBios
                ? machine.Bus.ReadMemory(OpenBiosKeyboard + KeyboardData)
                : ((SystemBus.SystemBus)machine.Bus).ReadPhysical(Ss10Keyboard + KeyboardData, Ss10ObioSpace);
        }
    }
}
