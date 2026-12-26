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

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Keyboard delivery per the retrocore-keyboard-input recipe: host keys and text input become key
    /// codes on the keyboard's serial line, observed at the keyboard ACIA.
    /// </summary>
    [TestFixture]
    public class Tdv2215InputTests
    {
        /// <summary>
        /// Lets the keyboard's serial line finish the byte in flight: the line carries one byte per
        /// character time (960 per second), so back-to-back keys queue behind each other.
        /// </summary>
        private static void LineTime(TDV2215Machine machine)
        {
            machine.Run(20_000);
        }

        private static (TDV2215Machine machine, List<byte> sent) NewMachineWithTap()
        {
            TDV2215Machine machine = TestMachine.New();
            List<byte> sent = new List<byte>();
            machine.Keyboard.OnTransmit += sent.Add;
            return (machine, sent);
        }

        [Test]
        public void Machine_IsAnIInputMachine()
        {
            TDV2215Machine machine = TestMachine.New();
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
            Assert.That(machine, Is.InstanceOf<IGraphicsMachine>());
        }

        [Test]
        public void KeyDown_SendsTheKeyCode_AndReachesTheKeyboardAcia()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.A);
            machine.KeyUp(HostKey.A);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x61 }));
            // The ACIA data register (port 0x11) holds the byte; peek does not advance the queue.
            Assert.That(machine.KeyboardAcia.PeekByte(0x11), Is.EqualTo(0x61));
            Assert.That(machine.KeyboardAcia.PeekByte(0x11), Is.EqualTo(0x61));
        }

        [Test]
        public void Shift_And_Ctrl_SelectTheOtherCodes()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.LeftShift);
            machine.KeyDown(HostKey.A);
            machine.KeyUp(HostKey.A);
            machine.KeyUp(HostKey.LeftShift);
            LineTime(machine);
            machine.KeyDown(HostKey.LeftCtrl);
            machine.KeyDown(HostKey.C);
            machine.KeyUp(HostKey.C);
            machine.KeyUp(HostKey.LeftCtrl);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x41, 0x03 }), "upper case A, then Ctrl-C");
        }

        /// <summary>
        /// PC Backspace sends DEL (7F), the same as Delete: the 4580 key where a PC has Backspace
        /// (Ronny 2026-12-11). Cursor left (08) is the PC Left key.
        /// </summary>
        [Test]
        public void PcBackspace_SendsDel7F()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.Back);
            machine.KeyUp(HostKey.Back);
            LineTime(machine);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x7F }));
        }

        /// <summary>
        /// The PC Tab key is tab right (A49 in layout 961299: 09, shifted 99), not the TAB key left of
        /// Q (F47: 09, shifted 8D); Ctrl + Tab gives F47's plain 09. Ronny 2026-12-11.
        /// </summary>
        [Test]
        public void PcTab_IsTabRightA49_AndCtrlTabSendsF47()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.Tab);
            machine.KeyUp(HostKey.Tab);
            LineTime(machine);
            machine.KeyDown(HostKey.LeftShift);
            machine.KeyDown(HostKey.Tab);
            machine.KeyUp(HostKey.Tab);
            machine.KeyUp(HostKey.LeftShift);
            LineTime(machine);
            machine.KeyDown(HostKey.LeftCtrl);
            machine.KeyDown(HostKey.Tab);
            machine.KeyUp(HostKey.Tab);
            machine.KeyUp(HostKey.LeftCtrl);
            LineTime(machine);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x09, 0x99, 0x09 }));
        }

        /// <summary>
        /// A control code goes out on its own, with no 0xFF in front of it.
        /// </summary>
        /// <remarks>
        /// The table's bit 4 used to be read as "prefix this key's control code with 0xFF", which
        /// made Ctrl and a P-key send two bytes. On the 961299 keyboard that carries layout 129903
        /// bit 4 is the CAPS bit, and its ROM's ProcessKeyWithCTRL reads the control table and
        /// goes straight to CharToTxBuffer with the one byte. The 0xFF-prefixed control codes are
        /// in the later ND-320 layout 531300, on a keyboard this terminal does not have.
        /// </remarks>
        [Test]
        public void CtrlWithAFunctionKey_SendsOneByte_WithNoPrefix()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.LeftCtrl);
            machine.KeyDown(HostKey.F1);
            machine.KeyUp(HostKey.F1);
            LineTime(machine);
            machine.KeyDown(HostKey.F8);
            machine.KeyUp(HostKey.F8);
            machine.KeyUp(HostKey.LeftCtrl);
            LineTime(machine);

            Assert.That(sent, Is.EqualTo(new byte[] { 0x81, 0x88 }), "Ctrl-P1 then Ctrl-P8, one byte each");
        }

        [Test]
        public void ModeChord_AltM_SendsModeCode_Twice()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            LineTime(machine);
            machine.KeyDown(HostKey.M);
            machine.KeyUp(HostKey.M);
            machine.KeyUp(HostKey.LeftAlt);
            Assert.That(sent, Is.EqualTo(new byte[] { TdvKeyboard.KeyCodeMode, TdvKeyboard.KeyCodeMode }));
        }

        [Test]
        public void Enter_IsKeypadEnter_ShiftEnter_IsReturn()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.Return);
            machine.KeyUp(HostKey.Return);
            LineTime(machine);
            machine.KeyDown(HostKey.LeftShift);
            machine.KeyDown(HostKey.Return);
            machine.KeyUp(HostKey.Return);
            machine.KeyUp(HostKey.LeftShift);
            Assert.That(sent, Is.EqualTo(new byte[] { TdvKeyboard.KeyCodeKeypadEnter, TdvKeyboard.KeyCodeReturn }));
        }

        [Test]
        public void TextInput_DeliversCodes_UpperCaseThroughShift()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.TextInput('a');
            LineTime(machine);
            machine.TextInput('A');
            LineTime(machine);
            machine.TextInput('1');
            LineTime(machine);
            machine.TextInput('\r');
            Assert.That(sent, Is.EqualTo(new byte[] { 0x61, 0x41, 0x31, TdvKeyboard.KeyCodeReturn }));
        }

        [Test]
        public void TextInput_SendsTheAsciiCode_ForShiftedCharacters_WhateverTheHostLayout()
        {
            // On a Norwegian PC keyboard '"' is Shift+2 and '/' is Shift+7; the ND line wants the
            // ASCII code either way, so text input must not go through a US key map.
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.TextInput('"');
            LineTime(machine);
            machine.TextInput('/');
            LineTime(machine);
            machine.TextInput('@');
            LineTime(machine);
            machine.TextInput('=');
            LineTime(machine);
            machine.TextInput('?');
            Assert.That(sent, Is.EqualTo(new byte[] { 0x22, 0x2F, 0x40, 0x3D, 0x3F }));
        }

        [Test]
        public void TextInput_DropsCharactersWithoutAKnownCode()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.TextInput('æ');
            Assert.That(sent, Is.Empty, "no code is known for a Nordic letter, so nothing may be guessed");
        }

        [Test]
        public void PasteQueue_DrivesTextInput()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            PasteQueue queue = new PasteQueue(framesBetweenBatches: 0, charsPerBatch: 1);
            queue.Enqueue("ab");
            for (int i = 0; i < 10 && queue.PendingCount > 0; i++)
            {
                queue.Tick(machine);
                LineTime(machine);
            }
            Assert.That(sent, Is.EqualTo(new byte[] { 0x61, 0x62 }), "the primary invariant: every queued character reaches the guest");
        }

        [Test]
        public void UnmappedHostKey_SendsNothing()
        {
            (TDV2215Machine machine, List<byte> sent) = NewMachineWithTap();
            machine.KeyDown(HostKey.F20);
            machine.KeyUp(HostKey.F20);
            Assert.That(sent, Is.Empty);
        }
    }
}
