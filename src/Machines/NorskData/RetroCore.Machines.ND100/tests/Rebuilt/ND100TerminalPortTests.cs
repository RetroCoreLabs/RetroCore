//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The TCP port of the console and of each terminal: opened when it is asked for, changed and
    /// taken away while the machine is there, and kept in the machine's settings.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100TerminalPortTests
    {
        // Offset of "write output data" in the terminal card's registers.
        private const int WriteDataOffset = 5;

        // The devices numbers of the two terminals, from the table in the terminal card.
        private const int Terminal5 = 36; // ident code 44 octal
        private const int Terminal6 = 37; // ident code 45 octal

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
        }

        [TearDown]
        public void TearDown()
        {
            _machine.ReleaseHostResources();
        }

        private static int FreePort()
        {
            using Socket probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            probe.Bind(new IPEndPoint(IPAddress.Any, 0));
            return ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        // Calls a port and lets the machine answer; the caller is then on the first free terminal.
        private Socket Call(int port)
        {
            Socket caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            caller.ReceiveTimeout = 5000;
            caller.Connect(IPAddress.Loopback, port);
            _machine.ConnectionManager.PollNetwork();
            return caller;
        }

        private NDBusTerminal Terminal(int deviceId)
        {
            IReadOnlyList<Abstractions.Chips.IIODevice16> cards = _machine.systemBus.GetIODevices16();
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] is NDBusTerminal terminal && terminal.IdentCode == deviceId) return terminal;
            }
            throw new InvalidOperationException("no terminal " + deviceId.ToString(CultureInfo.InvariantCulture));
        }

        // Sends one character from the card the way a program does, and gives the caller's text
        // up to that character.
        private string PrintAndRead(NDBusTerminal terminal, char mark, Socket caller)
        {
            terminal.Write(WriteDataOffset, mark);
            int ticks = terminal.CharacterTicks + 10;
            for (int t = 0; t < ticks; t++) terminal.Clock();
            _machine.ConnectionManager.PollNetwork();

            byte[] one = new byte[1];
            string text = string.Empty;
            while (caller.Receive(one) == 1)
            {
                text += (char)one[0];
                if (one[0] == mark) return text;
            }
            throw new InvalidOperationException("the line ended before '" + mark + "': " + text);
        }

        private static bool IsHungUp(Socket caller)
        {
            byte[] buffer = new byte[4096];
            int got;
            do
            {
                got = caller.Receive(buffer); // the greeting first, then the end of the line
            }
            while (got > 0);
            return true;
        }

        private void AssertPorts(params int[] ports)
        {
            TcpServerInfo[] servers = _machine.ConnectionManager.GetTcpServers();
            int[] found = new int[servers.Length];
            for (int i = 0; i < servers.Length; i++) found[i] = servers[i].Port;
            Assert.That(found, Is.EquivalentTo(ports));
        }

        [Test]
        public void ATerminalAddedWithAPort_OpensThePortItself()
        {
            int port = FreePort();

            _run.RunText("device.add TERM 5 --port=" + port);

            Assert.That(_run.Errors, Is.Empty);
            using Socket caller = Call(port);
            Assert.That(PrintAndRead(Terminal(Terminal5), '#', caller), Does.EndWith("#"));
        }

        [Test]
        public void TheConsole_IsServed_MovedAndTakenOff()
        {
            int first = FreePort();
            int second = FreePort();

            _run.RunText("console.serve " + first);
            Assert.That(_run.Errors, Is.Empty);
            using Socket early = Call(first);
            Assert.That(PrintAndRead(_machine.mem.DefaultConsoleTerminal, '#', early), Does.EndWith("#"));

            _run.RunText("console.serve " + second);
            Assert.That(_run.Errors, Is.Empty);
            Assert.That(IsHungUp(early), Is.True);
            AssertPorts(second);
            using Socket late = Call(second);
            Assert.That(PrintAndRead(_machine.mem.DefaultConsoleTerminal, '%', late), Does.EndWith("%"));

            _run.RunText("console.serve off");
            Assert.That(_run.Errors, Is.Empty);
            Assert.That(IsHungUp(late), Is.True);
            AssertPorts();
            Assert.That(_machine.ConnectionManager.GetConnection(1).IsConnected, Is.True, "the screen keeps the console");
        }

        [Test]
        public void OneOfTwoTerminalsOnAPort_CanMove_AndTheOtherKeepsItsCaller()
        {
            int shared = FreePort();
            int own = FreePort();
            _run.RunText("device.add TERM 5 --port=" + shared + "\ndevice.add TERM 6 --port=" + shared);
            using Socket onFive = Call(shared);
            using Socket onSix = Call(shared);

            _run.RunText("connection.port 5 " + own);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(IsHungUp(onFive), Is.True);
            Assert.That(PrintAndRead(Terminal(Terminal6), '#', onSix), Does.EndWith("#"));
            using Socket again = Call(own);
            Assert.That(PrintAndRead(Terminal(Terminal5), '%', again), Does.EndWith("%"));
            AssertPorts(shared, own);
        }

        [Test]
        public void ATerminalWithoutAPort_GetsOne_AndTheListShowsIt()
        {
            int port = FreePort();
            _run.RunText("device.add TERM 5\nconnection.port 5 " + port);
            _run.Clear();

            _run.RunText("connection.list");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Has.Some.Contains("Console:" + port));
        }

        [Test]
        public void APortStartedByName_StaysOpenWithoutTerminals()
        {
            int port = FreePort();
            _run.RunText("device.add TERM 5 --port=" + port);
            _run.RunText("connection.serve " + port + " --name=Lines"); // names the port that is open
            _run.RunText("connection.port 5 off");

            Assert.That(_run.Errors, Is.Empty);
            AssertPorts(port);
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].Name, Is.EqualTo("Lines"));
        }

        [Test]
        public void APortAnotherProgramHas_IsRefused_AndTheTerminalKeepsItsOwn()
        {
            int port = FreePort();
            _run.RunText("console.serve " + port);
            using Socket other = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            other.Bind(new IPEndPoint(IPAddress.Any, 0));
            other.Listen(1);
            int taken = ((IPEndPoint)other.LocalEndPoint!).Port;

            _run.RunText("console.serve " + taken);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.Contain("TCP port " + taken + " could not be opened"));
            AssertPorts(port);
        }

        [TestCase("connection.port 9 9005", "has no terminal 9")]
        [TestCase("connection.port 0 9005", "Invalid terminal number '0'")]
        [TestCase("connection.port 52 9005", "Invalid terminal number '52'")]
        [TestCase("connection.port 1 70000", "Invalid port number '70000'")]
        [TestCase("connection.port 1 0", "Invalid port number '0'")]
        public void AWrongTerminalOrPort_IsRefused(string line, string words)
        {
            _run.RunText(line);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.Contain(words));
            AssertPorts();
        }

        [Test]
        public void ACpuBuiltAgain_DropsTheLinesOfTheCardsThatAreGone()
        {
            int port = FreePort();
            _run.RunText("console.serve " + port);
            _run.RunText("device.add TERM 5 --port=" + port + "\ndevice.add TERM 6");

            _run.RunText("nd100.config.set --cpu=ND120CX");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.ConnectionManager.GetAllConnections(), Has.Length.EqualTo(1));
            Assert.That(_machine.ConnectionManager.ConsoleSlotCount, Is.EqualTo(1));
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].AssignedDeviceCount, Is.EqualTo(1));
            using Socket caller = Call(port);
            Assert.That(PrintAndRead(_machine.mem.DefaultConsoleTerminal, '#', caller), Does.EndWith("#"));
        }

        [Test]
        public void TheSettings_PutTheConsoleAndTheTerminalsOnTheirPorts_AlsoAfterTheCpuIsBuiltAgain()
        {
            int console = FreePort();
            int five = FreePort();
            Dictionary<string, string> saved = new Dictionary<string, string>
            {
                ["console-port"] = console.ToString(CultureInfo.InvariantCulture),
                ["terminal"] = "5:" + five + "\n6:" + five,
            };
            string[] args = MachineOptionParser.BuildArgs(typeof(ND100Machine), saved, out IReadOnlyList<string> errors);
            Assert.That(errors, Is.Empty);

            _machine.ConfigureFromArgs(args);

            AssertPorts(console, five);
            _run.RunText("nd100.config.set --cpu=ND120CX");
            Assert.That(_run.Errors, Is.Empty);
            AssertPorts(console, five);
            using Socket caller = Call(five);
            Assert.That(PrintAndRead(Terminal(Terminal5), '#', caller), Does.EndWith("#"));

            _machine.ConfigureFromArgs(new[] { "--console-port=0" });
            AssertPorts(five);
        }

        [TestCase("tdv2200", "tdv2200")]
        [TestCase("tdv2215", "tdv2215")]
        [TestCase("text", "")]
        public void TheConsolesTerminal_IsASetting_AndIsToldWhenItChanges(string value, string terminal)
        {
            string told = "nothing";
            _machine.ConfigureFromArgs(new[] { "--console-terminal=" + (value == "text" ? "tdv2200" : "text") });
            _machine.OnConsoleTerminalChanged += id => told = id;
            Dictionary<string, string> saved = new Dictionary<string, string> { ["console-terminal"] = value };

            string[] args = MachineOptionParser.BuildArgs(typeof(ND100Machine), saved, out IReadOnlyList<string> errors);
            _machine.ConfigureFromArgs(value == "text" ? new[] { "--console-terminal=text" } : args);

            Assert.That(errors, Is.Empty);
            Assert.That(_machine.ConsoleTerminal, Is.EqualTo(terminal));
            Assert.That(told, Is.EqualTo(terminal));
        }

        [TestCase("console-terminal", "vt100")]
        [TestCase("console-port", "70000")]
        [TestCase("terminal", "1:9005")]
        [TestCase("terminal", "52:9005")]
        [TestCase("terminal", "5")]
        [TestCase("terminal", "5:0")]
        public void TheSettings_RefuseAWrongValue(string name, string value)
        {
            Dictionary<string, string> saved = new Dictionary<string, string> { [name] = value };

            MachineOptionParser.BuildArgs(typeof(ND100Machine), saved, out IReadOnlyList<string> errors);

            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.Throws<ArgumentException>(() => _machine.ConfigureFromArgs(new[] { "--" + name + "=" + value }));
            AssertPorts();
        }
    }
}
