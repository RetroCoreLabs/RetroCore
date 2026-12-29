//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text.RegularExpressions;

using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100.Tests.Rebuilt;

namespace RetroCore.Machines.ND100.Tests.Debugger
{
    /// <summary>
    /// "console log FILE" (and the --console-log FILE flag) copies the operator console into a
    /// file, one line per console line, each stamped with the HOST time.
    /// </summary>
    /// <remarks>
    /// Added 2026-09-27. The console is where TCPP reports its "Invalid argument" lines, and before
    /// this the only way to read them was to copy them out of the RetroCore window by hand. The
    /// ND clock in those lines drifts under emulation, so the host stamp is the part that matters.
    /// Characters are pushed through the console terminal's own output register (IOX 305), the
    /// same path SINTRAN uses, so the test covers the device, the connection manager and the log.
    /// </remarks>
    [TestFixture]
    public class ConsoleLogCommandTests
    {
        // Offset of "write output data" (IOX 305) in the terminal's register block.
        private const int WRITE_DATA_OFFSET = 5;

        private string _file;

        [SetUp]
        public void SetUp()
        {
            _file = Path.Combine(Path.GetTempPath(), "retrocore-console-log-" + Guid.NewGuid().ToString("N") + ".txt");
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_file))
                File.Delete(_file);
        }

        // (old: NewNd100(CommandParser parser) typed "nd" at the old command reader and took the
        // machine it made. Here the test makes the machine, and the commands of that machine
        // are run through the script reader (SetUpScriptRunner), which stands where the old
        // command reader stood.)
        // (console.log belongs to every machine, so it is run in the command stack of the host
        // programs, which makes the machine. Asking it for a second one takes the first away, as
        // a second "nd" did.)
        private static ND100Machine NewNd100(RetroCore.Hosting.Machines.Bootstrap.CliBootstrapResult program)
        {
            if (program.Session.IsAttached) program.Session.Detach();
            program.Session.Attach(program.Catalogue.FindById("nd100"));
            return (ND100Machine)program.Session.Current;
        }

        private static void Run(RetroCore.Hosting.Machines.Bootstrap.CliBootstrapResult program, string line)
        {
            program.Dispatcher.InvokeText(line, program.Context);
        }

        /// <summary>
        /// Print text on the console the way SINTRAN does: one character at a time into the
        /// output register, with even parity in bit 7 where the character needs it.
        /// </summary>
        private static void PrintOnConsole(ND100Machine nd100, string text)
        {
            NDBusTerminal console = nd100.mem.DefaultConsoleTerminal;
            for (int i = 0; i < text.Length; i++)
            {
                int c = text[i];
                int ones = 0;
                for (int b = 0; b < 7; b++)
                    ones += (c >> b) & 1;
                if ((ones & 1) != 0)
                    c |= 0x80;
                console.Write(WRITE_DATA_OFFSET, (ushort)c);

                // Let the character finish "transmitting". The terminal takes one character time
                // on the line (NDBusTerminal.CharacterTicks, from its baud rate) that only the
                // machine clock drains. No machine loop runs here, so tick the device the way the
                // CPU loop would.
                int ticks = console.CharacterTicks + 10;
                for (int t = 0; t < ticks; t++)
                    console.Clock();
            }
        }

        private static string[] ReadLines(string path)
        {
            // FileShare.ReadWrite: the log keeps the file open while the test reads it.
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var r = new StreamReader(fs);
            return r.ReadToEnd().Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        }

        /// <summary>Each console line lands in the file with a host time stamp, CR dropped, parity stripped.</summary>
        [Test]
        public void ConsoleLog_WritesEachLineWithHostTimeStamp()
        {
            RetroCore.Hosting.Machines.Bootstrap.CliBootstrapResult program = SetUpScriptRunner.ProgramStartedWith();
            ND100Machine nd100 = NewNd100(program);

            Run(program, "console.log " + _file);
            PrintOnConsole(nd100, "1998-09-27 18:28:34 047301B: TCPP0-TCP      Invalid argument\r\n");
            PrintOnConsole(nd100, "         Information: 047303B:  Operation not supported on socket\r\n");
            Run(program, "console.log off");
            program.Session.Detach();

            string[] lines = ReadLines(_file);
            Assert.That(lines.Length, Is.EqualTo(4), "start marker, two console lines, stop marker");
            Assert.That(lines[0], Does.Contain("console log started"));
            Assert.That(lines[3], Does.Contain("console log stopped"));

            var stamp = new Regex(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}\] ");
            Assert.That(stamp.IsMatch(lines[1]), Is.True, "line 1 must start with a host stamp: " + lines[1]);
            Assert.That(stamp.IsMatch(lines[2]), Is.True, "line 2 must start with a host stamp: " + lines[2]);
            Assert.That(lines[1], Does.EndWith("] 1998-09-27 18:28:34 047301B: TCPP0-TCP      Invalid argument"));
            Assert.That(lines[2], Does.EndWith("]          Information: 047303B:  Operation not supported on socket"));
        }

        /// <summary>Nothing is written after "console log off".</summary>
        [Test]
        public void ConsoleLogOff_StopsWriting()
        {
            RetroCore.Hosting.Machines.Bootstrap.CliBootstrapResult program = SetUpScriptRunner.ProgramStartedWith();
            ND100Machine nd100 = NewNd100(program);

            Run(program, "console.log " + _file);
            PrintOnConsole(nd100, "BEFORE\r\n");
            Run(program, "console.log off");
            PrintOnConsole(nd100, "AFTER\r\n");
            program.Session.Detach();

            string all = string.Join("\n", ReadLines(_file));
            Assert.That(all, Does.Contain("BEFORE"));
            Assert.That(all, Does.Not.Contain("AFTER"));
        }

        /// <summary>
        /// The --console-log flag path: set before the machine exists, opened when "nd" creates it,
        /// so the log covers the machine from its first console character.
        /// </summary>
        [Test]
        public void StartupConsoleLog_OpensWhenTheMachineIsCreated()
        {
            // (old: CommandParser parser = new CommandParser(); parser.SetStartupConsoleLog(_file);
            // ND100Machine nd100 = NewNd100(parser); - the path of the --console-log start flag was
            // given to the old command reader, which opened the log when "nd" made the machine.
            // The start flag belongs to the host program, so here the command stack of the host
            // programs is started with the flag, and it makes the machine.)
            RetroCore.Hosting.Machines.Bootstrap.CliBootstrapResult program = SetUpScriptRunner.ProgramStartedWith("--console-log", _file);
            program.Session.Attach(program.Catalogue.FindById("nd100"));
            ND100Machine nd100 = (ND100Machine)program.Session.Current;

            PrintOnConsole(nd100, "FROM THE FLAG\r\n");
            program.Dispatcher.InvokeText("console.log off", program.Context);
            program.Session.Detach();

            string all = string.Join("\n", ReadLines(_file));
            Assert.That(all, Does.Contain("] FROM THE FLAG"));
        }

        /// <summary>A second machine command moves the log to the new machine's console.</summary>
        [Test]
        public void ConsoleLog_FollowsANewMachine()
        {
            // (old: one command reader, and a second "nd" made the second machine in it, as here.)
            RetroCore.Hosting.Machines.Bootstrap.CliBootstrapResult program = SetUpScriptRunner.ProgramStartedWith();
            NewNd100(program);
            // Hook the FIRST machine's console. The old code kept a bool "hooked" and never
            // re-hooked, so everything after this went to the first machine and the log was empty.
            Run(program, "console.tail");
            ND100Machine second = NewNd100(program);

            Run(program, "console.log " + _file);
            PrintOnConsole(second, "SECOND MACHINE\r\n");
            Run(program, "console.log off");
            program.Session.Detach();

            string all = string.Join("\n", ReadLines(_file));
            Assert.That(all, Does.Contain("] SECOND MACHINE"));
        }
    }
}
