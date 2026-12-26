//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// What the TDV 2200/9 S does with CR or LF after an intermediate byte inside ESC [ - measured on the
    /// real firmware for RetroTerm (PLAN.md Q2a, 24 December 2026). The 23 December measurement covered CR
    /// and LF after a parameter only.
    /// </summary>
    /// <remarks>
    /// Each case on a fresh boot: Extended Control on, EM, "HELLO" at row 1, then the case bytes, then "X".
    /// Rows 1 and 2 are read from character RAM, with the cursor.
    /// </remarks>
    [TestFixture]
    public class Tdv2200CrLfAfterIntermediateTests
    {
        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.CrLfAfterIntermediateTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        private static string Row(Tdv2200ScreenState s, int row)
        {
            var sb = new StringBuilder();
            for (int c = 0; c < 12; c++)
            {
                byte b = s.Characters[(row * Tdv2200SpecRig.Columns) + c];
                sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
            }
            return sb.ToString();
        }

        [TestCase("esc-[-sp-cr", new byte[] { 0x1B, 0x5B, 0x20, 0x0D })]
        [TestCase("esc-[-sp-lf", new byte[] { 0x1B, 0x5B, 0x20, 0x0A })]
        [TestCase("esc-[-1-sp-cr", new byte[] { 0x1B, 0x5B, 0x31, 0x20, 0x0D })]
        [TestCase("esc-[-1-sp-lf", new byte[] { 0x1B, 0x5B, 0x31, 0x20, 0x0A })]
        [TestCase("esc-[-bang-cr", new byte[] { 0x1B, 0x5B, 0x21, 0x0D })]
        public void CrOrLfAfterAnIntermediate(string id, byte[] caseBytes)
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[3] = Tdv2200SpecGenerator.OnlineSetupByte3;
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(setup, s_nvramScratch);
            rig.SendFromHost(new byte[] { 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h', 0x19 });
            rig.RunUntilQuiet();
            rig.SendFromHost(Encoding.ASCII.GetBytes("HELLO"));
            rig.SendFromHost(caseBytes);
            rig.SendFromHost(Encoding.ASCII.GetBytes("X"));
            rig.RunUntilQuiet();

            Tdv2200ScreenState s = rig.Snapshot();
            TestContext.Out.WriteLine(id + ": row1 [" + Row(s, 0) + "] row2 [" + Row(s, 1) + "] cursor row "
                + (s.CursorRow + 1) + " column " + (s.CursorColumn + 1));
            Assert.That(Row(s, 0).StartsWith("HELLO", StringComparison.Ordinal), "HELLO must be on row 1");
        }
    }
}
