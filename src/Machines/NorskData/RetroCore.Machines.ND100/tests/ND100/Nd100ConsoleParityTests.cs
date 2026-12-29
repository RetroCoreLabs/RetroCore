//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.Terminal.Terminals;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// The operator console drops the even-parity bit SINTRAN puts in bit 7, and a typed key
    /// is given that same bit on the way in.
    /// </summary>
    /// <remarks>
    /// Since 2026-12-11 an 8-bit line passes every data bit, which is what NOTIS-BG needs.
    /// SINTRAN's console driver puts even parity in bit 7 on that line. The operator screen
    /// is a 7-bit terminal and drops the bit before drawing. A key typed on that console
    /// gets the bit added, because the card in 8-bit mode passes the byte through. The card
    /// itself still emits the bit to any other terminal.
    /// </remarks>
    [TestFixture]
    public class Nd100ConsoleParityTests
    {
        private const int ReadInputData = 0;
        private const int ReadInputStatus = 2;
        private const int WriteInputControl = 3;
        private const int WriteData = 5;
        private const ushort ReadyForTransfer = 1 << 3;

        /// <summary>
        /// 'A' needs no parity bit. '[' does (0x5B has five 1-bits), so the card emits 0xDB.
        /// The Norwegian screen shows '[' as Æ, which is byte C6, and never the parity byte.
        /// </summary>
        [Test]
        public void Screen_DropsParityBit_CardStillEmitsIt()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            // (old: machine.InitiateTerminalGUI(TerminalType.TDV2200) gave the machine a text screen of its
            // own. Here the machine has no screen: it hands the operator console's characters to its
            // console port, and a terminal is put on that port. The test listens on the port.)
            List<byte> shown = new List<byte>();
            machine.OperatorConsole.OnByteOutput += b => shown.Add(b);
            machine.ConsoleCharset = Nd100Charset.Norwegian;

            NDBusTerminal console = machine.mem.DefaultConsoleTerminal;
            List<char> sent = new List<char>();
            console.OnCharacterOutput += (deviceId, c) => sent.Add(c);

            console.Write(WriteInputControl, 0);
            console.Write(WriteData, (ushort)'A');
            console.Write(WriteData, (ushort)('[' | 0x80));

            Assert.That(sent.Count, Is.EqualTo(2));
            Assert.That((int)sent[0], Is.EqualTo((int)'A'), "A has even parity already; the card emits it unchanged");
            Assert.That((int)sent[1], Is.EqualTo(0xDB), "the card still emits the parity bit for another terminal");

            // (old: the machine's own screen buffer was searched for 'A' followed by byte C6, and
            // every cell was checked not to hold DB. The console port carries the same characters
            // as UTF-8, where the letter Æ is the two bytes C3 86.)
            string screen = System.Text.Encoding.UTF8.GetString(shown.ToArray());
            Assert.That(screen, Does.Contain("A\u00C6"), "the screen shows A and Æ, the Norwegian letter for '['");
            for (int i = 0; i < shown.Count; i++)
            {
                Assert.That(shown[i], Is.Not.EqualTo(0xDB),
                    "the parity byte of '[' must not be drawn");
            }
        }

        /// <summary>
        /// 'C' has three 1-bits, so the key arrives as C3. 'A' has two, so it arrives as 41.
        /// The window keyboard (SerialDataOutput) and the text console (ConsoleKeyPressed)
        /// both do this. An 8-bit line passes the byte through, so the parity has to be in it.
        /// </summary>
        [Test]
        public void TypedKey_On8BitLine_ArrivesWithEvenParity()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            NDBusTerminal console = machine.mem.DefaultConsoleTerminal;
            console.Write(WriteInputControl, 0);

            machine.ConsoleKeyPressed(new System.ConsoleKeyInfo('C', System.ConsoleKey.C, false, false, false));
            Assert.That(ReadOne(console), Is.EqualTo(0xC3));

            machine.SerialDataOutput('A');
            Assert.That(ReadOne(console), Is.EqualTo(0x41));
        }

        /// <summary>
        /// Reads the next character the console card hands the CPU.
        /// </summary>
        /// <param name="console">
        /// The operator console, already set to 8 data bits.
        /// </param>
        /// <returns>
        /// The byte from the input data register.
        /// </returns>
        private static int ReadOne(NDBusTerminal console)
        {
            for (int i = 0; i < 1000; i++)
            {
                console.Clock();
                if ((console.Read(ReadInputStatus) & ReadyForTransfer) != 0)
                    return console.Read(ReadInputData);
            }
            Assert.Fail("no character arrived");
            return -1;
        }
    }
}
