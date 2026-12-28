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

        private static ND100Machine NewNd100(CommandParser parser)
        {
            parser.ParseCommand("nd");
            Assert.That(parser.machine, Is.InstanceOf<ND100Machine>(), "'nd' must create the ND-100 machine");
            return (ND100Machine)parser.machine;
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
            CommandParser parser = new CommandParser();
            ND100Machine nd100 = NewNd100(parser);

            parser.ParseCommand("console log " + _file);
            PrintOnConsole(nd100, "1998-09-27 18:28:34 047301B: TCPP0-TCP      Invalid argument\r\n");
            PrintOnConsole(nd100, "         Information: 047303B:  Operation not supported on socket\r\n");
            parser.ParseCommand("console log off");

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
            CommandParser parser = new CommandParser();
            ND100Machine nd100 = NewNd100(parser);

            parser.ParseCommand("console log " + _file);
            PrintOnConsole(nd100, "BEFORE\r\n");
            parser.ParseCommand("console log off");
            PrintOnConsole(nd100, "AFTER\r\n");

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
            CommandParser parser = new CommandParser();
            parser.SetStartupConsoleLog(_file);
            ND100Machine nd100 = NewNd100(parser);

            PrintOnConsole(nd100, "FROM THE FLAG\r\n");
            parser.ParseCommand("console log off");

            string all = string.Join("\n", ReadLines(_file));
            Assert.That(all, Does.Contain("] FROM THE FLAG"));
        }

        /// <summary>A second machine command moves the log to the new machine's console.</summary>
        [Test]
        public void ConsoleLog_FollowsANewMachine()
        {
            CommandParser parser = new CommandParser();
            NewNd100(parser);
            // Hook the FIRST machine's console. The old code kept a bool "hooked" and never
            // re-hooked, so everything after this went to the first machine and the log was empty.
            parser.ParseCommand("console tail");
            ND100Machine second = NewNd100(parser);

            parser.ParseCommand("console log " + _file);
            PrintOnConsole(second, "SECOND MACHINE\r\n");
            parser.ParseCommand("console log off");

            string all = string.Join("\n", ReadLines(_file));
            Assert.That(all, Does.Contain("] SECOND MACHINE"));
        }
    }
}
