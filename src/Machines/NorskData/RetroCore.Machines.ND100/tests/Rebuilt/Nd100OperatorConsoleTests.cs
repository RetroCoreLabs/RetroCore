//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100's operator console as a console port (Nd100OperatorConsole), written new for
    /// this repository: output goes out byte by byte as UTF-8, typed bytes wait in a queue and
    /// reach the machine when the machine asks for them.
    /// </summary>
    [TestFixture]
    public class Nd100OperatorConsoleTests
    {
        /// <summary>Stands where the machine stands: writes down every character typed into it.</summary>
        private sealed class RecordingKeyboard : INdOperatorKeyboard
        {
            public readonly List<char> Typed = new List<char>();

            public void SerialDataOutput(char out_char)
            {
                Typed.Add(out_char);
            }
        }

        private RecordingKeyboard _keyboard = null!;
        private Nd100OperatorConsole _console = null!;
        private List<byte> _sent = null!;

        [SetUp]
        public void SetUp()
        {
            _keyboard = new RecordingKeyboard();
            _console = new Nd100OperatorConsole(_keyboard);
            _sent = new List<byte>();
        }

        private void Listen()
        {
            _console.OnByteOutput += OnByte;
        }

        private void OnByte(byte b)
        {
            _sent.Add(b);
        }

        [Test]
        public void Emit_WithNothingAttached_SaysSo()
        {
            Assert.That(_console.HasListener, Is.False);
            Assert.That(_console.Emit('A'), Is.False);
        }

        [Test]
        public void Emit_SendsAPlainCharacterAsOneByte()
        {
            Listen();

            Assert.That(_console.Emit('A'), Is.True);
            Assert.That(_console.Emit('\r'), Is.True);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x0D }));
        }

        [Test]
        public void Emit_SendsANationalLetterAsItsUtf8Bytes()
        {
            Listen();

            // U+00C6, the Norwegian capital AE: C3 86 in UTF-8.
            Assert.That(_console.Emit('\u00C6'), Is.True);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0xC3, 0x86 }));
        }

        [Test]
        public void TypedBytes_WaitUntilTheMachineAsks_ThenArriveInOrder()
        {
            Assert.That(_console.TryWriteByte((byte)'S'), Is.True);
            Assert.That(_console.TryWriteBytes(new byte[] { (byte)'Y', (byte)'S' }), Is.True);

            Assert.That(_keyboard.Typed.Count, Is.EqualTo(0), "nothing reaches the machine before it asks");
            Assert.That(_console.PendingInputCount, Is.EqualTo(3));

            int delivered = _console.DeliverQueuedInput();

            Assert.That(delivered, Is.EqualTo(3));
            Assert.That(_keyboard.Typed, Is.EqualTo(new char[] { 'S', 'Y', 'S' }));
            Assert.That(_console.PendingInputCount, Is.EqualTo(0));
            Assert.That(_console.DeliverQueuedInput(), Is.EqualTo(0), "the queue is empty now");
        }

        [Test]
        public void TheMachine_HandsOutOneConsolePort_AndItsOldTextCallsGoThroughIt()
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);

            Assert.That(machine.PrimaryConsole, Is.SameAs(machine.OperatorConsole));
            Assert.That(machine.Consoles.Count, Is.EqualTo(1));
            Assert.That(machine.Consoles[0], Is.SameAs(machine.OperatorConsole));

            Assert.That(machine.AddTerminalText("HI"), Is.False, "nothing attached yet");

            machine.OperatorConsole.OnByteOutput += OnByte;
            Assert.That(machine.AddTerminalText("HI"), Is.True);
            Assert.That(machine.AddConsoleChar('!'), Is.True);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0x48, 0x49, 0x21 }));
        }
    }
}
