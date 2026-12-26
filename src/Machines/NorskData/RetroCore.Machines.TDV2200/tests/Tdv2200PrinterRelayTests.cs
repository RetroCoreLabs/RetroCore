//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// What the TDV 2200/9 S firmware does with CSI 5 i, relay to the printer, and the ESC [ 4 i that should
    /// end it - measured on the real firmware for RetroTerm (its PLAN item T-B1d, 23 December 2026).
    /// </summary>
    /// <remarks>
    /// U93 3BAC: in Printer Mode LOG (5F28 = 2) the whole CSI i is ignored; parameter 5 goes to 3BC6, a loop
    /// that fetches each byte with 21F1 and compares it with 1Bh (3BC9); anything else goes to the printer
    /// (99C4). 21F1 is the routine that ESC P T showed never hands back an ESC (Tdv2200ReadCellTests), so
    /// this measures what the loop really sees. Result: here 21F1 does hand back the ESC (A = 41 42 1B at
    /// 3BC9), A and B are printed, ESC [ 4 i ends the relay unprinted, and the next byte is on the screen.
    /// </remarks>
    [TestFixture]
    public class Tdv2200PrinterRelayTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.PrinterRelayTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        // Counts visits to every address, and records register A at the compare with ESC (3BC9).
        private sealed class Visits : RetroCore.CPU.Base.IDebuggerHost
        {
            public readonly int[] Count = new int[0x10000];

            public RetroCore.CPU.Intel8080.Cpu8080? Cpu;

            public readonly System.Text.StringBuilder AtEscCompare = new System.Text.StringBuilder();

            public bool ShouldBreak(uint pc)
            {
                Count[pc & 0xFFFF]++;
                if ((pc & 0xFFFF) == 0x3BC9 && Cpu != null && AtEscCompare.Length < 400)
                {
                    AtEscCompare.Append(Cpu.Registers.A.ToString("X2")).Append(' ');
                }

                return false;
            }

            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags)
            {
            }
        }

        [Test]
        public void Relay_PrintsAB_AndEsc4iEndsIt_Unprinted()
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x19, 0x1B, (byte)'Q', 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h' });   // clear, then Extended Control on
            rig.RunUntilQuiet();
            rig.TakeHostBytes();
            Tdv2200ScreenState before = rig.Snapshot();
            TestContext.Out.WriteLine("before: cursor row " + before.CursorRow + " column " + before.CursorColumn
                + ", cell 0 = " + before.Characters[0].ToString("X2"));

            var visits = new Visits();
            visits.Cpu = rig.Machine.Intel8085;
            rig.Machine.Intel8085.Debugger = visits;

            byte[] relay = { 0x1B, (byte)'[', (byte)'5', (byte)'i', (byte)'A', (byte)'B', 0x1B, (byte)'[', (byte)'4', (byte)'i', (byte)'C' };
            for (int i = 0; i < relay.Length; i++)
            {
                rig.SendFromHost(new byte[] { relay[i] });
                rig.RunUntilQuiet();
            }

            Tdv2200ScreenState after = rig.Snapshot();
            TestContext.Out.WriteLine("A at 3BC9 (the compare with ESC): " + visits.AtEscCompare);
            int[] at = { 0x3BAC, 0x3BC0, 0x3BC6, 0x3BCE, 0x3BD4, 0x3BDD, 0x3BE5, 0x3BEE, 0x3BFB, 0x3C01, 0x3C04, 0x21F1, 0x99C4 };
            for (int i = 0; i < at.Length; i++)
            {
                TestContext.Out.WriteLine("visits " + at[i].ToString("X4") + ": " + visits.Count[at[i]]);
            }

            TestContext.Out.WriteLine("after: cursor row " + after.CursorRow + " column " + after.CursorColumn
                + ", row 1 = '" + rig.RowText(0) + "'");
            byte[] host = rig.TakeHostBytes();
            TestContext.Out.WriteLine("host got: " + Convert.ToHexString(host));

            // Measured 23 December 2026: inside the relay 21F1 does hand back the ESC (unlike after
            // ESC P T); A and B go to the printer, ESC [ 4 i ends the relay and is not printed, and the
            // C after it is on the screen.
            Assert.That(visits.AtEscCompare.ToString(), Is.EqualTo("41 42 1B "), "the bytes the loop compares with ESC");
            Assert.That(visits.Count[0x99C4], Is.EqualTo(2), "two bytes to the printer: A and B");
            Assert.That(visits.Count[0x3C01], Is.EqualTo(1), "ESC [ 4 i matched to its end");
            Assert.That(visits.Count[0x3BDD] + visits.Count[0x3BEE] + visits.Count[0x3C04], Is.EqualTo(0), "no part of ESC [ 4 i printed");
            Assert.That(rig.RowText(0)[0], Is.EqualTo('C'), "C on the screen after the relay");
            Assert.That(after.CursorColumn, Is.EqualTo(1));
            Assert.That(host.Length, Is.EqualTo(0), "nothing to the host");
        }
    }
}
