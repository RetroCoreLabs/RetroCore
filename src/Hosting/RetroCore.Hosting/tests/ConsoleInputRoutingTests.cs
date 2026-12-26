//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// Keyboard input must reach a machine that has console ports but no keyboard.
    ///
    /// <para><b>The defect these tests exist for:</b> input was delivered only to
    /// <c>machine as IInputMachine</c>. A serial-only machine (ACCP, CP/M, ND-100) has none, so
    /// every keystroke was silently dropped — the window rendered but ignored the keyboard.</para>
    /// </summary>
    [TestFixture]
    public sealed class ConsoleInputRoutingTests
    {
        /// <summary>Build a console and a list that records every byte delivered into it.</summary>
        /// <param name="received">Receives the bytes the port accepts.</param>
        /// <returns>The console under test.</returns>
        private static MachineConsole MakeConsole(out List<byte> received)
        {
            MachineConsole console = new MachineConsole("test-console");
            List<byte> got = new List<byte>();
            console.OnByteInput += b => got.Add(b);
            received = got;
            return console;
        }

        [Test]
        public void PrintableCharacter_ReachesTheConsole()
        {
            MachineConsole console = MakeConsole(out List<byte> received);

            HostInputDispatch.Apply(
                HostInputEvent.Text('A'), machine: new object(), keyboard: null, pointer: null,
                console: console, ctrlHeld: false);

            Assert.That(received, Is.EqualTo(new List<byte> { (byte)'A' }));
        }

        [TestCase(HostKey.Enter, (byte)0x0D, TestName = "Enter sends CR")]
        [TestCase(HostKey.Back, (byte)0x08, TestName = "Backspace sends BS")]
        [TestCase(HostKey.Tab, (byte)0x09, TestName = "Tab sends HT")]
        [TestCase(HostKey.Escape, (byte)0x1B, TestName = "Escape sends ESC")]
        public void ControlKey_SendsItsRawByte(HostKey key, byte expected)
        {
            MachineConsole console = MakeConsole(out List<byte> received);

            HostInputDispatch.Apply(
                HostInputEvent.KeyDown(key), machine: new object(), keyboard: null, pointer: null,
                console: console, ctrlHeld: false);

            Assert.That(received, Is.EqualTo(new List<byte> { expected }),
                "A control key produces no character, so it must be translated or it is lost.");
        }

        /// <summary>Ctrl+C must reach the guest, or a runaway program cannot be interrupted.</summary>
        [TestCase(HostKey.C, (byte)0x03, TestName = "Ctrl+C sends ETX")]
        [TestCase(HostKey.D, (byte)0x04, TestName = "Ctrl+D sends EOT")]
        [TestCase(HostKey.Z, (byte)0x1A, TestName = "Ctrl+Z sends SUB")]
        public void CtrlChord_SendsTheControlCode(HostKey key, byte expected)
        {
            MachineConsole console = MakeConsole(out List<byte> received);

            HostInputDispatch.Apply(
                HostInputEvent.KeyDown(key), machine: new object(), keyboard: null, pointer: null,
                console: console, ctrlHeld: true);

            Assert.That(received, Is.EqualTo(new List<byte> { expected }));
        }

        [Test]
        public void KeyUp_SendsNothing()
        {
            MachineConsole console = MakeConsole(out List<byte> received);

            HostInputDispatch.Apply(
                HostInputEvent.KeyUp(HostKey.A), machine: new object(), keyboard: null, pointer: null,
                console: console, ctrlHeld: false);

            Assert.That(received, Is.Empty, "A byte stream has no key-release concept.");
        }

        [Test]
        public void NonAsciiCharacter_IsNotSent()
        {
            MachineConsole console = MakeConsole(out List<byte> received);

            HostInputDispatch.Apply(
                HostInputEvent.Text('æ'), machine: new object(), keyboard: null, pointer: null,
                console: console, ctrlHeld: false);

            Assert.That(received, Is.Empty, "A serial port carries bytes, not Unicode.");
        }
    }
}
