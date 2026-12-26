//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Sun-3 <see cref="IInputMachine"/> wiring tests. SDL → HostKey →
    /// KeyDown/KeyUp/TextInput → SunKeyboardMapper → zs1 channel A is
    /// the path the PROM / SunOS kbd driver reads.
    /// </summary>
    [TestFixture]
    public class Sun3MachineInputTests
    {
        // Sun3_OBIO_ZS1 = 0x00000000; channelPin=2 (A2 selects channel),
        // dataCommandPin=1 (A1 selects data). ChA data port = base + 6.
        private const uint Zs1ChADataPort = 0x0000_0000u + (1u << 2) + (1u << 1);

        [Test]
        public void Sun3_IsAnIInputMachine()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
        }

        [Test]
        public void KeyDown_QueuesSunScancode_OnZs1ChannelA()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).KeyDown(HostKey.A);

            byte expected = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: true);
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(expected),
                "zs1 channel A RX FIFO must hold the Sun scancode after KeyDown.");
        }

        [Test]
        public void KeyDown_F11_QueuesSunL1Scancode_ForStopAAbort()
        {
            // Stop-A (L1-A) is the canonical Sun PROM abort. Host F11 is the
            // PC-side L1 binding (F12 is reserved for the retrocore-cli overlay
            // toggle). Locks the full chain: HostKey.F11 -> Sun L1 scancode 1
            // -> zs1 channel A RX FIFO. The SunOS PROM ISR catches scancode 1
            // followed by 'A' (scancode 0x4D) and drops to the `ok>` prompt.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).KeyDown(HostKey.F11);

            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort),
                Is.EqualTo(SunKeyboardMapper.SUN_KEY_L1),
                "F11 KeyDown must queue Sun L1 (scancode 1) on zs1 channel A so PROM Stop-A works.");
        }

        [Test]
        public void KeyUp_QueuesScancodeWithBit7Set()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).KeyDown(HostKey.A);
            ((IInputMachine)machine).KeyUp(HostKey.A);

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: true);
            byte brk = SunKeyboardMapper.MapHostKeyToSun(HostKey.A, isKeyDown: false);
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(make), "make code");
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(brk), "break code (bit 7 set)");
        }

        [Test]
        public void UnmappedHostKey_DoesNotEnqueueAnything()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).KeyDown(HostKey.None);
            ((IInputMachine)machine).KeyUp(HostKey.None);

            Assert.That(machine.SccKeyboard.PeekByte(Zs1ChADataPort), Is.EqualTo((byte)0),
                "Unmapped HostKey must not enqueue anything (a 0 would look like a real scancode).");
        }

        [Test]
        public void TextInput_LowercaseLetter_EmitsMakeBreakWithoutShift()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).TextInput('a');

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            byte brk = (byte)(make | SunKeyboardMapper.KEY_UP_BIT);
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(make));
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(brk));
        }

        [Test]
        public void TextInput_UppercaseLetter_WrapsInShiftPair()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).TextInput('A');

            byte aMake = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            byte aBreak = (byte)(aMake | SunKeyboardMapper.KEY_UP_BIT);
            byte shiftMake = SunKeyboardMapper.SUN_KEY_LEFT_SHIFT;
            byte shiftBreak = (byte)(shiftMake | SunKeyboardMapper.KEY_UP_BIT);
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(shiftMake));
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(aMake));
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(aBreak));
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(shiftBreak));
        }

        [Test]
        public void ShiftHeldThenTextW_SendsNoSecondShiftPress()
        {
            // What the Avalonia window sends for Shift+W: Shift as a key, W as text. A second
            // Shift press turns SunOS's shift off (kbd.c, k_shiftmask ^= shiftbit); measured at
            // the SunOS shell 2026-10-28, "echo two W" echoed "two w".
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            machine.KeyDown(HostKey.LeftShift);
            machine.KeyDown(HostKey.LeftShift);   // Windows auto-repeat of the held Shift
            ((IInputMachine)machine).TextInput('W');
            machine.KeyUp(HostKey.LeftShift);

            byte shift = SunKeyboardMapper.SUN_KEY_LEFT_SHIFT;
            byte w = SunKeyboardMapper.MapHostKeyToSun(HostKey.W);
            byte[] expected =
            {
                shift, w, (byte)(w | SunKeyboardMapper.KEY_UP_BIT),
                (byte)(shift | SunKeyboardMapper.KEY_UP_BIT), SunKeyboardKeys.Idle,
            };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(expected[i]), "byte " + i);
            }
        }

        [Test]
        public void TextInput_SlashCharacter_RoutesToSunSlashRegardlessOfPhysicalKey()
        {
            // Nordic-layout case: host pump delivers '/' as TEXTINPUT
            // (Shift+7 on Nordic). Sun-3 must translate to the Sun "/"
            // scancode = HostKey.Oem2.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            ((IInputMachine)machine).TextInput('/');

            byte expected = SunKeyboardMapper.MapHostKeyToSun(HostKey.Oem2);
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(expected));
        }

        [Test]
        public void PasteQueue_DrivesTextInput()
        {
            // PRIMARY INVARIANT: kb.queue / kb.paste deliver chars
            // unconditionally. PasteQueue.Tick calls TextInput; TextInput
            // is never mode-gated.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            PasteQueue queue = new PasteQueue(framesBetweenBatches: 0);
            queue.Enqueue("a");
            queue.Tick(machine);

            byte make = SunKeyboardMapper.MapHostKeyToSun(HostKey.A);
            Assert.That(machine.SccKeyboard.ReadByte(Zs1ChADataPort), Is.EqualTo(make),
                "PasteQueue.Tick must drive TextInput so kb.queue reaches the chip.");
        }

        // ── Sun keyboard protocol responder (existing chip-side test) ──

        [Test]
        public void KbdResetCommand_TriggersTypeFourIdentSequence()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            machine.SccKeyboard.WriteByte(Zs1ChADataPort, 0x01);

            byte b1 = machine.SccKeyboard.ReadByte(Zs1ChADataPort);
            byte b2 = machine.SccKeyboard.ReadByte(Zs1ChADataPort);
            byte b3 = machine.SccKeyboard.ReadByte(Zs1ChADataPort);
            Assert.That(b1, Is.EqualTo((byte)0xFF), "RESET_RESPONSE");
            Assert.That(b2, Is.EqualTo((byte)0x04), "Type-4 layout");
            Assert.That(b3, Is.EqualTo((byte)0x7F), "IDLE");
        }

        [Test]
        public void KbdNonResetCommands_AreSilent()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            for (byte cmd = 0x02; cmd <= 0x0B; cmd++)
                machine.SccKeyboard.WriteByte(Zs1ChADataPort, cmd);

            Assert.That(machine.SccKeyboard.PeekByte(Zs1ChADataPort), Is.EqualTo((byte)0),
                "0x02..0x0B (bell/click/LED) must NOT solicit replies.");
        }
    }
}
