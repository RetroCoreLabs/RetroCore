//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: what the loop TERMINAL sits in is actually doing.
    /// </summary>
    /// <remarks>
    /// <para><b>What is already measured</b></para>
    /// Sampling the program counter shows TERMINAL confined to eight bytes, $BF0D to $BF14, and it
    /// stays there with a function key held down. The keyboard is still scanned sixty times a
    /// second and the matrix correctly reports the pressed cell, so the emulated hardware is doing
    /// its job — the program is simply never looking.
    ///
    /// <para><b>What this asks next</b></para>
    /// Eight bytes is a wait loop. Disassembling it names what it is waiting FOR, which is the
    /// thing that has to be made to happen. Guessing at that from the symptom is how a whole day
    /// gets spent on the wrong device.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalLoopDiagTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>
        /// Disassembles the loop TERMINAL sits in, with the bytes around it.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — disassembles $BEF0..$BF40 as TERMINAL sees it.")]
        public void Terminal_DisassemblesTheLoopItSitsIn()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Terminal);
            machine.Run(2_000_000);

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("PC now $").Append(machine.Cpu65C02.Registers.PC.ToString("X4"))
                  .Append("  A=$").Append(machine.Cpu65C02.Registers.A.ToString("X2"))
                  .Append(" X=$").Append(machine.Cpu65C02.Registers.X.ToString("X2"))
                  .Append(" Y=$").Append(machine.Cpu65C02.Registers.Y.ToString("X2"))
                  .Append(" SP=$").Append(machine.Cpu65C02.Registers.SP.ToString("X2"))
                  .Append(Environment.NewLine);

            // Raw bytes first — a disassembler resyncs on whatever byte it is handed, so the bytes
            // are the ground truth and the mnemonics are the reading of them.
            report.Append("bytes:").Append(Environment.NewLine);
            for (uint addr = 0xBE80; addr < 0xBF40; addr += 8)
            {
                report.Append("  $").Append(addr.ToString("X4")).Append(':');
                for (uint i = 0; i < 8; i++)
                {
                    report.Append(' ').Append(machine.Bus.ReadMemory(addr + i).ToString("X2"));
                }
                report.Append(Environment.NewLine);
            }

            report.Append("disassembly:").Append(Environment.NewLine);
            Dictionary<uint, string> lines = machine.Cpu65C02.Disassembler.Disassemble(0xBE85, 0xBF40);
            uint[] keys = new uint[lines.Count];
            lines.Keys.CopyTo(keys, 0);
            Array.Sort(keys);
            for (int i = 0; i < keys.Length; i++)
            {
                report.Append(keys[i] >= 0xBF0D && keys[i] <= 0xBF14 ? "  >> " : "     ")
                      .Append(lines[keys[i]]).Append(Environment.NewLine);
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
