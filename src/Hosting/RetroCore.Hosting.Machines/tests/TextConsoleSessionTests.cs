//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The text console of a program started with no window: keys to the machine's console, its
    /// output to the terminal, and the command line behind F12. A fake console and a
    /// string writer stand in for the machine and the terminal.
    /// </summary>
    [TestFixture]
    public sealed class TextConsoleSessionTests
    {
        // ── Fields ──

        private StringWriter _terminal = null!;
        private FakeConsole _console = null!;
        private List<string> _commandsRun = null!;
        private List<string> _pendingOutput = null!;
        private TextConsoleSession _session = null!;
        private bool _stopOnCommand;

        // ── Set-up ──

        /// <summary>
        /// A session on a fake console, with a command runner that answers "ran: line".
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _stopOnCommand = false;
            _terminal = new StringWriter();
            _console = new FakeConsole();
            _commandsRun = new List<string>();
            _pendingOutput = new List<string>();
            _session = new TextConsoleSession(_terminal, PickConsole, SendKey, RunCommand, ReadOutput);
        }

        /// <summary>
        /// Closes the session and the string writer.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _session.Close();
            _terminal.Dispose();
        }

        // ── Tests ──

        /// <summary>
        /// Typed keys reach the machine's console as the bytes a terminal sends, and what the machine
        /// writes reaches the terminal unchanged.
        /// </summary>
        [Test]
        public void KeysGoToTheMachine_AndItsOutputToTheTerminal()
        {
            _session.Pump();
            _session.KeyPressed(Key('b'));
            _session.KeyPressed(Key('\r', ConsoleKey.Enter));
            _session.KeyPressed(Key('\u0003', ConsoleKey.C, control: true));
            _session.KeyPressed(Key('\0', ConsoleKey.UpArrow));
            _console.Emit("ok>\u001B[1m");
            _session.Pump();

            Assert.That(_console.Received.ToString(), Is.EqualTo("b\r\u0003\u001B[A"));
            Assert.That(_terminal.ToString(), Is.EqualTo("ok>\u001B[1m"));
        }

        /// <summary>
        /// F12 opens the command line; a line runs as a command and its output is printed; Escape
        /// gives the terminal back to the machine. Keys typed at the command line never reach the
        /// machine.
        /// </summary>
        [Test]
        public void SwitchKey_OpensTheCommandLine_ALineRuns_EscapeGoesBack()
        {
            _session.Pump();
            _session.KeyPressed(Key('\0', TextConsoleSession.SwitchKey));
            _session.Pump();
            Assert.That(_session.InCommandMode, Is.True);
            Assert.That(_terminal.ToString(), Does.EndWith(TextConsoleSession.Prompt));

            TypeLine("machine.list");
            _session.Pump();
            Assert.That(_commandsRun, Is.EqualTo(new[] { "machine.list" }));
            Assert.That(_terminal.ToString(), Does.Contain("ran: machine.list\r\n" + TextConsoleSession.Prompt));
            Assert.That(_console.Received.Length, Is.EqualTo(0), "keys at the command line stay out of the machine");

            _session.KeyPressed(Key('\u001B', ConsoleKey.Escape));
            _session.Pump();
            Assert.That(_session.InCommandMode, Is.False);
        }

        /// <summary>
        /// F12 switches in both directions, and Ctrl+] is an ordinary key for the machine.
        /// </summary>
        [Test]
        public void F12_SwitchesBothWays()
        {
            _session.KeyPressed(Key('\0', ConsoleKey.F12));
            _session.Pump();
            Assert.That(_session.InCommandMode, Is.True);
            _session.KeyPressed(Key('\0', ConsoleKey.F12));
            _session.Pump();
            Assert.That(_session.InCommandMode, Is.False);

            _session.KeyPressed(Key('\u001D', ConsoleKey.Oem6, control: true));
            _session.Pump();
            Assert.That(_session.InCommandMode, Is.False, "Ctrl+] does not switch");
            Assert.That(_console.Received.ToString(), Does.EndWith("\u001D"));
        }

        /// <summary>
        /// Machine output that arrives while the command line is open is held, and printed when the
        /// machine gets the terminal back, in order.
        /// </summary>
        [Test]
        public void MachineOutput_IsHeldWhileTheCommandLineIsOpen()
        {
            _session.Pump();
            _session.OpenCommandLine();
            _console.Emit("held");
            _session.Pump();
            Assert.That(_terminal.ToString(), Does.Not.Contain("held"));

            _session.KeyPressed(Key('\0', TextConsoleSession.SwitchKey));
            _session.Pump();
            Assert.That(_terminal.ToString(), Does.EndWith("held"));
        }

        /// <summary>
        /// Backspace takes the last character off the command line before it runs.
        /// </summary>
        [Test]
        public void Backspace_EditsTheCommandLine()
        {
            _session.OpenCommandLine();
            TypeText("helpx");
            _session.KeyPressed(Key('\b', ConsoleKey.Backspace));
            _session.KeyPressed(Key('\r', ConsoleKey.Enter));
            _session.Pump();
            Assert.That(_commandsRun, Is.EqualTo(new[] { "help" }));
        }

        /// <summary>
        /// When the machine changes its console (or a new machine attaches) the terminal follows it,
        /// and the old console's output no longer reaches the terminal.
        /// </summary>
        [Test]
        public void TheTerminal_FollowsTheConsole()
        {
            _session.Pump();
            FakeConsole old = _console;
            _console = new FakeConsole();
            _session.Pump();
            old.Emit("old");
            _console.Emit("new");
            _session.KeyPressed(Key('k'));
            _session.Pump();
            Assert.That(_terminal.ToString(), Is.EqualTo("new"));
            Assert.That(_console.Received.ToString(), Is.EqualTo("k"));
            Assert.That(old.Received.Length, Is.EqualTo(0));
        }

        /// <summary>
        /// With no console (no machine yet), keys go nowhere and nothing breaks; the command line
        /// still works.
        /// </summary>
        [Test]
        public void NoConsole_KeysAreIgnored_CommandLineWorks()
        {
            _console = null!;
            _session.KeyPressed(Key('x'));
            _session.Pump();
            _session.OpenCommandLine();
            TypeLine("machine.list");
            _session.Pump();
            Assert.That(_commandsRun, Is.EqualTo(new[] { "machine.list" }));
        }

        /// <summary>
        /// Once the host says it is stopping (after exit), no new prompt is printed.
        /// </summary>
        [Test]
        public void NoPrompt_AfterTheProgramStops()
        {
            _session.OpenCommandLine();
            _stopOnCommand = true;
            TypeLine("exit");
            _session.Pump();
            Assert.That(_terminal.ToString(), Does.EndWith("ran: exit\r\n"));
        }

        /// <summary>
        /// Past the held limit the machine's bytes are dropped and counted; going back prints what
        /// was held, in order, then says how many were dropped.
        /// </summary>
        [Test]
        public void HeldOutput_PastTheLimit_IsDroppedAndCounted()
        {
            _session.Pump();
            _session.OpenCommandLine();
            int total = TextConsoleSession.HeldOutputLimit + 5;
            for (int i = 0; i < total; i++) _console.EmitByte((byte)('a' + (i % 26)));
            Assert.That(_session.DroppedBytes, Is.EqualTo(5));

            _session.KeyPressed(Key('\0', TextConsoleSession.SwitchKey));
            _session.Pump();
            string text = _terminal.ToString();
            Assert.That(text, Does.Contain("5 bytes of machine output were dropped"));
            const string Notice = "5 bytes of machine output were dropped while the command line was open.";
            int after = text.IndexOf(Notice, System.StringComparison.Ordinal) + Notice.Length + 2;
            Assert.That(text.Length - after, Is.EqualTo(TextConsoleSession.HeldOutputLimit), "every held byte, once");
            Assert.That(text[after], Is.EqualTo('a'), "the first held byte first");
            Assert.That(text[text.Length - 1], Is.EqualTo((char)('a' + ((TextConsoleSession.HeldOutputLimit - 1) % 26))), "the last held byte last");
            Assert.That(_session.DroppedBytes, Is.EqualTo(0));
        }

        // ── Helpers ──

        private static ConsoleKeyInfo Key(char c, ConsoleKey key = ConsoleKey.A, bool control = false)
        {
            return new ConsoleKeyInfo(c, key, false, false, control);
        }

        private void TypeText(string text)
        {
            for (int i = 0; i < text.Length; i++) _session.KeyPressed(Key(text[i]));
        }

        private void TypeLine(string text)
        {
            TypeText(text);
            _session.KeyPressed(Key('\r', ConsoleKey.Enter));
        }

        private IMachineConsole? PickConsole() => _console;

        private static void SendKey(IMachineConsole console, char character) => console.TryWriteByte((byte)character);

        private void RunCommand(string line)
        {
            _commandsRun.Add(line);
            _pendingOutput.Add("ran: " + line);
            if (_stopOnCommand) _session.Stopped = true;
        }

        private void ReadOutput(List<string> lines)
        {
            lines.AddRange(_pendingOutput);
            _pendingOutput.Clear();
        }

        // ── Nested types ──

        /// <summary>
        /// A console that keeps what it was sent and emits what the test tells it to.
        /// </summary>
        private sealed class FakeConsole : IMachineConsole
        {
            public event ConsoleByteOutput? OnByteOutput;

            // This fake sends one byte at a time and never raises the burst event.
            public event ConsoleBytesOutput? OnBytesOutput
            {
                add { }
                remove { }
            }

            public StringBuilder Received { get; } = new StringBuilder();

            public string Name => "fake";

            public ConsoleKind Kind => ConsoleKind.Serial;

            public int? BaudRate => null;

            public Encoding Encoding => Encoding.ASCII;

            public bool CanAcceptInput => true;

            public int PendingInputCount => 0;

            public int PendingOutputCount => 0;

            public void Emit(string text)
            {
                for (int i = 0; i < text.Length; i++) OnByteOutput?.Invoke((byte)text[i]);
            }

            public void EmitByte(byte b)
            {
                OnByteOutput?.Invoke(b);
            }

            public bool TryWriteByte(byte b)
            {
                Received.Append((char)b);
                return true;
            }

            public bool TryWriteBytes(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++) Received.Append((char)data[i]);
                return true;
            }
        }
    }
}
