//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Apple.Keyboard;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Mac IIci <see cref="IInputMachine"/> wiring tests. Host keys route
    /// through <c>MacKeyboard.HostKeyToScanCode</c> (shared with MacClassic)
    /// into <c>ADBBus.EnqueueKey</c>. The bus has no public observation
    /// surface; we read the ring via reflection.
    /// </summary>
    [TestFixture]
    public class MacIIciKeyboardInputTests
    {
        private static List<byte> DrainAdbKeyBuffer(MacIIciMachine machine)
        {
            object bus = machine.AdbBus;
            System.Type t = bus.GetType();
            System.Reflection.BindingFlags bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            byte[] buf = (byte[])t.GetField("_keyBuf", bf)!.GetValue(bus)!;
            byte start = (byte)t.GetField("_keyBufStart", bf)!.GetValue(bus)!;
            byte end = (byte)t.GetField("_keyBufEnd", bf)!.GetValue(bus)!;
            List<byte> result = new List<byte>();
            byte i = start;
            while (i != end)
            {
                result.Add(buf[i]);
                i = (byte)((i + 1) % buf.Length);
            }
            t.GetField("_keyBufStart", bf)!.SetValue(bus, end);
            return result;
        }

        [Test]
        public void MacIIci_IsAnIInputMachine()
        {
            MacIIciMachine machine = new MacIIciMachine();
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
        }

        [Test]
        public void KeyDown_EnqueuesAdbScancode()
        {
            MacIIciMachine machine = new MacIIciMachine();
            DrainAdbKeyBuffer(machine);

            ((IInputMachine)machine).KeyDown(HostKey.A);

            List<byte> queued = DrainAdbKeyBuffer(machine);
            byte expected = (byte)(MacKeyboard.HostKeyToScanCode(HostKey.A) & 0x7F);
            Assert.That(queued, Contains.Item(expected));
        }

        [Test]
        public void KeyUp_EnqueuesScancodeWithBit7Set()
        {
            MacIIciMachine machine = new MacIIciMachine();
            DrainAdbKeyBuffer(machine);

            ((IInputMachine)machine).KeyUp(HostKey.A);

            List<byte> queued = DrainAdbKeyBuffer(machine);
            byte expected = (byte)(MacKeyboard.HostKeyToScanCode(HostKey.A) | 0x80);
            Assert.That(queued, Contains.Item(expected));
        }

        [Test]
        public void UnmappedHostKey_DoesNotEnqueueAnything()
        {
            MacIIciMachine machine = new MacIIciMachine();
            DrainAdbKeyBuffer(machine);

            ((IInputMachine)machine).KeyDown(HostKey.None);
            ((IInputMachine)machine).KeyUp(HostKey.None);

            Assert.That(DrainAdbKeyBuffer(machine), Is.Empty);
        }

        [Test]
        public void TextInput_DeliversMakeBreakBurst()
        {
            MacIIciMachine machine = new MacIIciMachine();
            DrainAdbKeyBuffer(machine);

            ((IInputMachine)machine).TextInput('a');

            List<byte> queued = DrainAdbKeyBuffer(machine);
            byte scA = MacKeyboard.HostKeyToScanCode(HostKey.A);
            Assert.That(queued, Contains.Item((byte)(scA & 0x7F)), "make");
            Assert.That(queued, Contains.Item((byte)(scA | 0x80)), "break");
        }

        [Test]
        public void TextInput_Uppercase_WrapsInShiftPair()
        {
            MacIIciMachine machine = new MacIIciMachine();
            DrainAdbKeyBuffer(machine);

            ((IInputMachine)machine).TextInput('A');

            List<byte> queued = DrainAdbKeyBuffer(machine);
            byte scA = MacKeyboard.HostKeyToScanCode(HostKey.A);
            byte scShift = MacKeyboard.HostKeyToScanCode(HostKey.LeftShift);
            Assert.That(queued, Contains.Item((byte)(scShift & 0x7F)));
            Assert.That(queued, Contains.Item((byte)(scA & 0x7F)));
            Assert.That(queued, Contains.Item((byte)(scA | 0x80)));
            Assert.That(queued, Contains.Item((byte)(scShift | 0x80)));
        }

        [Test]
        public void PasteQueue_DrivesTextInput()
        {
            // PRIMARY INVARIANT.
            MacIIciMachine machine = new MacIIciMachine();
            DrainAdbKeyBuffer(machine);

            PasteQueue queue = new PasteQueue(framesBetweenBatches: 0);
            queue.Enqueue("a");
            queue.Tick(machine);

            List<byte> queued = DrainAdbKeyBuffer(machine);
            byte scA = MacKeyboard.HostKeyToScanCode(HostKey.A);
            Assert.That(queued, Contains.Item((byte)(scA & 0x7F)));
        }
    }
}
