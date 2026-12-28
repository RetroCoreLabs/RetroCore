//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared half of the "Terminal 1", "Terminal 2" tabs: which serial ports get a terminal,
    /// what each is called, and that each terminal shows its own port and nothing else.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleTerminalsTests
    {
        /// <summary>A machine with two serial ports, the Sun-4m ttya / ttyb shape.</summary>
        private sealed class TwoPortMachine : IConsoleHost
        {
            /// <summary>The first serial port.</summary>
            public readonly MachineConsole Ttya = new MachineConsole("ttya");

            /// <summary>The second serial port.</summary>
            public readonly MachineConsole Ttyb = new MachineConsole("ttyb");

            private readonly IMachineConsole[] _all;

            public TwoPortMachine() { _all = new IMachineConsole[] { Ttya, Ttyb }; }

            /// <summary>The port a host binds to first.</summary>
            public IMachineConsole PrimaryConsole => Ttya;

            /// <summary>Every console port on this machine.</summary>
            public IReadOnlyList<IMachineConsole> Consoles => _all;
        }

        [Test]
        public void EveryPort_GetsATerminal_NumberedInPortOrder()
        {
            TwoPortMachine machine = new TwoPortMachine();
            ConsoleTerminals terminals = new ConsoleTerminals();

            int made = terminals.Attach(machine, mainDisplayPort: null);

            Assert.That(made, Is.EqualTo(2));
            Assert.That(terminals.Count, Is.EqualTo(2));
            Assert.That(terminals.Title(0), Is.EqualTo("Terminal 1 (ttya)"));
            Assert.That(terminals.Title(1), Is.EqualTo("Terminal 2 (ttyb)"));
            Assert.That(terminals.Port(0), Is.SameAs(machine.Ttya));
            Assert.That(terminals.Port(1), Is.SameAs(machine.Ttyb));
        }

        [Test]
        public void ThePortShownAsTheMainDisplay_GetsNoTerminal()
        {
            TwoPortMachine machine = new TwoPortMachine();
            ConsoleTerminals terminals = new ConsoleTerminals();

            terminals.Attach(machine, mainDisplayPort: machine.Ttya);

            Assert.That(terminals.Count, Is.EqualTo(1),
                "A serial-only machine already shows its primary port in the main window.");
            Assert.That(terminals.Port(0), Is.SameAs(machine.Ttyb));
            Assert.That(terminals.Title(0), Is.EqualTo("Terminal 1 (ttyb)"),
                "Numbering counts the tabs that exist, so the first tab is always Terminal 1.");
        }

        [Test]
        public void PortOutput_ReachesOnlyItsOwnTerminal()
        {
            TwoPortMachine machine = new TwoPortMachine();
            ConsoleTerminals terminals = new ConsoleTerminals();
            terminals.Attach(machine, mainDisplayPort: null);

            List<byte> first = new List<byte>();
            List<byte> second = new List<byte>();
            terminals.Display(0).OnByteWritten += b => first.Add(b);
            terminals.Display(1).OnByteWritten += b => second.Add(b);

            machine.Ttyb.EmitByteToHost((byte)'Z');

            Assert.That(second, Is.EqualTo(new List<byte> { (byte)'Z' }),
                "What ttyb prints must appear in ttyb's terminal.");
            Assert.That(first, Is.Empty, "ttya's terminal must not show ttyb's output.");
        }

        [Test]
        public void SayOnce_WritesTheLineInTheFirstTerminal_OnlyOnceForEachAttach()
        {
            TwoPortMachine machine = new TwoPortMachine();
            ConsoleTerminals terminals = new ConsoleTerminals();
            terminals.SayOnce("nobody listens");
            for (int attach = 0; attach < 2; attach++)
            {
                terminals.Attach(machine, mainDisplayPort: null);
                List<byte> first = new List<byte>();
                List<byte> second = new List<byte>();
                terminals.Display(0).OnByteWritten += b => first.Add(b);
                terminals.Display(1).OnByteWritten += b => second.Add(b);

                terminals.SayOnce(null);
                terminals.SayOnce("card.bin is missing");
                terminals.SayOnce("card.bin is missing");

                string text = System.Text.Encoding.ASCII.GetString(first.ToArray());
                Assert.That(text.Split("card.bin is missing"), Has.Length.EqualTo(2), text);
                Assert.That(second, Is.Empty);
                terminals.Detach();
            }
        }

        [Test]
        public void Detach_StopsEveryTerminalListening()
        {
            TwoPortMachine machine = new TwoPortMachine();
            ConsoleTerminals terminals = new ConsoleTerminals();
            terminals.Attach(machine, mainDisplayPort: null);
            List<byte> seen = new List<byte>();
            terminals.Display(0).OnByteWritten += b => seen.Add(b);

            terminals.Detach();
            machine.Ttya.EmitByteToHost((byte)'Q');

            Assert.That(terminals.Count, Is.EqualTo(0));
            Assert.That(seen, Is.Empty, "A detached terminal must not keep drawing a gone machine's port.");
        }

        /// <summary>
        /// A port whose machine gives it the name people know it by (the PC/AT's COM1) is titled
        /// with that name alone; a port without one keeps "Terminal N (port)".
        /// </summary>
        [Test]
        public void PortWithADisplayName_IsTitledWithIt_OthersKeepTerminalN()
        {
            TwoPortMachine machine = new TwoPortMachine();
            machine.Ttya.DisplayName = "COM1";
            ConsoleTerminals terminals = new ConsoleTerminals();

            terminals.Attach(machine, mainDisplayPort: null);

            Assert.That(terminals.Title(0), Is.EqualTo("COM1"));
            Assert.That(terminals.Title(1), Is.EqualTo("Terminal 2 (ttyb)"));
            Assert.That(terminals.Port(0).Name, Is.EqualTo("ttya"), "the port keeps its own name");
        }

        /// <summary>
        /// The history wrapper every machine's ports get carries the wrapped port's display name.
        /// </summary>
        [Test]
        public void HistoryWrapper_CarriesTheDisplayName()
        {
            MachineConsole port = new MachineConsole("tty0");
            port.DisplayName = "COM1";

            Assert.That(new HistoryBufferedConsole(port).DisplayName, Is.EqualTo("COM1"));
            Assert.That(new HistoryBufferedConsole(new MachineConsole("ttya")).DisplayName, Is.Empty);
        }

        [Test]
        public void MachineWithoutConsolePorts_GetsNoTerminals()
        {
            ConsoleTerminals terminals = new ConsoleTerminals();

            int made = terminals.Attach(new object(), mainDisplayPort: null);

            Assert.That(made, Is.EqualTo(0));
            Assert.That(terminals.Count, Is.EqualTo(0));
        }
    }
}
